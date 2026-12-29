using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Periods;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Import;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// TVA-ul de import de la declarația vamală până la închiderea lunii (R211; 02.04 A6 4.2, 02.02 C4 3.1-3.4): nota DVI-ului, rândurile din jurnalul de cumpărări,
/// rândurile din D300 și pasul VAT_CLOSING (4427 și 4426 față de D300). Firma și luna sunt ale clasei, deci fiecare test verifică și ce au lăsat celelalte.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.02-C4-A2")]
[Trait("Criteriu", "02.04-A6-A16")]
public sealed class CustomsVatRegisterIntegrationTests(PurchasingDatabase database) : InvoiceAccountingTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static int mrnSequence;

    /// <summary>Evenimentele deja date consumatorilor: în aplicație, inbox-ul le dă o singură dată.</summary>
    private readonly HashSet<Guid> handled = [];

    private sealed record RegisterRow(string Document, string Type, string Rate, decimal Base, decimal Vat);

    private sealed record FormRow(string RowCode, decimal Base, decimal Vat);

    /// <summary>O linie de 1.000 lei (10 × 25 USD la cursul 4) din declarație: codul NC8, taxa vamală, cota și, dacă vama a scris altul, TVA-ul.</summary>
    private sealed record Goods(string Cn, decimal Duty, decimal VatRate, decimal? Vat = null);

    [Theory]
    [InlineData(ImportVatPaymentMode.PaidAtCustoms)]
    [InlineData(ImportVatPaymentMode.DeferralCertificate)]
    public async Task The_import_vat_reaches_the_register_and_the_return_once_with_the_base_of_the_declaration(ImportVatPaymentMode mode)
    {
        // În vamă 1.000 lei, taxa 100, baza TVA 1.100, TVA 21% = 231; factura furnizorului are aceeași marfă, 1.000 lei, fără TVA.
        var (dvi, invoice) = await Declaration(mode, new Goods("39191080", 100m, 21m));
        await Send(new ValidateCustomsDeclaration(dvi.Header.Id));
        await PostCustoms(dvi.Header.Id);

        var paid = mode == ImportVatPaymentMode.PaidAtCustoms;
        Assert.Equal(paid ? [("408", 100m), ("4426", 231m), ("446", -331m)] : [("408", 100m), ("4426", 231m), ("4427", -231m), ("446", -100m)],
            await Entry(dvi.Header.Id));
        Assert.Equal([new("DVI", paid ? "A-IMP-S21" : "A-IMP-AM", "S21", 1100m, 231m), new("FF", "A-IMP", "S21", 1000m, 0m)], await Register(dvi.Header.Id, invoice));
        Assert.Equal(paid ? [new("24", 1100m, 231m)] : [new("7", 1100m, 231m), new("22", 1100m, 231m)], await Form(dvi.Header.Id, invoice));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task Each_rate_and_the_exempt_goods_have_their_own_row_and_the_reversal_takes_them_all_back()
    {
        // Linia scutită: vama a scris TVA 0, iar cota propusă de pe factură a rămas 21%.
        var (dvi, invoice) = await Declaration(ImportVatPaymentMode.PaidAtCustoms, new Goods("39191080", 100m, 21m), new Goods("84212100", 0m, 11m), new Goods("48191000", 50m, 21m, 0m));
        var id = dvi.Header.Id;
        await Send(new ValidateCustomsDeclaration(id));
        await PostCustoms(id);

        RegisterRow supplier = new("FF", "A-IMP", "S21", 3000m, 0m);
        Assert.Equal([new("DVI", "A-IMP-E", "E0", 1050m, 0m), new("DVI", "A-IMP-S11", "R11", 1000m, 110m), new("DVI", "A-IMP-S21", "S21", 1100m, 231m), supplier],
            await Register(id, invoice));
        Assert.Equal([new("24", 1100m, 231m), new("25", 1000m, 110m), new("30", 1050m, 0m)], await Form(id, invoice));
        await AssertVatClosingMatches();

        await Send(new ReverseCustomsDeclaration(id));
        await PostCustoms(id);
        Assert.Empty(await Entry(id));
        Assert.Equal([new("DVI", "A-IMP-E", "E0", 0m, 0m), new("DVI", "A-IMP-S11", "R11", 0m, 0m), new("DVI", "A-IMP-S21", "S21", 0m, 0m), supplier], await Register(id, invoice));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task An_exempt_import_without_customs_duties_has_no_entry_but_its_base_is_in_the_register_until_it_is_reversed()
    {
        var (dvi, invoice) = await Declaration(ImportVatPaymentMode.DeferralCertificate, new Goods("39191080", 0m, 0m));
        var id = dvi.Header.Id;
        await Send(new ValidateCustomsDeclaration(id));
        await PostCustoms(id);

        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @id", new { type = Dvi, id }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE SourceDocumentType = @type AND SourceDocumentId = @id", new { type = Dvi, id }));
        Assert.Equal([new("DVI", "A-IMP-E", "E0", 1000m, 0m), new("FF", "A-IMP", "S21", 1000m, 0m)], await Register(id, invoice));
        Assert.Equal([new("30", 1000m, 0m)], await Form(id, invoice));
        await AssertVatClosingMatches();

        await Send(new ReverseCustomsDeclaration(id));
        await PostCustoms(id);
        Assert.Equal([1000m, -1000m], await QueryList<decimal>("SELECT BaseRon FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @id ORDER BY Id",
            new { type = Dvi, id }));
    }

    [Fact]
    public async Task Vat_at_a_rate_not_in_force_on_the_declaration_date_is_refused_until_the_rate_is_corrected()
    {
        var (dvi, invoice) = await Declaration(ImportVatPaymentMode.PaidAtCustoms, new Goods("39191080", 0m, 20m));
        var id = dvi.Header.Id;
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateCustomsDeclaration(id)));
        Assert.Equal((ImportErrorCodes.CustomsVatRateInvalid, ErpErrorKind.Validation), (refused.Code, refused.Kind));
        Assert.Contains("20% nu e o cotă de TVA în vigoare", refused.Message, StringComparison.Ordinal);

        // Cota 19% nu mai e în vigoare din 01.08.2025, iar TVA-ul pe cota 0 nu are cotă.
        await Save(dvi.Header.Id, new Goods("39191080", 0m, 19m));
        Assert.Equal(ImportErrorCodes.CustomsVatRateInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateCustomsDeclaration(id)))).Code);
        await Save(dvi.Header.Id, new Goods("39191080", 0m, 0m, 10m));
        Assert.Equal(ImportErrorCodes.CustomsVatRateInvalid, (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateCustomsDeclaration(id)))).Code);

        await Save(dvi.Header.Id, new Goods("39191080", 0m, 21m));
        await Send(new ValidateCustomsDeclaration(id));
        await PostCustoms(id);
        Assert.Equal([new("DVI", "A-IMP-S21", "S21", 1000m, 210m), new("FF", "A-IMP", "S21", 1000m, 0m)], await Register(id, invoice));
    }

    [Fact]
    public async Task The_event_of_an_exempt_import_sent_by_an_older_version_waits_in_the_queue_with_its_reason()
    {
        // Versiunea veche nu trimitea rândurile de TVA; importul scutit și fără taxe nu avea nici sume de contat, deci evenimentul lui e gol.
        var (dvi, _) = await Declaration(ImportVatPaymentMode.PaidAtCustoms, new Goods("39191080", 0m, 0m));
        var id = dvi.Header.Id;
        await Send(new ValidateCustomsDeclaration(id));
        await PostCustoms(id, evt => evt with { Accounting = evt.Accounting! with { InvoiceVatLines = null } });

        Assert.StartsWith("Declarația vamală a fost trimisă de Achiziții fără TVA-ul", await Query<string>(
            "SELECT Details FROM fin.PostingQueue WHERE SourceDocumentType = @type AND SourceDocumentId = @id AND Status = 1 AND Reason = 7", new { type = Dvi, id }), StringComparison.Ordinal);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @id", new { type = Dvi, id }));
    }

    [Fact]
    public async Task A_declaration_held_in_the_queue_is_reversed_and_registered_again_with_the_same_mrn()
    {
        // Îndrumarea din „De contat”, pas cu pas: DVI-ul trimis de versiunea veche se stornează, se înregistrează din nou, apoi rândul lui se ignoră.
        var goods = new Goods("39191080", 100m, 21m);
        var (dvi, invoice) = await Declaration(ImportVatPaymentMode.PaidAtCustoms, goods);
        var old = dvi.Header.Id;
        Task<CustomsSaved> Again() => Send(new GenerateCustomsDeclaration(invoice, dvi.Header.Mrn, Today, 4m, ImportVatPaymentMode.PaidAtCustoms));
        Assert.Equal(ImportErrorCodes.MrnDuplicate, (await Assert.ThrowsAnyAsync<ErpException>(Again)).Code);
        await Send(new ValidateCustomsDeclaration(old));
        await PostCustoms(old, evt => evt with { Accounting = evt.Accounting! with { InvoiceVatLines = null } });
        Assert.Equal(ImportErrorCodes.MrnDuplicate, (await Assert.ThrowsAnyAsync<ErpException>(Again)).Code);

        await Send(new ReverseCustomsDeclaration(old));
        await PostCustoms(old);
        var id = (await Again()).Id;
        await Save(id, goods);
        await Send(new ValidateCustomsDeclaration(id));
        await PostCustoms(id);

        var waiting = await QueryList<(string EventType, long Id, byte[] RowVersion)>(
            "SELECT EventType, Id, RowVersion FROM fin.PostingQueue WHERE SourceDocumentType = @type AND SourceDocumentId = @old AND Status = 1 ORDER BY EventType", new { type = Dvi, old });
        Assert.Equal(["DVIStornat", "DVIValidat"], waiting.Select(w => w.EventType));
        await InTransaction(sp => sp.GetRequiredService<IPostingStore>().IgnoreAsync(Database.CompanyId, waiting[1].Id, "Înregistrată din nou", waiting[1].RowVersion, Database.AdminId, Ct));
        await InTransaction(async sp =>
        {
            var reversal = Assert.Single(await sp.GetRequiredService<IPostingStore>().DueAsync(new QueueFilter(Database.CompanyId, waiting[0].Id, null), Ct));
            var outcome = await sp.GetRequiredService<PostingService>().RetryAsync(reversal, Ct);
            Assert.Equal((false, null), (outcome.Posted, outcome.Reason));
        });
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE SourceDocumentType = @type AND SourceDocumentId IN (@old, @id) AND Status = 1", new { type = Dvi, old, id }));

        Assert.Empty(await Entry(old));
        Assert.Equal([("408", 100m), ("4426", 231m), ("446", -331m)], await Entry(id));
        RegisterRow supplier = new("FF", "A-IMP", "S21", 1000m, 0m);
        Assert.Equal([supplier], await Register(old, invoice));
        Assert.Equal([new("DVI", "A-IMP-S21", "S21", 1100m, 231m), supplier], await Register(id, invoice));
        await AssertVatClosingMatches();
    }

    [Fact]
    public async Task Vat_left_from_another_rate_is_warned_at_saving_and_at_validation()
    {
        // Cota corectată pe ecran de la 20% la 21%, cu TVA-ul rămas 200: baza e 1.000, deci TVA-ul cotei e 210.
        var (dvi, _) = await Declaration(ImportVatPaymentMode.PaidAtCustoms, new Goods("39191080", 0m, 20m));
        var id = dvi.Header.Id;
        const string warning = "Linia 1 (39191080): TVA-ul din DVI 200,00 nu este 21% din baza TVA 1.000,00. ";
        Assert.Contains(warning + "Dacă ați schimbat cota, goliți TVA-ul liniei și se recalculează.", (await Save(id, new Goods("39191080", 0m, 21m, 200m))).Warnings);
        // Declarația validată nu se mai modifică.
        Assert.Contains(warning + "Dacă nu e TVA-ul stabilit de vamă, stornați declarația și înregistrați-o din nou.", (await Send(new ValidateCustomsDeclaration(id))).Warnings);
    }

    private const string Dvi = PurchaseDocumentTypes.ImportCustomsDeclaration;

    /// <summary>Factura de import cu câte o linie de 250 USD pe fiecare marfă, contată, și ciorna DVI-ului ei cu valorile date.</summary>
    private async Task<(CustomsDeclarationDetail Dvi, long InvoiceId)> Declaration(ImportVatPaymentMode mode, params Goods[] goods)
    {
        await Execute("UPDATE purch.PurchaseSettings SET InvoiceApprovalWithoutOrderAboveRon = 100000000 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        for (var day = Today.AddDays(-3); day <= Today; day = day.AddDays(1))
        {
            await Execute("""
                IF NOT EXISTS (SELECT 1 FROM core.ExchangeRate WHERE CurrencyCode = 'USD' AND RateDate = @date)
                    INSERT INTO core.ExchangeRate (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('USD', @date, 4, 1, 'BNR', 1);
                """, new { date = day.ToDateTime(TimeOnly.MinValue) });
        }

        var code = Unique("CN");
        var supplier = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountryCode, IsActive, CreatedBy)
            VALUES (@code, @code, 3, @code, 0, 1, 1, N'Port Rd 1', N'Ningbo', 'CN', 1, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO purch.SupplierTerms (CompanyId, PartnerId, CurrencyCode, LeadTimeDays, OrderEmail, ConfirmationRequired, AutoEmailSupplier, Incoterm, TransportModeCode, CreatedBy)
            VALUES (@CompanyId, @Id, 'USD', 0, N'sales@supplier.test', 0, 1, 'CIF', '1', 1);
            SELECT @Id;
            """, new { code, Database.CompanyId });
        var lines = new List<SupplierInvoiceLineInput>();
        foreach (var g in goods)
        {
            var (item, uom) = await NewStockItem();
            await Execute("""
                UPDATE i SET CnCode = @Cn, NetWeightKg = 1, GrossWeightKg = 1,
                    DefaultVatRateId = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 AND ValidTo IS NULL ORDER BY Id)
                FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item
                """, new { g.Cn, item });
            lines.Add(new SupplierInvoiceLineInput(null, item, uom, 10m, 25m, null, null, null, null, null, null, null));
        }

        var invoice = await Send(new SaveSupplierInvoice(null, null, supplier, "USD", HeaderOn(Unique("NP "), Today, null), lines, null, null));
        await Send(new ValidateSupplierInvoice(invoice.Id));
        await PostAccounting();
        var mrn = $"26ROCT1900I{Interlocked.Increment(ref mrnSequence):D7}";
        var dvi = await Send(new GenerateCustomsDeclaration(invoice.Id, mrn, Today, 4m, mode));
        await Save(dvi.Id, goods);
        return (await Send(new GetCustomsDeclaration(dvi.Id)), invoice.Id);
    }

    /// <summary>Ciorna DVI-ului cu taxele, cota și TVA-ul date pe codul NC8 al fiecărei linii.</summary>
    private async Task<CustomsSaved> Save(long id, params Goods[] goods)
    {
        var dvi = await Send(new GetCustomsDeclaration(id));
        var h = dvi.Header;
        return await Send(new SaveCustomsDeclaration(h.Id, h.Mrn, h.DeclarationDate, null, null, h.DispatchCountryCode ?? "CN", "CN", null, null, null, h.CustomsExchangeRate, null,
            h.VatPaymentMode, null,
            [
                .. dvi.Lines.Select(l =>
                {
                    var g = goods.Single(x => x.Cn == l.NcCode);
                    return new CustomsLineInput(l.Id, l.NcCode, "CN", null, null, null, l.NetMassKg, l.SupplementaryQty, l.InvoiceValueCurrency, l.CustomsValueRon, 0m, g.Duty,
                        null, 0m, 0m, 0m, g.VatRate, g.Vat, [.. dvi.Sources.Where(s => s.LineId == l.Id).Select(s => s.InvoiceLineId)]);
                }),
            ], h.RowVersion));
    }

    /// <summary>
    /// Evenimentele declarației, contate ca de Worker: validarea și stornarea, fiecare o singură dată, apoi mesajul iese din outbox. <paramref name="sent"/>: evenimentul
    /// validării, cum l-ar fi trimis altă versiune.
    /// </summary>
    private async Task PostCustoms(long declarationId, Func<DVIValidat, DVIValidat>? sent = null)
    {
        foreach (var (type, payload) in await QueryList<(string, string)>("SELECT EventType, Payload FROM core.Outbox WHERE EventType LIKE N'%.DVIValidat' OR EventType LIKE N'%.DVIStornat' ORDER BY Id"))
        {
            if (type.EndsWith(".DVIValidat", StringComparison.Ordinal))
            {
                var evt = JsonSerializer.Deserialize<DVIValidat>(payload, Json)!;
                if (evt.DeclarationId == declarationId && handled.Add(evt.EventId))
                {
                    await InTransaction(sp => ActivatorUtilities.CreateInstance<PostCustomsEvents>(sp).HandleAsync(sent is null ? evt : sent(evt), Ct));
                    await Processed(evt.EventId);
                }
            }
            else
            {
                var evt = JsonSerializer.Deserialize<DVIStornat>(payload, Json)!;
                if (evt.DeclarationId == declarationId && handled.Add(evt.EventId))
                {
                    await InTransaction(sp => ActivatorUtilities.CreateInstance<PostCustomsReversalEvents>(sp).HandleAsync(evt, Ct));
                    await Processed(evt.EventId);
                }
            }
        }

        Task Processed(Guid eventId) => Execute("UPDATE core.Outbox SET Status = 1, ProcessedAt = SYSUTCDATETIME() WHERE EventId = @eventId", new { eventId });
    }

    /// <summary>Soldurile conturilor din notele declarației (debit minus credit); cele ajunse la 0 lipsesc.</summary>
    private Task<IReadOnlyList<(string Code, decimal Amount)>> Entry(long declarationId) => QueryList<(string Code, decimal Amount)>("""
        SELECT a.Code, SUM(l.DebitRon - l.CreditRon) AS Amount
        FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.SourceDocumentType = @type AND e.SourceDocumentId = @declarationId GROUP BY a.Code HAVING SUM(l.DebitRon - l.CreditRon) <> 0 ORDER BY a.Code;
        """, new { type = Dvi, declarationId });

    /// <summary>Jurnalul de cumpărări al declarației (DVI) și al facturii de import (FF), adunat pe tip de operațiune și cotă.</summary>
    private Task<IReadOnlyList<RegisterRow>> Register(long declarationId, long invoiceId) => QueryList<RegisterRow>("""
        SELECT CAST(CASE WHEN SourceDocumentType = @type THEN 'DVI' ELSE 'FF' END AS varchar(10)) AS Document, CAST(OperationTypeCode AS varchar(20)) AS Type,
            CAST(VatRateCode AS varchar(10)) AS Rate, SUM(BaseRon) AS Base, SUM(VatRon) AS Vat
        FROM fin.VatEntry WHERE Direction = 2 AND ((SourceDocumentType = @type AND SourceDocumentId = @declarationId) OR (SourceDocumentType = 'Purchasing.SupplierInvoice' AND SourceDocumentId = @invoiceId))
        GROUP BY SourceDocumentType, OperationTypeCode, VatRateCode ORDER BY SourceDocumentType, OperationTypeCode;
        """, new { type = Dvi, declarationId, invoiceId });

    /// <summary>Rândurile formularului D300 (câmpul 1 baza, câmpul 2 taxa) pe care ajung declarația și factura ei de import.</summary>
    private Task<IReadOnlyList<FormRow>> Form(long declarationId, long invoiceId) => QueryList<FormRow>("""
        SELECT CAST(m.RowCode AS varchar(10)) AS RowCode, SUM(CASE WHEN m.FormField = 1 THEN v.BaseRon ELSE 0 END) AS Base, SUM(CASE WHEN m.FormField = 2 THEN v.VatRon ELSE 0 END) AS Vat
        FROM fin.VatEntry AS v JOIN fin.TaxFormRowMapping AS m ON m.OperationTypeCode = v.OperationTypeCode JOIN fin.TaxFormVersion AS f ON f.Id = m.FormVersionId
        WHERE f.FormCode = 'D300' AND f.ValidTo IS NULL
          AND ((v.SourceDocumentType = @type AND v.SourceDocumentId = @declarationId) OR (v.SourceDocumentType = 'Purchasing.SupplierInvoice' AND v.SourceDocumentId = @invoiceId))
        GROUP BY m.RowCode ORDER BY CAST(m.RowCode AS decimal(9,2));
        """, new { type = Dvi, declarationId, invoiceId });

    /// <summary>Pasul VAT_CLOSING al lunii curente: soldurile 4427 și 4426 sunt exact TVA-ul colectat și cel dedus din D300.</summary>
    private async Task AssertVatClosingMatches()
    {
        var start = new DateOnly(Today.Year, Today.Month, 1);
        await InTransaction(async sp =>
        {
            // Anul existent se întoarce neschimbat.
            await sp.GetRequiredService<IAccountingPeriodStore>().CreateYearAsync(Database.CompanyId, Today.Year, new DateOnly(Today.Year, 1, 1),
                new DateOnly(Today.Year, 12, 31), 1, Database.AdminId, Ct);
            var result = await sp.GetServices<IPeriodCloseCheck>().Single(c => c.Code == "VAT_CLOSING").RunAsync(Database.CompanyId, start, start.AddMonths(1).AddDays(-1), Ct);
            Assert.True(result.Outcome == CloseCheckOutcome.Ok, result.Summary + " " + string.Join(" | ", result.Issues.Select(i => i.Message)));
        });
    }
}
