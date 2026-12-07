using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Contracts.Settlement;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Randurile D300 din maparea versionata (02.02, C4 3.2, 3.4; C4.3b): versiunea formularului retinuta pe declaratie, regularizarile, pro-rata,
/// soldul de rambursat reportat din decontul depus anterior, optiunea de rambursare si pasul blocant VAT_CLOSING (C3 3.5: nota de regularizare
/// a TVA egala cu D300). Baza proprie, ca soldul reportat sa nu atinga celelalte teste ale declaratiilor.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class VatReturnRowsIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static long sequence = 985_000;

    public VatReturnRowsIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.TaxView, FinancePermissions.TaxPrepare, FinancePermissions.TaxGenerate, FinancePermissions.TaxSubmit,
            FinancePermissions.PeriodView, FinancePermissions.PeriodSoftClose, FinancePermissions.FiscalYearClose]);

    [Fact]
    [Trait("Criteriu", "02.02-C4-A2")]
    [Trait("Criteriu", "02.02-C4.3b")]
    public async Task The_d300_rows_come_from_the_versioned_mapping_and_the_vat_closing_step_compares_the_note_with_d300()
    {
        var partner = await Setup();
        var june = new DateOnly(2026, 6, 15);
        Assert.True((await Post(PostingAdapters.SalesInvoice(Sale(partner, 1210m, 210m, june)))).Posted);
        Assert.True((await Post(PostingAdapters.SupplierInvoice(Purchase(partner, 6050m, 1050m, june)))).Posted);

        // Iunie: nota de regularizare = D300 (C4-A2), pasul VAT_CLOSING trece; nota se scrie ca la inchidere.
        var periods = (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods;
        var juneRun = await Send(new RunPeriodClose(periods.Single(p => p.PeriodNo == 6).Id));
        Assert.Equal(CloseCheckOutcome.Ok, juneRun.Steps.Single(s => s.StepCode == "VAT_CLOSING").Outcome);
        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ClosingEntries>().WriteAsync(Database.CompanyId, periods.Single(p => p.PeriodNo == 6).Id, 1, Ct);
            return true;
        });

        // D300 iunie: 840 lei de rambursat, versiunea formularului retinuta; optiunea de rambursare se poate schimba pana la depunere.
        var juneId = await Send(new CalculateTaxReturn("D300", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)));
        var juneReturn = await Send(new GetTaxReturn(juneId));
        Assert.Equal(("11", "840.00", false), (juneReturn.FormVersion, juneReturn.AmountRefundable, juneReturn.RefundRequested));
        var version = await Send(new SetVatRefundOption(juneId, juneReturn.RowVersion, true));
        Assert.True((await Send(new GetTaxReturn(juneId))).RefundRequested);
        version = await Send(new SetVatRefundOption(juneId, version, false));
        version = await Send(new VerifyTaxReturn(juneId, version));
        await SetMonth(6, 3);
        version = await Send(new GenerateTaxReturn(juneId, version));
        var file = await Send(new DownloadTaxReturnFile((await Send(new GetTaxReturn(juneId))).Files.Single().Id));
        var xml = System.Xml.Linq.XDocument.Load(new MemoryStream(file.Content)).Root!;
        Assert.Equal(("N", "210", "1050", "0", "840"), ((string?)xml.Attribute("solicit_ramb"), (string?)xml.Attribute("R17_2"), (string?)xml.Attribute("R31_2"),
            (string?)xml.Attribute("R40_2"), (string?)xml.Attribute("R41_2")));
        Assert.Equal("mfp:anaf:dgti:d300:declaratie:v11", xml.Name.NamespaceName);
        await Send(new SubmitTaxReturn(juneId, version, "INTERNT-D300-06"));

        // Iulie: o regularizare colectata si o achizitie cu pro-rata 50%; soldul de 840 lei din iunie (nerambursat) se reporteaza.
        await Send(new SaveVatSettings("50"));
        Assert.Equal("50.00", (await Send(new GetVatSettings())).ProrataPercent);
        var july = new DateOnly(2026, 7, 10);
        Assert.True((await Post(Flagged(PostingAdapters.SalesInvoice(Sale(partner, 2420m, 420m, july)), "Regularization"))).Posted);
        Assert.True((await Post(Flagged(PostingAdapters.SupplierInvoice(Purchase(partner, 1210m, 210m, july)), "Prorata"))).Posted);
        var julyId = await Send(new CalculateTaxReturn("D300", new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)));
        var julyReturn = await Send(new GetTaxReturn(julyId));
        string Value(string row, string column) => julyReturn.Lines.Single(l => l.RowCode == row && l.ColumnCode == column).CalculatedValue;
        Assert.Equal(("2000.00", "420.00"), (Value("L-REG", "BASE"), Value("L-REG", "VAT")));
        Assert.Equal(("50.00", "105.00", "840.00"), (Value("PRORATA", "PERCENT"), Value("PRORATA", "VAT"), Value("CARRIED", "VAT")));
        Assert.Equal(("420.00", "105.00", "0.00", "525.00"), (Value("TOTAL", "COLLECTED"), Value("TOTAL", "DEDUCTIBLE"), julyReturn.AmountDue,
            julyReturn.AmountRefundable));

        // VAT_CLOSING: partea nedeductibila dupa pro-rata (105 lei) e inca in 4426 → nota de regularizare ar diferi de D300, pasul pica.
        var julyRun = await Send(new RunPeriodClose(periods.Single(p => p.PeriodNo == 7).Id));
        var step = julyRun.Steps.Single(s => s.StepCode == "VAT_CLOSING");
        Assert.Equal((CloseCheckOutcome.Failed, CloseCheckSeverity.Blocking), (step.Outcome, step.Severity));
        Assert.Equal(("4426", -105m), (step.Issues.Single().DocumentRef, step.Issues.Single().Amount));
        Assert.False(julyRun.CanClose);

        // Luna care nu incheie perioada de TVA (firma trimestriala) nu are pasul; formularul fara versiune in vigoare nu se calculeaza (51949).
        await Single<int>("UPDATE fin.FiscalYear SET VatPeriodicity = 3 WHERE CompanyId = @Company AND Year = 2026; SELECT @@ROWCOUNT;", new { Company = Database.CompanyId });
        Assert.Equal(CloseCheckOutcome.NotApplicable,
            (await Send(new RunPeriodClose(periods.Single(p => p.PeriodNo == 7).Id))).Steps.Single(s => s.StepCode == "VAT_CLOSING").Outcome);
        var missing = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CalculateTaxReturn("D300", new DateOnly(2016, 1, 1), new DateOnly(2016, 1, 31))));
        Assert.Equal("FIN_TAX_FORM_VERSION_MISSING", missing.Code);
    }

    private static PostingRequest Flagged(PostingRequest request, string flag) =>
        request with { Payload = request.Payload with { Flags = [.. request.Payload.Flags, flag] } };

    private async Task<int> Setup()
    {
        await Send(new CreateFiscalYear(2026));
        var center = await Single<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("VR") });
        await Single<int>("""
            IF NOT EXISTS (SELECT 1 FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Code)
                INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);
            SELECT 0;
            """,
            new { Company = Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return await Single<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Partener D300 SRL', 1, @Fiscal, 1, 1, 1, N'Str. Lungă 3', N'Brașov', N'BV', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("VR-"), Fiscal = Unique("RO8") });
    }

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private Task SetMonth(int month, byte status) => Single<int>(
        "UPDATE fin.AccountingPeriod SET Status = @Status WHERE CompanyId = @Company AND StartDate = @Start; SELECT @@ROWCOUNT;",
        new { Company = Database.CompanyId, Status = status, Start = new DateTime(2026, month, 1) });

    private FacturaEmisa Sale(int partner, decimal total, decimal vat, DateOnly date)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaEmisa(id, partner, $"FV-{id}", date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
    }

    private FacturaFurnizorValidata Purchase(int partner, decimal total, decimal vat, DateOnly date)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaFurnizorValidata(id, partner, $"FF-{id}", date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId };
    }

    private async Task<T> Single<T>(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }
}
