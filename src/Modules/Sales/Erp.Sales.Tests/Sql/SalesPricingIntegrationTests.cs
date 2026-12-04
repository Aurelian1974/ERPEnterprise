using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>Listele de preturi, liniile cu istoric, cautarea pretului si modificarile de pret pe baza reala (02.03, V2.1).</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SalesPricingIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private Task<int> RuleId(string code) => Query<int>("SELECT Id FROM sales.PriceRoundingRule WHERE CodeKey = @Code", new { Code = code });

    /// <summary>Un model cu UM de baza bucata si baxul de 12, cu variantele cerute.</summary>
    private async Task<(int ItemId, int BoxUom, int[] Variants)> NewItem(int variants = 1)
    {
        var code = Unique("A");
        var item = await Query<(int ItemId, int Box)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            DECLARE @Box int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE Id <> @Base AND IsActive = 1 ORDER BY Id);
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1), (@ItemId, @Box, 12);
            SELECT @ItemId AS ItemId, @Box AS Box;
            """, new { Code = code });
        var ids = new int[variants];
        for (var i = 0; i < variants; i++)
        {
            ids[i] = await Query<int>("""
                INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new { item.ItemId, Code = $"{code}-{i}" });
        }

        return (item.ItemId, item.Box, ids);
    }

    private Task<SalesSaved> NewList(string prefix, int? parentId = null, decimal adjust = 0m, int? roundingRuleId = null, bool requiresApproval = false,
        int? partnerId = null, string currency = "RON", PriceListKind kind = PriceListKind.Sales, bool includesVat = false) =>
        Send(new SavePriceList(null, Unique(prefix), $"Lista {prefix}", kind, currency, includesVat, parentId, adjust, roundingRuleId, null, requiresApproval,
            Today, null, partnerId, false, true, null));

    private Task<SalesLineSaved> AddLine(int listId, decimal price, DateOnly from, int? variantId = null, int? itemId = null, decimal minQty = 0m,
        DateOnly? to = null, bool temporary = false) =>
        Send(new SavePriceListLine(null, listId, variantId, itemId, minQty, price, null, from, to, temporary, null, null));

    private async Task<PricedLineDto?> Quote(int listId, int variantId, DateOnly date, decimal qty = 1m, int? uomId = null, string currency = "RON") =>
        (await Send(new GetPriceQuote(null, listId, variantId, uomId, qty, date, currency))).Line;

    private async Task<int?> ListFor(int partnerId, string currency) =>
        (await Send(new GetPriceQuote(partnerId, null, (await NewItem()).Variants[0], null, 1m, Today, currency))).PriceListId;

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    [Fact]
    [Trait("Criteriu", "02.03-V2-A17")]
    public async Task The_rounding_rules_seed_has_the_seven_rules_once()
    {
        var codes = await QueryList<string>("SELECT Code FROM sales.PriceRoundingRule WHERE IsSystem = 1 ORDER BY CodeKey");
        Assert.Equal(["E49", "E90", "E99", "R001", "R005", "R010", "R100"], codes);
        var e49 = (await Send(new GetPriceRoundingRules())).Single(r => r.Code == "E49");
        Assert.Equal((0.5m, 0.49m, RoundingDirection.Up), (e49.Step, e49.Ending, e49.Direction));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A1")]
    public async Task A_child_list_without_its_own_line_sells_at_the_parent_price_plus_the_adjustment_rounded_with_its_rule()
    {
        var item = await NewItem(2);
        var baza = await NewList("BAZA");
        var horeca = await NewList("HORECA", baza.Id, 3m, await RuleId("R005"));
        await AddLine(baza.Id, 1.80m, Today, item.Variants[0]);
        await AddLine(baza.Id, 4.10m, Today, item.Variants[1]);
        await AddLine(horeca.Id, 4.20m, Today, item.Variants[1]);

        var apa05 = await Quote(horeca.Id, item.Variants[0], Today);
        Assert.Equal(1.85m, apa05!.ListPrice);
        Assert.Equal((baza.Id, (byte)1, 3m), (apa05.Source!.PriceListId, apa05.Source.Depth, apa05.Source.CumulativeAdjustPct));

        // Pretul propriu al listei copil castiga (lantul se urmeaza doar fara linie aplicabila).
        var own = await Quote(horeca.Id, item.Variants[1], Today);
        Assert.Equal((4.20m, (byte)0), (own!.ListPrice, own.Source!.Depth));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A2")]
    public async Task A_model_line_prices_every_variant_until_a_variant_line_starts()
    {
        var item = await NewItem(2);
        var list = await NewList("CEAI");
        await AddLine(list.Id, 3.22m, Today, itemId: item.ItemId);
        await AddLine(list.Id, 3.30m, Today.AddDays(5), item.Variants[0]);

        var model = await Quote(list.Id, item.Variants[0], Today);
        Assert.Equal((3.22m, PriceTargetKind.Item), (model!.ListPrice, model.Source!.Level));
        var variant = await Quote(list.Id, item.Variants[0], Today.AddDays(5));
        Assert.Equal((3.30m, PriceTargetKind.Variant), (variant!.ListPrice, variant.Source!.Level));
        Assert.Equal(3.22m, (await Quote(list.Id, item.Variants[1], Today.AddDays(5)))!.ListPrice);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A3")]
    public async Task Quantity_thresholds_are_compared_in_the_base_unit()
    {
        var item = await NewItem();
        var list = await NewList("APA2N");
        await AddLine(list.Id, 4.10m, Today, item.Variants[0]);
        await AddLine(list.Id, 3.95m, Today, item.Variants[0], minQty: 600m);

        Assert.Equal(4.10m, (await Quote(list.Id, item.Variants[0], Today, 599m))!.ListPrice);
        Assert.Equal(3.95m, (await Quote(list.Id, item.Variants[0], Today, 600m))!.ListPrice);
        // 50 de baxuri de 12 = 600 buc: 3,95 × 12 = 47,40 pe bax.
        var boxes = await Quote(list.Id, item.Variants[0], Today, 50m, item.BoxUom);
        Assert.Equal((47.40m, 600m, 12m), (boxes!.ListPrice, boxes.Source!.BaseQty, boxes.Source.UomFactor));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A4")]
    public async Task A_line_in_effect_is_kept_and_a_new_permanent_line_closes_the_previous_one()
    {
        var item = await NewItem();
        var list = await NewList("LIN");
        var current = await AddLine(list.Id, 1.80m, Today, item.Variants[0]);

        Assert.Equal("SALES_PRICE_LINE_IN_EFFECT", await Error(() => Send(new SavePriceListLine(current.Id, list.Id, null, null, 0m, 1.90m, null, Today, null,
            false, null, null, current.RowVersion))));
        Assert.Equal("SALES_PRICE_LINE_IN_EFFECT", await Error(() => AddLine(list.Id, 1.70m, Today.AddDays(-1), item.Variants[0])));
        Assert.Equal("SALES_PRICE_LINE_DUPLICATE", await Error(() => AddLine(list.Id, 1.70m, Today, item.Variants[0])));
        await Assert.ThrowsAsync<ErpValidationException>(() => AddLine(list.Id, 1.70m, Today, item.Variants[0], item.ItemId));

        var next = await AddLine(list.Id, 1.87m, Today.AddDays(10), item.Variants[0]);
        var lines = await Send(new GetPriceListLines(list.Id, View: PriceLineView.History));
        Assert.Equal(Today.AddDays(9), lines.Single(l => l.Id == current.Id).ValidTo);
        Assert.Null(lines.Single(l => l.Id == next.Id).ValidTo);

        // Linia viitoare se poate sterge; cea in vigoare se redeschide.
        var future = lines.Single(l => l.Id == next.Id);
        await Send(new DeletePriceListLine(list.Id, next.Id, future.RowVersion));
        Assert.Null((await Send(new GetPriceListLines(list.Id))).Single(l => l.Id == current.Id).ValidTo);

        // Pe o lista cu aprobare nu se scrie direct.
        var approved = await NewList("APR", requiresApproval: true);
        Assert.Equal("SALES_PRICE_LINE_IN_EFFECT", await Error(() => AddLine(approved.Id, 1m, Today, item.Variants[0])));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A19")]
    public async Task A_temporary_line_wins_in_its_period_and_the_permanent_price_comes_back_by_itself()
    {
        var item = await NewItem();
        var apa05 = item.Variants[0];
        var list = await NewList("HCJ");
        Assert.Equal("SALES_PRICE_TEMP_OVERLAP", await Error(() => AddLine(list.Id, 1.59m, Today, apa05, to: Today.AddDays(2), temporary: true)));

        await AddLine(list.Id, 1.74m, Today, apa05);
        var second = await AddLine(list.Id, 1.78m, Today.AddDays(10), apa05);
        await AddLine(list.Id, 1.85m, Today.AddDays(20), apa05);
        var before = (await Send(new GetPriceListLines(list.Id))).Single(l => l.Id == second.Id).ValidTo;
        await AddLine(list.Id, 1.59m, Today.AddDays(11), apa05, to: Today.AddDays(13), temporary: true);
        Assert.Equal(Today.AddDays(19), before);
        Assert.Equal(before, (await Send(new GetPriceListLines(list.Id))).Single(l => l.Id == second.Id).ValidTo);

        Assert.Equal(1.78m, (await Quote(list.Id, apa05, Today.AddDays(10)))!.ListPrice);
        foreach (var day in new[] { 11, 12, 13 })
        {
            Assert.Equal(1.59m, (await Quote(list.Id, apa05, Today.AddDays(day)))!.ListPrice);
        }

        Assert.Equal(1.78m, (await Quote(list.Id, apa05, Today.AddDays(14)))!.ListPrice);
        Assert.Equal(1.85m, (await Quote(list.Id, apa05, Today.AddDays(20)))!.ListPrice);
        Assert.Equal("SALES_PRICE_TEMP_OVERLAP", await Error(() => AddLine(list.Id, 1.65m, Today.AddDays(12), apa05, to: Today.AddDays(15), temporary: true)));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A20")]
    public async Task The_customer_own_list_in_the_document_currency_wins_over_the_list_in_the_terms()
    {
        var partner = await Database.CreatePartner("Cafe Liste SRL");
        var group = await Query<int>("SELECT Id FROM sales.CustomerGroup WHERE CodeKey = N'HORECA'");
        await Send(new SaveCustomerTerms(partner, group, null, "RON", null, null, null, null, null, false, null, null, null, null, null,
            InvoiceGrouping.PerDeliveryNote, false, false, false, true, true, 5, null, null, null, null, null, null, null, null, null, null, null, null, false,
            null, null, null));
        var horeca = await NewList("HOR");
        await Send(new AssignPriceList(partner, null, horeca.Id));
        var own = await NewList("HCJ", horeca.Id, partnerId: partner);

        Assert.Equal(own.Id, await ListFor(partner, "RON"));
        Assert.Equal(horeca.Id, await ListFor(partner, "EUR"));
        Assert.Equal("SALES_PARTNER_PRICELIST_INVALID", await Error(() => NewList("HCJ2", partnerId: partner)));
        Assert.Equal("SALES_PARTNER_PRICELIST_INVALID", await Error(() => NewList("SUB", own.Id)));
        Assert.Equal("SALES_PARTNER_PRICELIST_INVALID", await Error(() => Send(new AssignPriceList(null, group, own.Id))));
        Assert.Equal("SALES_PRICELIST_IN_USE", await Error(async () =>
        {
            var list = await Send(new GetPriceList(horeca.Id));
            await Send(new SavePriceList(list.Id, list.Code, list.Name, list.Kind, list.CurrencyCode, list.PricesIncludeVat, null, 0m, null, null, false,
                list.ValidFrom, null, null, false, false, null, list.RowVersion));
        }));
    }

    [Fact]
    public async Task A_price_list_chain_has_the_same_currency_and_vat_basis_no_cycles_and_at_most_three_parents()
    {
        var l0 = await NewList("C0");
        var l1 = await NewList("C1", l0.Id);
        var l2 = await NewList("C2", l1.Id);
        var l3 = await NewList("C3", l2.Id);
        Assert.Equal("SALES_PRICELIST_PARENT_INVALID", await Error(() => NewList("C4", l3.Id)));
        Assert.Equal("SALES_PRICELIST_PARENT_MISMATCH", await Error(() => NewList("EUR", l0.Id, currency: "EUR")));
        Assert.Equal("SALES_RETAIL_LIST_INVALID", await Error(() => NewList("RET", kind: PriceListKind.Retail)));

        var root = await Send(new GetPriceList(l0.Id));
        Assert.Equal("SALES_PRICELIST_PARENT_INVALID", await Error(() => Send(new SavePriceList(root.Id, root.Code, root.Name, root.Kind, root.CurrencyCode,
            root.PricesIncludeVat, l2.Id, 0m, null, null, false, root.ValidFrom, null, null, false, true, null, root.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V2-A5")]
    public async Task An_approved_price_change_writes_the_new_lines_from_its_date_and_the_preparer_cannot_approve_it()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        var item = await NewItem(2);
        var baza = await NewList("MPV", requiresApproval: true, roundingRuleId: await RuleId("R001"));

        // Popularea listei cu aprobare: preturi noi scrise pe rand (metoda 3), de azi.
        var initial = await Send(new SavePriceChange(null, baza.Id, "Prețuri inițiale", Today, null, PriceChangeMethod.NewPrice, null, null, null, null, null, null,
            [new PriceChangeLineInput(item.Variants[0], null, 0m, null, null, 1.80m, null, false),
             new PriceChangeLineInput(item.Variants[1], null, 0m, null, null, 3.05m, null, false)]), Database.AgentUserId);
        var draft = await Send(new GetPriceChange(initial.Id));
        Assert.StartsWith("MPV", draft.Header.Number);
        var submitted = await Send(new SubmitPriceChange(initial.Id, initial.RowVersion), Database.AgentUserId);
        Assert.Equal("SALES_APPROVAL_SELF", await Error(() => Send(new ApprovePriceChange(initial.Id, submitted.RowVersion), Database.AgentUserId)));
        await Send(new ApprovePriceChange(initial.Id, submitted.RowVersion), Database.ChiefUserId);
        Assert.Equal(PriceChangeStatus.Applied, (await Send(new GetPriceChange(initial.Id))).Header.Status);
        Assert.Equal(1.80m, (await Quote(baza.Id, item.Variants[0], Today))!.ListPrice);

        // Scumpirea +4 % de peste 3 zile: 1,80 → 1,872 → 1,87 (R001); 3,05 → 3,172 → 3,17.
        var effective = Today.AddDays(3);
        var preview = await Send(new PreviewPriceChange(baza.Id, effective, PriceChangeMethod.Percent, 4m, null, null, null, item.ItemId), Database.AgentUserId);
        Assert.Equal([1.87m, 3.17m], preview.OrderBy(p => p.NewPrice).Select(p => p.NewPrice));
        Assert.Equal([1.80m, 3.05m], preview.OrderBy(p => p.NewPrice).Select(p => p.OldPrice!.Value));
        var rise = await Send(new SavePriceChange(null, baza.Id, "Scumpire +4 %", effective, null, PriceChangeMethod.Percent, 4m, null, null, null, item.ItemId,
            null, [.. preview.Select(p => new PriceChangeLineInput(p.ItemVariantId, p.ItemId, p.MinQty, p.OldPrice, p.CalculatedPrice, p.NewPrice, p.MinPrice,
                false))]), Database.AgentUserId);
        var riseSubmitted = await Send(new SubmitPriceChange(rise.Id, rise.RowVersion), Database.AgentUserId);
        await Send(new ApprovePriceChange(rise.Id, riseSubmitted.RowVersion), Database.ChiefUserId);
        Assert.Equal(PriceChangeStatus.Approved, (await Send(new GetPriceChange(rise.Id))).Header.Status);

        Assert.Equal(1.80m, (await Quote(baza.Id, item.Variants[0], Today.AddDays(2)))!.ListPrice);
        Assert.Equal(1.87m, (await Quote(baza.Id, item.Variants[0], effective))!.ListPrice);
        var history = await Send(new GetPriceListLines(baza.Id, item.Variants[0], View: PriceLineView.History));
        Assert.Equal(new DateOnly?[] { Today.AddDays(2), null }, history.OrderBy(l => l.ValidFrom).Select(l => l.ValidTo));
        Assert.All(history, l => Assert.NotNull(l.PriceChangeNumber));

        // Jobul zilnic: la data modificarii, starea trece in „Aplicata”.
        Assert.Equal(0, await Send(new ApplyDuePriceChanges(Today)));
        Assert.Equal(1, await Send(new ApplyDuePriceChanges(effective)));
        Assert.Equal(PriceChangeStatus.Applied, (await Send(new GetPriceChange(rise.Id))).Header.Status);
        Assert.True(await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%PreturiVanzareModificate%'") > 0);
    }

    [Fact]
    public async Task Cancelling_an_approved_change_before_its_date_removes_its_lines_and_reopens_the_old_prices()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        var item = await NewItem();
        var list = await NewList("ANL", requiresApproval: true);
        var first = await Send(new SavePriceChange(null, list.Id, "Inițial", Today, null, PriceChangeMethod.NewPrice, null, null, null, null, null, null,
            [new PriceChangeLineInput(item.Variants[0], null, 0m, null, null, 2.00m, null, false)]), Database.AgentUserId);
        await Send(new ApprovePriceChange(first.Id, (await Send(new SubmitPriceChange(first.Id, first.RowVersion), Database.AgentUserId)).RowVersion),
            Database.ChiefUserId);

        var later = await Send(new SavePriceChange(null, list.Id, "Promoție", Today.AddDays(5), Today.AddDays(7), PriceChangeMethod.Amount, -0.25m, null, null,
            null, null, null, [new PriceChangeLineInput(item.Variants[0], null, 0m, 2.00m, 1.75m, 1.75m, null, false)]), Database.AgentUserId);
        var approved = await Send(new ApprovePriceChange(later.Id, (await Send(new SubmitPriceChange(later.Id, later.RowVersion), Database.AgentUserId)).RowVersion),
            Database.ChiefUserId);
        Assert.Equal(1.75m, (await Quote(list.Id, item.Variants[0], Today.AddDays(6)))!.ListPrice);
        Assert.Equal(2.00m, (await Quote(list.Id, item.Variants[0], Today.AddDays(8)))!.ListPrice);

        await Send(new CancelPriceChange(later.Id, approved.RowVersion), Database.AgentUserId);
        Assert.Equal(2.00m, (await Quote(list.Id, item.Variants[0], Today.AddDays(6)))!.ListPrice);
        Assert.Equal(PriceChangeStatus.Cancelled, (await Send(new GetPriceChange(later.Id))).Header.Status);
        Assert.Equal("SALES_PRICE_CHANGE_INVALID", await Error(async () =>
        {
            var applied = await Send(new GetPriceChange(first.Id));
            await Send(new CancelPriceChange(first.Id, applied.Header.RowVersion), Database.AgentUserId);
        }));
    }
}
