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
/// Analiticele pe loc si gestiune (02.15 M4 3.1; pasul M4.1b, decizia din 10.12.2026): gestiunile firmei ca nomenclator, gestiunea pe loc si pe bon,
/// nota bonului „21x.TM.G02 = 21x.CJ.G01” pe analiticele locatiei si gestiunii, stornarea cu nota inversa, bonul fara schimbare de analitic fara nota.
/// Gestiunea aleasa la intrare sau la punerea in functiune (pasul M4.1c) ajunge pe locul fisei.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PlacementAnalyticsIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.TransferCreate, FixedAssetsPermissions.TransferValidate, FixedAssetsPermissions.NomenclatureManage]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Location(string code) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, @Code, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code });

    private Task<int> CostCenter(string code) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = @Code)
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, @Code, 1);
        SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = @Code;
        """, new { Database.CompanyId, Code = code });

    private async Task<int> Custody(string code, string name)
    {
        var saved = await Send(new SaveFixedAssetNomenclature(new NomenclatureItemDto(null, NomenclatureKinds.Custody, code, name, null, null, false, false, true,
            null)));
        return saved.Id;
    }

    /// <summary>Analiticele contului grupei IT (valoarea bruta) pentru doua locuri; contul sintetic devine neterminal.</summary>
    private async Task<string> Analytics(params string[] suffixes)
    {
        var account = await Query<string>("SELECT AssetAccountCode FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        foreach (var suffix in suffixes)
        {
            await Execute("""
                INSERT INTO fin.GlAccount (ChartId, Code, Name, ParentId, Level, AccountType, IsPostable, CompanyId, CreatedBy)
                SELECT p.ChartId, CONCAT(p.Code, N'.', @Suffix), CONCAT(p.Name, N' ', @Suffix), p.Id, p.Level + 1, p.AccountType, 1, NULL, 1
                FROM fin.GlAccount AS p
                JOIN fin.ChartOfAccounts AS c ON c.Id = p.ChartId AND c.Kind = 1
                WHERE p.Code = @Account AND NOT EXISTS (SELECT 1 FROM fin.GlAccount AS x WHERE x.ChartId = p.ChartId AND x.Code = CONCAT(p.Code, N'.', @Suffix));
                DECLARE @Chart int = (SELECT TOP (1) p.ChartId FROM fin.GlAccount AS p JOIN fin.ChartOfAccounts AS c ON c.Id = p.ChartId AND c.Kind = 1 WHERE p.Code = @Account);
                EXEC fin.usp_GlAccount_RefreshPostable @ChartId = @Chart;
                """, new { Account = account, Suffix = suffix });
        }

        return account;
    }

    /// <summary>Doua laptopuri la Cluj (6.000 lei impreuna), puse in functiune pe 20.11.2026; gestiunea aleasa la intrare sau la PIF (M4.1c).</summary>
    private async Task<IReadOnlyList<long>> Laptops(int custody, bool atCommissioning = false)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput("Laptop Dell Latitude 5550", group, null, 6_000m, 2, LocationId: await Location("CJ"),
            ResponsibleEmployeeId: await Admin(), CostCenterId: await CostCenter("CC-ADM-CJ"), CustodyId: atCommissioning ? null : custody);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport laptopuri", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")],
            atCommissioning ? [.. intake.Lines.Select(l => new CommissioningFindingInput(l.AssetId, 1, null, custody))] : null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assets = intake.Lines.Select(l => l.AssetId).ToList();
        Assert.All(intake.Lines, l => Assert.Equal(atCommissioning ? null : custody, l.CustodyId));
        Assert.Equal([custody, custody], await QueryList<int>("SELECT CustodyId FROM fa.AssetPlacement WHERE AssetId IN @Assets AND ValidTo IS NULL",
            new { Assets = assets }));
        return assets;
    }

    private async Task Post(long transferId)
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixMutat' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetTransferId\":{transferId},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixMutat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetTransfer' AND SourceDocumentId = @Id
            """, new { Id = transferId }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long transferId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetTransfer' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = transferId });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public async Task The_transfer_moves_the_gross_value_between_the_location_and_custody_analytics_and_the_reversal_moves_it_back()
    {
        Allow();
        await Execute("UPDATE fa.FixedAssetSettings SET PlacementAccountAnalytics = 1, CustodyAccountAnalytics = 1 WHERE CompanyId = @CompanyId",
            new { Database.CompanyId });
        var g01 = await Custody("G01", "Gestiunea Cluj");
        var g02 = await Custody("G02", "Gestiunea Timișoara");
        var account = await Analytics("CJ.G01", "TM.G02");
        var laptops = await Laptops(g01);
        var timisoara = await Location("TM");
        var center = await CostCenter("CC-VNZ-TM");

        var reason = await Query<int>("SELECT Id FROM fa.AssetReason WHERE Kind = 7 AND Code = 'ALT-SEDIU'");
        var saved = await Send(new CreateAssetTransfer(await Transaction("BMF-MAN"), new DateOnly(2026, 11, 25), reason, await Admin(), null, null,
            [.. laptops.Select(a => new AssetTransferLineInput(a, timisoara, null, center, null, g02))]));
        var draft = await Send(new GetAssetTransfer(saved.Id));
        Assert.All(draft.Lines, l => Assert.Equal((g01, g02), (l.FromCustodyId, l.CustodyId)));
        var done = await Send(new ValidateAssetTransfer(saved.Id, saved.RowVersion));
        Assert.Equal(g02, await Query<int>("SELECT CustodyId FROM fa.AssetPlacement WHERE AssetId = @Id AND ValidTo IS NULL", new { Id = laptops[0] }));

        await Post(saved.Id);
        Assert.Equal([($"{account}.CJ.G01", 0m, 6_000m), ($"{account}.TM.G02", 6_000m, 0m)], await Entries(saved.Id));

        // Stornarea: aceeasi nota cu semn opus; soldul fiecarui analitic revine la zero.
        await Send(new ReverseAssetTransfer(saved.Id, new DateOnly(2026, 11, 26), "Greșeală", done.RowVersion));
        await Post(saved.Id);
        Assert.All(await Entries(saved.Id), e => Assert.Equal(0m, e.Debit - e.Credit));
        Assert.Equal(g01, await Query<int>("SELECT CustodyId FROM fa.AssetPlacement WHERE AssetId = @Id AND ValidTo IS NULL", new { Id = laptops[0] }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public async Task A_transfer_that_keeps_the_location_and_custody_has_no_note()
    {
        Allow();
        var g11 = await Custody("G11", "Gestiunea Cluj 2");
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        await Execute("UPDATE fa.FixedAssetSettings SET PlacementAccountAnalytics = 1, CustodyAccountAnalytics = 1 WHERE CompanyId = @CompanyId",
            new { Database.CompanyId });

        // Cu analitic pe gestiune, intrarea fara gestiune nu se valideaza (nota ei ar ajunge in coada).
        var line = new AssetIntakeLineInput("Monitor", group, null, 900m, LocationId: await Location("CJ"), ResponsibleEmployeeId: await Admin());
        var monitor = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport monitor", null, null, false, null, [line], null));
        Assert.Equal(IntakeErrorCodes.PlacementRequired,
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetIntake(monitor.Id, monitor.RowVersion)))).Code);

        // Fise intrate inainte de activarea analiticelor: gestiunea vine la PIF.
        await Execute("UPDATE fa.FixedAssetSettings SET PlacementAccountAnalytics = 0, CustodyAccountAnalytics = 0 WHERE CompanyId = @CompanyId",
            new { Database.CompanyId });
        var laptops = await Laptops(g11, atCommissioning: true);
        await Execute("UPDATE fa.FixedAssetSettings SET PlacementAccountAnalytics = 1, CustodyAccountAnalytics = 1 WHERE CompanyId = @CompanyId",
            new { Database.CompanyId });

        // Se schimba doar responsabilul: locatia si gestiunea raman, deci analiticul ramane si bonul nu are nota.
        var saved = await Send(new CreateAssetTransfer(await Transaction("BMF-MAN"), new DateOnly(2026, 11, 25), null, null, null, null,
            [.. laptops.Select(a => new AssetTransferLineInput(a, null, null, null, null, g11))]));
        var cluj = await Location("CJ");
        var center = await CostCenter("CC-ADM-CJ");
        var draft = await Send(new GetAssetTransfer(saved.Id));
        saved = await Send(new SaveAssetTransfer(saved.Id, draft.DocumentDate, null, null, null, null,
            [.. laptops.Select(a => new AssetTransferLineInput(a, cluj, null, center, null, g11))], draft.RowVersion));
        await Send(new ValidateAssetTransfer(saved.Id, saved.RowVersion));

        var payload = await Query<string>("""
            SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixMutat' AND Payload LIKE @Id ORDER BY Id DESC
            """, new { Id = $"%\"assetTransferId\":{saved.Id},%" });
        Assert.Null(JsonSerializer.Deserialize<MijlocFixMutat>(payload, Json)!.Accounting);
    }
}
