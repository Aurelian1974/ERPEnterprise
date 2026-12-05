using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// e-Factura emisa pe baza reala (02.03, V5.3, V5-A8): factura validata intra in coada; trimiterea pastreaza XML-ul incercarii; raspunsul de respingere
/// pastreaza mesajele; corectia adresei si a datelor nefiscale si retrimiterea pastreaza numarul; corectia cantitatii e refuzata (52550); dupa validarea ANAF
/// factura nu se mai retrimite (52551).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class EInvoiceIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A8")]
    public async Task A_rejected_invoice_is_corrected_and_resubmitted_with_the_same_number_until_anaf_validates_it()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE core.Company SET City = N'Sector 1' WHERE Id = @C; SELECT 1;", new { C = Database.CompanyId });
        var partner = await Database.CreatePartner("Asociatia Turistica Vladeasa");
        var unit = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        var draft = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Servicii de cazare", unit, 2m, 450m, null, vat, null, null)], null, null));
        var validated = await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        Assert.Equal(SalesEInvoiceStatus.ToSend, (await Send(new GetInvoice(draft.Id))).Header.EInvoiceStatus);

        // Partenerul din Bucuresti fara sector: verificarea locala opreste trimiterea (BR-RO-100); previzualizarea arata problema.
        await Query<int>("UPDATE core.Partner SET CountyCode = N'B', City = N'București' WHERE Id = @P; SELECT 1;", new { P = partner });
        Assert.Contains((await Send(new GetEInvoiceXml(draft.Id))).Errors, e => e.Contains("SECTOR1", StringComparison.Ordinal));
        Assert.Equal("SALES_EINV_LOCAL_INVALID", await Error(() => Send(new SubmitEInvoice(draft.Id))));
        await Query<int>("UPDATE core.Partner SET City = N'Sector 2' WHERE Id = @P; SELECT 1;", new { P = partner });

        // Prima incercare: XML-ul cu numarul facturii; incarcata manual, apoi respinsa de ANAF cu mesajul pastrat.
        var first = await Send(new SubmitEInvoice(draft.Id));
        Assert.Equal((SalesEInvoiceStatus.ToSend, (short)1), (first.Status, first.Attempt));
        var xml = await Send(new GetEInvoiceSubmission(draft.Id, 1));
        Assert.Contains($"<cbc:ID>{validated.Number}</cbc:ID>", xml.XmlContent, StringComparison.Ordinal);
        var index = Random.Shared.NextInt64(1_000_000, 9_000_000_000);
        Assert.Equal(SalesEInvoiceStatus.Sent, (await Send(new RecordEInvoiceResponse(draft.Id, SalesEInvoiceStatus.Sent, index))).Status);
        Assert.Equal("SALES_EINV_PENDING", await Error(() => Send(new SubmitEInvoice(draft.Id))));
        const string Message = "Adresa cumpărătorului: codul județului lipsește sau e invalid (regulă CIUS-RO)";
        await Send(new RecordEInvoiceResponse(draft.Id, SalesEInvoiceStatus.Rejected, Messages: [Message]));
        var invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal(SalesEInvoiceStatus.Rejected, invoice.Header.EInvoiceStatus);
        Assert.Equal(index, (await Send(new GetEInvoiceSubmissions(draft.Id)))[0].UploadIndex);
        Assert.Contains(await Send(new GetEInvoiceIssues()), i => i.InvoiceId == draft.Id && i.LastMessage == Message);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%FacturaEFacturaStare%' AND Payload LIKE '%' + @N + '%' AND Payload LIKE '%\"status\":4%'",
            new { N = validated.Number }));

        // Corectia: cantitatea e refuzata (se storneaza); referinta cumparatorului si codul la client se corecteaza, cu acelasi numar.
        var line = invoice.Lines[0];
        Assert.Equal("SALES_EINV_NOT_CORRECTABLE", await Error(() => Send(new CorrectEInvoice(draft.Id, null, [new EInvoiceLineCorrection(line.Id, null, Qty: 3m)],
            invoice.Header.RowVersion))));
        await Send(new CorrectEInvoice(draft.Id, "CTR-2026/14", [new EInvoiceLineCorrection(line.Id, "CAZ-01")], invoice.Header.RowVersion));

        // A doua incercare: acelasi numar si aceeasi data, cu datele corectate; validata de ANAF.
        var second = await Send(new SubmitEInvoice(draft.Id));
        Assert.Equal((short)2, second.Attempt);
        var resent = (await Send(new GetEInvoiceSubmission(draft.Id, 2))).XmlContent!;
        Assert.Contains($"<cbc:ID>{validated.Number}</cbc:ID>", resent, StringComparison.Ordinal);
        Assert.Contains("<cbc:BuyerReference>CTR-2026/14</cbc:BuyerReference>", resent, StringComparison.Ordinal);
        Assert.Contains("CAZ-01", resent, StringComparison.Ordinal);
        await Send(new RecordEInvoiceResponse(draft.Id, SalesEInvoiceStatus.Sent, index + 1));
        var valid = await Send(new RecordEInvoiceResponse(draft.Id, SalesEInvoiceStatus.Valid, DownloadId: 3_100_000_001, SignedXml: "<semnat/>"));
        Assert.Equal(SalesEInvoiceStatus.Valid, valid.Status);
        Assert.Equal((validated.Number, Today), ((await Send(new GetInvoice(draft.Id))).Header.Number, (await Send(new GetInvoice(draft.Id))).Header.DocDate));

        // Istoricul pastreaza incercarea respinsa cu mesajul; validata nu se mai retrimite si nu mai trece in alta stare.
        var history = await Send(new GetEInvoiceSubmissions(draft.Id));
        Assert.Equal([(2, SalesEInvoiceStatus.Valid), (1, SalesEInvoiceStatus.Rejected)], history.Select(h => ((int)h.Attempt, h.Status)));
        Assert.Equal([Message], history[1].Messages);
        Assert.Equal("SALES_EINV_ALREADY_VALID", await Error(() => Send(new SubmitEInvoice(draft.Id))));
        Assert.Equal("SALES_EINV_ALREADY_VALID", await Error(() => Send(new RecordEInvoiceResponse(draft.Id, SalesEInvoiceStatus.Rejected, Messages: ["x"]))));
        Assert.DoesNotContain(await Send(new GetEInvoiceIssues()), i => i.InvoiceId == draft.Id);
    }

    [Fact]
    public async Task An_unsent_invoice_past_its_deadline_becomes_late()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        var partner = await Database.CreatePartner("Termen Depasit SRL");
        var unit = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        var draft = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Consultanță", unit, 1m, 100m, null, vat, null, null)], null, null));
        await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        await Query<int>("UPDATE sales.SalesInvoice SET EInvoiceDeadline = DATEADD(DAY, -1, @T) WHERE Id = @Id; SELECT 1;",
            new { T = Today.ToDateTime(TimeOnly.MinValue), draft.Id });
        Assert.True(await Send(new MarkLateEInvoices(Today)) >= 1);
        Assert.Equal(SalesEInvoiceStatus.Late, (await Send(new GetInvoice(draft.Id))).Header.EInvoiceStatus);
        Assert.Contains(await Send(new GetEInvoiceIssues()), i => i.InvoiceId == draft.Id && i.Status == SalesEInvoiceStatus.Late);
    }
}
