using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Modernizarea prin pipeline (02.15 M4 3.2; pasul M4.2): componenta noua din factura (MVM-MOD) doar pe BOOK, cu valoarea pe TAX la parinte, linia facturii
/// consumata o singura data (65411), nota „21x = 231.PRL”, planul din luna efectului; modernizarea manuala, fisa amortizata complet (65412), stornarea numai a
/// ultimei operatii (65490).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ValueChangeIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ValueChangeCreate, FixedAssetsPermissions.ValueChangeValidate, FixedAssetsPermissions.OperationReverse]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un bun din grupa IT (componente amortizate separat), intrat prin aport si pus in functiune pe 20.11.2026: amortizarea incepe in decembrie.</summary>
    private async Task<long> Asset(string name, decimal value)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'IT'", new { Database.CompanyId });
        await Execute("UPDATE fa.AssetGroup SET ComponentPolicy = 1 WHERE Id = @Id", new { Id = group });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BV-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'BV-DEP', N'Depozit Brașov', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BV-DEP';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DEP-BV')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-DEP-BV', N'Depozit Brașov', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DEP-BV';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    /// <summary>Factura validata a furnizorului (A5, starea 3) cu o linie de mijloc fix (NonStockAssetKind 1), TVA deductibil integral.</summary>
    private Task<(long InvoiceId, long LineId)> Invoice(string docNo, decimal net)
    {
        var vat = decimal.Round(net * 0.21m, 2, MidpointRounding.AwayFromZero);
        return Query<(long, long)>("""
            DECLARE @Partner int = (SELECT Id FROM core.Partner WHERE Code = N'LINDE');
            IF @Partner IS NULL
            BEGIN
                INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
                VALUES (N'LINDE', N'Linde Material Handling SRL', 1, N'27182818', 0, 1, 1, N'Str. Industriei 3', N'Ilfov', N'IF', 'RO', 1, 1);
                SET @Partner = SCOPE_IDENTITY();
            END;
            DECLARE @Variant int = (SELECT Id FROM core.ItemVariant WHERE Code = N'BAT-80V'), @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            IF @Variant IS NULL
            BEGIN
                DECLARE @Set int;
                SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
                INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
                VALUES (N'BAT-80V', N'Baterie de tracțiune 80V', 2, @Set, @Uom, @Vat, 0, 1);
                DECLARE @Item int = SCOPE_IDENTITY();
                INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
                INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'BAT-80V', N'Baterie de tracțiune 80V', 1);
                SET @Variant = SCOPE_IDENTITY();
            END;
            SELECT @Uom = i.BaseUomId FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Id = @Variant;

            INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode,
                ExchangeRate, [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, ValidatedAt, ValidatedBy, CreatedBy)
            SELECT @CompanyId, 1, N'FF ' + @DocNo, t.Id, @Partner, @DocNo, '20261121', '20261121', 'RON', 1, 3, @Net, @VatAmount, @Net + @VatAmount, @Net, @VatAmount,
                   @Net + @VatAmount, SYSUTCDATETIME(), 1, 1
            FROM core.TransactionType AS t WHERE t.Id = (SELECT MIN(Id) FROM core.TransactionType WHERE DocumentType = 'Purchasing.SupplierInvoice' AND CompanyId IS NULL);
            DECLARE @Invoice bigint = SCOPE_IDENTITY();
            INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount,
                NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, NonStockAssetKind)
            VALUES (@Invoice, 1, 2, @Variant, @Uom, 1, 1, 1, @Net, 0, @Net, @Net, @Vat, 'A-S21', 100, @VatAmount, @VatAmount, 0, 1);
            SELECT @Invoice, CAST(SCOPE_IDENTITY() AS bigint);
            """, new { Database.CompanyId, DocNo = docNo, Net = net, VatAmount = vat });
    }

    /// <summary>Trimite la contare evenimentele documentului, ca procesatorul outbox-ului; nimic nu ramane in coada contarii.</summary>
    private async Task Post(long id)
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixModificat' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetValueChangeId\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixModificat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetValueChange' AND SourceDocumentId = @Id
            """, new { Id = id }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long id) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetValueChange' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = id });

    private Task<decimal> Ledger(long assetId, string book) => Query<decimal>("""
        SELECT ISNULL(SUM(GrossDelta), 0) FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = @Book AND MovementType = 'IMPROVEMENT'
        """, new { Id = assetId, Book = book });

    private async Task<AssetValueChangeDto> Manual(long assetId, decimal amount, short? life = null)
    {
        var saved = await Send(new CreateAssetValueChange(await Transaction("MVM-MODM"), new DateOnly(2026, 11, 25), null, null, null, null,
            [new AssetValueChangeLineInput(assetId, amount, life)]));
        return await Send(new GetAssetValueChange(saved.Id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A2")]
    public async Task The_battery_becomes_a_book_only_component_adds_its_value_on_tax_to_the_parent_and_the_invoice_line_is_taken_once()
    {
        Allow();
        var forklift = await Asset("Stivuitor Linde E20", 98_400m);
        var parentNumber = await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = forklift });
        var (invoiceId, lineId) = await Invoice("LND 55188", 14_200m);
        var tx = await Transaction("MVM-MOD");
        var input = new AssetValueChangeLineInput(forklift, RemainingLifeMonths: 48, AsComponent: true, ComponentName: "Baterie de tracțiune 80V",
            InvoiceId: invoiceId, InvoiceLineId: lineId);

        var draft = await Send(new CreateAssetValueChange(tx, new DateOnly(2026, 11, 21), null, null, null, null, [input]));
        // Linia rezervata de ciorna nu se mai ia o data (65411).
        Assert.Equal(ValueChangeErrorCodes.SourceLineConsumed, await Error(() => Send(new CreateAssetValueChange(tx, new DateOnly(2026, 11, 22), null, null, null,
            null, [input with { AsComponent = false, ComponentName = null }]))));

        var done = await Send(new ValidateAssetValueChange(draft.Id, draft.RowVersion));
        var mvm = await Send(new GetAssetValueChange(done.Id));

        Assert.Equal((byte)3, mvm.Status);
        Assert.StartsWith("MVM", mvm.Number, StringComparison.Ordinal);
        Assert.Equal(new DateOnly(2026, 12, 1), mvm.EffectiveMonth);
        var line = mvm.Lines.Single();
        Assert.Equal("14200.00", line.Amount);
        Assert.Equal($"{parentNumber}/1", line.ComponentInventoryNumber);
        var component = line.ComponentAssetId!.Value;
        Assert.Equal(((byte)2, forklift), await Query<(byte, long)>("SELECT Status, ParentAssetId FROM fa.Asset WHERE Id = @Id", new { Id = component }));

        // BOOK: componenta, 48 de luni din decembrie, 295,83 pe luna; TAX: valoarea la parinte, componenta fara amortizare fiscala.
        Assert.Equal(14_200m, await Ledger(component, "BOOK"));
        Assert.Equal(0m, await Ledger(component, "TAX"));
        Assert.Equal(14_200m, await Ledger(forklift, "TAX"));
        Assert.Equal(0m, await Ledger(forklift, "BOOK"));
        Assert.Equal("NONE", await Query<string>("""
            SELECT p.Code FROM fa.AssetBook AS b JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId WHERE b.AssetId = @Id AND b.BookCode = 'TAX'
            """, new { Id = component }));
        var plan = await QueryList<(DateTime Month, decimal Amount)>("""
            SELECT s.PeriodMonth, s.Amount FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
            WHERE b.AssetId = @Id AND b.BookCode = 'BOOK' AND s.IsCurrent = 1 ORDER BY s.PeriodMonth
            """, new { Id = component });
        Assert.Equal(48, plan.Count);
        Assert.Equal(new DateTime(2026, 12, 1), plan[0].Month);
        Assert.Equal(295.83m, plan[0].Amount);
        Assert.Equal(14_200m, plan.Sum(p => p.Amount));

        // Nota: contul grupei = 231.PRL, 14.200,00.
        await Post(mvm.Id);
        var entries = await Entries(mvm.Id);
        Assert.Contains(("231.PRL", 0m, 14_200m), entries);
        Assert.Single(entries, e => e.Account.StartsWith("21", StringComparison.Ordinal) && e.Debit == 14_200m);

        // Validata, linia ramane consumata.
        Assert.Equal(ValueChangeErrorCodes.SourceLineConsumed, await Error(() => Send(new CreateAssetValueChange(tx, new DateOnly(2026, 11, 23), null, null, null,
            null, [input with { AsComponent = false, ComponentName = null }]))));
    }

    /// <summary>Reducerea de preț validată chiar când se face modernizarea din factură: modernizarea o așteaptă și preia valoarea redusă (R214).</summary>
    [Fact]
    [Trait("Criteriu", "02.15-M4-A2")]
    public async Task An_improvement_waits_for_the_credit_note_being_validated_on_its_line_and_takes_the_reduced_value()
    {
        Allow();
        var asset = await Asset("Stivuitor cu reducere", 50_000m);
        var (invoiceId, lineId) = await Invoice("LND 55200", 10_000m);
        var tx = await Transaction("MVM-MOD");
        long id = 0;
        await RebateDuring(invoiceId, lineId, "LND 55201", 1_500m, async () => id = (await Send(new CreateAssetValueChange(tx, new DateOnly(2026, 11, 21), null, null, null, null,
            [new AssetValueChangeLineInput(asset, RemainingLifeMonths: 48, InvoiceId: invoiceId, InvoiceLineId: lineId)]))).Id);
        Assert.Equal("8500.00", (await Send(new GetAssetValueChange(id))).Lines.Single().Amount);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A10")]
    public async Task A_manual_improvement_is_reversed_only_while_no_later_depreciation_exists()
    {
        Allow();
        var laptop = await Asset("Server Dell R760", 60_000m);
        Assert.Equal("FA_IMPROVEMENT_AMOUNT_INVALID", await Error(() => Manual(laptop, 0m)));

        // Fara amortizare dupa ea, modernizarea se storneaza: jurnalul net 0, nota cu minus, linia nu mai e activa.
        var first = await Manual(laptop, 2_000m);
        Assert.Null(first.ConstructionId);
        var done = await Send(new ValidateAssetValueChange(first.Id, first.RowVersion));
        Assert.Equal(2_000m, await Ledger(laptop, "BOOK"));
        await Send(new ReverseAssetValueChange(first.Id, new DateOnly(2026, 11, 30), "Greșeală", done.RowVersion));
        Assert.Equal((byte)8, (await Send(new GetAssetValueChange(first.Id))).Status);
        Assert.Equal(0m, await Ledger(laptop, "BOOK"));
        await Post(first.Id);
        var entries = await Entries(first.Id);
        Assert.Contains(entries, e => e.Account == "722");
        Assert.All(entries, e => Assert.Equal(0m, e.Debit - e.Credit));

        // Dupa amortizarea din decembrie, stornarea e refuzata (65490).
        var second = await Manual(laptop, 3_000m);
        var validated = await Send(new ValidateAssetValueChange(second.Id, second.RowVersion));
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261201', 'DEPRECIATION', 1050.00, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { Id = laptop });
        Assert.Equal("FA_REVERSE_BLOCKED", await Error(() => Send(new ReverseAssetValueChange(second.Id, new DateOnly(2026, 12, 31), "Greșeală",
            validated.RowVersion))));
    }

    [Fact]
    public async Task A_fully_depreciated_asset_needs_a_new_life_and_comes_back_into_service()
    {
        Allow();
        var asset = await Asset("Imprimantă HP M480", 9_000m);
        await Execute("UPDATE fa.Asset SET Status = 4 WHERE Id = @Id", new { Id = asset });

        var withoutLife = await Manual(asset, 1_500m);
        Assert.Equal("FA_NEW_LIFE_REQUIRED", await Error(() => Send(new ValidateAssetValueChange(withoutLife.Id, withoutLife.RowVersion))));

        var withLife = await Manual(asset, 1_500m, life: 24);
        var lifeBefore = await Query<short>("SELECT UsefulLifeMonths FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = 'BOOK'", new { Id = asset });
        var done = await Send(new ValidateAssetValueChange(withLife.Id, withLife.RowVersion));
        Assert.Equal((byte)2, await Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = asset }));
        Assert.Equal((short)24, await Query<short>("SELECT UsefulLifeMonths FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = 'BOOK'", new { Id = asset }));

        // Stornarea reface durata si starea.
        await Send(new ReverseAssetValueChange(withLife.Id, new DateOnly(2026, 11, 30), "Greșeală", done.RowVersion));
        Assert.Equal((byte)4, await Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = asset }));
        Assert.Equal(lifeBefore, await Query<short>("SELECT UsefulLifeMonths FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = 'BOOK'", new { Id = asset }));
    }
}
