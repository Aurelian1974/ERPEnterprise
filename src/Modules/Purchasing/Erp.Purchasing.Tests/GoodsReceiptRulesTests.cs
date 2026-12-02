using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Regulile pure ale recepției (02.04, A4.1): toleranța plusului, închiderea automată a restului, cheia avizului și blocul de contare al NIR-ului.</summary>
public sealed class GoodsReceiptRulesTests
{
    [Theory]
    [Trait("Criteriu", "02.04-A4-A1")]
    [InlineData(0, 1920, 1920, 1920)]       // NIR-CF (0%): doar restul comenzii
    [InlineData(2, 1920, 1920, 1958.4)]     // NIR-CF-PAL (2%): restul plus 2% din cantitatea liniei (+38,4)
    public void The_ceiling_is_the_available_quantity_plus_the_tolerance_of_the_transaction(decimal tolerancePct, decimal total, decimal available, decimal expected) =>
        Assert.Equal(expected, GoodsReceiptRules.Ceiling(true, total, available, 0m, tolerancePct));

    [Fact]
    public void The_own_draft_is_added_back_and_an_informative_group_never_limits()
    {
        Assert.Equal(1920m, GoodsReceiptRules.Ceiling(true, 1920m, 0m, 1920m, 0m));
        Assert.Null(GoodsReceiptRules.Ceiling(false, 1920m, 0m, 0m, 0m));
    }

    [Theory]
    [InlineData(10, 1000, 5, true)]
    [InlineData(50, 1000, 5, true)]
    [InlineData(51, 1000, 5, false)]
    [InlineData(0, 1000, 5, false)]
    [InlineData(10, 1000, 0, false)]
    public void A_small_remainder_closes_automatically_only_under_the_configured_percentage(decimal rest, decimal total, decimal pct, bool expected) =>
        Assert.Equal(expected, GoodsReceiptRules.ShouldAutoClose(rest, total, pct));

    [Theory]
    [Trait("Criteriu", "02.04-A4-A11")]
    [InlineData("IC 5530", "IC5530")]
    [InlineData("ic5530", "IC5530")]
    [InlineData(" ic 55 30 ", "IC5530")]
    public void The_supplier_note_key_ignores_spaces_and_case(string number, string key) => Assert.Equal(key, GoodsReceiptRules.SupplierDocKey(number.Trim()));

    [Fact]
    [Trait("Criteriu", "02.04-A4-A6")]
    public void The_receipt_accounting_carries_the_vat_of_the_accepted_lines_and_the_goods_only_without_the_stock_module()
    {
        var header = new GoodsReceiptHeaderDto(7, "NIR 4487", 1, "NIR-CF-PAL", Erp.Core.Contracts.TransactionMode.FromSource, "GoodsReceipt.FromOrder", 3, "Furnizor", null, 5,
            new DateOnly(2026, 11, 27), new DateOnly(2026, 11, 27), "RON", 1m, null, SupplierDocKind.DeliveryNote, "IC 5530", null, GoodsReceiptStatus.Validated, false, null, null,
            3567.72m, 3567.72m, 392.45m, null, null, null, 1, []);
        var lines = new[]
        {
            new GoodsReceiptLineDto(1, 1, 10, "A", "A", 1, "BUC", 1m, 1932m, 1920m, 1932m, 1932m, 0m, 1932m, 1.21m, 0m, 1, 11m, 2337.72m, 2337.72m, 257.15m, 1.21m, null, null, false, null, null, 0m),
            new GoodsReceiptLineDto(2, 2, 11, "B", "B", 1, "BUC", 1m, 600m, 600m, 600m, 600m, 0m, 600m, 2.05m, 0m, 1, 11m, 1230m, 1230m, 135.30m, 2.05m, null, null, false, null, null, 0m),
            new GoodsReceiptLineDto(3, 3, 12, "C", "C", 1, "BUC", 1m, 5m, 5m, 5m, 0m, 5m, 0m, 3m, 0m, 1, 11m, 0m, 0m, 0m, 3m, null, null, false, null, null, 0m),
        };
        var receipt = new GoodsReceiptDetail(header, lines, [], []);

        var withStock = GoodsReceiptRules.Accounting(receipt, "NIR 4487", stockEnabled: true)!;
        Assert.Equal(["Vat", "Vat"], withStock.Components.Select(c => c.Component));
        Assert.Equal(392.45m, withStock.Components.Sum(c => c.AmountRon));

        var withoutStock = GoodsReceiptRules.Accounting(receipt, "NIR 4487", stockEnabled: false)!;
        Assert.Equal(3567.72m, withoutStock.Components.Where(c => c.Component == "StockDirect").Sum(c => c.AmountRon));
        Assert.Equal("Purchasing.GoodsReceipt", withoutStock.DocumentType);
    }
}
