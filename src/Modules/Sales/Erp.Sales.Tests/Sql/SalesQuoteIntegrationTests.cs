using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>Oferta pe baza reala (02.03, V3.1): ciorna, numerotarea, trimiterea, reviziile cu pretul garantat, acceptarea, pierderea, anularea si expirarea.</summary>
[Trait("Category", "Integration")]
public sealed class SalesQuoteIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    private Task Ensure() => InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));

    /// <summary>Un model cu UM de baza si variantele cerute, pe o lista noua in lei cu pretul dat pentru fiecare varianta (de acum 10 zile).</summary>
    private async Task<(int ListId, int[] Variants, long[] PriceLines)> Catalog(params decimal[] prices)
    {
        var code = Unique("Q");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("OF"), "Lista ofertelor", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variants = new int[prices.Length];
        var lines = new long[prices.Length];
        for (var i = 0; i < prices.Length; i++)
        {
            variants[i] = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
                new { ItemId = itemId, Code = $"{code}-{i}" });
            lines[i] = (await Send(new SavePriceListLine(null, list.Id, variants[i], null, 0m, prices[i], null, Today, null, false, null, null))).Id;
        }

        // Liniile sunt „de acum 10 zile”, ca un pret nou de azi sa le inchida (V3-A2).
        await Query<int>("UPDATE sales.PriceListLine SET ValidFrom = DATEADD(day, -10, ValidFrom) WHERE PriceListId = @ListId; SELECT @@ROWCOUNT;", new { ListId = list.Id });
        return (list.Id, variants, lines);
    }

    private static QuoteLineInput Line(int variantId, decimal qty, string? group = null, bool principal = true, bool optional = false, decimal discount = 0m,
        short? lineNo = null) => new(lineNo, QuoteLineKind.Item, variantId, null, qty, null, group, principal, optional, null, discount, null, null);

    private static SaveQuote Draft(int partnerId, int listId, IReadOnlyList<QuoteLineInput> lines, DateOnly? validUntil = null) =>
        new(Id: null, TransactionTypeId: null, Kind: QuoteKind.Standard, DocDate: Today, PartnerId: partnerId, ContactId: null, QuoteEmail: null,
            DeliveryPointId: null, SalesAgentId: null, SalesChannelId: null, CustomerRfqRef: "RFQ-1", CustomerRfqDate: Today, RfqSource: RfqSource.Email,
            CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: 30, PaymentMethodId: null, ShippingMethodId: null, Incoterm: null, IncotermPlace: null,
            WarehouseId: null, RequestedDate: null, ValidUntil: validUntil, TentativeReserve: false, NextFollowUpDate: null, NoteToCustomer: "Prețuri fără transport.",
            InternalNote: null, Lines: lines, RowVersion: null);

    /// <summary>Oferta salvata, numerotata si trimisa manual.</summary>
    private async Task<(long Id, QuoteState State)> SentQuote(int partnerId, int listId, IReadOnlyList<QuoteLineInput> lines, DateOnly? validUntil = null)
    {
        var saved = await Send(Draft(partnerId, listId, lines, validUntil));
        var submitted = await Send(new SubmitQuote(saved.Id, saved.RowVersion));
        var sent = await Send(new SendQuote(saved.Id, SendChannel.Manual, null, submitted.RowVersion));
        return (saved.Id, sent);
    }

    private Task<int> Reason(int kind, string code) =>
        Query<int>("SELECT Id FROM sales.ReasonCode WHERE Kind = @Kind AND CodeKey = @Code", new { Kind = kind, Code = code });

    [Fact]
    [Trait("Criteriu", "02.03-V3-A1")]
    public async Task A_quote_is_numbered_when_it_leaves_draft_and_sending_logs_the_pdf_and_publishes_the_event()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Ofertă SRL");
        var c = await Catalog(1.80m, 3.22m, 3.22m, 3.95m);
        var saved = await Send(Draft(partner, c.ListId,
            [Line(c.Variants[0], 100m, discount: 4m), Line(c.Variants[1], 10m, "A"), Line(c.Variants[2], 10m, "A", principal: false),
             Line(c.Variants[3], 5m, optional: true), new QuoteLineInput(null, QuoteLineKind.Text, null, null, null, "Livrare în 48 de ore.", null, true, false, null, 0m, null, null)]));

        var draft = await Send(new GetQuote(saved.Id));
        Assert.Null(draft.Header.Number);
        Assert.Equal((QuoteStatus.Draft, 5), (draft.Header.Status, draft.Lines.Count));
        // Pretul cu precizia firmei (STANDARD, 4 zecimale): 1,80 − 4 % = 1,728; 100 × 1,728 + 10 × 3,22 = 205,00; maxim: + 5 × 3,95 = 224,75.
        Assert.Equal((205m, 224.75m), (draft.Header.NetAmount, draft.Header.MaxNetAmount));
        Assert.Equal(1.728m, draft.Lines[0].UnitPrice);
        Assert.All(draft.Lines.Where(l => l.Kind == QuoteLineKind.Item), l => Assert.Single(l.Schedules));

        var submitted = await Send(new SubmitQuote(saved.Id, saved.RowVersion));
        Assert.Equal(QuoteStatus.Approved, submitted.Status);
        Assert.StartsWith("OV", submitted.Number);

        var sent = await Send(new SendQuote(saved.Id, SendChannel.Email, "achizitii@example.com", submitted.RowVersion));
        Assert.Equal((QuoteStatus.Sent, (short)0), (sent.Status, sent.Revision));
        var detail = await Send(new GetQuote(saved.Id));
        var send = Assert.Single(detail.Sends);
        Assert.Equal((SendChannel.Email, "achizitii@example.com"), (send.Channel, send.Recipient));
        Assert.NotNull(send.AttachmentId);
        Assert.Equal(Today.AddDays(7), detail.Header.NextFollowUpDate);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%OfertaTrimisa%' AND Payload LIKE '%' + @Number + '%'",
            new { submitted.Number }));

        var pdf = await Send(new GetQuotePdf(saved.Id));
        Assert.True(pdf.Content.Length > 1000);
        Assert.Contains(saved.Id, (await Send(new GetQuotes(QuoteStatus.Sent, partner))).Select(r => r.Id));

        // Trimisa nu se mai modifica direct (52201) si nu se sterge.
        Assert.Equal("SALES_DOCUMENT_LOCKED", await Error(() => Send(Draft(partner, c.ListId, [Line(c.Variants[0], 1m)]) with { Id = saved.Id, RowVersion = sent.RowVersion })));
        Assert.Equal("SALES_DOCUMENT_LOCKED", await Error(() => Send(new DeleteQuote(saved.Id, sent.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A2")]
    public async Task A_revision_keeps_the_sent_prices_unless_they_are_recalculated_and_keeps_a_snapshot()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Bistro Revizie SRL");
        var c = await Catalog(1.80m, 3.05m);
        var (id, sent) = await SentQuote(partner, c.ListId, [Line(c.Variants[0], 100m)]);
        var before = await Send(new GetQuote(id));

        // Pretul de lista se schimba de azi: linia trimisa ramane la 1,80, linia noua ia pretul de azi.
        await Send(new SavePriceListLine(null, c.ListId, c.Variants[0], null, 0m, 1.95m, null, Today, null, false, null, null));
        var revised = await Send(new ReviseQuote(id, "Clientul a cerut și APA2N", false,
            Draft(partner, c.ListId, [Line(c.Variants[0], 120m, lineNo: 1), Line(c.Variants[1], 10m)]) with { RowVersion = sent.RowVersion }));
        Assert.Equal((QuoteStatus.Sent, (short)1), (revised.Status, revised.Revision));
        var r1 = await Send(new GetQuote(id));
        Assert.Equal((1.80m, 3.05m), (r1.Lines[0].UnitPrice, r1.Lines[1].UnitPrice));
        Assert.Equal(before.Lines[0].Id, r1.Lines[0].Id);
        Assert.Equal(2, r1.Sends.Count);

        var r2State = await Send(new ReviseQuote(id, "Prelungire cu prețurile noi", true,
            Draft(partner, c.ListId, [Line(c.Variants[0], 120m, lineNo: 1), Line(c.Variants[1], 10m, lineNo: 2)], Today.AddDays(40)) with { RowVersion = revised.RowVersion }));
        Assert.Equal(1.95m, (await Send(new GetQuote(id))).Lines[0].UnitPrice);

        // V3-A12: istoricul reviziilor si instantaneul versiunii inlocuite; tabela nu se modifica.
        var revisions = await Send(new GetQuoteRevisions(id));
        Assert.Equal([(short)2, (short)1], revisions.Select(r => r.Revision));
        var snapshot = await Send(new GetQuoteRevisionSnapshot(id, 1));
        Assert.Contains("\"UnitPrice\":1.8", snapshot.Replace("1.800000", "1.8"), StringComparison.Ordinal);
        Assert.Equal((short)2, r2State.Revision);
        await Assert.ThrowsAnyAsync<Exception>(() => Query<int>("UPDATE sales.SalesDocumentRevision SET Reason = N'x' WHERE DocumentId = @Id; SELECT 1;", new { Id = id }));
        // Motivul lipsa il opreste validarea (si SQL-ul, 52223, ca a doua linie de aparare).
        var next = Draft(partner, c.ListId, [Line(c.Variants[0], 1m)]) with { RowVersion = r2State.RowVersion };
        Assert.Equal(["reason"], (await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ReviseQuote(id, " ", false, next)))).Errors.Keys);
        // R242: fara versiunea citita, revizia ar trece peste schimbarea altcuiva; cu una veche e conflict.
        Assert.Equal(["quote.rowVersion"], (await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new ReviseQuote(id, "Fără versiune", false, next with { RowVersion = null })))).Errors.Keys);
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", await Error(() => Send(new ReviseQuote(id, "Versiune veche", false, next with { RowVersion = revised.RowVersion }))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A3")]
    public async Task Acceptance_takes_at_most_one_alternative_per_group_and_the_accepted_optionals()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Hotel Acceptare SRL");
        var c = await Catalog(3.22m, 3.22m, 3.95m);
        var (id, sent) = await SentQuote(partner, c.ListId,
            [Line(c.Variants[0], 10m, "A"), Line(c.Variants[1], 10m, "A", principal: false), Line(c.Variants[2], 5m, optional: true)]);
        var lines = (await Send(new GetQuote(id))).Lines;

        Assert.Equal("SALES_ALTERNATIVE_MULTIPLE", await Error(() => Send(new RecordQuoteAcceptance(id, null, "Ion Pop", "PO-1",
            [new(lines[0].Id, true, null), new(lines[1].Id, true, null)], sent.RowVersion))));

        var accepted = await Send(new RecordQuoteAcceptance(id, Today, "Ion Pop", "PO-1",
            [new(lines[1].Id, true, 8m), new(lines[2].Id, true, null)], sent.RowVersion));
        Assert.Equal(QuoteStatus.Accepted, accepted.Status);
        var after = (await Send(new GetQuote(id))).Lines;
        Assert.Equal((false, true, true), (after[0].IsAccepted, after[1].IsAccepted, after[2].IsAccepted));
        Assert.Equal((8m, 5m), (after[1].AcceptedQty, after[2].AcceptedQty));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%OfertaInchisa%' AND Payload LIKE '%' + @Number + '%'",
            new { accepted.Number }));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A4")]
    public async Task An_expired_quote_cannot_be_accepted_but_a_revision_extends_it()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Restaurant Expirare SRL");
        var c = await Catalog(2.50m);
        var (id, sent) = await SentQuote(partner, c.ListId, [Line(c.Variants[0], 10m)], Today);

        // Jobul de maine: trimisa cu valabilitatea de azi devine Expirata.
        Assert.True(await Send(new ExpireQuotes(Today.AddDays(1))) >= 1);
        var expired = await Send(new GetQuote(id));
        Assert.Equal(QuoteStatus.Expired, expired.Header.Status);
        Assert.Equal("SALES_QUOTE_EXPIRED", await Error(() => Send(new RecordQuoteAcceptance(id, null, null, null,
            [new(expired.Lines[0].Id, true, null)], expired.Header.RowVersion))));

        var extended = await Send(new ReviseQuote(id, "Prelungire la cererea clientului", false,
            Draft(partner, c.ListId, [Line(c.Variants[0], 10m, lineNo: 1)], Today.AddDays(15)) with { RowVersion = expired.Header.RowVersion }));
        Assert.Equal((QuoteStatus.Sent, (short)1), (extended.Status, extended.Revision));
        Assert.Equal(Today.AddDays(15), (await Send(new GetQuote(id))).Header.ValidUntil);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A5")]
    public async Task A_lost_quote_needs_a_loss_reason_and_a_cancelled_draft_or_a_deleted_one_follow_their_rules()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cofetărie Pierdere SRL");
        var c = await Catalog(4.10m);
        var (id, sent) = await SentQuote(partner, c.ListId, [Line(c.Variants[0], 10m)]);

        var cancelReason = await Reason(7, "RENUNTARE");
        var priceReason = await Reason(1, "PRET");
        Assert.Equal("SALES_QUOTE_LOST_REASON", await Error(() => Send(new MarkQuoteLost(id, cancelReason, null, null, sent.RowVersion))));
        var lost = await Send(new MarkQuoteLost(id, priceReason, "Concurent SA", "3,90 lei", sent.RowVersion));
        Assert.Equal(QuoteStatus.Lost, lost.Status);
        Assert.Equal("Concurent SA", (await Send(new GetQuote(id))).Header.CompetitorName);

        // Ciorna fara numar se sterge; cea numerotata se anuleaza cu motiv de tip 7.
        var draft = await Send(Draft(partner, c.ListId, [Line(c.Variants[0], 1m)]));
        Assert.True(await Send(new DeleteQuote(draft.Id, draft.RowVersion)));
        var other = await Send(Draft(partner, c.ListId, [Line(c.Variants[0], 1m)]));
        var approved = await Send(new SubmitQuote(other.Id, other.RowVersion));
        Assert.Equal("SALES_REASON_REQUIRED", await Error(() => Send(new CancelQuote(other.Id, priceReason, null, approved.RowVersion))));
        var cancelled = await Send(new CancelQuote(other.Id, cancelReason, null, approved.RowVersion));
        Assert.Equal(QuoteStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A1")]
    public async Task A_line_without_price_is_a_warning_on_save_and_blocks_leaving_draft()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Fără Preț SRL");
        var c = await Catalog(1m);
        var other = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) SELECT ItemId, Code + N'-X', Name, 1 FROM core.ItemVariant WHERE Id = @Id;
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Id = c.Variants[0] });
        var saved = await Send(Draft(partner, c.ListId, [Line(other, 3m)]));
        Assert.NotEmpty(saved.Warnings);
        Assert.Equal("SALES_LINE_PRICE_MISSING", await Error(() => Send(new SubmitQuote(saved.Id, saved.RowVersion))));
    }
}
