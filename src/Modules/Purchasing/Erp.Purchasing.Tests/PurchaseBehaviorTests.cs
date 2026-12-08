using Erp.Core.Contracts;
using Erp.Purchasing.Application.Behaviors;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Comportamentele tranzactiilor achizitiilor (02.04, A1 3.2) fata de specificatie.</summary>
public sealed class PurchaseBehaviorTests
{
    private static PurchaseBehavior Behavior(string code) => PurchaseBehaviors.All.Single(b => b.Behavior == code);

    [Fact]
    [Trait("Criteriu", "02.04-A1-A1")]
    public void The_catalog_declares_the_28_shipped_transactions_each_on_its_own_behavior()
    {
        Assert.Equal(28, PurchaseBehaviors.All.Count);
        Assert.Equal(28, PurchaseBehaviors.Shipped.Count);
        Assert.Equal(28, PurchaseBehaviors.Shipped.Select(t => t.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(28, PurchaseBehaviors.All.Select(b => b.Behavior).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(PurchaseBehaviors.All.Select(b => b.Behavior).Order(StringComparer.Ordinal),
            PurchaseBehaviors.Shipped.Select(t => t.Behavior).Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A13")]
    public void Manual_behaviors_have_no_group_or_sources_and_generated_ones_have_both()
    {
        var types = Enum.GetValues<PurchaseDocumentType>().Select(PurchaseDocumentTypes.CodeOf).ToHashSet(StringComparer.Ordinal);
        var groups = typeof(PurchaseConsumptionGroups).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);
        foreach (var b in PurchaseBehaviors.All)
        {
            Assert.Contains(b.DocumentType, types);
            Assert.Equal("purch", b.Module);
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
    [Trait("Criteriu", "02.04-A1-A13")]
    [InlineData("PurchaseNeed.FromRequests", "NEED", "Purchasing.PurchaseRequest")]
    [InlineData("Rfq.FromNeed", "RFQ", "Purchasing.PurchaseNeed")]
    [InlineData("Quotation.FromRfq", "QUOTE", "Purchasing.RequestForQuotation")]
    [InlineData("PurchaseOrder.FromQuotation", "ORDER", "Purchasing.SupplierQuotation")]
    [InlineData("PurchaseOrder.FromNeed", "ORDER", "Purchasing.PurchaseNeed")]
    [InlineData("DeliveryNote.FromOrder", "DELIVER", "Purchasing.PurchaseOrder")]
    [InlineData("GoodsReceipt.FromOrder", "RECEIVE", "Purchasing.PurchaseOrder")]
    [InlineData("GoodsReceipt.FromDeliveryNote", "RECEIVE", "Purchasing.SupplierDeliveryNote")]
    [InlineData("GoodsReceipt.FromInvoice", "RECEIVE", "Purchasing.SupplierInvoice")]
    [InlineData("GoodsReceipt.FromImport", "RECEIVE", "Purchasing.SupplierInvoice")]
    [InlineData("SupplierReturn.FromReceipt", "RETURN", "Purchasing.GoodsReceipt")]
    [InlineData("SupplierInvoice.FromReceipts", "INVOICE", "Purchasing.GoodsReceipt")]
    [InlineData("SupplierInvoice.FromOrder", "INVOICE", "Purchasing.PurchaseOrder")]
    [InlineData("CreditNote.FromInvoice", "CREDIT", "Purchasing.SupplierInvoice")]
    [InlineData("CreditNote.FromReturn", "CREDIT", "Purchasing.SupplierReturn")]
    [InlineData("Customs.FromImportInvoice", "CUSTOMS", "Purchasing.SupplierInvoice")]
    [InlineData("LandedCost.FromReceipts", "LANDED", "Purchasing.SupplierInvoice")]
    public void Each_generated_behavior_has_the_primary_source_and_consumption_group_of_the_specification(string behavior, string group, string primary)
    {
        var b = Behavior(behavior);
        Assert.Equal(group, b.ConsumptionGroup);
        Assert.Equal(primary, b.Sources.Single(s => s.IsPrimary).SourceDocumentType);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A13")]
    public void Tolerance_is_allowed_only_where_the_specification_says_permitted()
    {
        var allowed = PurchaseBehaviors.All.Where(b => !b.ForbidsTolerance && b.Mode == TransactionMode.FromSource).Select(b => b.Behavior).Order(StringComparer.Ordinal);
        Assert.Equal(["DeliveryNote.FromOrder", "GoodsReceipt.FromDeliveryNote", "GoodsReceipt.FromOrder", "PurchaseOrder.FromQuotation", "Quotation.FromRfq", "SupplierInvoice.FromOrder",
            "SupplierInvoice.WithReceipt"], allowed);
        Assert.True(Behavior("SupplierReturn.FromReceipt").ForbidsTolerance);
        Assert.True(Behavior("CreditNote.FromInvoice").ForbidsTolerance);
        Assert.True(Behavior("CreditNote.FromReturn").ForbidsTolerance);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A13")]
    public void Only_the_rfq_and_quote_groups_are_informative_and_import_landed_cost_and_orders_from_quotations_have_their_extra_sources()
    {
        // Decizia 9 din A2: o linie de necesar merge la mai multe cereri, iar o linie de cerere primeste oferte de la toti furnizorii invitati.
        Assert.Equal(["Rfq.FromNeed", "Quotation.FromRfq"], PurchaseBehaviors.All.Where(b => !b.LimitsConsumption).Select(b => b.Behavior));
        Assert.Equal(["Purchasing.SupplierQuotation", "Purchasing.PurchaseNeed"], Behavior("PurchaseOrder.FromQuotation").Sources.Select(s => s.SourceDocumentType));
        Assert.Equal(["Purchasing.SupplierInvoice", "Purchasing.ImportCustomsDeclaration"], Behavior("GoodsReceipt.FromImport").Sources.Select(s => s.SourceDocumentType));
        var landed = Behavior("LandedCost.FromReceipts");
        Assert.All(landed.Sources, s => Assert.Equal((LinkLevel.Header, LinkMeasure.Amount), (s.Level, s.Measure)));
        Assert.Equal(["Purchasing.SupplierInvoice", "Purchasing.GoodsReceipt"], landed.Sources.Select(s => s.SourceDocumentType));
    }
}
