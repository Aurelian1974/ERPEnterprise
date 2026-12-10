using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Bonul de miscare prin pipeline (02.15 M4 3.1; pasul M4.1): locul inchis si deschis la data bonului, amortizarea pe centrul de cost de la sfarsitul
/// lunii, primirea pe linie, IAssetPlacementQuery, luna amortizata (65402), stornarea numai a ultimei operatii (65490).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TransferIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate, FixedAssetsPermissions.TransferCreate,
        FixedAssetsPermissions.TransferValidate, FixedAssetsPermissions.TransferConfirmReceipt]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Location(string code, string name) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, @Name, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code, Name = name });

    private Task<int> CostCenter(string code) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = @Code)
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, @Code, 1);
        SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = @Code;
        """, new { Database.CompanyId, Code = code });

    private Task<int> Employee(string number, string first, string last) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @Number)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, @Number, @First, @Last, 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @Number;
        """, new { Database.CompanyId, Number = number, First = first, Last = last });

    /// <summary>Laptopuri intrate la Cluj (CC-ADM-CJ), puse in functiune pe 20.11.2026: amortizarea incepe in decembrie.</summary>
    private async Task<IReadOnlyList<long>> Laptops(int pieces)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput("Laptop Dell Latitude 5550", group, null, 6_000m, pieces, LocationId: await Location("CJ-BIR", "Birou Cluj"),
            ResponsibleEmployeeId: await Admin(), CostCenterId: await CostCenter("CC-ADM-CJ"));
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport laptopuri", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return [.. intake.Lines.Select(l => l.AssetId)];
    }

    private async Task<AssetTransferDto> Transfer(IReadOnlyList<long> assets, DateOnly date, int location, int responsible, int costCenter)
    {
        var reason = await Query<int>("SELECT Id FROM fa.AssetReason WHERE Kind = 7 AND Code = 'ALT-SEDIU'");
        var saved = await Send(new CreateAssetTransfer(await Transaction("BMF-MAN"), date, reason, await Admin(), responsible, null,
            [.. assets.Select(a => new AssetTransferLineInput(a, location, responsible, costCenter, null))]));
        var done = await Send(new ValidateAssetTransfer(saved.Id, saved.RowVersion));
        return await Send(new GetAssetTransfer(done.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public async Task The_transfer_closes_the_old_place_opens_the_new_one_and_december_depreciation_goes_to_the_new_cost_center()
    {
        Allow();
        // Tranzactia cere confirmarea primitorului (DefaultsJson, M4 3.1).
        await Execute("UPDATE core.TransactionType SET DefaultsJson = N'{\"requireReceiverConfirmation\":true}' WHERE Code = N'BMF-MAN' AND CompanyId IS NULL");
        var laptops = await Laptops(2);
        var timisoara = await Location("TM-VNZ", "PL Timișoara, birou vânzări");
        var cristina = await Employee("cristina.marin", "Cristina", "Marin");
        var sales = await CostCenter("CC-VNZ-TM");
        var cluj = await CostCenter("CC-ADM-CJ");

        var bmf = await Transfer(laptops, new DateOnly(2026, 11, 25), timisoara, cristina, sales);

        Assert.Equal((byte)3, bmf.Status);
        Assert.StartsWith("BMF", bmf.Number, StringComparison.Ordinal);
        Assert.True(bmf.RequiresReceipt);
        Assert.All(bmf.Lines, l => Assert.Equal(cluj, l.FromCostCenterId));
        Assert.All(bmf.Lines, l => Assert.Equal(sales, l.CostCenterId));
        Assert.Equal(2, await Query<int>("""
            SELECT COUNT(*) FROM fa.AssetPlacement AS p JOIN fa.AssetTransferLine AS l ON l.AssetId = p.AssetId AND l.AssetTransferId = @Id
            WHERE p.ValidTo = '20261125' AND p.CostCenterId = @Cluj
            """, new { bmf.Id, Cluj = cluj }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixMutat' AND Payload LIKE @Id",
            new { Id = $"%\"assetTransferId\":{bmf.Id},%" }));

        // IAssetPlacementQuery: locul vechi pana la data bonului, cel nou de la ea; bunurile Cristinei.
        await using (var provider = Services(null, null))
        {
            using var scope = provider.CreateScope();
            var placements = scope.ServiceProvider.GetRequiredService<IAssetPlacementQuery>();
            Assert.Equal(cluj, (await placements.GetAtAsync(laptops[0], new DateOnly(2026, 11, 24), Ct))!.CostCenterId);
            Assert.Equal(sales, (await placements.GetAtAsync(laptops[0], new DateOnly(2026, 11, 25), Ct))!.CostCenterId);
            Assert.Equal(laptops.Order(), (await placements.GetByEmployeeAsync(cristina, new DateOnly(2026, 12, 31), Ct)).Select(p => p.AssetId).Order());
        }

        // Primirea: Cristina scaneaza pe rand cele doua etichete.
        Assert.Equal(1, (await Send(new GetAssetTransfers(Unconfirmed: true))).Count(t => t.Id == bmf.Id));
        var first = await Send(new ConfirmAssetTransferReceipt(bmf.Id, [laptops[0]], bmf.RowVersion));
        Assert.Equal(1, first.PendingCount);
        Assert.Equal(OperationErrorCodes.Invalid, await Error(() => Send(new ConfirmAssetTransferReceipt(bmf.Id, [laptops[0]], first.RowVersion))));
        var second = await Send(new ConfirmAssetTransferReceipt(bmf.Id, [laptops[1]], first.RowVersion));
        Assert.Equal(0, second.PendingCount);
        Assert.DoesNotContain(await Send(new GetAssetTransfers(Unconfirmed: true)), t => t.Id == bmf.Id);

        // Amortizarea din decembrie (prima luna) merge pe CC-VNZ-TM.
        var run = await Send(new GenerateDepreciationRun(new DateOnly(2026, 12, 1)));
        Assert.Equal([sales], await QueryList<int>("""
            SELECT DISTINCT CostCenterId FROM fa.DepreciationRunLine WHERE DepreciationRunId = @Run AND AssetId IN @Assets
            """, new { Run = run, Assets = laptops }));
    }

    [Fact]
    public async Task Only_the_receiver_confirms_without_the_validate_right_and_an_identical_place_is_refused()
    {
        Allow();
        await Execute("UPDATE core.TransactionType SET DefaultsJson = N'{\"requireReceiverConfirmation\":true}' WHERE Code = N'BMF-MAN' AND CompanyId IS NULL");
        var laptop = (await Laptops(1)).Single();
        var other = await Employee("ion.pop", "Ion", "Pop");
        var bmf = await Transfer([laptop], new DateOnly(2026, 11, 26), await Location("CJ-BIR", "Birou Cluj"), other, await CostCenter("CC-ADM-CJ"));

        // Responsabilul de loc (fara Transfer.Validate) nu confirma bunurile altcuiva.
        Permissions.Remove(FixedAssetsPermissions.TransferValidate);
        Assert.Equal(OperationErrorCodes.Invalid, await Error(() => Send(new ConfirmAssetTransferReceipt(bmf.Id, null, bmf.RowVersion))));
        Permissions.Add(FixedAssetsPermissions.TransferValidate);

        // Acelasi loc pe toate campurile: 65404.
        var saved = await Send(new CreateAssetTransfer(await Transaction("BMF-MAN"), new DateOnly(2026, 11, 27), null, null, null, null,
            [new AssetTransferLineInput(laptop, bmf.Lines[0].LocationId, other, bmf.Lines[0].CostCenterId, null)]));
        Assert.Equal("FA_TRANSFER_SAME_PLACE", await Error(() => Send(new ValidateAssetTransfer(saved.Id, saved.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A9")]
    public async Task A_transfer_in_a_depreciated_month_is_refused_and_only_the_last_operation_is_reversed()
    {
        Allow();
        var laptop = (await Laptops(1)).Single();
        var cluj = await Location("CJ-BIR", "Birou Cluj");
        var admin = await Admin();
        var first = await Transfer([laptop], new DateOnly(2026, 11, 26), await Location("TM-VNZ", "PL Timișoara"), admin, await CostCenter("CC-VNZ-TM"));
        var second = await Transfer([laptop], new DateOnly(2026, 11, 28), cluj, admin, await CostCenter("CC-ADM-CJ"));

        // Primul bon nu e ultima operatie pe fisa (65490); al doilea se storneaza, apoi primul.
        Assert.Equal("FA_REVERSE_BLOCKED", await Error(() => Send(new ReverseAssetTransfer(first.Id, new DateOnly(2026, 11, 30), "Greșeală", first.RowVersion))));
        await Send(new ReverseAssetTransfer(second.Id, new DateOnly(2026, 11, 30), "Greșeală", second.RowVersion));
        await Send(new ReverseAssetTransfer(first.Id, new DateOnly(2026, 11, 30), "Greșeală", first.RowVersion));
        Assert.Equal((byte)8, (await Send(new GetAssetTransfer(first.Id))).Status);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fa.AssetPlacement WHERE AssetId = @Id AND ValidTo IS NULL", new { Id = laptop }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.AssetPlacement WHERE AssetId = @Id AND SourceDocumentType = 'FixedAssets.AssetTransfer'",
            new { Id = laptop }));

        // Amortizarea din decembrie validata: un bon din decembrie e refuzat (65402).
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261201', 'DEPRECIATION', 166.67, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { Id = laptop });
        var late = await Send(new CreateAssetTransfer(await Transaction("BMF-MAN"), new DateOnly(2026, 12, 15), null, null, null, null,
            [new AssetTransferLineInput(laptop, cluj, await Employee("ion.pop", "Ion", "Pop"), null, null)]));
        Assert.Equal("FA_OPERATION_IN_CLOSED_MONTH", await Error(() => Send(new ValidateAssetTransfer(late.Id, late.RowVersion))));
    }
}
