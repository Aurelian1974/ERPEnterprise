using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Planul de amortizare (02.15 M3.2): scris la PIF, golit la stornare, versiunile, completarea planurilor lipsa, lunile trecute pastrate.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DepreciationPlanIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues,
        FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Stivuitor de 60.000 lei din aport, validat fara PIF.</summary>
    private async Task<AssetIntakeDto> Intake(bool commission = false)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput("Stivuitor electric", group, null, 60_000m, 1, LocationId: location, ResponsibleEmployeeId: await Employee());
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport 7/2026", null, null, commission, null, [line], null));
        var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        return await Send(new GetAssetIntake(done.Id));
    }

    private async Task<AssetCommissioningDto> Commission(AssetIntakeDto intake, DateOnly date)
    {
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(Contracts.FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))], date,
            "Recepție", [new CommissioningMemberInput(await Employee(), true, "Președinte")], null));
        var done = await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return await Send(new GetAssetCommissioning(done.Id));
    }

    private Task<int> CurrentRows(long assetId) => Query<int>("""
        SELECT COUNT(*) FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId WHERE b.AssetId = @AssetId AND s.IsCurrent = 1
        """, new { AssetId = assetId });

    [Fact]
    public async Task The_commissioning_writes_the_plan_on_every_book_and_its_reversal_empties_it()
    {
        Allow();
        var intake = await Intake();
        var assetId = intake.Lines.Single().AssetId;
        Assert.Equal(0, await CurrentRows(assetId));

        var pif = await Commission(intake, new DateOnly(2026, 11, 28));
        var plan = await Send(new GetAssetDepreciationPlan(assetId));

        Assert.True(plan.ValuesVisible);
        foreach (var book in plan.Rows.GroupBy(r => r.BookCode))
        {
            var life = await Query<short>("SELECT b.UsefulLifeMonths FROM fa.AssetBook AS b WHERE b.AssetId = @AssetId AND b.BookCode = @Book",
                new { AssetId = assetId, Book = book.Key });
            Assert.Equal(life, book.Count());
            Assert.Equal(new DateOnly(2026, 12, 1), book.First().PeriodMonth);
            Assert.Equal(60_000m, book.Sum(r => decimal.Parse(r.Amount!, System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal("0.00", book.Last().ClosingNet);
        }

        Assert.Equal(["BOOK", "TAX"], plan.Versions.Select(v => v.BookCode).Distinct().Order(StringComparer.Ordinal));
        Assert.All(plan.Versions, v =>
        {
            Assert.Equal(1, v.PlanVersion);
            Assert.True(v.IsCurrent);
            Assert.Equal(Contracts.FixedAssetDocumentTypes.AssetCommissioning, v.SourceDocumentType);
            Assert.Equal(pif.Id, v.SourceDocumentId);
        });

        // Stornarea PIF-ului goleste planul; un PIF nou scrie versiunea 2.
        await Send(new ReverseAssetCommissioning(pif.Id, new DateOnly(2026, 11, 30), "Data greșită", pif.RowVersion));
        Assert.Equal(0, await CurrentRows(assetId));
        await Commission(await Send(new GetAssetIntake(intake.Id)), new DateOnly(2026, 11, 30));
        var again = await Send(new GetAssetDepreciationPlan(assetId));
        Assert.All(again.Rows, r => Assert.Equal(2, r.PlanVersion));
        Assert.Equal(2, again.Versions.Count(v => v.IsCurrent));
        Assert.Equal(2, again.Versions.Count(v => !v.IsCurrent));

        // Fara dreptul de valori, sumele lipsesc; fara Depreciation.View, planul nu se citeste.
        Permissions.Remove(FixedAssetsPermissions.AssetViewValues);
        Assert.All((await Send(new GetAssetDepreciationPlan(assetId))).Rows, r => Assert.Null(r.Amount));
        Permissions.Remove(FixedAssetsPermissions.DepreciationView);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GetAssetDepreciationPlan(assetId)));
    }

    [Fact]
    public async Task The_automatic_commissioning_writes_the_plan_and_the_intake_reversal_empties_it()
    {
        Allow();
        var intake = await Intake(commission: true);
        var assetId = intake.Lines.Single().AssetId;
        Assert.True(await CurrentRows(assetId) > 0);
        Assert.Equal(new DateTime(2026, 12, 1), await Query<DateTime>("""
            SELECT MIN(s.PeriodMonth) FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId WHERE b.AssetId = @AssetId
            """, new { AssetId = assetId }));

        await Send(new ReverseAssetIntake(intake.Id, new DateOnly(2026, 11, 15), "Aport anulat", intake.RowVersion));
        Assert.Equal(0, await CurrentRows(assetId));
    }

    [Fact]
    public async Task Completing_the_missing_plans_covers_assets_commissioned_before_the_plan_existed()
    {
        Allow();
        var intake = await Intake(commission: true);
        var assetId = intake.Lines.Single().AssetId;
        var rows = await CurrentRows(assetId);
        await Execute("""
            DELETE s FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId WHERE b.AssetId = @AssetId
            """, new { AssetId = assetId });

        Assert.True(await Send(new CompleteDepreciationPlans()) >= 2);
        Assert.Equal(rows, await CurrentRows(assetId));
        Assert.Equal(0, await Send(new CompleteDepreciationPlans()));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A5")]
    public async Task A_new_version_replaces_only_the_months_from_its_first_month_on()
    {
        Allow();
        var intake = await Intake(commission: true);
        var assetId = intake.Lines.Single().AssetId;
        var bookId = await Query<long>("SELECT Id FROM fa.AssetBook WHERE AssetId = @AssetId AND BookCode = 'BOOK'", new { AssetId = assetId });

        // Versiunea 2 de la martie 2027 (de exemplu o durata schimbata prin M4): decembrie–februarie raman din versiunea 1.
        await Execute("""
            DECLARE @Books fa.DepreciationPlanBookList, @Rows fa.DepreciationScheduleRowList;
            INSERT INTO @Books (AssetBookId, FromMonth) VALUES (@BookId, '20270301');
            INSERT INTO @Rows (AssetBookId, PeriodMonth, MonthNo, OpeningNet, Amount, ClosingNet, MethodPhase, IsSuspended)
            VALUES (@BookId, '20270301', 4, 1000, 600, 400, 1, 0), (@BookId, '20270401', 5, 400, 400, 0, 1, 0);
            EXEC fa.usp_DepreciationSchedule_Replace @CompanyId = @CompanyId, @UserId = 1, @Books = @Books, @Rows = @Rows,
                @SourceDocumentType = 'FixedAssets.AssetValueChange', @SourceDocumentId = 1;
            """, new { BookId = bookId, Database.CompanyId });

        var book = (await Send(new GetAssetDepreciationPlan(assetId))).Rows.Where(r => r.BookCode == "BOOK").ToList();
        Assert.Equal(5, book.Count);
        Assert.Equal([1, 1, 1, 2, 2], book.Select(r => r.PlanVersion));
        Assert.Equal(new DateOnly(2027, 4, 1), book[^1].PeriodMonth);

        // Un regim din alta firma sau o luna inaintea versiunii noi sunt refuzate (65257).
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Execute("""
            DECLARE @Books fa.DepreciationPlanBookList, @Rows fa.DepreciationScheduleRowList;
            INSERT INTO @Books (AssetBookId, FromMonth) VALUES (@BookId, '20270301');
            INSERT INTO @Rows (AssetBookId, PeriodMonth, MonthNo, OpeningNet, Amount, ClosingNet, MethodPhase, IsSuspended)
            VALUES (@BookId, '20270201', 3, 1000, 600, 400, 1, 0);
            EXEC fa.usp_DepreciationSchedule_Replace @CompanyId = @CompanyId, @UserId = 1, @Books = @Books, @Rows = @Rows;
            """, new { BookId = bookId, Database.CompanyId }));
        Assert.Contains("65257", error.ToString(), StringComparison.Ordinal);
    }
}
