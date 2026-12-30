using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Infrastructure.Events;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Sales.Application;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Vanzarea mijloacelor fixe din factura FV-MF (02.15 M5 3.2; pasul M5.3): ciorna facturii rezerva fisa (a doua factura si casarea sunt refuzate, 65603),
/// panoul fisei estimeaza valoarea neta si rezultatul; validarea facturii creeaza in aceeasi tranzactie iesirea IMF-VZ (venitul liniei, legatura DISPOSE,
/// fisa in starea 8) si nota „4111 = 7583 + 4427” cu centrul de cost al fisei; daca fisa nu mai poate iesi, factura ramane ciorna si numarul fiscal nu
/// se consuma; nota de credit integrala storneaza iesirea; concordanta ASSET_SALES ramane goala.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AssetSaleIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static DateOnly Today => BusinessDay.Today(TimeProvider.System);

    protected override System.Reflection.Assembly[] ModuleAssemblies => [SalesApplication.Assembly];

    protected override void Configure(IServiceCollection services)
    {
        Erp.Sales.Infrastructure.SalesInfrastructureRegistration.AddSalesInfrastructure(services);
        services.AddSingleton<IViesClient, ValidVies>();
    }

    private async Task Allow()
    {
        License.Modules.Add("Sales");
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DisposalCreate,
            FixedAssetsPermissions.DisposalApprove, FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalReverse,
            SalesPermissions.InvoiceView, SalesPermissions.InvoiceEdit, SalesPermissions.InvoiceValidate, SalesPermissions.InvoiceAssetLine,
            SalesPermissions.CreditNoteEdit, SalesPermissions.CreditNoteValidate, SalesPermissions.CreditNoteApprove]);
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
    }

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Customer() => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, N'Auto Second SRL', 1, @Fiscal, 1, 0, 1, N'Str. Exemplu 3', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString() });

    /// <summary>Un bun din grupa AUTO, cu centrul de cost CC-VZ, intrat si pus in functiune cu doua luni inainte de azi.</summary>
    private async Task<(long Asset, int CostCenter)> Asset(string name, decimal value, string groupCode = "AUTO")
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code", new { Database.CompanyId, Code = groupCode });
        var start = Today.AddMonths(-2);
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-VZ')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-VZ', N'Parcare Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-VZ';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-VZ')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-VZ', N'Parc auto', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-VZ';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), start, null, null, "Aport", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            start, "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return (intake.Lines.Single().AssetId, costCenter);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A1")]
    public async Task A_building_keeps_its_vat_class_and_the_invoice_panel_proposes_the_vat_regime()
    {
        await Allow();
        Permissions.Add(FixedAssetsPermissions.AssetEditDescriptive);
        var (car, _) = await Asset("Autoturism (clasificare TVA)", 30_000m);
        var (hall, _) = await Asset("Hală depozit (clasificare TVA)", 400_000m, "CLAD");
        Task<byte[]> Version(long id) => Query<byte[]>("SELECT RowVersion FROM fa.Asset WHERE Id = @Id", new { Id = id });

        // Numai terenurile si cladirile (65123); optiunea numai pentru constructia veche si terenul neconstruibil (validarea formei).
        Assert.Equal("FA_PROPERTY_VAT_INVALID", await Code(async () => await Send(new SaveAssetPropertyVat(car, 1, false, await Version(car)))));
        Assert.Equal(CoreErrorCodes.Validation, await Code(async () => await Send(new SaveAssetPropertyVat(hall, 1, true, await Version(hall)))));

        await Send(new SaveAssetPropertyVat(hall, 3, true, await Version(hall)));
        var detail = await Send(new GetAsset(hall));
        Assert.Equal(((byte?)3, true, true), (detail.PropertyVatClass, detail.PropertyVatOption, detail.IsProperty));
        Assert.False((await Send(new GetAsset(car))).IsProperty);
        Assert.Equal(PropertyVatRegimes.TaxableByOption, (await Send(new GetInvoiceAssetPreview(hall, Today, 350_000m))).PropertyVatRegime);

        await Send(new SaveAssetPropertyVat(hall, 4, false, await Version(hall)));
        Assert.Equal(PropertyVatRegimes.Exempt, (await Send(new GetInvoiceAssetPreview(hall, Today, 350_000m))).PropertyVatRegime);
        await Send(new SaveAssetPropertyVat(hall, 1, false, await Version(hall)));
        Assert.Equal(PropertyVatRegimes.TaxableByLaw, (await Send(new GetInvoiceAssetPreview(hall, Today, 350_000m))).PropertyVatRegime);
        await Send(new SaveAssetPropertyVat(hall, null, false, await Version(hall)));
        Assert.Null((await Send(new GetInvoiceAssetPreview(hall, Today, 350_000m))).PropertyVatRegime);
        Assert.Null((await Send(new GetInvoiceAssetPreview(car, Today, 20_000m))).PropertyVatRegime);
    }

    private async Task<SalesDocumentSaved> AssetDraft(int partner, long asset, decimal price) =>
        await Send(new SaveInvoice(null, await Query<int>("SELECT Id FROM core.TransactionType WHERE Code = N'FV-MF' AND CompanyId IS NULL"), Today, partner,
            "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, null, null, null, 1m, price, null, null, null, null, asset)], null, null));

    [Fact]
    [Trait("Criteriu", "02.15-M5-A1")]
    public async Task The_narrow_asset_sale_right_issues_validates_and_deletes_only_asset_invoices()
    {
        await Allow();
        var (car, _) = await Asset("Autoturism (drept îngust)", 41_000m);
        var (van, _) = await Asset("Autoutilitară (drept îngust)", 38_000m);
        var buyer = await Customer();
        Permissions.ExceptWith([SalesPermissions.InvoiceView, SalesPermissions.InvoiceEdit, SalesPermissions.InvoiceValidate]);
        Permissions.Add(SalesPermissions.InvoiceAssetSale);
        SaveInvoice Draft(int? transaction, long asset, decimal price) => new(null, transaction, Today, buyer, "RON", null, null, null, null, null, null, null,
            null, null, [new SalesInvoiceLineInput(null, null, null, null, 1m, price, null, null, null, null, asset)], null, null);

        // Fara drepturile Vanzarilor, factura obisnuita e refuzata; dreptul ingust nu acopera alta tranzactie decat FV-MF.
        Assert.Equal(CoreErrorCodes.Forbidden, await Code(() => Send(Draft(null, car, 30_000m))));
        Assert.Equal("SALES_INV_ASSET_SALE_ONLY", await Code(async () => await Send(new SaveAssetSaleInvoice(Draft(await Transaction("FV-MAN"), car, 30_000m)))));

        // Fara tranzactie aleasa se ia FV-MF; ciorna rezerva fisa, iar stergerea ei o elibereaza.
        var first = await Send(new SaveAssetSaleInvoice(Draft(null, car, 30_000m)));
        var detail = await Send(new GetAssetSaleInvoice(first.Id));
        Assert.Equal(("FV-MF", (long?)car), (detail.Header.TransactionCode, detail.Lines.Single().AssetId));
        Assert.Contains(await Send(new GetAssetSaleInvoices()), r => r.Id == first.Id);
        Assert.True(await Send(new DeleteAssetSaleInvoice(first.Id, first.RowVersion)));
        Assert.Equal("SALES_NOT_FOUND", await Code(() => Send(new GetAssetSaleInvoice(first.Id))));

        // Validarea cu dreptul ingust: numarul fiscal, iesirea IMF-VZ, fisa vanduta.
        var second = await Send(new SaveAssetSaleInvoice(Draft(await Transaction("FV-MF"), van, 25_000m)));
        var state = await Send(new ValidateAssetSaleInvoice(second.Id, (await Send(new GetAssetSaleInvoice(second.Id))).Header.RowVersion));
        Assert.Equal(SalesInvoiceStatus.Validated, state.Status);
        Assert.NotNull(await SaleOf(second.Id));
        Assert.Equal((byte)8, await AssetStatus(van));
        Assert.Equal(CoreErrorCodes.Forbidden, await Code(() => Send(new GetInvoice(second.Id))));
    }

    private static async Task<string> Code(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<byte> AssetStatus(long asset) => Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = asset });

    private Task<long?> SaleOf(long invoiceId) => Query<long?>(
        "SELECT MAX(Id) FROM fa.AssetDisposal WHERE SourceDocumentType = 'Sales.Invoice' AND SourceDocumentId = @Id", new { Id = invoiceId });

    [Fact]
    [Trait("Criteriu", "02.15-M5-A1")]
    [Trait("Criteriu", "02.15-M5-A3")]
    [Trait("Criteriu", "02.15-M5-A8")]
    public async Task The_asset_invoice_reserves_the_asset_disposes_it_on_validation_and_its_credit_note_brings_it_back()
    {
        await Allow();
        var (car, costCenter) = await Asset("Autoturism Dacia Logan (vânzare)", 52_000m);
        var buyer = await Customer();
        var number = await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = car });

        // Ciorna FV-MF: linia MF-VANZARE cu denumirea fisei, cantitatea 1, 18.000 + TVA 21%.
        var saved = await AssetDraft(buyer, car, 18_000m);
        var invoice = await Send(new GetInvoice(saved.Id));
        var line = Assert.Single(invoice.Lines);
        Assert.Equal(("FV-MF", car, number, "MF-VANZARE", 1m, 18_000m, 3_780m), (invoice.Header.TransactionCode, line.AssetId!.Value, line.AssetInventoryNumber,
            line.VariantCode, line.Qty, line.NetAmount, line.VatAmount));
        Assert.Equal("Autoturism Dacia Logan (vânzare)", line.Description);

        // Fisa rezervata: a doua factura si casarea o refuza (65603); cautarea o arata doar ciornei ei.
        Assert.Equal("FA_ASSET_RESERVED_BY_INVOICE", await Code(() => AssetDraft(buyer, car, 17_000m)));
        Assert.Equal("FA_ASSET_RESERVED_BY_INVOICE", await Code(async () => await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), Today, null, null,
            null, [new AssetDisposalLineInput(car)], [new DisposalMemberInput(await Admin(), true, "Președinte")]))));
        Assert.DoesNotContain(await Send(new GetInvoiceAssets(number)), a => a.AssetId == car);
        Assert.Contains(await Send(new GetInvoiceAssets(number, saved.Id)), a => a.AssetId == car);
        // Vanzarea nu se creeaza din Mijloace fixe.
        Assert.Equal("FA_SALE_ONLY_FROM_SALES", await Code(async () => await Send(new CreateAssetDisposal(await Transaction("IMF-VZ"), Today, null, null, null,
            [new AssetDisposalLineInput(car)], null))));

        // Panoul fisei: valoarea neta la data facturii (cu cota lunii iesirii) si rezultatul fata de pret.
        var preview = await Send(new GetInvoiceAssetPreview(car, Today, 18_000m));
        Assert.Equal((52_000m, number), (preview.GrossBook, preview.InventoryNumber));
        Assert.True(preview.ExitMonthDepreciation > 0m);
        Assert.Equal(preview.GrossBook - preview.AccumulatedBook, preview.NetBook);
        Assert.Equal(18_000m - preview.NetBook, preview.EstimatedGainLoss);
        // Cu discountul liniei (plan 5.1, E14): rezultatul fata de pretul net al liniei salvate (20.000 - 12,5% = 17.500).
        var discounted = await Send(new GetInvoiceAssetPreview(car, Today, 20_000m, 12.5m));
        Assert.Equal(17_500m - discounted.NetBook, discounted.EstimatedGainLoss);
        Assert.Equal(CoreErrorCodes.Validation, await Code(async () => await Send(new GetInvoiceAssetPreview(car, Today, 20_000m, 100m))));

        // Validarea: iesirea IMF-VZ in aceeasi tranzactie, venitul liniei, fisa iesita, linia facturii consumata pe DISPOSE.
        var issued = await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion));
        var disposalId = await SaleOf(saved.Id) ?? throw new InvalidOperationException("Factura validata nu are iesire.");
        var disposal = await Send(new GetAssetDisposal(disposalId));
        Assert.Equal(("IMF-VZ", DisposalKinds.Sale, (byte)3, (int?)buyer), (disposal.TransactionCode, disposal.DisposalKind, disposal.Status, disposal.PartnerId));
        var sold = Assert.Single(disposal.Lines);
        Assert.Equal((car, 18_000m, line.Id), (sold.AssetId, FaAmounts.Parse(sold.IncomeAmount!), sold.SourceLineId!.Value));
        Assert.Equal((byte)8, await AssetStatus(car));
        Assert.Equal(FaAmounts.Money(preview.NetBook), disposal.Books.Single(b => b.BookCode == AssetBooks.Book).NetValue);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.AssetSaleReservation WHERE SalesInvoiceId = @Id", new { Id = saved.Id }));
        Assert.Empty(await Send(new GetAssetSalesCheck(Today.AddDays(-1), Today)));

        // Nota facturii: „4111 = 7583 + 4427”, venitul cu centrul de cost al fisei.
        var payload = await Query<string>("""
            SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaEmisa' AND Payload LIKE @Id ORDER BY Id DESC
            """, new { Id = $"%\"invoiceId\":{saved.Id},%" });
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(JsonSerializer.Deserialize<FacturaEmisa>(payload, Json)!, Ct));
        var entries = await QueryList<(string Account, decimal Debit, decimal Credit, int? CostCenter)>("""
            SELECT g.Code, l.DebitRon, l.CreditRon, l.CostCenterId
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = 'Sales.Invoice' AND e.SourceDocumentId = @Id
            """, new { Id = saved.Id });
        Assert.Contains(entries, e => e.Account == "7583" && e.Credit == 18_000m && e.CostCenter == costCenter);
        Assert.Contains(entries, e => e.Account.StartsWith("4427", StringComparison.Ordinal) && e.Credit == 3_780m);
        Assert.DoesNotContain(entries, e => e.Account.StartsWith("707", StringComparison.Ordinal));

        // Nota de credit integrala, in aceeasi luna: iesirea se storneaza, fisa revine in functiune, linia facturii nu mai e consumata.
        var reason = await Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = N'EROARE'");
        var credit = await Send(new CreateInvoiceReversal(saved.Id, reason, "Vânzare anulată"));
        await Send(new ValidateInvoice(credit.Id, (await Send(new GetInvoice(credit.Id))).Header.RowVersion));
        Assert.Equal((byte)8, (await Send(new GetAssetDisposal(disposalId))).Status);
        Assert.Equal((byte)2, await AssetStatus(car));
        Assert.Equal(SalesInvoiceStatus.Reversed, (await Send(new GetInvoice(saved.Id))).Header.Status);
        Assert.Empty(await Send(new GetAssetSalesCheck(Today.AddDays(-1), Today)));
        Assert.NotNull(issued.Number);

        // Fisa se poate vinde din nou.
        var again = await AssetDraft(buyer, car, 17_500m);
        await Send(new DeleteInvoice(again.Id, again.RowVersion));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.AssetSaleReservation WHERE AssetId = @Id", new { Id = car }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A1")]
    public async Task A_price_difference_credit_lowers_the_sale_income_on_7583_while_a_partial_reversal_or_a_value_credit_is_refused()
    {
        await Allow();
        var (car, costCenter) = await Asset("Autoturism (credit valoric)", 30_000m);
        var buyer = await Customer();
        var saved = await AssetDraft(buyer, car, 12_000m);
        await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion));
        var disposalId = await SaleOf(saved.Id) ?? throw new InvalidOperationException("Factura validata nu are iesire.");
        var line = Assert.Single((await Send(new GetInvoice(saved.Id))).Lines);
        var reason = await Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = N'PRETGRESIT'");

        // Decizia D4: stornarea partiala a liniei fisei si reducerea pe valoare a facturii FV-MF se refuza.
        Assert.Equal("SALES_CREDIT_ASSET_PARTIAL", await Code(() => Send(new CreateInvoiceReversal(saved.Id, reason, "Parțial",
            [new CreditLineInput(line.Id, 0.5m)]))));
        Assert.Equal("SALES_CREDIT_ASSET_VALUE", await Code(() => Send(new CreateValueCredit(buyer, 1_000m, reason, null, [saved.Id]))));

        // Diferenta de pret de 1.500: linia notei pastreaza fisa, venitul vanzarii scade la 10.500, fisa ramane iesita.
        var credit = await Send(new CreatePriceDifferenceCredit(saved.Id, reason, "Defect ascuns", [new PriceDifferenceInput(line.Id, 1_500m)]));
        var draft = await Send(new GetInvoice(credit.Id));
        var creditLine = Assert.Single(draft.Lines);
        Assert.Equal((car, -1_500m), (creditLine.AssetId!.Value, creditLine.NetAmount));
        await Send(new ValidateInvoice(credit.Id, draft.Header.RowVersion));
        Assert.Equal((byte)8, await AssetStatus(car));
        Assert.Equal((byte)3, (await Send(new GetAssetDisposal(disposalId))).Status);
        Assert.Equal(-1_500m, await Query<decimal>("SELECT SUM(Amount) FROM fa.AssetDisposalIncomeAdjustment WHERE CreditNoteId = @Id", new { Id = credit.Id }));
        var result = (await Send(new GetDisposalResults(Today.Year))).Rows.Single(r => r.DisposalId == disposalId);
        Assert.Equal("10500.00", result.Income);

        // Nota de credit: venitul 7583 scade (cu centrul de cost al fisei), nu se duce pe 709.
        var payload = await Query<string>("""
            SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.FacturaEmisa' AND Payload LIKE @Id ORDER BY Id DESC
            """, new { Id = $"%\"invoiceId\":{credit.Id},%" });
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostEvents>(sp).HandleAsync(JsonSerializer.Deserialize<FacturaEmisa>(payload, Json)!, Ct));
        var entries = await QueryList<(string Account, decimal Debit, decimal Credit, int? CostCenter)>("""
            SELECT g.Code, l.DebitRon, l.CreditRon, l.CostCenterId
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = 'Sales.Invoice' AND e.SourceDocumentId = @Id
            """, new { Id = credit.Id });
        Assert.Contains(entries, e => e.Account == "7583" && e.Debit + -e.Credit == 1_500m && e.CostCenter == costCenter);
        Assert.DoesNotContain(entries, e => e.Account.StartsWith("709", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A3")]
    public async Task With_the_exit_month_closed_the_invoice_reversal_brings_the_asset_back_in_the_reversal_month_with_its_exit_values()
    {
        await Allow();
        var (car, _) = await Asset("Autoturism (stornare cu luna închisă)", 40_000m);
        var buyer = await Customer();
        var saved = await AssetDraft(buyer, car, 15_000m);
        await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion));
        var disposalId = await SaleOf(saved.Id) ?? throw new InvalidOperationException("Factura validata nu are iesire.");
        var exit = (await Send(new GetAssetDisposal(disposalId))).Books.Single(b => b.BookCode == AssetBooks.Book);
        // Sumele raspunsului vin ca text (plan 5.1, E19e).
        var exitDepreciation = FaAmounts.Parse(exit.ExitDepreciation);
        var exitAccumulated = FaAmounts.Parse(exit.AccumulatedDepreciation);
        Assert.True(exitDepreciation > 0m);
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var next = month.AddMonths(1);

        // Refacerea in luna stornarii cere o luna ulterioara iesirii (65406).
        var sameMonth = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => InTransaction(sp =>
            sp.GetRequiredService<IAssetDisposalStore>().ReverseAsync(Database.CompanyId, Database.AdminId, disposalId, null, Today, "Test", true, Ct, late: true)));
        Assert.Equal(65406, sameMonth.Number);

        PostedAssetDisposal? reversed = null;
        await InTransaction(async sp => reversed = await sp.GetRequiredService<IAssetDisposalStore>()
            .ReverseAsync(Database.CompanyId, Database.AdminId, disposalId, null, next, "Stornarea facturii", true, Ct, late: true));
        var posted = reversed ?? throw new InvalidOperationException("Stornarea nu a intors valorile.");
        Assert.True(posted.IsLate);
        Assert.Equal((byte)2, await AssetStatus(car));

        // Cota lunii iesirii ramane in luna ei; scoaterea din evidenta se inverseaza in luna stornarii; fisa are valorile de la iesire.
        var rows = await QueryList<(string Movement, DateTime Period, decimal Gross, decimal Depreciation)>("""
            SELECT MovementType, PeriodDate, GrossDelta, DepreciationDelta FROM fa.AssetLedger
            WHERE DocumentType = 'FixedAssets.AssetDisposal' AND DocumentId = @Id AND BookCode = 'BOOK'
            """, new { Id = disposalId });
        Assert.Equal(exitDepreciation, rows.Where(r => r.Movement == "DEPRECIATION").Sum(r => r.Depreciation));
        Assert.Contains(rows, r => r.Movement == "DISPOSAL" && DateOnly.FromDateTime(r.Period) == next && r.Gross == 40_000m
            && r.Depreciation == exitAccumulated);
        var balance = await Query<(decimal Gross, decimal Depreciation)>(
            "SELECT GrossValue, AccumulatedDepreciation FROM fa.vw_AssetBookBalance WHERE AssetId = @Id AND BookCode = 'BOOK'", new { Id = car });
        Assert.Equal((40_000m, exitAccumulated), balance);

        // Nota de stornare nu mai anuleaza „6811 = 28xx” din luna inchisa.
        var components = DisposalAccounting.Components(SaleReversal.KeepExitDepreciation(posted).Effects, true, DisposalKinds.Sale);
        Assert.DoesNotContain(components, c => c.OperationTypeCode == DisposalAccounting.ExitDepreciation);
        Assert.Contains(components, c => c.OperationTypeCode == DisposalAccounting.Depreciation && c.Amount == -exitAccumulated);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A1")]
    public async Task When_the_asset_can_no_longer_leave_the_invoice_stays_a_draft_and_no_fiscal_number_is_used()
    {
        await Allow();
        var (truck, _) = await Asset("Autoutilitară (vânzare eșuată)", 30_000m);
        var buyer = await Customer();
        var saved = await AssetDraft(buyer, truck, 9_000m);

        // Fisa e casata intre timp (rezervarea scoasa direct, ca dupa o eroare): validarea facturii esueaza cu eroarea M5.
        await Execute("DELETE FROM fa.AssetSaleReservation WHERE SalesInvoiceId = @Id", new { Id = saved.Id });
        var scrap = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), Today, null, null, null, [new AssetDisposalLineInput(truck)],
            [new DisposalMemberInput(await Admin(), true, "Președinte")]));
        var draft = await Send(new GetAssetDisposal(scrap.Id));
        await Send(new ApproveAssetDisposal(draft.Id, true, draft.RowVersion));
        await Send(new ValidateAssetDisposal(draft.Id, (await Send(new GetAssetDisposal(draft.Id))).RowVersion));

        var counter = await Query<long>("SELECT ISNULL(SUM(s.NextNumber), 0) FROM core.NumberSeries s JOIN core.DocumentType d ON d.Id = s.DocumentTypeId WHERE s.CompanyId = @C AND d.Code = 'Sales.Invoice'",
            new { C = Database.CompanyId });
        Assert.Equal("FA_ASSET_CANNOT_EXIT", await Code(async () =>
            await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion))));
        var invoice = await Send(new GetInvoice(saved.Id));
        Assert.Equal((SalesInvoiceStatus.Draft, (string?)null), (invoice.Header.Status, invoice.Header.Number));
        Assert.Equal(counter, await Query<long>("SELECT ISNULL(SUM(s.NextNumber), 0) FROM core.NumberSeries s JOIN core.DocumentType d ON d.Id = s.DocumentTypeId WHERE s.CompanyId = @C AND d.Code = 'Sales.Invoice'",
            new { C = Database.CompanyId }));
        Assert.Null(await SaleOf(saved.Id));

        // Fisa pe alta factura decat FV-MF e refuzata.
        Assert.Equal("SALES_INVALID_REFERENCE", await Code(() => Send(new SaveInvoice(null, null, Today, buyer, "RON", null, null, null, null, null, null, null,
            null, null, [new SalesInvoiceLineInput(null, null, "Serviciu", null, 1m, 10m, null, null, null, null, truck)], null, null))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A7")]
    public async Task The_invoice_to_a_group_company_creates_the_group_exit_and_the_receivers_intake_draft_with_the_asset_data()
    {
        await Allow();
        var (laptop, _) = await Asset("Laptop Dell Latitude (grup)", 5_890m);
        var number = await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = laptop });
        // Seria, garantia, o data tehnica si un atasament ale fisei vanzatorului.
        var property = await Query<int>("""
            UPDATE fa.Asset SET SerialNumber = N'7XK2Q94', ManufactureYear = 2026, WarrantyUntil = '2029-11-10' WHERE Id = @Id;
            IF NOT EXISTS (SELECT 1 FROM core.PropertyDefinition WHERE EntityType = 'Asset' AND CompanyId IS NULL AND Code = N'PROCESOR')
                INSERT INTO core.PropertyDefinition (EntityType, Code, Name, DataType, Section, CreatedBy) VALUES ('Asset', N'PROCESOR', N'Procesor', 1, N'Tehnic', 1);
            DECLARE @P int = (SELECT Id FROM core.PropertyDefinition WHERE EntityType = 'Asset' AND CompanyId IS NULL AND Code = N'PROCESOR');
            INSERT INTO core.PropertyValue (PropertyDefinitionId, EntityId, ValueText, CreatedBy) VALUES (@P, @Id, N'Intel Core Ultra 7', 1);
            INSERT INTO core.Attachment (CompanyId, EntityType, EntityId, FileName, ContentType, Size, Sha256, StorageKind, Content, CreatedBy)
            VALUES (@CompanyId, 'FixedAssets.Asset', @Id, N'garantie.pdf', 'application/pdf', 4, HASHBYTES('SHA2_256', 0x25504446), 1, 0x25504446, 1);
            SELECT @P;
            """, new { Id = laptop, Database.CompanyId });
        var group = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive,
                IntraGroupCompanyId, CreatedBy)
            VALUES (@Code, N'Exemplu Producție SRL', 1, @Fiscal, 1, 0, 1, N'Str. Fabricii 1', N'Cluj-Napoca', N'CJ', 'RO', 1, @Other, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = "G" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString(),
            Other = Database.OtherCompanyId });
        var seller = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive,
                IntraGroupCompanyId, CreatedBy)
            VALUES (@Code, N'Exemplu Distribuție SRL', 1, @Fiscal, 0, 1, 1, N'Str. Exemplu 1', N'Cluj-Napoca', N'CJ', 'RO', 1, @Company, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = "G" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString(),
            Company = Database.CompanyId });

        // Factura FV-MF catre firma grupului: iesirea e IMF-GRP, iar in firma primitoare apare ciorna MFI-GRP.
        var saved = await AssetDraft(group, laptop, 5_000m);
        await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion));
        var disposalId = await SaleOf(saved.Id) ?? throw new InvalidOperationException("Factura validata nu are iesire.");
        var disposal = await Send(new GetAssetDisposal(disposalId));
        Assert.Equal(("IMF-GRP", DisposalKinds.Group, (byte)3), (disposal.TransactionCode, disposal.DisposalKind, disposal.Status));
        Assert.Equal((byte)8, await AssetStatus(laptop));

        var intakeId = await Query<long>("""
            SELECT i.Id FROM fa.AssetIntake AS i JOIN fa.AssetIntakeLine AS l ON l.AssetIntakeId = i.Id
            WHERE i.CompanyId = @Other AND l.SourceDocumentType = 'FixedAssets.AssetDisposal' AND l.SourceDocumentId = @Id
            """, new { Other = Database.OtherCompanyId, Id = disposalId });
        var intake = await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId);
        Assert.Equal(("MFI-GRP", (byte)1, (int?)seller), (intake.TransactionCode, intake.Status, intake.PartnerId));
        var line = Assert.Single(intake.Lines);
        Assert.Equal(("Laptop Dell Latitude (grup)", "AUTO", "5000.00", "7XK2Q94", (short?)2026, (DateOnly?)new DateOnly(2029, 11, 10)),
            (line.Name, line.AssetGroupCode, line.IntakeValue, line.SerialNumber, line.ManufactureYear, line.WarrantyUntil));
        Assert.Equal((FixedAssetDocumentTypes.AssetDisposal, disposalId, disposal.Lines.Single().Id),
            (line.SourceDocumentType, line.SourceDocumentId!.Value, line.SourceLineId!.Value));
        Assert.Contains(number, line.Notes!, StringComparison.Ordinal);
        // Fisa vanzatorului, aratata de intrare (plan 5.1, E13).
        var origin = Assert.Single(await Send(new GetGroupTransferOrigin(intakeId), companyId: Database.OtherCompanyId));
        Assert.Equal((line.Id, number, "Laptop Dell Latitude (grup)", disposal.Number), (origin.IntakeLineId, origin.InventoryNumber, origin.AssetName,
            origin.DisposalNumber));
        Assert.Empty(await Send(new GetGroupTransferOrigin(intakeId)));
        // Durata propusa: cea ramasa la vanzator (acelasi profil liniar).
        var remaining = await Query<short>("""
            SELECT CAST(b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL((SELECT SUM(MonthsDelta) FROM fa.AssetLedger
                WHERE AssetId = b.AssetId AND BookCode = b.BookCode), 0) AS smallint)
            FROM fa.AssetBook AS b WHERE b.AssetId = @Id AND b.BookCode = 'BOOK'
            """, new { Id = laptop });
        Assert.True(remaining > 0);
        Assert.Equal(remaining, line.Books.Single(b => b.BookCode == AssetBooks.Book).UsefulLifeMonths);
        // Optiunea pe document (plan 5.1): primitorul vede ambele durate si poate trece ciorna pe durata intreaga a grupei lui, completand-o pe loc.
        var lives = await Send(new GetGroupTransferLives(intakeId), companyId: Database.OtherCompanyId);
        var bookLife = lives.Single(l => l.LineNumber == line.LineNumber && l.BookCode == AssetBooks.Book);
        Assert.Equal(remaining, bookLife.SellerRemainingMonths);
        Assert.NotEqual(remaining, bookLife.GroupMonths);
        await Send(new SaveAssetIntakeDetails(intakeId, null, false, null, [new AssetIntakeLineDetailInput(line.LineNumber, line.Name, line.AssetGroupId,
            line.ClassificationId, line.LocationId, line.ResponsibleEmployeeId, line.CostCenterId, line.DepartmentId, line.SerialNumber, line.ManufactureYear,
            line.WarrantyUntil, line.Notes, [.. lives.Where(l => l.LineNumber == line.LineNumber)
                .Select(l => new AssetIntakeBookInput(l.BookCode, l.DepreciationProfileId, l.GroupMonths))])], intake.RowVersion),
            companyId: Database.OtherCompanyId);
        intake = await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId);
        Assert.Equal(bookLife.GroupMonths, intake.Lines.Single().Books.Single(b => b.BookCode == AssetBooks.Book).UsefulLifeMonths);
        line = intake.Lines.Single();
        // Datele tehnice si atasamentul, copiate la fisa noua.
        Assert.Equal("Intel Core Ultra 7", await Query<string>(
            "SELECT ValueText FROM core.PropertyValue WHERE PropertyDefinitionId = @P AND EntityId = @Id", new { P = property, Id = line.AssetId }));
        Assert.Equal((1, Database.OtherCompanyId), await Query<(int, int)>(
            "SELECT COUNT(*), MAX(CompanyId) FROM core.Attachment WHERE EntityType = 'FixedAssets.Asset' AND EntityId = @Id", new { Id = line.AssetId }));

        // Factura furnizorului din grup in firma primitoare (M5.8): numarul FV-MF scris altfel (minuscule, fara separatori) o leaga de MFI-GRP la validare,
        // iar linia ei de imobilizare iese din coada „Imobilizari de preluat”; anularea ciornei MFI-GRP de catre primitor o readuce in coada.
        var fvmf = (await Send(new GetInvoice(saved.Id))).Header.Number!;
        Assert.Equal(fvmf, intake.SourceDocumentRef);
        var (groupInvoice, groupLine) = await GroupSupplierInvoice(seller, new string([.. fvmf.Where(char.IsLetterOrDigit)]).ToLowerInvariant());
        async Task<string?> Pending() => (await Send(new GetPendingAssetIntakes(), companyId: Database.OtherCompanyId))
            .SingleOrDefault(q => q.LineId == groupLine)?.RemainingQty;
        Assert.Equal("1", await Pending());
        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<GroupInvoiceMatching>().OnInvoiceValidatedAsync(groupInvoice, Ct);
            await sp.GetRequiredService<AutoIntakeGeneration>().RunAsync(FixedAssetBehaviors.SupplierInvoice, groupInvoice, Ct);
        }, Database.OtherCompanyId);
        Assert.Null(await Pending());
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.AssetIntakeLine WHERE SourceDocumentType = 'Purchasing.SupplierInvoice' AND SourceLineId = @Id",
            new { Id = groupLine }));
        // Coada si factura arata MFI-GRP de care s-a legat linia (plan 5.1, E13).
        var match = Assert.Single(await Send(new GetGroupInvoiceMatches(groupInvoice), companyId: Database.OtherCompanyId));
        Assert.Equal((groupLine, intakeId, "1", "0"), (match.LineId, match.IntakeId, match.ClosedQty, match.TakenBeforeQty));
        Assert.Contains(await Send(new GetGroupInvoiceMatches(), companyId: Database.OtherCompanyId), m => m.LineId == groupLine);
        // A doua rulare (evenimentul retrimis) nu inchide din nou.
        await InTransaction(sp => sp.GetRequiredService<GroupInvoiceMatching>().OnInvoiceValidatedAsync(groupInvoice, Ct), Database.OtherCompanyId);
        Assert.Null(await Pending());
        // Cat MFI-GRP e in ciorna sau validata, linia nu se crediteaza din Achizitii (R214).
        Task Credit() => InTransaction(sp => sp.GetRequiredService<Erp.Purchasing.Application.Invoices.AssetLineRegister>().EnsureFreeAsync(
            [new(groupInvoice, groupLine, 1, "Linia 1")], "faceti nota de credit", Ct), Database.OtherCompanyId);
        var refused = await Assert.ThrowsAsync<ErpException>(Credit);
        Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, refused.Code);
        Assert.Contains("transferul în grup (ciornă)", refused.Message, StringComparison.Ordinal);
        await Send(new CancelAssetIntake(intakeId, (await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId)).RowVersion),
            companyId: Database.OtherCompanyId);
        Assert.Equal("1", await Pending());
        await Credit();
        Assert.Empty(await Send(new GetGroupInvoiceMatches(groupInvoice), companyId: Database.OtherCompanyId));

        // Stornarea facturii readuce fisa (ciorna primitorului e deja anulata).
        var reason = await Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = N'EROARE'");
        var credit = await Send(new CreateInvoiceReversal(saved.Id, reason, "Transfer anulat"));
        await Send(new ValidateInvoice(credit.Id, (await Send(new GetInvoice(credit.Id))).Header.RowVersion));
        Assert.Equal((byte)4, (await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId)).Status);
        Assert.Equal((byte)2, await AssetStatus(laptop));

        // Partenerul de grup care e chiar firma vanzatoare e refuzat (65650) la validarea facturii.
        var self = await Query<int>("""
            UPDATE core.Partner SET IntraGroupCompanyId = @Company WHERE Id = @Id; SELECT @Id;
            """, new { Company = Database.CompanyId, Id = group });
        var wrong = await AssetDraft(self, laptop, 5_000m);
        Assert.Equal("FA_GROUP_PARTNER_NOT_COMPANY", await Code(async () =>
            await Send(new ValidateInvoice(wrong.Id, (await Send(new GetInvoice(wrong.Id))).Header.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A7")]
    public async Task After_a_merge_the_group_link_of_the_merged_partner_still_makes_the_invoice_a_group_transfer_and_names_the_seller()
    {
        // R128: unirea nu muta legatura cu grupul (IntraGroupCompanyId); partenerul pastrat, fara legatura, o mosteneste de la cel unit (N5.6).
        await Allow();
        var (laptop, _) = await Asset("Laptop Dell Latitude (grup, unire)", 4_200m);
        // Ceilalti parteneri care reprezinta firma vanzatoare (din alte teste ale clasei) se dezactiveaza, ca vanzatorul propus sa fie cel de aici.
        await Query<int>("UPDATE core.Partner SET IsActive = 0 WHERE IntraGroupCompanyId = @Company; SELECT 0;", new { Company = Database.CompanyId });
        List<int> created = [];
        async Task<int> Linked(string name, int? company)
        {
            created.Add(await GroupPartner(name, company));
            return created[^1];
        }

        Task Merge(int keep, int remove) => Query<int>("EXEC core.usp_Partner_Merge @KeepId = @keep, @RemoveId = @remove, @UserId = 1;", new { keep, remove });
        try
        {
            // Partenerul cu Id-ul cel mai mic reprezinta prima firma: vanzatorul propus la un transfer pornit din cealalta firma nu este el.
            var (firstKept, firstMerged) = (await Linked("Prima păstrată SRL", null), await Linked("Prima unită SRL", Database.CompanyId));
            await Merge(firstKept, firstMerged);
            var (groupKept, groupMerged) = (await Linked("Producție păstrată SRL", null), await Linked("Producție unită SRL", Database.OtherCompanyId));
            // Un partener in care s-au unit reprezentanti ai doua firme (cea vanzatoare si una cu Id mai mare) o reprezinta pe a doua, desi are Id-ul cel mai mic.
            var (mixedKept, mixedSeller, mixedOther) = (await Linked("Mixt păstrat SRL", null), await Linked("Mixt vânzător SRL", Database.CompanyId),
                await Linked("Mixt producție SRL", Database.OtherCompanyId));
            Assert.True(Database.OtherCompanyId > Database.CompanyId);
            await Merge(mixedKept, mixedSeller);
            await Merge(mixedKept, mixedOther);
            // Cel legat de alta firma chiar el nu reprezinta firma vanzatoare, orice s-ar uni in el.
            var (foreignKept, foreignMerged) = (await Linked("Străin păstrat SRL", Database.OtherCompanyId), await Linked("Străin unit SRL", Database.CompanyId));
            await Merge(foreignKept, foreignMerged);
            var (sellerKept, sellerMerged) = (await Linked("Distribuție păstrată SRL", null), await Linked("Distribuție unită SRL", Database.CompanyId));
            await Merge(groupKept, groupMerged);
            await Merge(sellerKept, sellerMerged);
            // Antet de iesire in ciorna al celeilalte firme, numai cat sa ceara vanzatorul.
            var (_, otherSeller) = await Query<(int TransactionTypeId, int? SellerPartnerId)>("""
                SET NOCOUNT ON;
                INSERT INTO fa.AssetDisposal (CompanyId, TransactionTypeId, DisposalKind, DocumentDate, CreatedBy)
                SELECT @Other, Id, 'GROUP', '2026-12-01', 1 FROM core.TransactionType WHERE Code = 'IMF-GRP' AND CompanyId IS NULL;
                DECLARE @Id bigint = SCOPE_IDENTITY();
                EXEC fa.usp_GroupTransfer_Source @CompanyId = @Other, @AssetDisposalId = @Id, @TargetCompanyId = @Company;
                """, new { Other = Database.OtherCompanyId, Company = Database.CompanyId });
            Assert.Equal((int?)groupKept, otherSeller);
            await Query<int>("UPDATE core.Partner SET IsActive = 0 WHERE Id = @firstKept; SELECT 0;", new { firstKept });
            // Factura catre partenerul pastrat: iesirea e IMF-GRP, iar ciorna MFI-GRP din firma primitoare are ca vanzator partenerul pastrat.
            var saved = await AssetDraft(groupKept, laptop, 4_000m);
            await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion));
            var disposal = await Send(new GetAssetDisposal(await SaleOf(saved.Id) ?? throw new InvalidOperationException("Factura validata nu are iesire.")));
            Assert.Equal(("IMF-GRP", DisposalKinds.Group), (disposal.TransactionCode, disposal.DisposalKind));
            var intakeId = await Query<long>("""
                SELECT i.Id FROM fa.AssetIntake AS i JOIN fa.AssetIntakeLine AS l ON l.AssetIntakeId = i.Id
                WHERE i.CompanyId = @Other AND l.SourceDocumentType = 'FixedAssets.AssetDisposal' AND l.SourceDocumentId = @Id
                """, new { Other = Database.OtherCompanyId, Id = disposal.Id });
            Assert.Equal((int?)sellerKept, (await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId)).PartnerId);
        }
        finally
        {
            // Partenerii legati de firme nu raman activi: celalalt test al clasei l-ar propune ca vanzator pe cel cu Id-ul cel mai mic.
            await Query<int>("UPDATE core.Partner SET IsActive = 0 WHERE Id IN @created; SELECT 0;", new { created });
        }
    }

    /// <summary>
    /// Vanzatorul storneaza FV-MF cat MFI-GRP e in ciorna: ciorna se anuleaza, dar linia facturii primitorului ramane inchisa (M5.8). Bunul nu a intrat in registru, deci
    /// nota de credit pe ea nu mai e oprita (R214), iar coada ramane fara linie si dupa nota.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.15-M5-A7")]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_group_invoice_can_be_credited_after_the_seller_reversed_the_sale_though_its_line_stays_closed()
    {
        await Allow();
        var (laptop, _) = await Asset("Laptop Dell Latitude (grup, stornat)", 4_200m);
        int[] partners = [await GroupPartner("Exemplu Primitor SRL", Database.OtherCompanyId), await GroupPartner("Exemplu Vânzător SRL", Database.CompanyId)];
        try
        {
            var saved = await AssetDraft(partners[0], laptop, 5_000m);
            await Send(new ValidateInvoice(saved.Id, (await Send(new GetInvoice(saved.Id))).Header.RowVersion));
            var intakeId = await Query<long>("""
                SELECT i.Id FROM fa.AssetIntake AS i JOIN fa.AssetIntakeLine AS l ON l.AssetIntakeId = i.Id
                WHERE i.CompanyId = @Other AND l.SourceDocumentType = 'FixedAssets.AssetDisposal' AND l.SourceDocumentId = @Id
                """, new { Other = Database.OtherCompanyId, Id = await SaleOf(saved.Id) });
            var intake = await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId);
            var (invoiceId, lineId) = await GroupSupplierInvoice(intake.PartnerId!.Value, intake.SourceDocumentRef!);
            await InTransaction(sp => sp.GetRequiredService<GroupInvoiceMatching>().OnInvoiceValidatedAsync(invoiceId, Ct), Database.OtherCompanyId);
            Task Credit() => InTransaction(sp => sp.GetRequiredService<Erp.Purchasing.Application.Invoices.AssetLineRegister>().EnsureFreeAsync(
                [new(invoiceId, lineId, 1, "Linia 1")], "faceti nota de credit", Ct), Database.OtherCompanyId);
            Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, (await Assert.ThrowsAsync<ErpException>(Credit)).Code);

            var reason = await Query<int>("SELECT Id FROM sales.ReasonCode WHERE CodeKey = N'EROARE'");
            var reversal = await Send(new CreateInvoiceReversal(saved.Id, reason, "Transfer anulat"));
            await Send(new ValidateInvoice(reversal.Id, (await Send(new GetInvoice(reversal.Id))).Header.RowVersion));

            Assert.Equal((byte)4, (await Send(new GetAssetIntake(intakeId), companyId: Database.OtherCompanyId)).Status);
            async Task<(decimal Closed, decimal Available)> Line()
            {
                IReadOnlyList<AvailableLine> lines = [];
                await InTransaction(async sp => lines = await sp.GetRequiredService<IDocumentLinkService>().GetAvailableAsync(
                    [new SourceLineKey("purch", "Purchasing.SupplierInvoice", invoiceId, lineId, FixedAssetConsumptionGroups.AssetIn)], Ct), Database.OtherCompanyId);
                return (lines.Single().Closed, lines.Single().Available);
            }

            Assert.Equal((1m, 0m), await Line());
            await Credit();

            await Query<long>(CreditNoteSql, new { invoiceId, lineId, docNo = "GRP-NC 1", qty = 1m, price = 5_000m, reason = (byte?)null });
            Assert.Equal(1m, (await Line()).Closed);
            Assert.DoesNotContain(await Send(new GetPendingAssetIntakes(), companyId: Database.OtherCompanyId), q => q.LineId == lineId);
        }
        finally
        {
            // Ca la testul dinainte: partenerii legati de firme nu raman activi.
            await Query<int>("UPDATE core.Partner SET IsActive = 0 WHERE Id IN @partners; SELECT 0;", new { partners });
        }
    }

    /// <summary>Partener activ care reprezinta o firma din grup.</summary>
    private Task<int> GroupPartner(string name, int? company) => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive,
            IntraGroupCompanyId, CreatedBy)
        VALUES (@Code, @Name, 1, @Fiscal, 1, 1, 1, N'Str. Fabricii 2', N'Cluj-Napoca', N'CJ', 'RO', 1, @Company, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = "G" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name, Fiscal = Random.Shared.Next(1000000, 9999999).ToString(), Company = company });

    /// <summary>Factura de furnizor validata a firmei primitoare (OtherCompanyId), cu o linie de mijloc fix, ca dupa importul din SPV (M5.8).</summary>
    private Task<(long InvoiceId, long LineId)> GroupSupplierInvoice(int partnerId, string docNo) => Query<(long, long)>("""
        DECLARE @Code nvarchar(40) = N'GRP-' + LEFT(CONVERT(nvarchar(36), NEWID()), 8), @Set int, @Uom int,
                @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, N'Laptop Dell Latitude (grup)', 2, @Set, @Uom, @Vat, 0, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, @Code, N'Laptop Dell Latitude (grup)', 1);
        DECLARE @Variant int = SCOPE_IDENTITY();
        INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode,
            ExchangeRate, [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, ValidatedAt, ValidatedBy, CreatedBy)
        SELECT @Company, 1, N'FF ' + @DocNo, t.Id, @Partner, @DocNo, CAST(SYSUTCDATETIME() AS date), CAST(SYSUTCDATETIME() AS date), 'RON', 1, 3, 5000, 1050, 6050,
               5000, 1050, 6050, SYSUTCDATETIME(), 1, 1
        FROM core.TransactionType AS t WHERE t.Id = (SELECT MIN(Id) FROM core.TransactionType WHERE DocumentType = 'Purchasing.SupplierInvoice' AND CompanyId IS NULL);
        DECLARE @Invoice bigint = SCOPE_IDENTITY();
        INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount,
            NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, NonStockAssetKind)
        VALUES (@Invoice, 1, 2, @Variant, @Uom, 1, 1, 1, 5000, 0, 5000, 5000, @Vat, 'A-S21', 100, 1050, 1050, 0, 1);
        SELECT @Invoice, CAST(SCOPE_IDENTITY() AS bigint);
        """, new { Company = Database.OtherCompanyId, Partner = partnerId, DocNo = docNo });

    private sealed class ValidVies : IViesClient
    {
        public Task<ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct) =>
            Task.FromResult(new ViesResult(true, RomaniaTime.Today(TimeProvider.System), null, null, null, null));
    }
}
