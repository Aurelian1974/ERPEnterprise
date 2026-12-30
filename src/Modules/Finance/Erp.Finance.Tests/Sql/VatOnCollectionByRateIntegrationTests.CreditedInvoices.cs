using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Settlement;
using Erp.Testing.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Nota de credit pe mai multe facturi (F3 3.1, 3.7, 4.1; R160, R215): cate o partida pe factura, deci fiecare factura scade cu liniile ei, iar neexigibilul la
/// fel. Nota unei facturi fara partida (total 0) are TVA-ul exigibil la data ei.
/// </summary>
public sealed partial class VatOnCollectionByRateIntegrationTests
{
    private static readonly RateLine PartOfStandard = new("S21", 40m, 8.40m);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_over_two_invoices_lowers_each_of_them_by_its_own_lines(bool customer)
    {
        // R215: doua facturi de 121 si o nota cu 48,40 din fiecare.
        var first = await Invoice(customer, Standard);
        var second = await SameInvoice(first, Standard);

        var note = await CreditParts((first, PartOfStandard), (second, PartOfStandard));

        Assert.Equal([72.60m], await OpenOf(first));
        Assert.Equal([72.60m], await OpenOf(second));
        Assert.Equal([0m, 0m], await OpenOf(note));
        // Nota are doua partide, inchise una dupa alta, dar evenimentul inchiderii pleaca o singura data.
        Assert.Equal(Day.AddDays(2), Assert.Single(await SettledEvents(note)).ClosedAt);
        Assert.Empty(await DueByRate(first, second, note));
        await Settled(first, 25.20m);

        await Pay(first, 72.60m);
        Assert.Equal([new Due(21m, 60m, 12.60m, 12.60m)], await DueByRate(first, second, note));
        await Settled(first, 12.60m);

        await Pay(second, 72.60m);
        Assert.Equal([new Due(21m, 120m, 25.20m, 25.20m)], await DueByRate(first, second, note));
        await Settled(first, 0m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_over_a_paid_and_an_unpaid_invoice_makes_due_only_the_part_of_the_paid_one(bool customer)
    {
        var paid = await Invoice(customer, Standard);
        var unpaid = await SameInvoice(paid, Standard, Reduced);
        await Pay(paid, 121m);

        // Partea facturii platite nu mai are neexigibil din care sa scada; la cealalta, cota liniei scade din neexigibilul ei.
        var note = await CreditParts((paid, PartOfStandard), (unpaid, Reduced));

        Assert.Equal([new Due(21m, -40m, -8.40m, -8.40m)], await DueByRate(note));
        await Settled(paid, 21m);
        Assert.Equal([121m], await OpenOf(unpaid));
        Assert.Equal([-48.40m, 0m], await OpenOf(note));

        await Pay(unpaid, 121m);
        Assert.Equal([new Due(21m, 160m, 33.60m, 33.60m)], await DueByRate(paid, unpaid, note));
        await Settled(paid, 0m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_part_that_credits_an_invoice_without_vat_on_collection_is_due_at_the_date_of_the_note(bool customer)
    {
        // Firma a trecut la TVA la incasare intre cele doua facturi: TVA-ul primeia a fost exigibil la data ei, deci si al partii ei din nota.
        var before = await Register(customer, null, null, false, [Standard], onCollection: false);
        var after = await SameInvoice(before, Standard);
        await Settled(before, 21m);

        var note = await CreditParts((before, PartOfStandard), (after, PartOfStandard));

        Assert.Equal([(Day.AddDays(2), -40m, -8.40m)], await DueByDate(note));
        await Settled(before, 12.60m);
        Assert.Equal((72.60m, 72.60m), (Assert.Single(await OpenOf(before)), Assert.Single(await OpenOf(after))));

        await Pay(after, 72.60m);
        await Settled(before, 0m);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_customer_credit_note_over_open_items_without_rates_leaves_no_vat_pending_once_they_are_closed(bool onlyFirst)
    {
        // Facturi de dinainte de R207, amandoua sau numai prima: fiecare parte a notei ramane la calculul facturii ei.
        var first = await Register(true, null, null, false, [Standard], proportional: true);
        var second = onlyFirst ? await SameInvoice(first, Standard) : await Register(true, first.Partner, null, false, [Standard], proportional: true);

        var note = await CreditParts((first, PartOfStandard), (second, PartOfStandard));
        await Settled(first, 25.20m);
        await Pay(first, 72.60m);
        await Settled(first, 12.60m);
        await Pay(second, 72.60m);

        await Settled(first, 0m);
        Assert.Equal([new Due(21m, 120m, 25.20m, 25.20m)], await DueByRate(first, second, note));
    }

    /// <summary>
    /// Partea facturii de dinainte de R207 (fara randuri pe cote) devine exigibila numai pe cotele liniilor ei: registrul nu amesteca facturi cu cote diferite, iar partea
    /// celeilalte facturi asteapta incasarea ei.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task The_part_of_an_open_item_without_rates_is_due_only_on_the_rates_of_its_own_lines(bool bothOld, bool bothPaid)
    {
        var old = await Register(true, null, null, false, [Standard], proportional: true);
        var other = await Register(true, old.Partner, null, false, [Reduced], proportional: bothOld);
        await Pay(old, 121m);
        if (bothPaid)
        {
            await Pay(other, 111m);
        }

        var note = await CreditParts((old, PartOfStandard), (other, new RateLine("R11", 50m, 5.50m)));

        Due standard = new(21m, -40m, -8.40m, -8.40m);
        Assert.Equal(bothPaid ? [new Due(11m, -50m, -5.50m, -5.50m), standard] : [standard], await DueByRate(note));
        await Settled(old, bothPaid ? 0m : 5.50m);
        if (!bothPaid)
        {
            await Pay(other, 55.50m);
        }

        await Settled(old, 0m);
        Assert.Equal([new Due(11m, 50m, 5.50m, 5.50m), new Due(21m, 60m, 12.60m, 12.60m)], await DueByRate(old, other, note));
    }

    /// <summary>Baza scutita din partea unei facturi incasate de dinainte de R207 ramane pe randul scutit al notei, nu pe cota celeilalte facturi sau a aceleiasi parti.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_exempt_part_of_a_paid_open_item_without_rates_is_due_on_the_exempt_row_of_the_note(bool withVat)
    {
        var old = await Register(true, null, null, false, [Standard, Exempt], proportional: true);
        var recent = await SameInvoice(old, Reduced);
        await Pay(old, 171m);

        var exempt = Exempt with { Base = 20m };
        var note = await CreditParts(withVat ? [(old, exempt), (old, PartOfStandard), (recent, new("R11", 50m, 5.50m))] : [(old, exempt), (recent, new("R11", 50m, 5.50m))]);

        Assert.Equal(withVat ? [new Due(0m, -20m, 0m, 0m), new Due(21m, -40m, -8.40m, -8.40m)] : [new Due(0m, -20m, 0m, 0m)], await DueByRate(note));
        await Pay(recent, 55.50m);
        await Settled(old, 0m);
        // Factura veche isi imparte singura baza (limita din F3 3.7): si cea scutita e pe 21%.
        Assert.Equal([new Due(0m, -20m, 0m, 0m), new Due(11m, 50m, 5.50m, 5.50m), withVat ? new Due(21m, 110m, 12.60m, 12.60m) : new Due(21m, 150m, 21m, 21m)],
            await DueByRate(old, recent, note));
    }

    /// <summary>
    /// R161: desfacerea platii facturii vechi intoarce ce facuse exigibil partea notei pe ea, tot pe cotele liniilor ei; partea celeilalte facturi, ramasa incasata, nu
    /// se schimba. Cu plata in doua transe si numai a doua desfacuta, neexigibilul ramas (4,20) acopera jumatate din parte.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_undone_payment_gives_back_the_part_of_the_note_on_the_rates_of_its_own_lines(bool partly)
    {
        var old = await Register(true, null, null, false, [Standard, Exempt], proportional: true);
        var other = await Register(true, old.Partner, null, false, [Reduced], proportional: true);
        if (partly)
        {
            await Pay(old, 136.80m);
        }

        var payment = await Pay(old, partly ? 34.20m : 171m);
        await Pay(other, 111m);
        var note = await CreditParts((old, PartOfStandard), (old, Exempt with { Base = 20m }), (other, new RateLine("R11", 50m, 5.50m)));
        Due ofOther = new(11m, -50m, -5.50m, -5.50m);
        Assert.Equal([new Due(0m, -20m, 0m, 0m), ofOther, new Due(21m, -40m, -8.40m, -8.40m)], await DueByRate(note));

        var today = await Today();
        await Undo(old, payment);
        await GivenBackSince(today, old.Item, await PartOf(note, old));

        Assert.Equal(partly ? [new Due(0m, -10m, 0m, 0m), ofOther, new Due(21m, -20m, -4.20m, -4.20m)] : [ofOther], await DueByRate(note));
        await Settled(old, partly ? 0m : 12.60m);

        await Pay(old, partly ? 34.20m : 171m);
        await Settled(old, 0m);
        // Documentele: 150 + 21, minus 60 + 8,40, si nota celeilalte facturi. Factura veche isi imparte singura baza (limita din F3 3.7).
        Assert.Equal(partly ? [new Due(0m, -10m, 0m, 0m), ofOther, new Due(21m, 100m, 12.60m, 12.60m)] : [ofOther, new Due(21m, 90m, 12.60m, 12.60m)],
            await DueByRate(old, note));
    }

    /// <summary>
    /// Baza scutita a notei pe o factura de dinainte de R207 si una noua: partea facturii vechi asteapta incasarea ei, ca randul ei scutit, iar a celei noi e
    /// exigibila la data notei, fiindca nicio incasare nu o mai aduce. Registrul se termina cu exact documentele; la fel cand nota se conteaza inaintea partidelor ei.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task The_exempt_base_of_a_customer_credit_note_waits_only_for_the_open_item_without_rates(bool oldHasExempt, bool postedFirst)
    {
        var old = await Register(true, null, null, false, oldHasExempt ? [Standard, Exempt] : [Standard], proportional: true);
        var recent = await SameInvoice(old, Standard, Exempt);
        Assert.Equal([(Day, 50m, 0m)], await DueAtInvoiceDate(recent));

        // 40 + 8,40 din factura veche, cu 20 scutit daca are, si 50 scutit din cea noua.
        List<(Document Invoice, RateLine Line)> lines = [(old, PartOfStandard), (recent, Exempt)];
        if (oldHasExempt)
        {
            lines.Add((old, Exempt with { Base = 20m }));
        }

        var note = await CreditParts(postedFirst, [.. lines]);

        Assert.Equal([(Day.AddDays(2), -50m, 0m)], await DueAtInvoiceDate(note));
        var left = oldHasExempt ? 102.60m : 72.60m;
        Assert.Equal((left, 121m), (Assert.Single(await OpenOf(old)), Assert.Single(await OpenOf(recent))));
        await Pay(old, left);
        await Pay(recent, 121m);
        await Settled(old, 0m);

        // Documentele: 100 + 21 si 100 + 21, minus 40 + 8,40, cu 30 scutit ramas pe factura veche daca are; cei 50 noi se anuleaza la datele lor.
        var due = await DueByRate(old, recent, note);
        Assert.Equal((oldHasExempt ? 190m : 160m, 33.60m), (due.Sum(d => d.Base), due.Sum(d => d.Vat)));
        Assert.Equal(oldHasExempt ? 190m : 160m, await Query<decimal>("""
            SELECT SUM(BaseRon) FROM fin.VatEntry WHERE SourceDocumentType = @type AND SourceDocumentId IN @ids AND ExigibilityDate IS NOT NULL
            """, new { type = Type(true), ids = new[] { old.Id, recent.Id, note.Id } }));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task A_supplier_credit_note_that_also_credits_an_open_item_without_rates_stays_whole_so_the_register_ends_with_the_documents(bool firstOld, bool secondOld,
        bool firstPaidFirst)
    {
        // 100 + 21 si 100 + 11, apoi 100 + 21; nota: 100 + 11 din prima si 40 + 8,40 din a doua. Raman 160 + 33,60, toate pe 21%, oricare s-ar plati intai.
        var first = await Register(false, null, null, false, [Standard, Reduced], proportional: firstOld);
        var second = await Register(false, first.Partner, null, false, [Standard], proportional: secondOld);

        var note = await CreditParts((first, Reduced), (second, PartOfStandard));
        Assert.Equal([0m], await OpenOf(note));
        Assert.Equal((72.60m, 121m), (Assert.Single(await OpenOf(first)), Assert.Single(await OpenOf(second))));
        await Settled(first, 33.60m);

        await Pay(firstPaidFirst ? first : second, firstPaidFirst ? 72.60m : 121m);
        await Settled(first, firstPaidFirst ? 21m : 12.60m);
        await Pay(firstPaidFirst ? second : first, firstPaidFirst ? 121m : 72.60m);

        await Settled(first, 0m);
        Assert.Equal([new Due(21m, 160m, 33.60m, 33.60m)], await DueByRate(first, second, note));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task The_credit_note_of_a_zero_total_invoice_has_its_vat_due_at_its_date(bool customer, bool withAnother)
    {
        // Factura cu total 0 (linie si avans la alta cota) nu are partida; TVA-ul ei a fost exigibil la data ei.
        var zero = await Invoice(customer, Standard, new RateLine("R11", -109.01m, -11.99m));
        Assert.Equal(0, zero.Item);
        var other = withAnother ? await SameInvoice(zero, Standard) : null;

        var note = other is null ? await Credit(zero, PartOfStandard) : await CreditParts((zero, PartOfStandard), (other, PartOfStandard));

        Assert.Equal([(Day.AddDays(2), -40m, -8.40m)], await DueByDate(note));
        await Settled(zero, other is null ? 0m : 12.60m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_reversal_of_a_credit_note_over_two_invoices_mirrors_its_parts(bool customer)
    {
        var first = await Invoice(customer, Standard, Reduced);
        var second = await SameInvoice(first, Standard);
        var note = await CreditParts((first, Reduced), (second, PartOfStandard));
        await Settled(first, 33.60m);

        // Stornarea interna vine fara parti: Finantele le iau din partidele notei.
        var back = await Credit(note, Negative(Reduced), Negative(PartOfStandard));

        Assert.Equal((await PartsOf(note)).Select(p => (p.Key, -p.Amount, -p.Vat)), (await PartsOf(back)).Select(p => (p.Key, p.Amount, p.Vat)));
        Assert.Equal([new Due(11m, 100m, 11m, 11m), new Due(21m, 40m, 8.40m, 8.40m)], await DueByRate(back));
        await Settled(first, 33.60m);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_credit_note_over_two_invoices_is_settled_only_when_all_its_parts_are(bool customer, bool paidFirst)
    {
        // Oricare ar fi ordinea liniilor in nota: partea facturii neplatite se inchide la inregistrare, a celei platite ramane de restituit.
        var paid = await Invoice(customer, Standard);
        var unpaid = await SameInvoice(paid, Standard);
        await Pay(paid, 121m);
        var note = paidFirst ? await CreditParts((paid, PartOfStandard), (unpaid, PartOfStandard)) : await CreditParts((unpaid, PartOfStandard), (paid, PartOfStandard));
        Assert.Equal(paidFirst ? [-48.40m, 0m] : [0m, -48.40m], await OpenOf(note));
        Assert.Empty(await SettledEvents(note));

        await Pay(note, 48.40m, refund: true, targets: [await PartOf(note, paid)]);

        Assert.Equal([0m, 0m], await OpenOf(note));
        Assert.NotNull(Assert.Single(await SettledEvents(note)).ClosedAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_reversal_of_an_unpaid_credit_note_over_two_invoices_settles_both_documents_once(bool customer)
    {
        var first = await Invoice(customer, Standard);
        var second = await SameInvoice(first, Standard);
        await Pay(first, 121m);
        await Pay(second, 121m);
        var note = await CreditParts((first, PartOfStandard), (second, PartOfStandard));
        Assert.Equal([-48.40m, -48.40m], await OpenOf(note));

        var back = await Credit(note, Negative(PartOfStandard), Negative(PartOfStandard));

        Assert.Equal([0m, 0m], await OpenOf(note));
        Assert.Equal([0m, 0m], await OpenOf(back));
        Assert.NotNull(Assert.Single(await SettledEvents(note)).ClosedAt);
        Assert.NotNull(Assert.Single(await SettledEvents(back)).ClosedAt);
    }

    /// <summary>
    /// Doua alocari manuale simultane, fiecare pe alta parte a notei: a doua asteapta si vede ca a inchis documentul (SP-16). Restituirile exista dinainte, fiindca o
    /// plata noua asteapta oricum dupa profilul partenerului.
    /// </summary>
    [Fact]
    public async Task Two_allocations_that_close_the_parts_of_a_credit_note_at_the_same_time_settle_it_once()
    {
        var first = await Invoice(true, Standard);
        var second = await SameInvoice(first, Standard);
        await Pay(first, 121m);
        await Pay(second, 121m);
        var note = await CreditParts((first, PartOfStandard), (second, PartOfStandard));
        // Partida notei facturii date, cu o restituire nealocata de aceeasi valoare.
        async Task<AllocationRequest> Refund(Document invoice)
        {
            var id = Interlocked.Increment(ref sequence);
            var refund = await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId,
                first.Partner, PartnerRole.Customer, "Finance.CashDocument", id, "", $"CH-{id}", Day.AddDays(1), "RON", 1m, 48.40m, 48.40m, true, [], false)
            {
                AllowFifo = false,
            }, Ct));
            return new AllocationRequest(refund.PaymentOpenItemId, await PartOf(note, invoice), 48.40m, null, AllocationSource.Manual);
        }

        Task<int> Allocate(AllocationRequest pair, Func<Task>? beforeCommit = null) => InTransaction(async sp =>
        {
            var outcome = await sp.GetRequiredService<SettlementService>().AllocateManuallyAsync(Database.CompanyId, first.Partner, PartnerRole.Customer, [pair], false, Ct);
            await (beforeCommit?.Invoke() ?? Task.CompletedTask);
            return outcome.Allocations.Count;
        });
        var (onFirst, onSecond) = (await Refund(first), await Refund(second));
        var paid = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var one = Allocate(onSecond, async () =>
        {
            paid.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        });
        await paid.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var two = Allocate(onFirst);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(two.IsCompleted);
        release.SetResult();
        await one;
        await two;

        Assert.Equal([0m, 0m], await OpenOf(note));
        Assert.NotNull(Assert.Single(await SettledEvents(note)).ClosedAt);
    }

    /// <summary>Nota cu facturile in ordine inversa le blocheaza tot in ordinea partidelor (SP-16), deci cat o asteapta pe prima n-o tine pe a doua.</summary>
    [Fact]
    public async Task A_credit_note_over_two_invoices_locks_them_in_the_order_of_their_open_items()
    {
        var first = await Invoice(true, Standard);
        var second = await SameInvoice(first, Standard);
        Task<int> Lock(long item, Func<Task> whileLocked) => InTransaction(async sp =>
        {
            var locked = await sp.GetRequiredService<ISettlementStore>().LockForAllocationAsync(Database.CompanyId, [item], Ct);
            await whileLocked();
            return locked.Count;
        });
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var payment = Lock(first.Item, async () =>
        {
            held.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        });
        await held.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var note = CreditParts((second, PartOfStandard), (first, PartOfStandard));
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(note.IsCompleted);
        Assert.Equal(1, await Lock(second.Item, () => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(15), Ct));
        release.SetResult();
        await payment;

        Assert.Equal([0m, 0m], await OpenOf(await note));
        Assert.Equal((72.60m, 72.60m), (Assert.Single(await OpenOf(first)), Assert.Single(await OpenOf(second))));
    }

    /// <summary>
    /// Ajustarea unei parti a notei de credit si PV-ul de compensare pe ea blocheaza intai toate partile, in ordinea partidelor (SP-16): cat asteapta dupa prima parte,
    /// nu o tin pe a doua, deci doua comenzi pe parti diferite ale aceleiasi note nu se blocheaza reciproc.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_write_off_and_a_compensation_on_one_part_of_a_credit_note_lock_all_its_parts_in_order(bool compensation)
    {
        Permissions.UnionWith([FinancePermissions.WriteOffCreate, FinancePermissions.CompensationCreate, FinancePermissions.CompensationValidate]);
        var first = await Invoice(true, Standard);
        var second = await SameInvoice(first, Standard);
        await Pay(first, 121m);
        await Pay(second, 121m);
        var note = await CreditParts((first, PartOfStandard), (second, PartOfStandard));
        var (firstPart, secondPart) = (await PartOf(note, first), await PartOf(note, second));
        Func<Task> settle = async () => await Send(new CreateWriteOffs([new WriteOffInput(secondPart, "4")], WriteOffReason.AcceptedDifference));
        if (compensation)
        {
            // Aceeasi firma, si furnizor: plata catre ea acopera partea notei.
            var id = Interlocked.Increment(ref sequence);
            var payment = await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Database.CompanyId,
                first.Partner, PartnerRole.Supplier, "Finance.CashDocument", id, "", $"CH-{id}", Day.AddDays(1), "RON", 1m, 48.40m, 48.40m, false, [], false)
            {
                AllowFifo = false,
            }, Ct));
            var draft = await Send(new SaveCompensation(null, Day.AddDays(5), CompensationKind.SamePartner, null, "RON", null,
                [new CompensationLineInput(payment.PaymentOpenItemId, "48.40"), new CompensationLineInput(secondPart, "-48.40")], null));
            settle = async () => await Send(new ValidateCompensation(draft.Id, draft.RowVersion));
        }

        // Numai partida data, fara celelalte parti ale notei.
        Task<int> Hold(long item, Func<Task> whileHeld) => InTransaction(async sp =>
        {
            var session = sp.GetRequiredService<IDbSession>();
            var rows = await session.Connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM fin.OpenItem WITH (UPDLOCK, ROWLOCK) WHERE Id = @item",
                new { item }, session.Transaction, cancellationToken: Ct));
            await whileHeld();
            return rows;
        });
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = Hold(firstPart, async () =>
        {
            held.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        });
        await held.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var command = settle();
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.False(command.IsCompleted);
        Assert.Equal(1, await Hold(secondPart, () => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(15), Ct));
        release.SetResult();
        await holder;
        await command;

        Assert.Equal([-48.40m, compensation ? 0m : -44.40m], await OpenOf(note));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Parts_that_do_not_add_up_to_the_credit_note_are_refused(bool customer)
    {
        var first = await Invoice(customer, Standard);
        var second = await SameInvoice(first, Standard);
        var parts = Parts(customer, (first, PartOfStandard), (second, PartOfStandard));

        var refused = await Assert.ThrowsAsync<ErpException>(() => Register(customer, first.Partner, null, false, [Negative(PartOfStandard), Negative(PartOfStandard)],
            parts: [parts[0], parts[1] with { TotalAmount = -48.39m }]));

        Assert.Equal("FIN_INVALID_REFERENCE", refused.Code);
        // Nicio partida a notei: partenerul are numai cele doua facturi, neatinse.
        Assert.Equal([(first.Item, 121m), (second.Item, 121m)], await QueryList<(long, decimal)>("SELECT Id, ABS(OpenAmount) FROM fin.OpenItem WHERE PartnerId = @Partner ORDER BY Id",
            new { first.Partner }));
    }

    private Task<Document> SameInvoice(Document partnerOf, params RateLine[] rates) => Register(partnerOf.Customer, partnerOf.Partner, null, false, rates);

    /// <summary>Nota de credit pe mai multe facturi: cate o linie din fiecare, cu semnul facturii (nota le schimba).</summary>
    private Task<Document> CreditParts(params (Document Invoice, RateLine Line)[] lines) => CreditParts(false, lines);

    private Task<Document> CreditParts(bool postedFirst, (Document Invoice, RateLine Line)[] lines) => Register(lines[0].Invoice.Customer, lines[0].Invoice.Partner, null, false,
        [.. lines.Select(l => Negative(l.Line))], postedFirst: postedFirst, parts: Parts(lines[0].Invoice.Customer, lines));

    private static CreditNotePart[] Parts(bool customer, params (Document Invoice, RateLine Line)[] lines) => [.. lines.GroupBy(l => l.Invoice.Id).Select(g =>
    {
        RateLine[] own = [.. g.Select(l => Negative(l.Line))];
        var (net, vat) = (own.Sum(l => l.Base), own.Sum(l => l.Vat));
        return new CreditNotePart(g.Key, net + vat, net + vat, vat, vat)
        {
            Components = customer ? Components(true, own) : null, VatLines = customer ? null : VatLines(own),
            VatOnCollectionAmountRon = customer ? null : own.Sum(l => l.Deductible ?? l.Vat),
        };
    })];

    private static RateLine Negative(RateLine line) => line with { Base = -line.Base, Vat = -line.Vat, Deductible = -line.Deductible };

    /// <summary>Resturile partidelor documentului, in sensul lui (factura cu plus, nota cu minus).</summary>
    private Task<IReadOnlyList<decimal>> OpenOf(Document document) => QueryList<decimal>(
        "SELECT CASE Role WHEN 1 THEN OpenAmount ELSE -OpenAmount END FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @Id ORDER BY Id",
        new { type = Type(document.Customer), document.Id });

    private Task<IReadOnlyList<(long Id, string Key, decimal Amount, decimal Vat)>> PartsOf(Document document) => QueryList<(long, string, decimal, decimal)>(
        "SELECT Id, SourceLineKey, Amount, VatAmount FROM fin.OpenItem WHERE SourceDocumentType = @type AND SourceDocumentId = @Id ORDER BY Id",
        new { type = Type(document.Customer), document.Id });

    /// <summary>Partida notei care scade factura data.</summary>
    private async Task<long> PartOf(Document note, Document invoice) =>
        (await PartsOf(note)).Single(p => p.Key == invoice.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).Id;

    private async Task<IReadOnlyList<FacturaAchitata>> SettledEvents(Document document) =>
        [.. (await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE '%FacturaAchitata' ORDER BY Id"))
            .Select(json => System.Text.Json.JsonSerializer.Deserialize<FacturaAchitata>(json, System.Text.Json.JsonSerializerOptions.Web)!)
            .Where(e => e.SourceDocumentId == document.Id)];
}
