using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Validarea si stornarea fisei AML (02.15 M3.5): lunile in ordine (65251), jurnalul pe fiecare regim, nota numai pe BOOK (6811 = 2813), fisa terminata
/// in starea 4, stornarea blocata de luna urmatoare sau de luna inchisa (65253), ciorna noua dupa stornare, PIF-ul blocat de amortizare.
/// Baza proprie a clasei: lunile validate nu se amesteca cu ale altor teste.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DepreciationValidationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly February = new(2027, 2, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues,
        FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate,
        FixedAssetsPermissions.DepreciationValidate, FixedAssetsPermissions.DepreciationReverse]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un aparat de 60.000 lei din aport, cu centrul de cost, pus in functiune pe 28.11.2026 (planul incepe in decembrie).</summary>
    private async Task<(long AssetId, AssetCommissioningDto Pif)> Asset(string name)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'MASUR'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-AML')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'MF-AML', N'Laborator', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'MF-AML';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, 60_000m, 1, LocationId: location, ResponsibleEmployeeId: await Employee(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport " + name, null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 28), "Recepție", [new CommissioningMemberInput(await Employee(), true, "Președinte")], null));
        var done = await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return (intake.Lines.Single().AssetId, await Send(new GetAssetCommissioning(done.Id)));
    }

    private Task<decimal> Planned(long assetId, string book, DateOnly month) => Query<decimal>("""
        SELECT s.Amount FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
        WHERE b.AssetId = @AssetId AND b.BookCode = @Book AND s.PeriodMonth = @Month AND s.IsCurrent = 1
        """, new { AssetId = assetId, Book = book, Month = month.ToDateTime(TimeOnly.MinValue) });

    private Task<decimal> Ledger(long assetId, string book, DateOnly month) => Query<decimal>("""
        SELECT ISNULL(SUM(DepreciationDelta), 0) FROM fa.AssetLedger
        WHERE AssetId = @AssetId AND BookCode = @Book AND PeriodDate = @Month AND MovementType = 'DEPRECIATION'
        """, new { AssetId = assetId, Book = book, Month = month.ToDateTime(TimeOnly.MinValue) });

    /// <summary>Trimite la contare evenimentele fisei, ca procesatorul outbox-ului; nota nu ramane in coada.</summary>
    private async Task PostEvents(long runId)
    {
        var rows = await QueryList<(string Type, string Payload)>(
            "SELECT EventType, Payload FROM core.Outbox WHERE EventType LIKE N'%.Amortizare%' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"depreciationRunId\":{runId},%" });
        Assert.NotEmpty(rows);
        foreach (var (type, payload) in rows)
        {
            await InTransaction(sp => type.EndsWith(nameof(AmortizareStornata), StringComparison.Ordinal)
                ? ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(JsonSerializer.Deserialize<AmortizareStornata>(payload, Json)!, Ct)
                : ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(JsonSerializer.Deserialize<AmortizareCalculata>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.DepreciationRun' AND SourceDocumentId = @Id
            """, new { Id = runId }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long runId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.DepreciationRun' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = runId });

    [Fact]
    [Trait("Criteriu", "02.15-M3-A3")]
    [Trait("Criteriu", "02.15-M3-A4")]
    [Trait("Criteriu", "02.15-M3-A10")]
    public async Task Validation_posts_every_book_in_order_and_reversal_restores_the_month_with_a_new_draft()
    {
        Allow();
        var (assetId, pif) = await Asset("Osciloscop");
        var (lastId, _) = await Asset("Multimetru");
        // „Multimetru” isi incheie planul in decembrie pe ambele regimuri (valoarea ramasa scade la 0 in luna aceea).
        await Execute("""
            UPDATE s SET IsCurrent = 0
            FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
            WHERE b.AssetId = @AssetId AND s.PeriodMonth > '20261201' AND s.IsCurrent = 1;
            UPDATE s SET Amount = OpeningNet, ClosingNet = 0
            FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
            WHERE b.AssetId = @AssetId AND s.PeriodMonth = '20261201' AND s.IsCurrent = 1;
            """, new { AssetId = lastId });

        // Decembrie: numarul, jurnalul pe fiecare regim, fisa terminata in starea 4.
        var decemberId = await Send(new GenerateDepreciationRun(December));
        var draft = await Send(new GetDepreciationRun(decemberId));
        Assert.DoesNotContain(draft.Exceptions, e => e.IsBlocking);
        await Send(new ValidateDepreciationRun(decemberId, draft.RowVersion!));
        var december = await Send(new GetDepreciationRun(decemberId));
        Assert.Equal((byte)DepreciationRunStatus.Validated, december.Status);
        Assert.False(string.IsNullOrEmpty(december.Number));
        foreach (var book in new[] { "BOOK", "TAX" })
        {
            Assert.Equal(await Planned(assetId, book, December), await Ledger(assetId, book, December));
            Assert.Equal(await Planned(lastId, book, December), await Ledger(lastId, book, December));
        }

        Assert.Equal(1, await Query<int>("SELECT CAST(MonthsDelta AS int) FROM fa.AssetLedger WHERE AssetId = @AssetId AND BookCode = 'BOOK' AND DocumentId = @Id " +
            "AND DocumentType = 'FixedAssets.DepreciationRun'", new { AssetId = assetId, Id = decemberId }));
        Assert.Equal((byte)4, await Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = lastId }));
        Assert.Equal((byte)2, await Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = assetId }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixAmortizatComplet' AND Payload LIKE @Id",
            new { Id = $"%\"assetId\":{lastId},%" }));

        // Nota: numai BOOK, „6811 = 2813” cu totalul regimului contabil.
        var accounting = JsonSerializer.Deserialize<AmortizareCalculata>(await Query<string>(
            "SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.AmortizareCalculata' AND Payload LIKE @Id",
            new { Id = $"%\"depreciationRunId\":{decemberId},%" }), Json)!;
        Assert.Equal(decimal.Parse(december.BookAmount, System.Globalization.CultureInfo.InvariantCulture),
            accounting.Accounting!.Components.Sum(c => c.Amount));
        Assert.All(accounting.Accounting.Components, c => Assert.Equal("Depreciation", c.Component));
        await PostEvents(decemberId);
        var bookTotal = accounting.Accounting.Components.Sum(c => c.Amount);
        Assert.Equal([("2813", 0m, bookTotal), ("6811", bookTotal, 0m)], await Entries(decemberId));

        // PIF-ul fiselor amortizate nu se mai storneaza.
        Assert.Equal("FA_COMMISSIONING_LOCKED", await Error(() => Send(new ReverseAssetCommissioning(pif.Id, new DateOnly(2026, 12, 31), "Test", pif.RowVersion))));

        // Lunile in ordine: februarie nu se valideaza inaintea lui ianuarie; a doua validare a aceleiasi ciorne e refuzata.
        var februaryId = await Send(new GenerateDepreciationRun(February));
        var february = await Send(new GetDepreciationRun(februaryId));
        Assert.Equal("FA_PREVIOUS_MONTH_OPEN", await Error(() => Send(new ValidateDepreciationRun(februaryId, february.RowVersion!))));
        Assert.Equal("FA_RUN_NOT_DRAFT", await Error(() => Send(new ValidateDepreciationRun(decemberId, december.RowVersion!))));

        var januaryId = await Send(new GenerateDepreciationRun(January));
        await Send(new ValidateDepreciationRun(januaryId, (await Send(new GetDepreciationRun(januaryId))).RowVersion!));
        var january = await Send(new GetDepreciationRun(januaryId));

        // Stornarea: decembrie e blocat de ianuarie validat; ianuarie se storneaza, jurnalul revine, luna primeste ciorna noua.
        Assert.Equal("FA_RUN_REVERSE_BLOCKED", await Error(() => Send(new ReverseDepreciationRun(decemberId, "Corecție", december.RowVersion!))));
        Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new ReverseDepreciationRun(januaryId, " ", january.RowVersion!))));
        var reversed = await Send(new ReverseDepreciationRun(januaryId, "Durată greșită", january.RowVersion!));
        Assert.Equal((byte)DepreciationRunStatus.Reversed, (await Send(new GetDepreciationRun(januaryId))).Status);
        Assert.Equal(0m, await Ledger(assetId, "BOOK", January));
        Assert.Equal(0m, await Ledger(assetId, "TAX", January));
        Assert.NotEqual(januaryId, reversed.DraftId);
        var redraft = await Send(new GetDepreciationRun(reversed.DraftId));
        Assert.Equal((byte)DepreciationRunStatus.Draft, redraft.Status);
        Assert.Equal(january.BookAmount, redraft.BookAmount);
        await PostEvents(januaryId);
        Assert.All(await Entries(januaryId), e => Assert.Equal(e.Debit, e.Credit));
        Assert.Equal("FA_RUN_NOT_VALIDATED", await Error(() => Send(new ReverseDepreciationRun(januaryId, "Din nou", reversed.RowVersion))));

        // Luna inchisa: ianuarie validat din nou nu se mai storneaza (M3-A10).
        await Send(new ValidateDepreciationRun(reversed.DraftId, redraft.RowVersion!));
        await Execute("""
            IF NOT EXISTS (SELECT 1 FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND [Year] = 2027)
                INSERT INTO fin.FiscalYear (CompanyId, [Year], StartDate, EndDate, CreatedBy) VALUES (@CompanyId, 2027, '2027-01-01', '2027-12-31', 1);
            DECLARE @Year int = (SELECT Id FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND [Year] = 2027);
            IF EXISTS (SELECT 1 FROM fin.AccountingPeriod WHERE FiscalYearId = @Year AND PeriodNo = 1)
                UPDATE fin.AccountingPeriod SET Status = 3 WHERE FiscalYearId = @Year AND PeriodNo = 1;
            ELSE
                INSERT INTO fin.AccountingPeriod (CompanyId, FiscalYearId, PeriodNo, StartDate, EndDate, Status, CreatedBy)
                VALUES (@CompanyId, @Year, 1, '2027-01-01', '2027-01-31', 3, 1);
            """, new { Database.CompanyId });
        var closed = await Send(new GetDepreciationRun(reversed.DraftId));
        Assert.Equal("FA_RUN_REVERSE_BLOCKED", await Error(() => Send(new ReverseDepreciationRun(reversed.DraftId, "Prea târziu", closed.RowVersion!))));
        Assert.Equal("FA_RUN_PERIOD_CLOSED", await Error(() => Send(new GenerateDepreciationRun(January))));

        // Dreptul: fara Validate nu se valideaza.
        Permissions.Remove(FixedAssetsPermissions.DepreciationValidate);
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateDepreciationRun(februaryId, february.RowVersion!)));
    }
}
