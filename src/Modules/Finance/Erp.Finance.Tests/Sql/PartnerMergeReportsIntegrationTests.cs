using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Accounts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Application.Periods;
using Erp.Finance.Application.Reporting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Rapoartele si deciziile care citesc note, registre sau fisiere, dupa unirea a doi parteneri (02.01, N5.6; SP-24; R124): notele si registrele raman pe
/// partenerul unit, iar citirea se face pe cel pastrat.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PartnerMergeReportsIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly End = new(2026, 12, 31);
    private static long sequence = 985_000;

    public PartnerMergeReportsIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.AccountView, FinancePermissions.ChartManage, FinancePermissions.MappingManage, FinancePermissions.JournalEntryView,
            FinancePermissions.ManualEntryCreate, FinancePermissions.ManualEntryValidate, FinancePermissions.ManualEntryControlledAccounts,
            FinancePermissions.PeriodView, FinancePermissions.FiscalYearClose, FinancePermissions.ReportTrialBalance, FinancePermissions.ReportInventoryRegister,
            FinancePermissions.OpeningBalanceImport]);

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

    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task An_opening_balance_imported_on_either_merged_partner_is_not_imported_again_on_the_other()
    {
        var (kept, merged) = (await Partner("Reluat păstrat"), await Partner("Reluat unit"));
        var date = new DateOnly(2025, 12, 31);
        OpeningItemRow Row(int number, int partner, string document, decimal amount, DateOnly? day = null, string currency = "RON") => new(number, partner, PartnerRole.Supplier,
            OpenItemKind.OpeningBalance, document, document, day ?? date, day ?? date, currency, 1m, amount, amount, 0m, false);
        Task<int> Import(params OpeningItemRow[] rows) => InTransaction(sp => sp.GetRequiredService<Application.Settlement.IOpeningBalanceStore>().ImportAsync(Database.CompanyId, rows, 1, Ct));

        // Doua fisiere validate inaintea confirmarii lor: primul cu partenerul unit, al doilea, dupa unire, cu cel pastrat.
        await Import(Row(1, merged, "R157-1", 500m));
        await MergePartners(kept, merged);
        Assert.Equal(0, await Import(Row(1, kept, "R157-1", 500m)));

        // Acelasi numar cu alta suma, data sau moneda e alt document.
        Assert.Equal((1, 1, 1), (await Import(Row(1, merged, "R157-2", 500m)), await Import(Row(1, kept, "R157-2", 200m)), await Import(Row(1, merged, "R157-3", 500m))));
        Assert.Equal((1, 1), (await Import(Row(1, kept, "R157-3", 500m, date.AddDays(-1))), await Import(Row(1, merged, "R157-4", 500m))));
        Assert.Equal(1, await Import(Row(1, kept, "R157-4", 500m, currency: "EUR")));

        // Scris de doua ori in acelasi lot, cu ambii parteneri: intra o data; reluarea nu adauga nimic.
        OpeningItemRow[] twice = [Row(1, merged, "R157-5", 80m), Row(2, kept, "R157-5", 80m), Row(3, kept, "R157-6", 90m)];
        Assert.Equal((2, 0), (await Import(twice), await Import(twice)));

        // Dublura se socoteste numai fata de un rand care intra: „R157-7” al celui unit e importat deja (cu alta suma), deci documentul celui pastrat nu se pierde.
        await Import(Row(1, merged, "R157-7", 500m));
        Assert.Equal(1, await Import(Row(1, merged, "R157-7", 200m), Row(2, kept, "R157-7", 200m)));
        Assert.Equal([(merged, 500m), (kept, 200m)], await QueryList<(int, decimal)>("""
            SELECT CAST(SourceDocumentId AS int), Amount FROM fin.OpenItem
            WHERE CompanyId = @CompanyId AND SourceDocumentType = 'Finance.OpeningBalance' AND SourceLineKey = N'R157-7' ORDER BY Id
            """, new { Database.CompanyId }));
    }

    /// <summary>R157: verificarea fisierului si importul au aceeasi regula, deci ce arata verificarea ca intra chiar intra, si numai atat.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task The_opening_balance_file_is_checked_with_the_same_rule_as_its_import_when_the_partners_were_merged()
    {
        var (kept, merged) = (await Partner("Fișier păstrat"), await Partner("Fișier unit"));
        var codes = await QueryList<string>("SELECT Code FROM core.Partner WHERE Id IN (@kept, @merged) ORDER BY Id", new { kept, merged });
        Task<OpeningImportDto> Upload(params (string Partner, string Number, string Open, string Date, string Currency)[] rows) => UploadOpening(
            [.. rows.Select(r => (IReadOnlyList<string?>)[r.Partner, "Furnizor", "Factură", r.Number, r.Date, null, r.Currency, r.Currency == "RON" ? null : "5", r.Open, r.Open, "Nu", null])]);
        async Task<int> Import(OpeningImportDto file)
        {
            var before = await Items();
            while (!(await Send(new ImportOpeningOpenItems(file.JobId))).Done)
            {
            }

            return (await Items()).Count - before.Count;
        }

        Task<IReadOnlyList<(int Source, int Partner, string Number, decimal Amount)>> Items() => QueryList<(int, int, string, decimal)>("""
            SELECT CAST(SourceDocumentId AS int), PartnerId, DocumentNo, Amount FROM fin.OpenItem
            WHERE CompanyId = @CompanyId AND SourceDocumentType = 'Finance.OpeningBalance' AND SourceDocumentId IN (@kept, @merged) ORDER BY DocumentNo, Id
            """, new { Database.CompanyId, kept, merged });
        const string Date = "2025-12-31";
        Assert.Equal(5, await Import(await Upload((codes[1], "F1", "500", Date, "RON"), (codes[1], "F2", "300", Date, "RON"), (codes[1], "F3", "700", Date, "RON"), (codes[1], "F7", "700", Date, "RON"),
            (codes[1], "F8", "90", Date, "RON"))));
        await MergePartners(kept, merged);

        var file = await Upload(
            (codes[0], "F1", "500", Date, "RON"),         // 1: acelasi document, pe celalalt partener: importat
            (codes[1], "F2", "999", Date, "RON"),         // 2: acelasi partener si numar: importat, orice suma ar avea
            (codes[1], "F3", "200", Date, "RON"),         // 3: la fel
            (codes[0], "F3", "200", Date, "RON"),         // 4: documentul celui pastrat; randul 3 nu intra, deci nu e dublura lui
            (codes[0], "F2", "300", "2025-12-30", "RON"), // 5: alta data = alt document
            (codes[0], "F4", "80", Date, "RON"),          // 6: nou
            (codes[1], "F4", "80", Date, "RON"),          // 7: dublura randului 6
            (codes[0], "F5", "60", Date, "RON"),          // 8 si 9: acelasi numar, alta suma = documente diferite
            (codes[1], "F5", "40", Date, "RON"),
            (codes[0], "F6", "10", Date, "RON"),          // 10 si 11: alta moneda = documente diferite
            (codes[1], "F6", "10", Date, "EUR"),
            (codes[0], "F6", "11", Date, "RON"),          // 12: acelasi partener si numar ca randul 10
            (codes[0], "F7", "200", Date, "RON"),         // 13: ca randul 4
            (codes[1], "F7", "200", Date, "RON"),         // 14: importat (acelasi partener si numar), nu dublura randului 13
            (codes[0], "F8", "90", Date, "EUR"));         // 15: alta moneda decat documentul importat al celui unit = alt document
        int[] Rows(IReadOnlyList<OpeningIssueDto> issues) => [.. issues.Select(i => i.Row - 1)];
        Assert.Equal([7, 12], Rows(file.Errors));
        Assert.Equal([1, 2, 3, 14], Rows(file.Warnings));
        Assert.Equal((9, 9), (file.ValidRows, await Import(file)));

        // Partidele sunt ale partenerului efectiv, iar cheia sursei ramane a celui din fisier: reluarea aceluiasi fisier nu mai adauga nimic.
        Assert.Equal([(merged, merged, "F1", -500m), (merged, merged, "F2", -300m), (kept, kept, "F2", -300m), (merged, merged, "F3", -700m), (kept, kept, "F3", -200m), (kept, kept, "F4", -80m),
            (kept, kept, "F5", -60m), (merged, kept, "F5", -40m), (kept, kept, "F6", -10m), (merged, kept, "F6", -10m), (merged, merged, "F7", -700m), (kept, kept, "F7", -200m),
            (merged, merged, "F8", -90m), (kept, kept, "F8", -90m)], await Items());
        var again = await Upload((codes[0], "F5", "60", Date, "RON"), (codes[1], "F5", "40", Date, "RON"), (codes[1], "F4", "80", Date, "RON"), (codes[1], "F6", "10", Date, "EUR"));
        Assert.Equal((0, 4), (again.ValidRows, again.ExistingRows));
    }

    /// <summary>
    /// R157: partidele importate inainte se cauta dupa cheia sursei, oricat de mica e tabela: importul ruleaza la pornire, cu tabela goala, cand serverul ar
    /// alege sa o parcurga si ar bloca si partidele celorlalti.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-A13")]
    public async Task Importing_opening_balances_looks_up_the_imported_items_by_their_source_and_never_scans_the_open_items()
    {
        var access = await PlannedAccess("DECLARE @Rows fin.OpeningItemList; EXEC fin.usp_OpeningBalance_Import @CompanyId = 1, @Rows = @Rows, @UserId = 1;",
            "INSERT INTO @New", "OpenItem");
        Assert.Contains(("[UX_OpenItem_Source]", true, true), access);
        Assert.All(access, a => Assert.True(a.Seek));
    }

    /// <summary>R159: intre unire si consumatorul Finantelor, profilul e inca pe partenerul unit; citirile dau aceleasi raspunsuri ca dupa mutarea lui.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task Until_the_worker_moves_it_the_profile_of_the_merged_partner_still_rules_payments_penalties_and_confirmations()
    {
        var (kept, merged, clean, foreign) = (await Partner("Setări păstrat"), await Partner("Setări unit"), await Partner("Fără blocare"), await Partner("Blocat în altă firmă"));
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, AutoAllocationMode, PenaltyRatePerDay, PenaltyGraceDays, PenaltyCapAtPrincipal,
                ApplyFixedRecoveryCost, IsPaymentBlocked, BlockReason, BalanceConfirmationEmail, CrossCurrencyRule, CrossCurrencyMarkupPercent, PaymentPriority, CreatedBy)
            VALUES (@CompanyId, @merged, 1, 3, 0.5, 4, 1, 1, 0, NULL, N'solduri@unit.ro', 2, 1.5, 3, 1), (@CompanyId, @merged, 2, 2, 0, 0, 0, 0, 1, N'Litigiu', NULL, NULL, NULL, 1, 1),
                (@OtherCompanyId, @foreign, 2, 2, 0, 0, 0, 0, 1, N'Altă firmă', NULL, NULL, NULL, 1, 1);
            SELECT 0;
            """, new { Database.CompanyId, Database.OtherCompanyId, merged, foreign });
        var day = new DateOnly(2026, 2, 2);
        async Task<long> Item(int partner, PartnerRole role, decimal amount, string number) => (await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().CreateItemAsync(
            new OpenItemRecord(Database.CompanyId, partner, role, OpenItemKind.Invoice, "Test", "Test.R159", Interlocked.Increment(ref sequence), "1", number, day, day, day, "RON", 1m,
                amount, amount, 0m, 0m, false, null, EInvoiceStatus.NotApplicable, null, null, null, null, []), 1, Ct))).Id;
        var sale = await Item(merged, PartnerRole.Customer, 1000m, "R159-V");
        var purchase = await Item(merged, PartnerRole.Supplier, -300m, "R159-C");
        var other = await Item(foreign, PartnerRole.Supplier, -40m, "R159-F");
        var confirmation = await Query<int>("""
            INSERT INTO fin.BalanceConfirmationBatch (CompanyId, Number, AsOfDate, Role, MinBalance, CreatedBy) VALUES (@CompanyId, N'R159', '2026-02-28', 1, 0, 1);
            INSERT INTO fin.BalanceConfirmation (CompanyId, BatchId, PartnerId, Role, Number, AsOfDate, OurBalance)
            VALUES (@CompanyId, SCOPE_IDENTITY(), @merged, 1, N'R159', '2026-02-28', 1000); SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, merged });
        await MergePartners(kept, merged, consume: false);
        await MergePartners(clean, foreign, consume: false);

        async Task<Settings> Read()
        {
            var due = await QueryList<dynamic>("EXEC fin.usp_DueSchedule_Items @CompanyId = @CompanyId, @Role = 2, @Day = @day", new { Database.CompanyId, day });
            var orders = await QueryList<dynamic>("EXEC fin.usp_OpenItem_ForPaymentOrders @CompanyId = @CompanyId, @Ids = @ids", new { Database.CompanyId, ids = $"[{purchase},{other}]" });
            var candidates = await QueryList<dynamic>("EXEC fin.usp_PaymentProposal_Candidates @CompanyId = @CompanyId, @DueUntil = @day", new { Database.CompanyId, day });
            var penalty = Assert.Single(await QueryList<dynamic>("EXEC fin.usp_Penalty_Sources @CompanyId = @CompanyId, @PartnerId = @kept, @PeriodFrom = '2026-02-01', @PeriodTo = '2026-02-28'",
                new { Database.CompanyId, kept }));
            var locked = Assert.Single(await QueryList<dynamic>("EXEC fin.usp_OpenItem_LockForAllocation @CompanyId = @CompanyId, @Ids = @ids", new { Database.CompanyId, ids = $"[{sale}]" }));
            var email = Assert.Single(await QueryList<dynamic>("EXEC fin.usp_BalanceConfirmation_Get @CompanyId = @CompanyId, @Id = @confirmation", new { Database.CompanyId, confirmation }));
            var customer = await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().GetProfileAsync(Database.CompanyId, merged, PartnerRole.Customer, Ct));
            var supplier = await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().GetProfileAsync(Database.CompanyId, kept, PartnerRole.Supplier, Ct));
            bool Blocked(IReadOnlyList<dynamic> from, long id) => Assert.Single(from, r => (long)r.OpenItemId == id).PartnerBlocked;
            return new Settings((Blocked(due, purchase), Blocked(due, other)), (Blocked(orders, purchase), Blocked(orders, other)),
                [.. candidates.Select(c => (long)c.OpenItemId).Where(id => id == purchase || id == other)],
                ((decimal)penalty.RatePerDay, (int)penalty.GraceDays, (bool)penalty.CapAtPrincipal, (bool)penalty.ApplyFixedRecoveryCost),
                ((byte?)locked.CrossCurrencyRule, (decimal?)locked.CrossCurrencyMarkupPercent), (string?)email.Email,
                (customer.PartnerId, customer.AutoAllocationMode, customer.PenaltyRatePerDay, customer.PenaltyGraceDays, customer.PenaltyCapAtPrincipal, customer.ApplyFixedRecoveryCost, customer.BalanceConfirmationEmail),
                (supplier.PartnerId, supplier.IsPaymentBlocked, supplier.BlockReason));
        }

        void Check(Settings s)
        {
            // Blocarea la plata din alta firma nu conteaza aici.
            Assert.Equal(((true, false), (true, false)), (s.Due, s.Orders));
            Assert.Equal([other], s.Proposed);
            Assert.Equal((0.5m, 4, true, true), s.Penalty);
            Assert.Equal(((byte?)2, (decimal?)1.5m), s.CrossCurrency);
            Assert.Equal("solduri@unit.ro", s.Email);
            Assert.Equal((kept, AutoAllocationMode.None, "0.5", 4, true, true, "solduri@unit.ro"), s.Customer);
            Assert.Equal((kept, true, "Litigiu"), s.Supplier);
        }

        Check(await Read());
        await ConsumePartnerMerge(kept, merged);
        await ConsumePartnerMerge(clean, foreign);
        Check(await Read());
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task Until_the_worker_moves_it_the_payment_priority_of_the_merged_supplier_orders_the_proposal()
    {
        var (kept, merged, usual) = (await Partner("Prioritar păstrat"), await Partner("Prioritar unit"), await Partner("Obișnuit"));
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, PaymentPriority, CreatedBy) VALUES (@CompanyId, @merged, 2, 1, 1); SELECT 0;
            """, new { Database.CompanyId, merged });
        var day = new DateOnly(2026, 2, 3);
        async Task<long> Item(int partner) => (await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().CreateItemAsync(new OpenItemRecord(Database.CompanyId, partner,
            PartnerRole.Supplier, OpenItemKind.Invoice, "Test", "Test.R159", Interlocked.Increment(ref sequence), "1", Unique("R159-"), day, day, day, "RON", 1m, -10m, -10m, 0m, 0m, false,
            null, EInvoiceStatus.NotApplicable, null, null, null, null, []), 1, Ct))).Id;
        var (second, first) = (await Item(usual), await Item(merged));
        await MergePartners(kept, merged, consume: false);
        Task<IReadOnlyList<(long, byte)>> Candidates(int? priority) => QueryList<(long, byte)>("""
            DECLARE @C TABLE (OpenItemId bigint, PartnerId int, PartnerName nvarchar(200), DocumentNo nvarchar(50), DueDate date, CurrencyCode char(3), OpenAmount decimal(19,2), DueAmount decimal(19,2),
                ExchangeRate decimal(19,6), PaymentPriority tinyint, PreferredTreasuryAccountId int, AnafInactive bit, EInvoiceStatus tinyint, SpvExempt bit, PartnerBankAccountId int, Place int IDENTITY);
            INSERT INTO @C (OpenItemId, PartnerId, PartnerName, DocumentNo, DueDate, CurrencyCode, OpenAmount, DueAmount, ExchangeRate, PaymentPriority, PreferredTreasuryAccountId, AnafInactive,
                EInvoiceStatus, SpvExempt, PartnerBankAccountId)
            EXEC fin.usp_PaymentProposal_Candidates @CompanyId = @CompanyId, @DueUntil = @day, @MaxPriority = @priority;
            SELECT OpenItemId, PaymentPriority FROM @C WHERE OpenItemId IN (@first, @second) ORDER BY Place;
            """, new { Database.CompanyId, day, priority, first, second });

        Assert.Equal([(first, (byte)1), (second, (byte)3)], await Candidates(null));
        Assert.Equal([(first, (byte)1)], await Candidates(1));
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task After_a_merge_the_payment_block_keeps_both_reasons_and_ends_when_the_kept_partner_is_unblocked()
    {
        var (kept, merged, early, late) = (await Partner("Blocat păstrat"), await Partner("Blocat unit"), await Partner("Deblocat păstrat"), await Partner("Deblocat unit"));
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, IsPaymentBlocked, BlockReason, CreatedBy)
            VALUES (@CompanyId, @kept, 2, 1, N'Litigiu', 1), (@CompanyId, @merged, 2, 1, N'Cont greșit', 1), (@CompanyId, @late, 2, 1, N'Verificare', 1), (@OtherCompanyId, @late, 2, 1, N'Altă firmă', 1);
            SELECT 0;
            """, new { Database.CompanyId, Database.OtherCompanyId, kept, merged, late });
        async Task Unblock(int partner) => await SaveProfile(partner, null, (await Profile(partner)).RowVersion);
        async Task<bool> NewItemBlocked(int partner) => (await NewSupplierItem(partner, new DateOnly(2026, 2, 4))).IsPartnerPaymentBlocked;

        // Ambii blocati: motivele raman amandoua; consumatorul reluat nu le repeta.
        await MergePartners(kept, merged);
        await ConsumePartnerMerge(kept, merged);
        Assert.Equal((true, "Litigiu; Cont greșit"), ((await Profile(kept)).IsPaymentBlocked, (await Profile(kept)).BlockReason));
        Assert.True(await NewItemBlocked(kept));
        await Unblock(kept);
        Assert.False((await Profile(kept)).IsPaymentBlocked);
        Assert.False(await NewItemBlocked(kept));

        // Deblocat inainte ca Worker-ul sa mute profilul: hotararea ramane si dupa el; blocarea din alta firma nu se atinge.
        await MergePartners(early, late, consume: false);
        Assert.Equal((true, "Verificare"), ((await Profile(early)).IsPaymentBlocked, (await Profile(early)).BlockReason));
        await Unblock(early);
        Assert.False((await Profile(early)).IsPaymentBlocked);
        await ConsumePartnerMerge(early, late);
        Assert.False((await Profile(early)).IsPaymentBlocked);
        Assert.False(await NewItemBlocked(early));
        Assert.Equal([(early, true, "Altă firmă")], await QueryList<(int, bool, string)>(
            "SELECT PartnerId, IsPaymentBlocked, BlockReason FROM fin.PartnerFinanceProfile WHERE CompanyId = @OtherCompanyId AND PartnerId IN (@early, @late)", new { Database.OtherCompanyId, early, late }));
    }

    /// <summary>
    /// R159: motivele se compara intregi, se taie cat incape in coloana (500 de unitati UTF-16, fara jumatati de emoji), iar o salvare cu blocarea pastrata, facuta
    /// inaintea consumatorului, nu pierde motivul niciunuia dintre cei uniti.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task No_payment_block_reason_is_lost_by_a_merge_or_by_saving_the_profile_before_the_worker_moves_it()
    {
        var (similar, similarMerged, lengthy, lengthyMerged) = (await Partner("Motiv păstrat"), await Partner("Motiv unit"), await Partner("Motiv lung păstrat"), await Partner("Motiv lung unit"));
        await Block(similar, "Litigiu 12");
        await Block(similarMerged, "Litigiu 1");
        // Al 500-lea caracter e un emoji (unitatile 500 si 501): se taie intreg, ca in coloana sa nu ajunga jumatate din el.
        var (first, second) = (new string('a', 300), new string('b', 197) + "\U0001F512 și restul motivului");
        await Block(lengthy, first);
        await Block(lengthyMerged, second);
        await MergePartners(similar, similarMerged);
        await MergePartners(lengthy, lengthyMerged);
        Assert.Equal("Litigiu 12; Litigiu 1", (await Profile(similar)).BlockReason);
        Assert.Equal($"{first}; {second}"[..499], (await Profile(lengthy)).BlockReason);

        var (kept, one, two, three) = (await Partner("Trei motive păstrat"), await Partner("Trei motive 1"), await Partner("Trei motive 2"), await Partner("Trei motive 3"));
        await Block(kept, "Litigiu");
        await Block(one, "Cont greșit");
        await Block(two, "Verificare");
        await Block(three, "Litigiu");
        foreach (var merged in new[] { two, one, three })
        {
            await MergePartners(kept, merged, consume: false);
        }

        // Al pastratului intai, apoi in ordinea Id-urilor; acelasi motiv o singura data.
        var read = await Profile(kept);
        Assert.Equal((true, "Litigiu; Cont greșit; Verificare"), (read.IsPaymentBlocked, read.BlockReason));
        var version = await SaveProfile(kept, read.BlockReason, read.RowVersion, graceDays: 5);
        Assert.Equal(version, (await Profile(kept)).RowVersion);
        foreach (var merged in new[] { two, one, three })
        {
            await ConsumePartnerMerge(kept, merged);
        }

        var after = await Profile(kept);
        Assert.Equal((true, "Litigiu; Cont greșit; Verificare", 5), (after.IsPaymentBlocked, after.BlockReason, after.PenaltyGraceDays));
        await SaveProfile(kept, null, after.RowVersion);
        Assert.Equal((false, null), ((await Profile(kept)).IsPaymentBlocked, (await Profile(kept)).BlockReason));
    }

    /// <summary>R159 (SP-18): formularul citit inainte de unire nu stinge blocarea celui unit, pe care utilizatorul n-a vazut-o.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task A_profile_read_before_the_merge_cannot_end_the_payment_block_of_the_merged_partner(bool ownProfile)
    {
        var (kept, merged) = (await Partner("Formular păstrat"), await Partner("Formular unit"));
        await Block(merged, "Litigiu");
        if (ownProfile)
        {
            await SaveProfile(kept, null, null);
        }

        var read = await Profile(kept);
        Assert.Equal((ownProfile, false), (read.RowVersion is not null, read.IsPaymentBlocked));
        await MergePartners(kept, merged, consume: false);
        Assert.Equal(51417, (await Assert.ThrowsAsync<SqlException>(() => SaveProfile(kept, null, read.RowVersion))).Number);

        // Refuzata, salvarea nu schimba nimic; citit din nou, formularul arata blocarea, iar deblocarea e o hotarare.
        var again = await Profile(kept);
        Assert.Equal((true, "Litigiu"), (again.IsPaymentBlocked, again.BlockReason));
        await SaveProfile(kept, null, again.RowVersion);
        await ConsumePartnerMerge(kept, merged);
        Assert.False((await Profile(kept)).IsPaymentBlocked);

        // Un formular fara versiune (profilul nu exista la citire) nu suprascrie profilul aparut intre timp.
        Assert.Equal(51417, (await Assert.ThrowsAsync<SqlException>(() => SaveProfile(kept, null, null))).Number);
    }

    /// <summary>R159: profilul nou al pastratului, salvat inaintea consumatorului, ia de la cel unit ce nu e pe formular: consumatorul nu i le mai muta.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task A_profile_saved_before_the_worker_moves_the_merged_one_keeps_the_settings_that_are_not_on_the_form()
    {
        var (kept, merged) = (await Partner("Setări formular păstrat"), await Partner("Setări formular unit"));
        var account = await Query<int>("""
            INSERT INTO fin.TreasuryAccount (CompanyId, Code, Name, Kind, CurrencyCode, GlAccountCode, CreatedBy) VALUES (@CompanyId, @Code, N'Casa preferată', 2, 'RON', N'5311', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CP") });
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, PenaltyGraceDays, CrossCurrencyRule, CrossCurrencyMarkupPercent, PaymentPriority, PreferredTreasuryAccountId, CreatedBy)
            VALUES (@CompanyId, @merged, 2, 7, 2, 1.5, 1, @account, 1); SELECT 0;
            """, new { Database.CompanyId, merged, account });
        await MergePartners(kept, merged, consume: false);
        await SaveProfile(kept, null, (await Profile(kept)).RowVersion, graceDays: 9);
        await ConsumePartnerMerge(kept, merged);
        Assert.Equal((9, (byte?)2, (decimal?)1.5m, (byte)1, (int?)account), await Query<(int, byte?, decimal?, byte, int?)>("""
            SELECT PenaltyGraceDays, CrossCurrencyRule, CrossCurrencyMarkupPercent, PaymentPriority, PreferredTreasuryAccountId
            FROM fin.PartnerFinanceProfile WHERE CompanyId = @CompanyId AND PartnerId = @kept AND Role = 2
            """, new { Database.CompanyId, kept }));
    }

    /// <summary>
    /// R159: pastratul are profilul lui, neblocat (cazul obisnuit: profilul se creeaza la prima partida). Pana la consumator, blocarea celui unit conteaza
    /// imediat, dar setarile raman ale pastratului, si cele goale.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task Until_the_worker_moves_it_the_block_of_the_merged_partner_counts_but_the_settings_of_the_kept_partner_stay_its_own()
    {
        var (kept, merged, open, openMerged) = (await Partner("Profil propriu păstrat"), await Partner("Profil propriu unit"), await Partner("Neblocat păstrat"), await Partner("Neblocat unit"));
        var account = await Query<int>("""
            INSERT INTO fin.TreasuryAccount (CompanyId, Code, Name, Kind, CurrencyCode, GlAccountCode, CreatedBy) VALUES (@CompanyId, @Code, N'Casa celui unit', 2, 'RON', N'5311', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = Unique("CP") });
        await Query<int>("""
            INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, AutoAllocationMode, PenaltyRatePerDay, PenaltyGraceDays, PenaltyCapAtPrincipal, ApplyFixedRecoveryCost,
                IsPaymentBlocked, BlockReason, BalanceConfirmationEmail, CrossCurrencyRule, CrossCurrencyMarkupPercent, PaymentPriority, PreferredTreasuryAccountId, CreatedBy)
            VALUES (@CompanyId, @kept, 1, 2, 0, 0, 0, 0, 0, NULL, NULL, NULL, NULL, 3, NULL, 1), (@CompanyId, @merged, 1, 3, 0.5, 4, 1, 1, 0, NULL, N'solduri@unit.ro', 2, 1.5, 1, @account, 1),
                (@CompanyId, @kept, 2, 2, 0, 0, 0, 0, 0, NULL, NULL, NULL, NULL, 3, NULL, 1), (@CompanyId, @merged, 2, 3, 0.5, 4, 1, 1, 1, N'Litigiu', N'solduri@unit.ro', 2, 1.5, 1, @account, 1),
                (@CompanyId, @open, 2, 2, 0, 0, 0, 0, 0, NULL, NULL, NULL, NULL, 3, NULL, 1), (@CompanyId, @openMerged, 2, 2, 0, 0, 0, 0, 0, NULL, NULL, NULL, NULL, 1, @account, 1);
            SELECT 0;
            """, new { Database.CompanyId, kept, merged, open, openMerged, account });
        var day = new DateOnly(2026, 2, 5);
        var (blocked, free) = ((await NewSupplierItem(kept, day)).Id, (await NewSupplierItem(openMerged, day)).Id);
        var sale = (await InTransaction(sp => sp.GetRequiredService<ISettlementStore>().CreateItemAsync(new OpenItemRecord(Database.CompanyId, merged, PartnerRole.Customer, OpenItemKind.Invoice,
            "Test", "Test.R159", Interlocked.Increment(ref sequence), "1", Unique("R159-"), day, day, day, "RON", 1m, 10m, 10m, 0m, 0m, false, null, EInvoiceStatus.NotApplicable, null, null, null,
            null, []), 1, Ct))).Id;
        var confirmation = await Query<int>("""
            INSERT INTO fin.BalanceConfirmationBatch (CompanyId, Number, AsOfDate, Role, MinBalance, CreatedBy) VALUES (@CompanyId, N'R159-P', '2026-02-28', 1, 0, 1);
            INSERT INTO fin.BalanceConfirmation (CompanyId, BatchId, PartnerId, Role, Number, AsOfDate, OurBalance)
            VALUES (@CompanyId, SCOPE_IDENTITY(), @merged, 1, N'R159-P', '2026-02-28', 10); SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, merged });
        await MergePartners(kept, merged, consume: false);
        await MergePartners(open, openMerged, consume: false);

        foreach (var consumed in new[] { false, true })
        {
            if (consumed)
            {
                await ConsumePartnerMerge(kept, merged);
                await ConsumePartnerMerge(open, openMerged);
            }

            // Blocarea: scadentarul, ordinele, propunerea si fisa profilului.
            var due = await QueryList<dynamic>("EXEC fin.usp_DueSchedule_Items @CompanyId = @CompanyId, @Role = 2, @Day = @day", new { Database.CompanyId, day });
            var orders = await QueryList<dynamic>("EXEC fin.usp_OpenItem_ForPaymentOrders @CompanyId = @CompanyId, @Ids = @ids", new { Database.CompanyId, ids = $"[{blocked},{free}]" });
            foreach (var rows in new[] { due, orders })
            {
                Assert.Equal((true, false), ((bool)Assert.Single(rows, r => (long)r.OpenItemId == blocked).PartnerBlocked, (bool)Assert.Single(rows, r => (long)r.OpenItemId == free).PartnerBlocked));
            }

            var candidates = (await QueryList<dynamic>("EXEC fin.usp_PaymentProposal_Candidates @CompanyId = @CompanyId, @DueUntil = @day", new { Database.CompanyId, day }))
                .Where(c => (long)c.OpenItemId == blocked || (long)c.OpenItemId == free).ToList();
            var supplier = await Profile(kept);
            Assert.Equal((kept, true, "Litigiu"), (supplier.PartnerId, supplier.IsPaymentBlocked, supplier.BlockReason));

            // Setarile: ale pastratului, si unde sunt goale sau implicite.
            Assert.Equal((free, (byte)3, (int?)null), ((long)Assert.Single(candidates).OpenItemId, (byte)candidates[0].PaymentPriority, (int?)candidates[0].PreferredTreasuryAccountId));
            Assert.Equal((AutoAllocationMode.IndicatedThenFifo, "0", 0, false, false, (string?)null), (supplier.AutoAllocationMode, supplier.PenaltyRatePerDay, supplier.PenaltyGraceDays,
                supplier.PenaltyCapAtPrincipal, supplier.ApplyFixedRecoveryCost, supplier.BalanceConfirmationEmail));
            var penalty = Assert.Single(await QueryList<dynamic>("EXEC fin.usp_Penalty_Sources @CompanyId = @CompanyId, @PartnerId = @kept, @PeriodFrom = '2026-02-01', @PeriodTo = '2026-02-28'",
                new { Database.CompanyId, kept }));
            Assert.Equal((0m, 0, false, false), ((decimal)penalty.RatePerDay, (int)penalty.GraceDays, (bool)penalty.CapAtPrincipal, (bool)penalty.ApplyFixedRecoveryCost));
            var locked = Assert.Single(await QueryList<dynamic>("EXEC fin.usp_OpenItem_LockForAllocation @CompanyId = @CompanyId, @Ids = @ids", new { Database.CompanyId, ids = $"[{sale}]" }));
            Assert.Equal(((byte?)null, (decimal?)null), ((byte?)locked.CrossCurrencyRule, (decimal?)locked.CrossCurrencyMarkupPercent));
            Assert.Null((string?)Assert.Single(await QueryList<dynamic>("EXEC fin.usp_BalanceConfirmation_Get @CompanyId = @CompanyId, @Id = @confirmation",
                new { Database.CompanyId, confirmation })).Email);
        }
    }

    /// <summary>
    /// R159 (SP-16): Worker-ul muta profilul celui unit chiar cand se salveaza profilul grupului. Salvarea blocheaza intai cheia partenerului efectiv, apoi profilurile
    /// celor uniti; consumatorul in aceeasi ordine, deci asteapta fara sa tina nimic din ce mai cere salvarea. Altfel unul din ei ar cadea (1205).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task The_worker_waits_for_a_save_of_the_profile_without_holding_what_the_save_still_needs(bool chain)
    {
        // Cel unit are Id-ul mai mic, iar cel in care s-a unit nu are profil: mutarea ar cere locul lui, tinut de salvare, cu randul celui unit deja luat.
        // La lant, cheia comuna e a capatului (fara profil), iar salvarea cere si profilul celui din mijloc.
        var (merged, kept, top) = (await Partner("Simultan unit"), await Partner("Simultan păstrat"), await Partner("Simultan capăt"));
        await Block(merged, "Litigiu");
        await MergePartners(kept, merged, consume: false);
        if (chain)
        {
            await Block(kept, "Litigiu");
            await MergePartners(top, kept, consume: false);
        }

        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        Task<int> Lock(int partner, string hints) => connection.ExecuteScalarAsync<int>($"""
            SET DEADLOCK_PRIORITY LOW;
            SELECT Id FROM fin.PartnerFinanceProfile WITH ({hints}) WHERE CompanyId = @CompanyId AND PartnerId = @partner AND Role = 2;
            """, new { Database.CompanyId, partner }, transaction);
        await Lock(chain ? top : kept, "UPDLOCK, HOLDLOCK");
        var worker = ConsumePartnerMerge(kept, merged);
        for (var turn = 0; turn < 600 && !worker.IsCompleted
            && await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID", transaction: transaction) == 0; turn++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.False(worker.IsCompleted);
        Assert.NotEqual(0, await Lock(merged, "UPDLOCK"));
        Assert.Equal(chain, await Lock(kept, "UPDLOCK") != 0);
        await transaction.CommitAsync(Ct);
        await worker;
        Assert.Equal((true, "Litigiu"), ((await Profile(kept)).IsPaymentBlocked, (await Profile(kept)).BlockReason));
    }

    /// <summary>R159: randurile de profil blocate se cauta dupa cheie, nu parcurgand tabela, ca doua operatii pe parteneri diferiti sa nu se astepte una pe alta.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    public async Task Saving_and_moving_the_profile_look_up_by_key_the_rows_they_lock()
    {
        const string table = "PartnerFinanceProfile", save = """
            EXEC fin.usp_PartnerFinanceProfile_Save @CompanyId = 1, @PartnerId = 1, @Role = 2, @AutoAllocationMode = 2, @PenaltyRatePerDay = 0, @PenaltyGraceDays = 0, @PenaltyCapAtPrincipal = 0,
                @ApplyFixedRecoveryCost = 0, @IsPaymentBlocked = 0, @BlockReason = NULL, @BalanceConfirmationEmail = NULL, @RowVersion = NULL, @UserId = 1
            """;
        IReadOnlyList<(string, bool, bool)> group = [("[UQ_PartnerFinanceProfile_CompanyId_PartnerId_Role]", true, true)];
        Assert.Equal(group, await PlannedAccess(save, "INSERT INTO @Merged", table));
        Assert.Equal([("[PK_PartnerFinanceProfile]", true, true)], await PlannedAccess(save, "JOIN @Merged", table));
        const string move = "EXEC fin.usp_Partner_Merge @KeptPartnerId = 1, @MergedPartnerId = 2, @UserId = 1";
        Assert.Equal(group, await PlannedAccess(move, "INSERT INTO @Locked", table));
        foreach (var statement in new[] { "UPDATE k SET IsPaymentBlocked", "UPDATE m SET IsPaymentBlocked", "UPDATE p SET PartnerId = @K, ModifiedAt" })
        {
            // Numai randurile schimbate se blocheaza; profilul cu care se compara e citit fara blocare (RCSI), oricum ar ajunge serverul la el.
            Assert.Contains(group[0], await PlannedAccess(move, statement, table));
        }
    }

    private Task<PartnerFinanceProfileDto> Profile(int partner) =>
        InTransaction(sp => sp.GetRequiredService<ISettlementStore>().GetProfileAsync(Database.CompanyId, partner, PartnerRole.Supplier, Ct));

    /// <summary>Salveaza profilul de furnizor, blocat cu motivul dat sau neblocat (NULL), cu versiunea citita pe formular.</summary>
    private Task<byte[]> SaveProfile(int partner, string? blockReason, byte[]? version, int graceDays = 0) => InTransaction(sp => sp.GetRequiredService<ISettlementStore>().SaveProfileAsync(
        Database.CompanyId, new PartnerFinanceProfileRecord(partner, PartnerRole.Supplier, AutoAllocationMode.IndicatedThenFifo, 0m, graceDays, false, false, blockReason is not null, blockReason, null,
            version), 1, Ct));

    private Task<int> Block(int partner, string reason) => Query<int>("""
        INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, IsPaymentBlocked, BlockReason, CreatedBy) VALUES (@CompanyId, @partner, 2, 1, @reason, 1); SELECT 0;
        """, new { Database.CompanyId, partner, reason });

    /// <summary>O factura de furnizor de 10 lei, scadenta in ziua ei.</summary>
    private Task<OpenItemCreated> NewSupplierItem(int partner, DateOnly day) => InTransaction(sp => sp.GetRequiredService<ISettlementStore>().CreateItemAsync(new OpenItemRecord(Database.CompanyId,
        partner, PartnerRole.Supplier, OpenItemKind.Invoice, "Test", "Test.R159", Interlocked.Increment(ref sequence), "1", Unique("R159-"), day, day, day, "RON", 1m, -10m, -10m, 0m, 0m, false,
        null, EInvoiceStatus.NotApplicable, null, null, null, null, []), 1, Ct));

    private async Task<OpeningImportDto> UploadOpening(IReadOnlyList<IReadOnlyList<string?>> rows)
    {
        var file = await InTransaction(sp => Task.FromResult(sp.GetRequiredService<ISpreadsheetFiles>().Write(OpeningSheet.SheetName, OpeningSheet.Columns, rows, OpeningSheet.Lists)));
        return await Send(new UploadOpeningBalances("partide.xlsx", Convert.ToBase64String(file)));
    }

    private sealed record Settings((bool, bool) Due, (bool, bool) Orders, IReadOnlyList<long> Proposed, (decimal, int, bool, bool) Penalty, (byte?, decimal?) CrossCurrency, string? Email,
        (int, AutoAllocationMode, string, int, bool, bool, string?) Customer, (int, bool, string?) Supplier);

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
