using Erp.Sales.Application.Invoices;

namespace Erp.Sales.Tests;

/// <summary>Pretul net al liniei cu fisa, acelasi la salvare si la previzualizarea panoului (02.15 M5, pasul M5.3; plan 5.1, E14).</summary>
public sealed class AssetSaleNetPriceTests
{
    [Theory]
    [Trait("Criteriu", "02.15-M5-A1")]
    [InlineData(20_000, 12.5, 17_500)]
    [InlineData(18_000, 0, 18_000)]
    [InlineData(999.99, 33.333, 666.66)]
    public void The_net_price_is_the_price_less_the_discount_rounded_like_the_line(decimal price, decimal discount, decimal net) =>
        Assert.Equal(net, AssetSaleInvoicing.NetPrice(price, discount, TestPrecision.Default));
}
