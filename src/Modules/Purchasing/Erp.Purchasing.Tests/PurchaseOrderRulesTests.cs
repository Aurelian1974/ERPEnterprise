using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Regulile pure ale comenzii (02.04, A3.1): repartizarea primirii pe livrari, sursa pretului, trimiterea automata.</summary>
public sealed class PurchaseOrderRulesTests
{
    private static PurchaseOrderScheduleDto Schedule(long id, short seq, int day, decimal qty) =>
        new(id, seq, new DateOnly(2027, 3, day), qty, null, null, new DateOnly(2027, 3, day), true, 0m);

    [Theory]
    [Trait("Criteriu", "02.04-A3-A8")]
    [InlineData(0, 0, 0)]
    [InlineData(50, 50, 0)]
    [InlineData(60, 60, 0)]
    [InlineData(70, 60, 10)]
    [InlineData(100, 60, 40)]
    [InlineData(150, 60, 40)]
    public void Received_quantity_covers_the_earliest_deliveries_first(double received, double first, double second)
    {
        // Livrarile sunt date in alta ordine decat cea a datelor: repartizarea urmeaza datele cerute, apoi numarul de ordine.
        var schedules = PurchaseOrderRules.AllocateReceived([Schedule(2, 2, 20, 40m), Schedule(1, 1, 10, 60m)], (decimal)received);
        Assert.Equal((decimal)first, schedules.Single(s => s.Id == 1).ReceivedQty);
        Assert.Equal((decimal)second, schedules.Single(s => s.Id == 2).ReceivedQty);
    }

    [Fact]
    public void A_price_equal_to_the_proposal_keeps_its_source_and_any_other_price_is_manual()
    {
        var proposal = new ProposedPrice(1.18m, "RON", 2m, 2, 7, false, null);

        var asProposed = PurchaseOrderRules.ChoosePrice(null, null, proposal);
        Assert.Equal((1.18m, 2m, OrderPriceSource.PriceList, (decimal?)1.18m), asProposed);

        var same = PurchaseOrderRules.ChoosePrice(1.180000m, null, proposal);
        Assert.Equal((1.18m, 2m, OrderPriceSource.PriceList, (decimal?)1.18m), same);

        var manual = PurchaseOrderRules.ChoosePrice(1.25m, null, proposal);
        Assert.Equal((1.25m, 0m, OrderPriceSource.Manual, (decimal?)1.18m), manual);

        var none = PurchaseOrderRules.ChoosePrice(null, null, null);
        Assert.Equal((0m, 0m, OrderPriceSource.Manual, (decimal?)null), none);

        var lastPrice = PurchaseOrderRules.ChoosePrice(null, null, new ProposedPrice(2m, "RON", 0m, 3, null, false, null));
        Assert.Equal(OrderPriceSource.LastPrice, lastPrice.Source);
    }

    [Theory]
    [InlineData((byte)1, "a@b.ro", (byte)1, false)]
    [InlineData((byte)2, "a@b.ro", (byte)1, true)]
    [InlineData((byte)2, null, (byte)1, false)]
    [InlineData((byte)2, "  ", (byte)1, false)]
    [InlineData((byte)2, null, (byte)3, true)]
    public void Automatic_sending_needs_the_firm_setting_and_a_channel(byte mode, string? recipient, byte channel, bool expected) =>
        Assert.Equal(expected, PurchaseOrderRules.ShouldAutoSend(mode, recipient, channel));
}
