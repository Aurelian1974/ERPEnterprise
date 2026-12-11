using Erp.Core.Contracts;
using Erp.Sales.Application.Behaviors;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Comportamentele tranzactiilor vanzarilor (02.03, V1 3.2) fata de specificatie.</summary>
public sealed class SalesBehaviorTests
{
    private static SalesBehavior Behavior(string code) => SalesBehaviors.All.Single(b => b.Behavior == code);

    [Fact]
    [Trait("Criteriu", "02.03-V1-A1")]
    public void The_catalog_declares_the_27_shipped_transactions_each_on_its_own_behavior()
    {
        Assert.Equal(27, SalesBehaviors.All.Count);
        Assert.Equal(27, SalesBehaviors.Shipped.Count);
        Assert.Equal(27, SalesBehaviors.Shipped.Select(t => t.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(27, SalesBehaviors.All.Select(b => b.Behavior).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(SalesBehaviors.All.Select(b => b.Behavior).Order(StringComparer.Ordinal),
            SalesBehaviors.Shipped.Select(t => t.Behavior).Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A15")]
    public void Manual_behaviors_have_no_group_or_sources_and_generated_ones_have_a_group_and_valid_sources()
    {
        var types = Enum.GetValues<SalesDocumentType>().Select(SalesDocumentTypes.CodeOf).ToHashSet(StringComparer.Ordinal);
        var groups = typeof(SalesConsumptionGroups).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);
        foreach (var b in SalesBehaviors.All)
        {
            Assert.Contains(b.DocumentType, types);
            Assert.Equal("sales", b.Module);
            if (b.Mode == TransactionMode.Manual)
            {
                Assert.Null(b.ConsumptionGroup);
                Assert.Empty(b.Sources);
                continue;
            }

            Assert.Contains(b.ConsumptionGroup!, groups);
            Assert.NotEmpty(b.Sources);
            Assert.True(b.Sources.Count(s => s.IsPrimary) <= 1, b.Behavior);
            Assert.All(b.Sources, s => Assert.Contains(s.SourceDocumentType, types));
            Assert.Equal(b.Sources.Count, b.Sources.Select(s => s.SourceDocumentType).Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Theory]
    [Trait("Criteriu", "02.03-V1-A15")]
    [InlineData("SalesOrder.FromQuote", "ORDER", "Sales.Quote")]
    [InlineData("Proforma.FromOrder", "PROFORMA", "Sales.Order")]
    [InlineData("Proforma.FromQuote", "PROFORMA", "Sales.Quote")]
    [InlineData("DeliveryOrder.FromOrders", "PREPARE", "Sales.Order")]
    [InlineData("SalesDeliveryNote.FromOrder", "DELIVER", "Sales.Order")]
    [InlineData("DeliveryNote.FromDeliveryOrder", "DELIVER", "Sales.DeliveryOrder")]
    [InlineData("DeliveryNote.Reversal", "REVERSE", "Sales.DeliveryNote")]
    [InlineData("Invoice.FromDeliveryNotes", "INVOICE", "Sales.DeliveryNote")]
    [InlineData("Invoice.FromOrder", "INVOICE", "Sales.Order")]
    [InlineData("Invoice.FromBillingPlan", "BILLING", "Sales.BillingPlan")]
    [InlineData("Invoice.FromConsignment", "INVOICE", "Sales.DeliveryNote")]
    [InlineData("Return.FromDeliveryNote", "RETURN", "Sales.DeliveryNote")]
    [InlineData("SalesCreditNote.FromInvoice", "CREDIT", "Sales.Invoice")]
    [InlineData("SalesCreditNote.FromReturn", "CREDIT", "Sales.CustomerReturn")]
    public void Each_generated_behavior_has_the_primary_source_and_consumption_group_of_the_specification(string behavior, string group, string primary)
    {
        var b = Behavior(behavior);
        Assert.Equal(group, b.ConsumptionGroup);
        Assert.Equal(primary, b.Sources.Single(s => s.IsPrimary).SourceDocumentType);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A15")]
    public void Tolerance_is_allowed_only_where_the_specification_says_permitted_and_quotes_and_proformas_are_informative()
    {
        // V1 3.2: „permisă” pe AV-CV, FV-CV, FV-LIV; informativ (decizia 4) pe comanda din ofertă și pe proforme, fără toleranță de consum.
        var allowed = SalesBehaviors.All.Where(b => !b.ForbidsTolerance && b.Mode == TransactionMode.FromSource && b.LimitsConsumption)
            .Select(b => b.Behavior).Order(StringComparer.Ordinal);
        Assert.Equal(["Invoice.FromOrder", "Invoice.WithDelivery", "SalesDeliveryNote.FromOrder"], allowed);
        Assert.Equal(["SalesOrder.FromQuote", "Proforma.FromOrder", "Proforma.FromQuote"],
            SalesBehaviors.All.Where(b => !b.LimitsConsumption).Select(b => b.Behavior));
        Assert.True(Behavior("DeliveryNote.Reversal").ForbidsTolerance);
        Assert.True(Behavior("Return.FromDeliveryNote").ForbidsTolerance);
        Assert.True(Behavior("SalesCreditNote.FromInvoice").ForbidsTolerance);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A15")]
    public void Invoices_settle_advances_on_the_header_and_reach_the_order_through_the_delivery_note()
    {
        // V1 3.2: factura din avize consuma INVOICE si pe comanda (sursa secundara), iar avansul se regularizeaza pe antet, ca valoare (SETTLE).
        var fromNotes = Behavior("Invoice.FromDeliveryNotes");
        Assert.Equal(["Sales.DeliveryNote", "Sales.Order", "Sales.Invoice"], fromNotes.Sources.Select(s => s.SourceDocumentType));
        var advance = fromNotes.Sources.Single(s => s.SourceDocumentType == SalesDocumentTypes.Invoice);
        Assert.Equal((LinkLevel.Header, LinkMeasure.Amount, false), (advance.Level, advance.Measure, advance.IsPrimary));
        Assert.All(new[] { "Invoice.FromOrder", "Invoice.WithDelivery" }, b =>
            Assert.Contains(Behavior(b).Sources, s => s.SourceDocumentType == SalesDocumentTypes.Invoice && s.Level == LinkLevel.Header));
        Assert.Equal((LinkLevel.Header, LinkMeasure.Amount), (Behavior("Invoice.Advance").Sources[0].Level, Behavior("Invoice.Advance").Sources[0].Measure));
        // Sursele optionale (fara principala): factura cu livrare, factura de avans si avizul de consignatie se fac si manual.
        Assert.All(new[] { "Invoice.WithDelivery", "Invoice.Advance", "DeliveryNote.Consignment" }, b =>
            Assert.DoesNotContain(Behavior(b).Sources, s => s.IsPrimary));
        // Livrarea si dispozitia nu primesc comenzi cu CreditHold (V1 3.2, 52005).
        Assert.All(new[] { "DeliveryOrder.FromOrders", "SalesDeliveryNote.FromOrder", "Invoice.WithDelivery" }, b =>
            Assert.Contains("NO_CREDIT_HOLD", Behavior(b).Sources.First(s => s.SourceDocumentType == SalesDocumentTypes.Order).AllowedFilters));
    }

    [Fact]
    public void Document_type_codes_are_the_short_codes_already_used_by_finance()
    {
        Assert.Equal(Erp.Finance.Contracts.Settlement.FacturaEmisa.DocumentType, SalesDocumentTypes.CodeOf(SalesDocumentType.SalesInvoice));
        Assert.Equal(9, Enum.GetValues<SalesDocumentType>().Select(SalesDocumentTypes.CodeOf).Distinct(StringComparer.Ordinal).Count());
    }
}
