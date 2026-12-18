using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Rapoartele si deciziile care citesc note, registre sau fisiere, dupa unirea a doi parteneri (02.01, N5.6; SP-24; R124): notele si registrele raman pe
/// partenerul unit, iar citirea se face pe cel pastrat.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PartnerMergeReportsIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly End = new(2026, 12, 31);
    private static long sequence = 985_000;

    public PartnerMergeReportsIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.ChartManage, FinancePermissions.MappingManage, FinancePermissions.JournalEntryView,
            FinancePermissions.ManualEntryCreate, FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts,
            FinancePermissions.PeriodView, FinancePermissions.FiscalYearClose, FinancePermissions.ReportTrialBalance, FinancePermissions.ReportInventoryRegister]);

    [Fact]
    [Trait("Criteriu", "02.02-C5-3.2")]
    [Trait("Criteriu", "02.02-C5-3.3")]
    [Trait("Criteriu", "02.02-C1-4.4")]
    public async Task The_ledger_balance_inventory_register_and_alternative_mapping_read_the_entries_of_the_merged_partner_on_the_kept_one()
    {
        await EnsureYear();
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var (kept, merged) = (await Partner("Client păstrat"), await Partner("Client unit"));
        var chart = await Send(new SaveAltChart(null, Unique("UN"), "Plan unire", 1, "ro", false, true, [Database.CompanyId], null));
        async Task<int> Target(string code) => (await Send(new SaveAltGlAccount(null, chart.Id, null, code, code))).Id;
        var (special, general) = (await Target("1110"), await Target("1120"));
        Task<FinanceSaved> Rule(int priority, int? partner, int target) => Send(new SaveMappingRule(null, chart.Id, priority, 1, a["4111"], null, null, null, null, 0,
            null, null, partner, null, 0, null, null, null, 0, Start, null, true, null, [new(target, "100")], null));
        // Regula pe clientul unit trece pe cel pastrat la unire.
        await Rule(10, merged, special);
        await Rule(20, null, general);

        var day = new DateOnly(2026, 3, 10);
        await Entry(day, [new(a["4111"], 1, "1000", PartnerId: merged), new(a["5121"], 2, "1000")]);
        await Entry(day, [new(a["5121"], 1, "400"), new(a["4111"], 2, "400", PartnerId: kept)]);
        await MergePartners(kept, merged);

        // Fisa contului: aceeasi pe oricare dintre cei doi, cu numele celui pastrat.
        foreach (var partner in new[] { kept, merged })
        {
            var ledger = await Send(new GetAccountLedger("4111", Start, End, partner));
            Assert.Equal((2, "1000.00", "400.00", "600.00"), (ledger.LineCount, ledger.PeriodDebit, ledger.PeriodCredit, ledger.Closing));
            Assert.Equal(["Client păstrat"], ledger.Lines.Select(l => l.PartnerName).Distinct());
        }

        // Balanta pe partener: un singur rand, in planul romanesc si, dupa recalcularea lunii, in cel alternativ, pe contul regulii mutate.
        Task<TrialBalanceDto> Balance(int? chartId) => Send(new RunTrialBalance(Start, End, ChartId: chartId, ByPartner: true));
        var row = Assert.Single((await Balance(null)).Rows, r => r.AccountCode == "4111" && Ours(r.PartnerId));
        Assert.Equal((kept, "1000.00", "400.00", "600.00"), (row.PartnerId, row.PeriodDebit, row.PeriodCredit, row.ClosingDebit));
        await Query<int>("EXEC fin.usp_AltMapping_Apply @ChartId = @Chart, @CompanyId = @Company, @PeriodYear = 2026, @PeriodMonth = 3; SELECT 0;",
            new { Chart = chart.Id, Company = Database.CompanyId });
        var mapped = Assert.Single((await Balance(chart.Id)).Rows, r => Ours(r.PartnerId));
        Assert.Equal(("1110", kept, "1000.00", "400.00"), (mapped.AccountCode, mapped.PartnerId, mapped.PeriodDebit, mapped.PeriodCredit));
        foreach (var partner in new[] { kept, merged })
        {
            Assert.Equal("1110", Assert.Single((await Send(new SimulateMapping(chart.Id, "4111", PartnerId: partner, OnDate: day))).Targets).Code);
        }

        // Registrul inventar: un element pe partenerul pastrat, cu soldul net.
        Erp.Pdf.PdfSetup.Configure(null);
        await Send(new GenerateInventoryRegister(2026));
        var line = Assert.Single((await Send(new GetInventoryRegister(2026)))!.Lines, l => l.AccountCode == "4111" && Ours(l.PartnerId));
        Assert.Equal((kept, "Client păstrat", (byte)1, "600.00"), (line.PartnerId, line.PartnerName, line.Side, line.BookValue));

        // Celelalte teste ale clasei scriu in aceeasi baza.
        bool Ours(int? partner) => partner == kept || partner == merged;
    }

    [Fact]
    [Trait("Criteriu", "02.02-C1-4.4")]
    public async Task An_entry_posted_before_the_worker_moves_the_mapping_rule_still_finds_the_rule_of_the_merged_partner()
    {
        await EnsureYear();
        var a = (await Send(new GetGlAccounts())).ToDictionary(x => x.Code, x => x.Id);
        var (kept, merged) = (await Partner("Regulă păstrat"), await Partner("Regulă unit"));
        var chart = await Send(new SaveAltChart(null, Unique("UR"), "Plan regulă", 1, "ro", false, true, [Database.CompanyId], null));
        async Task<int> Target(string code) => (await Send(new SaveAltGlAccount(null, chart.Id, null, code, code))).Id;
        var (special, general) = (await Target("1110"), await Target("1120"));
        Task<FinanceSaved> Rule(int priority, int? partner, int target) => Send(new SaveMappingRule(null, chart.Id, priority, 1, a["4111"], null, null, null, null, 0,
            null, null, partner, null, 0, null, null, null, 0, Start, null, true, null, [new(target, "100")], null));
        await Rule(10, merged, special);
        await Rule(20, null, general);

        // Unirea e salvata, dar regula e inca pe cel unit: notele oricaruia dintre cei doi ajung pe contul ei, nu pe cel al regulii generale.
        await MergePartners(kept, merged, consume: false);
        var day = new DateOnly(2026, 5, 11);
        await Entry(day, [new(a["4111"], 1, "70", PartnerId: merged), new(a["5121"], 2, "70")]);
        await Entry(day, [new(a["4111"], 1, "30", PartnerId: kept), new(a["5121"], 2, "30")]);
        Assert.Equal([("1110", 30m), ("1110", 70m)], await Mapped());
        foreach (var partner in new[] { kept, merged })
        {
            Assert.Equal("1110", Assert.Single((await Send(new SimulateMapping(chart.Id, "4111", PartnerId: partner, OnDate: day))).Targets).Code);
        }

        // Un partener fara legatura cu ei ramane pe regula generala; dupa consumator, recalcularea nu schimba nimic.
        Assert.Equal("1120", Assert.Single((await Send(new SimulateMapping(chart.Id, "4111", PartnerId: await Partner("Alt client"), OnDate: day))).Targets).Code);
        await ConsumePartnerMerge(kept, merged);
        await Query<int>("EXEC fin.usp_AltMapping_Apply @ChartId = @Chart, @CompanyId = @Company, @PeriodYear = 2026, @PeriodMonth = 5; SELECT 0;",
            new { Chart = chart.Id, Company = Database.CompanyId });
        Assert.Equal([("1110", 30m), ("1110", 70m)], await Mapped());

        Task<IReadOnlyList<(string, decimal)>> Mapped() => QueryList<(string, decimal)>("""
            SELECT t.Code, m.AmountRon FROM fin.JournalLineAltAccount AS m JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId JOIN fin.GlAccount AS t ON t.Id = m.TargetAccountId
            WHERE m.ChartId = @Chart AND l.PartnerId IN (@kept, @merged) ORDER BY m.AmountRon
            """, new { Chart = chart.Id, kept, merged });
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-4.2")]
    public async Task The_vat_register_adds_the_merged_partner_to_the_kept_one_but_keeps_the_fiscal_code_of_each_document()
    {
        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("UN") });
        await Query<int>("INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1); SELECT 0;",
            new { Company = Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var day = new DateOnly(2026, 4, 10);
        // Doua persoane fizice (fara cod fiscal, R156): facturile de dinainte si de dupa unire, fara cod, intr-un singur rand pe cel pastrat.
        var (kept, merged) = (await Partner("PF păstrat", type: 4, fiscalCode: null), await Partner("PF unit", type: 4, fiscalCode: null));
        await Sale(merged, 1210m, 210m, day);
        await MergePartners(kept, merged);
        await Sale(kept, 605m, 105m, day);
        // Coduri fiscale diferite: doua randuri, fiecare cu codul de pe document, amandoua pe partenerul pastrat.
        var (keptFirm, mergedFirm) = (await Partner("Firmă păstrată", fiscalCode: "RO11220011"), await Partner("Firmă unită", fiscalCode: "RO11220022"));
        await Sale(mergedFirm, 121m, 21m, day);
        await Sale(keptFirm, 242m, 42m, day);
        await MergePartners(keptFirm, mergedFirm);

        var rows = await InTransaction(sp => sp.GetRequiredService<ITaxReturnStore>().VatByPartnerAsync(Database.CompanyId, new(2026, 4, 1), new(2026, 4, 30), Ct));
        Assert.Equal([(kept, (string?)null, 2, 1500m, 315m)], Of(kept));
        Assert.Equal([(keptFirm, "RO11220011", 1, 200m, 42m), (keptFirm, "RO11220022", 1, 100m, 21m)], Of(keptFirm));
        Assert.DoesNotContain(rows, r => r.PartnerId == merged || r.PartnerId == mergedFirm);

        IEnumerable<(int?, string?, int, decimal, decimal)> Of(int partner) => rows.Where(r => r.PartnerId == partner).OrderBy(r => r.PartnerFiscalCode, StringComparer.Ordinal)
            .Select(r => (r.PartnerId, r.PartnerFiscalCode, r.Documents, r.BaseRon, r.VatRon));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task Opening_balances_confirmed_after_a_merge_go_to_the_kept_partner_and_a_repeated_batch_adds_nothing()
    {
        var (kept, merged) = (await Partner("Sold păstrat"), await Partner("Sold unit"));
        var date = new DateOnly(2025, 12, 31);
        // Fisierul a fost validat inainte de unire, deci lotul are inca partenerul unit.
        OpeningItemRow[] rows = [new(1, merged, PartnerRole.Customer, OpenItemKind.OpeningBalance, "SI-1", "SI-1", date, date, "RON", 1m, 500m, 500m, 0m, false),
            new(2, kept, PartnerRole.Customer, OpenItemKind.OpeningBalance, "SI-1", "SI-1", date, date, "RON", 1m, 200m, 200m, 0m, false)];
        await MergePartners(kept, merged);
        Task<int> Import() => InTransaction(sp => sp.GetRequiredService<Application.Settlement.IOpeningBalanceStore>().ImportAsync(Database.CompanyId, rows, 1, Ct));

        Assert.Equal((2, 0), (await Import(), await Import()));
        Assert.Equal([(kept, 200m), (kept, 500m)], await QueryList<(int, decimal)>(
            "SELECT PartnerId, OpenAmount FROM fin.OpenItem WHERE SourceDocumentType = 'Finance.OpeningBalance' AND PartnerId IN (@kept, @merged) ORDER BY OpenAmount", new { kept, merged }));
        Assert.Equal([kept], await QueryList<int>("SELECT PartnerId FROM fin.PartnerFinanceProfile WHERE CompanyId = @CompanyId AND Role = 1 AND PartnerId IN (@kept, @merged)",
            new { Database.CompanyId, kept, merged }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task Opening_balances_imported_before_the_worker_moves_the_profile_do_not_replace_the_settings_of_the_merged_partner()
    {
        var (kept, merged) = (await Partner("Profil păstrat"), await Partner("Profil unit"));
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, PenaltyGraceDays, IsPaymentBlocked, BlockReason, CreatedBy)
            VALUES (@CompanyId, @merged, 2, 7, 1, N'Litigiu', 1); SELECT 0;
            """, new { Database.CompanyId, merged });
        await MergePartners(kept, merged, consume: false);
        var date = new DateOnly(2025, 12, 31);
        OpeningItemRow[] rows = [new(1, merged, PartnerRole.Supplier, OpenItemKind.OpeningBalance, "SI-2", "SI-2", date, date, "RON", 1m, 300m, 300m, 0m, false)];
        Assert.Equal(1, await InTransaction(sp => sp.GetRequiredService<Application.Settlement.IOpeningBalanceStore>().ImportAsync(Database.CompanyId, rows, 1, Ct)));
        await ConsumePartnerMerge(kept, merged);

        // Un singur profil, al celui pastrat, cu setarile celui unit.
        Assert.Equal([(kept, 7, true, "Litigiu")], await QueryList<(int, int, bool, string)>("""
            SELECT PartnerId, PenaltyGraceDays, IsPaymentBlocked, BlockReason FROM fin.PartnerFinanceProfile WHERE CompanyId = @CompanyId AND Role = 2 AND PartnerId IN (@kept, @merged)
            """, new { Database.CompanyId, kept, merged }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task An_open_item_created_before_the_worker_moves_the_profile_keeps_the_settings_and_payment_block_of_the_merged_partner()
    {
        var (kept, merged) = (await Partner("Partidă păstrat"), await Partner("Partidă unit"));
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, AutoAllocationMode, PenaltyGraceDays, IsPaymentBlocked, BlockReason, CreatedBy)
            VALUES (@CompanyId, @merged, 1, 3, 9, 1, N'Litigiu', 1); SELECT 0;
            """, new { Database.CompanyId, merged });
        await MergePartners(kept, merged, consume: false);
        var date = new DateOnly(2026, 3, 10);
        var item = new OpenItemRecord(Database.CompanyId, kept, PartnerRole.Customer, OpenItemKind.Invoice, "Test", "Test.R129", kept, "1", "R129-1", date, date,
            date.AddDays(30), "RON", 1m, 100m, 100m, 0m, 0m, false, null, EInvoiceStatus.NotApplicable, null, null, null, null, []);

        // Partida noua, inainte de consumator: alocarea si blocarea vin de la profilul celui unit, fara alt profil pe cel pastrat.
        var created = await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().CreateItemAsync(item, 1, Ct));
        Assert.Equal((true, AutoAllocationMode.None, true), (created.Created, created.Mode, created.IsPartnerPaymentBlocked));
        await ConsumePartnerMerge(kept, merged);

        // Un singur profil, al celui pastrat, cu setarile celui unit.
        Assert.Equal([(kept, (byte)3, 9, true, "Litigiu")], await QueryList<(int, byte, int, bool, string)>("""
            SELECT PartnerId, AutoAllocationMode, PenaltyGraceDays, IsPaymentBlocked, BlockReason FROM fin.PartnerFinanceProfile
            WHERE CompanyId = @CompanyId AND Role = 1 AND PartnerId IN (@kept, @merged)
            """, new { Database.CompanyId, kept, merged }));
    }

    private async Task EnsureYear()
    {
        if (!(await Send(new GetAccountingPeriods())).Any(y => y.Year == 2026))
        {
            await Send(new CreateFiscalYear(2026));
        }
    }

    private async Task Sale(int partner, decimal total, decimal vat, DateOnly day)
    {
        var id = Interlocked.Increment(ref sequence);
        var invoice = new FacturaEmisa(id, partner, $"FV-{id}", day, day, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(day.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        var posted = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.SalesInvoice(invoice), Ct));
        Assert.True(posted.Posted, posted.Details);
    }

    private async Task Entry(DateOnly day, JournalLineInput[] lines)
    {
        var journal = (await Send(new GetJournals())).Single(j => j.Code == "DV").Id;
        var draft = await Send(new SaveManualEntry(null, journal, day, "Test unire", null, lines));
        await Send(new ValidateManualEntry(draft.Id, (await Send(new GetJournalEntry(draft.Id))).RowVersion));
    }

    private Task<int> Partner(string name, byte type = 1, string? fiscalCode = "") => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, @Name, @Type, @FiscalCode, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = Unique("UN-"), Name = name, Type = type, FiscalCode = fiscalCode?.Length == 0 ? Unique("RO8") : fiscalCode });
}
