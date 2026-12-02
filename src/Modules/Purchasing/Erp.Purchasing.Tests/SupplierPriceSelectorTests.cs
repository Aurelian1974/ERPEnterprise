using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Propunerea de pret pe o linie de comanda (02.04, A1 3.6), ca logica pura (A1-A10). Fara baza de date.</summary>
public sealed class SupplierPriceSelectorTests
{
    private const int Variant = 10, Buc = 1, Box = 2, Other = 11;
    private static readonly DateOnly Jan = new(2027, 1, 1);

    private static readonly IReadOnlyDictionary<string, decimal> Rates = new Dictionary<string, decimal> { ["RON"] = 1m, ["EUR"] = 5m };

    // UM de baza BUC; cutia are 12 bucati; 21% TVA.
    private static List<ItemUomData> Uoms() =>
    [
        new(Variant, Buc, 1m, 21m), new(Variant, Box, 12m, 21m), new(Other, Buc, 1m, 21m),
    ];

    private static PriceListLineData Line(decimal minQty, decimal price, string currency = "RON", int uom = Buc, int listId = 1, decimal discount = 0m,
        bool includesVat = false, DateOnly? listFrom = null, int variant = Variant) =>
        new(listId, currency, includesVat, listFrom ?? Jan, variant, uom, minQty, price, discount, null);

    private static SupplierPriceData Data(IEnumerable<PriceListLineData>? lines = null, IEnumerable<LastPriceData>? lasts = null) =>
        new([.. lines ?? []], Uoms(), [.. lasts ?? []]);

    [Fact]
    [Trait("Criteriu", "02.04-A1-A10")]
    public void The_price_break_that_fits_the_quantity_wins_over_the_zero_break()
    {
        var data = Data([Line(0, 1.2100m), Line(1000, 1.2500m, listId: 1), Line(1000, 1.2000m, listId: 1, discount: 0m), Line(4800, 1.1800m, discount: 2.5m)]);
        // Prag duplicat in date (nu se poate la salvare): ramane cel mai ieftin, deterministic.
        var price = SupplierPriceSelector.Select(Variant, Buc, 4800m, "RON", data, Rates);
        Assert.NotNull(price);
        Assert.Equal(1.1800m, price.UnitPrice);
        Assert.Equal(2.5m, price.DiscountPct);
        Assert.Equal((byte)2, price.Source);
        Assert.False(price.IsConverted);

        Assert.Equal(1.2100m, SupplierPriceSelector.Select(Variant, Buc, 10m, "RON", data, Rates)!.UnitPrice);
        Assert.Equal(1.2000m, SupplierPriceSelector.Select(Variant, Buc, 1000m, "RON", data, Rates)!.UnitPrice);
        // Fara prag de la zero, o cantitate sub primul prag nu are pret din lista.
        Assert.Null(SupplierPriceSelector.Select(Variant, Buc, 10m, "RON", Data([Line(100, 1m)]), Rates));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A10")]
    public void Without_a_list_the_last_purchase_price_is_proposed_with_its_sign_and_without_anything_the_line_has_no_price()
    {
        var last = new LastPriceData(Variant, Buc, 1.3m, "RON", new DateOnly(2026, 11, 20));
        var price = SupplierPriceSelector.Select(Variant, Buc, 50m, "RON", Data(lasts: [last]), Rates);
        Assert.NotNull(price);
        Assert.Equal(3, price.Source);
        Assert.Equal(1.3m, price.UnitPrice);
        Assert.Equal(new DateOnly(2026, 11, 20), price.PriceDate);
        Assert.Null(price.PriceListId);
        Assert.Equal(0m, price.DiscountPct);

        // Lista bate ultimul pret; alta varianta nu primeste nimic.
        Assert.Equal(2, SupplierPriceSelector.Select(Variant, Buc, 50m, "RON", Data([Line(0, 1.2m)], [last]), Rates)!.Source);
        Assert.Null(SupplierPriceSelector.Select(Other, Buc, 50m, "RON", Data([Line(0, 1.2m)], [last]), Rates));
    }

    [Fact]
    public void Quantity_is_compared_in_base_units_and_the_price_follows_the_line_uom()
    {
        // Lista e in bucati: 12 bucati la 1,00; de la 120 bucati la 0,90.
        var data = Data([Line(0, 1.00m), Line(120, 0.90m)]);
        // 10 cutii = 120 bucati: pragul de 120 se aplica; pretul pe cutie = 0,90 * 12.
        var box = SupplierPriceSelector.Select(Variant, Box, 10m, "RON", data, Rates);
        Assert.Equal(10.80m, box!.UnitPrice);
        Assert.True(box.IsConverted);
        // 9 cutii = 108 bucati: sub prag, pretul e cel de la zero: 12,00 pe cutie.
        Assert.Equal(12.00m, SupplierPriceSelector.Select(Variant, Box, 9m, "RON", data, Rates)!.UnitPrice);
        // Lista in cutii, linia in bucati.
        var boxList = Data([Line(0, 12.00m, uom: Box)]);
        Assert.Equal(1.00m, SupplierPriceSelector.Select(Variant, Buc, 5m, "RON", boxList, Rates)!.UnitPrice);
    }

    [Fact]
    public void A_price_in_another_currency_is_converted_at_the_rates_and_a_currency_without_a_rate_is_skipped()
    {
        var eur = Data([Line(0, 2m, currency: "EUR")]);
        var converted = SupplierPriceSelector.Select(Variant, Buc, 1m, "RON", eur, Rates);
        Assert.Equal(10m, converted!.UnitPrice);
        Assert.Equal("RON", converted.CurrencyCode);
        Assert.True(converted.IsConverted);
        // Aceeasi moneda ceruta: fara conversie.
        Assert.False(SupplierPriceSelector.Select(Variant, Buc, 1m, "EUR", eur, Rates)!.IsConverted);
        // Fara rata pentru USD, lista e sarita si se cade pe ultimul pret.
        var usd = Data([Line(0, 2m, currency: "USD")], [new LastPriceData(Variant, Buc, 1.5m, "RON", Jan)]);
        Assert.Equal(3, SupplierPriceSelector.Select(Variant, Buc, 1m, "RON", usd, Rates)!.Source);
        // In aceeasi moneda ceruta, lista bate la egalitate a pragului lista in alta moneda.
        var both = Data([Line(0, 2m, currency: "EUR", listId: 1), Line(0, 9m, listId: 2)]);
        Assert.Equal(2, SupplierPriceSelector.Select(Variant, Buc, 1m, "RON", both, Rates)!.PriceListId);
    }

    [Fact]
    public void Prices_that_include_VAT_are_proposed_without_VAT()
    {
        var data = Data([Line(0, 1.21m, includesVat: true)]);
        var price = SupplierPriceSelector.Select(Variant, Buc, 1m, "RON", data, Rates);
        Assert.Equal(1.00m, price!.UnitPrice);
        Assert.True(price.IsConverted);
    }

    [Fact]
    public void A_uom_outside_the_item_set_gets_no_price()
    {
        Assert.Null(SupplierPriceSelector.Select(Variant, 99, 1m, "RON", Data([Line(0, 1m)]), Rates));
    }
}
