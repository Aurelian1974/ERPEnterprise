using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Mijlocul fix recepționat înaintea facturii (02.15 M2.4b): linia NIR-ului cu NonStockAssetKind 1 contată „231.PRL = 408”, coada și generarea MFI-NIR, ajustarea de preț
/// NIR → factură (M2-A8: +120,00 lei pe fișa neamortizată, prospectiv pe cea amortizată, în ciorna încă nevalidată), profilul articolului și generarea automată.
/// NIR-ul și factura se scriu direct (validate), fiindcă fluxurile lor sunt testate în Achiziții.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReceiptIntakeIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 12);

    private int? location;
    private int? employee;

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code",
        new { Database.CompanyId, Code = code });

    private async Task<(int Location, int Employee)> Place()
    {
        location ??= await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-BIR')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-BIR', N'Birou Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-BIR';
            """, new { Database.CompanyId });
        employee ??= await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });
        return (location.Value, employee.Value);
    }

    /// <summary>Articolul nestocabil (serviciu) al monitoarelor și varianta lui; întoarce articolul.</summary>
    private Task<int> Item() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.ItemVariant WHERE Code = N'MON-DL2725')
        BEGIN
            DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (N'MON-DL2725', N'Monitor Dell P2725H', 2, @Set, @Uom, @Vat, 0, 1);
            DECLARE @Item int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'MON-DL2725', N'Monitor Dell P2725H', 1);
        END;
        SELECT v.ItemId FROM core.ItemVariant AS v WHERE v.Code = N'MON-DL2725';
        """);

    /// <summary>NIR-ul validat (A4, starea 3) cu o linie de mijloc fix (NonStockAssetKind 1): qty × preț, TVA 21%. Întoarce NIR-ul și linia.</summary>
    private async Task<(long ReceiptId, long LineId)> Receipt(string number, decimal qty, decimal price)
    {
        await Item();
        var net = qty * price;
        var vat = decimal.Round(net * 0.21m, 2, MidpointRounding.AwayFromZero);
        return await Query<(long, long)>("""
            DECLARE @Partner int = (SELECT Id FROM core.Partner WHERE Code = N'DITECH');
            IF @Partner IS NULL
            BEGIN
                INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
                VALUES (N'DITECH', N'Ditech Solutions SRL', 1, N'31415926', 0, 1, 1, N'Str. Fabricii 7', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
                SET @Partner = SCOPE_IDENTITY();
            END;
            DECLARE @Variant int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            SELECT @Variant = v.Id, @Uom = i.BaseUomId FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Code = N'MON-DL2725';

            INSERT INTO purch.GoodsReceipt (CompanyId, Number, TransactionTypeId, PartnerId, WarehouseId, ReceiptDate, AccountingDate, CurrencyCode, ExchangeRate,
                [Status], NetAmountRon, CreatedBy)
            SELECT @CompanyId, @Number, (SELECT MIN(Id) FROM core.TransactionType WHERE DocumentType = 'Purchasing.GoodsReceipt' AND CompanyId IS NULL), @Partner, 1,
                   @Day, @Day, 'RON', 1, 3, @Net, 1;
            DECLARE @Receipt bigint = SCOPE_IDENTITY();
            INSERT INTO purch.GoodsReceiptLine (ReceiptId, LineNumber, ItemVariantId, UomId, UomFactor, CountedQty, AcceptedQty, UnitPrice, VatRateId, NetAmount,
                NetAmountRon, VatAmountRon, NonStockAssetKind)
            VALUES (@Receipt, 1, @Variant, @Uom, 1, @Qty, @Qty, @Price, @Vat, @Net, @Net, @VatAmount, 1);
            SELECT @Receipt, CAST(SCOPE_IDENTITY() AS bigint);
            """, new { Database.CompanyId, Number = number, Day = Day.ToDateTime(TimeOnly.MinValue), Qty = qty, Price = price, Net = net, VatAmount = vat });
    }

    /// <summary>
    /// Factura validată (A5) a liniei NIR-ului: aceeași cantitate, netul NIR-ului plus diferența; ReceiptNetAmountRon = netul NIR-ului facturat, TVA-ul NIR-ului de pe 4428.
    /// Întoarce factura.
    /// </summary>
    private Task<long> Invoice(string docNo, long receiptId, long receiptLineId, decimal difference) => Query<long>("""
        DECLARE @Partner int, @Qty decimal(19,6), @Price decimal(19,6), @ReceiptNet decimal(19,4), @ReceiptVat decimal(19,4), @Variant int, @Uom int, @Vat int;
        SELECT @Partner = r.PartnerId, @Qty = l.AcceptedQty, @ReceiptNet = l.NetAmountRon, @ReceiptVat = l.VatAmountRon, @Variant = l.ItemVariantId, @Uom = l.UomId,
               @Vat = l.VatRateId
        FROM purch.GoodsReceiptLine AS l JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId WHERE l.Id = @LineId;
        DECLARE @Net decimal(19,4) = @ReceiptNet + @Difference;
        DECLARE @VatAmount decimal(19,4) = ROUND(@Net * 0.21, 2);
        SET @Price = @Net / @Qty;

        INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode,
            ExchangeRate, [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, ValidatedAt, ValidatedBy, CreatedBy)
        SELECT @CompanyId, 1, N'FF ' + @DocNo, t.Id, @Partner, @DocNo, @Day, @Day, 'RON', 1, 3, @Net, @VatAmount, @Net + @VatAmount, @Net, @VatAmount,
               @Net + @VatAmount, SYSUTCDATETIME(), 1, 1
        FROM core.TransactionType AS t WHERE t.Id = (SELECT MIN(Id) FROM core.TransactionType WHERE DocumentType = 'Purchasing.SupplierInvoice' AND CompanyId IS NULL);
        DECLARE @Invoice bigint = SCOPE_IDENTITY();
        INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount,
            NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, SourceDocumentType, SourceDocumentId, SourceLineId,
            NonStockAssetKind, ReceiptNetAmountRon)
        VALUES (@Invoice, 1, 2, @Variant, @Uom, 1, @Qty, @Qty, @Price, 0, @Net, @Net, @Vat, 'A-S21', 100, @VatAmount, @VatAmount, @ReceiptVat,
            'Purchasing.GoodsReceipt', @ReceiptId, @LineId, 1, @ReceiptNet);
        SELECT @Invoice;
        """, new { Database.CompanyId, DocNo = docNo, Day = Day.ToDateTime(TimeOnly.MinValue), ReceiptId = receiptId, LineId = receiptLineId, Difference = difference });

    /// <summary>Nota NIR-ului (ReceptieNIRValidata, modelul C2), ca la validarea din A4.</summary>
    private Task PostReceipt(long receiptId) => InTransaction(async sp =>
    {
        var detail = await sp.GetRequiredService<IGoodsReceiptStore>().GetAsync(Database.CompanyId, receiptId, Ct) ?? throw new InvalidOperationException();
        await sp.GetRequiredService<IEventAccountingPort>().PostAsync(Guid.NewGuid(), nameof(ReceptieNIRValidata), Database.CompanyId,
            GoodsReceiptRules.Accounting(detail, detail.Header.Number!, true) ?? throw new InvalidOperationException(), Ct);
    });

    /// <summary>Nota facturii și evenimentul DiferentaPretFactura, ca la validarea din A5; întoarce evenimentul.</summary>
    private async Task<DiferentaPretFactura> PostInvoice(long invoiceId)
    {
        DiferentaPretFactura? evt = null;
        await InTransaction(async sp =>
        {
            var detail = await sp.GetRequiredService<ISupplierInvoiceStore>().GetAsync(Database.CompanyId, invoiceId, Ct) ?? throw new InvalidOperationException();
            var accounting = SupplierInvoiceRules.Accounting(detail, detail.Header.Number!);
            await sp.GetRequiredService<IEventAccountingPort>().PostAsync(Guid.NewGuid(), "FacturaFurnizorValidata", Database.CompanyId,
                accounting with { InvoiceVatLines = SupplierInvoiceRules.VatLines(detail, accounting) }, Ct);
            evt = SupplierInvoiceRules.AssetPriceDifferences(detail, detail.Header.Number!, Database.CompanyId, Guid.NewGuid());
        });
        return evt ?? throw new InvalidOperationException("Factura nu are diferență de preț.");
    }

    /// <summary>Consumatorul Mijloacelor fixe al diferenței (în tranzacția lui, cu contextul firmei).</summary>
    private Task Adjust(DiferentaPretFactura evt) => InTransaction(sp => sp.GetRequiredService<AssetPriceAdjustment>().ApplyAsync(evt, Ct));

    /// <summary>Trimite la contare evenimentele MijlocFixIntrat ale intrării, ca procesatorul outbox-ului.</summary>
    private async Task PostIntake(long intakeId)
    {
        var payloads = await QueryList<string>(
            "SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixIntrat%' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetIntakeId\":{intakeId},%" });
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixIntrat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetIntake' AND SourceDocumentId = @Id
            """, new { Id = intakeId }));
    }

    private Task<decimal> PendingBalance() => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0)
        FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS g ON g.Id = l.AccountId
        WHERE e.CompanyId = @CompanyId AND g.Code = N'231.PRL'
        """, new { Database.CompanyId });

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(string sourceType, long sourceId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Type = sourceType, Id = sourceId });

    /// <summary>Generează ciorna MFI-NIR pe toate bucățile liniei NIR-ului.</summary>
    private async Task<AssetIntakeDto> Draft(long receiptId, long lineId, int pieces)
    {
        var (loc, emp) = await Place();
        var generated = await Send(new GenerateAssetIntakesFromInvoices(await Transaction("MFI-NIR"),
            [new PendingAssetLineInput(receiptId, lineId, pieces, await Group("IT"), LocationId: loc, ResponsibleEmployeeId: emp)],
            SourceDocumentType: FixedAssetBehaviors.GoodsReceipt));
        return await Send(new GetAssetIntake(generated.Intakes.Single().Id));
    }

    private async Task<AssetIntakeDto> Validated(long receiptId, long lineId, int pieces)
    {
        var draft = await Draft(receiptId, lineId, pieces);
        var done = await Send(new ValidateAssetIntake(draft.Id, draft.RowVersion));
        return await Send(new GetAssetIntake(done.Id));
    }

    private Task<decimal> IntakeValue(long assetId) => Query<decimal>(
        "SELECT ISNULL(SUM(GrossDelta), 0) FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = @Book AND MovementType IN ('INTAKE', 'ADJUST')",
        new { Id = assetId, Book = AssetBooks.Book });

    [Fact]
    [Trait("Criteriu", "02.15-M2-A8")]
    public async Task A_120_lei_price_difference_raises_the_intake_value_of_an_undepreciated_asset()
    {
        Allow();
        var before = await PendingBalance();
        var (receiptId, lineId) = await Receipt("NIR-MF-001", 1m, 3_480m);
        await PostReceipt(receiptId);
        // TVA-ul NIR-ului merge pe 4428 („4428 = 408”), ca la mărfuri.
        Assert.Equal([("231.PRL", 3_480m, 0m), ("408", 0m, 4_210.80m), ("4428", 730.80m, 0m)], await Entries("Purchasing.GoodsReceipt", receiptId));

        var queue = (await Send(new GetPendingAssetIntakes())).Single(q => q.SourceDocumentType == FixedAssetBehaviors.GoodsReceipt && q.LineId == lineId);
        Assert.Equal(("1", "3480.00", "0.00"), (queue.RemainingQty, queue.ValueRon, queue.NonDeductibleVatRon));

        var intake = await Validated(receiptId, lineId, 1);
        var line = intake.Lines.Single();
        Assert.Equal(("3480.00", FixedAssetBehaviors.GoodsReceipt, lineId), (line.IntakeValue, line.SourceDocumentType!, line.SourceLineId!.Value));
        await PostIntake(intake.Id);
        Assert.Equal(before, await PendingBalance());

        // Factura vine cu +120,00 lei: 408 se închide la valoarea NIR-ului, diferența pe 231.PRL.
        var invoiceId = await Invoice("DTS 90110", receiptId, lineId, 120m);
        var evt = await PostInvoice(invoiceId);
        Assert.Equal(120m, evt.Lines.Single().DifferenceRon);
        Assert.Equal(before + 120m, await PendingBalance());

        await Adjust(evt);
        var assetId = line.AssetId;
        Assert.Equal(3_600m, await IntakeValue(assetId));
        var adjustment = await Query<(long Id, bool Prospective, DateTime Period)>("""
            SELECT a.AssetIntakeId, a.IsProspective, a.PeriodDate FROM fa.AssetIntakeAdjustment AS a WHERE a.AssetId = @Id
            """, new { Id = assetId });
        Assert.Equal((false, new DateTime(2026, 11, 1)), (adjustment.Prospective, adjustment.Period));
        Assert.Equal(("Intake.PriceAdjustment", (byte)2, "FF DTS 90110"), await Query<(string, byte, string)>("""
            SELECT t.Behavior, i.[Status], i.SourceDocumentRef FROM fa.AssetIntake AS i JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId WHERE i.Id = @Id
            """, new { adjustment.Id }));

        await PostIntake(adjustment.Id);
        Assert.Equal([("214", 120m, 0m), ("231.PRL", 0m, 120m)], await Entries(FixedAssetDocumentTypes.AssetIntake, adjustment.Id));
        Assert.Equal(before, await PendingBalance());

        // Ajustarea e document de sistem: se corectează prin stornarea facturii, nu din registru.
        var adj = await Send(new GetAssetIntake(adjustment.Id));
        Assert.Equal("FA_INTAKE_STATUS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ReverseAssetIntake(adj.Id, Day, "Test", adj.RowVersion)))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A8")]
    public async Task On_an_already_depreciated_asset_the_difference_is_a_prospective_change()
    {
        Allow();
        var (receiptId, lineId) = await Receipt("NIR-MF-002", 1m, 3_480m);
        var intake = await Validated(receiptId, lineId, 1);
        var assetId = intake.Lines.Single().AssetId;
        // Amortizarea lunii decembrie deja calculată (motorul vine în M3): ajustarea se aplică din ianuarie.
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, DocumentType, DocumentId, CreatedBy)
            SELECT b.AssetId, b.BookCode, '2026-12-01', 'DEPRECIATION', 58, 'FixedAssets.Depreciation', 0, 1 FROM fa.AssetBook AS b WHERE b.AssetId = @Id
            """, new { Id = assetId });

        await Adjust(await PostInvoice(await Invoice("DTS 90111", receiptId, lineId, 120m)));

        Assert.Equal((true, new DateTime(2027, 1, 1), 120m), await Query<(bool, DateTime, decimal)>(
            "SELECT IsProspective, PeriodDate, Amount FROM fa.AssetIntakeAdjustment WHERE AssetId = @Id", new { Id = assetId }));
        Assert.Equal(3_600m, await IntakeValue(assetId));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A8")]
    public async Task A_draft_intake_takes_its_share_and_the_pieces_not_taken_keep_theirs_in_the_queue()
    {
        Allow();
        var (receiptId, lineId) = await Receipt("NIR-MF-003", 3m, 3_480m);
        var draft = await Draft(receiptId, lineId, 2);

        await Adjust(await PostInvoice(await Invoice("DTS 90112", receiptId, lineId, 120m)));

        var lines = (await Send(new GetAssetIntake(draft.Id))).Lines;
        Assert.All(lines, l => Assert.Equal("3520.00", l.IntakeValue));
        Assert.Equal(0, await Query<int>("""
            SELECT COUNT(*) FROM fa.AssetIntakeAdjustment AS a JOIN fa.AssetIntakeLine AS l ON l.AssetId = a.AssetId WHERE l.AssetIntakeId = @Id
            """, new { draft.Id }));
        // Bucata nepreluată: valoarea liniei din coadă cuprinde diferența (10.440 + 120), restul 1.
        var queue = (await Send(new GetPendingAssetIntakes())).Single(q => q.SourceDocumentType == FixedAssetBehaviors.GoodsReceipt && q.LineId == lineId);
        Assert.Equal(("1", "10560.00"), (queue.RemainingQty, queue.ValueRon));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A8")]
    public async Task The_item_profile_proposes_the_asset_line_and_generates_the_intake_automatically()
    {
        Allow();
        var itemId = await Item();
        var proposer = new Func<decimal, Task<byte>>(async value =>
        {
            byte kind = 0;
            // Pragul livrat începe la activarea modulului (precizarea M2.2): propunerea se face la data de azi, nu la data documentelor din test.
            await InTransaction(async sp => kind = await sp.GetRequiredService<IAssetLineKindProposer>()
                .ProposeAsync(Database.CompanyId, RomaniaTime.Today(TimeProvider.System).AddDays(1), itemId, value, null, Ct));
            return kind;
        });

        Assert.Equal((byte)0, await proposer(6_200m));
        await Send(new SaveItemAssetProfile(itemId, await Group("IT"), null));
        Assert.Equal(await Group("IT"), (await Send(new GetItemAssetProfiles(itemId))).Single().AssetGroupId);
        // Pragul livrat al firmei e 5.000 lei.
        Assert.Equal((byte)1, await proposer(6_200m));
        Assert.Equal((byte)0, await proposer(1_200m));

        var (receiptId, lineId) = await Receipt("NIR-MF-004", 2m, 3_480m);
        Assert.Equal(await Group("IT"), (await Send(new GetPendingAssetIntakes()))
            .Single(q => q.SourceDocumentType == FixedAssetBehaviors.GoodsReceipt && q.LineId == lineId).ProposedAssetGroupId);

        // IntakeFromInvoiceMode 2: la validarea NIR-ului se generează ciorna MFI-NIR cu toate bucățile.
        await Execute("UPDATE fa.FixedAssetSettings SET IntakeFromInvoiceMode = 2 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            await InTransaction(sp => sp.GetRequiredService<AutoIntakeGeneration>().RunAsync(FixedAssetBehaviors.GoodsReceipt, receiptId, Ct));
        }
        finally
        {
            await Execute("UPDATE fa.FixedAssetSettings SET IntakeFromInvoiceMode = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
            await Send(new SaveItemAssetProfile(itemId, null, null));
        }

        Assert.Equal((1, 2, (byte)1), await Query<(int, int, byte)>("""
            SELECT COUNT(DISTINCT i.Id), COUNT(*), MIN(i.[Status])
            FROM fa.AssetIntakeLine AS l JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
            WHERE l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND l.SourceLineId = @LineId
            """, new { LineId = lineId }));
        Assert.DoesNotContain(await Send(new GetPendingAssetIntakes()), q => q.SourceDocumentType == FixedAssetBehaviors.GoodsReceipt && q.LineId == lineId);
    }
}
