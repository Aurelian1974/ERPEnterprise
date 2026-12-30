using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Invoices;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Coada „Imobilizări de preluat” (02.15 M2.4): linia de mijloc fix a facturii de furnizor (A5, NonStockAssetKind 1) contată pe 231.PRL, generarea MFI-FF cu o fișă pe
/// bucată, rămasul ASSET_IN, concurența, nota intrării pe 231.PRL și „Nu e imobilizare”. Factura se scrie direct (validată), fiindcă fluxul ei e testat în Achiziții.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PendingIntakeIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private int? location;
    private int? employee;

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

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

    private Task<int> CostCenter() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'ADM-CLJ')
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'ADM-CLJ', N'Administrativ Cluj', 1);
        SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'ADM-CLJ';
        """, new { Database.CompanyId });

    /// <summary>
    /// Factura validată a furnizorului (A5, starea 3) cu o linie de serviciu marcată mijloc fix: qty × preț, TVA 21% deductibil integral, centrul de cost dat.
    /// Întoarce factura și linia.
    /// </summary>
    private async Task<(long InvoiceId, long LineId)> Invoice(string docNo, decimal qty, decimal price)
    {
        var costCenter = await CostCenter();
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
            DECLARE @Variant int = (SELECT Id FROM core.ItemVariant WHERE Code = N'LAP-DL5550'), @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            IF @Variant IS NULL
            BEGIN
                DECLARE @Set int;
                SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
                INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
                VALUES (N'LAP-DL5550', N'Laptop Dell Latitude 5550', 2, @Set, @Uom, @Vat, 0, 1);
                DECLARE @Item int = SCOPE_IDENTITY();
                INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
                INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'LAP-DL5550', N'Laptop Dell Latitude 5550', 1);
                SET @Variant = SCOPE_IDENTITY();
            END;
            SELECT @Uom = i.BaseUomId FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Id = @Variant;

            INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, AccountingDate, CurrencyCode,
                ExchangeRate, [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, ValidatedAt, ValidatedBy, CreatedBy)
            SELECT @CompanyId, 1, N'FF ' + @DocNo, t.Id, @Partner, @DocNo, @Day, @Day, 'RON', 1, 3, @Net, @VatAmount, @Net + @VatAmount, @Net, @VatAmount,
                   @Net + @VatAmount, SYSUTCDATETIME(), 1, 1
            FROM core.TransactionType AS t WHERE t.Id = (SELECT MIN(Id) FROM core.TransactionType WHERE DocumentType = 'Purchasing.SupplierInvoice' AND CompanyId IS NULL);
            DECLARE @Invoice bigint = SCOPE_IDENTITY();
            INSERT INTO purch.SupplierInvoiceLine (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount,
                NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, NonStockAssetKind)
            VALUES (@Invoice, 1, 2, @Variant, @Uom, 1, @Qty, @Qty, @Price, 0, @Net, @Net, @Vat, 'A-S21', 100, @VatAmount, @VatAmount, 0, @CostCenter, 1);
            SELECT @Invoice, CAST(SCOPE_IDENTITY() AS bigint);
            """, new { Database.CompanyId, DocNo = docNo, Day = Day.ToDateTime(TimeOnly.MinValue), Qty = qty, Price = price, Net = net, VatAmount = vat, CostCenter = costCenter });
    }

    /// <summary>Nota de credit validată a furnizorului pe linia facturii (FixedAssetsTestBase.CreditNoteSql).</summary>
    private Task<long> CreditNote(long invoiceId, long lineId, string docNo, decimal qty, decimal price, byte? reason = null) =>
        Query<long>(CreditNoteSql, new { invoiceId, lineId, docNo, qty, price, reason });

    /// <summary>Nota facturii (FacturaFurnizorValidata, modelul C2 cu liniile de imobilizare), ca la validarea din A5.</summary>
    private Task PostInvoice(long invoiceId) => InTransaction(async sp =>
    {
        var detail = await sp.GetRequiredService<ISupplierInvoiceStore>().GetAsync(Database.CompanyId, invoiceId, Ct) ?? throw new InvalidOperationException();
        var accounting = SupplierInvoiceRules.Accounting(detail, detail.Header.Number!);
        await sp.GetRequiredService<IEventAccountingPort>().PostAsync(Guid.NewGuid(), nameof(FacturaFurnizorValidata), Database.CompanyId,
            accounting with { InvoiceVatLines = SupplierInvoiceRules.VatLines(detail, accounting) }, Ct);
    });

    /// <summary>Trimite la contare evenimentele intrării, ca procesatorul outbox-ului; nimic nu rămâne în coada contării.</summary>
    private async Task PostIntake(long intakeId)
    {
        var rows = await QueryList<(string Type, string Payload)>(
            "SELECT EventType, Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFix%' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetIntakeId\":{intakeId},%" });
        foreach (var (type, payload) in rows)
        {
            await InTransaction(sp => type.EndsWith(nameof(MijlocFixAnulat), StringComparison.Ordinal)
                ? ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(JsonSerializer.Deserialize<MijlocFixAnulat>(payload, Json)!, Ct)
                : ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(JsonSerializer.Deserialize<MijlocFixIntrat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetIntake' AND SourceDocumentId = @Id
            """, new { Id = intakeId }));
    }

    /// <summary>Soldul lui 231.PRL pe firmă (debit − credit), din notele contate.</summary>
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

    private async Task<PendingAssetLineInput> Pick(long invoiceId, long lineId, int pieces, IReadOnlyList<string>? serials = null)
    {
        var (loc, emp) = await Place();
        return new PendingAssetLineInput(invoiceId, lineId, pieces, await Group("IT"), LocationId: loc, ResponsibleEmployeeId: emp, SerialNumbers: serials);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A1")]
    [Trait("Criteriu", "02.15-M2-A4")]
    public async Task A_five_laptop_invoice_line_becomes_five_numbered_assets_and_clears_the_pending_account()
    {
        Allow();
        var before = await PendingBalance();
        var (invoiceId, lineId) = await Invoice("DTS 88231", 5m, 5_890m);
        await PostInvoice(invoiceId);
        // Factura: „231.PRL = 401” pentru valoare și „4426 = 401” pentru TVA (precizarea M2.4: datoria pe 401, plătită ca orice factură).
        Assert.Equal([("231.PRL", 29_450m, 0m), ("401", 0m, 35_634.50m), ("4426", 6_184.50m, 0m)],
            await Entries(FacturaFurnizorValidata.DocumentType, invoiceId));

        var queue = (await Send(new GetPendingAssetIntakes())).Single(q => q.LineId == lineId);
        Assert.Equal(("5", "5", "29450.00", "5890.00", (byte)1), (queue.Qty, queue.RemainingQty, queue.ValueRon, queue.UnitValueRon, queue.Kind));

        var tx = await Transaction("MFI-FF");
        var generated = await Send(new GenerateAssetIntakesFromInvoices(tx,
            [await Pick(invoiceId, lineId, 5, ["SN-1", "SN-2", "SN-3", "SN-4", "SN-5"])]));
        var draft = await Send(new GetAssetIntake(generated.Intakes.Single().Id));
        Assert.Equal(5, draft.Lines.Count);
        Assert.All(draft.Lines, l => Assert.Equal(("5890.00", "Purchasing.SupplierInvoice", lineId), (l.IntakeValue, l.SourceDocumentType!, l.SourceLineId!.Value)));
        Assert.Equal("FF DTS 88231", draft.SourceDocumentRef);

        // Ciorna rezervă toate bucățile: linia iese din coadă, iar a doua generare e refuzată (50045).
        Assert.DoesNotContain(await Send(new GetPendingAssetIntakes()), q => q.LineId == lineId);
        var again = await Pick(invoiceId, lineId, 1);
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, await Error(() => Send(new GenerateAssetIntakesFromInvoices(tx, [again]))));

        var done = await Send(new ValidateAssetIntake(draft.Id, draft.RowVersion));
        var intake = await Send(new GetAssetIntake(done.Id));
        var numbers = intake.Lines.Select(l => long.Parse(l.InventoryNumber![^6..], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(Enumerable.Range(0, 5).Select(i => numbers[0] + i), numbers);
        await PostIntake(intake.Id);
        Assert.Equal([("214", 29_450m, 0m), ("231.PRL", 0m, 29_450m)], await Entries(FixedAssetDocumentTypes.AssetIntake, intake.Id));
        Assert.Equal(before, await PendingBalance());

        // Linia preluată nu mai poate fi refuzată (50046) și nici factura stornată (aceeași regulă a Nucleului).
        Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, await Error(() => Send(new ReleasePendingAssetLine(invoiceId, lineId, "Greșeală"))));

        // Stornarea intrării readuce linia în coadă, cu toate bucățile.
        await Send(new ReverseAssetIntake(intake.Id, Day, "Factura greșită", (await Send(new GetAssetIntake(intake.Id))).RowVersion));
        Assert.Equal("5", (await Send(new GetPendingAssetIntakes())).Single(q => q.LineId == lineId).RemainingQty);
    }

    /// <summary>
    /// Notele de credit ale furnizorului pe linia nepreluată (R214): coada arată bucățile și valoarea rămase, egale cu 231.PRL, iar în registru intră numai ele, la valoarea
    /// redusă; după intrare 231.PRL revine la soldul de dinainte.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.15-M2-A4")]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_supplier_credit_notes_leave_only_the_remaining_pieces_and_value_to_be_taken_into_the_register()
    {
        Allow();
        var before = await PendingBalance();
        var (invoiceId, lineId) = await Invoice("DTS 88270", 3m, 5_500m);
        await PostInvoice(invoiceId);
        await PostInvoice(await CreditNote(invoiceId, lineId, "88271", 1m, 5_500m));
        await PostInvoice(await CreditNote(invoiceId, lineId, "88272", 1m, 600m, 3));
        Assert.Equal(before + 10_400m, await PendingBalance());

        var queue = (await Send(new GetPendingAssetIntakes())).Single(q => q.LineId == lineId);
        Assert.Equal(("2", "2", "10400.00", "5200.00"), (queue.Qty, queue.RemainingQty, queue.ValueRon, queue.UnitValueRon));

        var tx = await Transaction("MFI-FF");
        var all = await Pick(invoiceId, lineId, 3);
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, await Error(() => Send(new GenerateAssetIntakesFromInvoices(tx, [all]))));
        var generated = await Send(new GenerateAssetIntakesFromInvoices(tx, [await Pick(invoiceId, lineId, 2)]));
        var draft = await Send(new GetAssetIntake(generated.Intakes.Single().Id));
        Assert.Equal(["5200.00", "5200.00"], draft.Lines.Select(l => l.IntakeValue));
        var done = await Send(new ValidateAssetIntake(draft.Id, draft.RowVersion));
        await PostIntake(done.Id);

        Assert.Equal(before, await PendingBalance());
        Assert.DoesNotContain(await Send(new GetPendingAssetIntakes()), q => q.LineId == lineId);
    }

    /// <summary>Reducerea pe toată valoarea liniei (R214): bucățile rămân în coadă fără valoare și intră în registru așa, deci linia nu rămâne blocată.</summary>
    [Fact]
    [Trait("Criteriu", "02.15-M2-A4")]
    public async Task Pieces_whose_whole_value_was_rebated_enter_the_register_with_no_value()
    {
        Allow();
        var before = await PendingBalance();
        var (invoiceId, lineId) = await Invoice("DTS 88290", 2m, 1_000m);
        await PostInvoice(invoiceId);
        await PostInvoice(await CreditNote(invoiceId, lineId, "88291", 1m, 2_000m, 3));
        var queue = (await Send(new GetPendingAssetIntakes())).Single(q => q.LineId == lineId);
        Assert.Equal(("2", "0.00"), (queue.RemainingQty, queue.ValueRon));

        var generated = await Send(new GenerateAssetIntakesFromInvoices(await Transaction("MFI-FF"), [await Pick(invoiceId, lineId, 2)]));
        var draft = await Send(new GetAssetIntake(generated.Intakes.Single().Id));
        Assert.Equal(["0.00", "0.00"], draft.Lines.Select(l => l.IntakeValue));
        await Send(new ValidateAssetIntake(draft.Id, draft.RowVersion));
        Assert.DoesNotContain(await Send(new GetPendingAssetIntakes()), q => q.LineId == lineId);
        Assert.Equal(before, await PendingBalance());
    }

    /// <summary>Reducerea de preț validată chiar când se face intrarea: intrarea o așteaptă și preia valoarea redusă, nu pe cea citită înaintea ei.</summary>
    [Fact]
    [Trait("Criteriu", "02.15-M2-A4")]
    public async Task An_intake_waits_for_the_credit_note_being_validated_on_its_line_and_takes_the_reduced_value()
    {
        Allow();
        var (invoiceId, lineId) = await Invoice("DTS 88280", 1m, 5_500m);
        var (tx, pick) = (await Transaction("MFI-FF"), await Pick(invoiceId, lineId, 1));
        long intakeId = 0;
        await RebateDuring(invoiceId, lineId, "88281", 600m,
            async () => intakeId = (await Send(new GenerateAssetIntakesFromInvoices(tx, [pick]))).Intakes.Single().Id);
        Assert.Equal("4900.00", (await Send(new GetAssetIntake(intakeId))).Lines.Single().IntakeValue);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A2")]
    public async Task Two_simultaneous_generations_on_the_same_line_let_only_one_through()
    {
        Allow();
        var (invoiceId, lineId) = await Invoice("DTS 88232", 2m, 6_000m);
        var tx = await Transaction("MFI-FF");
        var pick = await Pick(invoiceId, lineId, 2);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await Send(new GenerateAssetIntakesFromInvoices(tx, [pick]));
                return "OK";
            }
            catch (ErpException e)
            {
                return e.Code;
            }
        }));

        Assert.Equal([DocumentLinkErrorCodes.LinkQtyExceeded, "OK"], results.Order(StringComparer.Ordinal));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(DISTINCT DestDocumentId) FROM core.DocumentLink
            WHERE SourceDocumentType = 'Purchasing.SupplierInvoice' AND SourceLineId = @LineId AND [State] = 1
            """, new { LineId = lineId }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A4")]
    public async Task A_line_that_is_not_an_asset_goes_back_to_expense_with_its_reason()
    {
        Allow();
        var before = await PendingBalance();
        var (invoiceId, lineId) = await Invoice("DTS 88233", 3m, 1_480m);
        await PostInvoice(invoiceId);
        Assert.Equal(before + 4_440m, await PendingBalance());

        Assert.Equal(ErpErrorKind.Validation.ToString(), (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new ReleasePendingAssetLine(invoiceId, lineId, " ")))).Kind.ToString());
        await Send(new ReleasePendingAssetLine(invoiceId, lineId, "Birourile sunt sub prag: obiecte de inventar"));

        Assert.DoesNotContain(await Send(new GetPendingAssetIntakes()), q => q.LineId == lineId);
        Assert.Equal((0, "Birourile sunt sub prag: obiecte de inventar"), await Query<(byte, string)>(
            "SELECT NonStockAssetKind, AssetReleaseReason FROM purch.SupplierInvoiceLine WHERE Id = @Id", new { Id = lineId }));

        // Nota de reîncadrare „628 = 231.PRL”, din evenimentul ImobilizareReincadrata (consumatorul Achizițiilor).
        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%ImobilizareReincadrata%' AND Payload LIKE @Line ORDER BY Id DESC",
            new { Line = $"%\"lineId\":{lineId},%" });
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostAssetReleaseEvents>(sp)
            .HandleAsync(JsonSerializer.Deserialize<ImobilizareReincadrata>(payload, Json)!, Ct));
        Assert.Equal([("231.PRL", 0m, 4_440m), ("628", 4_440m, 0m)], await Entries(ImobilizareReincadrata.DocumentType, lineId));
        Assert.Equal(before, await PendingBalance());

        // A doua oară linia nu mai e de mijloc fix (53450).
        Assert.Equal(InvoiceErrorCodes.AssetLineNotPending, await Error(() => Send(new ReleasePendingAssetLine(invoiceId, lineId, "Din nou"))));
    }

    [Fact]
    public async Task A_generated_draft_is_completed_in_place_and_keeps_its_values_sources_and_links()
    {
        Allow();
        var (invoiceId, lineId) = await Invoice("DTS 88240", 2m, 6_100m);
        await PostInvoice(invoiceId);
        var generated = await Send(new GenerateAssetIntakesFromInvoices(await Transaction("MFI-FF"), [await Pick(invoiceId, lineId, 2)]));
        var draft = await Send(new GetAssetIntake(generated.Intakes.Single().Id));
        var (loc, emp) = await Place();

        // Pasul M2.7b: denumirea, seria și locul pe fiecare fișă, PIF-ul la intrare; regimurile propuse din nou de grupă.
        var saved = await Send(new SaveAssetIntakeDetails(draft.Id, null, true, "Laptopuri birou Cluj",
            [.. draft.Lines.Select(l => new AssetIntakeLineDetailInput(l.LineNumber, $"Laptop {l.LineNumber}", l.AssetGroupId, l.ClassificationId, loc, emp,
                SerialNumber: $"SN-{l.LineNumber}", ManufactureYear: 2026))], draft.RowVersion));
        var after = await Send(new GetAssetIntake(saved.Id));
        Assert.True(after.CommissionImmediately);
        Assert.Equal("Laptopuri birou Cluj", after.Notes);
        Assert.Equal(["Laptop 1", "Laptop 2"], after.Lines.Select(l => l.Name));
        Assert.Equal(["SN-1", "SN-2"], after.Lines.Select(l => l.SerialNumber!));
        Assert.Equal(draft.Lines.Select(l => (l.Id, l.IntakeValue, l.SourceLineId)), after.Lines.Select(l => (l.Id, l.IntakeValue, l.SourceLineId)));
        Assert.All(after.Lines, l => Assert.Equal(["BOOK", "TAX"], l.Books.Select(b => b.BookCode)));

        // Legăturile rămân: linia nu revine în coadă; versiunea veche e refuzată; ciorna se validează.
        Assert.DoesNotContain(await Send(new GetPendingAssetIntakes()), q => q.LineId == lineId);
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, await Error(() => Send(new SaveAssetIntakeDetails(draft.Id, null, false, null,
            [.. draft.Lines.Select(l => new AssetIntakeLineDetailInput(l.LineNumber, l.Name, l.AssetGroupId, l.ClassificationId))], draft.RowVersion))));
        var done = await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion));
        Assert.All((await Send(new GetAssetIntake(done.Id))).Lines, l => Assert.Equal((byte)2, l.AssetStatus));
    }

    [Fact]
    public async Task A_manual_intake_is_not_completed_in_place_and_the_lookups_list_the_module_transactions()
    {
        Allow();
        var (loc, _) = await Place();
        var draft = await Send(new SaveAssetIntake(null, await Transaction("MFI-PRD"), Day, null, null, null, null, null, false, null,
            [new AssetIntakeLineInput("Banc de lucru", await Group("IT"), null, 7_000m, LocationId: loc)], null));
        var intake = await Send(new GetAssetIntake(draft.Id));
        Assert.Equal(IntakeErrorCodes.TransactionNotSupported, await Error(() => Send(new SaveAssetIntakeDetails(draft.Id, null, false, null,
            [new AssetIntakeLineDetailInput(1, "Banc", intake.Lines[0].AssetGroupId, null)], draft.RowVersion))));

        Permissions.Add(FixedAssetsPermissions.AssetView);
        var lookups = await Send(new Erp.FixedAssets.Application.Register.GetFixedAssetDocumentLookups());
        Assert.Contains(lookups.Transactions, t => t.Code == "MFI-FF" && t.DocumentType == "FixedAssets.AssetIntake");
        Assert.Contains(lookups.Transactions, t => t.Code == "PIF-MFI");
        Assert.Contains(lookups.Locations, l => l.Id == loc);
    }

    [Fact]
    public async Task An_intake_refuses_the_place_the_employee_and_the_dimensions_of_another_company()
    {
        Allow();
        var (invoiceId, lineId) = await Invoice("DTS 88250", 1m, 6_100m);
        await PostInvoice(invoiceId);
        var generated = await Send(new GenerateAssetIntakesFromInvoices(await Transaction("MFI-FF"), [await Pick(invoiceId, lineId, 1)]));
        var draft = await Send(new GetAssetIntake(generated.Intakes.Single().Id));
        var (transaction, group) = (await Transaction("MFI-PRD"), await Group("IT"));
        Task<SavedIntake> Manual((int? Location, int? Employee, int? CostCenter, int? Department) r) => Send(new SaveAssetIntake(null, transaction, Day, null, null, null,
            null, null, false, null, [new AssetIntakeLineInput("Banc de lucru", group, null, 7_000m, LocationId: r.Location, ResponsibleEmployeeId: r.Employee,
                CostCenterId: r.CostCenter, DepartmentId: r.Department)], null));
        Task<SavedIntake> Details((int? Location, int? Employee, int? CostCenter, int? Department) r) => Send(new SaveAssetIntakeDetails(draft.Id, null, false, null,
            [.. draft.Lines.Select(l => new AssetIntakeLineDetailInput(l.LineNumber, l.Name, l.AssetGroupId, l.ClassificationId, r.Location, r.Employee, r.CostCenter,
                r.Department))], draft.RowVersion));

        // SP-25 (R115): locul, responsabilul si dimensiunile altei firme sunt refuzate si la intrarea manuala, si la completarea ciornei generate.
        var (connection, other) = (Database.ConnectionString, Database.OtherCompanyId);
        (int? Location, int? Employee, int? CostCenter, int? Department)[] foreign =
        [
            (await CompanyRows.LocationAsync(connection, other), null, null, null), (null, await CompanyRows.EmployeeAsync(connection, other), null, null),
            (null, null, await CompanyRows.DimensionAsync(connection, other, "COST_CENTER"), null),
            (null, null, null, await CompanyRows.DimensionAsync(connection, other, "SITE")),
        ];
        foreach (var reference in foreign)
        {
            Assert.Equal(IntakeErrorCodes.IntakeInvalid, await Error(() => Manual(reference)));
            Assert.Equal(IntakeErrorCodes.IntakeInvalid, await Error(() => Details(reference)));
        }

        var (location, employee) = await Place();
        (int?, int?, int?, int?) own = (location, employee, await CostCenter(), await CompanyRows.DimensionAsync(connection, Database.CompanyId, "SITE"));
        await Manual(own);
        await Details(own);
    }
}
