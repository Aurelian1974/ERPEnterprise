using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>Costurile Stocurilor in testele de pret: pe varianta, in orice gestiune. Static: fiecare cerere isi face containerul ei.</summary>
public sealed class FakeStockValuation : IStockValuationQuery
{
    public static System.Collections.Concurrent.ConcurrentDictionary<int, decimal> Costs => PerTestClass.Get<System.Collections.Concurrent.ConcurrentDictionary<int, decimal>>(typeof(FakeStockValuation));

    public static int Calls
    {
        get => PerTestClass.Get<Counter>(typeof(FakeStockValuation)).Value;
        set => PerTestClass.Get<Counter>(typeof(FakeStockValuation)).Value = value;
    }

    private sealed class Counter
    {
        public int Value { get; set; }
    }

    public Task<IReadOnlyList<StockUnitCostDto>> GetUnitCostsAsync(int companyId, IReadOnlyCollection<(int WarehouseId, int ItemVariantId)> keys, DateOnly onDate,
        CancellationToken ct)
    {
        Calls++;
        return Task.FromResult<IReadOnlyList<StockUnitCostDto>>([.. keys.Where(k => Costs.ContainsKey(k.ItemVariantId))
            .Select(k => new StockUnitCostDto(k.WarehouseId, k.ItemVariantId, Costs[k.ItemVariantId]))]);
    }
}

/// <summary>
/// Discounturile si exceptiile de pret pe baza reala (02.03, V2.2): regulile de discount cu conditii, discountul regulii pe linia comenzii, plafonul
/// discountului manual cu aprobarea si reaprobarea, pretul sub cost cu motiv sau blocat si setarile de pret.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SalesDiscountIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services)
    {
        services.AddSingleton<IStockLedger, FakeStockLedger>();
        services.AddSingleton<IStockValuationQuery, FakeStockValuation>();
        services.AddSingleton<IViesClient, FakeVies>();
    }

    private async Task Ensure()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("""
            UPDATE sales.SalesSettings SET ReserveOnConfirm = 0, PromiseMode = 1, BelowCostAction = 2, BelowMarginAction = 2, MinMarginPct = 8, MaxTotalDiscountPct = 30
            WHERE CompanyId = @C; SELECT 1;
            """, new { C = Database.CompanyId });
    }

    private async Task<(int ListId, int[] Variants, int ItemId)> Catalog(params decimal[] prices)
    {
        var code = Unique("D");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("DL"), "Lista discounturilor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variants = new int[prices.Length];
        for (var i = 0; i < prices.Length; i++)
        {
            variants[i] = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
                new { ItemId = itemId, Code = $"{code}-{i}", Name = $"Ceai {code}-{i}" });
            await Send(new SavePriceListLine(null, list.Id, variants[i], null, 0m, prices[i], null, Today, null, false, null, null));
        }

        return (list.Id, variants, itemId);
    }

    private static SalesOrderLineInput Line(int variantId, decimal qty, decimal manual = 0m, decimal? unitPrice = null) =>
        new(null, QuoteLineKind.Item, variantId, null, qty, null, unitPrice, manual, null, null, null, null);

    private static SaveSalesOrder Order(int partnerId, int listId, int warehouseId, params SalesOrderLineInput[] lines) =>
        new(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partnerId, DeliveryPointId: null, SalesAgentId: null, SalesChannelId: null,
            CustomerOrderRef: Unique("PO-"), CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: null, PaymentMethodId: null,
            ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouseId, RequestedDate: null, AllowPartialDelivery: null,
            ReservationPriority: 3, AdvancePct: null, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null, Lines: lines, RowVersion: null);

    private static SaveDiscountRule Rule(string code, DiscountCalc calc, decimal? value, params DiscountTargetDto[] targets) =>
        new(null, code, "Regula " + code, DiscountKind.Automatic, DiscountLevel.Line, calc, value, false, null, null, calc == DiscountCalc.Percent ? null : "RON", false,
            null, 100, null, 31, null, null, null, null, null, null, null, Today, null, null, targets, null, null, null);

    /// <summary>Cursul euro de azi si de ieri: documentul de azi ia cursul zilei dinainte (documentele in valuta ale testelor de rotunjire).</summary>
    private async Task EuroRate(decimal rate)
    {
        await Rate(Today, rate);
        await Rate(Today.AddDays(-1), rate);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A13")]
    public async Task A_document_level_rule_is_spread_over_the_lines_and_kept_on_the_header()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Discount Document SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(3.30m, 1.85m);

        // 10 % pe document pentru client, de la 500 lei: 330 + 185 = 515 -> 51,50 repartizat 33,00 / 18,50.
        var rule = await Send(Rule(Unique("DOC-"), DiscountCalc.Percent, 10m, new DiscountTargetDto(1, partner, false))
            with { Level = DiscountLevel.Document, MinDocumentAmount = 500m });
        await Send(new SetDiscountRuleStatus(rule.Id, DiscountRuleStatus.Active, rule.RowVersion));

        var saved = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 100m), Line(c.Variants[1], 100m)));
        var order = await Send(new GetSalesOrder(saved.Id));
        Assert.Equal([2.97m, 1.665m], order.Lines.Select(l => l.UnitPrice!.Value));
        Assert.Equal(463.50m, order.Header.NetAmount);
        var pricing = await Send(new GetOrderPricing(saved.Id));
        var header = Assert.Single(pricing.Discounts, d => d.DiscountRuleId == rule.Id);
        Assert.Equal(((short?)null, DiscountLevel.Document, 51.50m), (header.LineNo, header.Level, header.Amount));
        Assert.Equal([10m, 10m], pricing.Lines.Select(l => l.RuleDiscountPct));
        Assert.Empty(pricing.Exceptions);

        // Sub prag regula nu se aplica.
        var small = await Send(new GetSalesOrder((await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 100m)))).Id));
        Assert.Equal(3.30m, small.Lines[0].UnitPrice);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    public async Task The_promotions_report_shows_the_discount_granted_on_confirmed_orders_by_rule()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Promotie SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(3.30m);
        var promo = await Send(Rule(Unique("PRM-"), DiscountCalc.Percent, 10m, new DiscountTargetDto(9, c.Variants[0], false), new DiscountTargetDto(1, partner, false))
            with { IsPromotion = true });
        await Send(new SetDiscountRuleStatus(promo.Id, DiscountRuleStatus.Active, promo.RowVersion));

        // Ciorna nu intra; comanda confirmata da 100 × 0,33 = 33 lei discount pe regula.
        await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 50m)));
        var saved = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 100m)));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        var report = await Send(new GetPromotionsReport(Today, Today));
        var row = Assert.Single(report.Rows, r => r.DiscountRuleId == promo.Id);
        Assert.Equal((1, 33m, true, 0m), (row.Documents, row.DiscountAmountRon, row.IsPromotion, row.NetAmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    [Trait("Regula", "NET-14")]
    public async Task The_promotions_report_converts_the_discount_of_a_foreign_order_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_Report_Promotions: discountul regulii, in moneda comenzii, × cursul comenzii. Comanda in euro la cursul 4,5: 1 buc cu pretul de
        // lista 4,50 lei = 1,00 EUR, regula de 5 % = 0,05 EUR discount; in lei 0,05 × 4,5 = 0,225 (cifra dinaintea lui 5 e para).
        // Modul implicit: 0,23; modul 0 (la par): 0,22 (R112). Comanda se face pe modul implicit; modul se schimba inaintea raportului.
        await Ensure();
        await EuroRate(4.5m);
        var partner = await Database.CreatePartner("Hotel Promotie Euro SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(4.50m);
        var promo = await Send(Rule(Unique("PRE-"), DiscountCalc.Percent, 5m, new DiscountTargetDto(9, c.Variants[0], false), new DiscountTargetDto(1, partner, false))
            with { IsPromotion = true });
        await Send(new SetDiscountRuleStatus(promo.Id, DiscountRuleStatus.Active, promo.RowVersion));
        var saved = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 1m)) with { CurrencyCode = "EUR" });
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        // Presupunerea calculului, citita din baza: discountul de 0,05 EUR al regulii si cursul 4,5 al comenzii.
        Assert.Equal((0.05m, 4.5m), await Query<(decimal Amount, decimal ExchangeRate)>("""
            SELECT d.Amount, o.ExchangeRate FROM sales.DocumentLineDiscount AS d JOIN sales.SalesOrder AS o ON o.Id = d.DocumentId
            WHERE d.DocumentType = 2 AND d.DocumentId = @Id AND d.DiscountRuleId = @Rule
            """, new { saved.Id, Rule = promo.Id }));

        async Task<decimal> Discount() => Assert.Single((await Send(new GetPromotionsReport(Today, Today))).Rows, r => r.DiscountRuleId == promo.Id).DiscountAmountRon;

        Assert.Equal(0.23m, await Discount());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal(0.22m, await Discount());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_approval_log_of_a_foreign_proforma_holds_the_net_value_in_lei_rounded_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_SalesApproval_Request si _Decide scriu in jurnal valoarea neta in lei a proformei: NetAmount × TotalAmountRon / TotalAmount.
        // Proforma in euro la cursul 4,5, 1 buc × 0,25 EUR: neta 0,25, TVA 21 % = 0,0525 -> 0,05, total 0,30, total in lei 0,30 × 4,5 = 1,35;
        // 0,25 × 1,35 / 0,30 = 1,125 (cifra dinaintea lui 5 e para). Modul implicit: 1,13; modul 0 (la par): 1,12 (R112).
        // Procedurile schimba starea, deci sunt doua proforme identice, amandoua pregatite (cu motiv cu tot) pe modul implicit: prima e ceruta si
        // aprobata pe modul implicit, a doua dupa schimbarea modului. Aplicatia nu trimite nicio suma: valoarea o calculeaza numai procedurile.
        await Ensure();
        await EuroRate(4.5m);
        var partner = await Database.CreatePartner("Hotel Proforma Euro SRL");
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");
        var director = await Database.CreateUser("Director", "DIRECTOR_COMERCIAL");
        // Lista proprie a clientului, in euro (lista documentului se alege dupa moneda), cu pretul scris pe proforma; costul de 10 lei al gestiunii
        // implicite a clientului pune pretul de 0,25 EUR = 1,125 lei sub cost, deci proforma cere aprobarea exceptiei de pret.
        var stock = await Catalog(4.50m);
        var euro = await Send(new SavePriceList(null, Unique("DE"), "Lista euro", PriceListKind.Sales, "EUR", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        await Send(new SavePriceListLine(null, euro.Id, stock.Variants[0], null, 0m, 0.25m, null, Today, null, false, null, null));
        await Query<int>("""
            UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L;
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, DefaultWarehouseId, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'EUR', @W, 1; SELECT 1;
            """, new { P = partner, L = euro.Id, C = Database.CompanyId, W = FakeWarehouseLookup.Add(Database.CompanyId) });
        var reason = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Kind = 6)
                INSERT INTO sales.ReasonCode (Kind, Code, Name, CreatedBy) VALUES (6, N'LICHIDARE', N'Lichidare de stoc', 1);
            SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 6 AND IsActive = 1 ORDER BY Id;
            """);
        FakeStockValuation.Costs[stock.Variants[0]] = 10m;

        async Task<long> Proforma()
        {
            var saved = await Send(new SaveProforma(null, null, Today, ProformaKind.Full, partner, null, null, null, null, "EUR", null, null, null,
                [new ProformaLineInput(stock.Variants[0], null, 1m, 0.25m, null)], null), keyAccount);
            // Presupunerea calculului, citita din baza.
            Assert.Equal((0.25m, 0.30m, 1.35m, 4.5m), await Query<(decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, decimal ExchangeRate)>(
                "SELECT NetAmount, TotalAmount, TotalAmountRon, ExchangeRate FROM sales.SalesProforma WHERE Id = @Id", new { saved.Id }));
            var px = await Send(new GetProformaPricing(saved.Id));
            await Send(new JustifyProformaPrice(saved.Id, reason, "Lot aproape de expirare", px.State.RowVersion), keyAccount);
            return saved.Id;
        }

        // Cererea (1) si aprobarea (2) din jurnal, cu valoarea neta in lei scrisa de fiecare procedura.
        async Task<IReadOnlyList<(byte Action, decimal NetAmountRon)>> Approved(long id)
        {
            var waiting = await Send(new RequestProformaPriceApproval(id), keyAccount);
            await Send(new DecideSalesApproval(SalesDocumentType.SalesProforma, id, true, null, waiting.RowVersion), director);
            return await QueryList<(byte Action, decimal NetAmountRon)>(
                "SELECT [Action], NetAmountRon FROM sales.SalesApproval WHERE DocumentType = 3 AND DocumentId = @id ORDER BY Id", new { id });
        }

        try
        {
            var (standard, even) = (await Proforma(), await Proforma());
            Assert.Equal([((byte)1, 1.13m), ((byte)2, 1.13m)], await Approved(standard));
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
            Assert.Equal([((byte)1, 1.12m), ((byte)2, 1.12m)], await Approved(even));
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita si fara costuri ramase.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
            FakeStockValuation.Costs.Clear();
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A18")]
    public async Task A_discount_rule_is_unique_without_case_and_goes_from_draft_to_active_and_suspended()
    {
        await Ensure();
        var code = Unique("DR-");
        var saved = await Send(Rule(code, DiscountCalc.Percent, 4m));
        Assert.Equal("SALES_CODE_DUPLICATE", await Error(() => Send(Rule(code.ToLowerInvariant(), DiscountCalc.Percent, 5m))));

        // Cautarea gaseste codul fara diferenta de majuscule; regula noua e ciorna.
        var found = Assert.Single(await Send(new GetDiscountRules(code.ToLowerInvariant())));
        Assert.Equal((code, DiscountRuleStatus.Draft), (found.Code, found.Status));

        // Date invalide (52109): procent peste 100 trece de validator doar prin procedura; bonus fara cantitati.
        Assert.Equal("SALES_DISCOUNT_RULE_INVALID", await Error(() => Send(Rule(Unique("DR-"), DiscountCalc.FreeGoods, null))));

        var active = await Send(new SetDiscountRuleStatus(saved.Id, DiscountRuleStatus.Active, saved.RowVersion));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", await Error(() => Send(new SetDiscountRuleStatus(saved.Id, DiscountRuleStatus.Suspended, saved.RowVersion))));
        await Send(new SetDiscountRuleStatus(saved.Id, DiscountRuleStatus.Suspended, active.RowVersion));
        var rule = await Send(new GetDiscountRule(saved.Id));
        Assert.Equal((DiscountRuleStatus.Suspended, 4m, (byte)31), (rule.Status, rule.Value, rule.DocumentTypes));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A7")]
    public async Task An_active_rule_on_the_item_sets_the_order_line_price_and_is_kept_on_the_order()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Discount SRL");
        var other = await Database.CreatePartner("Hotel Fara Discount SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(3.30m, 1.85m);

        // 12 % pe varianta 0, doar pentru primul client; 5 % in trepte de la 100 buc pe tot modelul, cu varianta 0 exclusa.
        var promo = await Send(Rule(Unique("PR-"), DiscountCalc.Percent, 12m, new DiscountTargetDto(9, c.Variants[0], false), new DiscountTargetDto(1, partner, false))
            with { IsPromotion = true });
        await Send(new SetDiscountRuleStatus(promo.Id, DiscountRuleStatus.Active, promo.RowVersion));
        var volume = await Send(Rule(Unique("VOL-"), DiscountCalc.Percent, null, new DiscountTargetDto(10, c.ItemId, false),
            new DiscountTargetDto(9, c.Variants[0], true)) with { TierBasis = 1, Tiers = [new DiscountTier(100m, 5m)] });
        await Send(new SetDiscountRuleStatus(volume.Id, DiscountRuleStatus.Active, volume.RowVersion));

        var saved = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 288m), Line(c.Variants[1], 100m), Line(c.Variants[1], 99m)));
        var order = await Send(new GetSalesOrder(saved.Id));

        // 3,30 × 0,88 = 2,904; 1,85 × 0,95 = 1,7575 (precizia de pret a firmei de test are 4 zecimale); sub prag ramane 1,85.
        Assert.Equal([2.904m, 1.7575m, 1.85m], order.Lines.Select(l => l.UnitPrice!.Value));
        Assert.Equal(836.35m + 175.75m + 183.15m, order.Header.NetAmount);
        var pricing = await Send(new GetOrderPricing(saved.Id));
        Assert.Equal([((short?)1, promo.Id, 12m, true), (2, volume.Id, 5m, false)], pricing.Discounts.Select(d => (d.LineNo, d.DiscountRuleId!.Value, d.Pct, d.IsPromotion)));
        Assert.Equal([12m, 5m, 0m], pricing.Lines.Select(l => l.RuleDiscountPct));
        Assert.Empty(pricing.Exceptions);
        Assert.Null(pricing.State.PriceApprovalLevel);

        // Alt client nu primeste promotia; regula suspendata nu se mai aplica la o comanda noua, iar comanda veche isi tine pretul.
        var plain = await Send(new GetSalesOrder((await Send(Order(other, c.ListId, warehouse, Line(c.Variants[0], 288m)))).Id));
        Assert.Equal(3.30m, plain.Lines[0].UnitPrice);
        var active = await Send(new GetDiscountRule(promo.Id));
        await Send(new SetDiscountRuleStatus(promo.Id, DiscountRuleStatus.Suspended, active.RowVersion));
        var later = await Send(new GetSalesOrder((await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 288m)))).Id));
        Assert.Equal(3.30m, later.Lines[0].UnitPrice);
        Assert.Equal(2.904m, (await Send(new GetSalesOrder(saved.Id))).Lines[0].UnitPrice);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A10")]
    public async Task A_manual_discount_over_the_cap_waits_for_approval_and_only_a_bigger_one_asks_again()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Plafon SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(100m);
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");

        // In plafonul de 7 % al key account-ului, comanda se confirma direct.
        var within = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 10m, manual: 7m)), keyAccount);
        Assert.Equal(SalesOrderStatus.Confirmed, (await Send(new ConfirmSalesOrder(within.Id, within.RowVersion), keyAccount)).Status);

        // 9 % depaseste plafonul: exceptia 1 cere nivelul 1 (seful de vanzari, pana la 15 %), iar confirmarea trimite comanda la aprobare.
        var saved = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 10m, manual: 9m)), keyAccount);
        var pricing = await Send(new GetOrderPricing(saved.Id));
        var exception = Assert.Single(pricing.Exceptions);
        Assert.Equal((PriceExceptionKind.ManualDiscountCap, 9m, 7m, (byte)1), (exception.Kind, exception.Value, exception.Limit, exception.RequiredLevel));
        Assert.Equal((byte?)1, pricing.State.PriceApprovalLevel);
        var pending = await Send(new ConfirmSalesOrder(saved.Id, pricing.State.RowVersion), keyAccount);
        Assert.Equal((SalesOrderStatus.PendingApproval, (string?)null), (pending.Status, pending.Number));

        // Autorul nu-si aproba exceptia (52116); seful de vanzari aproba si comanda se confirma.
        Assert.Equal("SALES_APPROVAL_SELF",
            await Error(() => Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, null, pending.RowVersion), keyAccount)));
        var decided = await Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, "Client nou", pending.RowVersion), Database.ChiefUserId);
        Assert.Equal((byte)SalesOrderStatus.Confirmed, decided.Status);
        var approved = await Send(new GetOrderPricing(saved.Id));
        Assert.Equal(((byte?)null, (decimal?)9m), (approved.State.PriceApprovalLevel, approved.State.ApprovedManualPct));
        // Si tipul documentului: oferta, comanda si proforma au numerotari separate, deci acelasi Id apare la alt tip, dupa ordinea testelor.
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ExceptiePretAprobata%' AND JSON_VALUE(Payload, '$.documentId') = @Id
                AND JSON_VALUE(Payload, '$.documentType') IN (N'2', N'SalesOrder')
            """, new { Id = saved.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));

        // Revizia cu 12 % cere din nou aprobare (comanda ramane confirmata, oprita); dupa aprobare, scaderea la 10 % nu mai cere.
        async Task<SalesOrderConfirmation> Revise(decimal manual)
        {
            var current = await Send(new GetSalesOrder(saved.Id));
            return await Send(new ReviseSalesOrder(saved.Id, "Negociere", Order(partner, c.ListId, warehouse, Line(c.Variants[0], 10m, manual) with { LineNo = 1 })
                with { RowVersion = current.Header.RowVersion, CustomerOrderRef = current.Header.CustomerOrderRef }), keyAccount);
        }

        await Revise(12m);
        var held = await Send(new GetSalesOrder(saved.Id));
        Assert.Equal((SalesOrderStatus.Confirmed, true, 88m), (held.Header.Status, held.Header.ApprovalHold, held.Lines[0].UnitPrice!.Value));
        await Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, null, held.Header.RowVersion), Database.ChiefUserId);
        Assert.False((await Send(new GetSalesOrder(saved.Id))).Header.ApprovalHold);

        await Revise(10m);
        var lower = await Send(new GetSalesOrder(saved.Id));
        Assert.Equal((false, 90m), (lower.Header.ApprovalHold, lower.Lines[0].UnitPrice!.Value));
        Assert.Equal((decimal?)12m, (await Send(new GetOrderPricing(saved.Id))).State.ApprovedManualPct);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A11")]
    public async Task A_price_below_cost_needs_a_reason_and_an_approval_or_is_refused()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Sub Cost SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(1.85m);
        FakeStockValuation.Costs[c.Variants[0]] = 1.21m;
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");
        var director = await Database.CreateUser("Director", "DIRECTOR_COMERCIAL");
        var reason = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Kind = 6)
                INSERT INTO sales.ReasonCode (Kind, Code, Name, CreatedBy) VALUES (6, N'LICHIDARE', N'Lichidare de stoc', 1);
            SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 6 AND IsActive = 1 ORDER BY Id;
            """);

        // Pretul 1,00 sub costul 1,21 (din IStockValuationQuery): exceptia 4; fara motiv nu pleaca la aprobare (52114).
        FakeStockValuation.Calls = 0;
        var saved = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 100m, unitPrice: 1.00m)), keyAccount);
        Assert.True(FakeStockValuation.Calls > 0);
        var pricing = await Send(new GetOrderPricing(saved.Id));
        Assert.Contains(pricing.Exceptions, e => e.Kind == PriceExceptionKind.BelowCost && e.Value == 1.00m && e.Limit == 1.21m);
        Assert.Equal((1.21m, true), (pricing.Lines[0].UnitCostRon!.Value, pricing.State.PxBelowCost));
        Assert.Equal("SALES_PRICE_BELOW_COST", await Error(() => Send(new ConfirmSalesOrder(saved.Id, pricing.State.RowVersion), keyAccount)));
        Assert.Equal("SALES_REASON_REQUIRED", await Error(() => Send(new JustifyOrderPrice(saved.Id, -1, null, pricing.State.RowVersion), keyAccount)));

        // Cu motiv de tip 6, comanda asteapta aprobarea nivelului care permite vanzarea sub cost.
        var justified = await Send(new JustifyOrderPrice(saved.Id, reason, "Lot aproape de expirare", pricing.State.RowVersion), keyAccount);
        var pending = await Send(new ConfirmSalesOrder(saved.Id, justified.RowVersion), keyAccount);
        Assert.Equal(SalesOrderStatus.PendingApproval, pending.Status);
        var decided = await Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, null, pending.RowVersion), director);
        Assert.Equal((byte)SalesOrderStatus.Confirmed, decided.Status);
        Assert.True((await Send(new GetOrderPricing(saved.Id))).State.ApprovedBelowCost);

        // Fara dreptul Sales.Price.ViewCost, costul si marja nu se vad.
        Permissions.Remove(SalesPermissions.PriceViewCost);
        var hidden = await Send(new GetOrderPricing(saved.Id), keyAccount);
        Assert.Equal((false, (decimal?)null, (decimal?)null), (hidden.CanViewCost, hidden.Lines[0].UnitCostRon, hidden.Lines[0].MarginPct));
        Permissions.Add(SalesPermissions.PriceViewCost);

        // Cu blocare (BelowCostAction = 3) confirmarea e refuzata, cu sau fara motiv.
        var settings = await Send(new GetPriceSettings());
        await Send(new SavePriceSettings(settings.PriceDateBasis, settings.LineDiscountCombination, settings.PromotionsExclusive, settings.DefaultDiscountPresentation,
            settings.MaxTotalDiscountPct, settings.MinMarginPct, settings.BelowMarginAction, 3, settings.RequireOverrideReason, settings.RebateAccrualEnabled,
            settings.RowVersion));
        var blocked = await Send(Order(partner, c.ListId, warehouse, Line(c.Variants[0], 100m, unitPrice: 1.00m)), keyAccount);
        var state = await Send(new GetOrderPricing(blocked.Id));
        Assert.Equal((byte?)4, state.State.PriceBlockKind);
        var withReason = await Send(new JustifyOrderPrice(blocked.Id, reason, null, state.State.RowVersion), keyAccount);
        Assert.Equal("SALES_PRICE_BELOW_COST", await Error(() => Send(new ConfirmSalesOrder(blocked.Id, withReason.RowVersion), keyAccount)));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", await Error(() => Send(new SavePriceSettings(1, 1, true, 2, 30m, 8m, 2, 2, false, true, settings.RowVersion))));
        FakeStockValuation.Costs.Clear();
    }
    private static SaveQuote Quote(int partnerId, int listId, int warehouseId, params QuoteLineInput[] lines) =>
        new(null, null, QuoteKind.Standard, Today, partnerId, null, null, null, null, null, Unique("RFQ-"), Today, RfqSource.Email, "RON", listId, null, null, null,
            null, null, warehouseId, null, null, false, null, null, null, lines, null);

    private static QuoteLineInput QuoteLine(int variantId, decimal qty, decimal manual = 0m, decimal? unitPrice = null) =>
        new(null, QuoteLineKind.Item, variantId, null, qty, null, null, true, false, unitPrice, manual, null, null);

    [Fact]
    [Trait("Criteriu", "02.03-V2-A10")]
    public async Task A_quote_keeps_the_rule_discount_and_its_price_exceptions_wait_for_approval_before_sending()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Oferta Discount SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(100m, 1.85m);
        FakeStockValuation.Costs[c.Variants[1]] = 1.21m;
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");
        var director = await Database.CreateUser("Director", "DIRECTOR_COMERCIAL");
        var reason = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Kind = 6)
                INSERT INTO sales.ReasonCode (Kind, Code, Name, CreatedBy) VALUES (6, N'LICHIDARE', N'Lichidare de stoc', 1);
            SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 6 AND IsActive = 1 ORDER BY Id;
            """);
        var rule = await Send(Rule(Unique("QR-"), DiscountCalc.Percent, 3m, new DiscountTargetDto(9, c.Variants[0], false), new DiscountTargetDto(1, partner, false)));
        await Send(new SetDiscountRuleStatus(rule.Id, DiscountRuleStatus.Active, rule.RowVersion));

        // Regula de 3 % se pastreaza pe oferta; 9 % manual peste plafonul de 7 % al key account-ului cere nivelul 1 (V2 3.9).
        var saved = await Send(Quote(partner, c.ListId, warehouse, QuoteLine(c.Variants[0], 10m, manual: 9m)), keyAccount);
        var pricing = await Send(new GetQuotePricing(saved.Id));
        Assert.Equal([(rule.Id, 3m)], pricing.Discounts.Where(d => d.DiscountRuleId is not null).Select(d => (d.DiscountRuleId!.Value, d.Pct)));
        Assert.Contains(pricing.Discounts, d => d.DiscountRuleId is null && d.Pct == 9m);
        Assert.Equal(3m, pricing.Lines[0].RuleDiscountPct);
        var exception = Assert.Single(pricing.Exceptions);
        Assert.Equal((PriceExceptionKind.ManualDiscountCap, 9m, (byte)1), (exception.Kind, exception.Value, exception.RequiredLevel));
        Assert.Equal((byte?)1, pricing.State.PriceApprovalLevel);

        // Trimiterea asteapta aprobarea; autorul nu si-o aproba, seful de vanzari o aproba si pragul aprobat ramane pe oferta.
        var pending = await Send(new SubmitQuote(saved.Id, pricing.State.RowVersion), keyAccount);
        Assert.Equal(QuoteStatus.PendingApproval, pending.Status);
        Assert.Equal("SALES_APPROVAL_SELF",
            await Error(() => Send(new DecideSalesApproval(SalesDocumentType.SalesQuote, saved.Id, true, null, pending.RowVersion), keyAccount)));
        var decided = await Send(new DecideSalesApproval(SalesDocumentType.SalesQuote, saved.Id, true, "Client strategic", pending.RowVersion), Database.ChiefUserId);
        Assert.Equal((byte)QuoteStatus.Approved, decided.Status);
        var approved = await Send(new GetQuotePricing(saved.Id));
        Assert.Equal(((byte?)null, (decimal?)9m), (approved.State.PriceApprovalLevel, approved.State.ApprovedManualPct));
        // Si tipul documentului: oferta, comanda si proforma au numerotari separate, deci acelasi Id apare la alt tip, dupa ordinea testelor.
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ExceptiePretAprobata%' AND JSON_VALUE(Payload, '$.documentId') = @Id
                AND JSON_VALUE(Payload, '$.documentType') IN (N'1', N'SalesQuote')
            """, new { Id = saved.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));

        // Pretul sub cost pe oferta: fara motiv nu se trimite (52114); cu motiv asteapta directorul.
        var below = await Send(Quote(partner, c.ListId, warehouse, QuoteLine(c.Variants[1], 100m, unitPrice: 1.00m)), keyAccount);
        var px = await Send(new GetQuotePricing(below.Id));
        Assert.Contains(px.Exceptions, e => e.Kind == PriceExceptionKind.BelowCost && e.Limit == 1.21m);
        Assert.Equal("SALES_PRICE_BELOW_COST", await Error(() => Send(new SubmitQuote(below.Id, px.State.RowVersion), keyAccount)));
        var justified = await Send(new JustifyQuotePrice(below.Id, reason, "Lot aproape de expirare", px.State.RowVersion), keyAccount);
        var waiting = await Send(new SubmitQuote(below.Id, justified.RowVersion), keyAccount);
        Assert.Equal(QuoteStatus.PendingApproval, waiting.Status);
        await Send(new DecideSalesApproval(SalesDocumentType.SalesQuote, below.Id, true, null, waiting.RowVersion), director);
        Assert.True((await Send(new GetQuotePricing(below.Id))).State.ApprovedBelowCost);
        FakeStockValuation.Costs.Clear();
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A10")]
    public async Task A_manual_invoice_and_a_written_proforma_with_price_exceptions_wait_for_approval_before_validation_and_issue()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Factura Manuala SRL");
        var c = await Catalog(100m);
        // Lista catalogului e lista clientului (FV-MAN si PF-MAN nu aleg lista); articolul facturii fara sursa nu e stocabil.
        await Query<int>("UPDATE core.Item SET IsStockable = 0 WHERE Id = @Id; UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L; SELECT 1;",
            new { Id = c.ItemId, P = partner, L = c.ListId });
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");
        var director = await Database.CreateUser("Director", "DIRECTOR_COMERCIAL");
        var reason = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Kind = 6)
                INSERT INTO sales.ReasonCode (Kind, Code, Name, CreatedBy) VALUES (6, N'LICHIDARE', N'Lichidare de stoc', 1);
            SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 6 AND IsActive = 1 ORDER BY Id;
            """);

        // FV-MAN: discountul manual de 9 % peste plafonul de 7 % al key account-ului; factura nu se valideaza (52115) pana la aprobare.
        var draft = await Send(new SaveInvoice(null, null, Today, partner, "RON", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, c.Variants[0], null, null, 10m, null, 9m, null, null, null)], null, null), keyAccount);
        var pricing = await Send(new GetInvoicePricing(draft.Id));
        var exception = Assert.Single(pricing.Exceptions);
        Assert.Equal((PriceExceptionKind.ManualDiscountCap, 9m, (byte)1), (exception.Kind, exception.Value, exception.RequiredLevel));
        Assert.Equal("SALES_PRICE_APPROVAL_PENDING", await Error(() => Send(new ValidateInvoice(draft.Id, pricing.State.RowVersion), keyAccount)));

        // Fara cerere nu se decide; cererea lasa factura in ciorna; autorul nu-si aproba, seful de vanzari aproba si factura se valideaza.
        Assert.Equal("SALES_DOCUMENT_LOCKED", await Error(() => Send(new DecideSalesApproval(SalesDocumentType.SalesInvoice, draft.Id, true, null,
            pricing.State.RowVersion), Database.ChiefUserId)));
        var requested = await Send(new RequestInvoicePriceApproval(draft.Id), keyAccount);
        Assert.Equal("SALES_APPROVAL_SELF", await Error(() => Send(new DecideSalesApproval(SalesDocumentType.SalesInvoice, draft.Id, true, null,
            requested.RowVersion), keyAccount)));
        var decided = await Send(new DecideSalesApproval(SalesDocumentType.SalesInvoice, draft.Id, true, "Client nou", requested.RowVersion), Database.ChiefUserId);
        Assert.Equal((byte)SalesInvoiceStatus.Draft, decided.Status);
        var approved = await Send(new GetInvoicePricing(draft.Id));
        Assert.Equal(((byte?)null, (decimal?)9m), (approved.State.PriceApprovalLevel, approved.State.ApprovedManualPct));
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(draft.Id, approved.State.RowVersion), keyAccount)).Status);

        // Proforma are un articol stocabil, pe lista lui (lista clientului de acum); costul e al gestiunii implicite a clientului.
        var stock = await Catalog(1.85m);
        FakeStockValuation.Costs[stock.Variants[0]] = 1.21m;
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        await Query<int>("""
            UPDATE sales.PriceList SET PartnerId = NULL WHERE Id = @Old; UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L;
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, DefaultWarehouseId, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'RON', @W, 1; SELECT 1;
            """, new { Old = c.ListId, P = partner, L = stock.ListId, C = Database.CompanyId, W = warehouse });

        // PF-MAN cu pretul scris 1,00 sub costul 1,21: nu se emite; cererea fara motiv e refuzata (52114); cu motiv, directorul aproba si proforma se emite.
        var proforma = await Send(new SaveProforma(null, null, Today, ProformaKind.Full, partner, null, null, null, null, "RON", null, null, null,
            [new ProformaLineInput(stock.Variants[0], null, 100m, 1.00m, null)], null), keyAccount);
        var px = await Send(new GetProformaPricing(proforma.Id));
        Assert.Contains(px.Exceptions, e => e.Kind == PriceExceptionKind.BelowCost && e.Limit == 1.21m);
        Assert.Equal("SALES_PRICE_APPROVAL_PENDING", await Error(() => Send(new IssueProforma(proforma.Id, px.State.RowVersion), keyAccount)));
        Assert.Equal("SALES_PRICE_BELOW_COST", await Error(() => Send(new RequestProformaPriceApproval(proforma.Id), keyAccount)));
        await Send(new JustifyProformaPrice(proforma.Id, reason, "Lot aproape de expirare", px.State.RowVersion), keyAccount);
        var waiting = await Send(new RequestProformaPriceApproval(proforma.Id), keyAccount);
        await Send(new DecideSalesApproval(SalesDocumentType.SalesProforma, proforma.Id, true, null, waiting.RowVersion), director);
        var issued = await Send(new IssueProforma(proforma.Id, (await Send(new GetProformaPricing(proforma.Id))).State.RowVersion), keyAccount);
        Assert.Equal(ProformaStatus.Issued, issued.Status);
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ExceptiePretAprobata%' AND JSON_VALUE(Payload, '$.documentId') = @Id
                AND JSON_VALUE(Payload, '$.documentType') IN (N'3', N'SalesProforma')
            """, new { Id = proforma.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
        FakeStockValuation.Costs.Clear();
    }

    [Fact]
    [Trait("Criteriu", "02.03-V7-10")]
    [Trait("Regula", "NET-14")]
    public async Task The_promotions_report_converts_the_discount_of_a_foreign_invoice_without_source_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_Report_Promotions, ramura facturilor fara sursa (DocumentType = 6): discountul regulii, in moneda facturii, × cursul facturii.
        // Factura FV-MAN in euro la cursul 4,5: 1 buc cu pretul de lista 1,00 EUR, regula de 5 % = 0,05 EUR discount; in lei 0,05 × 4,5 = 0,225
        // (cifra dinaintea lui 5 e para). Modul implicit: 0,23; modul 0 (la par): 0,22 (R112). Expresia trimisa functiei e
        // decimal(19,2) × decimal(18,8) = decimal(38,10), deci 0,225 ajunge intreg la @Value decimal(28,10).
        // Factura se face si se valideaza pe modul implicit; modul se schimba inaintea raportului, care numai citeste (un singur document).
        await Ensure();
        await EuroRate(4.5m);
        var partner = await Database.CreatePartner("Hotel Promotie Factura Euro SRL");
        var c = await Catalog(4.50m);
        // Articolul facturii fara sursa nu e stocabil; lista in euro e lista clientului (FV-MAN nu alege lista).
        var euro = await Send(new SavePriceList(null, Unique("FE"), "Lista euro facturi", PriceListKind.Sales, "EUR", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        await Send(new SavePriceListLine(null, euro.Id, c.Variants[0], null, 0m, 1.00m, null, Today, null, false, null, null));
        await Query<int>("UPDATE core.Item SET IsStockable = 0 WHERE Id = @Id; UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L; SELECT 1;",
            new { Id = c.ItemId, P = partner, L = euro.Id });
        var promo = await Send(Rule(Unique("PRF-"), DiscountCalc.Percent, 5m, new DiscountTargetDto(9, c.Variants[0], false), new DiscountTargetDto(1, partner, false))
            with { IsPromotion = true });
        await Send(new SetDiscountRuleStatus(promo.Id, DiscountRuleStatus.Active, promo.RowVersion));

        var draft = await Send(new SaveInvoice(null, null, Today, partner, "EUR", null, null, null, null, null, null, null, null, null,
            [new SalesInvoiceLineInput(null, c.Variants[0], null, null, 1m, null, null, null, null, null)], null, null));
        var fresh = await Send(new GetInvoice(draft.Id));
        Assert.Equal(SalesInvoiceStatus.Validated, (await Send(new ValidateInvoice(fresh.Header.Id, fresh.Header.RowVersion))).Status);
        // Presupunerea calculului, citita din baza: discountul de 0,05 EUR al regulii pe factura (tipul 6) si cursul 4,5 al facturii.
        Assert.Equal((0.05m, 4.5m), await Query<(decimal Amount, decimal ExchangeRate)>("""
            SELECT d.Amount, i.ExchangeRate FROM sales.DocumentLineDiscount AS d JOIN sales.SalesInvoice AS i ON i.Id = d.DocumentId
            WHERE d.DocumentType = 6 AND d.DocumentId = @Id AND d.DiscountRuleId = @Rule
            """, new { draft.Id, Rule = promo.Id }));

        async Task<(int Documents, decimal DiscountAmountRon)> Discount()
        {
            var row = Assert.Single((await Send(new GetPromotionsReport(Today, Today))).Rows, r => r.DiscountRuleId == promo.Id);
            return (row.Documents, row.DiscountAmountRon);
        }

        Assert.Equal((1, 0.23m), await Discount());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((1, 0.22m), await Discount());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A14")]
    [Trait("Regula", "NET-14")]
    public async Task The_backlog_forecast_converts_the_unpaid_rest_of_a_foreign_proforma_with_the_rounding_mode_of_the_company()
    {
        // sales.usp_SalesBacklog_Forecast, ramura proformelor: (TotalAmount − PaidAmount) × cursul proformei. Proforma in euro la cursul 4,5,
        // 1 buc × 0,25 EUR: neta 0,25, TVA 0,05, total 0,30; incasati 0,25 EUR, raman 0,05 EUR; in lei 0,05 × 4,5 = 0,225 (cifra dinaintea lui 5
        // e para). Modul implicit: 0,23; modul 0 (la par): 0,22 (R112). Restul in moneda proformei (0,05) nu se rotunjeste. Expresia trimisa
        // functiei e decimal(19,4) × decimal(18,8) = decimal(38,12), deci 0,225 ajunge intreg la @Value decimal(28,10).
        // Proforma se emite si se incaseaza pe modul implicit; modul se schimba inaintea prognozei, care numai citeste (un singur document).
        // Testul e langa celelalte teste cu documente in euro (cursul si lista clientului), nu langa testul prognozei.
        await Ensure();
        await EuroRate(4.5m);
        var partner = await Database.CreatePartner("Hotel Prognoza Proforma Euro SRL");
        var stock = await Catalog(4.50m);
        var euro = await Send(new SavePriceList(null, Unique("PE"), "Lista euro proforme", PriceListKind.Sales, "EUR", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        await Send(new SavePriceListLine(null, euro.Id, stock.Variants[0], null, 0m, 0.25m, null, Today, null, false, null, null));
        await Query<int>("""
            UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L;
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, DefaultWarehouseId, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'EUR', @W, 1; SELECT 1;
            """, new { P = partner, L = euro.Id, C = Database.CompanyId, W = FakeWarehouseLookup.Add(Database.CompanyId) });

        var saved = await Send(new SaveProforma(null, null, Today, ProformaKind.Full, partner, null, null, null, null, "EUR", null, null, null,
            [new ProformaLineInput(stock.Variants[0], null, 1m, 0.25m, null)], null));
        var issued = await Send(new IssueProforma(saved.Id, (await Send(new GetProformaPricing(saved.Id))).State.RowVersion));
        // Incasarea in euro cu numarul proformei in detalii (consumatorul IncasareInregistrata) leaga 0,25 EUR; proforma ramane emisa.
        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Proformas.LinkProformaOnReceipt>(services)
            .HandleAsync(new Erp.Finance.Contracts.Treasury.IncasareInregistrata(1, (Erp.Finance.Contracts.Treasury.TreasuryAccountKind)2, "Finance.BankReceipt", 9101,
                "EXT 9101", Today, partner, null, "EUR", 4.5m, 0.25m, 1.13m,
                [new Erp.Finance.Contracts.Treasury.TreasuryMovementLine(1, "INC_CLIENT", 0.25m, 1.13m, $"Avans {issued.Number}", null)])
            { CompanyId = Database.CompanyId }, Ct));
        // Presupunerea calculului, citita din baza.
        Assert.Equal((0.30m, 0.25m, 4.5m, (byte)ProformaStatus.Issued), await Query<(decimal TotalAmount, decimal PaidAmount, decimal ExchangeRate, byte Status)>(
            "SELECT TotalAmount, PaidAmount, ExchangeRate, [Status] FROM sales.SalesProforma WHERE Id = @Id", new { saved.Id }));

        async Task<(decimal AmountWithVat, decimal AmountWithVatRon)> Read()
        {
            (decimal, decimal) amounts = default;
            await InTransaction(async services =>
            {
                var rows = await services.GetRequiredService<ISalesBacklogForecast>().GetOpenAsync(Database.CompanyId, Today, Today.AddDays(400), Ct);
                var row = Assert.Single(rows, r => r.DocumentType == SalesDocumentType.SalesProforma && r.DocumentId == saved.Id);
                amounts = (row.AmountWithVat, row.AmountWithVatRon);
            });
            return amounts;
        }

        Assert.Equal((0.05m, 0.23m), await Read());
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((0.05m, 0.22m), await Read());
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_net_value_in_lei_of_a_foreign_proforma_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // sales.usp_SalesApproval_Request si _Decide (R112, G98): valoarea neta in lei a proformei, NetAmount × TotalAmountRon / TotalAmount.
        // Proforma in euro la cursul 4,9755, 1 buc × 211,79 EUR: neta 211,79, TVA 21 % = 44,4759 -> 44,48, total 256,27, total in lei
        // 256,27 × 4,9755 = 1.275,0714 -> 1.275,07; 211,79 × 1.275,07 / 256,27 = 270.047,0753 / 256,27 = 1.053,76000039 lei.
        // Expresia veche, decimal(19,4) × decimal(19,4) / decimal(19,4) = decimal(38,6), o taia la 1.053,760000; cea noua,
        // ISNULL(TRY_CAST(NetAmount AS decimal(16,4)) * TRY_CAST(TotalAmountRon AS decimal(15,4)) / TotalAmount, ...) = decimal(38,10), o trimite
        // intreaga la @Value decimal(28,10). Modul 1: 1.053,76; modul 4 (in sus, rest sub jumatate de ban): 1.053,77.
        // Procedurile schimba starea, deci sunt doua proforme identice, amandoua pregatite pe modul implicit: prima e ceruta si aprobata pe modul
        // implicit, a doua dupa schimbarea modului. Aplicatia nu trimite nicio suma: valoarea o calculeaza numai procedurile.
        await Ensure();
        await EuroRate(4.9755m);
        var partner = await Database.CreatePartner("Hotel Proforma Zecimale SRL");
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");
        var director = await Database.CreateUser("Director", "DIRECTOR_COMERCIAL");
        // Lista proprie a clientului, in euro; costul de 5.000 lei pune pretul de 211,79 EUR = 1.053,76 lei sub cost, deci proforma cere aprobare.
        var stock = await Catalog(4.50m);
        var euro = await Send(new SavePriceList(null, Unique("DZ"), "Lista euro", PriceListKind.Sales, "EUR", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        await Send(new SavePriceListLine(null, euro.Id, stock.Variants[0], null, 0m, 211.79m, null, Today, null, false, null, null));
        await Query<int>("""
            UPDATE sales.PriceList SET PartnerId = @P WHERE Id = @L;
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, CurrencyCode, DefaultWarehouseId, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), 'EUR', @W, 1; SELECT 1;
            """, new { P = partner, L = euro.Id, C = Database.CompanyId, W = FakeWarehouseLookup.Add(Database.CompanyId) });
        var reason = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Kind = 6)
                INSERT INTO sales.ReasonCode (Kind, Code, Name, CreatedBy) VALUES (6, N'LICHIDARE', N'Lichidare de stoc', 1);
            SELECT TOP (1) Id FROM sales.ReasonCode WHERE Kind = 6 AND IsActive = 1 ORDER BY Id;
            """);
        FakeStockValuation.Costs[stock.Variants[0]] = 5_000m;

        async Task<long> Proforma()
        {
            var saved = await Send(new SaveProforma(null, null, Today, ProformaKind.Full, partner, null, null, null, null, "EUR", null, null, null,
                [new ProformaLineInput(stock.Variants[0], null, 1m, 211.79m, null)], null), keyAccount);
            // Presupunerea calculului, citita din baza.
            Assert.Equal((211.79m, 256.27m, 1_275.07m, 4.9755m), await Query<(decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, decimal ExchangeRate)>(
                "SELECT NetAmount, TotalAmount, TotalAmountRon, ExchangeRate FROM sales.SalesProforma WHERE Id = @Id", new { saved.Id }));
            var px = await Send(new GetProformaPricing(saved.Id));
            await Send(new JustifyProformaPrice(saved.Id, reason, "Lot aproape de expirare", px.State.RowVersion), keyAccount);
            return saved.Id;
        }

        // Cererea (1) si aprobarea (2) din jurnal, cu valoarea neta in lei scrisa de fiecare procedura.
        async Task<IReadOnlyList<(byte Action, decimal NetAmountRon)>> Approved(long id)
        {
            var waiting = await Send(new RequestProformaPriceApproval(id), keyAccount);
            await Send(new DecideSalesApproval(SalesDocumentType.SalesProforma, id, true, null, waiting.RowVersion), director);
            return await QueryList<(byte Action, decimal NetAmountRon)>(
                "SELECT [Action], NetAmountRon FROM sales.SalesApproval WHERE DocumentType = 3 AND DocumentId = @id ORDER BY Id", new { id });
        }

        try
        {
            var (standard, up) = (await Proforma(), await Proforma());
            Assert.Equal([((byte)1, 1_053.76m), ((byte)2, 1_053.76m)], await Approved(standard));
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
            Assert.Equal([((byte)1, 1_053.77m), ((byte)2, 1_053.77m)], await Approved(up));
        }
        finally
        {
            // Celelalte teste ale clasei lucreaza pe politica implicita si fara costuri ramase.
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
            FakeStockValuation.Costs.Clear();
        }
    }
}
