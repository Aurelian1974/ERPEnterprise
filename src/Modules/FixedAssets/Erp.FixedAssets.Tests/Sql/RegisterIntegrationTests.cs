using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Registrul (02.15 M2.1): numerele de inventar (M1 3.8) si jurnalul valorilor cu vederea indexata (M2 2 regula 2), pe baza case sensitive.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.15-M2-A10")]
public sealed class RegisterIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private Task<long> DraftAsset(int companyId, string groupCode = "IT", long? parentId = null, short? componentNo = null) =>
        Query<long>("""
            INSERT INTO fa.Asset (CompanyId, Name, AssetGroupId, AcquisitionModeId, Status, IntakeDate, ParentAssetId, ComponentNo, CreatedBy)
            SELECT @CompanyId, N'Laptop Dell Latitude 5550', g.Id, m.Id, 0, '20261110', @ParentId, @ComponentNo, 1
            FROM fa.AssetGroup AS g, fa.AcquisitionMode AS m
            WHERE g.CompanyId = @CompanyId AND g.Code = @GroupCode AND m.Code = 'ACHIZ';
            SELECT CAST(SCOPE_IDENTITY() AS bigint);
            """, new { CompanyId = companyId, GroupCode = groupCode, ParentId = parentId, ComponentNo = componentNo });

    private async Task<IReadOnlyList<AllocatedInventoryNumber>> Assign(int companyId, params long[] assetIds)
    {
        IReadOnlyList<AllocatedInventoryNumber> result = [];
        await InTransaction(async sp => result = await sp.GetRequiredService<IInventoryNumberStore>().AssignAsync(companyId, Database.AdminId, assetIds, Ct),
            companyId);
        return result;
    }

    private Task Reserve(int companyId, string number) =>
        InTransaction(sp => sp.GetRequiredService<IInventoryNumberStore>().ReserveAsync(companyId, Database.AdminId, number, null, Ct), companyId);

    private static long Numeric(string number) => long.Parse(number.AsSpan(3), System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    [Trait("Criteriu", "02.15-M1-A10")]
    public async Task Two_simultaneous_validations_get_different_consecutive_numbers()
    {
        var first = new[] { await DraftAsset(Database.CompanyId), await DraftAsset(Database.CompanyId), await DraftAsset(Database.CompanyId) };
        var second = new[] { await DraftAsset(Database.CompanyId), await DraftAsset(Database.CompanyId), await DraftAsset(Database.CompanyId) };

        var results = await Task.WhenAll(Assign(Database.CompanyId, first), Assign(Database.CompanyId, second));

        var numbers = results.SelectMany(r => r).Select(r => r.InventoryNumber).ToList();
        Assert.Equal(6, numbers.Distinct(StringComparer.Ordinal).Count());
        Assert.All(numbers, n => Assert.Matches(@"^MF \d{6}$", n));
        // Fiecare validare primeste un interval consecutiv, in ordinea fiselor; impreuna, sase numere consecutive.
        foreach (var r in results)
        {
            var values = r.OrderBy(x => x.AssetId).Select(x => Numeric(x.InventoryNumber)).ToList();
            Assert.Equal(values, Enumerable.Range(0, 3).Select(i => values[0] + i));
        }

        var all = numbers.Select(Numeric).Order().ToList();
        Assert.Equal(all, Enumerable.Range(0, 6).Select(i => all[0] + i));
        Assert.Equal(numbers.Order(StringComparer.Ordinal), await QueryList<string>(
            "SELECT InventoryNumber FROM fa.Asset WHERE Id IN @Ids ORDER BY InventoryNumber", new { Ids = first.Concat(second).ToArray() }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A10")]
    public async Task A_cancelled_asset_keeps_its_number_and_the_number_is_not_allocated_again()
    {
        var cancelled = await DraftAsset(Database.CompanyId);
        var number = (await Assign(Database.CompanyId, cancelled)).Single().InventoryNumber;
        await Execute("UPDATE fa.Asset SET Status = 9 WHERE Id = @Id", new { Id = cancelled });

        var next = (await Assign(Database.CompanyId, await DraftAsset(Database.CompanyId))).Single().InventoryNumber;

        Assert.True(Numeric(next) > Numeric(number));
        Assert.Equal(number, await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = cancelled }));
        // Fisele deja numerotate nu se renumeroteaza.
        Assert.Empty(await Assign(Database.CompanyId, cancelled));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A10")]
    public async Task A_kept_number_MF_009999_makes_the_series_continue_with_MF_010000()
    {
        var company = Database.OtherCompanyId;
        await Reserve(company, "MF 009999");
        var taken = await DraftAsset(company);
        Assert.Equal("MF 010000", (await Assign(company, taken)).Single().InventoryNumber);

        // Un numar mai mic sau fara forma seriei nu schimba seria; unul existent (oricum scris) e refuzat (65104).
        await Reserve(company, "MF 000005");
        await Reserve(company, "XYZ-77");
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => Reserve(company, "mf 010000"));
        Assert.Equal(65104, duplicate.Number);
        Assert.Equal("MF 010001", (await Assign(company, await DraftAsset(company))).Single().InventoryNumber);
    }

    [Fact]
    public async Task A_component_gets_the_parent_number_with_a_suffix()
    {
        var parent = await DraftAsset(Database.CompanyId, "ECHIP");
        var component = await DraftAsset(Database.CompanyId, "ECHIP", parent, 1);

        var numbers = await Assign(Database.CompanyId, component, parent);

        var parentNumber = numbers.Single(n => n.AssetId == parent).InventoryNumber;
        Assert.Equal(parentNumber + "/1", numbers.Single(n => n.AssetId == component).InventoryNumber);
    }

    [Fact]
    public async Task Assets_of_another_company_are_refused()
    {
        var foreign = await DraftAsset(Database.OtherCompanyId);
        var error = await Assert.ThrowsAsync<SqlException>(() => Assign(Database.CompanyId, foreign));
        Assert.Equal(65015, error.Number);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A9")]
    public async Task The_book_balance_view_equals_the_sum_of_the_ledger_on_all_movement_types()
    {
        var asset = await Query<long>("""
            INSERT INTO fa.Asset (CompanyId, InventoryNumber, Name, AssetGroupId, AcquisitionModeId, Status, IntakeDate, CommissioningDate, CreatedBy)
            SELECT @CompanyId, N'A9 000001', N'Stivuitor electric Linde E20', g.Id, m.Id, 2, '20260115', '20260120', 1
            FROM fa.AssetGroup AS g, fa.AcquisitionMode AS m
            WHERE g.CompanyId = @CompanyId AND g.Code = 'ECHIP' AND m.Code = 'ACHIZ';
            DECLARE @Id bigint = SCOPE_IDENTITY();
            INSERT INTO fa.AssetBook (AssetId, BookCode, DepreciationProfileId, UsefulLifeMonths, PriorDepreciationMonths, DepreciationStart, CreatedBy)
            SELECT @Id, b.Code, p.Id, 96, 2, '20260201', 1
            FROM fa.AssetBookType AS b, fa.DepreciationProfile AS p
            WHERE b.Code IN ('BOOK', 'TAX') AND p.Code = 'LIN';
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta,
                MonthsDelta, DocumentType, DocumentId, CreatedBy)
            SELECT @Id, b.Code, v.PeriodDate, v.MovementType, v.Gross, v.Depreciation, v.Impairment, v.Reserve, v.Units, v.Months, 'TEST', 1, 1
            FROM fa.AssetBookType AS b
            CROSS JOIN (VALUES
                ('20260101', 'INTAKE',       98400.00,    0.00,   0.00,    0.00, 0, 0),
                ('20260101', 'ADJUST',         120.00,    0.00,   0.00,    0.00, 0, 0),
                ('20260201', 'DEPRECIATION',     0.00, 1025.00,   0.00,    0.00, 0, 1),
                ('20260301', 'DEPRECIATION',     0.00, 1025.00,   0.00,    0.00, 0, 1),
                ('20260301', 'IMPROVEMENT',   4800.00,    0.00,   0.00,    0.00, 0, 0),
                ('20260401', 'IMPAIRMENT',       0.00,    0.00, 700.00,    0.00, 0, 0),
                ('20260501', 'REVALUATION',   2500.00,    0.00,   0.00, 2500.00, 0, 0),
                ('20260601', 'RECLASS',          0.00,    0.00,   0.00,    0.00, 0, 0),
                ('20260601', 'DISPOSAL',      -500.00, -100.00,   0.00,    0.00, 0, 0)
            ) AS v (PeriodDate, MovementType, Gross, Depreciation, Impairment, Reserve, Units, Months)
            WHERE b.Code IN ('BOOK', 'TAX');
            SELECT @Id;
            """, new { Database.CompanyId });

        var view = await QueryList<(string Book, decimal Gross, decimal Depreciation, decimal Impairment, decimal Reserve, int Months)>("""
            SELECT BookCode, GrossValue, AccumulatedDepreciation, Impairment, RevaluationReserve, DepreciatedMonths
            FROM fa.vw_AssetBookBalance WITH (NOEXPAND) WHERE AssetId = @Id ORDER BY BookCode
            """, new { Id = asset });
        var ledger = await QueryList<(string Book, decimal Gross, decimal Depreciation, decimal Impairment, decimal Reserve, int Months)>("""
            SELECT BookCode, SUM(GrossDelta), SUM(DepreciationDelta), SUM(ImpairmentDelta), SUM(ReserveDelta), SUM(CAST(MonthsDelta AS int))
            FROM fa.AssetLedger WHERE AssetId = @Id GROUP BY BookCode ORDER BY BookCode
            """, new { Id = asset });
        Assert.Equal(ledger, view);
        Assert.Equal(("BOOK", 105_320m, 1_950m, 700m, 2_500m, 2), view[0]);

        IReadOnlyList<AssetBookValueDto> current = [], march = [];
        await InTransaction(async sp =>
        {
            var register = sp.GetRequiredService<IAssetRegisterQueries>();
            current = await register.GetBookValuesAsync(Database.CompanyId, asset, new DateOnly(2099, 12, 31), Ct);
            march = await register.GetBookValuesAsync(Database.CompanyId, asset, new DateOnly(2026, 3, 31), Ct);
            Assert.Empty(await register.GetBookValuesAsync(Database.OtherCompanyId, asset, new DateOnly(2026, 3, 31), Ct));
            Assert.Equal("A9 000001", (await register.FindByInventoryNumberAsync(Database.CompanyId, "a9 000001", Ct))?.InventoryNumber);
        });

        var book = current.Single(b => b.BookCode == "BOOK");
        Assert.Equal(105_320m - 1_950m - 700m, book.NetValue);
        Assert.Equal((short)(96 - 2 - 2), book.RemainingMonths);
        // La 31.03.2026: intrarea, ajustarea, doua luni de amortizare si modernizarea.
        var bookMarch = march.Single(b => b.BookCode == "BOOK");
        Assert.Equal(103_320m, bookMarch.GrossValue);
        Assert.Equal(2_050m, bookMarch.AccumulatedDepreciation);
        Assert.Equal(0m, bookMarch.Impairment);
    }
}
