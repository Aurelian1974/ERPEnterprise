using System.IO.Compression;
using System.Net;
using System.Text;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Inbox;
using Erp.Integrations.Contracts;
using Erp.Integrations.Domain;
using Microsoft.Extensions.DependencyInjection;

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
        var rows = await QueryList<MessageRow>("SELECT Kind, AnafId, Status, CAST(CASE WHEN ZipAttachmentId IS NULL THEN 0 ELSE 1 END AS bit) AS HasZip FROM intg.AnafMessage WHERE CompanyId = @Id AND AnafId < 3100 ORDER BY AnafId",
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
        Assert.Equal([3_001L, 3_002L], listed.Select(m => m.AnafId).Where(id => id < 3_100).Order());
        var file = await Send(new GetAnafMessageZip(listed.First(m => m.AnafId < 3_100).Id));
        Assert.Equal("application/zip", file.ContentType);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I5-A1")]
    public async Task The_spv_invoices_of_a_period_come_from_the_downloaded_zips_with_the_values_of_the_xml()
    {
        await Served();
        var invoices = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["3101"] = SpvInvoiceReaderTests.Invoice("Invoice", "380", "RON", Tax("21.00"), "FF 101", "2026-10-15"),
            ["3102"] = SpvInvoiceReaderTests.Invoice("CreditNote", "381", "RON", Tax("21.00"), "FF 102", "2026-10-31"),
            ["3103"] = SpvInvoiceReaderTests.Invoice("Invoice", "380", "RON", Tax("21.00"), "FF 103", "2026-11-01"),
            ["3104"] = SpvInvoiceReaderTests.Invoice("Invoice", "380", "RON", Tax("21.00"), "FV 104", "2026-10-20", "RO18547290", "RO14399840"),
        };
        Anaf.Respond(request =>
        {
            var query = request.RequestUri!.Query;
            return request.RequestUri.AbsolutePath switch
            {
                "/test/FCTEL/rest/listaMesajePaginatieFactura" when query.Contains("filtru=P", StringComparison.Ordinal) => Json($$"""
                    {"mesaje":[{{Message(3_101, "FACTURA PRIMITA")}},{{Message(3_102, "FACTURA PRIMITA")}},{{Message(3_103, "FACTURA PRIMITA")}},{{Message(3_104, "FACTURA PRIMITA")}}],"numar_total_pagini":1}
                    """),
                "/test/FCTEL/rest/listaMesajePaginatieFactura" => Json("""{"mesaje":[],"numar_total_pagini":1}"""),
                "/test/FCTEL/rest/descarcare" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(SpvInvoiceReaderTests.Zip(($"{query[4..]}.xml", invoices[query[4..]]), ($"semnatura_{query[4..]}.xml", "<Signature/>"))),
                },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });
        Assert.Null((await Send(new SyncAnafInboxNow())).Error);

        // Mesajul 3104 e factura emisa de firma, validata (T): sensul trimis are clientul ca partener.
        await Execute("UPDATE intg.AnafMessage SET Kind = 'T' WHERE CompanyId = @Id AND AnafId = 3104", new { Id = Database.CompanyId });

        await using var provider = Services(null, null);
        using var scope = provider.CreateScope();
        var spv = scope.ServiceProvider.GetRequiredService<IEInvoiceSpvQueries>();
        var received = await spv.ListAsync(Database.CompanyId, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), SpvDirection.Received, Ct);
        Assert.Equal(["FF 101", "FF 102"], received.Select(i => i.InvoiceNumber));
        Assert.Equal(("14399840", "Furnizor SRL", 3_101L, 121m), (received[0].PartnerFiscalCode, received[0].PartnerName, received[0].AnafId, received[0].TotalAmount));
        Assert.Equal((true, -21m), (received[1].IsCreditNote, received[1].VatAmount));
        var sent = Assert.Single(await spv.ListAsync(Database.CompanyId, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), SpvDirection.Sent, Ct));
        Assert.Equal(("FV 104", "14399840", SpvDirection.Sent), (sent.InvoiceNumber, sent.PartnerFiscalCode, sent.Direction));
        Assert.Empty(await spv.ListAsync(Database.OtherCompanyId, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), SpvDirection.Received, Ct));
    }

    private static string Tax(string amount) => $"""<cac:TaxTotal><cbc:TaxAmount currencyID="RON">{amount}</cbc:TaxAmount></cac:TaxTotal>""";

    /// <summary>Firma curenta deservita de o conexiune autorizata, cu descarcarea facturilor primite pornita.</summary>
    private async Task Served()
    {
        var connection = await Send(new SaveAnafConnection(null, "SPV " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-spv", "SECRET",
            Callback, null));
        var authorize = new Uri((await Send(new StartAnafAuthorization(connection.Id))).AuthorizeUrl);
        var state = Uri.UnescapeDataString(authorize.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("state=", StringComparison.Ordinal))[6..]);
        Anaf.RespondJson("""{"access_token":"ACCESS-SPV","refresh_token":"REFRESH-SPV","expires_in":7776000}""");
        await Send(new CompleteAnafAuthorization("CODE", state));
        // Firma poate fi deja deservita (alt test al clasei, aceeasi baza): salvarea cere versiunea randului.
        var version = (await QueryList<byte[]>("SELECT RowVersion FROM intg.AnafCompany WHERE CompanyId = @Id", new { Id = Database.CompanyId })).FirstOrDefault();
        await Send(new SaveAnafCompany(connection.Id, false, true, false, version));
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
