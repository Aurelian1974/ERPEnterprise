using System.Text;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Preluarea initiala si trecerea mijlocului fix in obiecte de inventar (02.15 M6 3.1, M5 3.7; pasul M6.4): importul CSV in ciorna OBF-INI (randurile
/// gresite resping fisierul), validarea nepotrivita cu soldul 8035 cere motivul (65790), iar IMF-OB cere decizia pentru fisele neamortizate complet
/// (65640) si articolul obiect de inventar, apoi deschide darea OBF-MF validata cu nota 8035, stornata odata cu iesirea.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InUseOpeningIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Day = new(2026, 11, 10);
    private static readonly DateOnly ExitDay = new(2026, 12, 15);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.IntakeCreate,
        FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues,
        FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DisposalCreate, FixedAssetsPermissions.DisposalValidate,
        FixedAssetsPermissions.DisposalReverse, FixedAssetsPermissions.DisposalApprove]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<string> AdminNo() => Query<string>("SELECT e.EmployeeNo FROM core.[User] AS u JOIN core.Employee AS e ON e.Id = u.EmployeeId WHERE u.Id = @Id",
        new { Id = Database.AdminId });

    private Task<(int Id, string Code)> Item(string name) => Query<(int, string)>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item, @Code;
        """, new { Code = "OBP-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    private Task<int> Location() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'OB-INI')
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'OB-INI', N'Birouri Cluj', 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'OB-INI';
        """, new { Database.CompanyId });

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Posted(string eventType, string key, long id, string documentType) =>
        PostAndRead(eventType, key, id, documentType);

    private async Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> PostAndRead(string eventType, string key, long id, string documentType)
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE @Type AND Payload LIKE @Id ORDER BY Id",
            new { Type = "%." + eventType, Id = $"%\"{key}\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(async sp =>
            {
                var handler = ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp);
                if (eventType == nameof(ObiectInventarDatInFolosinta))
                {
                    await handler.HandleAsync(JsonSerializer.Deserialize<ObiectInventarDatInFolosinta>(payload, Json)!, Ct);
                }
                else
                {
                    await handler.HandleAsync(JsonSerializer.Deserialize<MijlocFixIesit>(payload, Json)!, Ct);
                }
            });
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = @Type AND SourceDocumentId = @Id
            """, new { Type = documentType, Id = id }));
        return await QueryList<(string, decimal, decimal)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Type = documentType, Id = id });
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-3.1")]
    public async Task The_csv_import_creates_the_opening_draft_and_a_validation_off_the_8035_balance_needs_the_reason()
    {
        Allow();
        var (_, monitor) = await Item("Monitor 24\"");
        var (_, chair) = await Item("Scaun ergonomic");
        var no = await AdminNo();
        await Location();
        var transaction = await Transaction("OBF-INI");

        // Un rand gresit (articol necunoscut, rand fara primitor) respinge tot fisierul.
        var bad = Encoding.UTF8.GetBytes($"{InUseOpeningImport.Header}\nNU-EXISTA;{no};;;1;10\n{chair};;;;2;100\n");
        var rejected = await Send(new ImportInUseOpening(transaction, Day, "gresit.csv", bad));
        Assert.Null(rejected.Id);
        Assert.Equal(2, rejected.Errors.Count);
        Assert.Contains(rejected.Errors, e => e.Contains("NU-EXISTA", StringComparison.Ordinal));

        var good = Encoding.UTF8.GetBytes($"{InUseOpeningImport.Header}\n{monitor};{no};OB-INI;;3;\"1.240,00\";Birou 12;10.06.2025\n{chair};;OB-INI;;2;450.5\n");
        var imported = await Send(new ImportInUseOpening(transaction, Day, "preluare.csv", good));
        Assert.Empty(imported.Errors);
        Assert.Equal("4621.00", imported.Total);
        var draft = await Send(new GetInUseIssue(imported.Id!.Value));
        Assert.Equal((byte)1, draft.Status);
        Assert.Equal(["3720.00", "901.00"], draft.Lines.Select(l => l.Amount));

        // Fara nota 8035 in balanta: evidenta nu se potriveste; validarea cere motivul (65790), cu motivul trece si il pastreaza.
        var check = await Send(new GetInUseOpeningCheck(Day, draft.Id));
        Assert.False(check.Balanced);
        Assert.Equal(FaAmounts.Money(FaAmounts.Parse(check.Register) - FaAmounts.Parse(check.Ledger)), check.Difference);
        Assert.Equal("FA_INUSE_OPENING_MISMATCH", await Error(() => Send(new ValidateInUseIssue(draft.Id, draft.RowVersion))));
        await Send(new ValidateInUseIssue(draft.Id, draft.RowVersion, "Balanța de deschidere se încarcă ulterior"));
        Assert.Equal((byte)3, (await Send(new GetInUseIssue(draft.Id))).Status);
        // Data dării de pe rând (DataDarii, plan 5.1) trece pe pozițiile monitorului; scaunul, fără dată, are data documentului.
        Assert.Equal([(monitor, new DateTime(2025, 6, 10)), (chair, Day.ToDateTime(TimeOnly.MinValue))], await QueryList<(string, DateTime)>("""
            SELECT DISTINCT i.Code, r.PlacedOn FROM fa.InUseRecord AS r JOIN core.Item AS i ON i.Id = r.ItemId WHERE r.IssueId = @Id
            ORDER BY r.PlacedOn
            """, new { draft.Id }));
        Assert.Equal("Balanța de deschidere se încarcă ulterior",
            await Query<string>("SELECT OpeningMismatchReason FROM fa.InUseIssue WHERE Id = @Id", new { draft.Id }));
        Assert.Equal(check.Register, (await Send(new GetInUseOpeningCheck(Day))).Register);
    }

    /// <summary>Un bun din grupa AUTO pus in functiune pe 20.11.2026, amortizat in jurnalul BOOK cu suma data.</summary>
    private async Task<long> Asset(string name, decimal value, decimal depreciated)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        // Centrul de cost al fisei: nota iesirii il cere pe 6811 (cota lunii) si pe 603 (trecerea in OB).
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-OB')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-OB', N'Obiecte de inventar', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-OB';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: await Location(), ResponsibleEmployeeId: await Admin(),
            CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        if (depreciated != 0m)
        {
            await Execute("""
                INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
                VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', @Depreciated, 1, 'FixedAssets.DepreciationRun', 1, 1)
                """, new { Id = assetId, Depreciated = depreciated });
        }

        return assetId;
    }

    private async Task<AssetDisposalDto> Approved(SavedAssetDisposal saved)
    {
        var document = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ApproveAssetDisposal(document.Id, true, document.RowVersion));
        return await Send(new GetAssetDisposal(document.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.7")]
    public async Task The_asset_turned_into_an_inventory_object_needs_the_decision_and_the_item_then_opens_the_in_use_position_with_8035()
    {
        Allow();
        await Execute("UPDATE fa.FixedAssetSettings SET InUseTracking = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        var admin = await Admin();
        var (item, _) = await Item("Imprimantă laser");
        var committee = new[] { new DisposalMemberInput(admin, true, "Președinte") };
        var asset = await Asset("Imprimantă HP", 2_400m, 0m);
        var line = new[] { new AssetDisposalLineInput(asset) };

        // Fisa neamortizata fara decizie (65640); cu decizia, dar fara articol, e refuzata; cu articolul trece.
        // Fara motivul trecerii (raspunsul 2) ciorna e refuzata.
        var toOb = await Transaction("IMF-OB");
        Assert.Equal(DisposalErrorCodes.DetailsRequired, await Error(() => Send(new CreateAssetDisposal(toOb, ExitDay, null, null, "Sub prag", line,
            committee))));
        var draft = await Approved(await Send(new CreateAssetDisposal(toOb, ExitDay, null, null, "Sub prag", line, committee,
            ToInUseCause: ToInUseCauses.NoLongerFixedAsset)));
        Assert.Equal("FA_TO_OB_NOT_ALLOWED", await Error(() => Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion))));
        draft = await Approved(await Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, "Sub prag", line, committee, draft.RowVersion,
            ContractRef: "Decizia 7/2026", ToInUseCause: ToInUseCauses.NoLongerFixedAsset)));
        Assert.Equal(InUseErrorCodes.Invalid, await Error(() => Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion))));
        Assert.Equal("FA_INUSE_ITEM_NOT_OB", await Error(() => Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, "Sub prag", line, committee,
            draft.RowVersion, ContractRef: "Decizia 7/2026", InUseItems: [new DisposalInUseItemInput(asset, 1)], ToInUseCause: ToInUseCauses.NoLongerFixedAsset))));
        draft = await Approved(await Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, "Sub prag", line, committee, draft.RowVersion,
            ContractRef: "Decizia 7/2026", InUseItems: [new DisposalInUseItemInput(asset, item)], ToInUseCause: ToInUseCauses.NoLongerFixedAsset)));
        Assert.Equal([item], draft.InUseItems.Select(i => i.ItemId));

        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        var exited = await Send(new GetAssetDisposal(draft.Id));
        Assert.NotNull(exited.InUseIssueId);
        Assert.StartsWith("OBF", exited.InUseIssueNumber, StringComparison.Ordinal);
        var issue = await Send(new GetInUseIssue(exited.InUseIssueId!.Value));
        Assert.Equal(("OBF-MF", (byte)3, exited.Number), (issue.TransactionCode, issue.Status, issue.SourceNumber));
        var position = Assert.Single(issue.Records);
        Assert.Equal(("1", "2400.00"), (position.Quantity, position.Value));
        Assert.Contains((await Send(new GetInUseRecords(ExitDay, EmployeeId: admin))).Rows, r => r.Id == position.Id && r.ItemId == item);
        Assert.Equal([("8035", 2_400m, 0m)], await Posted(nameof(ObiectInventarDatInFolosinta), "inUseIssueId", issue.Id, FixedAssetDocumentTypes.InUseIssue));

        // Nota iesirii: valoarea neta „303 = 21x”, apoi „603 = 303”; fara 6583 (bunul nu iese din entitate).
        Assert.Equal(ToInUseCauses.NoLongerFixedAsset, exited.ToInUseCause);
        var note = await Posted(nameof(MijlocFixIesit), "assetDisposalId", exited.Id, FixedAssetDocumentTypes.AssetDisposal);
        var stock = Assert.Single(note, n => n.Account == "303");
        Assert.True(stock.Debit > 0m && stock.Debit == stock.Credit);
        Assert.Contains(("603", stock.Debit, 0m), note);
        Assert.DoesNotContain(note, n => n.Account == "6583");

        // Stornarea iesirii storneaza si darea: pozitia ramane fara cantitate.
        await Send(new ReverseAssetDisposal(exited.Id, ExitDay, "Greșit", exited.RowVersion));
        Assert.Equal((byte)8, (await Send(new GetInUseIssue(issue.Id))).Status);
        Assert.Equal(0m, await Query<decimal>("SELECT ISNULL(SUM(QuantityDelta), 0) FROM fa.InUseMovement WHERE InUseRecordId = @Id", new { position.Id }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.7")]
    public async Task Without_in_use_tracking_the_inventory_object_keeps_only_the_8035_value()
    {
        // Plan 5.3, punctul 10: fara evidenta de folosinta nu se deschide darea OBF-MF, dar nota iesirii pastreaza „8035” debit cu valoarea bruta.
        Allow();
        await Execute("UPDATE fa.FixedAssetSettings SET InUseTracking = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            var admin = await Admin();
            var asset = await Asset("Scaun ergonomic", 1_800m, 0m);
            var draft = await Approved(await Send(new CreateAssetDisposal(await Transaction("IMF-OB"), ExitDay, null, null, "Sub prag",
                [new AssetDisposalLineInput(asset)], [new DisposalMemberInput(admin, true, "Președinte")], ContractRef: "Decizia 8/2026",
                ToInUseCause: ToInUseCauses.NoLongerFixedAsset)));

            await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));

            var exited = await Send(new GetAssetDisposal(draft.Id));
            Assert.Null(exited.InUseIssueId);
            Assert.Contains(("8035", 1_800m, 0m), await Posted(nameof(MijlocFixIesit), "assetDisposalId", exited.Id, FixedAssetDocumentTypes.AssetDisposal));
        }
        finally
        {
            await Execute("UPDATE fa.FixedAssetSettings SET InUseTracking = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }
}
