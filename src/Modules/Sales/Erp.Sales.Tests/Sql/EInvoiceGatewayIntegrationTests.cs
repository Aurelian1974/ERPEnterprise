using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using Erp.Core.Contracts;
using Erp.Integrations.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.EInvoices;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// e-Factura prin portul Integrarilor (02.14 4.3, decizia 3): cu portul pornit, validarea pune factura in coada in tranzactia ei; raspunsurile vin prin
/// EFacturaTrimisa/Validata/Respinsa/EroareTransmitere, pe incercarea care le-a cerut, idempotent.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class EInvoiceGatewayIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private readonly QueueGateway gateway = new();

    private readonly RecordingXmlTools tools = new();

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
        services.AddSingleton<IEInvoiceGateway>(gateway);
        services.AddSingleton<IEInvoiceXmlTools>(tools);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I4-A2")]
    [Trait("Criteriu", "02.03-V6")]
    public async Task Validate_at_anaf_sends_the_invoice_with_fact1_and_the_ubl_381_credit_note_with_fcn()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE core.Company SET City = N'Sector 1' WHERE Id = @C; SELECT 1;", new { C = Database.CompanyId });
        var partner = await Database.CreatePartner("Client Validare SRL");
        var unit = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        var draft = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Servicii", unit, 1m, 400m, null, vat, null, null)], null, null));
        await Send(new ValidateInvoice(draft.Id, draft.RowVersion));

        var invoice = await Send(new ValidateEInvoiceAtAnaf(draft.Id));
        Assert.True(invoice.IsValid);
        var (standard, xml) = tools.Calls.Last();
        Assert.Equal(EInvoiceStandard.Fact1, standard);
        Assert.Contains("<Invoice ", xml, StringComparison.Ordinal);

        // Stornarea: nota de credit UBL 381 (CreditNote) merge la validatorul FCN; mesajele ANAF se intorc asa cum sunt.
        var reason = await Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = @Code", new { Code = "EROARE" });
        var reversal = await Send(new ReverseAndReinvoice(draft.Id, reason, "Validare FCN"));
        tools.Reply = new EInvoiceValidation(false, ["E: [BR-CO-15] total"]);
        var credit = await Send(new ValidateEInvoiceAtAnaf(reversal.CreditNoteId));
        Assert.Equal(["E: [BR-CO-15] total"], credit.Messages);
        (standard, xml) = tools.Calls.Last();
        Assert.Equal(EInvoiceStandard.Fcn, standard);
        Assert.Contains("<CreditNote ", xml, StringComparison.Ordinal);
        Assert.Contains(">381</cbc:CreditNoteTypeCode>", xml, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I2-A1")]
    public async Task Validation_queues_the_invoice_and_the_integration_events_drive_its_status()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE core.Company SET City = N'Sector 1' WHERE Id = @C; SELECT 1;", new { C = Database.CompanyId });
        var partner = await Database.CreatePartner("Client Coada SRL");
        var unit = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        var draft = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Servicii", unit, 1m, 250m, null, vat, null, null)], null, null));

        // Validarea: prima incercare intra in coada prin port (fara index), factura ramane „De trimis”, versiunea intoarsa e cea curenta.
        var validated = await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        var call = Assert.Single(gateway.Calls);
        Assert.Equal((draft.Id, (short)1, "380", validated.Number), (call.Document.InvoiceId, call.Attempt, call.Document.InvoiceTypeCode, call.Document.Number));
        Assert.Contains($"<cbc:ID>{validated.Number}</cbc:ID>", call.Xml, StringComparison.Ordinal);
        var invoice = await Send(new GetInvoice(draft.Id));
        Assert.Equal(SalesEInvoiceStatus.ToSend, invoice.Header.EInvoiceStatus);
        Assert.Equal(invoice.Header.RowVersion, validated.RowVersion);

        // Incarcata, apoi respinsa: starea urmeaza incercarea 1; acelasi eveniment de doua ori nu schimba nimic; alt modul sursa se ignora.
        var first = gateway.Calls.Single().RequestId;
        await Consume(new EFacturaTrimisa(first, SalesModule.Code, draft.Id, 1, 71_000_001));
        await Consume(new EFacturaTrimisa(first, SalesModule.Code, draft.Id, 1, 71_000_001));
        await Consume(new EFacturaTrimisa(first, "Purchasing", draft.Id, 1, 71_999_999));
        Assert.Equal((SalesEInvoiceStatus.Sent, 71_000_001L), await Status(draft.Id));
        await Consume(new EFacturaRespinsa(first, SalesModule.Code, draft.Id, 1, 71_000_001, ["E: [BR-RO-100] adresa"], null));
        Assert.Equal(SalesEInvoiceStatus.Rejected, (await Status(draft.Id)).Status);
        Assert.Equal(["E: [BR-RO-100] adresa"], (await Send(new GetEInvoiceSubmissions(draft.Id)))[0].Messages);

        // Retrimiterea: incercarea 2 tot prin port; eroarea de transmitere, apoi incarcarea si validarea cu semnatura MF atasata facturii.
        var resent = await Send(new SubmitEInvoice(draft.Id));
        Assert.Equal((SalesEInvoiceStatus.ToSend, (short)2), (resent.Status, resent.Attempt));
        var second = gateway.Calls.Last();
        Assert.Equal((short)2, second.Attempt);
        await Consume(new EFacturaEroareTransmitere(second.RequestId, SalesModule.Code, draft.Id, 2, "Timeout", 1, false));
        Assert.Equal(SalesEInvoiceStatus.TransmissionError, (await Status(draft.Id)).Status);
        await Consume(new EFacturaTrimisa(second.RequestId, SalesModule.Code, draft.Id, 2, 71_000_002));
        var zip = 0;
        await InTransaction(async sp =>
        {
            using var content = new MemoryStream(Zip(("71000002.xml", "<Invoice/>"), ("semnatura_71000002.xml", "<Signature>MF</Signature>")));
            zip = await sp.GetRequiredService<IAttachmentStore>().SaveAsync("Intg.AnafMessage", 1, "3100000002.zip", "application/zip", content, Ct);
        });
        await Consume(new EFacturaValidata(second.RequestId, SalesModule.Code, draft.Id, 2, 71_000_002, 3_100_000_002, zip));
        Assert.Equal((SalesEInvoiceStatus.Valid, 71_000_002L), await Status(draft.Id));
        var history = await Send(new GetEInvoiceSubmissions(draft.Id));
        Assert.Equal([(2, SalesEInvoiceStatus.Valid), (1, SalesEInvoiceStatus.Rejected)], history.Select(h => ((int)h.Attempt, h.Status)));
        Assert.Equal(3_100_000_002, history[0].DownloadId);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Attachment WHERE EntityType = N'Sales.Invoice' AND EntityId = @Id AND FileName LIKE N'%semnat_ANAF.xml'",
            new { draft.Id }));
    }

    private Task Consume<T>(T evt) where T : IntegrationEvent => InTransaction(sp =>
    {
        var responses = sp.GetRequiredService<EInvoiceResponses>();
        return evt switch
        {
            EFacturaTrimisa e => ActivatorUtilities.CreateInstance<SaveEInvoiceUploaded>(sp).HandleAsync(e, Ct),
            EFacturaValidata e => ActivatorUtilities.CreateInstance<SaveEInvoiceValidated>(sp).HandleAsync(e, Ct),
            EFacturaRespinsa e => ActivatorUtilities.CreateInstance<SaveEInvoiceRejected>(sp).HandleAsync(e, Ct),
            EFacturaEroareTransmitere e => ActivatorUtilities.CreateInstance<SaveEInvoiceTransmissionError>(sp).HandleAsync(e, Ct),
            _ => throw new NotSupportedException(),
        };
    });

    private async Task<(SalesEInvoiceStatus Status, long? UploadIndex)> Status(long id)
    {
        var header = (await Send(new GetInvoice(id))).Header;
        return (header.EInvoiceStatus, (await Send(new GetEInvoiceSubmissions(id)))[0].UploadIndex);
    }

    private static byte[] Zip(params (string Name, string Content)[] files)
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

        return buffer.ToArray();
    }

    /// <summary>Validatorul ANAF in test: pastreaza standardul si XML-ul, raspunde cu Reply.</summary>
    private sealed class RecordingXmlTools : IEInvoiceXmlTools
    {
        public ConcurrentQueue<(EInvoiceStandard Standard, string Xml)> Calls { get; } = new();

        public EInvoiceValidation Reply { get; set; } = new(true, []);

        public Task<EInvoiceValidation> ValidateAsync(EInvoiceStandard standard, string xml, CancellationToken ct)
        {
            Calls.Enqueue((standard, xml));
            return Task.FromResult(Reply);
        }

        public Task<byte[]> ToPdfAsync(EInvoiceStandard standard, string xml, bool validate, CancellationToken ct) => throw new NotSupportedException();
    }

    /// <summary>Portul Integrarilor in test: pornit, pune cererea „in coada” (fara index) si pastreaza apelurile.</summary>
    private sealed class QueueGateway : IEInvoiceGateway
    {
        public ConcurrentQueue<(EInvoiceDocumentDto Document, string Xml, short Attempt, Guid RequestId)> Calls { get; } = new();

        public Task<bool> IsEnabledAsync(int companyId, CancellationToken ct) => Task.FromResult(true);

        public Task<EInvoiceUploadResult> SubmitAsync(EInvoiceDocumentDto document, string xml, short attempt, CancellationToken ct)
        {
            var id = Guid.NewGuid();
            Calls.Enqueue((document, xml, attempt, id));
            return Task.FromResult(new EInvoiceUploadResult(null, id));
        }
    }
}
