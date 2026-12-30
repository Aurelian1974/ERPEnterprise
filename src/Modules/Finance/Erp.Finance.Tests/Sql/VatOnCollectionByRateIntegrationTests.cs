using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// TVA la incasare pe cote (F3 3.7, C4 3.1; R207): fiecare plata face exigibila aceeasi parte din baza si din TVA-ul fiecarei cote, nota de credit scade cota
/// liniei ei, iar factura stinsa nu lasa TVA pe 4428, oricine ar inchide-o. Dupa fiecare operatiune, 4428 al partenerului = neexigibilul partidelor. Baza proprie.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.02-F3-3.7")]
public sealed partial class VatOnCollectionByRateIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static long sequence = 975_000;
    private readonly HashSet<Guid> posted = [];

    public VatOnCollectionByRateIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.PartnerBalanceView, FinancePermissions.AllocationUndo, FinancePermissions.AllocationManage]);

    private sealed record RateLine(string Code, decimal Base, decimal Vat, decimal? Deductible = null);

    private sealed record Document(long Id, long Item, bool Customer, int Partner);

    /// <summary>Un rand exigibil al registrului de TVA, adunat pe cota: procentul, baza, TVA-ul si TVA-ul dedus (la client, TVA-ul).</summary>
    private sealed record Due(decimal Percent, decimal Base, decimal Vat, decimal Deductible);

    private static readonly RateLine Standard = new("S21", 100m, 21m);
    private static readonly RateLine Reduced = new("R11", 100m, 11m);
    private static readonly RateLine Exempt = new("E0", 50m, 0m);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_partial_payment_makes_the_same_part_of_the_base_and_vat_of_each_rate_due(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        await Settled(invoice, 32m);

        await Pay(invoice, 58m);

        Assert.Equal([new Due(11m, 25m, 2.75m, 2.75m), new Due(21m, 25m, 5.25m, 5.25m)], await DueByRate(invoice));
        await Settled(invoice, 24m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_takes_the_vat_of_the_rate_of_its_line(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        await Pay(invoice, 58m);

        var note = await Credit(invoice, Standard);
        Assert.Equal([new Due(11m, 25m, 2.75m, 2.75m)], await DueByRate(invoice, note));
        await Settled(invoice, 8.25m);

        await Pay(invoice, 53m);
        Assert.Equal([new Due(11m, 100m, 11m, 11m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_that_closes_the_invoice_leaves_no_vat_pending(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        await Pay(invoice, 121m);

        var note = await Credit(invoice, Reduced);

        Assert.Equal([new Due(21m, 100m, 21m, 21m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    /// <summary>Nota pe linia scutita nu are TVA de scazut, dar inchide factura: restul cotei cu TVA devine exigibil.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_on_the_exempt_line_that_closes_the_invoice_makes_the_rest_due(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Exempt);
        await Pay(invoice, 121m);
        Assert.Equal([new Due(21m, 70.76m, 14.86m, 14.86m)], await DueByRate(invoice));

        var note = await Credit(invoice, Exempt);

        Assert.Equal([(Day.AddDays(2), -50m, 0m)], await DueAtInvoiceDate(note));
        Assert.Equal([new Due(21m, 100m, 21m, 21m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_full_reversal_of_a_partly_paid_invoice_brings_every_rate_back_to_zero(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        await Pay(invoice, 58m);

        var note = await Credit(invoice, true, Standard, Reduced);

        Assert.Empty(await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_exempt_line_is_due_at_the_invoice_date_and_the_rates_follow_the_payments(bool customer)
    {
        // 121 + 111 + 50 scutit = 282, in trei transe de 94; ultima ia restul fiecarei cote.
        var invoice = await Invoice(customer, Standard, Reduced, Exempt);
        Assert.Equal([(Day, 50m, 0m)], await DueAtInvoiceDate(invoice));

        await Pay(invoice, 94m);
        Assert.Equal([new Due(11m, 33.33m, 3.67m, 3.67m), new Due(21m, 33.33m, 7m, 7m)], await DueByRate(invoice));
        await Settled(invoice, 21.33m);
        await Pay(invoice, 94m);
        Assert.Equal([new Due(11m, 66.67m, 7.34m, 7.34m), new Due(21m, 66.67m, 14m, 14m)], await DueByRate(invoice));
        await Pay(invoice, 94m);
        Assert.Equal([new Due(11m, 100m, 11m, 11m), new Due(21m, 100m, 21m, 21m)], await DueByRate(invoice));
        Assert.Equal([(Day, 50m, 0m)], await DueAtInvoiceDate(invoice));
        await Settled(invoice, 0m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_negative_invoice_not_marked_as_a_reversal_keeps_the_sign_of_its_base(bool customer)
    {
        var invoice = await Invoice(customer, new RateLine("S21", -50m, -10.5m));

        await Pay(invoice, 30.25m, refund: true);
        Assert.Equal([new Due(21m, -25m, -5.25m, -5.25m)], await DueByRate(invoice));
        await Settled(invoice, -5.25m);
        await Pay(invoice, 30.25m, refund: true);
        Assert.Equal([new Due(21m, -50m, -10.5m, -10.5m)], await DueByRate(invoice));
        await Settled(invoice, 0m);
    }

    /// <summary>Factura cu total 0 nu are incasare: TVA-ul ei, cu orice semn si pe orice cota, e exigibil la data facturii (cazul (c)).</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task A_zero_total_invoice_makes_the_vat_of_each_rate_due_at_its_date(bool customer, bool zeroVat)
    {
        // Linie 100 + 21 si avans -109,01 - 11,99 (TVA 9,01), sau avans -190,91 - 21 si 90,91 scutit (TVA 0, dar cotele nu).
        RateLine[] rates = zeroVat ? [Standard, new RateLine("R11", -190.91m, -21m), new RateLine("E0", 90.91m, 0m)] : [Standard, new RateLine("R11", -109.01m, -11.99m)];

        var invoice = await Invoice(customer, rates);

        Assert.Equal(0, invoice.Item);
        Assert.Equal(rates.Select(r => (Day, r.Base, r.Vat)).OrderBy(r => r.Base), (await DueAtInvoiceDate(invoice)).OrderBy(r => r.Item2));
        await Settled(invoice, 0m);
    }

    [Fact]
    public async Task The_vat_deducted_by_a_zero_total_supplier_invoice_is_due_at_its_date()
    {
        // Linie de 100 + 21 dedusa pe jumatate, avans de -100 - 21 dedus integral, aceeasi cota: baza si TVA-ul facturii 0, TVA-ul dedus -10,50.
        var invoice = await Invoice(false, new RateLine("S21", 100m, 21m, 10.5m), new RateLine("S21", -100m, -21m, -21m));

        Assert.Equal(0, invoice.Item);
        Assert.Equal((Day, -10.5m), await Query<(DateOnly, decimal)>("SELECT ExigibilityDate, DeductibleVatRon FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @Id",
            new { type = Type(false), invoice.Id }));
        await Settled(invoice, 0m);
    }

    /// <summary>Doua cote care dau impreuna TVA 0 (avansul regularizat pe alta cota): neexigibilul partidei e 0, dar cotele ei se incaseaza si se crediteaza separat.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_invoice_whose_rates_cancel_out_keeps_the_pending_vat_equal_to_the_account(bool customer)
    {
        var invoice = await Invoice(customer, Standard, new RateLine("R11", -190.91m, -21m), Exempt with { Base = 100m });
        await Settled(invoice, 0m);
        await Pay(invoice, 4.55m);
        Assert.Equal([new Due(11m, -95.56m, -10.51m, -10.51m), new Due(21m, 50.06m, 10.51m, 10.51m)], await DueByRate(invoice));
        await Settled(invoice, 0m);

        // Nota inchide factura (rest 4,54): 21% se anuleaza, iar restul de 11% devine exigibil.
        var note = await Credit(invoice, Standard);

        Assert.Equal([new Due(11m, -190.91m, -21m, -21m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    /// <summary>Doua linii de 21%, una dedusa pe jumatate: nota pe cealalta inchide factura, iar registrul are exact linia ramasa.</summary>
    [Fact]
    public async Task A_credit_note_on_a_line_with_other_deductibility_leaves_exactly_the_other_line()
    {
        var half = new RateLine("S21", 100m, 21m, 10.5m);
        var invoice = await Invoice(false, Standard, half);
        await Settled(invoice, 31.5m);
        await Pay(invoice, 121m);

        var note = await Credit(invoice, Standard);

        Assert.Equal([new Due(21m, 100m, 21m, 10.5m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    /// <summary>Plata desfacuta dupa nota: ce a facut exigibil se intoarce, cu partea notei cu tot, la data desfacerii; plata reluata ajunge la acelasi rezultat.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task An_undone_payment_leaves_the_vat_the_documents_would_have_without_it(bool customer, bool closing)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        var payment = await Pay(invoice, closing ? 121m : 58m);
        var note = await Credit(invoice, closing ? Reduced : Standard);
        var today = await Today();

        await Undo(invoice, payment);

        Assert.Empty(await DueByRate(invoice, note));
        await Settled(invoice, closing ? 21m : 11m);
        await GivenBackSince(today, invoice.Item, note.Item);

        await Pay(invoice, closing ? 121m : 111m);
        Assert.Equal([closing ? new Due(21m, 100m, 21m, 21m) : new Due(11m, 100m, 11m, 11m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    /// <summary>
    /// Plata desfacuta la data ei (linia de extras, ordinul de plata), dupa o nota si o plata mai noi: ziua platii ramane fara TVA exigibil, iar ce se schimba din
    /// cauza ei la nota si la plata de dupa ramane in zilele lor. 53 din 111 lei inseamna 47,75 + 5,25 la cota de 11%.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_payment_undone_at_its_own_date_leaves_the_later_documents_in_their_days(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        var payment = await Pay(invoice, 58m);
        var note = await Credit(invoice, Standard);
        await Pay(invoice, 53m, date: Day.AddDays(3));
        Assert.Equal([(Day.AddDays(1), 50m, 8m), (Day.AddDays(2), -25m, -5.25m), (Day.AddDays(3), 75m, 8.25m)], await DueByDate(invoice, note));

        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", payment, null, Day.AddDays(1), Ct);
            return true;
        });
        await PostExigible(invoice.Partner);

        Assert.Equal([(Day.AddDays(3), 47.75m, 5.25m)], await DueByDate(invoice, note));
        Assert.Equal([new Due(11m, 47.75m, 5.25m, 5.25m)], await DueByRate(invoice, note));
        await Settled(invoice, 5.75m);
    }

    /// <summary>
    /// Plata mai veche decat factura (incasata in avans si luata de factura la inregistrare), desfacuta la data ei: TVA-ul adus de ea era exigibil la data facturii,
    /// deci tot acolo se intoarce, nu in luna platii. La fel la partida fara randuri pe cote, desfacuta cu o data dinaintea alocarii.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task A_payment_older_than_the_invoice_undone_at_its_own_date_gives_the_vat_back_at_the_date_it_was_due(bool customer, bool proportional)
    {
        var partner = await NewPartner(name: Unique("Partener cu avansuri "));
        var before = Day.AddDays(-15);
        var advance = proportional ? 0 : await Pay(new Document(0, 0, customer, partner), 58m, targets: [], date: before);
        var invoice = await Register(customer, partner, null, false, [Standard, Reduced], proportional: proportional);
        var payment = proportional ? await Pay(invoice, 58m, date: Day) : advance;
        await Pay(invoice, 53m, date: Day.AddDays(1));
        Assert.Equal((Day, 50m, 8m), (await DueByDate(invoice))[0]);

        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", payment, null, before, Ct);
            return true;
        });
        await PostExigible(partner);

        Assert.Equal(Day.AddDays(1), Assert.Single(await DueByDate(invoice)).Item1);
        await Settled(invoice, 32m - 7.31m);
    }

    /// <summary>Nota inregistrata dupa desfacerea unei plati, dar cu data dinaintea desfacerii: ramane la data ei, dupa plata care o mai priveste.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_after_an_undone_payment_keeps_its_own_date(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        await Pay(invoice, 58m);
        await Undo(invoice, await Pay(invoice, 58m, date: Day.AddDays(4)));

        var note = await Credit(invoice, Standard);

        Assert.Equal([(Day.AddDays(2), -25m, -5.25m)], await DueByDate(note));
        await Settled(invoice, 8.25m);
    }

    /// <summary>Alocarea notei desfacuta: factura e din nou deschisa, deci restul facut exigibil la inchidere asteapta iar incasarea.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_undone_allocation_of_the_closing_credit_note_defers_the_rest_again(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        await Pay(invoice, 121m);
        var note = await Credit(invoice, Reduced);

        await Undo(invoice, note.Id, note.Item);
        Assert.Equal([new Due(21m, 52.16m, 10.95m, 10.95m)], await DueByRate(invoice, note));
        await Settled(invoice, 10.05m);

        await Pay(invoice, 111m);
        Assert.Equal([new Due(21m, 100m, 21m, 21m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    /// <summary>Nota care corecteaza cota (-100 la 21%, +100 la 11%): TVA-ul cotei noi asteapta incasarea, pe randul notei.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_that_corrects_the_rate_defers_the_vat_of_the_new_rate(bool customer)
    {
        var invoice = await Invoice(customer, Standard);
        var note = await Credit(invoice, Standard, new RateLine("R11", -100m, -11m));
        Assert.Empty(await DueByRate(invoice, note));
        await Settled(invoice, 11m);

        await Pay(invoice, 111m);

        Assert.Equal([new Due(11m, 100m, 11m, 11m)], await DueByRate(note));
        Assert.Empty(await DueByRate(invoice));
        await Settled(invoice, 0m);
    }

    /// <summary>Stornarea unei note de credit nu are factura din care sa scada: TVA-ul ei e exigibil la data ei, ca pana acum (F3 3.7).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_reversal_of_a_credit_note_makes_its_vat_due_at_its_date(bool customer)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        var note = await Credit(invoice, Standard);
        await Settled(invoice, 11m);

        var back = await Credit(note, Standard with { Base = -100m, Vat = -21m });

        Assert.Equal([new Due(21m, 100m, 21m, 21m)], await DueByRate(back));
        Assert.Empty(await DueByRate(invoice, note));
        await Settled(invoice, 11m);
    }

    /// <summary>O plata pe doua facturi si doua plati vechi luate de factura noua: cate un eveniment pe alocare si document, fiecare cu partea lui.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_payment_over_two_invoices_and_two_payments_over_one_invoice_make_due_the_part_of_each(bool customer)
    {
        var first = await Invoice(customer, Standard, Reduced);
        var second = await Register(customer, first.Partner, null, false, [Standard, Reduced]);
        await Pay(first, 290m, targets: [first.Item, second.Item]);
        Assert.Equal([new Due(11m, 100m, 11m, 11m), new Due(21m, 100m, 21m, 21m)], await DueByRate(first));
        Assert.Equal([new Due(11m, 25m, 2.75m, 2.75m), new Due(21m, 25m, 5.25m, 5.25m)], await DueByRate(second));
        await Settled(second, 24m);

        // Partener nou, cu 58 si 53 incasati inainte: factura ii ia pe amandoi la inregistrare (FIFO).
        var partner = await NewPartner(name: Unique("Partener cu avansuri "));
        await Pay(new Document(0, 0, customer, partner), 58m, targets: []);
        await Pay(new Document(0, 0, customer, partner), 53m, targets: []);
        var invoice = await Register(customer, partner, null, false, [Standard, Reduced]);
        Assert.Equal([5.25m + 2.75m, 7.31m], (await Exigible(partner, all: true)).Select(e => e.VatAmountRon));
        Assert.All(await Exigible(partner, all: true), e => Assert.Equal(e.VatAmountRon, e.Components!.Sum(c => c.DeductibleVatRon)));
        await Settled(invoice, 32m - 8m - 7.31m);
    }

    /// <summary>
    /// Partida fara randuri pe cote (de dinainte de R207) ramane proportionala pana la inchidere, cu nota si desfacerea ei: la client baza se imparte dupa TVA,
    /// randul scutit asteapta incasarea, iar la furnizor randurile au aceeasi parte (R209).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_open_item_without_rates_stays_proportional_until_it_is_closed(bool customer)
    {
        var invoice = await Register(customer, null, null, false, [Standard, Reduced], proportional: true);
        var payment = await Pay(invoice, 58m);
        Due[] quarter = customer ? [new Due(11m, 17.19m, 2.75m, 2.75m), new Due(21m, 32.81m, 5.25m, 5.25m)]
            : [new Due(11m, 25m, 2.75m, 2.75m), new Due(21m, 25m, 5.25m, 5.25m)];
        Assert.Equal(quarter, await DueByRate(invoice));

        await Undo(invoice, payment);
        Assert.Empty(await DueByRate(invoice));
        await Pay(invoice, 58m);
        var note = await Credit(invoice, Standard);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.OpenItemVat WHERE OpenItemId IN @items", new { items = new[] { invoice.Item, note.Item } }));
        // Nota scade din tot neexigibilul (24 lei), nu din al cotei ei: nimic exigibil la data ei.
        Assert.Equal(quarter, await DueByRate(invoice, note));
        await Settled(invoice, 3m);

        await Pay(invoice, 53m);
        await Settled(invoice, 0m);
        Assert.Equal((100m, 11m), ((await DueByRate(invoice, note)).Sum(d => d.Base), (await DueByRate(invoice, note)).Sum(d => d.Vat)));

        if (customer)
        {
            var exempt = await Register(true, null, null, false, [Standard, Exempt], proportional: true);
            Assert.Empty(await DueAtInvoiceDate(exempt));
            await Pay(exempt, 171m);
            Assert.Equal(150m, (await DueByRate(exempt)).Sum(d => d.Base));
        }
    }

    /// <summary>
    /// Nota fara TVA pe o factura de dinainte de R207: baza ei se scade o singura data, la inchiderea facturii, nu si la data notei. Documentele: 100 + 21 si 50
    /// scutit, minus 50 scutit sau minus 40 + 8,40 si 50 scutit; la fel si cand nota se conteaza inainte sa aiba partida.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_credit_note_with_an_exempt_line_on_an_open_item_without_rates_lowers_the_base_only_once(bool withVat, bool postedFirst)
    {
        var invoice = await Register(true, null, null, false, [Standard, Exempt], proportional: true);
        RateLine[] credited = withVat ? [new RateLine("S21", 40m, 8.40m), Exempt] : [Exempt];
        var note = await Credit(invoice, false, credited, null, postedFirst: postedFirst);
        Assert.Empty(await DueAtInvoiceDate(note));

        await Pay(invoice, withVat ? 72.60m : 121m);

        var due = await DueByRate(invoice, note);
        Assert.Equal(withVat ? (60m, 12.60m) : (100m, 21m), (due.Sum(d => d.Base), due.Sum(d => d.Vat)));
        await Settled(invoice, 0m);
    }

    /// <summary>
    /// Nota fara TVA dupa incasarea unei facturi de dinainte de R207: baza care depaseste ce mai asteapta incasarea se scade la data notei, deci registrul ramane
    /// cat documentele (100 lei). Incasate 121 din 171: exigibili 106,14, raman 43,86, deci din cei 50 ai notei se scad acum 6,14. La factura cu randuri pe cote
    /// randul notei e exigibil singur, la data ei, fara alt eveniment.
    /// </summary>
    [Theory]
    [InlineData(171, 50, false)]
    [InlineData(171, 50, true)]
    [InlineData(121, 6.14, false)]
    public async Task A_credit_note_without_vat_after_the_payment_of_an_open_item_without_rates_lowers_the_base_at_its_date(int collected, decimal lowered, bool postedFirst)
    {
        var invoice = await Register(true, null, null, false, [Standard, Exempt], proportional: true);
        await Pay(invoice, collected);
        var note = await Credit(invoice, false, [Exempt], null, postedFirst: postedFirst);

        Assert.Empty(await DueAtInvoiceDate(note));
        Assert.Equal([(Day.AddDays(2), -lowered, 0m)], await DueByDate(note));
        Assert.Equal(100m, (await DueByRate(invoice, note)).Sum(d => d.Base));

        var byRate = await Invoice(true, Standard);
        await Pay(byRate, 121m);
        var other = await Credit(byRate, Exempt);
        Assert.Equal([(Day.AddDays(2), -50m, 0m)], await DueAtInvoiceDate(other));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.VatCashEntry WHERE OpenItemId = @Item", new { other.Item }));
    }

    /// <summary>
    /// R161: factura de dinainte de R207, de 200 + 42, platita integral, cu nota de 100 + 21 (−21 exigibil la data ei). Plata desfacuta intoarce si partea notei:
    /// exigibil 0, neexigibil 21, nu −21 si 42. La fel cu doua note, din care numai a doua trecuse de neexigibilul ramas dupa o plata partiala. Desfacerea cu data
    /// platii, dinaintea notei, nu lasa nimic in nicio zi; plata reluata inchide factura cu exact documentele.
    /// </summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    public async Task An_undone_payment_gives_back_what_the_credit_notes_of_an_open_item_without_rates_had_made_due(bool customer, bool atPaymentDate, bool twoNotes)
    {
        var invoice = await Register(customer, null, null, false, [new RateLine("S21", 200m, 42m)], proportional: true);
        var payment = await Pay(invoice, twoNotes ? 121m : 242m);
        List<Document> documents = [invoice, await Credit(invoice, new RateLine("S21", 100m, 21m))];
        if (twoNotes)
        {
            documents.Add(await Credit(invoice, new RateLine("S21", 50m, 10.50m)));
        }

        var left = twoNotes ? 10.50m : 21m;
        Assert.Contains((Day.AddDays(2), -left * 100m / 21m, -left), await DueByDate([.. documents]));

        if (atPaymentDate)
        {
            await InTransaction(async sp =>
            {
                await sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", payment, null, Day.AddDays(1), Ct);
                return true;
            });
            await PostExigible(invoice.Partner);
        }
        else
        {
            var today = await Today();
            await Undo(invoice, payment);
            await GivenBackSince(today, invoice.Item, documents[^1].Item);
        }

        Assert.Empty(await DueByRate([.. documents]));
        await Settled(invoice, left);
        // Fisa partenerului socoteste neexigibilul partidei cu alta interogare.
        var item = (await Send(new GetOpenItems(invoice.Partner, customer ? PartnerRole.Customer : PartnerRole.Supplier))).Single(o => o.OpenItemId == invoice.Item);
        Assert.Equal(left, TextDecimal.Parse(item.VatNonExigibleRon));
        if (atPaymentDate)
        {
            Assert.Empty(await DueByDate([.. documents]));
        }

        await Pay(invoice, left * 121m / 21m);
        Assert.Equal([new Due(21m, left * 100m / 21m, left, left)], await DueByRate([.. documents]));
        await Settled(invoice, 0m);
    }

    /// <summary>
    /// R161: doua plati desfacute pe rand, a doua la data ei, dinaintea notei (linia de extras): ce mai avea nota exigibil se intoarce in ziua ei, nu in cea a
    /// primei desfaceri. 181,50 + 60,50 aduc 31,50 + 10,50 exigibil.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_undone_payment_gives_the_vat_of_the_note_back_in_the_day_of_the_note_not_of_the_first_undoing(bool customer)
    {
        var invoice = await Register(customer, null, null, false, [new RateLine("S21", 200m, 42m)], proportional: true);
        var first = await Pay(invoice, 181.50m);
        var second = await Pay(invoice, 60.50m);
        var note = await Credit(invoice, Standard);
        await Undo(invoice, second);
        Assert.Equal([new Due(21m, 100m, 21m, 21m)], await DueByRate(invoice, note));

        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<ISettlementService>().ReversePaymentAsync(Database.CompanyId, "Finance.CashDocument", first, null, Day.AddDays(1), Ct);
            return true;
        });
        await PostExigible(invoice.Partner);

        Assert.Equal([(Day.AddDays(1), 50m, 10.50m), (Day.AddDays(2), -50m, -10.50m)], await DueByDate(invoice, note));
        await Settled(invoice, 21m);
    }

    /// <summary>
    /// Plata desfacuta inainte de R161 a lasat pe prima nota −21 exigibil, desi neexigibilul il acoperea: nota noua il gaseste liber, ca inainte, deci nu mai face si
    /// ea nimic exigibil, iar documentele se inchid cu 0. Desfacerea alocarii notei noi nu ii da primei note cei 21 luati de a doua, iar desfacerea unei parti din
    /// plata ii intoarce numai cat a crescut neexigibilul.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_note_after_a_payment_undone_before_the_update_takes_the_vat_the_first_note_left_pending(bool customer)
    {
        var invoice = await Register(customer, null, null, false, [new RateLine("S21", 200m, 42m)], proportional: true);
        await Pay(invoice, 60.50m);
        var half = await Pay(invoice, 60.50m);
        var payment = await Pay(invoice, 121m);
        var note = await Credit(invoice, Standard);
        await Undo(invoice, payment);
        Assert.Equal(1, await Query<int>("DELETE FROM fin.VatCashEntry WHERE OpenItemId = @Item AND IsReversal = 1; SELECT @@ROWCOUNT;", new { note.Item }));

        var second = await Credit(invoice, Standard);

        Assert.Equal((21m, -21m, 0m), await DueVat());

        await Undo(invoice, 0, second.Item);
        Assert.Equal((21m, -21m, 0m), await DueVat());

        await Undo(invoice, half);
        Assert.Equal((10.50m, -10.50m, 0m), await DueVat());

        // TVA-ul exigibil al facturii si al celor doua note.
        Task<(decimal, decimal, decimal)> DueVat() => Query<(decimal, decimal, decimal)>("""
            SELECT SUM(CASE WHEN OpenItemId = @invoice THEN VatAmountRon ELSE 0 END), SUM(CASE WHEN OpenItemId = @first THEN VatAmountRon ELSE 0 END),
                SUM(CASE WHEN OpenItemId = @last THEN VatAmountRon ELSE 0 END)
            FROM fin.VatCashEntry WHERE OpenItemId IN (@invoice, @first, @last)
            """, new { invoice = invoice.Item, first = note.Item, last = second.Item });
    }

    /// <summary>R161: la fel baza scazuta de nota fara TVA a facturii incasate (R207).</summary>
    [Fact]
    public async Task An_undone_payment_gives_back_the_base_lowered_by_a_credit_note_without_vat()
    {
        var invoice = await Register(true, null, null, false, [Standard, Exempt], proportional: true);
        var payment = await Pay(invoice, 171m);
        var note = await Credit(invoice, Exempt);
        Assert.Contains((Day.AddDays(2), -50m, 0m), await DueByDate(invoice, note));
        var today = await Today();

        await Undo(invoice, payment);
        Assert.Empty(await DueByRate(invoice, note));
        await GivenBackSince(today, invoice.Item, note.Item);

        await Pay(invoice, 171m);
        Assert.Equal((100m, 21m), ((await DueByRate(invoice, note)).Sum(d => d.Base), (await DueByRate(invoice, note)).Sum(d => d.Vat)));
        await Settled(invoice, 0m);
    }

    /// <summary>
    /// Factura integral scutita: cea noua e exigibila la data ei, deci si nota partiala; la cea de dinainte de R207 randul a ramas amanat in registru, deci ramane
    /// si al notei, altfel in declaratie ar intra numai baza cu minus.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_credit_note_of_an_exempt_invoice_is_due_only_if_the_invoice_was(bool registeredBefore, bool postedFirst)
    {
        var invoice = await Invoice(true, Exempt);
        Assert.Equal([(Day, 50m, 0m)], await DueAtInvoiceDate(invoice));
        if (registeredBefore)
        {
            Assert.Equal(1, await InTransaction(sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                return session.Connection.ExecuteAsync("""
                    UPDATE fin.VatEntry SET ExigibilityDate = NULL, PeriodYear = NULL, PeriodMonth = NULL, IsVatOnCollection = 1
                    WHERE SourceDocumentType = @type AND SourceDocumentId = @Id
                    """, new { type = Type(true), invoice.Id }, session.Transaction);
            }));
        }

        var note = await Credit(invoice, false, [Exempt with { Base = 20m }], null, postedFirst: postedFirst);

        Assert.Equal(registeredBefore ? [] : [(Day.AddDays(2), -20m, 0m)], await DueAtInvoiceDate(note));
        await Pay(invoice, 30m);
        Assert.Empty(await DueByDate(invoice, note));
    }

    /// <summary>
    /// Documentul fara niciun rand amanat in registru (factura ignorata in „De contat”): partea exigibila se conteaza, dar nu are rand in registru (C4 3.1).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_due_part_of_a_document_that_has_no_rows_in_the_register_is_posted_without_one(bool customer)
    {
        await CenterForIncomeAndExpense();
        var id = Interlocked.Increment(ref sequence);
        var evt = new TvaLaIncasareExigibil(0, Type(customer), id, (byte)(customer ? 1 : 2), Day, 10m, 2.1m, false)
        {
            PartnerId = await NewPartner(name: Unique("Partener ignorat ")),
            Components = [new SupplierInvoiceVatLine(customer ? "L-S21" : "A-S21", "S21", 21m, 10m, 2.1m, 2.1m)],
        };

        var outcome = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId }, Ct));

        Assert.True(outcome.Posted, outcome.Details);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId = @id", new { type = Type(customer), id }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_due_part_with_a_rate_missing_from_the_register_is_refused_and_not_posted(bool customer)
    {
        var invoice = await Invoice(customer, Standard);
        var evt = new TvaLaIncasareExigibil(invoice.Item, Type(customer), invoice.Id, (byte)(customer ? 1 : 2), Day, 10m, 0.9m, false)
        {
            PartnerId = invoice.Partner, Components = [new SupplierInvoiceVatLine(customer ? "L-S9" : "A-S9", "R9", 9m, 10m, 0.9m, 0.9m)],
        };

        var refused = await Assert.ThrowsAsync<SqlException>(() => InTransaction(sp =>
            sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId }, Ct)));

        Assert.Equal(51866, refused.Number);
        Assert.Empty(await DueByRate(invoice));
        await Settled(invoice, 21m);
    }

    /// <summary>Nota de credit si plata aceleiasi facturi, deodata, in orice ordine: a doua asteapta si socoteste cu ce a scris prima.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_payment_and_a_credit_note_on_the_same_invoice_wait_for_each_other(bool customer, bool noteFirst)
    {
        var invoice = await Invoice(customer, Standard, Reduced);
        Document? note = null;
        Task second = Task.CompletedTask;
        async Task WaitsFor(IServiceProvider sp)
        {
            var session = sp.GetRequiredService<IDbSession>();
            for (var turn = 0; turn < 600 && !second.IsCompleted && await session.Connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID", transaction: session.Transaction) == 0; turn++)
            {
                await Task.Delay(50, Ct);
            }

            Assert.False(second.IsCompleted, "a doua operațiune nu a așteptat factura blocată de prima");
        }

        if (noteFirst)
        {
            note = await Credit(invoice, false, [Standard], sp =>
            {
                second = Pay(invoice, 111m, post: false);
                return WaitsFor(sp);
            });
            await second;
        }
        else
        {
            var credit = Task.FromResult(invoice);
            await Pay(invoice, 58m, post: false, beforeCommit: sp =>
            {
                second = credit = Credit(invoice, false, [Standard], null, post: false);
                return WaitsFor(sp);
            });
            note = await credit;
            await PostExigible(invoice.Partner);
            Assert.Equal([new Due(11m, 25m, 2.75m, 2.75m)], await DueByRate(invoice, note));
            await Pay(invoice, 53m, post: false);
        }

        await PostExigible(invoice.Partner);
        Assert.Equal([new Due(11m, 100m, 11m, 11m)], await DueByRate(invoice, note));
        await Settled(invoice, 0m);
    }

    /// <summary>Procedurile starii si ale scrierii cer tranzactia documentului, iar scrierea, partida si alocarea firmei (SP-03, SP-25).</summary>
    [Fact]
    public async Task The_procedures_refuse_a_call_without_a_transaction_or_with_records_of_another_company()
    {
        var invoice = await Invoice(true, Standard);
        await Pay(invoice, 21m);
        var allocation = await Query<long>("SELECT Id FROM fin.Allocation WHERE DebitOpenItemId = @Item", new { invoice.Item });
        async Task<int> Refused(string sql, object parameters, bool transaction)
        {
            await using var connection = new SqlConnection(Database.ConnectionString);
            await connection.OpenAsync(Ct);
            await using var open = transaction ? await connection.BeginTransactionAsync(Ct) : null;
            return (await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(sql, parameters, open))).Number;
        }

        static SqlMapper.ICustomQueryParameter Rows(long item, long? allocation) => Tvp.Create(("RowNo", typeof(int)), ("OpenItemId", typeof(long)), ("AllocationId", typeof(long)),
                ("ExigibilityDate", typeof(DateTime)), ("IsReversal", typeof(bool)), ("OperationTypeCode", typeof(string)), ("VatRateCode", typeof(string)),
                ("VatRatePercent", typeof(decimal)), ("BaseRon", typeof(decimal)), ("VatRon", typeof(decimal)), ("VatOnCollectionRon", typeof(decimal)))
            .AddRow(1, item, allocation, Day, false, "L-S21", "S21", 21m, 1m, 0.21m, 0.21m).AsTableValuedParameter("fin.VatCashEntryList");
        const string state = "EXEC fin.usp_OpenItemVat_State @CompanyId = @CompanyId, @OpenItemIds = @ids;";
        const string write = "EXEC fin.usp_VatCashEntry_Write @CompanyId = @CompanyId, @Rows = @rows, @UserId = 1;";

        Assert.Equal(51424, await Refused(state, new { Database.CompanyId, ids = Tvp.Ids([invoice.Item], "core.BigIdList") }, false));
        Assert.Equal(51424, await Refused(write, new { Database.CompanyId, rows = Rows(invoice.Item, null) }, false));
        Assert.Equal(51021, await Refused(write, new { CompanyId = -1, rows = Rows(invoice.Item, null) }, true));
        // Alocarea exista, dar in alta firma (mutata numai in tranzactia apelului, anulata la refuz).
        Assert.Equal(51021, await Refused("UPDATE fin.Allocation SET CompanyId = @OtherCompanyId WHERE Id = @allocation; " + write,
            new { Database.CompanyId, Database.OtherCompanyId, allocation, rows = Rows(invoice.Item, allocation) }, true));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.VatCashEntry WHERE OpenItemId = @Item", new { invoice.Item }));

        // La fel la partida fara randuri pe cote, cu nota ei (R161).
        var old = await Register(true, null, null, false, [Standard], proportional: true);
        await Pay(old, 121m);
        var note = await Credit(old, Standard);
        var ofOld = await Query<long>("SELECT Id FROM fin.Allocation WHERE DebitOpenItemId = @Item", new { old.Item });
        const string notes = "EXEC fin.usp_OpenItemVat_ProportionalNotes @CompanyId = @CompanyId, @OpenItemIds = @ids;";
        const string writeNote = "EXEC fin.usp_VatCashEntry_CreditNoteWrite @CompanyId = @CompanyId, @CreditNoteId = @Item, @BaseAmountRon = 100, @VatAmountRon = 21, @UserId = 1, "
            + "@AllocationId = @ofOld, @UndoneOn = '2026-10-10';";
        Assert.Equal(51424, await Refused(notes, new { Database.CompanyId, ids = Tvp.Ids([old.Item], "core.BigIdList") }, false));
        Assert.Equal(51424, await Refused(writeNote, new { Database.CompanyId, note.Item, ofOld }, false));
        Assert.Equal(51021, await Refused("UPDATE fin.Allocation SET CompanyId = @OtherCompanyId WHERE Id = @ofOld; " + writeNote,
            new { Database.CompanyId, Database.OtherCompanyId, note.Item, ofOld }, true));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.VatCashEntry WHERE OpenItemId = @Item", new { note.Item }));

        // Starea unei partide a altei firme e goala, desi partida exista.
        await InTransaction(async sp =>
        {
            var settlement = sp.GetRequiredService<ISettlementStore>();
            Assert.Equal(invoice.Item, Assert.Single(await settlement.CollectionVatStateAsync(Database.CompanyId, [invoice.Item], Ct)).Invoice.Document.OpenItemId);
            Assert.Empty(await settlement.CollectionVatStateAsync(Database.OtherCompanyId, [invoice.Item], Ct));
            Assert.Equal(note.Item, Assert.Single(await settlement.ProportionalNotesAsync(Database.CompanyId, [old.Item], Ct)).Id);
            Assert.Empty(await settlement.ProportionalNotesAsync(Database.OtherCompanyId, [old.Item], Ct));
            return true;
        });
    }

    private Task<Document> Invoice(bool customer, params RateLine[] rates) => Register(customer, null, null, false, rates);

    /// <summary>Nota de credit a facturii, cu semn schimbat fata de liniile date.</summary>
    private Task<Document> Credit(Document invoice, params RateLine[] rates) => Credit(invoice, false, rates);

    private Task<Document> Credit(Document invoice, bool full, params RateLine[] rates) => Credit(invoice, full, rates, null);

    private Task<Document> Credit(Document invoice, bool full, RateLine[] rates, Func<IServiceProvider, Task>? beforeCommit, bool post = true, bool postedFirst = false) => Register(invoice.Customer, invoice.Partner, invoice.Id, full,
        [.. rates.Select(r => r with { Base = -r.Base, Vat = -r.Vat, Deductible = -r.Deductible })], beforeCommit: beforeCommit, post: post, postedFirst: postedFirst);

    /// <summary>
    /// Factura cu TVA la incasare cum o trimit Vanzarile (componente pe cote) sau Achizitiile (TVA-ul pe tip de operatiune si cota), ca partida si nota; TVA-ul
    /// devenit exigibil la ea se conteaza imediat. <paramref name="proportional"/>: partida ramane fara randuri pe cote, ca una de dinainte de R207;
    /// <paramref name="postedFirst"/>: nota contabila se scrie inaintea partidei; <paramref name="parts"/>: partile notei de credit pe mai multe facturi (R160).
    /// </summary>
    private async Task<Document> Register(bool customer, int? partner, long? original, bool full, RateLine[] rates, bool proportional = false,
        Func<IServiceProvider, Task>? beforeCommit = null, bool post = true, bool postedFirst = false, bool onCollection = true, IReadOnlyList<CreditNotePart>? parts = null)
    {
        await CenterForIncomeAndExpense();
        var who = partner ?? await NewPartner(name: Unique("Partener pe cote "));
        var id = Interlocked.Increment(ref sequence);
        var isNote = original is not null || parts is not null;
        var date = isNote ? Day.AddDays(2) : Day;
        var (net, vat, deducted) = (rates.Sum(r => r.Base), rates.Sum(r => r.Vat), rates.Sum(r => r.Deductible ?? r.Vat));
        InvoiceDueDate[] due = [new(date.AddDays(30), net + vat)];
        List<AccountingComponent> components = [new("Total", net + vat, net + vat) { PartnerId = who }, .. Components(customer, rates)];
        string[] flags = onCollection ? [customer ? "Customer" : "Supplier", "VatOnCollection"] : [customer ? "Customer" : "Supplier"];
        var accounting = new AccountingPayload(Type(customer), $"F-{id}", date, date, "RON", 1m, flags, components)
        {
            DocumentId = id, PartnerId = who, IsReversal = full, ReversedDocumentId = full ? original : null,
        };
        Func<InvoiceOpenItems, Task<long>> register;
        PostingRequest request;
        if (customer)
        {
            var invoice = new FacturaEmisa(id, who, $"F-{id}", date, date, "RON", 1m, net + vat, net + vat, vat, vat, onCollection, isNote, original, false, due, null, null,
                EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId, Accounting = accounting, CreditedInvoices = parts };
            register = items => items.RegisterAsync(invoice, Ct);
            request = PostingAdapters.SalesInvoice(invoice);
        }
        else
        {
            var invoice = new FacturaFurnizorValidata(id, who, $"F-{id}", date, date, "RON", 1m, net + vat, net + vat, vat, vat, onCollection, isNote, original, false, due, null,
                null, EInvoiceStatus.ReceivedFromSpv, null)
            {
                CompanyId = Database.CompanyId, Accounting = accounting, VatOnCollectionAmountRon = onCollection ? deducted : null, VatLines = VatLines(rates),
                CreditedInvoices = parts,
            };
            register = items => items.RegisterAsync(invoice, Ct);
            request = PostingAdapters.SupplierInvoice(invoice);
        }

        if (postedFirst)
        {
            await PostEntry();
        }

        var item = await Create();
        if (!postedFirst)
        {
            await PostEntry();
        }

        var document = new Document(id, item, customer, who);
        if (post)
        {
            await PostExigible(who);
        }

        return document;

        async Task PostEntry()
        {
            var outcome = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));
            Assert.True(outcome.Posted, outcome.Details);
        }

        Task<long> Create() => InTransaction(async sp =>
        {
            var created = await register(sp.GetRequiredService<InvoiceOpenItems>());
            if (proportional)
            {
                var session = sp.GetRequiredService<IDbSession>();
                Assert.NotEqual(0, await session.Connection.ExecuteAsync("DELETE FROM fin.OpenItemVat WHERE OpenItemId = @created", new { created }, session.Transaction));
            }

            if (beforeCommit is not null)
            {
                await beforeCommit(sp);
            }

            return created;
        });
    }

    private static List<AccountingComponent> Components(bool customer, IEnumerable<RateLine> rates)
    {
        var components = new List<AccountingComponent>();
        foreach (var r in rates)
        {
            // Partea nedeductibila e cheltuiala, ca la Achizitii.
            var cost = r.Base + r.Vat - (customer ? r.Vat : r.Deductible ?? r.Vat);
            components.Add(new("Net", cost, cost) { VatRateCode = r.Code });
            if ((r.Deductible ?? r.Vat) is var part && part != 0m)
            {
                components.Add(new("Vat", part, part) { VatRateCode = r.Code });
            }
        }

        return components;
    }

    private static List<SupplierInvoiceVatLine> VatLines(IEnumerable<RateLine> rates) => [.. rates.GroupBy(r => r.Code)
        .Select(g => new SupplierInvoiceVatLine(g.Key switch { "S21" => "A-S21", "R11" => "A-S11", _ => "A-NOD" }, g.Key, Percent(g.Key), g.Sum(r => r.Base),
            g.Sum(r => r.Vat), g.Sum(r => r.Deductible ?? r.Vat)))];

    /// <summary>Desface alocarea platii (sau a notei de credit, cu partida ei) pe factura, ca utilizatorul, si conteaza TVA-ul intors.</summary>
    private async Task Undo(Document invoice, long document, long? item = null)
    {
        var allocation = await Query<long>("""
            SELECT a.Id FROM fin.Allocation AS a JOIN fin.OpenItem AS p ON p.Id IN (a.DebitOpenItemId, a.CreditOpenItemId) AND p.Id <> @Item
            WHERE a.Status = 1 AND @Item IN (a.DebitOpenItemId, a.CreditOpenItemId) AND (p.Id = @item2 OR (@item2 IS NULL AND p.SourceDocumentType = 'Finance.CashDocument' AND p.SourceDocumentId = @document))
            """, new { invoice.Item, item2 = item, document });
        Assert.True(await Send(new UndoAllocation(allocation, "Probă")));
        await PostExigible(invoice.Partner);
    }

    private async Task<long> Pay(Document invoice, decimal amount, bool refund = false, long[]? targets = null, bool post = true,
        Func<IServiceProvider, Task>? beforeCommit = null, DateOnly? date = null)
    {
        var id = Interlocked.Increment(ref sequence);
        await InTransaction(async sp =>
        {
            var result = await sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId, invoice.Partner,
                invoice.Customer ? PartnerRole.Customer : PartnerRole.Supplier, "Finance.CashDocument", id, "", $"CH-{id}", date ?? Day.AddDays(1), "RON", 1m, amount, amount, refund,
                [.. (targets ?? [invoice.Item]).Select(t => new SettlementTarget(t, null))], false), Ct);
            if (beforeCommit is not null)
            {
                await beforeCommit(sp);
            }

            return result;
        });
        if (post)
        {
            await PostExigible(invoice.Partner);
        }

        return id;
    }

    /// <summary>Evenimentele TvaLaIncasareExigibil ale partenerului, necontate inca, contate cum le conteaza Worker-ul.</summary>
    private async Task PostExigible(int partner)
    {
        foreach (var evt in await Exigible(partner))
        {
            var outcome = await InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(PostingAdapters.VatOnCollection(evt) with { CompanyId = Database.CompanyId }, Ct));
            Assert.True(outcome.Reason is null, outcome.Details);
            posted.Add(evt.EventId);
        }
    }

    private async Task<IReadOnlyList<TvaLaIncasareExigibil>> Exigible(int partner, bool all = false) =>
        [.. (await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%TvaLaIncasareExigibil' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<TvaLaIncasareExigibil>(json, System.Text.Json.JsonSerializerOptions.Web)!)
            .Where(e => e.PartnerId == partner && (all || !posted.Contains(e.EventId)))];

    /// <summary>Soldul 4428 al partenerului din notele automate, in sensul documentului, si neexigibilul partidelor lui, amandoua egale cu <paramref name="pending"/>.</summary>
    private async Task Settled(Document document, decimal pending)
    {
        var account = await Query<decimal>("""
            SELECT ISNULL(SUM(l.CreditRon - l.DebitRon), 0) FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.CompanyId = @CompanyId AND a.Code = N'4428' AND l.PartnerId = @Partner
            """, new { Database.CompanyId, document.Partner });
        var items = await Query<decimal>("SELECT ISNULL(SUM(VatRon), 0) FROM fin.fn_OpenItemPendingVat(@CompanyId, '2099-12-31') WHERE PartnerId = @Partner",
            new { Database.CompanyId, document.Partner });
        Assert.Equal((pending, pending), (document.Customer ? account : -account, items));
    }

    /// <summary>Ce a devenit exigibil la plati si la note (randurile copil), adunat pe cota; cotele ramase la 0 lipsesc.</summary>
    private Task<IReadOnlyList<Due>> DueByRate(params Document[] documents) => QueryList<Due>("""
        SELECT VatRatePercent AS [Percent], SUM(BaseRon) AS Base, SUM(VatRon) AS Vat, SUM(ISNULL(DeductibleVatRon, VatRon)) AS Deductible
        FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId IN @ids AND ParentVatEntryId IS NOT NULL
        GROUP BY VatRatePercent HAVING SUM(BaseRon) <> 0 OR SUM(VatRon) <> 0 OR SUM(ISNULL(DeductibleVatRon, VatRon)) <> 0 ORDER BY VatRatePercent;
        """, new { type = Type(documents[0].Customer), ids = documents.Select(d => d.Id) });

    /// <summary>Ce a devenit exigibil la plati, la note si la desfaceri, pe zile (baza si TVA-ul); zilele ramase la 0 lipsesc.</summary>
    private Task<IReadOnlyList<(DateOnly, decimal, decimal)>> DueByDate(params Document[] documents) => QueryList<(DateOnly, decimal, decimal)>("""
        SELECT ExigibilityDate, SUM(BaseRon), SUM(VatRon) FROM fin.VatEntry
        WHERE SourceDocumentType = @type AND SourceDocumentId IN @ids AND ParentVatEntryId IS NOT NULL
        GROUP BY ExigibilityDate HAVING SUM(BaseRon) <> 0 OR SUM(VatRon) <> 0 ORDER BY ExigibilityDate;
        """, new { type = Type(documents[0].Customer), ids = documents.Select(d => d.Id) });

    private Task<DateOnly> Today() => Query<DateOnly>("SELECT CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)");

    /// <summary>Ce s-a intors pe partidele date e la data desfacerii (<paramref name="from"/> = ziua de dinaintea ei) si are alocarea desfacuta.</summary>
    private async Task GivenBackSince(DateOnly from, params long[] items) =>
        Assert.Equal([.. items.Order().Select(i => (i, true, true))], await QueryList<(long, bool, bool)>("""
            SELECT DISTINCT OpenItemId, CAST(CASE WHEN ExigibilityDate BETWEEN @from AND CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN AllocationId IS NULL THEN 0 ELSE 1 END AS bit)
            FROM fin.VatCashEntry WHERE OpenItemId IN @items AND IsReversal = 1 ORDER BY OpenItemId
            """, new { items, from }));

    /// <summary>Randurile facturii exigibile la data ei, fara sa astepte plata: data, baza si TVA-ul.</summary>
    private Task<IReadOnlyList<(DateOnly, decimal, decimal)>> DueAtInvoiceDate(Document document) => QueryList<(DateOnly, decimal, decimal)>("""
        SELECT ExigibilityDate, BaseRon, VatRon FROM fin.VatEntry
        WHERE SourceDocumentType = @type AND SourceDocumentId = @Id AND ParentVatEntryId IS NULL AND ExigibilityDate IS NOT NULL ORDER BY Id;
        """, new { type = Type(document.Customer), document.Id });

    private static decimal Percent(string code) => code switch { "S21" => 21m, "R11" => 11m, _ => 0m };

    private static string Type(bool customer) => customer ? FacturaEmisa.DocumentType : FacturaFurnizorValidata.DocumentType;
}
