using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Planning;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Bank;
using Erp.Finance.Tests.Bank;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>Propunerile de plata (02.02, F5 3.1–3.3, 4.1–4.3): construirea cu excluderi si bani disponibili, aprobarea pe trei niveluri, generarea OP-urilor.</summary>
[Trait("Category", "Integration")]
public sealed class PaymentProposalIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    private static long invoiceSequence = DateTime.UtcNow.Ticks % 1_000_000_000;

    public PaymentProposalIntegrationTests(FinanceDatabase database) : base(database)
    {
        Permissions.UnionWith([FinancePermissions.PaymentProposalView, FinancePermissions.PaymentProposalCreate, FinancePermissions.PaymentProposalApprove,
            FinancePermissions.PaymentProposalGenerateOrders, FinancePermissions.PaymentApprovalRuleManage, FinancePermissions.BankView,
            FinancePermissions.BankStatementImport, FinancePermissions.PaymentOrderCreate, FinancePermissions.PaymentOrderValidate]);
    }

    private int Company => Database.PlanningCompanyId;

    private Task<T> As<T>(int user, MediatR.IRequest<T> request) => Send(request, user, Company);

    [Fact]
    [Trait("Criteriu", "02.02-F5-A1")]
    [Trait("Criteriu", "02.02-F5-A2")]
    [Trait("Criteriu", "02.02-F5-A3")]
    [Trait("Criteriu", "02.02-F5-A4")]
    [Trait("Criteriu", "02.02-F5-A5")]
    [Trait("Criteriu", "02.02-F5-A6")]
    [Trait("Criteriu", "02.02-F5-A7")]
    [Trait("Criteriu", "02.02-F5-A8")]
    public async Task A_proposal_excludes_blocked_invoices_needs_three_ordered_approvers_and_generates_validated_orders()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, iban) = await NewBank("RON", Company);
        await Import(account, StatementFiles.Camt053(iban, "RON", 250_000m, [new TestEntry(today.AddDays(-1), 0.01m, Unique("SOLD"))], "1"), companyId: Company);
        var (author, chief, financial, general, stranger) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"), await NewUser("df", "DIRECTOR_FINANCIAR"),
            await NewUser("dg", "DIRECTOR_GENERAL"), await NewUser("fara-rol"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF")),
            new ApprovalRuleInput(2, "50000", 1, await RoleId("DIRECTOR_FINANCIAR")), new ApprovalRuleInput(3, "250000", 1, await RoleId("DIRECTOR_GENERAL"))]));

        var supplier = await Supplier();
        var big = await Invoice(supplier, 200_000m, today.AddDays(-5));
        var second = await Invoice(supplier, 100_000m, today.AddDays(-3));
        var disputed = await Invoice(supplier, 5_000m, today.AddDays(-2));
        var blocked = await Invoice(supplier, 10_000m, today.AddDays(-2));
        await Execute("UPDATE fin.OpenItem SET IsDisputed = 1 WHERE Id = @Id; UPDATE fin.OpenItem SET IsBlockedForPayment = 1 WHERE Id = @Blocked",
            new { Id = disputed, Blocked = blocked });

        // A3: cu bani disponibili (250.000), prima factura intra, a doua ramane respinsa „fonduri insuficiente”.
        var limited = await As(author, new BuildPaymentProposal("Limitat", today, today, account, [supplier], LimitToAvailableFunds: true));
        var limitedDetail = await As(author, new GetPaymentProposal(limited.Id));
        Assert.Equal([(big, ProposalLineStatus.Proposed), (second, ProposalLineStatus.Rejected)],
            limitedDetail.Lines.Select(l => (l.OpenItemId, l.LineStatus)));
        Assert.Equal("Fonduri insuficiente", limitedDetail.Lines[1].RejectReason);
        await As(author, new DeletePaymentProposal(limited.Id, limited.RowVersion));

        // Din Scadentar se trimit numai partidele alese („Trimite in propunere de plata”).
        var chosen = await As(author, new BuildPaymentProposal("Alese", today, today, account, OpenItemIds: [second]));
        Assert.Equal([second], (await As(author, new GetPaymentProposal(chosen.Id))).Lines.Select(l => l.OpenItemId));
        await As(author, new DeletePaymentProposal(chosen.Id, chosen.RowVersion));

        // A1: litigiul si blocarea se exclud; A2: o factura nu intra in doua propuneri active.
        var proposal = await As(author, new BuildPaymentProposal("Plati luna", today, today, account, [supplier]));
        var detail = await As(author, new GetPaymentProposal(proposal.Id));
        Assert.Equal([big, second], detail.Lines.Select(l => l.OpenItemId));
        Assert.Empty((await As(author, new GetPaymentProposal((await As(author, new BuildPaymentProposal(null, today, today, account, [supplier]))).Id))).Lines);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => InTransaction(sp => sp.GetRequiredService<IPaymentProposalStore>().SaveAsync(Company, null, null,
            today, today, today, account, [new ProposalLineRecord(1, big, supplier, today, "RON", 200_000m, 1m, 1m, account, 3, [], ProposalLineStatus.Proposed, null)],
            [], null, author, Ct), Company));
        Assert.Equal(51707, duplicate.Number);

        // A4: 300.000 lei cer trei niveluri, in ordine, de trei utilizatori diferiti, niciunul autorul.
        var submitted = await As(author, new SubmitPaymentProposal(proposal.Id, detail.RowVersion));
        Assert.Equal(3, (await As(author, new GetPaymentProposal(proposal.Id))).RequiredApprovalLevel);
        Assert.Equal("FIN_PROPOSAL_APPROVER_NOT_ALLOWED", (await Refused(() => As(financial, Decide(proposal.Id, submitted.RowVersion)))).Code);
        var first = await As(chief, Decide(proposal.Id, submitted.RowVersion));
        Assert.Equal("FIN_PROPOSAL_SAME_APPROVER_TWICE", (await Refused(() => As(chief, Decide(proposal.Id, first.RowVersion)))).Code);
        var secondLevel = await As(financial, Decide(proposal.Id, first.RowVersion));
        Assert.Equal("FIN_PROPOSAL_SELF_APPROVAL", (await Refused(() => As(author, Decide(proposal.Id, secondLevel.RowVersion)))).Code);
        Assert.Equal("FIN_PROPOSAL_APPROVER_NOT_ALLOWED", (await Refused(() => As(stranger, Decide(proposal.Id, secondLevel.RowVersion)))).Code);
        var approved = await As(general, Decide(proposal.Id, secondLevel.RowVersion));
        Assert.Equal(ProposalStatus.Approved, (await As(author, new GetPaymentProposal(proposal.Id))).Status);

        // A5: retragerea anuleaza aprobarile; retrimiterea porneste de la nivelul 1 (sefului i se cere din nou).
        var withdrawn = await As(author, new WithdrawPaymentProposal(proposal.Id, "Schimbare de data", approved.RowVersion));
        var resubmitted = await As(author, new SubmitPaymentProposal(proposal.Id, withdrawn.RowVersion));
        var again = await As(author, new GetPaymentProposal(proposal.Id));
        Assert.Equal((ProposalStatus.InApproval, 0, 2), (again.Status, again.CurrentApprovalLevel, again.SubmissionNo));
        Assert.Equal("FIN_PROPOSAL_APPROVER_NOT_ALLOWED", (await Refused(() => As(general, Decide(proposal.Id, resubmitted.RowVersion)))).Code);
        var v1 = await As(chief, Decide(proposal.Id, resubmitted.RowVersion));
        var v2 = await As(financial, Decide(proposal.Id, v1.RowVersion));
        await As(general, Decide(proposal.Id, v2.RowVersion));

        // A7: a doua factura e platita intre aprobare si generare; A6, A8: un OP validat pentru furnizor, factura stinsa, aprobat de ultimul aprobator.
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Company, supplier, PartnerRole.Supplier,
            "Finance.CashDocument", Interlocked.Increment(ref invoiceSequence), "", "PLATA-MANUALA", today, "RON", 1m, 100_000m, 100_000m, false,
            [new SettlementTarget(second, null)], false), Ct), Company);
        var generated = await As(chief, new GeneratePaymentOrders(proposal.Id));
        var order = Assert.Single(generated.PaymentOrderIds);
        Assert.Contains(generated.Skipped, s => s.Contains("plătită", StringComparison.Ordinal));
        Assert.True(generated.ApprovalSatisfied);
        Assert.Equal(((byte)2, (byte)3, general, proposal.Id), await Query<(byte, byte, int, int)>(
            "SELECT Status, Origin, ApprovedBy, SourceProposalId FROM fin.PaymentOrder WHERE Id = @Id", new { Id = order }));
        // Detaliile platii spun numarul furnizorului, pe care il recunoaste cine o primeste (F2 3.6).
        var paidNumber = await Query<string>("SELECT SupplierDocNo FROM fin.OpenItem WHERE Id = @Id", new { Id = big });
        Assert.StartsWith("TR ", paidNumber, StringComparison.Ordinal);
        Assert.Equal($"Plata fact. {paidNumber}", await Query<string>("SELECT RemittanceInfo FROM fin.PaymentOrder WHERE Id = @Id", new { Id = order }));
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = big }));
        var final = await As(author, new GetPaymentProposal(proposal.Id));
        Assert.Equal((ProposalStatus.Generated, ProposalLineStatus.Generated, ProposalLineStatus.Skipped),
            (final.Status, final.Lines[0].LineStatus, final.Lines[1].LineStatus));

        // A8: cand ultimul aprobator genereaza el insusi, OP-ul ramane de aprobat in F2.
        var small = await Invoice(supplier, 1_000m, today.AddDays(-1));
        var own = await As(author, new BuildPaymentProposal(null, today, today, account, [supplier]));
        var ownSubmitted = await As(author, new SubmitPaymentProposal(own.Id, (await As(author, new GetPaymentProposal(own.Id))).RowVersion));
        await As(chief, Decide(own.Id, ownSubmitted.RowVersion));
        var ownOrders = await As(chief, new GeneratePaymentOrders(own.Id));
        Assert.False(ownOrders.ApprovalSatisfied);
        Assert.Null(await Query<int?>("SELECT ApprovedBy FROM fin.PaymentOrder WHERE Id = @Id", new { Id = Assert.Single(ownOrders.PaymentOrderIds) }));
        _ = small;
    }

    [Fact]
    [Trait("Criteriu", "02.02-F5-4.2")]
    public async Task Approvers_are_notified_per_level_reminded_after_a_day_and_the_administrator_is_alerted_when_nobody_can_approve()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (author, chief, financial, admin) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"), await NewUser("df", "DIRECTOR_FINANCIAR"), await NewUser("adm", "ADMIN"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF")), new ApprovalRuleInput(2, "50000", 1, await RoleId("DIRECTOR_FINANCIAR"))]));

        var supplier = await Supplier();
        await Invoice(supplier, 60_000m, today.AddDays(-2));
        var proposal = await As(author, new BuildPaymentProposal("Notificari", today, today, account, [supplier]));
        var submitted = await As(author, new SubmitPaymentProposal(proposal.Id, (await As(author, new GetPaymentProposal(proposal.Id))).RowVersion));

        // La trimitere sunt anuntati aprobatorii nivelului 1, nu autorul si nu cei ai nivelului 2.
        Assert.Equal((1, 0, 0), (await Pending(chief, proposal.Id), await Pending(financial, proposal.Id), await Pending(author, proposal.Id)));

        // Reamintirea vine dupa 24 de ore fara decizie, o singura data, si numai nivelului care asteapta (deciziile sunt imutabile: se intarzie trimiterea).
        Assert.Equal(0, await As(chief, new RemindPaymentProposalApprovers()));
        await Execute("UPDATE fin.PaymentProposal SET SubmittedAt = DATEADD(HOUR, -25, SubmittedAt) WHERE Id = @Id", new { Id = proposal.Id });
        Assert.True(await As(chief, new RemindPaymentProposalApprovers()) >= 1);
        Assert.Equal((2, 0), (await Pending(chief, proposal.Id), await Pending(financial, proposal.Id)));
        await As(chief, new RemindPaymentProposalApprovers());
        Assert.Equal(2, await Pending(chief, proposal.Id));

        // Dupa nivelul 1 sunt anuntati aprobatorii nivelului 2; seful nu mai primeste nimic.
        var first = await As(chief, Decide(proposal.Id, (await As(author, new GetPaymentProposal(proposal.Id))).RowVersion));
        Assert.Equal((2, 1), (await Pending(chief, proposal.Id), await Pending(financial, proposal.Id)));

        // Rolul din regula nu are niciun utilizator: Administratorul primeste alerta, o singura data pe nivel si trimitere.
        await As(financial, new DecidePaymentProposal(proposal.Id, ApprovalDecision.Return, "Refacere", null, first.RowVersion));
        var empty = await Query<int>("INSERT INTO core.Role (Code, Name, IsSystem, CreatedBy) OUTPUT inserted.Id VALUES (@Code, N'Rol fara utilizatori', 0, 1)", new { Code = Unique("VID") });
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, empty)]));
        await As(author, new SubmitPaymentProposal(proposal.Id, (await As(author, new GetPaymentProposal(proposal.Id))).RowVersion));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @User AND TypeCode = 'Fin.PaymentProposalNoApprover' AND EntityId = @Id",
            new { User = admin, Id = proposal.Id }));
    }

    /// <summary>R98 (hotarat 17.12.2026): blocarea la plati de pe fisa partenerului opreste platile furnizorului in orice firma, nu si incasarile sau restituirile.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task A_supplier_blocked_for_payments_on_the_partner_card_is_not_paid_in_any_way_until_it_is_unblocked()
    {
        Permissions.UnionWith([FinancePermissions.PartnerBalanceView]);
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (author, chief) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF"))]));
        var (supplier, other) = (await Supplier(), await Supplier());
        var invoice = await Invoice(supplier, 300m, today.AddDays(-3));
        var foreign = await Invoice(other, 50m, today.AddDays(-3));
        var early = await As(author, new BuildPaymentProposal("Inainte de blocare", today, today, account, [supplier]));
        var submitted = await As(author, new SubmitPaymentProposal(early.Id, (await As(author, new GetPaymentProposal(early.Id))).RowVersion));
        await As(chief, Decide(early.Id, submitted.RowVersion));
        var second = await Invoice(supplier, 120m, today.AddDays(-2));

        Task Block(byte blockedFor) => Execute("""
            DELETE FROM core.PartnerBlock WHERE PartnerId = @Id;
            INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
            VALUES (@Id, @BlockedFor, N'Litigiu', SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
            """, new { Id = supplier, BlockedFor = blockedFor });
        async Task<PaymentSettlementResult> Pay(PartnerRole role, bool isRefund, decimal amount, params SettlementTarget[] targets)
        {
            PaymentSettlementResult result = null!;
            await InTransaction(async sp => result = await sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Company, supplier, role,
                "Finance.CashDocument", Interlocked.Increment(ref invoiceSequence), "", "PLATA-R98", today, "RON", 1m, amount, amount, isRefund, targets, false), Ct), Company);
            return result;
        }

        async Task<bool> MarkedInSchedule() =>
            Assert.Single(await As(author, new GetDueItems(PartnerRole.Supplier, today, Overdue: true)), i => i.OpenItemId == second).PartnerBlocked;

        // Blocarea la vanzare si achizitie nu opreste platile.
        await Block(3);
        Assert.False(await MarkedInSchedule());

        await Block(4);
        Assert.True(await MarkedInSchedule());
        var proposal = await As(author, new BuildPaymentProposal(null, today, today, account, [supplier, other]));
        Assert.Equal([foreign], (await As(author, new GetPaymentProposal(proposal.Id))).Lines.Select(l => l.OpenItemId));
        await As(author, new DeletePaymentProposal(proposal.Id, proposal.RowVersion));
        var orders = await Assert.ThrowsAsync<ErpValidationException>(() => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [second])));
        Assert.Contains("este blocat la plată", Assert.Single(orders.Errors["openItemIds"]), StringComparison.Ordinal);
        var refused = await Refused(() => Pay(PartnerRole.Supplier, false, 120m, new SettlementTarget(second, null)));
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", refused.Code);
        Assert.Contains("Litigiu (blocat pentru plăți pe fișa partenerului)", refused.Message, StringComparison.Ordinal);

        // Incasarea de la el (client) si restituirea primita de la furnizor raman permise.
        await Pay(PartnerRole.Customer, false, 10m);
        await Pay(PartnerRole.Supplier, true, 5m);
        var generated = await As(chief, new GeneratePaymentOrders(early.Id));
        Assert.Empty(generated.PaymentOrderIds);
        Assert.Contains("plata e blocată", Assert.Single(generated.Skipped), StringComparison.Ordinal);

        await Execute("DELETE FROM core.PartnerBlock WHERE PartnerId = @Id", new { Id = supplier });
        Assert.Single(await As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice])));
        await Pay(PartnerRole.Supplier, false, 120m, new SettlementTarget(second, null));
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = second }));

        // Un avans platit inainte de blocare (factura de 300 inchisa, 70 raman) nu se aloca singur pe factura venita cat timp furnizorul e blocat.
        await Pay(PartnerRole.Supplier, false, 370m);
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = invoice }));
        await Block(4);
        var late = await Invoice(supplier, 70m, today);
        Assert.Equal(-70m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = late }));
        await Execute("DELETE FROM core.PartnerBlock WHERE PartnerId = @Id", new { Id = supplier });
        var afterwards = await Invoice(supplier, 30m, today);
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = afterwards }));
    }

    /// <summary>
    /// R123 (N5.6, SP-24): dupa unirea a doi furnizori, partidele raman pe cel unit, dar profilul si conturile bancare trec pe cel pastrat. Propunerea,
    /// scadentarul si ordinele de plata folosesc furnizorul efectiv: nume, cont bancar, filtru si, mai ales, blocarea la plata.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.6")]
    [Trait("Criteriu", "02.02-F5-A1")]
    public async Task After_a_merge_the_invoices_of_the_merged_supplier_are_proposed_blocked_and_paid_on_the_kept_one()
    {
        Permissions.UnionWith([FinancePermissions.PartnerBalanceView, FinancePermissions.PartnerProfileManage,
            FinancePermissions.OpenItemBlockPayment]);
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (author, chief) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF"))]));
        var (kept, merged, other) = (await Supplier(), await Supplier(), await Supplier());
        await Execute("UPDATE core.Partner SET Name = N'Furnizor Păstrat SRL' WHERE Id = @Id", new { Id = kept });
        // Furnizorul pastrat nu are cont propriu: plata se face in contul preluat de la cel unit.
        await Execute("DELETE FROM core.PartnerBankAccount WHERE PartnerId = @Id", new { Id = kept });
        var bankAccount = await Query<int>("SELECT Id FROM core.PartnerBankAccount WHERE PartnerId = @Id", new { Id = merged });

        // Propunerea aprobata inainte de unire ramane pe furnizorul unit; alta factura a lui e inca nepropusa.
        var approvedInvoice = await Invoice(merged, 700m, today.AddDays(-5));
        var keptInvoice = await Invoice(kept, 20m, today.AddDays(-4));
        var early = await As(author, new BuildPaymentProposal("Inainte de unire", today, today, account, [merged, kept]));
        async Task<int> PartnerCount() => (await As(author, new GetPaymentProposals())).Single(p => p.Id == early.Id).PartnerCount;
        Assert.Equal(2, await PartnerCount());
        var submitted = await As(author, new SubmitPaymentProposal(early.Id, (await As(author, new GetPaymentProposal(early.Id))).RowVersion));
        await As(chief, Decide(early.Id, submitted.RowVersion));
        var invoice = await Invoice(merged, 300m, today.AddDays(-3));
        var foreign = await Invoice(other, 50m, today.AddDays(-3));
        var missingFromSpv = await Invoice(merged, 40m, today.AddDays(-2));
        await Execute("UPDATE fin.OpenItem SET EInvoiceStatus = @Status WHERE Id = @Id", new { Id = missingFromSpv, Status = (byte)EInvoiceStatus.NotReceivedFromSpv });
        await MergePartners(kept, merged, Company);
        Assert.Equal(1, await PartnerCount());

        // Filtrul pe oricare din cei doi da partida, pe furnizorul pastrat, cu contul lui; furnizorul strain nu apare.
        foreach (var filter in new[] { kept, merged })
        {
            var draft = await As(author, new BuildPaymentProposal(null, today, today, account, [filter]));
            var draftLines = (await As(author, new GetPaymentProposal(draft.Id))).Lines;
            Assert.Equal([invoice, missingFromSpv], draftLines.Select(l => l.OpenItemId));
            Assert.Contains("Factură neprimită în SPV", draftLines[1].Warnings);
            var line = draftLines[0];
            Assert.Equal((invoice, kept, "Furnizor Păstrat SRL"), (line.OpenItemId, line.PartnerId, line.PartnerName));
            Assert.DoesNotContain(line.Warnings, w => w.Contains("cont bancar", StringComparison.Ordinal));
            await As(author, new DeletePaymentProposal(draft.Id, draft.RowVersion));
        }

        // Scutirea de SPV e a celui pastrat: cu el in afara Romaniei, factura celui unit nu mai e semnalata.
        await Execute("UPDATE core.Partner SET CountryCode = 'DE', CountyCode = NULL WHERE Id = @Id", new { Id = kept });
        var exempt = await As(author, new BuildPaymentProposal(null, today, today, account, [kept]));
        Assert.DoesNotContain((await As(author, new GetPaymentProposal(exempt.Id))).Lines, l => l.Warnings.Contains("Factură neprimită în SPV"));
        await As(author, new DeletePaymentProposal(exempt.Id, exempt.RowVersion));
        Assert.True(Assert.Single(await As(author, new GetDueItems(PartnerRole.Supplier, today, Overdue: true)), i => i.OpenItemId == missingFromSpv).SpvExempt);

        // Blocarea la plata a celui pastrat opreste si facturile celui unit: propunere, scadentar, ordine de plata, plata directa.
        async Task Block(bool blocked)
        {
            // Profilul cerut pe partenerul unit e cel al pastratului.
            var profile = await As(author, new GetPartnerFinanceProfile(merged, PartnerRole.Supplier));
            Assert.Equal(kept, profile.PartnerId);
            await As(author, new SavePartnerFinanceProfile(merged, PartnerRole.Supplier, profile.AutoAllocationMode, "0", 0, false, false, blocked,
                blocked ? "Litigiu" : null, null, profile.RowVersion));
        }

        await Block(true);
        Assert.Equal(kept, await Query<int>("SELECT TOP (1) EntityId FROM core.AuditEntry WHERE EntityType = 'Fin.PartnerProfile' AND UserId = @User ORDER BY Id DESC",
            new { User = author }));
        Assert.Equal([(kept, true), (merged, false)], await QueryList<(int, bool)>(
            "SELECT PartnerId, IsPaymentBlocked FROM fin.PartnerFinanceProfile WHERE CompanyId = @Company AND Role = 2 AND PartnerId IN (@Kept, @Merged) ORDER BY PartnerId",
            new { Company, Kept = kept, Merged = merged }));
        var empty = await As(author, new BuildPaymentProposal(null, today, today, account, [kept, merged, other]));
        Assert.Equal([foreign], (await As(author, new GetPaymentProposal(empty.Id))).Lines.Select(l => l.OpenItemId));
        await As(author, new DeletePaymentProposal(empty.Id, empty.RowVersion));
        var due = Assert.Single(await As(author, new GetDueItems(PartnerRole.Supplier, today, Overdue: true)), i => i.OpenItemId == invoice);
        Assert.Equal((kept, "Furnizor Păstrat SRL", true, bankAccount), (due.PartnerId, due.PartnerName, due.PartnerBlocked, due.PartnerBankAccountId));
        var refused = await Assert.ThrowsAsync<ErpValidationException>(() => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice])));
        Assert.Contains("este blocat la plată", Assert.Single(refused.Errors["openItemIds"]), StringComparison.Ordinal);
        Assert.Equal("FIN_OPEN_ITEM_BLOCKED_FOR_PAYMENT", (await Refused(() => InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(
            new PaymentSettlementRequest(Company, merged, PartnerRole.Supplier, "Finance.CashDocument", Interlocked.Increment(ref invoiceSequence), "", "PLATA-UNIT", today,
                "RON", 1m, 300m, 300m, false, [new SettlementTarget(invoice, null)], false), Ct), Company))).Code);
        await Block(false);

        // Deblocat: propunerea aprobata inainte de unire si „Creează OP-uri” platesc furnizorul pastrat, in contul preluat.
        var generated = await As(chief, new GeneratePaymentOrders(early.Id));
        Assert.Empty(generated.Skipped);
        var fromInvoices = await As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice]));
        foreach (var order in new[] { Assert.Single(generated.PaymentOrderIds), Assert.Single(fromInvoices) })
        {
            Assert.Equal((kept, bankAccount, "Furnizor Păstrat SRL"), await Query<(int, int, string)>(
                "SELECT PartnerId, PartnerBankAccountId, BeneficiaryName FROM fin.PaymentOrder WHERE Id = @Id", new { Id = order }));
        }

        Assert.Equal(0m, await Query<decimal>("SELECT SUM(OpenAmount) FROM fin.OpenItem WHERE Id IN (@A, @B)", new { A = approvedInvoice, B = keptInvoice }));
    }

    /// <summary>R245: factura de pe un ordin de plata in ciorna nu se propune, iar la generare linia ei se sare, cu motiv; restul se platesc.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A7")]
    public async Task An_invoice_on_a_draft_order_is_not_proposed_and_is_skipped_when_the_orders_are_generated()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (author, chief) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF"))]));
        var supplier = await Supplier();
        var (drafted, free) = (await Invoice(supplier, 300m, today.AddDays(-3)), await Invoice(supplier, 50m, today.AddDays(-2)));

        // Aprobata inainte de ordinul in ciorna: la generare, linia facturii de pe el se sare.
        var proposal = await As(author, new BuildPaymentProposal(null, today, today, account, [supplier]));
        var submitted = await As(author, new SubmitPaymentProposal(proposal.Id, (await As(author, new GetPaymentProposal(proposal.Id))).RowVersion));
        await As(chief, Decide(proposal.Id, submitted.RowVersion));
        Assert.Single(await As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [drafted])));
        var generated = await As(chief, new GeneratePaymentOrders(proposal.Id));
        Assert.Single(generated.PaymentOrderIds);
        Assert.Contains("factura e deja pe un ordin de plată în ciornă", Assert.Single(generated.Skipped), StringComparison.Ordinal);
        Assert.Equal((-300m, 0m), await Query<(decimal, decimal)>("SELECT (SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Drafted), (SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Free)",
            new { Drafted = drafted, Free = free }));

        // O propunere noua nu o mai ia; ceruta anume, din Scadentar, spune de ce.
        var next = await Invoice(supplier, 70m, today.AddDays(-1));
        var again = await As(author, new BuildPaymentProposal(null, today, today, account, [supplier]));
        Assert.Equal([next], (await As(author, new GetPaymentProposal(again.Id))).Lines.Select(l => l.OpenItemId));
        var refused = await Assert.ThrowsAsync<ErpValidationException>(() => As(author, new BuildPaymentProposal(null, today, today, account, OpenItemIds: [drafted])));
        Assert.Contains("pe un ordin de plată în ciornă", Assert.Single(refused.Errors["openItemIds"]), StringComparison.Ordinal);
    }

    /// <summary>
    /// R251: din Scadentar, ordinul de plata ia numai ratele alese; ratele de pe un ordin in ciorna nu se mai pot alege, celelalte da. O rata a altei facturi
    /// sau una platita intre timp se refuza.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A7")]
    public async Task An_order_made_from_chosen_instalments_pays_only_those_and_leaves_the_others_payable()
    {
        Permissions.Add(FinancePermissions.PartnerBalanceView);
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var author = await NewUser("autor");
        var supplier = await Supplier();
        var invoice = await InvoiceInRates(supplier, (today.AddDays(-10), 100m), (today.AddDays(-5), 120m), (today.AddDays(20), 80m));
        var other = await InvoiceInRates(supplier, (today.AddDays(-9), 10m), (today.AddDays(-4), 20m));

        async Task<List<DueItemDto>> Overdue() => [.. (await As(author, new GetDueItems(PartnerRole.Supplier, today, true))).Where(i => i.OpenItemId == invoice)];
        var rates = await Overdue();
        Assert.Equal([(100m, false), (120m, false)], rates.Select(r => (TextDecimal.Parse(r.OpenAmount), r.IsOnDraftOrder)));
        var later = Assert.Single(await As(author, new GetDueItems(PartnerRole.Supplier, today.AddDays(20))), i => i.OpenItemId == invoice);

        // Doua rate ale aceleiasi facturi: un ordin, o linie, suma lor.
        var both = Assert.Single(await As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice], [.. rates.Select(r => r.ScheduleId!.Value)])));
        Assert.Equal((220m, 1), await Query<(decimal, int)>("SELECT SUM(Amount), COUNT(*) FROM fin.PaymentOrderLine WHERE PaymentOrderId = @Id", new { Id = both }));
        Assert.All(await Overdue(), r => Assert.True(r.IsOnDraftOrder));
        Assert.False(Assert.Single(await As(author, new GetDueItems(PartnerRole.Supplier, today.AddDays(20))), i => i.OpenItemId == invoice).IsOnDraftOrder);

        // O rata de pe ciorna, factura intreaga (are rate pe ciorna) si rata altei facturi se refuza; rata neatinsa se poate plati.
        async Task<string> Refusal(params long[] schedules) => Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(
            () => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice], schedules)))).Errors["openItemIds"]);
        Assert.Contains("este deja pe un ordin de plată în ciornă", await Refusal(rates[1].ScheduleId!.Value), StringComparison.Ordinal);
        Assert.Contains("este deja pe un ordin de plată în ciornă", await Refusal(), StringComparison.Ordinal);
        var foreign = await Query<long>("SELECT TOP (1) Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY Id", new { Id = other });
        Assert.Contains("o rată aleasă nu mai este de plată", await Refusal(later.ScheduleId!.Value, foreign), StringComparison.Ordinal);
        var last = Assert.Single(await As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice], [later.ScheduleId!.Value])));
        Assert.Equal(80m, await Query<decimal>("SELECT Amount FROM fin.PaymentOrder WHERE Id = @Id", new { Id = last }));

        // Propunerea de plata refuza la fel, cu motivul fiecarei facturi, in loc sa lase tacut deoparte ce nu mai poate intra.
        async Task<string> ProposalRefusal(long[] invoices, params long[] schedules) => Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(
            () => As(author, new BuildPaymentProposal(null, today, today, account, OpenItemIds: invoices, ScheduleIds: schedules)))).Errors["openItemIds"]);
        var free = await Invoice(supplier, 15m, today.AddDays(-1));
        Assert.Contains("este deja pe un ordin de plată în ciornă", await ProposalRefusal([free, invoice], rates[1].ScheduleId!.Value), StringComparison.Ordinal);
        Assert.Contains("o rată aleasă nu mai este de plată", await ProposalRefusal([free], foreign), StringComparison.Ordinal);
        Assert.Contains("scheduleIds", (await Assert.ThrowsAsync<ErpValidationException>(
            () => As(author, new BuildPaymentProposal(null, today, today, account, ScheduleIds: [foreign])))).Errors.Keys, StringComparer.OrdinalIgnoreCase);
        var proposed = await As(author, new BuildPaymentProposal(null, today, today, account, OpenItemIds: [free]));
        Assert.Contains("este deja în altă propunere de plată", await ProposalRefusal([other, free]), StringComparison.Ordinal);
        await As(author, new DeletePaymentProposal(proposed.Id, proposed.RowVersion));

        // O factura de avans nu intra in propuneri si o spune cu motivul ei; filtrele nu se combina cu facturile alese, ca nimic sa nu ramana deoparte tacut.
        var advance = await Invoice(supplier, 25m, today.AddDays(-1), isAdvance: true);
        var advanceRefusal = await ProposalRefusal([free, advance]);
        Assert.Contains("este o factură de avans", advanceRefusal, StringComparison.Ordinal);
        Assert.DoesNotContain("este deja în altă propunere", advanceRefusal, StringComparison.Ordinal);
        foreach (var filtered in new BuildPaymentProposal[]
        {
            new(null, today, today, account, PartnerIds: [supplier], OpenItemIds: [free]), new(null, today, today, account, Currencies: ["RON"], OpenItemIds: [free]),
            new(null, today, today, account, MaxPriority: 4, OpenItemIds: [free]), new(null, today, today, account, MinAmountRon: "100", OpenItemIds: [free]),
        })
        {
            Assert.Contains("filtrele", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(() => As(author, filtered))).Errors["openItemIds"]),
                StringComparison.Ordinal);
        }

        // Factura si rata altei firme nu exista pentru firma curenta (SP-25), nici cand un ordin le numeste.
        var abroad = await InvoiceInRates(supplier, Database.OtherCompanyId, (today.AddDays(-3), 30m), (today.AddDays(-2), 40m));
        var abroadRate = await Query<long>("SELECT TOP (1) Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY Id", new { Id = abroad });
        Assert.Contains("o rată aleasă nu mai este de plată", await Refusal(later.ScheduleId!.Value, abroadRate), StringComparison.Ordinal);
        Assert.Contains($"partida {abroad} nu există", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(
            () => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [abroad], [abroadRate])))).Errors["openItemIds"]), StringComparison.Ordinal);
        Assert.Contains($"partida {abroad} nu există", await ProposalRefusal([abroad], abroadRate), StringComparison.Ordinal);
        var naming = await As(author, await DraftFor(account, supplier, "30", abroad));
        Assert.Equal($"OI:{abroad}", Assert.Single((await As(author, new Application.Bank.GetPaymentOrder(naming.Id))).Lines).InvoiceText);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.fn_PaymentOrder_DraftedItems(@Company) WHERE OpenItemId = @Id", new { Company, Id = abroad }));

        // Rata platita intre timp nu mai e de ales.
        var paid = await Query<long>("SELECT TOP (1) Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY Id", new { Id = other });
        await Pay(supplier, other, 10m, today);
        Assert.Contains("o rată aleasă nu mai este de plată", Assert.Single((await Assert.ThrowsAsync<ErpValidationException>(
            () => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [other], [paid])))).Errors["openItemIds"]), StringComparison.Ordinal);
    }

    /// <summary>
    /// R251: propunerea ia numai ratele scadente (sau cele alese in Scadentar), fara cele de pe un ordin in ciorna, iar la generare sare rata platita intre
    /// timp, in loc sa plateasca in locul ei una care nu e scadenta.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A7")]
    public async Task A_proposal_takes_only_the_due_instalments_and_skips_one_paid_in_the_meantime()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (author, chief) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF"))]));
        async Task<ProposalLineDto> Proposed(int supplier, long[]? invoices = null, long[]? schedules = null)
        {
            var id = (await As(author, new BuildPaymentProposal(null, today, today, account, invoices is null ? [supplier] : null, OpenItemIds: invoices, ScheduleIds: schedules))).Id;
            var line = Assert.Single((await As(author, new GetPaymentProposal(id))).Lines);
            await As(author, new DeletePaymentProposal(id, (await As(author, new GetPaymentProposal(id))).RowVersion));
            return line;
        }

        var supplier = await Supplier();
        var invoice = await InvoiceInRates(supplier, (today.AddDays(-10), 100m), (today, 120m), (today.AddDays(1), 80m));
        var rates = (await QueryList<long>("SELECT Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY DueDate", new { Id = invoice })).ToArray();
        var due = await Proposed(supplier);
        Assert.Equal((220m, 300m, today.AddDays(-10)), (TextDecimal.Parse(due.ProposedAmount), TextDecimal.Parse(due.OpenAmount), due.DueDate));
        Assert.Contains("Plată parțială", due.Warnings);
        var chosen = await Proposed(supplier, [invoice], [rates[1]]);
        Assert.Equal((120m, today), (TextDecimal.Parse(chosen.ProposedAmount), chosen.DueDate));

        // Prima rata e pe un ordin in ciorna: se propune numai a doua, iar restul de propus nu cuprinde ce e pe ordin.
        await As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice], [rates[0]]));
        var afterDraft = await Proposed(supplier);
        Assert.Equal((120m, 200m, today), (TextDecimal.Parse(afterDraft.ProposedAmount), TextDecimal.Parse(afterDraft.OpenAmount), afterDraft.DueDate));

        // Doua facturi cu cate o rata scadenta; a uneia se plateste separat inainte de generare.
        var second = await Supplier();
        var (paidRate, unpaidRate) = (await InvoiceInRates(second, (today.AddDays(-2), 50m), (today.AddDays(30), 50m)),
            await InvoiceInRates(second, (today.AddDays(-1), 60m), (today.AddDays(30), 60m)));
        var proposal = await As(author, new BuildPaymentProposal(null, today, today, account, [second]));
        var submitted = await As(author, new SubmitPaymentProposal(proposal.Id, (await As(author, new GetPaymentProposal(proposal.Id))).RowVersion));
        await As(chief, Decide(proposal.Id, submitted.RowVersion));
        await Pay(second, paidRate, 50m, today);
        var generated = await As(chief, new GeneratePaymentOrders(proposal.Id));
        Assert.Contains("rata a fost plătită sau stornată între timp", Assert.Single(generated.Skipped), StringComparison.Ordinal);
        Assert.Equal(60m, await Query<decimal>("SELECT Amount FROM fin.PaymentOrder WHERE Id = @Id", new { Id = Assert.Single(generated.PaymentOrderIds) }));
        Assert.Equal((-50m, -60m), await Query<(decimal, decimal)>("SELECT (SELECT OpenAmount FROM fin.OpenItem WHERE Id = @A), (SELECT OpenAmount FROM fin.OpenItem WHERE Id = @B)",
            new { A = paidRate, B = unpaidRate }));
    }

    /// <summary>
    /// R251, R245: intre aprobare si generare, un coleg pune pe un ordin in ciorna rata propusa sau o parte din factura platita din alt cont. La generare linia se
    /// sare, cu motiv: restul facturii ar mai cuprinde suma, dar plata ar cadea pe rata nescadenta sau, intre monede, ar putea depasi restul.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A7")]
    public async Task Generation_skips_an_instalment_drafted_meanwhile_and_an_invoice_paid_in_another_currency_that_is_partly_on_a_draft()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (euro, _) = await NewBank("EUR", Company);
        var (author, chief) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF"))]));
        async Task<string> Skipped(int supplier, int source, long invoice, string amount, Func<Task> meanwhile)
        {
            var id = (await As(author, new BuildPaymentProposal(null, today, today, source, [supplier]))).Id;
            var saved = await As(author, new SavePaymentProposal(id, null, today, today, source, [new ProposalLineInput(invoice, amount, source, true)],
                (await As(author, new GetPaymentProposal(id))).RowVersion));
            await As(chief, Decide(id, (await As(author, new SubmitPaymentProposal(id, saved.RowVersion))).RowVersion));
            await meanwhile();
            var generated = await As(chief, new GeneratePaymentOrders(id));
            Assert.Empty(generated.PaymentOrderIds);
            return Assert.Single(generated.Skipped);
        }

        var first = await Supplier();
        var rates = await InvoiceInRates(first, (today.AddDays(-2), 50m), (today.AddDays(30), 50m));
        var due = await Query<long>("SELECT TOP (1) Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY DueDate", new { Id = rates });
        Assert.Contains("rata e deja pe un ordin de plată în ciornă", await Skipped(first, account, rates, "50",
            () => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [rates], [due]))), StringComparison.Ordinal);

        var second = await Supplier();
        var invoice = await Invoice(second, 300m, today.AddDays(-2));
        Assert.Contains("factura e deja pe un ordin de plată în ciornă", await Skipped(second, euro, invoice, "100",
            async () => await As(author, await DraftFor(account, second, "100", invoice))), StringComparison.Ordinal);
    }

    /// <summary>
    /// R251: propunerea tine minte ratele alese in Scadentar. Daca rata aleasa se plateste sau ajunge pe un ordin in ciorna inainte de generare, linia se sare,
    /// desi la aceeasi factura e restanta si alta rata, nealeasa, care ar acoperi suma. Fara nimic intamplat, ordinul se face, si dupa o modificare a ciornei.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A7")]
    public async Task Generation_checks_the_chosen_instalments_and_not_another_overdue_one_of_the_same_invoice()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var (author, chief) = (await NewUser("autor"), await NewUser("sef", "CONTABIL_SEF"));
        await As(author, new SavePaymentApprovalRules([new ApprovalRuleInput(1, "0", 1, await RoleId("CONTABIL_SEF"))]));
        async Task<GeneratedOrdersDto> Generated(int supplier, Func<long, long, Task> meanwhile)
        {
            var invoice = await InvoiceInRates(supplier, (today.AddDays(-10), 100m), (today.AddDays(-5), 120m), (today.AddDays(20), 80m));
            var rate = await Query<long>("SELECT TOP (1) Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY DueDate", new { Id = invoice });
            var id = (await As(author, new BuildPaymentProposal(null, today, today, account, OpenItemIds: [invoice], ScheduleIds: [rate]))).Id;
            // Modificarea ciornei scrie din nou liniile, nu si ratele alese.
            var saved = await As(author, new SavePaymentProposal(id, "Rata 1", today, today, account, [new ProposalLineInput(invoice, "100", account, true)],
                (await As(author, new GetPaymentProposal(id))).RowVersion));
            await As(chief, Decide(id, (await As(author, new SubmitPaymentProposal(id, saved.RowVersion))).RowVersion));
            await meanwhile(invoice, rate);
            return await As(chief, new GeneratePaymentOrders(id));
        }

        var first = await Supplier();
        var paid = await Generated(first, (invoice, _) => Pay(first, invoice, 100m, today));
        Assert.Empty(paid.PaymentOrderIds);
        Assert.Contains("rata a fost plătită sau stornată între timp", Assert.Single(paid.Skipped), StringComparison.Ordinal);

        var second = await Supplier();
        var drafted = await Generated(second, (invoice, rate) => As(author, new Application.Bank.CreatePaymentOrdersFromInvoices(account, [invoice], [rate])));
        Assert.Empty(drafted.PaymentOrderIds);
        Assert.Contains("rata e deja pe un ordin de plată în ciornă", Assert.Single(drafted.Skipped), StringComparison.Ordinal);

        var third = await Supplier();
        var untouched = await Generated(third, (_, _) => Task.CompletedTask);
        Assert.Empty(untouched.Skipped);
        Assert.Equal(100m, await Query<decimal>("SELECT Amount FROM fin.PaymentOrder WHERE Id = @Id", new { Id = Assert.Single(untouched.PaymentOrderIds) }));
    }

    /// <summary>R251 (SP-25): propunerea retine numai ratele facturilor ei, iar alta firma nu le citeste.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-F5-A7")]
    public async Task A_proposal_keeps_only_the_instalments_of_its_own_invoices_and_another_company_cannot_read_them()
    {
        var today = RomaniaTime.Today(TimeProvider.System);
        var (account, _) = await NewBank("RON", Company);
        var supplier = await Supplier();
        var invoice = await InvoiceInRates(supplier, (today.AddDays(-2), 10m), (today, 20m));
        var abroad = await InvoiceInRates(supplier, Database.OtherCompanyId, (today.AddDays(-2), 30m), (today, 40m));
        async Task<long[]> Rates(long id) => (await QueryList<long>("SELECT Id FROM fin.OpenItemSchedule WHERE OpenItemId = @Id ORDER BY Id", new { Id = id })).ToArray();
        var (own, foreign) = (await Rates(invoice), await Rates(abroad));

        var saved = await InTransaction(sp => sp.GetRequiredService<IPaymentProposalStore>().SaveAsync(Company, null, null, today, today, today, account,
            [new ProposalLineRecord(1, invoice, supplier, today, "RON", 30m, 10m, 10m, account, 3, [], ProposalLineStatus.Proposed, null)], [own[0], foreign[0]], null, 7, Ct), Company);

        Task<IReadOnlyList<long>> Chosen(int company) =>
            InTransaction(sp => sp.GetRequiredService<IPaymentProposalStore>().ChosenSchedulesAsync(company, saved.Id, Ct), company);
        Assert.Equal([own[0]], await Chosen(Company));
        Assert.Empty(await Chosen(Database.OtherCompanyId));
        Assert.Equal(7, await Query<int>("SELECT CreatedBy FROM fin.PaymentProposalSchedule WHERE PaymentProposalId = @Id", new { saved.Id }));
    }

    /// <summary>Un ordin de plata in ciorna, scris de mana, care numeste factura.</summary>
    private async Task<Application.Bank.SavePaymentOrder> DraftFor(int account, int supplier, string amount, long invoice) => new(null, account,
        RomaniaTime.Today(TimeProvider.System), RomaniaTime.Today(TimeProvider.System), false, PaymentPurpose.Suppliers, supplier, null,
        await Query<int>("SELECT TOP (1) Id FROM core.PartnerBankAccount WHERE PartnerId = @Id", new { Id = supplier }), null, null, null, null, null, null,
        [new Application.Bank.PaymentOrderLineInput(await OperationType("PLATA-FURNIZOR"), amount, TreasurySettlement.Reference([invoice]), null, null)], null);

    private Task<int> Pending(int user, int proposalId) => Query<int>(
        "SELECT COUNT(*) FROM core.Notification WHERE UserId = @User AND TypeCode = 'Fin.PaymentProposalPending' AND EntityId = @Id", new { User = user, Id = proposalId });

    private static DecidePaymentProposal Decide(int id, byte[] version) => new(id, ApprovalDecision.Approve, null, null, version);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAsync<ErpException>(action);

    private Task<int> RoleId(string code) => Query<int>("SELECT Id FROM core.Role WHERE Code = @Code", new { Code = code });

    private async Task<int> NewUser(string name, string? role = null)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        var id = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy) VALUES (NEWID(), @Name, @Name, 1, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Name = Unique(name + ".").ToLowerInvariant() });
        if (role is not null)
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy) SELECT @User, Id, @Company, 1 FROM core.Role WHERE Code = @Role
                """, new { User = id, Role = role, Company = Company });
        }

        return id;
    }

    private async Task<int> Supplier()
    {
        var iban = StatementFiles.RomanianIban("BTRL", $"{Random.Shared.NextInt64(1_000_000_000_000_000, 9_999_999_999_999_999)}");
        await using var connection = new SqlConnection(Database.ConnectionString);
        var partner = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Furnizor Propuneri SRL', 1, @FiscalCode, 0, 1, 1, N'Str. 1', N'Brașov', N'BV', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("FP-"), FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        await connection.ExecuteAsync("""
            INSERT INTO core.PartnerBankAccount (PartnerId, Iban, BankName, Currency, IsDefault, IsActive, CreatedBy) VALUES (@Partner, @Iban, N'BT', 'RON', 1, 1, 1)
            """, new { Partner = partner, Iban = iban });
        return partner;
    }

    private Task<long> Invoice(int partner, decimal total, DateOnly due, bool isAdvance = false) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(Interlocked.Increment(ref invoiceSequence), partner,
            $"FF-{invoiceSequence}", due.AddDays(-30), due.AddDays(-30), "RON", 1m, total, total, 0, 0, false, false, null, isAdvance, [new InvoiceDueDate(due, total)], null,
            null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = Company, SupplierDocNo = $"TR {invoiceSequence}" }, Ct), Company);

    private Task<long> InvoiceInRates(int partner, params (DateOnly Due, decimal Amount)[] rates) => InvoiceInRates(partner, Company, rates);

    private Task<long> InvoiceInRates(int partner, int company, params (DateOnly Due, decimal Amount)[] rates) =>
        InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(Interlocked.Increment(ref invoiceSequence), partner,
            $"FF-{invoiceSequence}", rates[0].Due.AddDays(-30), rates[0].Due.AddDays(-30), "RON", 1m, rates.Sum(r => r.Amount), rates.Sum(r => r.Amount), 0, 0, false, false,
            null, false, [.. rates.Select(r => new InvoiceDueDate(r.Due, r.Amount))], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = company }, Ct), company);

    /// <summary>O plata facuta in afara propunerii, cu factura indicata.</summary>
    private Task Pay(int partner, long invoice, decimal amount, DateOnly date) =>
        InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(Company, partner, PartnerRole.Supplier,
            "Finance.CashDocument", Interlocked.Increment(ref invoiceSequence), "", "PL-R251", date, "RON", 1m, amount, amount, false,
            [new SettlementTarget(invoice, null)], false), Ct), Company);

    private async Task Execute(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }
}
