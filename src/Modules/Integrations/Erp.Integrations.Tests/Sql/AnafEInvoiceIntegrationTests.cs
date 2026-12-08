using System.IO.Compression;
using System.Net;
using System.Text;
using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.EInvoices;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.EInvoices;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.Integrations.Tests.Sql;

/// <summary>e-Factura emisa (02.14, I2): coada in tranzactia Vanzarilor, incarcarea, starea, timeout-ul si concurenta joburilor.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AnafEInvoiceIntegrationTests(IntegrationsDatabase database) : IntegrationsTestBase(database), IClassFixture<IntegrationsDatabase>
{
    private const string Callback = "https://erp.exemplu.ro/api/integrations/anaf/callback";

    private const string Xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Invoice>factura</Invoice>";

    [Fact]
    [Trait("Criteriu", "02.14-I2-A1")]
    public async Task The_request_is_queued_in_the_callers_transaction_without_calling_anaf()
    {
        await Served();
        var rolledBack = await SubmitInTransaction(Document(9101, "380"), commit: false);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = rolledBack }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Attachment WHERE FileName = @Name", new { Name = $"{rolledBack}.xml" }));

        var committed = await SubmitInTransaction(Document(9102, "381"), commit: true);
        var row = await Query<RequestRow>("""
            SELECT Kind, Status, Endpoint, SourceModule, SourceDocumentType, SourceDocumentId, SourceAttempt, BuyerCif,
                   CAST(CASE WHEN PayloadAttachmentId IS NULL THEN 0 ELSE 1 END AS bit) AS HasPayload
            FROM intg.AnafRequest WHERE RequestId = @Id
            """, new { Id = committed });
        Assert.Equal(new RequestRow(2, 1, "FCTEL/rest/upload?standard=CN&cif=18547290", "Sales", "Sales.Invoice", 9102, 1, "14399840", true), row);
        Assert.Empty(Anaf.Requests);

        // O cerere incarcata blocheaza retrimiterea aceluiasi document (rezultatul ANAF e in asteptare); una din coada e inlocuita.
        await Execute("UPDATE intg.AnafRequest SET Status = 2, UploadIndex = 777001 WHERE RequestId = @Id", new { Id = committed });
        Assert.Equal(55101, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => SubmitInTransaction(Document(9102, "381"), true))).Number);
        var first = await SubmitInTransaction(Document(9103, "380"), commit: true);
        await SubmitInTransaction(Document(9103, "380") with { Number = "FA-9103" }, commit: true, attempt: 2);
        Assert.Equal(6, await Query<byte>("SELECT Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = first }));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I2-A2")]
    public async Task The_jobs_upload_then_download_the_answer_and_publish_the_sales_events()
    {
        await Served();
        var credit = await SubmitInTransaction(Document(9201, "381"), commit: true);
        var foreign = await SubmitInTransaction(Document(9202, "380", country: "DE", vatId: "DE123456789"), commit: true);
        var uploads = 0;
        Anaf.Respond(request => request.RequestUri!.AbsolutePath switch
        {
            "/test/FCTEL/rest/upload" => Ok($"""<header xmlns="mfp:anaf:dgti:spv:respUploadFisier:v1" ExecutionStatus="0" index_incarcare="{5_000_920_1 + uploads++}"/>"""),
            "/test/FCTEL/rest/stareMesaj" => request.RequestUri.Query.Contains("50009201", StringComparison.Ordinal)
                ? Ok("""<header xmlns="mfp:anaf:dgti:efactura:stareMesajFactura:v1" stare="ok" id_descarcare="9200001"/>""")
                : Ok("""<header xmlns="mfp:anaf:dgti:efactura:stareMesajFactura:v1" stare="nok" id_descarcare="9200002"/>"""),
            "/test/FCTEL/rest/descarcare" => Zip(request.RequestUri.Query.Contains("9200001", StringComparison.Ordinal)
                ? [("50009201.xml", "<Invoice/>"), ("semnatura_50009201.xml", "<Signature>MF</Signature>")]
                : [("50009202.xml", """<header xmlns="mfp:anaf:dgti:efactura:raspunsErori:v1"><Error errorMessage="E: [BR-RO-100] cod judet invalid"/></header>""")]),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });

        Assert.Equal(2, await Jobs().SendAsync(Ct));
        var calls = Anaf.Requests.Select(r => r.Uri.PathAndQuery).ToList();
        Assert.Contains("/test/FCTEL/rest/upload?standard=CN&cif=18547290", calls);
        Assert.Contains("/test/FCTEL/rest/upload?standard=UBL&cif=18547290&extern=DA", calls);
        Assert.All(Anaf.Requests, r => Assert.Equal(Xml, r.Body));
        Assert.Equal(2, await Events("EFacturaTrimisa", credit, foreign));
        Assert.Equal(50009201, await Query<long>("SELECT UploadIndex FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = credit }));

        // Starea se cere dupa un minut; aici imediat.
        await Execute("UPDATE intg.AnafRequest SET NextAttemptAt = DATEADD(MINUTE, -5, SYSUTCDATETIME()) WHERE RequestId IN (@A, @B)", new { A = credit, B = foreign });
        Assert.Equal(2, await Jobs().StatusAsync(Ct));
        Assert.Equal(3, await Query<byte>("SELECT Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = credit }));
        Assert.Equal(4, await Query<byte>("SELECT Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = foreign }));
        Assert.Equal(1, await Events("EFacturaValidata", credit));
        Assert.Equal(1, await Events("EFacturaRespinsa", foreign));
        Assert.Contains("BR-RO-100", await Query<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%EFacturaRespinsa%' AND Payload LIKE N'%' + @Id + N'%'",
            new { Id = foreign.ToString() }), StringComparison.Ordinal);
        var message = await Query<MessageRow>("""
            SELECT m.Kind, m.AnafId, m.Status, a.FileName, a.ContentType FROM intg.AnafRequest AS r
            JOIN intg.AnafMessage AS m ON m.Id = r.ResponseMessageId JOIN core.Attachment AS a ON a.Id = m.ZipAttachmentId
            WHERE r.RequestId = @Id
            """, new { Id = credit });
        Assert.Equal(new MessageRow("T", 9200001, 2, "9200001.zip", "application/zip"), message);

        // A doua rulare nu mai gaseste nimic: starile finale nu se mai schimba, evenimentele nu se dubleaza.
        var before = Anaf.Requests.Count;
        Assert.Equal(0, await Jobs().StatusAsync(Ct));
        Assert.Equal(before, Anaf.Requests.Count);
        Assert.Equal(1, await Events("EFacturaValidata", credit));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I2-A3")]
    public async Task After_a_timeout_the_message_list_is_checked_before_uploading_again()
    {
        await Served();
        var request = await SubmitInTransaction(Document(9301, "380"), commit: true);
        Anaf.Respond(_ => new HttpResponseMessage(HttpStatusCode.GatewayTimeout));
        Assert.Equal(1, await Jobs().SendAsync(Ct));
        // Un 5xx dupa trimiterea corpului nu se reia orb: o singura incarcare, rezultat necunoscut, eroarea de transmitere publicata o data.
        Assert.Single(Anaf.Requests);
        var failed = await Query<FailureRow>("SELECT Status, Attempts, UploadOutcomeUnknown FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = request });
        Assert.Equal(new FailureRow(5, 1, true), failed);
        Assert.Equal(1, await Events("EFacturaEroareTransmitere", request));

        Anaf.Requests.Clear();
        Anaf.Respond(r => r.RequestUri!.AbsolutePath.EndsWith("listaMesajePaginatieFactura", StringComparison.Ordinal) && r.RequestUri.Query.Contains("filtru=T", StringComparison.Ordinal)
            ? Json("""
                {"mesaje":[
                  {"data_creare":"202612081015","cif":"18547290","id_solicitare":"777777","detalii":"Factura cu id_incarcare=777777 emisa de cif_emitent=18547290 pentru cif_beneficiar=99999999","tip":"FACTURA TRIMISA","id":"3001"},
                  {"data_creare":"202612081016","cif":"18547290","id_solicitare":"50009301","detalii":"Factura cu id_incarcare=50009301 emisa de cif_emitent=18547290 pentru cif_beneficiar=14399840","tip":"FACTURA TRIMISA","id":"3002","cif_emitent":"18547290","cif_beneficiar":"14399840"}],
                 "numar_total_pagini":1}
                """)
            : Json("""{"eroare":"Nu exista mesaje in intervalul selectat","titlu":"Lista Mesaje"}"""));
        await Execute("UPDATE intg.AnafRequest SET NextAttemptAt = DATEADD(MINUTE, -5, SYSUTCDATETIME()) WHERE RequestId = @Id", new { Id = request });
        Assert.Equal(1, await Jobs().SendAsync(Ct));

        // Mesajul cu acelasi cumparator a fost gasit: indexul se leaga, fara reincarcare.
        Assert.DoesNotContain(Anaf.Requests, r => r.Uri.AbsolutePath.EndsWith("/upload", StringComparison.Ordinal));
        Assert.Contains(Anaf.Requests, r => r.Uri.Query.Contains("cif=18547290", StringComparison.Ordinal) && r.Uri.Query.Contains("filtru=T", StringComparison.Ordinal));
        Assert.Equal((byte)2, await Query<byte>("SELECT Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = request }));
        Assert.Equal(50009301, await Query<long>("SELECT UploadIndex FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = request }));
        Assert.Equal(1, await Events("EFacturaTrimisa", request));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I2-A4")]
    public async Task Two_job_instances_never_take_the_same_request()
    {
        await Served();
        var ids = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            ids.Add(await SubmitInTransaction(Document(9401 + i, "380"), commit: true));
        }

        await using var provider = WorkerServices();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var now = DateTime.UtcNow;
        var a = first.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var b = second.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await a.BeginAsync(Ct);
        await b.BeginAsync(Ct);
        // Primul job a luat cererile si nu a confirmat inca; al doilea sare randurile blocate (READPAST) in loc sa le ia sau sa astepte.
        var takenByA = await first.ServiceProvider.GetRequiredService<IAnafRequestStore>().ClaimAsync(AnafRequestPhase.Upload, AnafRequestKind.EInvoice,
            AnafRequestKind.EInvoiceCreditNote, now, now.AddMinutes(10), 3, Ct);
        var takenByB = await second.ServiceProvider.GetRequiredService<IAnafRequestStore>().ClaimAsync(AnafRequestPhase.Upload, AnafRequestKind.EInvoice,
            AnafRequestKind.EInvoiceCreditNote, now, now.AddMinutes(10), 50, Ct);
        await a.CommitAsync(Ct);
        await b.CommitAsync(Ct);

        Assert.Equal(3, takenByA.Count);
        Assert.Equal(3, takenByB.Count);
        Assert.Empty(takenByA.Select(r => r.Id).Intersect(takenByB.Select(r => r.Id)));
        Assert.Equal(ids.Order(), takenByA.Concat(takenByB).Select(r => r.RequestId).Order());

        // Dupa confirmare, cererile luate au scadenta-lease: o a treia rulare nu le mai vede.
        using var third = provider.CreateScope();
        Assert.Empty(await third.ServiceProvider.GetRequiredService<IAnafRequestStore>().ClaimAsync(AnafRequestPhase.Upload, AnafRequestKind.EInvoice,
            AnafRequestKind.EInvoiceCreditNote, now, now.AddMinutes(10), 50, Ct));
    }

    [Fact]
    public async Task The_gateway_is_off_without_the_service_or_with_an_expired_connection()
    {
        await Served();
        Assert.True(await Enabled(Database.CompanyId));
        Assert.False(await Enabled(Database.OtherCompanyId));
        await Execute("UPDATE intg.AnafConnection SET Status = 4 WHERE Id = (SELECT ConnectionId FROM intg.AnafCompany WHERE CompanyId = @Id)",
            new { Id = Database.CompanyId });
        try
        {
            Assert.False(await Enabled(Database.CompanyId));
        }
        finally
        {
            await Execute("UPDATE intg.AnafConnection SET Status = 2 WHERE Id = (SELECT ConnectionId FROM intg.AnafCompany WHERE CompanyId = @Id)",
                new { Id = Database.CompanyId });
        }
    }

    // ---------- Pregatire ----------

    /// <summary>Firma curenta deservita de o conexiune autorizata, cu e-Factura pornita; cererile ramase din testele anterioare se inchid.</summary>
    private async Task Served()
    {
        await Execute("UPDATE intg.AnafRequest SET Status = 6, NextAttemptAt = NULL WHERE Status IN (1, 2, 5)");
        if (await Query<int>("SELECT COUNT(*) FROM intg.AnafCompany WHERE CompanyId = @Id", new { Id = Database.CompanyId }) > 0)
        {
            return;
        }

        var connection = await Send(new SaveAnafConnection(null, "e-Factura " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-ef", "SECRET",
            Callback, null));
        var authorize = new Uri((await Send(new StartAnafAuthorization(connection.Id))).AuthorizeUrl);
        var state = Uri.UnescapeDataString(authorize.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("state=", StringComparison.Ordinal))[6..]);
        Anaf.RespondJson("""{"access_token":"ACCESS-EF","refresh_token":"REFRESH-EF","expires_in":7776000}""");
        await Send(new CompleteAnafAuthorization("CODE", state));
        await Send(new SaveAnafCompany(connection.Id, true, false, false, null));
        Anaf.Requests.Clear();
    }

    private async Task<Guid> SubmitInTransaction(EInvoiceDocumentDto document, bool commit, short attempt = 1)
    {
        await using var provider = Services(null, null);
        using var scope = provider.CreateScope();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await unit.BeginAsync(Ct);
        try
        {
            var result = await scope.ServiceProvider.GetRequiredService<IEInvoiceGateway>().SubmitAsync(document, Xml, attempt, Ct);
            Assert.Null(result.UploadIndex);
            if (commit)
            {
                await unit.CommitAsync(Ct);
            }
            else
            {
                await unit.RollbackAsync(Ct);
            }

            return result.RequestId!.Value;
        }
        catch
        {
            await unit.RollbackAsync(Ct);
            throw;
        }
    }

    private async Task<bool> Enabled(int companyId)
    {
        await using var provider = Services(null, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IEInvoiceGateway>().IsEnabledAsync(companyId, Ct);
    }

    private AnafEInvoiceJobs Jobs()
    {
        var provider = WorkerServices();
        return new AnafEInvoiceJobs(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<AnafEInvoiceJobs>.Instance);
    }

    private Task<int> Events(string type, params Guid[] requests) =>
        Query<int>($"SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%{type}%' AND ({string.Join(" OR ", requests.Select(r => $"Payload LIKE N'%{r}%'"))})");

    private EInvoiceDocumentDto Document(long invoiceId, string typeCode, string country = "RO", string? vatId = "RO14399840") =>
        new(Database.CompanyId, "Sales", invoiceId, typeCode, $"FA-{invoiceId}", new DateOnly(2026, 12, 8), null, null, "RON", null, 19m,
            new EInvoicePartyDto("Exemplu Distribuție SRL", "RO18547290", "18547290", null, "București", null, "RO-B", "RO", null, null),
            new EInvoicePartyDto("Client SRL", vatId, null, null, "Oraș", null, null, country, null, null), null, null, null, null, null, [], [], [], "30", null, []);

    private static HttpResponseMessage Ok(string xml) => new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "application/xml") };

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Zip((string Name, string Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(buffer.ToArray()) };
    }

    private sealed record RequestRow(byte Kind, byte Status, string Endpoint, string SourceModule, string SourceDocumentType, long SourceDocumentId,
        short SourceAttempt, string? BuyerCif, bool HasPayload);

    private sealed record MessageRow(string Kind, long AnafId, byte Status, string FileName, string ContentType);

    private sealed record FailureRow(byte Status, int Attempts, bool UploadOutcomeUnknown);
}
