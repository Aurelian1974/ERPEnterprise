using System.IO.Compression;
using System.Net;
using System.Text;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Domain;

namespace Erp.Integrations.Tests.Sql;

/// <summary>e-Factura primita (02.14, I3): lista SPV paginata pe intervale suprapuse, descarcarea unica si predarea prin eveniment, intervalul pastrat la eroare.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AnafInboxIntegrationTests(IntegrationsDatabase database) : IntegrationsTestBase(database), IClassFixture<IntegrationsDatabase>
{
    private const string Callback = "https://erp.exemplu.ro/api/integrations/anaf/callback";

    [Fact]
    [Trait("Criteriu", "02.14-I3-A1")]
    public async Task The_paginated_sync_downloads_each_message_once_and_an_error_keeps_the_interval()
    {
        await Served();
        var failPage2 = false;
        Anaf.Respond(request =>
        {
            var query = request.RequestUri!.Query;
            return request.RequestUri.AbsolutePath switch
            {
                "/test/FCTEL/rest/listaMesajePaginatieFactura" when query.Contains("filtru=R", StringComparison.Ordinal) =>
                    Json($$"""{"mesaje":[{{Message(3_003, "MESAJ CUMPARATOR PRIMIT / MESAJ CUMPARATOR TRANSMIS")}}],"numar_total_pagini":1}"""),
                "/test/FCTEL/rest/listaMesajePaginatieFactura" when query.Contains("pagina=2", StringComparison.Ordinal) => failPage2
                    ? Json("""{"eroare":"A aparut o eroare tehnica. Cod: XXX","titlu":"Lista Mesaje"}""")
                    : Json($$"""{"mesaje":[{{Message(3_002, "FACTURA PRIMITA")}}],"numar_total_pagini":2}"""),
                "/test/FCTEL/rest/listaMesajePaginatieFactura" => Json($$"""{"mesaje":[{{Message(3_001, "FACTURA PRIMITA")}}],"numar_total_pagini":2}"""),
                "/test/FCTEL/rest/descarcare" => Zip(query[4..]),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });

        // Prima rulare: doua pagini P si una R; fiecare mesaj descarcat si predat (P -> FacturaDescarcataSPV, R -> MesajCumparatorSPV).
        var first = await Send(new SyncAnafInboxNow());
        Assert.Equal(new AnafInboxSyncResult(3, 3, 0, null), first);
        var synced = await Query<DateTime>("SELECT InboxSyncedUntil FROM intg.AnafCompany WHERE CompanyId = @Id", new { Id = Database.CompanyId });

        // A doua rulare: intervalul se suprapune (o zi inapoi), aceleasi mesaje se listeaza din nou, dar nu se mai descarca.
        Anaf.Requests.Clear();
        var second = await Send(new SyncAnafInboxNow());
        Assert.Equal(new AnafInboxSyncResult(3, 0, 0, null), second);
        Assert.DoesNotContain(Anaf.Requests, r => r.Uri.AbsolutePath.EndsWith("/descarcare", StringComparison.Ordinal));
        Assert.Contains(Anaf.Requests, r => r.Uri.Query.Contains($"startTime={new DateTimeOffset(DateTime.SpecifyKind(synced, DateTimeKind.Utc) - TimeSpan.FromDays(1)).ToUnixTimeMilliseconds()}",
            StringComparison.Ordinal));
        var rows = await QueryList<MessageRow>("SELECT Kind, AnafId, Status, CAST(CASE WHEN ZipAttachmentId IS NULL THEN 0 ELSE 1 END AS bit) AS HasZip FROM intg.AnafMessage WHERE CompanyId = @Id ORDER BY AnafId",
            new { Id = Database.CompanyId });
        Assert.Equal([new MessageRow("P", 3_001, 3, true), new MessageRow("P", 3_002, 3, true), new MessageRow("R", 3_003, 3, true)], rows);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%FacturaDescarcataSPV%' AND (Payload LIKE N'%3001%' OR Payload LIKE N'%3002%')"));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%MesajCumparatorSPV%' AND Payload LIKE N'%3003%'"));

        // Eroare pe pagina 2: InboxSyncedUntil nu avanseaza, esecul se numara si se afiseaza.
        failPage2 = true;
        var failed = await Send(new SyncAnafInboxNow());
        Assert.NotNull(failed.Error);
        var state = await Query<CompanyRow>("SELECT InboxSyncedUntil, InboxFailures, InboxLastError FROM intg.AnafCompany WHERE CompanyId = @Id", new { Id = Database.CompanyId });
        Assert.True(state.InboxSyncedUntil >= synced);
        Assert.Equal(1, state.InboxFailures);
        Assert.NotNull(state.InboxLastError);
        var before = state.InboxSyncedUntil;
        await Send(new SyncAnafInboxNow());
        Assert.Equal((before, 2), (await Query<CompanyRow>("SELECT InboxSyncedUntil, InboxFailures, InboxLastError FROM intg.AnafCompany WHERE CompanyId = @Id",
            new { Id = Database.CompanyId }) is var again ? (again.InboxSyncedUntil, again.InboxFailures) : default));

        // Lista din ecranul i2-01 si arhiva mesajului.
        var listed = await Send(new ListAnafMessages(null, null, "P", null));
        Assert.Equal([3_001L, 3_002L], listed.Select(m => m.AnafId).Order());
        var file = await Send(new GetAnafMessageZip(listed[0].Id));
        Assert.Equal("application/zip", file.ContentType);
    }

    /// <summary>Firma curenta deservita de o conexiune autorizata, cu descarcarea facturilor primite pornita.</summary>
    private async Task Served()
    {
        var connection = await Send(new SaveAnafConnection(null, "SPV " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-spv", "SECRET",
            Callback, null));
        var authorize = new Uri((await Send(new StartAnafAuthorization(connection.Id))).AuthorizeUrl);
        var state = Uri.UnescapeDataString(authorize.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("state=", StringComparison.Ordinal))[6..]);
        Anaf.RespondJson("""{"access_token":"ACCESS-SPV","refresh_token":"REFRESH-SPV","expires_in":7776000}""");
        await Send(new CompleteAnafAuthorization("CODE", state));
        await Send(new SaveAnafCompany(connection.Id, false, true, false, null));
        Anaf.Requests.Clear();
    }

    private static string Message(long id, string type) =>
        $$"""{"data_creare":"202612080815","cif":"18547290","id_solicitare":"{{id + 2000}}","detalii":"Factura cu id_incarcare={{id + 2000}} emisa de cif_emitent=14399840 pentru cif_beneficiar=18547290","tip":"{{type}}","id":"{{id}}"}""";

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Zip(string id)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in new[] { ($"{id}.xml", "<Invoice/>"), ($"semnatura_{id}.xml", "<Signature>MF</Signature>") })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(buffer.ToArray()) };
    }

    private sealed record MessageRow(string Kind, long AnafId, byte Status, bool HasZip);

    private sealed record CompanyRow(DateTime InboxSyncedUntil, int InboxFailures, string? InboxLastError);
}
