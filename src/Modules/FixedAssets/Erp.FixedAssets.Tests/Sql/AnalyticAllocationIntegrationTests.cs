using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Nota de repartizare pe analitice (02.15 M4 3.1; pasul M4.1c, decizia din 10.12.2026): la activarea analiticelor pe o firma cu solduri,
/// soldul BOOK trece de pe contul sintetic al grupei pe analiticul locului si al gestiunii fiecarei fise (reclasificare, SourceKind 3); o a doua
/// repartizare nestornata e refuzata (65407), stornarea pune soldul inapoi.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AnalyticAllocationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.NomenclatureManage, FixedAssetsPermissions.ConfigurationView, FixedAssetsPermissions.ConfigurationManage]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Location(string code) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, @Code, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code });

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    /// <summary>Doua laptopuri la Cluj (6.000 lei impreuna), cu gestiunea aleasa la intrare, puse in functiune pe 20.11.2026.</summary>
    private async Task<IReadOnlyList<long>> Laptops(int custody)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput("Laptop Dell Latitude 5550", group, null, 6_000m, 2, LocationId: await Location("CJ"),
            ResponsibleEmployeeId: await Admin(), CustodyId: custody);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport laptopuri", null, null,
            false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return [.. intake.Lines.Select(l => l.AssetId)];
    }

    /// <summary>Analiticul contului grupei IT; contul sintetic devine neterminal (C1 3.4).</summary>
    private async Task<string> Analytic(string suffix)
    {
        var account = await Query<string>("SELECT AssetAccountCode FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        await Execute("""
            INSERT INTO fin.GlAccount (ChartId, Code, Name, ParentId, Level, AccountType, IsPostable, CompanyId, CreatedBy)
            SELECT p.ChartId, CONCAT(p.Code, N'.', @Suffix), CONCAT(p.Name, N' ', @Suffix), p.Id, p.Level + 1, p.AccountType, 1, NULL, 1
            FROM fin.GlAccount AS p
            JOIN fin.ChartOfAccounts AS c ON c.Id = p.ChartId AND c.Kind = 1
            WHERE p.Code = @Account AND NOT EXISTS (SELECT 1 FROM fin.GlAccount AS x WHERE x.ChartId = p.ChartId AND x.Code = CONCAT(p.Code, N'.', @Suffix));
            DECLARE @Chart int = (SELECT TOP (1) p.ChartId FROM fin.GlAccount AS p JOIN fin.ChartOfAccounts AS c ON c.Id = p.ChartId AND c.Kind = 1 WHERE p.Code = @Account);
            EXEC fin.usp_GlAccount_RefreshPostable @ChartId = @Chart;
            """, new { Account = account, Suffix = suffix });
        return account;
    }

    private async Task Post(long allocationId)
    {
        var payloads = await QueryList<string>("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijloaceFixeRepartizate' AND Payload LIKE @Id ORDER BY Id
            """, new { Id = $"%\"analyticAllocationId\":{allocationId},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijloaceFixeRepartizate>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AnalyticAllocation' AND SourceDocumentId = @Id
            """, new { Id = allocationId }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long allocationId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AnalyticAllocation' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = allocationId });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public async Task The_allocation_moves_the_synthetic_balance_on_the_location_and_custody_analytic_once_and_the_reversal_moves_it_back()
    {
        Allow();
        var g31 = (await Send(new SaveFixedAssetNomenclature(new NomenclatureItemDto(null, NomenclatureKinds.Custody, "G31", "Gestiunea Cluj", null, null,
            false, false, true, null)))).Id;
        var laptops = await Laptops(g31);
        var account = await Analytic("CJ.G31");
        var date = new DateOnly(2026, 11, 30);

        // Fara analitice in setari, repartizarea e refuzata.
        Assert.Equal(OperationErrorCodes.Invalid, await Error(() => Send(new CreateAnalyticAllocation(date, null))));

        await Execute("UPDATE fa.FixedAssetSettings SET PlacementAccountAnalytics = 1, CustodyAccountAnalytics = 1 WHERE CompanyId = @CompanyId",
            new { Database.CompanyId });
        var preview = (await Send(new GetAnalyticAllocationPreview(date))).Where(l => laptops.Contains(l.AssetId)).ToList();
        Assert.Equal(2, preview.Count);
        Assert.All(preview, l => Assert.Equal(("CJ.G31", "3000.00"), (l.AccountAnalytic, l.GrossValue)));

        var saved = await Send(new CreateAnalyticAllocation(date, "Activarea analiticelor"));
        Assert.Equal(OperationErrorCodes.AllocationActive, await Error(() => Send(new CreateAnalyticAllocation(date, null))));

        await Post(saved.Id);
        Assert.Equal([(account, 0m, 6_000m), ($"{account}.CJ.G31", 6_000m, 0m)], await Entries(saved.Id));
        Assert.Equal(3, await Query<byte>("""
            SELECT TOP (1) SourceKind FROM fin.JournalEntry WHERE SourceDocumentType = N'FixedAssets.AnalyticAllocation' AND SourceDocumentId = @Id
            """, new { saved.Id }));

        var listed = Assert.Single(await Send(new GetAnalyticAllocations()), a => a.Id == saved.Id);
        Assert.Equal((AllocationAccounting.Number(saved.Id), (byte)3, 2, "6000.00"), (listed.Number, listed.Status, listed.AssetCount, listed.GrossValue));

        // Stornarea: soldul revine pe contul sintetic; dupa ea se poate face o repartizare noua.
        await Send(new ReverseAnalyticAllocation(saved.Id, date, "Analitice greșite", listed.RowVersion));
        await Post(saved.Id);
        Assert.All(await Entries(saved.Id), e => Assert.Equal(0m, e.Debit - e.Credit));
        var reversed = Assert.Single(await Send(new GetAnalyticAllocations()), a => a.Id == saved.Id);
        Assert.Equal((byte)8, reversed.Status);
        Assert.Equal(OperationErrorCodes.Status, await Error(() => Send(new ReverseAnalyticAllocation(saved.Id, date, "Din nou", reversed.RowVersion))));
    }

    /// <summary>R109: valori peste limita citirii, trimise direct comenzii, ca totalul sa depaseasca tipul decimal in C#: 400 cu mesaj (NET-10).</summary>
    [Fact]
    [Trait("Criteriu", "NET-10")]
    public async Task A_total_too_large_for_the_decimal_type_is_refused_as_invalid()
    {
        Allow();
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        var lines = Enumerable.Range(1, 3).Select(i => new AssetIntakeLineInput($"Utilaj {i}", group, null, 79_000_000_000_000_000_000_000_000_000m, 1)).ToList();
        Assert.Equal(CoreErrorCodes.ValueTooLarge, await Error(async () => await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null,
            "Aport", null, null, false, null, lines, null))));
    }
}
