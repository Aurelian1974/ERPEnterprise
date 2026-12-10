using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>Ciorna fisei de amortizare lunare AML (02.15 M3.4): simularea, generarea din plan, regenerarea, anularea, luna validata (65255), recuperarile.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DepreciationRunIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un mijloc fix de 60.000 lei din aport, pus in functiune pe 28.11.2026 (planul incepe in decembrie).</summary>
    private async Task<long> Asset(string name)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, 60_000m, 1, LocationId: location, ResponsibleEmployeeId: await Employee());
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport " + name, null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(Contracts.FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 28), "Recepție", [new CommissioningMemberInput(await Employee(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    private Task<decimal> Planned(long assetId, string book, DateOnly month) => Query<decimal>("""
        SELECT s.Amount FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
        WHERE b.AssetId = @AssetId AND b.BookCode = @Book AND s.PeriodMonth = @Month AND s.IsCurrent = 1
        """, new { AssetId = assetId, Book = book, Month = month.ToDateTime(TimeOnly.MinValue) });

    private Task<IReadOnlyList<LineRow>> Lines(long runId, long assetId) => QueryList<LineRow>("""
        SELECT BookCode, LineKind, PlanMonth, Amount, Reason FROM fa.DepreciationRunLine WHERE DepreciationRunId = @RunId AND AssetId = @AssetId
        ORDER BY BookCode, PlanMonth
        """, new { RunId = runId, AssetId = assetId });

    [Fact]
    [Trait("Criteriu", "02.15-M3-A3")]
    public async Task The_draft_comes_from_the_plan_is_regenerated_cancelled_and_refused_once_the_month_is_validated()
    {
        Allow();
        var month = new DateOnly(2027, 3, 1);
        var assetId = await Asset("Strung CNC");
        var book = await Planned(assetId, "BOOK", month);
        var tax = await Planned(assetId, "TAX", month);
        Assert.True(book > 0m);

        // Simularea nu scrie nimic si da aceleasi linii ca ciorna.
        var simulation = await Send(new SimulateDepreciation(month));
        Assert.Null(simulation.Id);
        Assert.Equal((byte)DepreciationRunStatus.Simulation, simulation.Status);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND PeriodMonth = @Month",
            new { Database.CompanyId, Month = month.ToDateTime(TimeOnly.MinValue) }));

        var id = await Send(new GenerateDepreciationRun(month));
        var run = await Send(new GetDepreciationRun(id));
        Assert.Equal((byte)DepreciationRunStatus.Draft, run.Status);
        Assert.Null(run.Number);
        Assert.Equal(simulation.BookAmount, run.BookAmount);
        Assert.Equal(simulation.TaxAmount, run.TaxAmount);
        Assert.Equal(simulation.Aggregates.Count, run.Aggregates.Count);
        var lines = await Lines(id, assetId);
        Assert.Equal([("BOOK", "REGULAR", book), ("TAX", "REGULAR", tax)],
            lines.Where(l => l.LineKind == "REGULAR").Select(l => (l.BookCode, l.LineKind, l.Amount)));
        Assert.All(lines.Where(l => l.LineKind == "REGULAR"), l => Assert.Equal(month.ToDateTime(TimeOnly.MinValue), l.PlanMonth));

        // Regenerarea pastreaza documentul si nu dubleaza liniile.
        Assert.Equal(id, await Send(new GenerateDepreciationRun(month)));
        Assert.Equal(lines.Count, (await Lines(id, assetId)).Count);
        Assert.Contains((await Send(new GetDepreciationRuns(2027))), r => r.Id == id && r.Status == (byte)DepreciationRunStatus.Draft);

        // Anularea: ciorna ramane anulata, luna primeste o ciorna noua.
        run = await Send(new GetDepreciationRun(id));
        await Send(new CancelDepreciationRun(id, run.RowVersion!));
        Assert.Equal((byte)DepreciationRunStatus.Cancelled, (await Send(new GetDepreciationRun(id))).Status);
        var second = await Send(new GenerateDepreciationRun(month));
        Assert.NotEqual(id, second);

        // Luna validata nu primeste al doilea document; numai ciorna se anuleaza.
        await Execute("UPDATE fa.DepreciationRun SET Status = 3, Number = N'AML 2027-03' WHERE Id = @Id", new { Id = second });
        Assert.Equal("FA_RUN_EXISTS", await Error(() => Send(new GenerateDepreciationRun(month))));
        var validated = await Send(new GetDepreciationRun(second));
        Assert.Equal("FA_RUN_NOT_DRAFT", await Error(() => Send(new CancelDepreciationRun(second, validated.RowVersion!))));

        // Forma si dreptul.
        Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new GenerateDepreciationRun(new DateOnly(2027, 4, 2)))));
        Permissions.Remove(FixedAssetsPermissions.DepreciationGenerate);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GenerateDepreciationRun(new DateOnly(2027, 5, 1))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M3-A7")]
    public async Task A_month_left_behind_in_a_validated_run_is_caught_up_in_the_next_draft_with_a_reason()
    {
        Allow();
        var december = new DateOnly(2026, 12, 1);
        var january = new DateOnly(2027, 1, 1);
        var late = await Asset("Compresor");
        var done = await Asset("Generator");

        // Decembrie e validat; fisa „Generator” are amortizarea lunii pe BOOK, nu si pe TAX; „Compresor” n-a fost cuprinsa deloc.
        var decemberRun = await Send(new GenerateDepreciationRun(december));
        await Execute("""
            UPDATE fa.DepreciationRun SET Status = 3, Number = N'AML 2026-12' WHERE Id = @Id;
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, UnitsDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@AssetId, 'BOOK', '20261201', 'DEPRECIATION', @Amount, 0, 1, 'FixedAssets.DepreciationRun', @Id, 1);
            """, new { Id = decemberRun, AssetId = done, Amount = await Planned(done, "BOOK", december) });

        var simulation = await Send(new SimulateDepreciation(january));
        var id = await Send(new GenerateDepreciationRun(january));
        var run = await Send(new GetDepreciationRun(id));

        var lines = await Lines(id, late);
        Assert.Equal(4, lines.Count);
        var catchUps = lines.Where(l => l.LineKind == "CATCH_UP").ToList();
        Assert.Equal(["BOOK", "TAX"], catchUps.Select(l => l.BookCode));
        Assert.All(catchUps, l =>
        {
            Assert.Equal(december.ToDateTime(TimeOnly.MinValue), l.PlanMonth);
            Assert.False(string.IsNullOrWhiteSpace(l.Reason));
        });
        Assert.Equal(await Planned(late, "BOOK", december), catchUps[0].Amount);

        var generator = await Lines(id, done);
        Assert.Equal([("BOOK", "REGULAR"), ("TAX", "CATCH_UP"), ("TAX", "REGULAR")],
            generator.Select(l => (l.BookCode, l.LineKind)).OrderBy(l => l.BookCode, StringComparer.Ordinal).ThenBy(l => l.LineKind, StringComparer.Ordinal));
        Assert.Contains(run.CatchUps, c => c.AssetId == late && c.BookCode == "BOOK");
        Assert.DoesNotContain(run.CatchUps, c => c.AssetId == done && c.BookCode == "BOOK");
        Assert.Equal(simulation.CatchUps.Count, run.CatchUps.Count);
        Assert.Contains(run.Aggregates, a => a.LineKind == "CATCH_UP");
    }

    private sealed record LineRow(string BookCode, string LineKind, DateTime PlanMonth, decimal Amount, string? Reason);
}
