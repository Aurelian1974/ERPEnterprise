using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Tests;

/// <summary>
/// Evenimentul FacturaFurnizorValidata la TVA la incasare (F3 3.7, A5 4.7; R131): devine exigibil la plata numai TVA-ul trecut pe 4428, adica partea
/// deductibila a serviciilor si TVA-ul marfii preluat de la receptie, nu partea nedeductibila, contata pe cheltuiala.
/// </summary>
public sealed class SupplierInvoiceEventTests
{
    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void The_vat_on_collection_of_the_event_is_the_vat_posted_on_the_pending_account_without_the_non_deductible_part()
    {
        // Serviciu 100 + 21 TVA, deductibil 50% (10,50 pe 4428, 10,50 pe cheltuiala); marfa 200 + 42 TVA, pus pe 4428 de receptie.
        var invoice = Invoice(true, Line(1, InvoiceLineKind.Service, 100m, 21m, 50m, 0m), Line(2, InvoiceLineKind.Goods, 200m, 42m, 100m, 42m));

        var evt = SupplierInvoiceRules.ToEvent(invoice, "FF-1", 1, Guid.NewGuid());

        Assert.Equal((63m, 52.5m), (evt.VatAmountRon, evt.VatOnCollectionAmountRon));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void Without_vat_on_collection_the_event_has_no_vat_on_collection_amount() =>
        Assert.Null(SupplierInvoiceRules.ToEvent(Invoice(false, Line(1, InvoiceLineKind.Service, 100m, 21m, 50m, 0m)), "FF-2", 1, Guid.NewGuid())
            .VatOnCollectionAmountRon);

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void A_credit_note_sends_the_deductible_vat_with_its_minus_sign()
    {
        var invoice = Invoice(true, Line(1, InvoiceLineKind.Service, -100m, -21m, 50m, 0m));
        invoice = invoice with { Header = invoice.Header with { DocKind = SupplierInvoiceKind.CreditNote } };

        var evt = SupplierInvoiceRules.ToEvent(invoice, "FF-3", 1, Guid.NewGuid());

        Assert.Equal((-21m, -10.5m), (evt.VatAmountRon, evt.VatOnCollectionAmountRon));
    }

    /// <summary>R160, R215: partile notei pe facturile liniilor, cu TVA-ul lor pe cota si cel de pe 4428; linia fara factura (scutita) are partea ei.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void A_credit_note_over_several_invoices_sends_one_part_for_each_of_them()
    {
        var note = Invoice(true, Line(1, InvoiceLineKind.Service, -100m, -21m, 50m, 0m) with { VatOperationType = "A-S21" },
            Line(2, InvoiceLineKind.Service, -40m, -8.40m, 100m, 0m) with { VatOperationType = "A-S21" },
            Line(3, InvoiceLineKind.Service, -10m, -2.10m, 100m, 0m) with { VatOperationType = "A-S21" }, Line(4, InvoiceLineKind.Service, -5m, 0m, 100m, 0m) with { VatOperationType = "A-NOD" });
        note = note with { Header = note.Header with { DocKind = SupplierInvoiceKind.CreditNote } };

        var evt = SupplierInvoiceRules.ToEvent(note, "FS-1", 1, Guid.NewGuid(), new Dictionary<long, long> { [1] = 70, [2] = 80, [3] = 70 });

        Assert.Null(evt.ReversedInvoiceId);
        Assert.Equal([(70L, -133.10m, -23.10m, -12.60m), (80L, -48.40m, -8.40m, -8.40m), (null, -5m, 0m, 0m)],
            evt.CreditedInvoices!.Select(p => (p.InvoiceId, p.TotalAmountRon, p.VatAmountRon, p.VatOnCollectionAmountRon!.Value)));
        Assert.Equal([new SupplierInvoiceVatLine("A-S21", "S", 21m, -110m, -23.10m, -12.60m)], evt.CreditedInvoices![0].VatLines!);
        Assert.Equal((evt.TotalAmountRon, evt.VatOnCollectionAmountRon), (evt.CreditedInvoices.Sum(p => p.TotalAmountRon), evt.CreditedInvoices.Sum(p => p.VatOnCollectionAmountRon)));

        // Pe o singura factura: factura in eveniment, fara parti.
        var single = SupplierInvoiceRules.ToEvent(note, "FS-2", 1, Guid.NewGuid(), new Dictionary<long, long> { [1] = 70, [2] = 70, [3] = 70, [4] = 70 });
        Assert.Equal((70L, null), (single.ReversedInvoiceId, single.CreditedInvoices));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void The_reverse_charge_vat_is_not_vat_on_collection() =>
        Assert.Equal(0m, SupplierInvoiceRules.ToEvent(Invoice(true, Line(1, InvoiceLineKind.Service, 100m, 21m, 100m, 0m) with { VatOperationType = "A-AE" }),
            "FF-4", 1, Guid.NewGuid()).VatOnCollectionAmountRon);

    [Fact]
    [Trait("Criteriu", "02.02-C4-A2")]
    public void The_event_carries_the_vat_by_operation_type_and_rate_with_the_vat_deducted_by_the_entry()
    {
        // Serviciu dedus 50% și marfă din recepție la aceeași cotă, plus o linie cu taxare inversă: baza e netul, TVA-ul dedus e cel din nota contabilă.
        var invoice = Invoice(false, Line(1, InvoiceLineKind.Service, 100m, 21m, 50m, 0m) with { VatOperationType = "A-S21" },
            Line(2, InvoiceLineKind.Goods, 200m, 42m, 100m, 40m) with { VatOperationType = "A-S21" },
            Line(3, InvoiceLineKind.Service, 100m, 21m, 100m, 0m) with { VatOperationType = "A-AE" });

        Assert.Equal([new SupplierInvoiceVatLine("A-S21", "S", 21m, 300m, 63m, 52.5m), new SupplierInvoiceVatLine("A-AE", "S", 21m, 100m, 21m, 21m)],
            SupplierInvoiceRules.ToEvent(invoice, "FF-6", 1, Guid.NewGuid()).VatLines!);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public void An_invoice_only_with_reverse_charge_is_not_marked_with_vat_on_collection()
    {
        var reverse = Line(1, InvoiceLineKind.Service, 100m, 21m, 100m, 0m) with { VatOperationType = "A-AE" };

        Assert.Equal(["Supplier", "ReverseCharge"], SupplierInvoiceRules.ToEvent(Invoice(true, reverse), "FF-7", 1, Guid.NewGuid()).Accounting!.Flags);
        // Factura mixtă rămâne la încasare: numai rândul ei cu taxare inversă e exigibil la data facturii.
        Assert.Equal(["Supplier", "VatOnCollection"], SupplierInvoiceRules.ToEvent(Invoice(true, reverse,
            Line(2, InvoiceLineKind.Service, 100m, 21m, 100m, 0m) with { VatOperationType = "A-S21" }), "FF-8", 1, Guid.NewGuid()).Accounting!.Flags);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F2-3.6")]
    public void The_event_carries_the_number_written_by_the_supplier_besides_the_internal_one()
    {
        var evt = SupplierInvoiceRules.ToEvent(Invoice(false, Line(1, InvoiceLineKind.Service, 100m, 21m, 100m, 0m)), "FF-5", 1, Guid.NewGuid());

        Assert.Equal(("FF-5", "F-1"), (evt.Number, evt.SupplierDocNo));
    }

    private static SupplierInvoiceDetail Invoice(bool vatOnCollection, params SupplierInvoiceLineDto[] lines)
    {
        decimal net = lines.Sum(l => l.NetAmountRon), vat = lines.Sum(l => l.VatAmountRon);
        var header = new SupplierInvoiceHeaderDto(1, SupplierInvoiceKind.Invoice, "FF-1", 1, "FF", TransactionMode.Manual, "Invoice", 7, "Furnizor", "F-1",
            new DateOnly(2026, 10, 5), null, new DateOnly(2026, 10, 5), "RON", 1m, null, vatOnCollection, false, 0, null, null, false, 0, 0, null,
            SupplierInvoiceStatus.Validated, net, vat, net + vat, net, vat, net + vat, null, null, null, null, null, null, null, []);
        return new SupplierInvoiceDetail(header, lines, [], [new InvoiceScheduleDto(1, new DateOnly(2026, 11, 4), net + vat)]);
    }

    private static SupplierInvoiceLineDto Line(short number, InvoiceLineKind kind, decimal net, decimal vat, decimal deductiblePct, decimal receiptVat) =>
        new(number, number, kind, number, $"V{number}", $"Articol {number}", number, kind == InvoiceLineKind.Goods, 1, "BUC", 1m, 1m, 1m, net, 0m, net, net, 1, "S",
            21m, "A", deductiblePct, vat, vat, receiptVat, null, null, null, null, null, null, null);
}
