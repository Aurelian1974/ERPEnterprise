using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Reluarea proportionala a subventiei la venituri (pasul M7.8) pe modul de rotunjire al firmei (NET-14, R112): linia GRANT_RELEASE a ciornei AML,
/// regenerata pe modul implicit si pe modul 0. Clasa proprie (baza proprie): ciorna lunii cuprinde toate fisele firmei, deci fisele acestui test ar
/// schimba totalurile testului din GrantReleaseIntegrationTests, iar luna validata acolo nu s-ar mai putea regenera aici.
/// </summary>
[Trait("Category", "Integration")]
public sealed class GrantReleaseRoundingIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un utilaj adus ca aport (MFI-APT, grupa AUTO), pus in functiune pe 20.11.2026: se amortizeaza din decembrie.</summary>
    private async Task<long> Contributed(string name, decimal value)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-SUB')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-SUB', N'Atelier Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-SUB';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-SUB-CJ')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-SUB-CJ', N'Atelier Cluj', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-SUB-CJ';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport 9/2026", null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    [Trait("Regula", "NET-14")]
    public async Task The_proportional_release_of_a_subsidy_follows_the_rounding_mode_of_the_company()
    {
        // fa.usp_DepreciationRun_Generate, linia GRANT_RELEASE (R112): core.fn_RoundAmount(t.Amount * t.Remaining / t.NetValue).
        // Date: n = lunile planului BOOK al grupei AUTO (par, citit din planul unei fise de proba). Fisa de n x 100,01 are rata lunara 100,01 si o
        // subventie 4751 de n x 50,005 (jumatate din valoare). Reluarea lunii: 100,01 x (n x 50,005) / (n x 100,01) = 50,005, jumatate exacta de
        // ban cu cifra dinainte para (0): 50,01 pe modul implicit, 50,00 pe modul 0 (la par).
        // Tipuri: Amount = SUM(decimal(19,2)) = decimal(38,2); Remaining decimal(38,2); produsul decimal(38,4); NetValue decimal(38,4); catul
        // decimal(38,6): (100,01 x n x 50,005) / (n x 100,01) = 50,005000, exact, ajunge intreg in @Value decimal(28,10).
        // Generarea rescrie toata ciorna lunii (liniile se sterg si se scriu din nou), deci aceeasi ciorna, regenerata, e documentul identic pe al
        // doilea mod; nimic nu se valideaza. Fisele si subventia se pregatesc pe modul implicit.
        Allow();
        var probe = await Contributed("Strung de probă", 12_000m);
        var months = (await Send(new GetAssetDepreciationPlan(probe))).Rows
            .Count(r => r.BookCode == "BOOK" && TextDecimal.Parse(r.Amount ?? "0") > 0m);
        Assert.True(months > 0 && months % 2 == 0);
        var half = await Contributed("Presă cu subvenție pe jumătate", months * 100.01m);
        await Send(new AddAssetSubsidy(half, "4751", months * 50.005m, new DateOnly(2026, 11, 25), "Contract finanțare 13/2026"));
        // Presupunerile calculului, din baza: rata lunii, restul de reluat si valoarea neta a fisei.
        Assert.Equal(100.01m, (await Send(new GetAssetDepreciationPlan(half))).Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth == December)
            .Sum(r => TextDecimal.Parse(r.Amount!)));
        Assert.Equal(months * 50.005m, await Query<decimal>("SELECT Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @Id",
            new { Database.CompanyId, Id = half }));
        Assert.Equal(months * 100.01m, await Query<decimal>("""
            SELECT GrossValue - AccumulatedDepreciation - Impairment FROM fa.vw_AssetBookBalance WITH (NOEXPAND) WHERE AssetId = @Id AND BookCode = 'BOOK'
            """, new { Id = half }));

        Task<decimal> Release(long runId) => Query<decimal>(
            "SELECT Amount FROM fa.DepreciationRunLine WHERE DepreciationRunId = @Id AND AssetId = @Asset AND LineKind = 'GRANT_RELEASE'",
            new { Id = runId, Asset = half });

        var run = await Send(new GenerateDepreciationRun(December));
        Assert.Equal(50.01m, await Release(run));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal(run, await Send(new GenerateDepreciationRun(December)));
            Assert.Equal(50.00m, await Release(run));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    [Trait("Regula", "NET-14")]
    public async Task The_proportional_release_of_a_subsidy_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // fa.usp_DepreciationRun_Generate, linia GRANT_RELEASE (R112, G98). Expresia veche, t.Amount decimal(38,2) x t.Remaining decimal(38,2) /
        // t.NetValue decimal(38,4), avea tipul decimal(38,6): catul era taiat la 6 zecimale. Cea noua, ISNULL(TRY_CAST(t.Amount AS decimal(14,2)) *
        // TRY_CAST(t.Remaining AS decimal(13,2)) / TRY_CAST(t.NetValue AS decimal(19,4)), ...), e decimal(38,10) si ajunge intreaga in @Value.
        // Date: n = lunile planului BOOK al grupei (citit din planul unei fise de proba). Fisa de n x 5.000 - 0,01 lei are rata lunara 5.000,00 si o
        // subventie 4751 de n x 1,00 leu. Reluarea lunii: 5.000 x n / (n x 5.000 - 0,01) = 1 + 0,01 / (n x 5.000 - 0,01), adica 1,0000000333 la
        // n = 60: cu putin peste un leu, sub o milionime pentru orice n de la 3 in sus (taiat la 6 zecimale: 1,000000). Modul 1: 1,00; modul 4
        // (in sus, rest sub jumatate de ban): 1,01.
        // Generarea rescrie toata ciorna lunii, deci aceeasi ciorna, regenerata, e documentul identic pe al doilea mod; nimic nu se valideaza.
        // Fisele si subventia se pregatesc pe modul implicit.
        Allow();
        var probe = await Contributed("Strung de probă pentru zecimale", 12_000m);
        var months = (await Send(new GetAssetDepreciationPlan(probe))).Rows
            .Count(r => r.BookCode == "BOOK" && TextDecimal.Parse(r.Amount ?? "0") > 0m);
        Assert.InRange(months, 3, 20_000);
        var asset = await Contributed("Presă cu subvenție mică", (months * 5_000m) - 0.01m);
        await Send(new AddAssetSubsidy(asset, "4751", months * 1.00m, new DateOnly(2026, 11, 25), "Contract finanțare 98/2026"));
        // Presupunerile calculului, din baza: rata lunii, restul de reluat si valoarea neta a fisei.
        Assert.Equal(5_000.00m, (await Send(new GetAssetDepreciationPlan(asset))).Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth == December)
            .Sum(r => TextDecimal.Parse(r.Amount!)));
        Assert.Equal(months * 1.00m, await Query<decimal>("SELECT Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @Id",
            new { Database.CompanyId, Id = asset }));
        Assert.Equal((months * 5_000m) - 0.01m, await Query<decimal>("""
            SELECT GrossValue - AccumulatedDepreciation - Impairment FROM fa.vw_AssetBookBalance WITH (NOEXPAND) WHERE AssetId = @Id AND BookCode = 'BOOK'
            """, new { Id = asset }));

        Task<decimal> Release(long runId) => Query<decimal>(
            "SELECT Amount FROM fa.DepreciationRunLine WHERE DepreciationRunId = @Id AND AssetId = @Asset AND LineKind = 'GRANT_RELEASE'",
            new { Id = runId, Asset = asset });

        var run = await Send(new GenerateDepreciationRun(December));
        Assert.Equal(1.00m, await Release(run));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal(run, await Send(new GenerateDepreciationRun(December)));
            Assert.Equal(1.01m, await Release(run));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
