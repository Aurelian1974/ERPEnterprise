using System.Text;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.EInvoices;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Trimiterea facturii pe baza reala (02.03, V5.6): emailul la validare (setarea firmei, InvoiceEmail sau emailul partenerului, oprit pe client), PDF-ul
/// atasat facturii, jurnalul trimiterilor cu EmailedAt/EmailTo, FacturaTrimisaEmail, trimiterea la cerere si manuala, PDF-ul in UBL (EInvoiceAttachPdf).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InvoiceSendingIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IViesClient, FakeVies>();
    }

    private async Task Settings(bool emailOnValidation, bool attachPdf)
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE sales.SalesSettings SET EmailOnValidation = @E, EInvoiceAttachPdf = @A WHERE CompanyId = @C; SELECT 1;",
            new { E = emailOnValidation, A = attachPdf, C = Database.CompanyId });
    }

    private async Task<SalesDocumentSaved> Draft(int partner)
    {
        var unit = await Query<int>("SELECT TOP (1) Id FROM core.UnitOfMeasure ORDER BY Id");
        var vat = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE Code = N'S21' ORDER BY ValidFrom DESC");
        return await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, "Servicii de consultanță", unit, 1m, 1000m, null, vat, null, null)], null, null));
    }

    private Task<int> Emails(long invoiceId) =>
        Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = 'Sales.Invoice' AND EntityId = @Id", new { Id = invoiceId });

    private Task<int> SentEvents(long invoiceId) =>
        Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%FacturaTrimisaEmail%' AND Payload LIKE N'%\"invoiceId\":' + CAST(@Id AS nvarchar(20)) + N',%'",
            new { Id = invoiceId });

    [Fact]
    public async Task Validation_emails_the_pdf_to_the_invoice_address_of_the_customer_and_records_the_send()
    {
        await Settings(emailOnValidation: true, attachPdf: false);
        var partner = await Database.CreatePartner("Email Validare SRL");
        await Query<int>("UPDATE core.Partner SET Email = N'contact@client.ro' WHERE Id = @P; SELECT 1;", new { P = partner });
        await Query<int>("""
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, InvoiceEmail, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'RON', N'facturi@client.ro', 1; SELECT 1;
            """, new { C = Database.CompanyId, P = partner });

        var draft = await Draft(partner);
        Assert.Equal("SALES_DOCUMENT_LOCKED", await Error(() => Send(new SendInvoiceEmail(draft.Id, SendChannel.Email, "x@client.ro"))));
        var state = await Send(new ValidateInvoice(draft.Id, draft.RowVersion));

        // Adresa de facturare a clientului are prioritate fata de emailul partenerului; versiunea intoarsa e cea de dupa trimitere.
        var header = (await Send(new GetInvoice(draft.Id))).Header;
        Assert.Equal(("facturi@client.ro", true), (header.EmailTo, header.EmailedAt is not null));
        Assert.Equal(header.RowVersion, state.RowVersion);
        Assert.Equal("facturi@client.ro", await Query<string>("SELECT ToAddress FROM core.EmailMessage WHERE EntityType = 'Sales.Invoice' AND EntityId = @Id",
            new { Id = draft.Id }));
        var pdfName = InvoiceFiles.PdfName(state.Number);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.EmailMessage AS m JOIN core.EmailMessageAttachment AS ma ON ma.EmailMessageId = m.Id
            JOIN core.Attachment AS a ON a.Id = ma.AttachmentId
            WHERE m.EntityType = 'Sales.Invoice' AND m.EntityId = @Id AND a.FileName = @Name AND a.EntityType = 'Sales.Invoice' AND a.EntityId = @Id
            """, new { Id = draft.Id, Name = pdfName }));
        var sends = await Send(new GetInvoiceSends(draft.Id));
        Assert.Equal((SendChannel.Email, "facturi@client.ro"), (sends.Single().Channel, sends.Single().Recipient));
        Assert.Equal(1, await SentEvents(draft.Id));

        // Predarea manuala: o trimitere noua pe canalul 3, fara email si fara sa schimbe adresa retinuta.
        await Send(new SendInvoiceEmail(draft.Id, SendChannel.Manual));
        Assert.Equal(2, (await Send(new GetInvoiceSends(draft.Id))).Count);
        Assert.Equal(1, await Emails(draft.Id));
        Assert.Equal("facturi@client.ro", (await Send(new GetInvoice(draft.Id))).Header.EmailTo);

        var pdf = await Send(new GetInvoicePdf(draft.Id));
        Assert.Equal((pdfName, "%PDF"), (pdf.FileName, Encoding.ASCII.GetString(pdf.Content, 0, 4)));
    }

    [Fact]
    public async Task A_customer_who_stopped_emails_or_has_no_address_is_not_emailed_and_is_sent_on_request()
    {
        await Settings(emailOnValidation: true, attachPdf: false);
        var stopped = await Database.CreatePartner("Fara Email Validare SRL");
        await Query<int>("UPDATE core.Partner SET Email = N'contact@oprit.ro' WHERE Id = @P; SELECT 1;", new { P = stopped });
        await Query<int>("""
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, EmailOnValidation, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'RON', 0, 1; SELECT 1;
            """, new { C = Database.CompanyId, P = stopped });
        var first = await Draft(stopped);
        await Send(new ValidateInvoice(first.Id, first.RowVersion));
        Assert.Equal(0, await Emails(first.Id));
        Assert.Null((await Send(new GetInvoice(first.Id))).Header.EmailedAt);

        // Fara nicio adresa: validarea trece, trimiterea pe email cere adresa, cu adresa data pleaca.
        var silent = await Database.CreatePartner("Fara Adresa SRL");
        await Query<int>("UPDATE core.Partner SET Email = NULL WHERE Id = @P; SELECT 1;", new { P = silent });
        var second = await Draft(silent);
        await Send(new ValidateInvoice(second.Id, second.RowVersion));
        Assert.Equal(0, await Emails(second.Id));
        Assert.Equal("SALES_CONTACT_INVALID", await Error(() => Send(new SendInvoiceEmail(second.Id, SendChannel.Email))));
        await Send(new SendInvoiceEmail(second.Id, SendChannel.Email, "contabilitate@client.ro"));
        Assert.Equal(("contabilitate@client.ro", 1, 1), ((await Send(new GetInvoice(second.Id))).Header.EmailTo, await Emails(second.Id), await SentEvents(second.Id)));

        // Setarea firmei oprita: nimic la validare, chiar daca partenerul are adresa.
        await Settings(emailOnValidation: false, attachPdf: false);
        var withAddress = await Database.CreatePartner("Setare Oprita SRL");
        await Query<int>("UPDATE core.Partner SET Email = N'contact@setare.ro' WHERE Id = @P; SELECT 1;", new { P = withAddress });
        var third = await Draft(withAddress);
        await Send(new ValidateInvoice(third.Id, third.RowVersion));
        Assert.Equal(0, await Emails(third.Id));
    }

    [Fact]
    public async Task With_einvoice_attach_pdf_the_submitted_xml_embeds_the_invoice_pdf()
    {
        await Settings(emailOnValidation: false, attachPdf: true);
        await Query<int>("UPDATE core.Company SET City = N'Sector 1' WHERE Id = @C; SELECT 1;", new { C = Database.CompanyId });
        var partner = await Database.CreatePartner("PDF in UBL SRL");
        var draft = await Draft(partner);
        var state = await Send(new ValidateInvoice(draft.Id, draft.RowVersion));
        Assert.Contains("<cac:AdditionalDocumentReference>", (await Send(new GetEInvoiceXml(draft.Id))).Xml, StringComparison.Ordinal);

        await Send(new SubmitEInvoice(draft.Id));
        var xml = (await Send(new GetEInvoiceSubmission(draft.Id, 1))).XmlContent;
        Assert.Contains("mimeCode=\"application/pdf\"", xml, StringComparison.Ordinal);
        Assert.Contains($"filename=\"{InvoiceFiles.PdfName(state.Number)}\"", xml, StringComparison.Ordinal);

        await Settings(emailOnValidation: false, attachPdf: false);
        Assert.DoesNotContain("AdditionalDocumentReference", (await Send(new GetEInvoiceXml(draft.Id))).Xml, StringComparison.Ordinal);
    }
}
