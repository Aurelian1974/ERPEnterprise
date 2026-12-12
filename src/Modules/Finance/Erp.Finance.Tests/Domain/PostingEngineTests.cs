using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain.Accounting;

namespace Erp.Finance.Tests.Domain;

/// <summary>Motorul de contare (02.02, C2 3.2–3.4, 4.1): varianta, lantul cheilor, gruparea si rotunjirea.</summary>
public sealed class PostingEngineTests
{
    private static readonly DateOnly Day = new(2026, 11, 13);

    private static readonly PostingModelDef Sales = new("FacturaEmisa", 1,
    [
        new(10, 10, "TVA la încasare", ["VatOnCollection"], [],
            [new(1, "Total", 1, "PartnerReceivable", CopyDimensions: Dimensions.Partner), new(2, "Net", 2, "Revenue", "707", CopyDimensions: Dimensions.CostCenter),
                new(3, "Vat", 2, "VatPending", "4428", CopyDimensions: 0)], Day.AddYears(-5)),
        new(90, 90, "Standard", [], [],
            [new(1, "Total", 1, "PartnerReceivable", CopyDimensions: Dimensions.Partner), new(2, "Net", 2, "Revenue", "707", CopyDimensions: Dimensions.CostCenter),
                new(3, "Vat", 2, "VatCollected", "4427", CopyDimensions: 0)], Day.AddYears(-5)),
    ]);

    private static ResolutionContext Context(decimal maxRounding = 0.05m) => new(
        (role, kind, _) => (role, kind) switch
        {
            ("CustomerReceivable", 1) => "4111.01",
            ("CustomerReceivable", 2) => "4111.02",
            ("SupplierPayable", 1) => "401.01",
            ("SupplierPayable", 2) => "401.02",
            ("VatCollected", _) => "4427",
            ("VatPending", _) => "4428",
            ("RoundingGain", _) => "7588",
            ("RoundingLoss", _) => "6588",
            _ => null,
        },
        new Dictionary<int, string> { [5] = "5311" }, new Dictionary<string, string> { ["INC-CLIENT"] = "4111.01" }, new Dictionary<string, string>(),
        partner => partner == 1187 ? (byte)1 : partner == 2200 ? (byte)2 : null, _ => 0, maxRounding);

    private static AccountingPayload Invoice(params string[] flags) => new("SalesInvoice", "FV EXD 10241", Day, Day, "RON", 1m, flags,
    [
        new("Net", 12_400m, 12_400m) { CostCenterId = 3, VatRateCode = "S21", VatCategory = "S" },
        new("Vat", 2_604m, 2_604m) { VatRateCode = "S21", VatCategory = "S" },
        new("Total", 15_004m, 15_004m),
    ]) { PartnerId = 1187 };

    [Fact]
    [Trait("Criteriu", "02.02-C2-A1")]
    public void A_sales_invoice_posts_receivable_against_revenue_and_collected_vat_with_partner_and_cost_center()
    {
        var result = PostingEngine.Build(Sales, Invoice(), Context());
        Assert.True(result.Succeeded, result.Details);
        Assert.Equal(90, result.VariantId);
        Assert.Equal([("4111.01", (byte)1, 15_004m, (int?)1187, (int?)null), ("707", (byte)2, 12_400m, null, 3), ("4427", (byte)2, 2_604m, null, null)],
            result.Lines.Select(l => (l.AccountCode, l.Side, l.AmountRon, l.PartnerId, l.CostCenterId)));
        Assert.Equal([ResolvedFrom.Role, ResolvedFrom.Default, ResolvedFrom.Role], result.Lines.Select(l => l.ResolvedFrom));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-A2")]
    public void Vat_on_collection_uses_the_pending_vat_account()
    {
        var result = PostingEngine.Build(Sales, Invoice("VatOnCollection"), Context());
        Assert.Equal(10, result.VariantId);
        Assert.Contains(result.Lines, l => l is { AccountCode: "4428", Side: 2, AmountRon: 2_604m });
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A1")]
    public void An_invoice_from_a_delivery_note_closes_418_and_moves_the_note_vat_to_collected()
    {
        // Modelul V5 (seed 19): DeliveredNet credit 418; DeliveredVat 4428 = 418. Avizul 1.000 + 210 (418 = 707 + 4428); factura 1.000 + 210.
        PostingModelDef Model(string vatKey, string vatAccount) => new("FacturaEmisa", 1,
        [
            new(90, 90, "Standard", [], [],
            [
                new(1, "Total", 1, "PartnerReceivable", CopyDimensions: Dimensions.Partner), new(2, "Net", 2, "Revenue", "707"),
                new(3, "Vat", 2, vatKey, vatAccount), new(11, "DeliveredNet", 2, "CustomerInvoicesToIssue", "418"),
                new(12, "DeliveredVat", 1, "VatPending", "4428"), new(13, "DeliveredVat", 2, "CustomerInvoicesToIssue", "418"),
            ], Day.AddYears(-5)),
        ]);
        var payload = new AccountingPayload("Sales.Invoice", "FV 1", Day, Day, "RON", 1m, ["Customer"],
        [
            new("Total", 1210m, 1210m), new("DeliveredNet", 1000m, 1000m) { VatRateCode = "S21" }, new("DeliveredVat", 210m, 210m) { VatRateCode = "S21" },
            new("Vat", 210m, 210m) { VatRateCode = "S21" },
        ]) { PartnerId = 1187 };

        var standard = PostingEngine.Build(Model("VatCollected", "4427"), payload, Context());
        Assert.True(standard.Succeeded, standard.Details);
        decimal Net(PostingResult r, string account) =>
            r.Lines.Where(l => l.AccountCode == account).Sum(l => l.Side == 1 ? l.AmountRon : -l.AmountRon);
        Assert.Equal((1210m, -1210m, 210m, -210m), (Net(standard, "4111.01"), Net(standard, "418"), Net(standard, "4428"), Net(standard, "4427")));

        // Cu TVA la incasare, TVA-ul facturii ramane pe 4428: 418 se inchide, 4428 ramane cu TVA-ul neexigibil o singura data (cu cel al avizului, -210).
        var onCollection = PostingEngine.Build(Model("VatPending", "4428"), payload, Context());
        Assert.Equal((-1210m, 0m), (Net(onCollection, "418"), Net(onCollection, "4428")));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public void An_off_balance_account_is_posted_single_entry_outside_the_balance_of_the_entry()
    {
        var inUse = new PostingModelDef("ObiectInventarDatInFolosinta", 4,
        [
            new(1, 90, "Standard", [], [], [new(1, "InUseValue", 1, "InventoryObjectInUse", "8035")], Day.AddYears(-5)),
        ]);
        var payload = new AccountingPayload("FixedAssets.InUseIssue", "OBF 1", Day, Day, "RON", 1m, [], [new("InUseValue", 3_720m, 3_720m)]);

        var single = PostingEngine.Build(inUse, payload, Context() with { IsOffBalance = code => code.StartsWith('8') });
        Assert.True(single.Succeeded, single.Details);
        Assert.Equal([("8035", (byte)1, 3_720m)], single.Lines.Select(l => (l.AccountCode, l.Side, l.AmountRon)));
        Assert.Equal(PostingFailureReason.Unbalanced, PostingEngine.Build(inUse, payload, Context()).Failure);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public void The_employee_of_a_component_wins_over_the_document_employee()
    {
        var inUse = new PostingModelDef("ObiectInventarDatInFolosinta", 4,
        [
            new(1, 90, "Standard", [], [], [new(1, "InUseValue", 1, "InventoryObjectInUse", "8035", CopyDimensions: Dimensions.Employee)], Day.AddYears(-5)),
        ]);
        var payload = new AccountingPayload("FixedAssets.InUseIssue", "OBF 2", Day, Day, "RON", 1m, [],
            [new("InUseValue", 1_000m, 1_000m) { EmployeeId = 7 }, new("InUseValue", 500m, 500m) { EmployeeId = 8 }, new("InUseValue", 200m, 200m)])
        {
            EmployeeId = 9,
        };

        var result = PostingEngine.Build(inUse, payload, Context() with { IsOffBalance = code => code.StartsWith('8') });
        Assert.True(result.Succeeded, result.Details);
        Assert.Equal([(7, 1_000m), (8, 500m), (9, 200m)], result.Lines.Select(l => (l.EmployeeId!.Value, l.AmountRon)).OrderBy(l => l.Item1));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-A3")]
    public void The_partner_kind_picks_the_analytic_of_the_role_without_an_account_on_the_partner()
    {
        var purchase = new PostingModelDef("FacturaFurnizorValidata", 2,
        [
            new(1, 90, "Standard", [], [], [new(1, "Net", 1, "Expense", "628"), new(2, "Total", 2, "PartnerPayable")], Day.AddYears(-5)),
        ]);
        AccountingPayload Bill(int partner) => new("SupplierInvoice", "FF 1", Day, Day, "RON", 1m, [], [new("Net", 100m, 100m), new("Total", 100m, 100m)])
        {
            PartnerId = partner,
        };

        Assert.Equal("401.02", PostingEngine.Build(purchase, Bill(2200), Context()).Lines.Single(l => l.Side == 2).AccountCode);
        Assert.Equal("401.01", PostingEngine.Build(purchase, Bill(1187), Context()).Lines.Single(l => l.Side == 2).AccountCode);
    }

    [Fact]
    public void Rounding_under_the_threshold_goes_to_the_rounding_role_and_over_it_or_without_an_account_the_event_waits()
    {
        var uneven = Invoice() with
        {
            Components = [new("Net", 100m, 100m) { CostCenterId = 3 }, new("Vat", 21m, 21m), new("Total", 121.03m, 121.03m)],
        };
        Assert.Contains(PostingEngine.Build(Sales, uneven, Context()).Lines, l => l is { AccountCode: "7588", Side: 2, AmountRon: 0.03m });
        Assert.Equal(PostingFailureReason.Unbalanced, PostingEngine.Build(Sales, uneven, Context(0.01m)).Failure);

        var unknown = Invoice() with { PartnerId = 999 };
        var missing = PostingEngine.Build(Sales, unknown, Context());
        Assert.Equal(PostingFailureReason.AccountNotFound, missing.Failure);
        Assert.Contains("rolul CustomerReceivable", missing.Details, StringComparison.Ordinal);
        // Rolul lipsa ajunge in coada, ca ecranul De contat sa-l poata seta direct (macheta c2-04).
        Assert.Equal("CustomerReceivable", missing.MissingRole);
        Assert.Equal(PostingFailureReason.ModelMissing, PostingEngine.Build(null, Invoice(), Context()).Failure);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.3")]
    public void Item_group_and_warehouse_accounts_take_their_place_in_the_key_chain()
    {
        // Contul pe grupa (urcand pe arbore: grupa 12 are parintele 10) si contul gestiunii, cu prioritatea gestiunii de consignatie (357).
        var data = new Erp.Finance.Application.Accounting.ResolutionData([new("StockAccount", null, null, null, "371"), new("SalesRevenue", null, null, null, "707")],
            new Dictionary<int, string>(), new Dictionary<string, string>(), new Dictionary<string, string>(), new Dictionary<int, byte>(), new Dictionary<string, byte>())
        {
            VariantGroups = new Dictionary<int, int> { [501] = 12 }, GroupParents = new Dictionary<int, int> { [12] = 10 },
            GroupAccounts = new Dictionary<(int, string), string> { [(10, "Revenue")] = "704", [(10, "Stock")] = "371.02" },
            WarehouseAccounts = new Dictionary<int, WarehouseAccountDef> { [7] = new("378", false), [8] = new("357", true) },
        };
        var ctx = data.ToContext(0.05m);
        var payload = Invoice();
        var revenue = new ModelLineDef(1, "Net", 2, "Revenue", "707");
        var stock = new ModelLineDef(1, "StockIn", 1, "Stock");

        Assert.Equal(("704", ResolvedFrom.ItemGroup), Pick(PostingEngine.Resolve(revenue, new AccountingComponent("Net", 1m, 1m) { ItemVariantId = 501 }, payload, null, ctx)));
        Assert.Equal(("707", ResolvedFrom.Role), Pick(PostingEngine.Resolve(revenue, new AccountingComponent("Net", 1m, 1m) { ItemVariantId = 999 }, payload, null, ctx)));
        Assert.Equal(("371.02", ResolvedFrom.ItemGroup),
            Pick(PostingEngine.Resolve(stock, new AccountingComponent("StockIn", 1m, 1m) { ItemVariantId = 501, WarehouseId = 7 }, payload, null, ctx)));
        Assert.Equal(("378", ResolvedFrom.Warehouse),
            Pick(PostingEngine.Resolve(stock, new AccountingComponent("StockIn", 1m, 1m) { ItemVariantId = 999, WarehouseId = 7 }, payload, null, ctx)));
        Assert.Equal(("357", ResolvedFrom.Warehouse),
            Pick(PostingEngine.Resolve(stock, new AccountingComponent("StockIn", 1m, 1m) { ItemVariantId = 501, WarehouseId = 8 }, payload, null, ctx)));
        Assert.Equal(("371", ResolvedFrom.Role), Pick(PostingEngine.Resolve(stock, new AccountingComponent("StockIn", 1m, 1m), payload, null, ctx)));

        static (string?, ResolvedFrom) Pick((string? Code, ResolvedFrom From, IReadOnlyList<string> Tried) r) => (r.Code, r.From);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A4")]
    public void Recovered_materials_take_the_group_account_then_3028_then_the_warehouse_never_371()
    {
        // Raspunsul 3 al contabilului: piesele de schimb recuperate iau 3024 din contul grupei, restul 3028 din rol; fara rol, contul gestiunii; niciodata 371.
        static Erp.Finance.Application.Accounting.ResolutionData Data(bool withRole) => new(
            withRole ? [new("StockAccount", null, null, null, "371"), new(PostingEngine.RecoveredMaterialStockRole, null, null, null, "3028")] : [new("StockAccount", null, null, null, "371")],
            new Dictionary<int, string>(), new Dictionary<string, string>(), new Dictionary<string, string>(), new Dictionary<int, byte>(), new Dictionary<string, byte>())
        {
            VariantGroups = new Dictionary<int, int> { [501] = 12 },
            GroupAccounts = new Dictionary<(int, string), string> { [(12, "Stock")] = "3024" },
            WarehouseAccounts = new Dictionary<int, WarehouseAccountDef> { [7] = new("3021", false) },
        };
        var payload = Invoice();
        var stock = new ModelLineDef(1, "StockIn", 1, "Stock", "371");
        AccountingComponent Recovered(int variant, int? warehouse) => new("StockIn", 1m, 1m) { ItemVariantId = variant, WarehouseId = warehouse, OperationTypeCode = PostingEngine.RecoveryIn };
        var ctx = Data(true).ToContext(0.05m);

        Assert.Equal(("3024", ResolvedFrom.ItemGroup), Pick(PostingEngine.Resolve(stock, Recovered(501, 7), payload, null, ctx)));
        Assert.Equal(("3028", ResolvedFrom.Role), Pick(PostingEngine.Resolve(stock, Recovered(999, 7), payload, null, ctx)));
        var noRole = Data(false).ToContext(0.05m);
        Assert.Equal(("3021", ResolvedFrom.Warehouse), Pick(PostingEngine.Resolve(stock, Recovered(999, 7), payload, null, noRole)));
        Assert.Null(PostingEngine.Resolve(stock, Recovered(999, null), payload, null, noRole).Code);

        static (string?, ResolvedFrom) Pick((string? Code, ResolvedFrom From, IReadOnlyList<string> Tried) r) => (r.Code, r.From);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M1-A11")]
    public void Fixed_asset_keys_take_the_asset_group_accounts_before_the_role()
    {
        // Grupa IT (Id 6): 214 / 2814, cheltuiala 6811 pe grupa; rolul DepreciationExpense ramane pentru bunurile fara grupa.
        var data = new Erp.Finance.Application.Accounting.ResolutionData([new("DepreciationExpense", null, null, null, "6811"), new("AssetDisposalExpense", null, null, null, "6583")],
            new Dictionary<int, string>(), new Dictionary<string, string>(), new Dictionary<string, string>(), new Dictionary<int, byte>(), new Dictionary<string, byte>())
        {
            AssetGroupAccounts = new Dictionary<(int, string), string>
            {
                [(6, AssetAccountKeys.FixedAsset)] = "214", [(6, AssetAccountKeys.AccumulatedDepreciation)] = "2814", [(6, AssetAccountKeys.DepreciationExpense)] = "6811",
            },
        };
        var ctx = data.ToContext(0.05m);
        var payload = Invoice();
        var laptop = new AccountingComponent("Depreciation", 125m, 125m) { AssetGroupId = 6, AssetId = 412, InventoryNumber = "MF 000412" };
        var expense = new ModelLineDef(1, "Depreciation", 1, AssetAccountKeys.DepreciationExpense, "6811");
        var accumulated = new ModelLineDef(2, "Depreciation", 2, AssetAccountKeys.AccumulatedDepreciation);

        Assert.Equal(("6811", ResolvedFrom.AssetGroup), Pick(PostingEngine.Resolve(expense, laptop, payload, null, ctx)));
        Assert.Equal(("2814", ResolvedFrom.AssetGroup), Pick(PostingEngine.Resolve(accumulated, laptop, payload, null, ctx)));
        Assert.Equal(("6811", ResolvedFrom.Role), Pick(PostingEngine.Resolve(expense, laptop with { AssetGroupId = null }, payload, null, ctx)));
        Assert.Equal(("2813", ResolvedFrom.Override),
            Pick(PostingEngine.Resolve(accumulated, laptop with { GlAccountOverride = "2813" }, payload, null, ctx)));
        // Fara cont pe grupa si fara rol: nicio rezolvare, deci coada „De contat”.
        var missing = PostingEngine.Resolve(accumulated, laptop with { AssetGroupId = 99 }, payload, null, ctx);
        Assert.Null(missing.Code);
        Assert.Contains("grupa de mijloace fixe", missing.Tried);
        Assert.Equal(("6583", ResolvedFrom.Role),
            Pick(PostingEngine.Resolve(new ModelLineDef(3, "Remaining", 1, AssetAccountKeys.AssetDisposalExpense), laptop, payload, null, ctx)));

        static (string?, ResolvedFrom) Pick((string? Code, ResolvedFrom From, IReadOnlyList<string> Tried) r) => (r.Code, r.From);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A1")]
    public void The_placement_analytic_suffixes_only_the_fixed_asset_accumulated_depreciation_and_impairment_accounts()
    {
        // Analiticul de loc si gestiune (02.15 M4.1b): 214.CJ.G01 si 2814.CJ.G01; cheltuiala 6811 si contul de pe linie raman neschimbate.
        var data = new Erp.Finance.Application.Accounting.ResolutionData([new("DepreciationExpense", null, null, null, "6811")],
            new Dictionary<int, string>(), new Dictionary<string, string>(), new Dictionary<string, string>(), new Dictionary<int, byte>(), new Dictionary<string, byte>())
        {
            AssetGroupAccounts = new Dictionary<(int, string), string>
            {
                [(6, AssetAccountKeys.FixedAsset)] = "214", [(6, AssetAccountKeys.AccumulatedDepreciation)] = "2814",
            },
        };
        var ctx = data.ToContext(0.05m);
        var payload = Invoice();
        var laptop = new AccountingComponent("Depreciation", 125m, 125m) { AssetGroupId = 6, AccountAnalytic = "CJ.G01" };

        Assert.Equal("2814.CJ.G01", PostingEngine.Resolve(new ModelLineDef(1, "Depreciation", 2, AssetAccountKeys.AccumulatedDepreciation), laptop, payload, null, ctx).Code);
        Assert.Equal("214.CJ.G01", PostingEngine.Resolve(new ModelLineDef(2, "Depreciation", 1, AssetAccountKeys.FixedAsset), laptop, payload, null, ctx).Code);
        Assert.Equal("6811", PostingEngine.Resolve(new ModelLineDef(3, "Depreciation", 1, AssetAccountKeys.DepreciationExpense), laptop, payload, null, ctx).Code);
        Assert.Equal("2813", PostingEngine.Resolve(new ModelLineDef(4, "Depreciation", 2, AssetAccountKeys.AccumulatedDepreciation),
            laptop with { GlAccountOverride = "2813" }, payload, null, ctx).Code);
        Assert.Equal("2814", PostingEngine.Resolve(new ModelLineDef(5, "Depreciation", 2, AssetAccountKeys.AccumulatedDepreciation),
            laptop with { AccountAnalytic = "" }, payload, null, ctx).Code);
    }
}
