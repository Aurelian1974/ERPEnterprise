using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.FixedAssets.Infrastructure.Events;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;
using Erp.Purchasing.Infrastructure.Invoices;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Investiția în curs (02.15 M2 3.5, pasul M2.5a): INC 000004 „Rampă de încărcare depozit Cluj” (exemplul 4.2) cu facturile de investiție (INC-FF, contate de factură pe
/// 231.INV cu proiectul), manopera proprie „231.INV = 722”, decontarea valorică MFI-INC pe două fișe și refuzul decontării suplimentare (M2-A6). Bonul de consum din stoc
/// (INC-BC, 8.240,00 în exemplu, M2.5b) are testul lui; în exemplul complet materialele sunt o a treia factură de investiție, ca totalul să rămână 186.500,00. Facturile
/// și bonurile de consum se scriu direct (validate).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ConstructionIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.ConstructionManage, FixedAssetsPermissions.IntakeCreate,
        FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Group(string code) => Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = @Code",
        new { Database.CompanyId, Code = code });

    private Task<int> Dimension(string type, string code, string name) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = @Type AND Code = @Code)
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, @Type, @Code, @Name, 1);
        SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = @Type AND Code = @Code;
        """, new { Database.CompanyId, Type = type, Code = code, Name = name });

    private async Task<(int Location, int Employee)> Place() =>
        (await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP';
            """, new { Database.CompanyId }),
        await Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId }));

    /// <summary>Factura validată a constructorului cu o linie de serviciu de investiție în curs (A5, NonStockAssetKind 2) pe proiectul dat, TVA 21% deductibil.</summary>
    private async Task<(long InvoiceId, long LineId)> Invoice(string docNo, decimal net, int projectId)
    {
        var costCenter = await Dimension("COST_CENTER", "LOG-CLJ", "Logistică Cluj");
        var vat = decimal.Round(net * 0.21m, 2, MidpointRounding.AwayFromZero);
        return await Query<(long, long)>("""
            DECLARE @Partner int = (SELECT Id FROM core.Partner WHERE Code = N'CONSTRUCT');
            IF @Partner IS NULL
            BEGIN
                INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
                VALUES (N'CONSTRUCT', N'Construct Ardeal SRL', 1, N'27182818', 0, 1, 1, N'Str. Depozitelor 3', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
                SET @Partner = SCOPE_IDENTITY();
            END;
            DECLARE @Variant int = (SELECT Id FROM core.ItemVariant WHERE Code = N'SRV-CONSTR'), @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            IF @Variant IS NULL
            BEGIN
                DECLARE @Set int;
                SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
                INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
                VALUES (N'SRV-CONSTR', N'Lucrări de construcții', 2, @Set, @Uom, @Vat, 0, 1);
                DECLARE @Item int = SCOPE_IDENTITY();
                INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
                INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'SRV-CONSTR', N'Lucrări de construcții', 1);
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
                NetAmountRon, VatRateId, VatOperationType, DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, ProjectId, NonStockAssetKind)
            VALUES (@Invoice, 1, 2, @Variant, @Uom, 1, 1, 1, @Net, 0, @Net, @Net, @Vat, 'A-S21', 100, @VatAmount, @VatAmount, 0, @CostCenter, @Project, 2);
            SELECT @Invoice, CAST(SCOPE_IDENTITY() AS bigint);
            """, new { Database.CompanyId, DocNo = docNo, Day = Day.ToDateTime(TimeOnly.MinValue), Net = net, VatAmount = vat, CostCenter = costCenter, Project = projectId });
    }

    /// <summary>Nota facturii (FacturaFurnizorValidata, cu linia CipPending pe 231.INV), ca la validarea din A5.</summary>
    private Task PostInvoice(long invoiceId) => InTransaction(async sp =>
    {
        var detail = await sp.GetRequiredService<ISupplierInvoiceStore>().GetAsync(Database.CompanyId, invoiceId, Ct) ?? throw new InvalidOperationException();
        var accounting = SupplierInvoiceRules.Accounting(detail, detail.Header.Number!);
        await sp.GetRequiredService<IEventAccountingPort>().PostAsync(Guid.NewGuid(), nameof(FacturaFurnizorValidata), Database.CompanyId,
            accounting with { InvoiceVatLines = SupplierInvoiceRules.VatLines(detail, accounting) }, Ct);
    });

    /// <summary>Trimite la contare evenimentele modulului scrise după <paramref name="afterOutboxId"/>, ca procesatorul outbox-ului; nimic nu rămâne în coada contării.</summary>
    private async Task PostEvents(long afterOutboxId)
    {
        var rows = await QueryList<(string Type, string Payload)>(
            "SELECT EventType, Payload FROM core.Outbox WHERE Id > @After AND (EventType LIKE N'%.MijlocFix%' OR EventType LIKE N'%.InvestitieCost%') ORDER BY Id",
            new { After = afterOutboxId });
        foreach (var (type, payload) in rows)
        {
            await InTransaction(sp =>
            {
                var handler = ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp);
                return type switch
                {
                    _ when type.EndsWith(nameof(MijlocFixAnulat), StringComparison.Ordinal) => handler.HandleAsync(JsonSerializer.Deserialize<MijlocFixAnulat>(payload, Json)!, Ct),
                    _ when type.EndsWith(nameof(MijlocFixIntrat), StringComparison.Ordinal) => handler.HandleAsync(JsonSerializer.Deserialize<MijlocFixIntrat>(payload, Json)!, Ct),
                    _ when type.EndsWith(nameof(InvestitieCostStornat), StringComparison.Ordinal) =>
                        handler.HandleAsync(JsonSerializer.Deserialize<InvestitieCostStornat>(payload, Json)!, Ct),
                    _ => handler.HandleAsync(JsonSerializer.Deserialize<InvestitieCostAdaugat>(payload, Json)!, Ct),
                };
            });
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(SourceDocumentType, N' ', Reason, N': ', Details) FROM fin.PostingQueue
            WHERE SourceDocumentType IN (N'FixedAssets.AssetIntake', N'FixedAssets.ConstructionCost')
            """));
    }

    private Task<long> LastOutbox() => Query<long>("SELECT ISNULL(MAX(Id), 0) FROM core.Outbox");

    /// <summary>Soldul lui 231.INV pe proiect (debit − credit), din notele contate.</summary>
    private Task<decimal> ConstructionBalance(int projectId) => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0)
        FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS g ON g.Id = l.AccountId
        WHERE e.CompanyId = @CompanyId AND g.Code = N'231.INV' AND l.ProjectId = @Project
        """, new { Database.CompanyId, Project = projectId });

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(string sourceType, long sourceId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Type = sourceType, Id = sourceId });

    private async Task<(long Id, int Project)> Ramp(string projectCode)
    {
        var project = await Dimension("PROJECT", projectCode, "Rampă de încărcare depozit Cluj");
        var saved = await Send(new SaveConstruction(null, "Rampă de încărcare depozit Cluj", new DateOnly(2026, 10, 1), await Group("INC"), project,
            await Group("CLAD"), null, 190_000m));
        return (saved.Id, project);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task The_loading_ramp_is_settled_on_two_assets_and_a_further_settlement_is_refused()
    {
        Allow();
        var (rampId, project) = await Ramp("PRJ-RAMPA");
        var ramp = await Send(new GetConstruction(rampId));
        Assert.StartsWith("INC", ramp.Number, StringComparison.Ordinal);
        Assert.Equal(((byte)ConstructionStatus.Active, "INC-MAN"), (ramp.Status, ramp.TransactionCode));

        // Facturile de investiție: contate de factură pe 231.INV, cu proiectul; în coadă cu Kind 2.
        var invoices = new List<(long InvoiceId, long LineId)>();
        foreach (var (docNo, net) in new[] { ("CA 1207", 142_000m), ("HYD 553", 31_500m), ("CA 1215", 8_240m) })
        {
            var invoice = await Invoice(docNo, net, project);
            await PostInvoice(invoice.InvoiceId);
            invoices.Add(invoice);
        }

        Assert.Equal(181_740m, await ConstructionBalance(project));
        var queue = await Send(new GetPendingAssetIntakes(2));
        Assert.All(invoices, i => Assert.Contains(queue, q => q.LineId == i.LineId && q.Kind == 2));

        var before = await LastOutbox();
        var added = await Send(new AddInvoicesToConstruction(rampId, await Transaction("INC-FF"),
            [.. invoices.Select(i => new ConstructionInvoicePick(i.InvoiceId, i.LineId, 1m))]));
        Assert.Equal(3, added.CostIds.Count);
        Assert.False(added.BudgetExceeded);
        queue = await Send(new GetPendingAssetIntakes(2));
        Assert.All(invoices, i => Assert.DoesNotContain(queue, q => q.LineId == i.LineId));

        // Manopera proprie din noiembrie: „231.INV = 722”, cu proiectul și centrul de cost.
        // Centrul de cost al altei firme e refuzat (65121; SP-25, R115).
        var foreignCenter = await CompanyRows.DimensionAsync(Database.ConnectionString, Database.OtherCompanyId, "COST_CENTER");
        Assert.Equal(ConstructionErrorCodes.Invalid, await Error(() => Send(new AddConstructionLabor(rampId, new DateOnly(2026, 11, 30), 4_760m, foreignCenter))));
        var labor = await Send(new AddConstructionLabor(rampId, new DateOnly(2026, 11, 30), 4_760m, await Dimension("COST_CENTER", "LOG-CLJ", "Logistică Cluj"),
            "Manopera proprie noiembrie"));
        await PostEvents(before);
        Assert.Equal([("231.INV", 4_760m, 0m), ("722", 0m, 4_760m)], await Entries(FixedAssetDocumentTypes.ConstructionCost, labor.CostIds.Single()));
        Assert.Equal(186_500m, await ConstructionBalance(project));

        ramp = await Send(new GetConstruction(rampId));
        Assert.Equal(("186500.00", "0.00", "186500.00", false), (ramp.AccumulatedAmount, ramp.SettledAmount, ramp.RemainingAmount, ramp.BudgetExceeded));

        // Decontarea valorică: MF „Rampă de încărcare” (CLAD) 155.000,00 și „Nivelator hidraulic” (ECHIP) 31.500,00, cu PIF-ul pe 30.11.2026.
        var (location, employee) = await Place();
        var draft = await Send(new SettleConstruction(rampId, new DateOnly(2026, 11, 30), SettlementMethod.Value,
        [
            new ConstructionSettlementLineInput("Rampă de încărcare", 155_000m, LocationId: location, ResponsibleEmployeeId: employee),
            new ConstructionSettlementLineInput("Nivelator hidraulic", 31_500m, await Group("ECHIP"), LocationId: location, ResponsibleEmployeeId: employee),
        ], CommissionImmediately: true));

        // Ciorna rezervă tot acumulatul: o a doua decontare și stornarea unui cost sunt refuzate.
        Assert.Equal(ConstructionErrorCodes.Oversettled, await Error(() => Send(new SettleConstruction(rampId, new DateOnly(2026, 11, 30), SettlementMethod.Value,
            [new ConstructionSettlementLineInput("Rest", 1m, LocationId: location, ResponsibleEmployeeId: employee)]))));
        Assert.Equal(ConstructionErrorCodes.Oversettled, await Error(() => Send(new ReverseConstructionCost(labor.CostIds.Single(), null, "Greșeală"))));

        before = await LastOutbox();
        var intake = await Send(new GetAssetIntake(draft.Id));
        Assert.Equal(("MFI-INC", ramp.Number), (intake.TransactionCode, intake.SourceDocumentRef));
        await Send(new ValidateAssetIntake(intake.Id, intake.RowVersion));
        await PostEvents(before);
        Assert.Equal([("212", 155_000m, 0m), ("2131", 31_500m, 0m), ("231.INV", 0m, 186_500m)], await Entries(FixedAssetDocumentTypes.AssetIntake, intake.Id));
        Assert.Equal(0m, await ConstructionBalance(project));

        ramp = await Send(new GetConstruction(rampId));
        Assert.Equal(((byte)ConstructionStatus.Settled, "186500.00", "0.00"), (ramp.Status, ramp.SettledAmount, ramp.RemainingAmount));
        intake = await Send(new GetAssetIntake(intake.Id));
        Assert.All(intake.Lines, l => Assert.Equal((byte)AssetStatus.InService, l.AssetStatus));

        // O decontare suplimentară de 1,00 e refuzată (65106); investiția decontată nu mai primește costuri.
        Assert.Equal(ConstructionErrorCodes.Oversettled, await Error(() => Send(new SettleConstruction(rampId, new DateOnly(2026, 12, 1), SettlementMethod.Value,
            [new ConstructionSettlementLineInput("Rest", 1m, LocationId: location, ResponsibleEmployeeId: employee)]))));
        var costCenter = await Dimension("COST_CENTER", "LOG-CLJ", "Logistică Cluj");
        Assert.Equal(ConstructionErrorCodes.Status, await Error(() => Send(new AddConstructionLabor(rampId, new DateOnly(2026, 12, 1), 10m, costCenter))));
    }

    /// <summary>Reducerea de preț validată chiar când factura se adaugă la investiție: adăugarea o așteaptă și preia valoarea redusă (R214).</summary>
    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task Adding_an_invoice_waits_for_the_credit_note_being_validated_on_its_line_and_takes_the_reduced_value()
    {
        Allow();
        var (id, project) = await Ramp("PRJ-RABAT");
        var (invoiceId, lineId) = await Invoice("RBT 100", 10_000m, project);
        var tx = await Transaction("INC-FF");
        await RebateDuring(invoiceId, lineId, "RBT 101", 1_500m,
            () => Send(new AddInvoicesToConstruction(id, tx, [new ConstructionInvoicePick(invoiceId, lineId, 1m)])));
        Assert.Equal(8_500m, await Query<decimal>("SELECT Amount FROM fa.ConstructionCost WHERE ConstructionId = @id", new { id }));
    }

    /// <summary>Reducerea pe toata valoarea liniei de investitie (R214): nu mai e cost de preluat, deci linia iese din coada; dupa stornarea reducerii revine.</summary>
    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task A_construction_line_whose_whole_value_was_rebated_leaves_the_queue_until_the_rebate_is_reversed()
    {
        Allow();
        var (_, project) = await Ramp("PRJ-RABAT-TOT");
        var (invoiceId, lineId) = await Invoice("RBT 200", 1_000m, project);
        async Task<string?> Queued() => (await Send(new GetPendingAssetIntakes())).SingleOrDefault(q => q.LineId == lineId)?.ValueRon;
        Task<long> Rebate(string docNo, decimal price) => Query<long>(CreditNoteSql, new { invoiceId, lineId, docNo, qty = 1m, price, reason = (byte)3 });
        await Rebate("RBT 201", 400m);
        Assert.Equal("600.00", await Queued());

        var last = await Rebate("RBT 202", 600m);
        Assert.Null(await Queued());

        await Execute("UPDATE purch.SupplierInvoice SET [Status] = 4 WHERE Id = @last", new { last });
        Assert.Equal("600.00", await Queued());
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task A_partial_settlement_leaves_the_rest_in_progress_and_its_reversal_reopens_the_construction()
    {
        Allow();
        var (rampId, project) = await Ramp("PRJ-HALA");
        var (invoiceId, lineId) = await Invoice("CA 2001", 100_000m, project);
        await Send(new AddInvoicesToConstruction(rampId, await Transaction("INC-FF"), [new ConstructionInvoicePick(invoiceId, lineId, 1m)]));

        // Procentual, pe jumătate din acumulat: 60% și 40% din 50.000,00.
        var (location, employee) = await Place();
        var draft = await Send(new SettleConstruction(rampId, Day, SettlementMethod.Percent,
        [
            new ConstructionSettlementLineInput("Hală — structura", 60m, LocationId: location, ResponsibleEmployeeId: employee),
            new ConstructionSettlementLineInput("Hală — instalații", 40m, LocationId: location, ResponsibleEmployeeId: employee),
        ], 50_000m));
        var intake = await Send(new GetAssetIntake(draft.Id));
        Assert.Equal(["30000.00", "20000.00"], intake.Lines.Select(l => l.IntakeValue));
        await Send(new ValidateAssetIntake(intake.Id, intake.RowVersion));
        var hall = await Send(new GetConstruction(rampId));
        Assert.Equal(((byte)ConstructionStatus.PartiallySettled, "50000.00", "50000.00"), (hall.Status, hall.SettledAmount, hall.RemainingAmount));

        // Costul decontat parțial nu se poate storna (rămân doar 50.000,00 nedecontați din 100.000,00).
        Assert.Equal(ConstructionErrorCodes.Oversettled, await Error(() => Send(new ReverseConstructionCost(hall.Costs.Single().Id, Day, "Factura greșită"))));

        // Stornarea decontării readuce investiția activă, iar costul se poate storna: linia facturii revine în coadă.
        await Send(new ReverseAssetIntake(intake.Id, Day, "Decontare greșită", (await Send(new GetAssetIntake(intake.Id))).RowVersion));
        hall = await Send(new GetConstruction(rampId));
        Assert.Equal(((byte)ConstructionStatus.Active, "0.00"), (hall.Status, hall.SettledAmount));
        await Send(new ReverseConstructionCost(hall.Costs.Single().Id, Day, "Factura greșită"));
        hall = await Send(new GetConstruction(rampId));
        Assert.Equal(("0.00", (byte)3), (hall.AccumulatedAmount, hall.Costs.Single().Status));
        Assert.Contains(await Send(new GetPendingAssetIntakes(2)), q => q.LineId == lineId);

        // Fără costuri, investiția se anulează.
        await Send(new CancelConstruction(rampId, hall.RowVersion));
        Assert.Equal((byte)ConstructionStatus.Cancelled, (await Send(new GetConstruction(rampId))).Status);
    }

    [Fact]
    public async Task An_invoice_line_of_another_project_is_refused_and_a_refused_line_goes_to_expense()
    {
        Allow();
        var (rampId, _) = await Ramp("PRJ-DEPOZIT");
        var other = await Dimension("PROJECT", "PRJ-ALT", "Alt proiect");
        var (invoiceId, lineId) = await Invoice("CA 3001", 2_500m, other);
        await PostInvoice(invoiceId);
        var tx = await Transaction("INC-FF");
        Assert.Equal(ConstructionErrorCodes.Invalid, await Error(() => Send(new AddInvoicesToConstruction(rampId, tx,
            [new ConstructionInvoicePick(invoiceId, lineId, 1m)]))));

        // „Nu e imobilizare” pe linia de investiție: „628 = 231.INV”, cu proiectul liniei.
        await Send(new ReleasePendingAssetLine(invoiceId, lineId, "Reparație curentă, nu investiție"));
        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%ImobilizareReincadrata%' AND Payload LIKE @Line ORDER BY Id DESC",
            new { Line = $"%\"lineId\":{lineId},%" });
        await InTransaction(sp => ActivatorUtilities.CreateInstance<PostAssetReleaseEvents>(sp)
            .HandleAsync(JsonSerializer.Deserialize<ImobilizareReincadrata>(payload, Json)!, Ct));
        Assert.Equal([("231.INV", 0m, 2_500m), ("628", 2_500m, 0m)], await Entries(ImobilizareReincadrata.DocumentType, lineId));
        Assert.Equal(0m, await ConstructionBalance(other));
    }
    /// <summary>Bonul de consum validat al Stocurilor, scris direct: o linie de investiție pe fiecare proiect dat (cantitatea și costul contat pe 231.INV).</summary>
    private async Task<(int DocumentId, long[] LineIds)> StockIssue(string number, params (int Project, decimal Qty, decimal Cost)[] lines)
    {
        var document = await Query<int>("""
            INSERT INTO inv.StockDocument (CompanyId, DocumentType, Number, DocumentDate, AccountingDate, IsReversal, [Status], ValidatedAt, ValidatedBy, CreatedBy)
            VALUES (@CompanyId, 'BC', @Number, @Day, @Day, 0, 2, SYSUTCDATETIME(), 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Number = number, Day = Day.ToDateTime(TimeOnly.MinValue) });
        var ids = new List<long>();
        foreach (var (project, qty, cost) in lines)
        {
            ids.Add(await Query<long>("""
                DECLARE @Variant int = (SELECT Id FROM core.ItemVariant WHERE Code = N'MAT-BETON');
                IF @Variant IS NULL
                BEGIN
                    DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
                    SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
                    INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
                    VALUES (N'MAT-BETON', N'Beton C25/30', 3, @Set, @Uom, @Vat, 1, 1);
                    DECLARE @Item int = SCOPE_IDENTITY();
                    INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
                    INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'MAT-BETON', N'Beton C25/30', 1);
                    SET @Variant = SCOPE_IDENTITY();
                END;
                INSERT INTO inv.StockDocumentLine (DocumentId, LineNumber, ItemVariantId, ItemNameSnapshot, Qty, QtyBase, UnitCostPosted, CostAmountPosted, ProjectId,
                    ToConstruction)
                VALUES (@Document, @LineNumber, @Variant, N'Beton C25/30', @Qty, @Qty, @Cost / @Qty, @Cost, @Project, 1);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { Document = document, LineNumber = ids.Count + 1, Qty = qty, Cost = cost, Project = project }));
        }

        return (document, [.. ids]);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task A_stock_issue_on_the_construction_project_is_added_in_parts_without_a_second_posting_and_its_reversal_returns_it_to_the_queue()
    {
        Allow();
        var (rampId, project) = await Ramp("PRJ-SANTIER");
        var other = await Dimension("PROJECT", "PRJ-ALT2", "Alt proiect");
        var (voucher, lineIds) = await StockIssue("BC 8240", (project, 10m, 8_240m), (other, 1m, 100m));
        var tx = await Transaction("INC-BC");

        // Coada investiției: numai linia de pe proiectul ei, cu tot costul.
        var queue = Assert.Single(await Send(new GetConstructionStockIssues(rampId)));
        Assert.Equal((lineIds[0], "10", "8240.00"), (queue.LineId, queue.RemainingQty, queue.RemainingAmount));

        // Linia de pe alt proiect e refuzată; tranzacția facturilor (INC-FF) nu primește bonuri (pipeline-ul Nucleului).
        Assert.Equal(ConstructionErrorCodes.Invalid, await Error(() => Send(new AddStockIssuesToConstruction(rampId, tx,
            [new ConstructionStockIssuePick(voucher, lineIds[1], 1m)]))));
        var invoiceTx = await Transaction("INC-FF");
        Assert.Equal(DocumentLinkErrorCodes.SourceTypeNotAllowed, await Error(() => Send(new AddStockIssuesToConstruction(rampId, invoiceTx,
            [new ConstructionStockIssuePick(voucher, lineIds[0], 1m)]))));

        // Întâi 4 din 10 (3.296,00), apoi restul exact (4.944,00): investiția acumulează 8.240,00, fără notă (bonul a contat deja „231.INV = 3xx”).
        var before = await LastOutbox();
        var first = await Send(new AddStockIssuesToConstruction(rampId, tx, [new ConstructionStockIssuePick(voucher, lineIds[0], 4m)]));
        queue = Assert.Single(await Send(new GetConstructionStockIssues(rampId)));
        Assert.Equal(("6", "4944.00"), (queue.RemainingQty, queue.RemainingAmount));
        var rest = await Send(new AddStockIssuesToConstruction(rampId, tx, [new ConstructionStockIssuePick(voucher, lineIds[0], 6m)]));
        Assert.Empty(await Send(new GetConstructionStockIssues(rampId)));
        await PostEvents(before);
        Assert.Empty(await Entries(FixedAssetDocumentTypes.ConstructionCost, first.CostIds.Single()));
        var ramp = await Send(new GetConstruction(rampId));
        Assert.Equal("8240.00", ramp.AccumulatedAmount);
        Assert.Equal([3_296m, 4_944m], (await QueryList<decimal>("SELECT Amount FROM fa.ConstructionCost WHERE ConstructionId = @Id ORDER BY Id", new { Id = rampId })));

        // Cantitatea peste disponibil e refuzată de pipeline (50045).
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, await Error(() => Send(new AddStockIssuesToConstruction(rampId, tx,
            [new ConstructionStockIssuePick(voucher, lineIds[0], 1m)]))));

        // Stornarea costului eliberează linia: revine în coadă cu partea ei.
        await Send(new ReverseConstructionCost(rest.CostIds.Single(), null, "Material returnat în depozit"));
        queue = Assert.Single(await Send(new GetConstructionStockIssues(rampId)));
        Assert.Equal(("6", "4944.00"), (queue.RemainingQty, queue.RemainingAmount));
        Assert.Equal("3296.00", (await Send(new GetConstruction(rampId))).AccumulatedAmount);
    }
    /// <summary>Politica dobânzii (M2.5b) pe durata testului: regimul IFRS și capitalizarea în BOOK, apoi setările de la început.</summary>
    private async Task<FixedAssetSettingsDto> Policy(bool ifrs, bool inBook)
    {
        var settings = await Send(new GetFixedAssetSettings());
        await Send(new SaveFixedAssetSettings(settings with { IfrsBookEnabled = ifrs, CapitalizeBorrowingCostsInBook = inBook }));
        if (ifrs)
        {
            // Regimul IFRS pe grupe (îl adaugă administratorul; completarea automată la activare vine cu M4): ca BOOK.
            await Execute("""
                INSERT INTO fa.AssetGroupBook (AssetGroupId, BookCode, DepreciationProfileId, DefaultLifeMonths)
                SELECT b.AssetGroupId, 'IFRS', b.DepreciationProfileId, b.DefaultLifeMonths
                FROM fa.AssetGroupBook AS b JOIN fa.AssetGroup AS g ON g.Id = b.AssetGroupId
                WHERE g.CompanyId = @CompanyId AND b.BookCode = 'BOOK'
                  AND NOT EXISTS (SELECT 1 FROM fa.AssetGroupBook AS x WHERE x.AssetGroupId = b.AssetGroupId AND x.BookCode = 'IFRS');
                """, new { Database.CompanyId });
        }

        return settings;
    }

    private async Task Restore(FixedAssetSettingsDto initial)
    {
        var current = await Send(new GetFixedAssetSettings());
        await Send(new SaveFixedAssetSettings(initial with { RowVersion = current.RowVersion }));
    }

    /// <summary>Valoarea de intrare pe regim a fișelor unei intrări validate (jurnalul INTAKE).</summary>
    private Task<IReadOnlyList<(string Book, decimal Gross)>> IntakeGross(long intakeId) => QueryList<(string Book, decimal Gross)>("""
        SELECT BookCode, SUM(GrossDelta) FROM fa.AssetLedger
        WHERE DocumentType = N'FixedAssets.AssetIntake' AND DocumentId = @Id AND MovementType = 'INTAKE' AND BookCode IN ('BOOK', 'IFRS')
        GROUP BY BookCode ORDER BY BookCode
        """, new { Id = intakeId });

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task Interest_without_the_book_policy_goes_only_to_the_ifrs_value_of_the_settled_assets()
    {
        Allow();
        var initial = await Policy(ifrs: false, inBook: false);
        try
        {
            var (hallId, project) = await Ramp("PRJ-DOBANDA");
            var (invoiceId, lineId) = await Invoice("CA 4001", 100_000m, project);
            await Send(new AddInvoicesToConstruction(hallId, await Transaction("INC-FF"), [new ConstructionInvoicePick(invoiceId, lineId, 1m)]));

            // Fără politica BOOK și fără regimul IFRS, dobânda nu are unde merge.
            Assert.Equal(ConstructionErrorCodes.Invalid, await Error(() => Send(new AddConstructionInterest(hallId, Day, 3_000m))));

            await Policy(ifrs: true, inBook: false);
            var before = await LastOutbox();
            var interest = await Send(new AddConstructionInterest(hallId, Day, 3_000m, Description: "Dobânda creditului de investiții, noiembrie"));
            await PostEvents(before);
            Assert.Empty(await Entries(FixedAssetDocumentTypes.ConstructionCost, interest.CostIds.Single()));
            var hall = await Send(new GetConstruction(hallId));
            Assert.Equal(("100000.00", "3000.00", true), (hall.AccumulatedAmount, hall.IfrsOnlyAmount, hall.Costs.Single(c => c.Id == interest.CostIds.Single()).IfrsOnly));

            // Decontarea a 40% din BOOK ia 40% din dobândă (1.200,00) pe valoarea IFRS a fișei; nota rămâne „21x = 231.INV” pe 40.000,00.
            var (location, employee) = await Place();
            var first = await Send(new SettleConstruction(hallId, Day, SettlementMethod.Value,
                [new ConstructionSettlementLineInput("Hală — structura", 40_000m, LocationId: location, ResponsibleEmployeeId: employee)]));
            var intake = await Send(new GetAssetIntake(first.Id));
            before = await LastOutbox();
            await Send(new ValidateAssetIntake(intake.Id, intake.RowVersion));
            await PostEvents(before);
            Assert.Equal([("BOOK", 40_000m), ("IFRS", 41_200m)], await IntakeGross(intake.Id));
            Assert.Equal(40_000m, (await Entries(FixedAssetDocumentTypes.AssetIntake, intake.Id)).Single(e => e.Account == "231.INV").Credit);
            hall = await Send(new GetConstruction(hallId));
            Assert.Equal(("1200.00", "1800.00"), (hall.IfrsOnlySettled, hall.IfrsOnlyRemaining));

            // Dobânda decontată în parte nu se mai stornează; ultima decontare ia restul exact (1.800,00), împărțit pe fișe după valoare.
            Assert.Equal(ConstructionErrorCodes.Oversettled, await Error(() => Send(new ReverseConstructionCost(interest.CostIds.Single(), Day, "Greșeală"))));
            var last = await Send(new SettleConstruction(hallId, Day, SettlementMethod.Value,
            [
                new ConstructionSettlementLineInput("Hală — instalații", 45_000m, LocationId: location, ResponsibleEmployeeId: employee),
                new ConstructionSettlementLineInput("Hală — rampă", 15_000m, LocationId: location, ResponsibleEmployeeId: employee),
            ]));
            intake = await Send(new GetAssetIntake(last.Id));
            await Send(new ValidateAssetIntake(intake.Id, intake.RowVersion));
            Assert.Equal([("BOOK", 60_000m), ("IFRS", 61_800m)], await IntakeGross(intake.Id));
            Assert.Equal([1_350m, 450m], await QueryList<decimal>("SELECT IfrsExtraValue FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id ORDER BY LineNumber",
                new { intake.Id }));
            hall = await Send(new GetConstruction(hallId));
            Assert.Equal(((byte)ConstructionStatus.Settled, "3000.00", "0.00"), (hall.Status, hall.IfrsOnlySettled, hall.IfrsOnlyRemaining));

            // Stornarea ultimei decontări eliberează și partea ei de dobândă IFRS.
            await Send(new ReverseAssetIntake(intake.Id, Day, "Decontare greșită", (await Send(new GetAssetIntake(intake.Id))).RowVersion));
            hall = await Send(new GetConstruction(hallId));
            Assert.Equal(("1200.00", "1800.00"), (hall.IfrsOnlySettled, hall.IfrsOnlyRemaining));
        }
        finally
        {
            await Restore(initial);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task Interest_with_the_book_policy_is_posted_on_231_against_722_and_reversed()
    {
        Allow();
        var initial = await Policy(ifrs: false, inBook: true);
        try
        {
            var (hallId, project) = await Ramp("PRJ-DOBANDA-BOOK");
            Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new AddConstructionInterest(hallId, Day, 2_000m))));

            var costCenter = await Dimension("COST_CENTER", "LOG-CLJ", "Logistică Cluj");
            var before = await LastOutbox();
            var interest = await Send(new AddConstructionInterest(hallId, Day, 2_000m, costCenter));
            await PostEvents(before);
            Assert.Equal([("231.INV", 2_000m, 0m), ("722", 0m, 2_000m)], await Entries(FixedAssetDocumentTypes.ConstructionCost, interest.CostIds.Single()));
            Assert.Equal(2_000m, await ConstructionBalance(project));
            var hall = await Send(new GetConstruction(hallId));
            Assert.Equal(("2000.00", "0.00", false), (hall.AccumulatedAmount, hall.IfrsOnlyAmount, hall.Costs.Single().IfrsOnly));

            before = await LastOutbox();
            await Send(new ReverseConstructionCost(interest.CostIds.Single(), Day, "Dobândă calculată greșit"));
            await PostEvents(before);
            Assert.Equal(0m, await ConstructionBalance(project));
            Assert.Equal("0.00", (await Send(new GetConstruction(hallId))).AccumulatedAmount);
        }
        finally
        {
            await Restore(initial);
        }
    }
}
