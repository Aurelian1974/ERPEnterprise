using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Registrele si fisa tipizata (02.15 M7 3.5; pasul M7.4): balanta pe grupe cu concordanta fata de notele contate (M7-A5), situatia amortizarii, registrul
/// numerelor de inventar, raportul grupat al obiectelor in folosinta, fisa tipizata si exporturile. Baza proprie a clasei.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RegisterReportIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly January = new(2026, 1, 1);
    private static readonly DateOnly December = new(2026, 12, 1);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Location(string code, string name) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, @Name, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code, Name = name });

    private Task<int> Item(string name) => Query<int>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item;
        """, new { Code = "RPT-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    private void Grant() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue]);

    /// <summary>Intrare prin aport (MFI-APT) in grupa AUTO, validata si pusa in functiune.</summary>
    private async Task<(long AssetId, string Number)> Asset(string name, decimal value, int location)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var employee = await Admin();
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false,
            null, [new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: employee, SerialNumber: "SN-" + name)],
            null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(employee, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var line = intake.Lines.Single();
        return (line.AssetId, line.InventoryNumber!);
    }

    /// <summary>Trimite la contare intrarile scrise dupa <paramref name="afterOutboxId"/>, ca procesatorul outbox-ului.</summary>
    private async Task PostIntakes(long afterOutboxId)
    {
        var payloads = await QueryList<string>(
            "SELECT Payload FROM core.Outbox WHERE Id > @After AND EventType LIKE N'%.MijlocFixIntrat' ORDER BY Id", new { After = afterOutboxId });
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixIntrat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>(
            "SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetIntake'"));
    }

    private static decimal Amount(string invariant) => TextDecimal.Parse(invariant);

    [Fact]
    [Trait("Criteriu", "02.15-M7-A5")]
    public async Task The_group_balance_adds_up_and_moves_with_the_posted_ledger()
    {
        Grant();
        var autoAccount = await Query<string>("SELECT AssetAccountCode FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var before = await Send(new GetAssetGroupBalance(January, December));
        var differenceBefore = before.Checks.Where(c => c.AccountCode == autoAccount && c.Kind == 1).Select(c => Amount(c.Difference)).SingleOrDefault();
        var grossBefore = before.Rows.Where(r => r.AssetAccountCode == autoAccount).Sum(r => Amount(r.GrossClosing));

        var outbox = await Query<long>("SELECT ISNULL(MAX(Id), 0) FROM core.Outbox");
        var location = await Location("RPT-SEDIU", "Sediu");
        await Asset("Autoutilitară", 84_000m, location);
        await Asset("Remorcă", 16_000m, location);
        await PostIntakes(outbox);

        var after = await Send(new GetAssetGroupBalance(January, December));
        // Sold initial + intrari − iesiri = sold final, pe fiecare grupa si pe total, pentru brut, amortizare si depreciere.
        foreach (var r in after.Rows.Append(after.Total))
        {
            Assert.Equal(Amount(r.GrossClosing), Amount(r.GrossOpening) + Amount(r.GrossIncrease) - Amount(r.GrossDecrease));
            Assert.Equal(Amount(r.DepreciationClosing), Amount(r.DepreciationOpening) + Amount(r.DepreciationIncrease) - Amount(r.DepreciationDecrease));
            Assert.Equal(Amount(r.ImpairmentClosing), Amount(r.ImpairmentOpening) + Amount(r.ImpairmentIncrease) - Amount(r.ImpairmentDecrease));
        }

        // Soldul final al registrului = valorile curente ale fiselor (vw_AssetBookBalance) pe regimul contabil.
        Assert.Equal(await Query<decimal>("""
            SELECT ISNULL(SUM(v.GrossValue), 0) FROM fa.vw_AssetBookBalance AS v WITH (NOEXPAND)
            JOIN fa.Asset AS a ON a.Id = v.AssetId JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
            WHERE a.CompanyId = @CompanyId AND v.BookCode = 'BOOK' AND g.Nature <> 5
            """, new { Database.CompanyId }), Amount(after.Total.GrossClosing));
        Assert.Equal(grossBefore + 100_000m, after.Rows.Where(r => r.AssetAccountCode == autoAccount).Sum(r => Amount(r.GrossClosing)));

        // Concordanta C3: notele contate muta balanta contabila cu exact cat s-a miscat registrul (diferenta contului ramane aceeasi).
        var check = after.Checks.Single(c => c.AccountCode == autoAccount && c.Kind == 1);
        Assert.Equal(differenceBefore, Amount(check.Difference));
        Assert.Equal(Amount(check.Register) - Amount(check.Ledger), Amount(check.Difference));

        // Plan 5.1 (sesiunea 6, E8): pe conturi aceleasi totaluri; 8035 si 231.PRL sunt informative; estimarea din plan nu schimba brutul si nu scade amortizarea.
        Assert.Equal(Amount(after.Total.GrossClosing), after.AccountRows.Sum(r => Amount(r.GrossClosing)));
        Assert.Equal(Amount(after.Total.DepreciationClosing), after.AccountRows.Sum(r => Amount(r.DepreciationClosing)));
        Assert.Contains(after.Checks, c => c.Kind == GroupBalanceCheckKinds.InUseObjects && c.AccountCode == "8035");
        // 231.PRL e starea de azi, deci apare numai cand perioada ajunge in luna curenta; la anul 2026, incheiat, lipseste.
        var today = Erp.FixedAssets.Domain.BusinessDay.Today(TimeProvider.System);
        var month = new DateOnly(today.Year, today.Month, 1);
        Assert.Contains((await Send(new GetAssetGroupBalance(month, month))).Checks, c => c.Kind == GroupBalanceCheckKinds.PendingIntake && c.AccountCode == "231.PRL");
        Assert.DoesNotContain(after.Checks, c => c.Kind == GroupBalanceCheckKinds.PendingIntake);
        var estimated = await Send(new GetAssetGroupBalance(January, December, EstimateFromPlan: true));
        Assert.Equal(Amount(after.Total.GrossClosing), Amount(estimated.Total.GrossClosing));
        Assert.True(Amount(estimated.Total.DepreciationClosing) >= Amount(after.Total.DepreciationClosing));
        Assert.Equal(after.Checks.Count, estimated.Checks.Count);

        // Fiscalul nu are concordanta (balanta contabila e a regimului contabil).
        Assert.Empty((await Send(new GetAssetGroupBalance(January, December, AssetBooks.Tax))).Checks);
        Assert.Contains("toMonth", (await Assert.ThrowsAsync<ErpValidationException>(() => Send(new GetAssetGroupBalance(December, January)))).Errors.Keys);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A5")]
    public async Task Registers_statement_in_use_report_and_sheet_read_the_journals()
    {
        Grant();
        var location = await Location("RPT-DEP", "Depozit rapoarte");
        var (assetId, number) = await Asset("Stivuitor raport", 98_400m, location);

        // Registrul numerelor: cautarea dupa prefixul numarului, cu documentul de intrare.
        var register = await Send(new GetInventoryNumberRegister(number));
        var row = Assert.Single(register.Rows);
        Assert.Equal(assetId, row.AssetId);
        Assert.StartsWith("MFI-APT", row.IntakeDocument, StringComparison.Ordinal);
        Assert.True(register.Numbers >= 1);
        Assert.Equal(1, (await Send(new GetInventoryNumberRegister("Stivuitor rap"))).TotalCount);
        // A doua fisa e a testului, ca pagina de doua randuri sa nu depinda de fisele create de alte teste ale clasei (R146).
        await Asset("Transpalet raport", 12_300m, location);
        Assert.Equal(2, (await Send(new GetInventoryNumberRegister(Take: 2))).Rows.Count);

        // Plan 5.1 (sesiunea 6, E7): numarul se da la validare, deci data alocarii e ziua de azi; formularul 14-2-1 se tipareste.
        Assert.Equal(Erp.FixedAssets.Domain.BusinessDay.Today(TimeProvider.System), row.AllocatedOn);
        Assert.NotEmpty((await Send(new PrintInventoryNumberRegister(number))).Content);

        // Situatia amortizarii: fisa noua are valoarea bruta si nicio amortizare.
        var statement = await Send(new GetDepreciationStatement(December));
        var line = statement.Rows.Single(r => r.AssetId == assetId);
        Assert.Equal(98_400m, Amount(line.GrossValue));
        Assert.Equal(0m, Amount(line.Accumulated));
        Assert.Equal(98_400m, Amount(line.NetValue));
        Assert.Contains((await Send(new GetDepreciationStatement(December, AssetBooks.Tax))).Rows, r => r.AssetId == assetId);

        // Obiectele de inventar in folosinta pe locatie: pozitia data in folosinta apare cu valoarea ei.
        var issue = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), new DateOnly(2026, 12, 1), null,
            [new InUseIssueLineInput(1, null, await Item("Scaun raport"), null, 4m, 150m, await Admin(), location, null, null)]));
        await Send(new ValidateInUseIssue(issue.Id, issue.RowVersion, "Fără balanță de deschidere în test"));
        var byLocation = await Send(new GetInUseGroupedReport(new DateOnly(2026, 12, 31), InUseGroupings.Location));
        var place = byLocation.Rows.Single(r => r.KeyId == location);
        Assert.Equal(600m, Amount(place.Value));
        Assert.Equal(4m, Amount(place.Quantity));
        Assert.Contains((await Send(new GetInUseGroupedReport(new DateOnly(2026, 12, 31), InUseGroupings.Age))).Rows, r => r.KeyId == 1);

        // Fisa tipizata si exporturile.
        Erp.Pdf.PdfSetup.Configure(null);
        Assert.NotEmpty((await Send(new PrintAssetSheet(assetId))).Content);
        Assert.Equal("FA_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new PrintAssetSheet(long.MaxValue)))).Code);
        foreach (var code in new[] { RegisterReportCodes.GroupBalance, RegisterReportCodes.DepreciationStatement, RegisterReportCodes.NumberRegister,
            RegisterReportCodes.InUseGrouped })
        {
            Assert.NotEmpty((await Send(new ExportFixedAssetReport(code, From: January, To: December, PeriodMonth: December))).Content);
        }
    }
}
