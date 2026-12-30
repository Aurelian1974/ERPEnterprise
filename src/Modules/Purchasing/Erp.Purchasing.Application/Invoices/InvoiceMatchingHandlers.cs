using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

// Potrivirea comandă–NIR–factură, blocarea la plată, aprobarea facturii și repartizarea pe centre de cost (02.04, A5 4.4–4.6; pasul A5.2).

/// <summary>
/// Rulează potrivirea pe liniile unei facturi (la fiecare salvare a ciornei și la validare, A5 4.4): datele NIR-urilor și ale comenzilor din store, toleranțele din setări,
/// rezultatele în SupplierInvoiceMatch și MatchStatus pe antet. Deciziile deja luate rămân (și contează în starea antetului).
/// </summary>
public sealed class InvoiceMatching(ISupplierInvoiceStore store, IPurchaseSettingsProvider settings, IPrecisionService precision, ICurrentContext context)
{
    /// <returns>Rezultatele, starea antetului, datele surselor și versiunea nouă a facturii (scrierea potrivirii o schimbă; null când nu s-a scris nimic).</returns>
    public async Task<(IReadOnlyList<MatchOutcome> Outcomes, InvoiceMatchStatus Status, MatchData Data, byte[]? RowVersion)> RunAsync(SupplierInvoiceDetail invoice,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Header.DocKind != SupplierInvoiceKind.Invoice)
        {
            // Avansurile și notele de credit nu se potrivesc cu NIR-urile (A5 4.4 privește factura de marfă și servicii).
            return ([], InvoiceMatchStatus.NoSources, new MatchData([], []), null);
        }

        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var s = await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false);
        var data = await store.GetMatchDataAsync(context.CompanyId, invoice.Header.Id, ct).ConfigureAwait(false);
        var byLine = data.Lines.ToDictionary(l => l.LineId);
        var outcomes = invoice.Lines.Select(l =>
        {
            byLine.TryGetValue(l.Id, out var d);
            var price = l.QtyBase == 0m ? l.UnitPrice : l.NetAmount / l.QtyBase;
            return InvoiceMatcher.Match(new MatchInput(l.Id, l.LineKind, l.SourceDocumentType, l.QtyBase, price, invoice.Header.ExchangeRate, d?.ReceiptNetUnitPrice,
                d?.ReceiptOpenQtyBase, d?.OrderNetUnitPrice, d?.ReceiptLineId, d?.OrderLineId), s.QtyVarianceTolerancePct, s.PriceVarianceTolerancePct,
                s.PriceVarianceToleranceAmount, amounts);
        }).ToList();

        var decided = (invoice.Matches ?? []).Where(m => m.Decision is not null).ToDictionary(m => m.LineId);
        var status = InvoiceMatcher.Status([.. outcomes.Select(o => decided.TryGetValue(o.LineId, out var m) ? (m.Result, m.Decision) : (o.Result, (MatchDecision?)null))]);
        var rowVersion = await store.SaveMatchesAsync(context.CompanyId, invoice.Header.Id, outcomes, status, ct).ConfigureAwait(false);
        return (outcomes, status, data, rowVersion);
    }

    /// <summary>Avertizările de potrivire pentru ecran: diferențele peste toleranță și liniile fără comandă.</summary>
    public static IReadOnlyList<string> Warnings(IReadOnlyList<MatchOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var warnings = new List<string>();
        var qty = outcomes.Count(o => o.Result == InvoiceMatchResult.QuantityDifference);
        var price = outcomes.Count(o => o.Result == InvoiceMatchResult.PriceDifference);
        if (qty > 0)
        {
            warnings.Add($"Diferențe de cantitate față de NIR: {qty} linii.");
        }

        if (price > 0)
        {
            warnings.Add($"Diferențe de preț peste toleranță: {price} linii.");
        }

        return warnings;
    }
}

/// <summary>Regulile A5.2: aprobarea cerută, motivul blocării la plată, repartizarea și ținta corecției CA.</summary>
public static class InvoiceControlRules
{
    /// <summary>Aprobarea e cerută pentru factura fără comandă și fără NIR peste InvoiceApprovalWithoutOrderAboveRon (A5 4.5, fără TVA).</summary>
    public static bool ApprovalRequired(SupplierInvoiceDetail invoice, PurchaseSettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(settings);
        return invoice.Header.DocKind == SupplierInvoiceKind.Invoice && invoice.Lines.All(l => l.SourceLineId is null)
            && invoice.Header.NetAmountRon > settings.InvoiceApprovalWithoutOrderAboveRon;
    }

    /// <summary>
    /// Motivul blocării la plată (A5 3.2): 1 diferențe nedecise (cu PaymentBlockOnDifferences), 3 notă de credit așteptată, 2 aprobare cerută și neacordată; blocarea
    /// manuală (4) rămâne dacă nu e alt motiv.
    /// </summary>
    public static byte? BlockReason(PurchaseSettingsDto settings, InvoiceMatchStatus status, IEnumerable<MatchDecision?> decisions, bool approvalPending, byte? current)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (status == InvoiceMatchStatus.Undecided && settings.PaymentBlockOnDifferences)
        {
            return 1;
        }

        if (decisions.Any(d => d == MatchDecision.CreditNoteRequested))
        {
            return 3;
        }

        if (approvalPending)
        {
            return 2;
        }

        return current == 4 ? (byte)4 : null;
    }

    /// <summary>
    /// Repartizarea unei linii (A5 3.3, 4.6): doar pe servicii și cheltuieli, toate în procent sau toate în sumă, fiecare cu centru de cost sau proiect; Σ = 100% sau valoarea
    /// liniei (53408). Valoarea în lei se împarte pe părți, ultima primind restul.
    /// </summary>
    public static IReadOnlyList<InvoiceSplitSave> Splits(InvoiceLineSave line, IReadOnlyList<InvoiceSplitInput>? splits, decimal exchangeRate,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (splits is not { Count: > 0 })
        {
            return [];
        }

        static ErpException Invalid(string message) => new(ErpErrorKind.Validation, InvoiceErrorCodes.SplitInvalid, message);
        if (line.LineKind is not (InvoiceLineKind.Service or InvoiceLineKind.Deposit))
        {
            throw Invalid($"Linia {line.LineNumber}: doar serviciile și cheltuielile se repartizează pe centre de cost.");
        }

        if (splits.Any(s => (s.Pct is null) == (s.Amount is null) || (s.CostCenterId is null && s.ProjectId is null) || s.Pct <= 0m || s.Amount == 0m))
        {
            throw Invalid($"Linia {line.LineNumber}: fiecare parte are un centru de cost sau un proiect și fie un procent pozitiv, fie o sumă.");
        }

        var byPct = splits[0].Pct is not null;
        if (splits.Any(s => (s.Pct is not null) != byPct))
        {
            throw Invalid($"Linia {line.LineNumber}: repartizarea este fie în procente, fie în sume.");
        }

        var total = byPct ? splits.Sum(s => s.Pct!.Value) : splits.Sum(s => s.Amount!.Value);
        if (byPct ? total != 100m : total != line.NetAmount)
        {
            throw Invalid(byPct
                ? string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Linia {line.LineNumber}: repartizarea dă {total:0.##}%, nu 100%.")
                : string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Linia {line.LineNumber}: repartizarea dă {total:N2}, nu valoarea liniei ({line.NetAmount:N2})."));
        }

        var result = new List<InvoiceSplitSave>();
        var left = line.NetAmountRon;
        for (var i = 0; i < splits.Count; i++)
        {
            var s = splits[i];
            var ron = i == splits.Count - 1 ? left
                : byPct ? PrecisionRounding.Amount(line.NetAmountRon * s.Pct!.Value / 100m, amounts)
                : PrecisionRounding.Amount(s.Amount!.Value * exchangeRate, amounts);
            result.Add(new InvoiceSplitSave(line.LineNumber, s.CostCenterId, s.ProjectId, s.Pct, s.Amount, ron));
            left -= ron;
        }

        return result;
    }

    /// <summary>Centrul de cost cu cea mai mare valoare a facturii, după repartizare (A5 4.5, aprobatorul „responsabilul centrului de cost”).</summary>
    public static int? MainCostCenter(SupplierInvoiceDetail invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var splits = invoice.Splits ?? [];
        var parts = invoice.Lines.SelectMany(l =>
        {
            var own = splits.Where(s => s.LineId == l.Id).ToList();
            return own.Count > 0
                ? own.Select(s => (CostCenterId: s.CostCenterId ?? l.CostCenterId ?? invoice.Header.CostCenterId, s.AmountRon))
                : [(l.CostCenterId ?? invoice.Header.CostCenterId, l.NetAmountRon)];
        });
        return parts.Where(p => p.CostCenterId is not null).GroupBy(p => p.CostCenterId!.Value).OrderByDescending(g => g.Sum(p => p.AmountRon)).ThenBy(g => g.Key)
            .Select(g => (int?)g.Key).FirstOrDefault();
    }

    /// <summary>Ținta corecției CA: suma în lei împărțită pe rândurile de urmărire ale liniei NIR după cantitate (A4 regula 3), ultimul cu restul.</summary>
    public static IReadOnlyList<InboundCostTarget> Targets(IReadOnlyList<ReceiptTrackingRow> tracking, long receiptLineId, decimal amountRon,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(tracking);
        var rows = tracking.Where(t => t.ReceiptLineId == receiptLineId).ToList();
        var qty = rows.Sum(r => r.QtyBase);
        var result = new List<InboundCostTarget>();
        var left = amountRon;
        for (var i = 0; i < rows.Count; i++)
        {
            var share = i == rows.Count - 1 || qty == 0m ? left : PrecisionRounding.Amount(amountRon * rows[i].QtyBase / qty, amounts);
            result.Add(new InboundCostTarget(PurchaseDocumentTypes.Module, rows[i].TrackingId, share));
            left -= share;
        }

        return result;
    }

    /// <summary>Corecția CA a diferențelor de preț în toleranță, grupată pe factură (A5 4.4); fără ținte, nimic.</summary>
    public static IReadOnlyList<InboundCostTarget> ToleranceTargets(IReadOnlyList<MatchOutcome> outcomes, IReadOnlyList<ReceiptTrackingRow> tracking,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        return [.. outcomes.Where(o => o.Result == InvoiceMatchResult.WithinTolerance && o.PriceDiffAmountRon != 0m && o.ReceiptLineId is not null)
            .SelectMany(o => Targets(tracking, o.ReceiptLineId!.Value, o.PriceDiffAmountRon, amounts))];
    }
}

internal sealed class DecideInvoiceDifferenceValidator : AbstractValidator<DecideInvoiceDifference>
{
    public DecideInvoiceDifferenceValidator()
    {
        RuleFor(x => x.Decision).IsInEnum().WithMessage("Decizia nu este validă.");
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
    }
}

internal sealed class DecideInvoiceDifferenceHandler(ISupplierInvoiceStore store, IStockLedger ledger, IPurchaseSettingsProvider settings, IPeriodLock periods,
    IOutbox outbox, IPurchaseExceptionWriter exceptions, IPrecisionService precision, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<DecideInvoiceDifference, InvoiceMatchStatus>
{
    public async Task<InvoiceMatchStatus> Handle(DecideInvoiceDifference request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var invoice = await store.GetAsync(companyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var match = invoice.Matches?.FirstOrDefault(m => m.Id == request.MatchId)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Diferența nu există pe această factură.");
        var line = invoice.Lines.First(l => l.Id == match.LineId);
        var h = invoice.Header;
        var today = OrderDays.Today(time);
        int? landedCostId = null;

        if (request.Decision == MatchDecision.Accepted)
        {
            await ReceiptPeriods.EnsureOpenAsync(periods, companyId, today, cancellationToken).ConfigureAwait(false);
            if (match.Result == InvoiceMatchResult.QuantityDifference)
            {
                // Cantitatea facturată în plus, fără notă de credit: pe cheltuială (6xx = 408), doar cu motiv.
                if (string.IsNullOrWhiteSpace(request.Reason))
                {
                    throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", "Acceptarea diferenței de cantitate cere un motiv.");
                }

                var amountRon = line.QtyBase == 0m ? 0m : PrecisionRounding.Amount(line.NetAmountRon * match.QtyDiff / line.QtyBase, amounts);
                await EnqueueAsync(invoice, line, match, "Expense", amountRon, today, cancellationToken).ConfigureAwait(false);
            }
            else if (match.Result == InvoiceMatchResult.PriceDifference && match.ReceiptLineId is { } receiptLineId && match.PriceDiffAmountRon != 0m)
            {
                // Prețul nou acceptat: documentul CA pe rândurile de urmărire ale NIR-ului (partea în stoc corectează costul, partea vândută merge pe 607).
                var data = await store.GetMatchDataAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false);
                var targets = InvoiceControlRules.Targets(data.Tracking, receiptLineId, match.PriceDiffAmountRon, amounts);
                var id = await ledger.AdjustInboundCostAsync(new InboundCostAdjustmentRequest(companyId, InboundCostSourceKind.InvoicePriceDifference, h.Id, today,
                    match.PriceDiffAmountRon, AllocationBasis.Manual, targets, true), cancellationToken).ConfigureAwait(false);
                if (id == 0)
                {
                    await EnqueueAsync(invoice, line, match, "StockDirect", match.PriceDiffAmountRon, today, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    landedCostId = id;
                }
            }
        }

        var status = await store.DecideMatchAsync(companyId, h.Id, match.Id, request.Decision, request.Reason?.Trim(), landedCostId, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (request.Decision == MatchDecision.Accepted && match.Result is InvoiceMatchResult.QuantityDifference or InvoiceMatchResult.PriceDifference)
        {
            // Jurnalul de exceptii (A7 3.5), in tranzactia deciziei: diferenta acceptata, cu valoarea ei.
            var amount = match.Result == InvoiceMatchResult.PriceDifference ? match.PriceDiffAmountRon
                : line.QtyBase == 0m ? 0m : PrecisionRounding.Amount(line.NetAmountRon * match.QtyDiff / line.QtyBase, amounts);
            await exceptions.WriteAsync(new PurchaseExceptionDto(companyId, PurchaseExceptionCodes.InvoiceDifferenceAccepted, PurchaseDocumentTypes.SupplierInvoice, h.Id,
                line.Id, h.PartnerId, amount, System.Text.Json.JsonSerializer.Serialize(new { match.Result, match.OrderPrice, match.InvoicePrice, match.QtyDiff }),
                h.CreatedBy, context.UserId, string.IsNullOrWhiteSpace(request.Reason) ? "Diferență acceptată" : request.Reason.Trim()), cancellationToken).ConfigureAwait(false);
        }
        var s = await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
        var decisions = (invoice.Matches ?? []).Select(m => m.Id == match.Id ? request.Decision : m.Decision);
        var reason = InvoiceControlRules.BlockReason(s, status, decisions, InvoiceControlRules.ApprovalRequired(invoice, s) && h.ApprovalStatus != 2, h.PaymentBlockReason);
        await PaymentBlocks.ApplyAsync(store, outbox, context, h.Id, h.PaymentBlockReason, reason, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", h.Id, new { request.MatchId, request.Decision, LandedCostId = landedCostId, MatchStatus = status, PaymentBlockReason = reason });
        return status;
    }

    private Task EnqueueAsync(SupplierInvoiceDetail invoice, SupplierInvoiceLineDto line, InvoiceMatchDto match, string component, decimal amountRon, DateOnly date,
        CancellationToken ct)
    {
        var h = invoice.Header;
        var number = h.Number ?? h.SupplierDocNo;
        var payload = new AccountingPayload(DiferentaFacturaFurnizorAcceptata.DocumentType, number, date, date, "RON", 1m, ["Supplier"],
            [new AccountingComponent(component, amountRon, amountRon)
            {
                PartnerId = h.PartnerId, ItemId = line.ItemId, CostCenterId = line.CostCenterId ?? h.CostCenterId, ProjectId = line.ProjectId ?? h.ProjectId,
                WarehouseId = component == "StockDirect" ? line.GoodsWarehouseId : null,
                SourceLineRef = match.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }])
        {
            SourceModule = "Purchasing", DocumentId = match.Id, PartnerId = h.PartnerId,
        };
        return outbox.EnqueueAsync(new DiferentaFacturaFurnizorAcceptata(h.Id, match.Id, number, h.PartnerId)
        {
            Accounting = payload, CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct);
    }
}

/// <summary>Schimbarea motivului de blocare: pe factură și, pentru partida F3, prin PlataFacturiiFurnizorBlocata (doar când se schimbă starea).</summary>
internal static class PaymentBlocks
{
    public static async Task ApplyAsync(ISupplierInvoiceStore store, IOutbox outbox, ICurrentContext context, long invoiceId, byte? current, byte? next, CancellationToken ct)
    {
        if (current == next)
        {
            return;
        }

        await store.SetPaymentBlockAsync(context.CompanyId, invoiceId, next, ct).ConfigureAwait(false);
        if ((current is null) != (next is null))
        {
            await outbox.EnqueueAsync(new PlataFacturiiFurnizorBlocata(invoiceId, next is not null, next) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId },
                ct).ConfigureAwait(false);
        }
    }
}

internal sealed class SetSupplierInvoiceLineKindHandler(ISupplierInvoiceStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SetSupplierInvoiceLineKind, InvoiceLineKind>
{
    public async Task<InvoiceLineKind> Handle(SetSupplierInvoiceLineKind request, CancellationToken cancellationToken)
    {
        await store.SetLineKindAsync(context.CompanyId, request.InvoiceId, request.LineId, request.LineKind, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.InvoiceId, new { request.LineId, request.LineKind });
        return request.LineKind;
    }
}

internal sealed class SetSupplierInvoicePaymentBlockHandler(ISupplierInvoiceStore store, IPurchaseSettingsProvider settings, IOutbox outbox, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SetSupplierInvoicePaymentBlock, byte?>
{
    public async Task<byte?> Handle(SetSupplierInvoicePaymentBlock request, CancellationToken cancellationToken)
    {
        var invoice = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var h = invoice.Header;
        if (h.Status != SupplierInvoiceStatus.Validated)
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Plata se blochează sau se deblochează doar pe factura validată.");
        }

        byte? next;
        if (request.Blocked)
        {
            next = h.PaymentBlockReason ?? 4;
        }
        else
        {
            var matches = invoice.Matches ?? [];
            if (matches.Any(m => (m.Result is InvoiceMatchResult.QuantityDifference or InvoiceMatchResult.PriceDifference) && (m.Decision is null or MatchDecision.CreditNoteRequested)))
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.DifferenceUndecided,
                    "Factura are diferențe nedecise sau o notă de credit încă așteptată; plata rămâne blocată.");
            }

            var s = await settings.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
            if (InvoiceControlRules.ApprovalRequired(invoice, s) && h.ApprovalStatus != 2)
            {
                throw InvoiceErrors.Conflict(InvoiceErrorCodes.ApprovalRequired, "Factura nu este încă aprobată; plata rămâne blocată până la aprobare.");
            }

            next = null;
        }

        await PaymentBlocks.ApplyAsync(store, outbox, context, h.Id, h.PaymentBlockReason, next, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", h.Id, new { PaymentBlockReason = next });
        return next;
    }
}

internal sealed class SubmitSupplierInvoiceHandler(ISupplierInvoiceStore store, IPurchaseSettingsProvider settings, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SubmitSupplierInvoice, byte>
{
    public async Task<byte> Handle(SubmitSupplierInvoice request, CancellationToken cancellationToken)
    {
        var invoice = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var s = await settings.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (!InvoiceControlRules.ApprovalRequired(invoice, s))
        {
            throw InvoiceErrors.Conflict("PURCH_INVOICE_NOT_EDITABLE", "Factura nu cere aprobare; se poate valida direct.");
        }

        var approval = await store.ApprovalAsync(context.CompanyId, request.Id, 1, null, null, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.Id, new { Submitted = true, CostCenterId = InvoiceControlRules.MainCostCenter(invoice) });
        return approval;
    }
}

internal sealed class WithdrawSupplierInvoiceHandler(ISupplierInvoiceStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<WithdrawSupplierInvoice, byte>
{
    public async Task<byte> Handle(WithdrawSupplierInvoice request, CancellationToken cancellationToken)
    {
        var approval = await store.ApprovalAsync(context.CompanyId, request.Id, 3, null, null, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.Id, new { Withdrawn = true });
        return approval;
    }
}

internal sealed class DecideSupplierInvoiceApprovalValidator : AbstractValidator<DecideSupplierInvoiceApproval>
{
    public DecideSupplierInvoiceApprovalValidator()
    {
        RuleFor(x => x.Decision).InclusiveBetween((byte)1, (byte)3).WithMessage("Decizia este 1 (aprobat), 2 (returnat) sau 3 (respins).");
        RuleFor(x => x.Comment).NotEmpty().When(x => x.Decision != 1).WithMessage("Returnarea sau respingerea cere un comentariu.");
        RuleFor(x => x.Comment).MaximumLength(500).WithMessage("Comentariul are cel mult 500 de caractere.");
    }
}

/// <summary>
/// Decizia aprobatorului (A5 4.5): responsabilul centrului de cost cu partea cea mai mare a facturii (Nucleu, DimensionValue.ResponsibleUserId); fără responsabil, cine are
/// dreptul Purch.Invoice.DecideDifferences. Autorul și cel care a trimis-o nu aprobă (53419). Pe factura validată de urgență, aprobarea deblochează plata.
/// </summary>
internal sealed class DecideSupplierInvoiceApprovalHandler(ISupplierInvoiceStore store, IPurchaseSettingsProvider settings, IOutbox outbox,
    IPurchaseExceptionWriter exceptions, ICurrentContext context, IAuditScope audit) : ICommandHandler<DecideSupplierInvoiceApproval, byte>
{
    public async Task<byte> Handle(DecideSupplierInvoiceApproval request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var invoice = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        var costCenter = InvoiceControlRules.MainCostCenter(invoice);
        int? responsible = null;
        if (costCenter is { } cc)
        {
            (await store.GetCostCenterResponsiblesAsync([cc], cancellationToken).ConfigureAwait(false)).TryGetValue(cc, out responsible);
        }

        var allowed = responsible is { } r ? r == context.UserId : context.HasPermission(PurchasingPermissions.InvoiceDecideDifferences);
        if (!allowed)
        {
            throw new ErpException(ErpErrorKind.Forbidden, InvoiceErrorCodes.ApproverInvalid, responsible is null
                ? "Aprobarea facturii cere dreptul Purch.Invoice.DecideDifferences."
                : "Factura o aprobă responsabilul centrului de cost cu partea cea mai mare.");
        }

        var approval = await store.ApprovalAsync(companyId, request.Id, 2, request.Decision, request.Comment?.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        var h = invoice.Header;
        if (approval == 2)
        {
            await exceptions.WriteAsync(new PurchaseExceptionDto(companyId, PurchaseExceptionCodes.InvoiceWithoutOrderApproved, PurchaseDocumentTypes.SupplierInvoice, h.Id, null,
                h.PartnerId, h.NetAmountRon, null, h.CreatedBy, context.UserId, string.IsNullOrWhiteSpace(request.Comment) ? "Factură fără comandă aprobată" : request.Comment.Trim()),
                cancellationToken).ConfigureAwait(false);
        }
        if (h.Status == SupplierInvoiceStatus.Validated)
        {
            var s = await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false);
            var reason = InvoiceControlRules.BlockReason(s, (InvoiceMatchStatus)h.MatchStatus, (invoice.Matches ?? []).Select(m => m.Decision), approval != 2,
                h.PaymentBlockReason);
            await PaymentBlocks.ApplyAsync(store, outbox, context, h.Id, h.PaymentBlockReason, reason, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.SupplierInvoice", request.Id, new { request.Decision, ApprovalStatus = approval, CostCenterId = costCenter });
        return approval;
    }
}
