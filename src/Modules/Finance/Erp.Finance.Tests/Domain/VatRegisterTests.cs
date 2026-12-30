using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain.Declarations;

namespace Erp.Finance.Tests.Domain;

/// <summary>Registrul de TVA (02.02, C4 3.1, 3.2): cota si tipul de operatiune pentru livrari si achizitii.</summary>
public sealed class VatRegisterTests
{
    private static readonly VatRateInfo[] Rates =
    [
        new("S21", 21, "S", new(2025, 8, 1), null), new("R11", 11, "S", new(2025, 8, 1), null), new("S19", 19, "S", new(2017, 1, 1), new(2025, 7, 31)),
        new("Z0", 0, "Z", new(2017, 1, 1), null), new("E0", 0, "E", new(2017, 1, 1), null), new("AE", 0, "AE", new(2017, 1, 1), null),
        new("K0", 0, "K", new(2017, 1, 1), null), new("G0", 0, "G", new(2017, 1, 1), null),
    ];

    private static readonly DateOnly Day = new(2026, 10, 15);

    private static AccountingComponent C(string component, decimal amount, string? rate = null, string? itemType = null) =>
        new(component, amount, amount) { VatRateCode = rate, ItemType = itemType };

    [Fact]
    public void A_totals_invoice_gets_the_nearest_standard_rate_and_lines_with_rates_are_grouped()
    {
        Assert.Equal([new VatRow("L-S21", "S21", 21, 1000, 210)], VatRegister.Build(1, [], 1, [C("Total", 1210), C("Net", 1000), C("Vat", 210)], Day, Rates));
        Assert.Equal([new VatRow("A-S19", "S19", 19, 100, 19)], VatRegister.Build(2, [], 1, [C("Net", 100), C("Vat", 19)], new DateOnly(2025, 3, 1), Rates));
        var lines = VatRegister.Build(1, [], 1, [C("Net", 1000, "S21"), C("Vat", 210, "S21"), C("Net", 500, "R11"), C("Vat", 55, "R11"), C("Net", 300, "S21"), C("Vat", 63, "S21")], Day, Rates);
        Assert.Equal([new VatRow("L-S21", "S21", 21, 1300, 273), new VatRow("L-S11", "R11", 11, 500, 55)], lines);
    }

    /// <summary>
    /// Acelasi cod cu alt procent pe alta perioada (permis de nomenclator): nota de credit are in registru randul facturii ei, cu procentul de pe linie, nu pe cel
    /// de la data notei; altfel TVA-ul la incasare al notei nu si-ar gasi cota pe factura (F3 3.7, R207). Fara procent pe linie, ca pana acum.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void A_credit_note_keeps_the_percent_of_its_line_when_the_code_has_another_percent_at_its_date()
    {
        VatRateInfo[] rates = [new("S", 21, "S", new(2025, 8, 1), new(2026, 9, 30)), new("S", 23, "S", new(2026, 10, 1), null)];
        VatRow Row(DateOnly date, decimal sign, decimal? percent) => Assert.Single(VatRegister.Build(1, ["VatOnCollection"], 1,
            [C("Net", sign * 100, "S") with { VatRatePercent = percent }, C("Vat", sign * 21, "S") with { VatRatePercent = percent }], date, rates));

        var invoice = Row(new(2026, 9, 10), 1, 21);
        var note = Row(Day, -1, 21);
        Assert.Equal(("L-S21", "S", 21m), (invoice.OperationTypeCode, invoice.VatRateCode, invoice.VatRatePercent));
        Assert.Equal((invoice.OperationTypeCode, invoice.VatRateCode, invoice.VatRatePercent), (note.OperationTypeCode, note.VatRateCode, note.VatRatePercent));
        Assert.Equal("L-S23", Row(Day, -1, null).OperationTypeCode);
    }

    /// <summary>Nota pe mai multe facturi (R160): numai randul fara TVA isi imparte baza pe facturi, si numai cand partile il dau exact.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void The_row_without_vat_of_a_credit_note_is_split_by_its_invoices()
    {
        static IReadOnlyList<VatRow> Rows(params AccountingComponent[] components) => VatRegister.Build(1, ["VatOnCollection"], 1, components, Day, Rates);
        var rows = Rows(C("Net", -40, "S21"), C("Vat", -8.40m, "S21"), C("Net", -70, "E0"));
        (long?, IReadOnlyList<VatRow>)[] parts = [(1, Rows(C("Net", -40, "S21"), C("Vat", -8.40m, "S21"), C("Net", -20, "E0"))), (null, Rows(C("Net", -50, "E0")))];

        var split = VatRegister.WithCreditedBases(rows, parts);
        Assert.Null(split.Single(r => r.VatRateCode == "S21").CreditedBases);
        var exempt = split.Single(r => r.VatRateCode == "E0");
        Assert.Equal((-70m, 0m), (exempt.BaseRon, exempt.VatRon));
        Assert.Equal([new CreditedBase(1, -20), new CreditedBase(null, -50)], exempt.CreditedBases!);

        Assert.All(VatRegister.WithCreditedBases(rows, [parts[0]]), r => Assert.Null(r.CreditedBases));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A4")]
    public void Intra_community_export_and_reverse_charge_operations_are_recognised()
    {
        Assert.Equal("L-IC", VatRegister.Build(1, [], 2, [C("Net", 1000)], Day, Rates).Single().OperationTypeCode);
        Assert.Equal("L-EXP", VatRegister.Build(1, [], 3, [C("Net", 1000)], Day, Rates).Single().OperationTypeCode);
        Assert.Equal("A-IC-S", VatRegister.Build(2, ["ReverseCharge"], 2, [C("Net", 1000, itemType: "Service"), C("Vat", 210)], Day, Rates).Single().OperationTypeCode);
        Assert.Equal("A-IC-B", VatRegister.Build(2, ["ReverseCharge"], 2, [C("Net", 1000), C("Vat", 210)], Day, Rates).Single().OperationTypeCode);
        Assert.Equal("A-AE", VatRegister.Build(2, ["ReverseCharge"], 1, [C("Net", 1000), C("Vat", 210)], Day, Rates).Single().OperationTypeCode);
        Assert.Equal("A-IMP", VatRegister.Build(2, [], 3, [C("Net", 1000), C("Vat", 210)], Day, Rates).Single().OperationTypeCode);
        Assert.Equal("A-NOD", VatRegister.Build(2, [], 1, [C("Net", 50)], Day, Rates).Single().OperationTypeCode);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A1")]
    public void The_base_invoiced_from_delivery_notes_counts_in_the_register()
    {
        var rows = VatRegister.Build(1, [], 1, [C("Total", 1270.5m), C("DeliveredNet", 1000, "S21"), C("Net", 50, "S21"), C("DeliveredVat", 210, "S21"),
            C("Vat", 220.5m, "S21")], Day, Rates);
        Assert.Equal([new VatRow("L-S21", "S21", 21, 1050, 220.5m)], rows);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A5")]
    public void The_advance_counts_in_the_base_and_its_settlement_reduces_it()
    {
        // Factura de avans: baza 696 la 21 %; factura finala: 1.392 din aviz minus regularizarea de 696, deci 696 ramase in registru.
        Assert.Equal([new VatRow("L-S21", "S21", 21, 696, 146.16m)],
            VatRegister.Build(1, [], 1, [C("Total", 842.16m), C("Advance", 696, "S21"), C("Vat", 146.16m, "S21")], Day, Rates));
        Assert.Equal([new VatRow("L-S21", "S21", 21, 696, 146.16m)], VatRegister.Build(1, [], 1, [C("Total", 842.16m), C("DeliveredNet", 1392, "S21"),
            C("Advance", -696, "S21"), C("DeliveredVat", 292.32m, "S21"), C("Vat", 146.16m, "S21")], Day, Rates));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A2")]
    public void A_supplier_invoice_has_one_row_per_operation_type_and_rate_with_the_vat_really_deducted()
    {
        SupplierInvoiceVatLine[] lines = [new("A-S21", "S21", 21, 100, 21, 21), new("A-S21", "S21", 21, 100, 21, 10.5m), new("A-S11", "R11", 11, 100, 11, 11),
            new("A-NOD", "S21", 21, 100, 21, 0)];

        Assert.Equal(
        [
            new VatRow("A-S21", "S21", 21, 200, 42) { DeductibleVatRon = 31.5m, IsVatOnCollection = false },
            new VatRow("A-S11", "R11", 11, 100, 11) { DeductibleVatRon = 11, IsVatOnCollection = false },
            new VatRow("A-NOD", "S21", 21, 100, 21) { DeductibleVatRon = 0, IsVatOnCollection = false },
        ], VatRegister.FromSupplierInvoice(lines, ["Supplier"], Day, Rates));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public void Vat_on_collection_defers_only_the_vat_owed_to_the_supplier_and_deducted()
    {
        // Taxarea inversă (art. 282 alin. (6)) și rândul fără TVA dedus sunt exigibile la data facturii.
        var rows = VatRegister.FromSupplierInvoice([new("A-S21", "S21", 21, 100, 21, 10.5m), new("A-AE", "S21", 21, 100, 21, 21), new("A-NOD", "S21", 21, 100, 21, 0)],
            ["Supplier", "VatOnCollection"], Day, Rates);

        Assert.Equal([("A-S21", true), ("A-AE", false), ("A-NOD", false)], rows.Select(r => (r.OperationTypeCode, r.IsVatOnCollection!.Value)));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A3")]
    public void Vat_on_collection_defers_only_the_rows_with_vat_of_a_sales_invoice()
    {
        // Scutitul și taxarea inversă n-au TVA care să aștepte încasarea (art. 282 alin. (6)): sunt exigibile la data facturii.
        AccountingComponent[] components = [C("Total", 291), C("Net", 100, "S21"), C("Vat", 21, "S21"), C("Net", 50, "E0"), C("Net", 120, "AE")];

        Assert.Equal([("L-S21", true), ("L-E", false), ("L-AE", false)],
            VatRegister.Build(1, ["VatOnCollection"], 1, components, Day, Rates).Select(r => (r.OperationTypeCode, r.IsVatOnCollection!.Value)));
        Assert.All(VatRegister.Build(1, [], 1, components, Day, Rates), r => Assert.Null(r.IsVatOnCollection));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A4")]
    public void The_domestic_zero_rate_of_a_supplier_invoice_follows_the_category_of_its_rate()
    {
        var rows = VatRegister.FromSupplierInvoice([new("A-S0", "E0", 0, 100, 0, 0), new("A-S0", "AE", 0, 50, 0, 0), new("A-IMP", "S21", 21, 70, 0, 0)], [], Day, Rates);
        Assert.Equal([("A-NOD", 100m), ("A-AE", 50m), ("A-IMP", 70m)], rows.Select(r => (r.OperationTypeCode, r.BaseRon)));

        // Corecția unei perioade anterioare e pe rândul de regularizări, iar rândul cu tot 0 nu se scrie.
        Assert.Equal("A-REG", Assert.Single(VatRegister.FromSupplierInvoice([new("A-S21", "S21", 21, 100, 21, 21)], ["Regularization"], Day, Rates)).OperationTypeCode);
        Assert.Empty(VatRegister.FromSupplierInvoice([new("A-S21", "S21", 21, 0, 0, 0)], [], Day, Rates));
        // Avansul regularizat până la baza 0, cu o linie dedusă pe jumătate: rândul rămâne, pentru TVA-ul dedus.
        Assert.Equal(-10.5m, Assert.Single(VatRegister.FromSupplierInvoice([new("A-S21", "S21", 21, 0, 0, -10.5m)], [], Day, Rates)).DeductibleVatRon);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A2")]
    public void The_vat_of_a_supplier_invoice_is_checked_against_the_total_and_the_deducted_vat_of_the_entry()
    {
        AccountingComponent[] components = [C("Total", 342), C("GoodsReceived", 121), C("VatReceived", 21), C("Net", 110.5m), C("Vat", 10.5m), C("Net", 100), C("VatReverse", 21)];
        SupplierInvoiceVatLine[] lines = [new("A-S21", "S21", 21, 200, 42, 31.5m), new("A-AE", "S21", 21, 100, 21, 21)];

        Assert.Null(VatRegister.InvoiceTotalDifference(lines, components));
        Assert.Null(VatRegister.DeductedVatDifference(lines, components));
        Assert.Equal((340m, 342m), VatRegister.InvoiceTotalDifference([lines[0] with { BaseRon = 198 }, lines[1]], components));
        Assert.Equal((63m, 52.5m), VatRegister.DeductedVatDifference([lines[0] with { DeductibleVatRon = 42 }, lines[1]], components));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C4-A2")]
    public void The_deferred_import_vat_is_collected_and_deducted_and_the_vat_paid_at_customs_only_deducted()
    {
        SupplierInvoiceVatLine[] lines = [new("A-IMP-AM", "S21", 21, 1100, 231, 231), new("A-IMP-S21", "S21", 21, 1000, 210, 210), new("A-IMP-E", "E0", 0, 500, 0, 0)];
        Assert.Null(VatRegister.DeductedVatDifference(lines, [C("CustomsDuty", 100), C("CustomsVatDeferred", 231), C("CustomsVat", 210)]));
        Assert.Equal((441m, 231m), VatRegister.DeductedVatDifference(lines, [C("CustomsVatDeferred", 231)]));

        var rows = VatRegister.FromSupplierInvoice(lines, [], Day, Rates);
        Assert.Equal(["A-IMP-AM", "A-IMP-S21", "A-IMP-E"], rows.Select(r => r.OperationTypeCode));
        var result = D300.Compute([.. rows.Select(r => new VatSummaryRow(VatRegister.Purchases, r.OperationTypeCode, r.OperationTypeCode, r.BaseRon, r.VatRon,
            r.DeductibleVatRon!.Value))]);
        decimal Total(string column) => result.Lines.Single(l => l.RowCode == "TOTAL" && l.ColumnCode == column).Value;
        Assert.Equal((231m, 441m, 210m), (Total("COLLECTED"), Total("DEDUCTIBLE"), result.AmountRefundable));
    }
}
