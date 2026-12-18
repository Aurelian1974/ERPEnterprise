using Erp.Core.Contracts;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Invoices;

// Vanzari V5.2 (02.03, V5 2 regula 6, 3.3, 4.4): factura de avans (FV-AVS) la incasare, pe cotele comenzii, si regularizarea ei pe factura finala, cu linii
// negative pe aceleasi cote, plafonate la restul avansului si la baza pozitiva a facturii pe cota (52520), in aceeasi moneda (52521).

/// <summary>
/// Ciorna facturii de avans (V5 3.3): din comanda (suma cu TVA repartizata pe cotele comenzii, proportional, ca la proforma, V3 3.11; fara a depasi restul
/// comenzii neacoperit de alte avansuri, 52520) sau fara comanda (o linie pe cota data). TaxPointDate = data incasarii. Cu InvoiceId, ciorna se reface.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAdvance)]
[Audited("Sales.Invoice.Advance")]
public sealed record IssueAdvanceInvoice(long? InvoiceId, int? TransactionTypeId, long? SalesOrderId, int? PartnerId, decimal Amount, DateOnly DocDate,
    DateOnly CollectionDate, int? VatRateId, string? CurrencyCode, string? Notes, byte[]? RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Un avans de regularizat pe factura finala; fara cota se regularizeaza toate cotele lui.</summary>
public sealed record AdvanceSettlementInput(long AdvanceInvoiceId);

/// <summary>
/// Regularizarea avansurilor pe ciorna facturii finale (V5 3.3): fara lista, se propun avansurile comenzilor facturii, apoi ale clientului fara comanda (in
/// aceeasi moneda); cu lista, doar avansurile date (o lista goala scoate regularizarile). Pe fiecare cota, o linie negativa egala cu restul avansului,
/// plafonata la baza pozitiva ramasa a facturii pe cota. Liniile de regularizare anterioare se inlocuiesc.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAdvance)]
[Audited("Sales.Invoice.SettleAdvances")]
public sealed record SettleAdvances(long InvoiceId, IReadOnlyList<AdvanceSettlementInput>? Advances, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Avansurile facturate si neregularizate ale clientului, pe cote (V5 3.3, 6).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetOpenAdvances(int PartnerId) : IQuery<IReadOnlyList<AdvanceBalanceDto>>;

public sealed class IssueAdvanceInvoiceValidator : AbstractValidator<IssueAdvanceInvoice>
{
    public IssueAdvanceInvoiceValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Suma avansului (cu TVA) trebuie să fie pozitivă.");
        RuleFor(x => x).Must(x => x.SalesOrderId is not null || (x.PartnerId is > 0 && x.VatRateId is > 0))
            .WithMessage("Avansul fără comandă cere clientul și cota de TVA.");
        RuleFor(x => x).Must(x => x.CollectionDate <= x.DocDate).WithMessage("Data încasării nu poate fi după data facturii de avans.");
        RuleFor(x => x).Must(x => x.DocDate <= LastDayToIssue(x.CollectionDate))
            .WithMessage("Factura de avans se emite cel târziu pe 15 ale lunii următoare încasării (Codul fiscal art. 319 alin. (16)).");
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.InvoiceId is not null).WithMessage("Lipsește versiunea înregistrării.");
    }

    /// <summary>Termenul legal de emitere: 15 ale lunii urmatoare incasarii.</summary>
    public static DateOnly LastDayToIssue(DateOnly collection) => new DateOnly(collection.Year, collection.Month, 15).AddMonths(1);
}

internal static class AdvanceTexts
{
    public static string Advance(string? orderNumber) => orderNumber is null ? "Avans" : $"Avans conform comenzii {orderNumber}";

    public static string Settlement(string advanceNumber, decimal pct) =>
        $"Regularizare avans {advanceNumber}, {pct.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"))} %";
}

internal sealed class GetOpenAdvancesHandler(ISalesInvoiceQueries queries, ICurrentContext context) : IQueryHandler<GetOpenAdvances, IReadOnlyList<AdvanceBalanceDto>>
{
    public Task<IReadOnlyList<AdvanceBalanceDto>> Handle(GetOpenAdvances request, CancellationToken cancellationToken) =>
        queries.GetOpenAdvancesAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class IssueAdvanceInvoiceHandler(IInvoiceStore store, InvoiceBuilder builder, ISalesOrderStore orders, ITransactionTypeService transactions,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<IssueAdvanceInvoice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(IssueAdvanceInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var existing = request.InvoiceId is { } id
            ? await store.GetAsync(companyId, id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound()
            : null;
        if (existing is not null && (existing.Header.Status != SalesInvoiceStatus.Draft || existing.Header.InvoiceKind != SalesInvoiceKind.Advance))
        {
            throw InvoiceErrors.Locked();
        }

        var transaction = existing is not null
            ? await transactions.GetAsync(existing.Header.TransactionTypeId, cancellationToken).ConfigureAwait(false)
            : await InvoiceTransactions.ChooseAsync(transactions, companyId, InvoiceBuilder.AdvanceBehavior, request.TransactionTypeId, cancellationToken)
                .ConfigureAwait(false);

        int partnerId;
        string? currency;
        string? orderNumber = null;
        string? customerRef = null;
        IReadOnlyList<VatGroup> groups;
        if (request.SalesOrderId is { } orderId)
        {
            var order = await orders.GetAsync(companyId, orderId, context.UserId, today, cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Comanda nu există sau nu este în portofoliul dumneavoastră.");
            var o = order.Header;
            if (o.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.Closed))
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_ORDER_LOCKED", $"Comanda {o.Number} nu este confirmată.");
            }

            var advanced = await store.GetOrderAdvancedAsync(companyId, orderId, existing?.Header.Id, cancellationToken).ConfigureAwait(false);
            if (request.Amount > o.TotalAmount - advanced)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_ADVANCE_OVER_BALANCE",
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Avansul de {request.Amount:N2} depășește restul comenzii {o.Number} neacoperit de alte avansuri ({o.TotalAmount - advanced:N2})."));
            }

            (partnerId, currency, orderNumber, customerRef) = (o.PartnerId, o.CurrencyCode, o.Number, o.CustomerOrderRef);
            var source = order.Lines.Where(l => l.VatRateId is not null && l.NetAmount != 0m)
                .GroupBy(l => (l.VatRateId, l.VatPercent ?? 0m))
                .Select(g => new VatGroup(g.Key.VatRateId, g.Key.Item2, g.Sum(l => l.NetAmount), g.Sum(l => l.VatAmount))).ToList();
            if (source.Count == 0)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_LINE_PRICE_MISSING", $"Comanda {o.Number} nu are linii cu valoare.");
            }

            groups = AdvanceSplitter.Split(source, null, request.Amount, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            partnerId = request.PartnerId!.Value;
            currency = request.CurrencyCode;
            var ctx0 = await store.GetContextAsync(companyId, partnerId, request.DocDate, [], null, cancellationToken).ConfigureAwait(false);
            var rate = ctx0.VatRates.FirstOrDefault(r => r.Id == request.VatRateId && r.IsValidAt(request.DocDate))
                ?? throw SalesErrors.InvalidReference("Cota de TVA a avansului nu este valabilă la data facturii.");
            groups = AdvanceSplitter.Split([new VatGroup(rate.Id, rate.Percent, 1m, 0m)], null, request.Amount, 2, MidpointRounding.AwayFromZero);
        }

        if (existing is not null && existing.Header.PartnerId != partnerId)
        {
            throw InvoiceErrors.MixedSources("Clientul facturii nu se schimbă; ștergeți ciorna și emiteți alta.");
        }

        var ctx = await store.GetContextAsync(companyId, partnerId, request.DocDate, [], null, cancellationToken).ConfigureAwait(false);
        var unit = ctx.UnitUomId ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_UOM_MISSING", "Nucleul nu are unitatea generică (C62).");
        var text = AdvanceTexts.Advance(orderNumber);
        IReadOnlyList<InvoiceLineSave> lines = [.. groups.Select(g => new InvoiceLineSave(0, SalesInvoiceLineSource.Manual, null, null, null, text, unit, 1m, 1m,
            null, g.NetAmount, 0m, g.VatRateId!.Value, g.VatPercent, "S", null, g.NetAmount, g.VatAmount, 0m, 0m, null, null, null, null, null, null))];
        var draft = new InvoiceDraft(existing?.Header.Id, transaction, SalesInvoiceKind.Advance, request.DocDate, partnerId, currency, 0, existing?.Header.PaymentMethodId,
            null, existing?.Header.CustomerOrderRef ?? customerRef, existing?.Header.ContractRef, existing?.Header.BuyerReference, request.Notes, null, null, null,
            lines, request.RowVersion, TaxPointDate: request.CollectionDate, AdvanceOrderId: request.SalesOrderId);
        var save = await builder.ComposeAsync(draft, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { Advance = true, request.SalesOrderId, partnerId, save.TotalAmount, save.CurrencyCode });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

internal sealed class SettleAdvancesHandler(IInvoiceStore store, InvoiceBuilder builder, ITransactionTypeService transactions, IDocumentLinkService links,
    IPrecisionService precision, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<SettleAdvances, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SettleAdvances request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var invoice = await store.GetAsync(companyId, request.InvoiceId, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status != SalesInvoiceStatus.Draft)
        {
            throw InvoiceErrors.Locked();
        }

        if (h.InvoiceKind is not (SalesInvoiceKind.Standard or SalesInvoiceKind.WithDelivery))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ADVANCE_OVER_BALANCE", "Avansul se regularizează doar pe factura finală (din avize, din comandă sau cu livrare).");
        }

        var open = await store.GetOpenAdvancesAsync(companyId, h.PartnerId, h.Id, cancellationToken).ConfigureAwait(false);
        var positive = InvoiceBuilder.Existing(invoice).Where(l => l.SourceKind != SalesInvoiceLineSource.AdvanceSettlement).ToList();
        var chosen = request.Advances is { } wanted
            ? Chosen(open, wanted, h.CurrencyCode)
            : Proposed(open, invoice);
        var settlement = Lines(chosen, positive, await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false));
        var draft = new InvoiceDraft(h.Id, await transactions.GetAsync(h.TransactionTypeId, cancellationToken).ConfigureAwait(false), h.InvoiceKind, h.DocDate,
            h.PartnerId, h.CurrencyCode, h.PaymentTermDays, h.PaymentMethodId, h.PaymentScheduleTemplateId, h.CustomerOrderRef, h.ContractRef, h.BuyerReference,
            h.Notes, h.WarehouseId, h.DeliveryPointId, h.InternalDeliveryNoteId, [.. positive, .. settlement], request.RowVersion, h.PayerPartnerId, h.SalesAgentId,
            CostCenterId: h.CostCenterId, ProjectId: h.ProjectId);
        var save = await builder.ComposeAsync(draft, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        var noteOfLine = invoice.Lines.Where(l => l.DeliveryNoteLineId is not null).ToDictionary(l => l.DeliveryNoteLineId!.Value, l => l.DeliveryNoteId!.Value);
        await InvoiceLinks.ReplaceAsync(links, companyId, written.Id, h.TransactionTypeId,
            InvoiceLinks.Build(save.Lines, written.LineIds, noteOfLine, h.InvoiceKind == SalesInvoiceKind.WithDelivery), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", h.Id, new { Settled = settlement.Select(l => l.AdvanceInvoiceId).Distinct(), Amount = -settlement.Sum(l => l.NetAmount + l.VatAmount) });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }

    /// <summary>Avansurile date: ale clientului, cu rest, in moneda facturii (52521).</summary>
    private static IReadOnlyList<InvoiceAdvanceOpen> Chosen(IReadOnlyList<InvoiceAdvanceOpen> open, IReadOnlyList<AdvanceSettlementInput> wanted, string currency)
    {
        var result = new List<InvoiceAdvanceOpen>();
        foreach (var w in wanted.DistinctBy(w => w.AdvanceInvoiceId))
        {
            var rows = open.Where(a => a.AdvanceInvoiceId == w.AdvanceInvoiceId).ToList();
            if (rows.Count == 0)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_ADVANCE_OVER_BALANCE", "Avansul ales nu este al clientului sau este deja regularizat integral.");
            }

            if (rows[0].CurrencyCode != currency)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_ADVANCE_CURRENCY",
                    $"Avansul {rows[0].Number} este în {rows[0].CurrencyCode}, iar factura în {currency}; avansul se regularizează doar în aceeași monedă.");
            }

            result.AddRange(rows);
        }

        return result;
    }

    /// <summary>Propunerea (V5 3.3): avansurile comenzilor facturii, apoi ale clientului fara comanda, in moneda facturii.</summary>
    private static IReadOnlyList<InvoiceAdvanceOpen> Proposed(IReadOnlyList<InvoiceAdvanceOpen> open, SalesInvoiceDetail invoice)
    {
        var orders = invoice.Lines.Where(l => l.SalesOrderId is not null).Select(l => l.SalesOrderId!.Value).ToHashSet();
        var same = open.Where(a => a.CurrencyCode == invoice.Header.CurrencyCode).ToList();
        return [.. same.Where(a => a.SalesOrderId is { } o && orders.Contains(o)), .. same.Where(a => a.SalesOrderId is null)];
    }

    /// <summary>Liniile de regularizare: pe fiecare cota, restul avansului plafonat la baza pozitiva ramasa a facturii pe cota.</summary>
    internal static IReadOnlyList<InvoiceLineSave> Lines(IReadOnlyList<InvoiceAdvanceOpen> advances, IReadOnlyList<InvoiceLineSave> positive,
        PrecisionInfo amounts)
    {
        var room = positive.GroupBy(l => (l.VatCategoryCode, l.VatPercent)).ToDictionary(g => g.Key, g => g.Sum(l => l.NetAmount));
        var lines = new List<InvoiceLineSave>();
        foreach (var a in advances)
        {
            var key = (a.VatCategoryCode, a.VatPercent);
            var free = room.GetValueOrDefault(key);
            var amount = Math.Min(a.OpenBase, free);
            if (amount <= 0m)
            {
                continue;
            }

            room[key] = free - amount;
            // Regularizarea integrala a cotei ia TVA-ul facturat al avansului pe cota; cea partiala, baza × cota.
            var vat = amount == a.Base && a.SettledBase == 0m ? a.Vat : InvoiceCalculator.Money(amount * a.VatPercent / 100m, amounts);
            lines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.AdvanceSettlement, null, null, null, AdvanceTexts.Settlement(a.Number, a.VatPercent), a.UomId,
                -1m, -1m, null, amount, 0m, a.VatRateId, a.VatPercent, a.VatCategoryCode, null, -amount, -vat, 0m, 0m, null, null, null, null, null, null,
                AdvanceInvoiceId: a.AdvanceInvoiceId));
        }

        return lines;
    }
}

/// <summary>Alegerea tranzactiei unei facturi dupa comportament: cea ceruta, daca e vizibila utilizatorului, altfel cea implicita.</summary>
internal static class InvoiceTransactions
{
    public static async Task<TransactionTypeDto> ChooseAsync(ITransactionTypeService transactions, int companyId, string behavior, int? chosen, CancellationToken ct)
    {
        var visible = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.Invoice, ct).ConfigureAwait(false))
            .Where(t => t.Behavior == behavior).ToList();
        return (chosen is { } id ? visible.FirstOrDefault(t => t.Id == id) : visible.OrderByDescending(t => t.IsDefault).FirstOrDefault())
            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă pentru acest tip de factură.");
    }
}
