using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Conservarea prin pipeline (02.15 M4 3.3, 4.6; pasul M4.7): CNS-PUN cu setarile implicite suspenda numai TAX de la luna urmatoare (BOOK continua),
/// a doua punere pe aceeasi fisa e refuzata (65460); CNS-REP din punere reia TAX din luna efectului, iar durata fiscala se prelungeste cu lunile
/// suspendate; stornarea punerii e blocata de repunere (65490), iar stornarile in ordine inversa refac starea si planul.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ConservationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ConservationManage, FixedAssetsPermissions.OperationReverse, FixedAssetsPermissions.DepreciationView]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un bun pus in functiune pe 20.11.2026: amortizarea incepe in decembrie pe toate regimurile.</summary>
    private async Task<long> Asset(string name, decimal value)
    {
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'AR-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'AR-DEP', N'Depozit Arad', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'AR-DEP';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DEP-AR')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-DEP-AR', N'Depozit Arad', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DEP-AR';
            """, new { Database.CompanyId });
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'ECHIP'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    /// <summary>Lunile cu rata ale planului curent pe regim, de la decembrie: numarul, prima si ultima luna, totalul.</summary>
    private async Task<(int Months, DateOnly? First, DateOnly? Last, decimal Total)> Plan(long assetId, string book)
    {
        var rows = (await Send(new GetAssetDepreciationPlan(assetId))).Rows
            .Where(r => r.BookCode == book && r.PeriodMonth >= December && decimal.Parse(r.Amount!, CultureInfo.InvariantCulture) > 0m).ToList();
        return (rows.Count, rows.Count == 0 ? null : rows.Min(r => r.PeriodMonth), rows.Count == 0 ? null : rows.Max(r => r.PeriodMonth),
            rows.Sum(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture)));
    }

    private Task<(byte Status, bool TaxSuspended, bool BookSuspended)> State(long assetId) => Query<(byte, bool, bool)>("""
        SELECT a.Status, t.IsSuspended, b.IsSuspended
        FROM fa.Asset AS a
        JOIN fa.AssetBook AS t ON t.AssetId = a.Id AND t.BookCode = 'TAX'
        JOIN fa.AssetBook AS b ON b.AssetId = a.Id AND b.BookCode = 'BOOK'
        WHERE a.Id = @Id
        """, new { Id = assetId });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A6")]
    public async Task Conservation_suspends_only_tax_by_default_and_the_return_extends_the_tax_life_by_the_suspended_months()
    {
        Allow();
        var rack = await Asset("Rafturi paletizare Arad", 46_200m);
        var taxBefore = await Plan(rack, "TAX");
        var bookBefore = await Plan(rack, "BOOK");

        // CNS-PUN pe 30.11.2026: din decembrie TAX nu mai are rate, BOOK continua; fisa e in conservare.
        var saved = await Send(new CreateAssetConservation(await Transaction("CNS-PUN"), new DateOnly(2026, 11, 30), null, null, new DateOnly(2027, 4, 1),
            "Depozitul Arad închis temporar", [rack]));
        var draft = await Send(new GetAssetConservation(saved.Id));
        Assert.Equal(December, draft.EffectiveMonth);
        await Send(new ValidateAssetConservation(draft.Id, draft.RowVersion));
        var start = await Send(new GetAssetConservation(draft.Id));
        Assert.Equal((byte)3, start.Status);
        Assert.Equal((byte)2, start.Lines.Single().SuspendedBooks);
        Assert.Equal(((byte)3, true, false), await State(rack));
        Assert.Equal(0, (await Plan(rack, "TAX")).Months);
        Assert.Equal(bookBefore, await Plan(rack, "BOOK"));

        // A doua punere pe aceeasi fisa: refuzata (65460).
        Assert.Equal("FA_CONSERVATION_OPEN", await Error(async () => await Send(new CreateAssetConservation(await Transaction("CNS-PUN"),
            new DateOnly(2026, 11, 30), null, null, null, null, [rack]))));

        // CNS-REP din punere, cu efect din martie 2027: 3 luni suspendate; TAX reia toata durata ramasa din martie, deci se termina cu 3 luni mai tarziu.
        var end = await Send(new CreateConservationEnd(start.Id, new DateOnly(2026, 12, 15), new DateOnly(2027, 3, 1)));
        var endDraft = await Send(new GetAssetConservation(end.Id));
        await Send(new ValidateAssetConservation(endDraft.Id, endDraft.RowVersion));
        var back = await Send(new GetAssetConservation(endDraft.Id));
        Assert.Equal((short)3, back.Lines.Single().SuspendedMonths);
        Assert.Equal(((byte)2, false, false), await State(rack));
        var taxAfter = await Plan(rack, "TAX");
        Assert.Equal(taxBefore.Months, taxAfter.Months);
        Assert.Equal(taxBefore.Total, taxAfter.Total);
        Assert.Equal(new DateOnly(2027, 3, 1), taxAfter.First);
        Assert.Equal(taxBefore.Last!.Value.AddMonths(3), taxAfter.Last);

        // Punerea nu se storneaza cat timp exista repunerea (65490); stornarile in ordine inversa refac conservarea, apoi fisa in functiune.
        start = await Send(new GetAssetConservation(start.Id));
        Assert.Equal("FA_REVERSE_BLOCKED", await Error(() => Send(new ReverseAssetConservation(start.Id, new DateOnly(2026, 12, 15), "Greșeală",
            start.RowVersion))));
        await Send(new ReverseAssetConservation(back.Id, new DateOnly(2026, 12, 15), "Greșeală", back.RowVersion));
        Assert.Equal(((byte)3, true, false), await State(rack));
        Assert.Equal(0, (await Plan(rack, "TAX")).Months);
        start = await Send(new GetAssetConservation(start.Id));
        await Send(new ReverseAssetConservation(start.Id, new DateOnly(2026, 12, 15), "Greșeală", start.RowVersion));
        Assert.Equal(((byte)2, false, false), await State(rack));
        Assert.Equal(taxBefore, await Plan(rack, "TAX"));
    }
}
