using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>Evaluarea furnizorilor pe SQL Server real (02.04 A7.3, A7-A5): EVF 0012 (79,3, aprobat condiționat) și efectul „Neaprobat”.</summary>
[Trait("Category", "Integration")]
public sealed class SupplierEvaluationIntegrationTests(PurchasingDatabase database) : ReceiptTestBase(database), IClassFixture<PurchasingDatabase>
{
    /// <summary>Datele Furnizor Ambalaje SRL pe 12 luni (a7-02), puse într-o lună a perioadei evaluate: scorul calculat 81,6.</summary>
    private Task Ambalaje(int partner, DateOnly month, int otif = 30) => Execute("""
        INSERT INTO purch.SupplierPerformanceMonth (CompanyId, PartnerId, [Month], Deliveries, OnTimeDeliveries, InFullDeliveries, OtifDeliveries, ReceivedQtyBase, IssueQtyBase,
            DiscrepancyReports, RejectedLots, Recalls, InvoicedNetRon, PriceDeviationRon, InvoicesWithOrder, InvoicesMatched, RfqSent, RfqAnswered, ConfirmDaysSum, Confirmations,
            LeadTimeDaysWeighted, LeadTimeValueRon, Score, Class, IsFrozen, CalculatedAt)
        VALUES (@CompanyId, @partner, @month, 46, 36, 41, @otif, 182400, 1284, 6, 0, 0, 500000, 3000, 52, 47, 9, 8, 12.6, 9, 0, 0, NULL, 9, 0, SYSUTCDATETIME());
        """, new { Database.CompanyId, partner, month = month.ToDateTime(TimeOnly.MinValue), otif });

    private static CriterionInput[] Rated(SupplierEvaluationDetail e, params byte[] ratings) =>
        [.. e.Criteria.Select((c, i) => new CriterionInput(c.CriterionId, ratings[i], null, c.HasExpiry ? new DateOnly(2027, 3, 14) : null))];

    /// <summary>Salvarea ciornei cu versiunea ei curenta, ca ecranul dupa recitire.</summary>
    private async Task<EvaluationHeaderDto> Save(long id, CriterionInput[] criteria, EvaluationDecision? decision = null, params EvaluationActionInput[] actions) =>
        await Send(new SaveSupplierEvaluation(id, criteria, decision, null, actions, (await Send(new GetSupplierEvaluation(id))).Header.RowVersion));

    [Fact]
    [Trait("Criteriu", "02.04-A7-A5")]
    public async Task EVF_0012_scores_79_3_needs_an_action_plan_and_a_not_approved_evaluation_blocks_the_supplier()
    {
        var (from, to) = EvaluationIndicatorSource.DefaultPeriod(Today);
        var supplier = await NewSupplier();
        await Ambalaje(supplier, from.AddMonths(3));

        var id = await Send(new CreateSupplierEvaluation(supplier));
        var draft = await Send(new GetSupplierEvaluation(id));
        Assert.Equal((81.6m, (byte)SupplierClass.B, 46), (draft.Header.CalculatedScore!.Value, draft.Header.CalculatedClass, draft.Header.Deliveries));
        Assert.Equal("PURCH_EVALUATION_DUPLICATE", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CreateSupplierEvaluation(supplier)))).Code);

        // 5 criterii, media 3,8 → 70,0; scorul final 0,80 × 81,6 + 0,20 × 70,0 = 79,3, clasa B, decizia propusă „Aprobat condiționat”.
        var saved = await Save(id, Rated(draft, 5, 4, 4, 3, 3));
        Assert.Equal((70.0m, 79.3m, (byte)SupplierClass.B, (byte)EvaluationDecision.ConditionallyApproved), (saved.ManualScore!.Value, saved.FinalScore!.Value, saved.FinalClass,
            saved.ProposedDecision!.Value));
        // Nota scoasă dintr-un criteriu nu mai intră în scor: media (5 + 4 + 4 + 3) / 4 = 4 → 75,0 (R243).
        CriterionInput[] four = [.. Rated(draft, 5, 4, 4, 3, 3).Select((c, i) => i == 4 ? c with { Rating = null } : c)];
        Assert.Equal(75.0m, (await Save(id, four)).ManualScore);
        Assert.Null((await Send(new GetSupplierEvaluation(id))).Criteria[4].Rating);
        // Versiunea citită înaintea acestor salvări e veche: a doua salvare nu o suprascrie pe prima (SP-18, R242).
        Assert.Equal("PURCH_EVALUATION_NOT_EDITABLE", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveSupplierEvaluation(id, Rated(draft, 1, 1, 1, 1, 1), null, null, [], draft.Header.RowVersion)))).Code);
        await Save(id, Rated(draft, 5, 4, 4, 3, 3));
        Assert.Equal("PURCH_EVALUATION_ACTIONS_REQUIRED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SubmitSupplierEvaluation(id)))).Code);
        Assert.Equal("PURCH_EVALUATION_DECISION_REASON", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Save(id, Rated(draft, 5, 4, 4, 3, 3), EvaluationDecision.Approved))).Code);

        await Save(id, Rated(draft, 5, 4, 4, 3, 3), null,
            new EvaluationActionInput("Confirmă datele de livrare în 24 de ore și anunță întârzierile", 2, "Furnizor Ambalaje", new DateOnly(2027, 1, 31)),
            new EvaluationActionInput("Verificarea lunară a OTIF", 1, "Laura Vasile", new DateOnly(2027, 5, 31)));
        Assert.StartsWith("EVF", await Send(new SubmitSupplierEvaluation(id)), StringComparison.Ordinal);
        Assert.Equal("PURCH_EVALUATION_NOT_EDITABLE", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Save(id, Rated(draft, 5, 5, 5, 5, 5)))).Code);
        Assert.Equal(Today.AddMonths(6), await Send(new ApproveSupplierEvaluation(id)));
        Assert.False(await Query<bool>("SELECT IsBlocked FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier }));

        // Evaluarea validată se trimite furnizorului ca PDF (A7 3.3), la adresa lui de comenzi; fără adresă, trimiterea e refuzată.
        await Execute("UPDATE purch.SupplierTerms SET OrderEmail = NULL WHERE CompanyId = @CompanyId AND PartnerId = @supplier", new { Database.CompanyId, supplier });
        Assert.Equal("PURCH_EVALUATION_NO_RECIPIENT", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SendSupplierEvaluation(id)))).Code);
        await Execute("UPDATE purch.SupplierTerms SET OrderEmail = N'calitate@furnizor.example' WHERE CompanyId = @CompanyId AND PartnerId = @supplier",
            new { Database.CompanyId, supplier });
        var sent = await Send(new SendSupplierEvaluation(id));
        Assert.Equal("calitate@furnizor.example", sent.To);
        var mail = await Query<(string ToAddress, int Attachments)>("""
            SELECT m.ToAddress, (SELECT COUNT(*) FROM core.EmailMessageAttachment AS a WHERE a.EmailMessageId = m.Id) AS Attachments
            FROM core.EmailMessage AS m WHERE m.EntityType = 'Purchasing.SupplierEvaluation' AND m.EntityId = @id
            """, new { id });
        Assert.Equal(("calitate@furnizor.example", 1), mail);
        Assert.Equal("application/pdf", await Query<string>("SELECT ContentType FROM core.Attachment WHERE Id = @AttachmentId", new { sent.AttachmentId }));

        // „Neaprobat” validat: furnizorul se blochează, iar o comandă nouă e refuzată (53010).
        var weak = await NewSupplier();
        await Ambalaje(weak, from.AddMonths(2), otif: 5);
        var weakId = await Send(new CreateSupplierEvaluation(weak));
        var weakDraft = await Send(new GetSupplierEvaluation(weakId));
        var weakSaved = await Save(weakId, Rated(weakDraft, 2, 2, 2, 2, 2));
        Assert.Equal("PURCH_EVALUATION_NOT_VALIDATED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SendSupplierEvaluation(weakId)))).Code);
        Assert.Equal((byte)EvaluationDecision.NotApproved, weakSaved.Decision);
        await Send(new SubmitSupplierEvaluation(weakId));
        await Send(new ApproveSupplierEvaluation(weakId));
        Assert.True(await Query<bool>("SELECT IsBlocked FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @weak", new { Database.CompanyId, weak }));
        // FurnizorBlocat (A7 3.8): blocarea se vede pe evaluare si ca alerta in tabloul de bord, cu motivul.
        var blockedHeader = (await Send(new GetSupplierEvaluation(weakId))).Header;
        Assert.True(blockedHeader.SupplierBlocked);
        Assert.False(string.IsNullOrEmpty(blockedHeader.SupplierBlockReason));
        Assert.False((await Send(new GetSupplierEvaluation(id))).Header.SupplierBlocked);
        var alert = Assert.Single((await Send(new GetPurchasingDashboard())).Alerts, a => a.Kind == 9 && a.PartnerId == weak);
        Assert.Equal(blockedHeader.SupplierBlockReason, alert.Detail);
        var warehouse = await NewWarehouse();
        var (variant, uom) = await NewStockItem();
        Assert.Equal("PURCH_SUPPLIER_BLOCKED", (await Assert.ThrowsAnyAsync<ErpException>(() => SentOrder(weak, warehouse, OrderLine(variant, uom, 10m, 1m)))).Code);
    }
}
