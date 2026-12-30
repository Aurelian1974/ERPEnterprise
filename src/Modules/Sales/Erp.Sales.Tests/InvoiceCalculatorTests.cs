using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>Calculele facturii (V5 regula 4, 3.1, 3.4, 3.7) si blocul de contare FacturaEmisa (V5 3.9).</summary>
public sealed class InvoiceCalculatorTests
{
    [Fact]
    [Trait("Criteriu", "02.03-V5-A1")]
    public void The_vat_summary_rounds_per_category_and_rate_and_gives_the_invoice_totals()
    {
        // Exemplul V5 5.1: 11 % pe 6.413,92 si 21 % pe 1.305,60, din linii cu valori de mai multe zecimale in suma.
        var lines = new[]
        {
            new InvoiceVatLine("S", 11m, 4000.10m, 4000.10m, null, null), new InvoiceVatLine("S", 11m, 2413.82m, 2413.82m, null, null),
            new InvoiceVatLine("S", 21m, 1305.60m, 1305.60m, null, null),
        };
        var summary = InvoiceCalculator.Summarize(lines, "RON", 1m, TestPrecision.Default);
        Assert.Equal([("S", 21m, 1305.60m, 274.18m), ("S", 11m, 6413.92m, 705.53m)],
            summary.Select(r => (r.Category, r.VatPercent, r.TaxableAmount, r.VatAmount)));
        var totals = InvoiceCalculator.Totals(summary);
        Assert.Equal((7719.52m, 979.71m, 8699.23m), (totals.NetAmount, totals.VatAmount, totals.TotalAmount));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A11")]
    public void A_foreign_currency_invoice_has_its_vat_in_lei_at_the_invoice_rate()
    {
        var summary = InvoiceCalculator.Summarize([new InvoiceVatLine("S", 21m, 1000m, 4975.30m, null, null)], "EUR", 4.9753m, TestPrecision.Default);
        var row = Assert.Single(summary);
        Assert.Equal((210m, 4975.30m, 1044.81m), (row.VatAmount, row.TaxableAmountRon, row.VatAmountRon));
    }

    [Fact]
    [Trait("Regula", "NET-14")]
    [Trait("Criteriu", "02.01-A10")]
    public void The_invoice_amounts_follow_the_company_rounding_mode()
    {
        // R108, varianta 1: TVA-ul de 0,125 lei e 0,13 cu jumatatea departe de zero (implicit) si 0,12 cu jumatatea la par.
        var even = TestPrecision.Default with { Rounding = MidpointRounding.ToEven };
        var line = new[] { new InvoiceVatLine("S", 25m, 0.50m, 0.50m, null, null) };
        Assert.Equal(0.13m, Assert.Single(InvoiceCalculator.Summarize(line, "RON", 1m, TestPrecision.Default)).VatAmount);
        Assert.Equal(0.12m, Assert.Single(InvoiceCalculator.Summarize(line, "RON", 1m, even)).VatAmount);
        Assert.Equal([0.12m, 0.38m], CreditCalculator.Split(0.50m, [1m, 3m], even));
        Assert.Equal([0.13m, 0.37m], CreditCalculator.Split(0.50m, [1m, 3m], TestPrecision.Default));
    }

    [Theory]
    [Trait("Criteriu", "02.03-V5-A9")]
    [InlineData("S", true, false, "DE", true, true, true, "K")]
    [InlineData("S", true, false, "DE", true, true, false, "S")]
    [InlineData("S", true, false, "US", false, false, false, "G")]
    [InlineData("S", false, false, "DE", true, true, true, "S")]
    [InlineData("S", true, true, "RO", false, true, true, "AE")]
    [InlineData("S", true, true, "RO", false, false, false, "S")]
    [InlineData("E", true, false, "RO", false, true, true, "E")]
    public void The_vat_category_follows_the_first_matching_rule(string rateCategory, bool goods, bool reverseCharge, string country, bool eu, bool vatPayer,
        bool vatCode, string expected) =>
        Assert.Equal(expected, InvoiceCalculator.Category(new VatCategoryInput(rateCategory, goods, reverseCharge, country, eu, vatPayer, vatCode)));

    [Fact]
    public void Due_dates_split_the_amount_by_the_template_and_the_last_one_takes_the_rounding()
    {
        var date = new DateOnly(2026, 12, 1);
        var dues = InvoiceCalculator.DueDates(date, 30, 1000m, [(33.3333m, 30), (33.3333m, 60), (33.3334m, 90)], TestPrecision.Default);
        Assert.Equal([(1, date.AddDays(30), 333.33m), (2, date.AddDays(60), 333.33m), (3, date.AddDays(90), 333.34m)],
            dues.Select(d => ((int)d.Seq, d.DueDate, d.Amount)));
        Assert.Equal(date.AddDays(90), InvoiceCalculator.LastDueDate(date, 30, dues));
        Assert.Equal([(1, date.AddDays(15), 1000m)], InvoiceCalculator.DueDates(date, 15, 1000m, null, TestPrecision.Default).Select(d => ((int)d.Seq, d.DueDate, d.Amount)));
        Assert.Empty(InvoiceCalculator.DueDates(date, 15, 0m, null, TestPrecision.Default));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A10")]
    public void The_einvoice_deadline_counts_working_days()
    {
        Assert.Equal(new DateOnly(2026, 12, 8), InvoiceCalculator.AddWorkingDays(new DateOnly(2026, 12, 1), 5));
        Assert.Equal(new DateOnly(2026, 12, 9), InvoiceCalculator.AddWorkingDays(new DateOnly(2026, 12, 1), 5, d => d == new DateOnly(2026, 12, 2)));
        // 1 Decembrie (marti) si Craciunul: termenul sare peste sarbatorile legale din calendar.
        var holidays = new HashSet<DateOnly> { new(2026, 12, 1), new(2026, 12, 25), new(2026, 12, 26) };
        Assert.Equal(new DateOnly(2026, 12, 2), InvoiceCalculator.AddWorkingDays(new DateOnly(2026, 11, 30), 1, holidays.Contains));
        Assert.Equal(new DateOnly(2026, 12, 28), InvoiceCalculator.AddWorkingDays(new DateOnly(2026, 12, 24), 1, holidays.Contains));
    }

    private static InvoiceContext Context(string country, bool eu, byte partnerType, bool foreign, IReadOnlyList<EInvoiceScopeRuleInfo>? rules) =>
        new(1, "Client", partnerType, null, country, eu, true, false, false, false, null, 60, 60, false, 5000m, 5, foreign, false, null, [], [], [], [], [], null, null,
            rules);

    [Fact]
    [Trait("Criteriu", "02.03-V5-A10")]
    public void The_einvoice_status_follows_the_rule_in_force_for_the_customer_type()
    {
        EInvoiceScopeRuleInfo[] rules =
        [
            new(1, 1, new DateOnly(2024, 1, 1), null, false),
            new(2, 1, new DateOnly(2025, 1, 1), null, false),
            new(3, 2, new DateOnly(2024, 1, 1), null, false),
            new(4, 2, new DateOnly(2024, 1, 1), null, false),
        ];
        var day = new DateOnly(2026, 12, 5);
        Assert.Equal(SalesEInvoiceStatus.ToSend, InvoiceCalculator.EInvoiceStatusAtValidation(Context("RO", true, 1, false, rules), day));
        Assert.Equal(SalesEInvoiceStatus.ToSend, InvoiceCalculator.EInvoiceStatusAtValidation(Context("RO", true, 4, false, rules), day));
        // Persoana fizica inainte de 2025: nicio regula in vigoare, factura nu se trimite.
        Assert.Equal(SalesEInvoiceStatus.NotSent, InvoiceCalculator.EInvoiceStatusAtValidation(Context("RO", true, 4, false, rules), new DateOnly(2024, 12, 31)));
        // Strainii (modul 2) urmeaza setarea EInvoiceForeignPartners.
        Assert.Equal(SalesEInvoiceStatus.NotSent, InvoiceCalculator.EInvoiceStatusAtValidation(Context("DE", true, 1, false, rules), day));
        Assert.Equal(SalesEInvoiceStatus.ToSend, InvoiceCalculator.EInvoiceStatusAtValidation(Context("DE", true, 1, true, rules), day));
        Assert.Equal(SalesEInvoiceStatus.ToSend, InvoiceCalculator.EInvoiceStatusAtValidation(Context("US", false, 1, true, rules), day));
        // Regula firmei (Mode 0 pentru persoanele juridice) are prioritate fata de cea livrata, chiar daca e mai veche.
        EInvoiceScopeRuleInfo[] withCompany = [.. rules, new(1, 0, new DateOnly(2023, 1, 1), null, true)];
        Assert.Equal(SalesEInvoiceStatus.NotSent, InvoiceCalculator.EInvoiceStatusAtValidation(Context("RO", true, 1, false, withCompany), day));
        // O regula expirata nu se mai aplica; fara reguli in context ramane vechea regula.
        EInvoiceScopeRuleInfo[] expired = [new(1, 1, new DateOnly(2024, 1, 1), new DateOnly(2025, 12, 31), false)];
        Assert.Equal(SalesEInvoiceStatus.NotSent, InvoiceCalculator.EInvoiceStatusAtValidation(Context("RO", true, 1, false, expired), day));
        Assert.Equal(SalesEInvoiceStatus.ToSend, InvoiceCalculator.EInvoiceStatusAtValidation(Context("RO", true, 1, false, null), day));
        Assert.Equal(SalesEInvoiceStatus.NotSent, InvoiceCalculator.EInvoiceStatusAtValidation(Context("DE", true, 1, false, null), day));
    }

    [Fact]
    public void Legal_mentions_list_the_exemption_texts_once_and_the_vat_on_collection_regime()
    {
        var summary = new[]
        {
            new InvoiceVatRow("K", 0m, 100m, 0m, 100m, 0m, "VATEX-EU-IC", "Scutit cu drept de deducere"),
            new InvoiceVatRow("S", 21m, 100m, 21m, 100m, 21m, null, null),
        };
        Assert.Equal("TVA la încasare; Scutit cu drept de deducere", InvoiceCalculator.LegalMentions(summary, true));
        Assert.Null(InvoiceCalculator.LegalMentions([summary[1]], false));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A1")]
    public void The_accounting_block_of_an_invoice_from_a_delivery_note_closes_418_and_moves_the_vat_from_4428_to_4427()
    {
        // Avizul: 100 buc × 10 = 1.000 + 210 TVA, contat 418 = 707 + 4428. Factura: 60 buc la 10 (600 + 126) plus un serviciu de 50 + 10,50.
        var note = Source(lineId: 7, qty: 100m, net: 1000m, vat: 210m);
        var invoice = Invoice(
        [
            Line(1, SalesInvoiceLineSource.DeliveryNote, 7, 60m, 600m, 126m),
            Line(2, SalesInvoiceLineSource.Manual, null, 1m, 50m, 10.50m),
        ], net: 650m, vat: 136.50m);
        var payload = InvoiceEvents.Accounting(invoice, new Dictionary<long, InvoiceDeliverySource> { [7] = note }, new Dictionary<int, string> { [1] = "S21" }, TestPrecision.Default);
        decimal Sum(string component) => payload.Components.Where(c => c.Component == component).Sum(c => c.AmountRon);
        Assert.Equal((786.50m, 600m, 126m, 50m, 136.50m), (Sum("Total"), Sum("DeliveredNet"), Sum("DeliveredVat"), Sum("Net"), Sum("Vat")));

        // Debit: 4111 (Total) + 4428 (DeliveredVat); credit: 418 (DeliveredNet + DeliveredVat) + 707 (Net) + 4427 (Vat): nota e echilibrata.
        Assert.Equal(Sum("Total") + Sum("DeliveredVat"), Sum("DeliveredNet") + Sum("DeliveredVat") + Sum("Net") + Sum("Vat"));
        Assert.All(payload.Components.Where(c => c.Component != "Total"), c => Assert.Equal("S21", c.VatRateCode));
        Assert.DoesNotContain("VatOnCollection", payload.Flags);

        // Articolele pentru D406 (02.02 C4.5b): cate unul pe linia facturii, cu varianta, cantitatea, unitatea, valoarea si TVA-ul in lei.
        Assert.Equal([(1, "V", 60m, "BUC", 600m, "S21", 126m), (2, "V", 1m, "BUC", 50m, "S21", 10.50m)],
            payload.Items!.Select(i => (i.LineNumber, i.ItemCode, i.Quantity, i.UomCode, i.AmountRon, i.VatRateCode, i.VatAmountRon)));
    }

    /// <summary>
    /// Doua coduri cu aceeasi categorie si acelasi procent au un rand in rezumat, dar fiecare cod are TVA-ul liniilor lui; restul de rotunjire e pe ultimul (R207).
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void Two_rate_codes_with_the_same_percent_get_each_the_vat_of_its_lines()
    {
        var invoice = Invoice([Line(1, SalesInvoiceLineSource.Manual, null, 1m, 100.02m, 21m), Line(2, SalesInvoiceLineSource.Manual, null, 1m, 50.02m, 10.50m) with { VatRateId = 2 }],
            net: 150.04m, vat: 31.51m);

        var payload = InvoiceEvents.Accounting(invoice, new Dictionary<long, InvoiceDeliverySource>(), new Dictionary<int, string> { [1] = "S21", [2] = "S21B" }, TestPrecision.Default);

        Assert.Equal([("S21", 21m, 21m), ("S21B", 21m, 10.51m)], payload.Components.Where(c => c.Component == "Vat").Select(c => (c.VatRateCode, c.VatRatePercent!.Value, c.AmountRon)));
        Assert.Equal([("S21", 21m, 100.02m), ("S21B", 21m, 50.02m)], payload.Components.Where(c => c.Component == "Net").Select(c => (c.VatRateCode, c.VatRatePercent!.Value, c.AmountRon)));
    }

    /// <summary>R160, R215: nota pe doua facturi are cate o parte pe factura; restul de rotunjire al TVA-ului notei ramane pe ultima, deci partile dau nota.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F3-3.7")]
    public void A_credit_note_over_two_invoices_is_split_by_the_invoice_of_its_lines()
    {
        static SalesInvoiceLineDto Of(long invoice, SalesInvoiceLineDto line) => line with { OriginalInvoiceId = invoice };
        var lines = new[]
        {
            Of(7, Line(1, SalesInvoiceLineSource.Manual, null, -1m, -10m, -2.10m) with { VatRateId = 2 }),
            Of(7, Line(2, SalesInvoiceLineSource.Manual, null, -1m, -100.02m, -21m)), Of(8, Line(3, SalesInvoiceLineSource.Manual, null, -1m, -50.02m, -10.50m)),
        };
        FacturaEmisa Issued(IReadOnlyList<SalesInvoiceLineDto> credited, decimal net, decimal vat)
        {
            var note = Invoice(credited, net, vat);
            return InvoiceEvents.Issued(note with { Header = note.Header with { IsReversal = true, CreditKind = SalesCreditKind.ValueDiscount } }, new Dictionary<long, InvoiceDeliverySource>(),
                new Dictionary<int, string> { [1] = "S21", [2] = "S21B" }, 1, Guid.Empty, TestPrecision.Default);
        }

        var evt = Issued(lines, -160.04m, -33.61m);

        Assert.Null(evt.ReversedInvoiceId);
        Assert.Equal([(7L, -133.12m, -23.10m), (8L, -60.53m, -10.51m)], evt.CreditedInvoices!.Select(p => (p.InvoiceId!.Value, p.TotalAmountRon, p.VatAmountRon)));
        Assert.Equal((evt.TotalAmount, evt.VatAmount), (evt.CreditedInvoices!.Sum(p => p.TotalAmount), evt.CreditedInvoices!.Sum(p => p.VatAmount)));
        Assert.Equal([("Discount", "S21B", -10m), ("Discount", "S21", -100.02m), ("Vat", "S21B", -2.10m), ("Vat", "S21", -21m)],
            evt.CreditedInvoices![0].Components!.Select(c => (c.Component, c.VatRateCode, c.AmountRon)));

        // Pe o singura factura: fara parti, cu factura in eveniment, ca pana acum.
        var single = Issued([lines[0], lines[1]], -110.02m, -23.10m);
        Assert.Equal((7L, null), (single.ReversedInvoiceId, single.CreditedInvoices));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V5-A1")]
    public void Invoices_of_parts_that_do_not_divide_exactly_close_418_to_the_cent()
    {
        // 3 bucati, 10,00 + 2,10 TVA: doua pe prima factura, in doua linii, a treia pe factura urmatoare.
        AccountingPayload Payload(decimal settled, params decimal[] quantities) => InvoiceEvents.Accounting(
            Invoice([.. quantities.Select((q, i) => Line((short)(i + 1), SalesInvoiceLineSource.DeliveryNote, 7, q, 3.33m * q, 0.70m * q))], 3.33m, 0.70m),
            new Dictionary<long, InvoiceDeliverySource> { [7] = Source(7, 3m, 10m, 2.10m, settled) }, new Dictionary<int, string> { [1] = "S21" }, TestPrecision.Default);
        var components = Payload(0m, 1m, 1m).Components.Concat(Payload(2m, 1m).Components).ToList();
        Assert.Equal([3.33m, 3.34m, 3.33m], components.Where(c => c.Component == "DeliveredNet").Select(c => c.AmountRon));
        Assert.Equal((10m, 2.10m), (components.Where(c => c.Component == "DeliveredNet").Sum(c => c.AmountRon), components.Where(c => c.Component == "DeliveredVat").Sum(c => c.AmountRon)));
    }

    [Theory]
    [InlineData(MidpointRounding.AwayFromZero)]
    [InlineData(MidpointRounding.ToEven)]
    [InlineData(MidpointRounding.ToZero)]
    [InlineData(MidpointRounding.ToPositiveInfinity)]
    public void The_parts_of_a_delivery_line_add_up_to_its_value_in_any_split(MidpointRounding rounding)
    {
        var amounts = TestPrecision.Default with { Rounding = rounding };
        foreach (var parts in new decimal[][] { [1m, 1m, 1m], [2m, 1m], [0.7m, 1.6m, 0.7m], [3m] })
        {
            var settled = 0m;
            var sum = 0m;
            foreach (var part in parts)
            {
                sum += DeliveredValue.Part(12.10m, 3m, settled, part, amounts);
                settled += part;
            }

            Assert.Equal(12.10m, sum);
        }
    }

    private static InvoiceDeliverySource Source(long lineId, decimal qty, decimal net, decimal vat, decimal settled = 0m) =>
        new(1, "AV-2026-000001", new DateOnly(2026, 12, 1), SalesDeliveryNoteStatus.Validated, false, false, 10, null, null, "RON", 1m, null, null, lineId, 1,
            null, null, 5, true, 1, qty, qty, null, net / qty, 0m, 1, 21m, net, vat, net, vat, null, 6m, null, qty - settled, settled);

    private static SalesInvoiceLineDto Line(short no, SalesInvoiceLineSource source, long? noteLine, decimal qty, decimal net, decimal vat) =>
        new(no, no, source, noteLine, noteLine is null ? null : 1, null, null, null, null, 5, "V", "Articol", true, 1, "BUC", qty, qty, null, net / qty, 0m, 1, 21m,
            "S", null, null, net, vat, net, vat, null, null, null, null, null, null, null);

    private static SalesInvoiceDetail Invoice(IReadOnlyList<SalesInvoiceLineDto> lines, decimal net, decimal vat) =>
        new(new SalesInvoiceHeaderDto(99, "FV-2026-000001", new DateOnly(2026, 12, 5), null, 1, "FV-AV", InvoiceBuilder.FromDeliveryNotesBehavior,
                SalesInvoiceKind.Standard, 10, "Client", "RO123", null, null, null, null, "RON", 1m, null, false, null, 30, null, new DateOnly(2027, 1, 4), null,
                null, null, null, null, null, net, vat, net + vat, 0m, net + vat, net, vat, net + vat, 0m, SalesEInvoiceStatus.ToSend, null,
                SalesInvoiceStatus.Validated, null, null, DateTime.UtcNow, "Test", null, [1]),
            lines, [new SalesInvoiceVatDto("S", 21m, net, vat, net, vat, null, null)], []);
}
