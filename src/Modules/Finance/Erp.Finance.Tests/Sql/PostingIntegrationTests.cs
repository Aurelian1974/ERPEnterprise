using Dapper;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Accounting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Contarea automata (02.02, C2 4.1): factura emisa devine nota validata pe modelul livrat, o singura data pe eveniment; evenimentele care nu
/// pot fi contate (cont negasit, dimensiune lipsa, luna inchisa) intra in coada „De contat” cu motivul, fara sa piarda tranzactia consumatorului.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostingIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 13);
    private static long sequence = 700_000;

    public PostingIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.JournalEntryView, FinancePermissions.PeriodView, FinancePermissions.PeriodClose,
            FinancePermissions.FiscalYearClose]);

    [Fact]
    [Trait("Criteriu", "02.02-C2-A1")]
    [Trait("Criteriu", "02.02-C2-A4")]
    [Trait("Criteriu", "02.02-C2-A6")]
    public async Task Events_become_validated_entries_once_or_wait_in_the_queue_with_the_reason()
    {
        var partner = await NewPartner();
        // Centrul de cost implicit se pastreaza intre testele clasei (aceeasi baza): aici lipseste, ca factura fara centru sa intre in coada.
        await Setting(PostingService.DefaultCostCenterSetting, "0");

        // A6: factura de furnizor fara centru de cost pe 628 (clasa 6 il cere) intra in coada cu motivul „dimensiune lipsa”; tranzactia
        // consumatorului ramane valida, iar randul din coada e scris.
        var purchase = Purchase(partner, 238m, 38m);
        var queued = await Post(PostingAdapters.SupplierInvoice(purchase));
        Assert.Equal(PostingFailureReason.DimensionMissing, queued.Reason);
        Assert.Equal((byte)3, await Query<byte>("SELECT Reason FROM fin.PostingQueue WHERE EventId = @Id", new { Id = purchase.EventId }));

        // A6: plata dintr-un cont de trezorerie fara cont contabil: „cont negasit”, cu lantul incercat in detalii.
        var payment = new PlataInregistrata(987_654, TreasuryAccountKind.Bank, "Finance.CashDocument", 1, "DP 1", Day, partner, null, "RON", 1m, 50m, 50m,
            [new TreasuryMovementLine(1, "PLATA_FURNIZOR", 50m, 50m, null, null)]) { CompanyId = Database.CompanyId };
        var missing = await Post(PostingAdapters.Payment(payment));
        Assert.Equal(PostingFailureReason.AccountNotFound, missing.Reason);
        Assert.Contains("nu a dat niciun cont (încercat:", missing.Details, StringComparison.Ordinal);

        // A1: cu centrul de cost implicit al firmei, factura emisa standard: 4111 = 707 + 4427, partenerul pe 4111, centrul pe 707.
        var center = await CostCenter();
        await Setting(PostingService.DefaultCostCenterSetting, center.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var sale = Sale(partner, 1190m, 190m, Day);
        var posted = await Post(PostingAdapters.SalesInvoice(sale));
        Assert.True(posted.Posted);
        var lines = await Lines(posted.EntryId!.Value);
        Assert.Equal([("4111", (byte)1, 1190m, (int?)partner, (int?)null), ("707", (byte)2, 1000m, null, center), ("4427", (byte)2, 190m, null, null)], lines);
        Assert.Equal("VZ", await Query<string>("""
            SELECT j.Code FROM fin.JournalEntry AS e JOIN fin.Journal AS j ON j.Id = e.JournalId WHERE e.Id = @Id AND e.Status = 2 AND e.Number IS NOT NULL
            """, new { Id = posted.EntryId }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE '%NotaContabilaValidata' AND Payload LIKE @P",
            new { P = $"%\"entryId\":{posted.EntryId},%" }));

        // A4: acelasi eveniment livrat din nou nu dubleaza nota.
        var again = await Post(PostingAdapters.SalesInvoice(sale));
        Assert.Equal(posted.EntryId, again.EntryId);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceEventId = @Id", new { Id = sale.EventId }));

        // Factura cu TVA la incasare: TVA pe 4428 al clientului, nu pe 4427.
        var onCollection = await Post(PostingAdapters.SalesInvoice(Sale(partner, 119m, 19m, Day) with { IsVatOnCollection = true }));
        Assert.Contains(("4428", (byte)2, 19m, (int?)partner, (int?)null), await Lines(onCollection.EntryId!.Value));

        // Reincercarea facturii de furnizor (acum cu centru implicit) rezolva randul din coada.
        var retried = await Post(PostingAdapters.SupplierInvoice(purchase));
        Assert.True(retried.Posted);
        Assert.Equal((byte)2, await Query<byte>("SELECT Status FROM fin.PostingQueue WHERE EventId = @Id", new { Id = purchase.EventId }));

        // Luna inchisa: evenimentul asteapta in coada (motivul 4), nu se pierde.
        await Send(new CreateFiscalYear(2026));
        var january = (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods[0];
        await Send(new ClosePeriod(january.Id, january.RowVersion));
        var late = await Post(PostingAdapters.SalesInvoice(Sale(partner, 100m, 0m, new DateOnly(2026, 1, 15))));
        Assert.Equal(PostingFailureReason.ClosedPeriod, late.Reason);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.3")]
    public async Task A_cash_line_brings_its_own_account_and_cost_center_to_the_entry()
    {
        // Alte incasari (tip fara cont corespondent): contul ales pe linie e primul nivel din lant, iar centrul de cost al liniei trece pe nota.
        var center = await CostCenter();
        var cash = await Query<int>("""
            INSERT INTO fin.TreasuryAccount (CompanyId, Code, Name, Kind, CurrencyCode, GlAccountCode, CreatedBy)
            VALUES (@Company, @Code, N'Casa diverse', 2, 'RON', '5311', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("CASA-") });
        var receipt = new IncasareInregistrata(cash, TreasuryAccountKind.Cash, "Finance.CashIn", 1, "DI 1", Day, null, null, "RON", 1m, 100m, 100m,
            [new TreasuryMovementLine(1, "INC-DIVERSE", 100m, 100m, null, null, center, null, "7588")]) { CompanyId = Database.CompanyId };

        var posted = await Post(PostingAdapters.Receipt(receipt));

        Assert.True(posted.Posted, posted.Details);
        var lines = await Lines(posted.EntryId!.Value);
        Assert.Contains(("5311", (byte)1, 100m, (int?)null, (int?)null), lines);
        Assert.Contains(("7588", (byte)2, 100m, (int?)null, (int?)center), lines);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.1")]
    public async Task The_monthly_revaluation_posts_per_partner_and_its_reversal_posts_the_inverse_entry()
    {
        // F4 4.4: câștigul pe un client (4111 / 765 → 7651), pierderea pe un furnizor (665 → 6651 / 401) și câștigul pe un cont de trezorerie (5311 / 765), într-o notă;
        // partenerul stă numai pe liniile 4111 / 401, iar centrul de cost implicit pe clasele 6 și 7.
        var customer = await NewPartner();
        var supplier = await NewPartner();
        var center = await CostCenter();
        await Setting(PostingService.DefaultCostCenterSetting, center.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var runId = (int)Interlocked.Increment(ref sequence);
        var evt = new ReevaluareValutaraValidata(runId, 2026, 11, new DateOnly(2026, 11, 30),
            [new ReevaluareTotal("765", "4111", "EUR", 20m, customer, PartnerRole.Customer), new ReevaluareTotal("665", "401", "EUR", -40m, supplier, PartnerRole.Supplier),
                new ReevaluareTotal("765", "5311", "EUR", 10m)], 3) { CompanyId = Database.CompanyId };

        var posted = await Post(PostingAdapters.FxRevaluation(evt));

        Assert.True(posted.Posted, posted.Details);
        var lines = await Lines(posted.EntryId!.Value);
        Assert.Equal(5, lines.Count);
        Assert.Contains(("4111", (byte)1, 20m, (int?)customer, (int?)null), lines);
        Assert.Contains(("401", (byte)2, 40m, (int?)supplier, (int?)null), lines);
        Assert.Contains(("6651", (byte)1, 40m, (int?)null, (int?)center), lines);
        Assert.Contains(("5311", (byte)1, 10m, (int?)null, (int?)null), lines);
        Assert.Contains(("7651", (byte)2, 30m, (int?)null, (int?)center), lines);

        // A4: acelasi eveniment livrat din nou nu dubleaza nota.
        Assert.Equal(posted.EntryId, (await Post(PostingAdapters.FxRevaluation(evt))).EntryId);

        // F4 4.5: stornarea rularii inverseaza nota ei (nu o contare noua), iar nota originala devine stornata.
        var reversal = await Post(PostingAdapters.FxRevaluationReversal(new ReevaluareValutaraStornata(runId, 2026, 11, new DateOnly(2026, 11, 30))
            { CompanyId = Database.CompanyId }));
        Assert.True(reversal.Posted, reversal.Details);
        Assert.Equal((byte)3, await Query<byte>("SELECT Status FROM fin.JournalEntry WHERE Id = @Id", new { Id = posted.EntryId }));
        Assert.Equal(posted.EntryId, await Query<long>("SELECT ReversalOfId FROM fin.JournalEntry WHERE Id = @Id", new { Id = reversal.EntryId }));
        Assert.Equal(5, (await Lines(reversal.EntryId!.Value)).Count);
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.1")]
    public async Task Commercial_papers_post_on_registration_and_endorsement_and_refusal_reverses_the_registration()
    {
        var customer = await NewPartner();
        var supplier = await NewPartner();
        var received = (int)Interlocked.Increment(ref sequence);

        // C2 3.2: efectul primit intra in portofoliu: 5113 = 4111, pe client.
        var registered = await Post(PostingAdapters.CommercialPaper(Paper(received, 1, 1, 1000m, customer))!);
        Assert.True(registered.Posted, registered.Details);
        Assert.Equal([("5113", (byte)1, 1000m, (int?)null, (int?)null), ("4111", (byte)2, 1000m, customer, null)], await Lines(registered.EntryId!.Value));

        // Depunerea si incasarea nu au nota aici (incasarea o aduce linia de extras); efectul in valuta, fara valoarea in lei, nu produce nota inca.
        Assert.Null(PostingAdapters.CommercialPaper(Paper(received, 1, 2, 1000m, customer)));
        Assert.Null(PostingAdapters.CommercialPaper(Paper(received, 1, 1, 1000m, customer) with { AmountRon = null }));

        // Refuzul inverseaza nota inregistrarii, cu aceleasi conturi.
        var refused = await Post(PostingAdapters.CommercialPaper(Paper(received, 1, 4, 1000m, customer))!);
        Assert.True(refused.Posted, refused.Details);
        Assert.Equal((byte)3, await Query<byte>("SELECT Status FROM fin.JournalEntry WHERE Id = @Id", new { Id = registered.EntryId }));
        Assert.Equal(registered.EntryId, await Query<long>("SELECT ReversalOfId FROM fin.JournalEntry WHERE Id = @Id", new { Id = refused.EntryId }));

        // Efectul emis: 401 = 403 pe furnizor.
        var issued = await Post(PostingAdapters.CommercialPaper(Paper((int)Interlocked.Increment(ref sequence), 2, 1, 500m, supplier))!);
        Assert.Equal([("401", (byte)1, 500m, (int?)supplier, (int?)null), ("403", (byte)2, 500m, null, null)], await Lines(issued.EntryId!.Value));

        // Girul: 401 = 5113 pe furnizorul caruia i s-a girat.
        var endorsed = await Post(PostingAdapters.CommercialPaper(Paper((int)Interlocked.Increment(ref sequence), 1, 5, 300m, customer) with { EndorsedToPartnerId = supplier })!);
        Assert.Equal([("401", (byte)1, 300m, (int?)supplier, (int?)null), ("5113", (byte)2, 300m, null, null)], await Lines(endorsed.EntryId!.Value));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task A_reversed_treasury_document_posts_the_inverse_entry_and_one_without_an_entry_is_a_no_op()
    {
        var center = await CostCenter();
        await Setting(PostingService.DefaultCostCenterSetting, center.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var cash = await Query<int>("""
            INSERT INTO fin.TreasuryAccount (CompanyId, Code, Name, Kind, CurrencyCode, GlAccountCode, CreatedBy)
            VALUES (@Company, @Code, N'Casa storno', 2, 'RON', '5311', 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("CASA-") });
        var documentId = (int)Interlocked.Increment(ref sequence);
        var receipt = new IncasareInregistrata(cash, TreasuryAccountKind.Cash, "Finance.CashIn", documentId, "DI 9", Day, null, null, "RON", 1m, 100m, 100m,
            [new TreasuryMovementLine(1, "INC-DIVERSE", 100m, 100m, null, null, center, null, "7588")]) { CompanyId = Database.CompanyId };
        var posted = await Post(PostingAdapters.Receipt(receipt));
        Assert.True(posted.Posted, posted.Details);

        var reversal = await Post(PostingAdapters.TreasuryReversal(new DocumentTrezorerieStornat(documentId, documentId + 1, Day)
            { CompanyId = Database.CompanyId, DocumentType = "Finance.CashIn" })!);

        Assert.True(reversal.Posted, reversal.Details);
        Assert.Equal((byte)3, await Query<byte>("SELECT Status FROM fin.JournalEntry WHERE Id = @Id", new { Id = posted.EntryId }));
        Assert.Equal(posted.EntryId, await Query<long>("SELECT ReversalOfId FROM fin.JournalEntry WHERE Id = @Id", new { Id = reversal.EntryId }));

        // Documentul fara nota (si fara rand in coada): nu e nimic de inversat, nu intra in coada.
        var unknown = new DocumentTrezorerieStornat(documentId + 500_000, documentId + 500_001, Day) { CompanyId = Database.CompanyId, DocumentType = "Finance.CashIn" };
        var nothing = await Post(PostingAdapters.TreasuryReversal(unknown)!);
        Assert.False(nothing.Posted);
        Assert.Null(nothing.Reason);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE EventId = @Id", new { Id = unknown.EventId }));
        Assert.Null(PostingAdapters.TreasuryReversal(new DocumentTrezorerieStornat(1, 2, Day) { CompanyId = Database.CompanyId }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.1")]
    public async Task Exchange_and_outflow_differences_without_a_partner_post_against_their_counter_account()
    {
        var center = await CostCenter();
        await Setting(PostingService.DefaultCostCenterSetting, center.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var id = Interlocked.Increment(ref sequence);

        // Schimb valutar cu pierdere de 50: 665 (analiticul 6651) = 581; castig la iesirea din cont: contul de trezorerie = 765 (7651).
        var loss = await Post(PostingAdapters.FxDifference(Difference(id, 2, -50m, "665", "581"))!);
        Assert.True(loss.Posted, loss.Details);
        Assert.Equal([("6651", (byte)1, 50m, (int?)null, (int?)center), ("581", (byte)2, 50m, null, null)], await Lines(loss.EntryId!.Value));
        var gain = await Post(PostingAdapters.FxDifference(Difference(id + 1, 3, 30m, "765", "5311"))!);
        Assert.Equal([("5311", (byte)1, 30m, (int?)null, (int?)null), ("7651", (byte)2, 30m, null, center)], await Lines(gain.EntryId!.Value));

        // Stornarea (desfacerea validarii liniei) vine cu suma negata, pe aceleasi conturi; fara contrapartida in eveniment nu se produce nota.
        var undone = await Post(PostingAdapters.FxDifference(Difference(id + 2, 2, -50m, "665", "581") with { IsReversal = true })!);
        Assert.True(undone.Posted, undone.Details);
        Assert.Null(PostingAdapters.FxDifference(Difference(id + 3, 2, -50m, "665", null)));
    }

    /// <summary>
    /// Diferenta de curs a unei alocari (F4 4.3; C2 3.2) schimba soldul partenerului: castigul 4111 / 401 = 7651, pierderea 6651 = 4111 / 401. Contul de rezultat
    /// din eveniment e numai al celeilalte parti a notei.
    /// </summary>
    [Theory]
    [InlineData(PartnerRole.Customer, "765", 10, "4111", "7651")]
    [InlineData(PartnerRole.Customer, "665", -10, "6651", "4111")]
    [InlineData(PartnerRole.Supplier, "765", 10, "401", "7651")]
    [InlineData(PartnerRole.Supplier, "665", -10, "6651", "401")]
    [Trait("Criteriu", "02.02-C2-3.2")]
    public async Task An_exchange_difference_of_an_allocation_is_posted_on_the_account_of_the_partner(PartnerRole role, string account, int difference, string debit, string credit)
    {
        await Setting(PostingService.DefaultCostCenterSetting, (await CostCenter()).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var partner = await NewPartner();
        var evt = new DiferentaCursInregistrata(Interlocked.Increment(ref sequence), 1, Day, partner, role, null, null, "EUR", 100m, difference, false, account, false) { CompanyId = Database.CompanyId };
        var posted = await Post(PostingAdapters.FxDifference(evt)!);
        Assert.True(posted.Posted, posted.Details);
        Assert.Equal([(debit, (byte)1, 10m), (credit, (byte)2, 10m)], (await Lines(posted.EntryId!.Value)).Select(l => (l.Item1, l.Item2, l.Item3)));
        Assert.Equal(partner, Assert.Single(await Lines(posted.EntryId!.Value), l => l.Item1 is "401" or "4111").Item4);
    }

    private DiferentaCursInregistrata Difference(long id, byte source, decimal difference, string account, string? counter) =>
        new(id, source, Day, null, null, null, null, "EUR", 1000m, difference, false, account, false) { CompanyId = Database.CompanyId, CounterGlAccountCode = counter };

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.1")]
    public async Task An_expense_report_line_paid_on_a_supplier_invoice_settles_the_supplier_payable_against_the_employee_advance()
    {
        var supplier = await NewPartner();
        var employee = await Query<int>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, @No, N'Ion', N'Test', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, No = Unique("ANG-") });
        var id = (int)Interlocked.Increment(ref sequence);

        // 401 (pe furnizor) = 542 (pe angajat); cheltuiala si TVA au venit deja din factura de la Achizitii, deci decontul nu le dubleaza.
        var posted = await Post(PostingAdapters.ExpenseReport(new DecontCheltuieliValidat(id, employee, null, 238m, 0m, 0m,
            [new DecontLinie("CAZARE", 238m, 38m, 77) { SupplierPartnerId = supplier }]) { CompanyId = Database.CompanyId }, Day));

        Assert.True(posted.Posted, posted.Details);
        var lines = await Lines(posted.EntryId!.Value);
        Assert.Equal(2, lines.Count);
        Assert.Contains(("401", (byte)1, 238m, (int?)supplier, (int?)null), lines);
        Assert.Contains(("542", (byte)2, 238m, (int?)null, (int?)null), lines);
        Assert.Equal(employee, await Query<int>("SELECT EmployeeId FROM fin.JournalLine WHERE EntryId = @Id AND Side = 2", new { Id = posted.EntryId }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.1")]
    public async Task An_expense_report_posts_the_expense_on_the_cost_center_and_project_of_each_line()
    {
        async Task<int> Dimension(string type) => await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, @type, @code, N'Test', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, type, code = Unique("D-") });
        var employee = await Query<int>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, @No, N'Ion', N'Test', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, No = Unique("ANG-") });
        var (first, second, project) = (await Dimension("COST_CENTER"), await Dimension("COST_CENTER"), await Dimension("PROJECT"));

        // Acelasi tip de cheltuiala pe doua centre: doua randuri de cheltuiala; TVA-ul si 542 raman fara dimensiuni.
        var posted = await Post(PostingAdapters.ExpenseReport(new DecontCheltuieliValidat((int)Interlocked.Increment(ref sequence), employee, null, 219m, 0m, 0m,
        [
            new DecontLinie("CAZARE", 119m, 19m, null) { CostCenterId = first, ProjectId = project },
            new DecontLinie("CAZARE", 100m, 0m, null) { CostCenterId = second },
        ]) { CompanyId = Database.CompanyId }, Day));

        Assert.True(posted.Posted, posted.Details);
        await using var connection = new SqlConnection(Database.ConnectionString);
        var lines = (await connection.QueryAsync<(byte, decimal, int?, int?)>(
            "SELECT Side, AmountRon, CostCenterId, ProjectId FROM fin.JournalLine WHERE EntryId = @Id ORDER BY Side, AmountRon, CostCenterId", new { Id = posted.EntryId }))
            .ToList();
        Assert.Equal([(1, 19m, null, null), (1, 100m, first, project), (1, 100m, second, null), (2, 219m, null, null)], lines);
    }

    private EfectComercialModificat Paper(int id, byte direction, byte status, decimal amount, int partner) =>
        new(id, direction, 1, status, amount, partner, new DateOnly(2026, 11, 13)) { CompanyId = Database.CompanyId, AmountRon = amount };

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private async Task<List<(string, byte, decimal, int?, int?)>> Lines(long entryId)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return (await connection.QueryAsync<(string, byte, decimal, int?, int?)>("""
            SELECT a.Code, l.Side, l.AmountRon, l.PartnerId, l.CostCenterId
            FROM fin.JournalLine AS l JOIN fin.GlAccount AS a ON a.Id = l.AccountId WHERE l.EntryId = @Id ORDER BY l.LineNumber
            """, new { Id = entryId })).ToList();
    }

    private FacturaEmisa Sale(int partner, decimal total, decimal vat, DateOnly date)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaEmisa(id, partner, $"FV-{id}", date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
    }

    private FacturaFurnizorValidata Purchase(int partner, decimal total, decimal vat)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaFurnizorValidata(id, partner, $"FF-{id}", Day, Day, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), total)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Database.CompanyId }.WithVat();
    }

    private async Task Setting(string code, string value)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync("""
            MERGE fin.CompanySetting AS t USING (SELECT @Company AS CompanyId, @Code AS Code) AS s ON t.CompanyId = s.CompanyId AND t.Code = s.Code
            WHEN MATCHED THEN UPDATE SET Value = @Value
            WHEN NOT MATCHED THEN INSERT (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);
            """, new { Company = Database.CompanyId, Code = code, Value = value });
    }

    private async Task<int> CostCenter()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("VZ") });
    }
}
