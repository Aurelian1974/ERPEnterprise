using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Returns;

internal sealed class GetReturnsHandler(ICustomerReturnStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetReturns, IReadOnlyList<CustomerReturnRow>>
{
    public Task<IReadOnlyList<CustomerReturnRow>> Handle(GetReturns request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetReturnHandler(ICustomerReturnStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetReturn, CustomerReturnDetail>
{
    public async Task<CustomerReturnDetail> Handle(GetReturn request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
        ?? throw ReturnErrors.NotFound();
}

internal sealed class GetReturnPoliciesHandler(ICustomerReturnStore store, ICurrentContext context)
    : IQueryHandler<GetReturnPolicies, IReadOnlyList<ReturnPolicyDto>>
{
    public Task<IReadOnlyList<ReturnPolicyDto>> Handle(GetReturnPolicies request, CancellationToken cancellationToken) =>
        store.GetPoliciesAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class SaveReturnPolicyHandler(ICustomerReturnStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveReturnPolicy, int>
{
    public async Task<int> Handle(SaveReturnPolicy request, CancellationToken cancellationToken)
    {
        var id = await store.SavePolicyAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ReturnPolicy", id, new { request.Code, request.MaxDays, request.RequiresApproval, request.IsDefault, request.IsActive });
        return id;
    }
}

/// <summary>Regulile politicii de retur (V6 3.6), fara acces la date: termenul de la livrare si motivele acceptate.</summary>
public static class ReturnPolicyRules
{
    /// <summary>Returul e in termen daca data lui nu trece de data livrarii + zilele politicii.</summary>
    public static bool WithinDays(ReturnPolicyDto policy, DateOnly deliveredOn, DateOnly returnDate)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return returnDate.DayNumber - deliveredOn.DayNumber <= policy.MaxDays;
    }

    /// <summary>Politica fara motive enumerate le accepta pe toate.</summary>
    public static bool AcceptsReason(ReturnPolicyDto policy, int reasonId)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.ReasonIds.Count == 0 || policy.ReasonIds.Contains(reasonId);
    }
}

internal sealed class SaveReturnHandler(ICustomerReturnStore store, IDeliveryNoteStore notes, ITransactionTypeService transactions, IWarehouseLookup warehouses,
    ICustomerTermsProvider terms, Quotes.IQuoteStore quotes, INumberSeriesService numbers, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time,
    IPriceEngine prices, ISalesExceptionWriter? exceptions = null)
    : ICommandHandler<SaveReturn, SalesDocumentSaved>
{
    private const byte DepositPackagingPurpose = (byte)WarehousePurpose.DepositPackaging;

    public async Task<SalesDocumentSaved> Handle(SaveReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var existing = request.Id is { } id
            ? await store.GetAsync(companyId, id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound()
            : null;
        if (existing is not null && existing.Header.Status is not (CustomerReturnStatus.Draft or CustomerReturnStatus.Approved))
        {
            throw ReturnErrors.Locked();
        }

        var noteId = existing?.Header.DeliveryNoteId ?? request.DeliveryNoteId;
        var deposit = existing?.Header.IsDeposit ?? request.IsDeposit;
        if (deposit && noteId is not null)
        {
            throw SalesErrors.InvalidReference("Returul de ambalaje SGR nu are aviz sursă.");
        }

        var behavior = deposit ? ReturnErrors.DepositBehavior : noteId is null ? ReturnErrors.ManualBehavior : ReturnErrors.FromDeliveryNoteBehavior;
        var transaction = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.CustomerReturn, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(t => t.Behavior == behavior)
            ?? throw SalesErrors.InvalidReference("Nu aveți o tranzacție activă de retur de acest fel.");

        var policy = (await store.GetPoliciesAsync(companyId, request.PartnerId, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        var canOverride = context.HasPermission(SalesPermissions.ReturnPolicyOverride);
        var policyOverride = false;
        var reasonRefused = false;
        var overDays = false;
        var warnings = new List<string>();
        if (policy is not null && request.Lines.Select(l => l.ReasonId ?? request.ReasonId).Append(request.ReasonId).Distinct()
                .Any(r => !ReturnPolicyRules.AcceptsReason(policy, r)))
        {
            if (!canOverride)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_REASON_NOT_ALLOWED",
                    $"Politica de retur „{policy.Name}” a clientului nu acceptă motivul ales.");
            }

            policyOverride = true;
            reasonRefused = true;
            warnings.Add($"Motivul nu este acceptat de politica „{policy.Name}”; returul e salvat ca excepție.");
        }

        var lines = new List<ReturnLineSave>();
        var lots = new List<ReturnLotSave>();
        int targetWarehouseId;
        int? depotId;
        int? deliveryPointId;
        string currency;
        if (noteId is { } sourceId)
        {
            var note = await notes.GetAsync(companyId, sourceId, context.UserId, today, cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_SOURCE_INVALID", "Avizul sursă nu există sau nu este în portofoliul dumneavoastră.");
            var h = note.Header;
            if (h.PartnerId != request.PartnerId || h.IsReversal || h.IsConsignment
                || h.Status is not (SalesDeliveryNoteStatus.Validated or SalesDeliveryNoteStatus.Closed or SalesDeliveryNoteStatus.Dispatched
                    or SalesDeliveryNoteStatus.Delivered))
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_SOURCE_INVALID",
                    "Avizul sursă nu este validat, este stornat, este de consignație sau este al altui client.");
            }

            var deliveredOn = h.DeliveredAt is { } at ? DateOnly.FromDateTime(at) : h.DocDate;
            if (policy is not null && !ReturnPolicyRules.WithinDays(policy, deliveredOn, request.DocDate))
            {
                if (!canOverride)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_POLICY_DAYS",
                        $"Returul depășește termenul de {policy.MaxDays} zile de la livrarea din {deliveredOn:dd.MM.yyyy} (politica „{policy.Name}”).");
                }

                policyOverride = true;
                overDays = true;
                warnings.Add($"Returul depășește termenul de {policy.MaxDays} zile al politicii „{policy.Name}”; e salvat ca excepție.");
            }

            var (_, returnedLots) = await store.GetNoteStateAsync(companyId, sourceId, existing?.Header.Id, cancellationToken).ConfigureAwait(false);
            var noteLines = note.Lines.ToDictionary(l => l.Id);
            foreach (var input in request.Lines)
            {
                if (input.DeliveryNoteLineId is not { } lineId || !noteLines.TryGetValue(lineId, out var noteLine))
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_SOURCE_INVALID", "O linie a returului nu este a avizului sursă.");
                }

                if (!noteLine.IsStockable)
                {
                    throw SalesErrors.InvalidReference($"{noteLine.VariantCode} nu este stocabil; serviciile se creditează cu o notă de storno, fără retur.");
                }

                var lineNo = (short)(lines.Count + 1);
                var lineLots = note.Lots.Where(t => t.LineId == lineId).OrderBy(t => t.Id).ToList();
                var picked = new List<ReturnLotSave>();
                if (input.Lots is { Count: > 0 } chosen)
                {
                    foreach (var c in chosen)
                    {
                        var lot = lineLots.FirstOrDefault(t => t.Id == c.DeliveryNoteLotId)
                            ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_LOT_NOT_DELIVERED",
                                $"Linia {lineNo}: lotul ales nu a fost livrat pe avizul {h.Number}.");
                        picked.Add(new ReturnLotSave(lineNo, lot.Id, lot.LotId, lot.SerialId, c.QtyBase, lot.UnitCostRon));
                    }
                }
                else
                {
                    // Loturile se propun in ordinea livrarii, din ce a ramas nestornat si nereturnat pe fiecare.
                    var left = input.Qty;
                    foreach (var lot in lineLots)
                    {
                        var free = lot.QtyBase - lot.ReversedQtyBase - returnedLots.GetValueOrDefault(lot.Id);
                        var take = Math.Min(left, Math.Max(0m, free));
                        if (take > 0m)
                        {
                            picked.Add(new ReturnLotSave(lineNo, lot.Id, lot.LotId, lot.SerialId, take, lot.UnitCostRon));
                            left -= take;
                        }
                    }

                    if (left > 0m)
                    {
                        throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_OVER_DELIVERED",
                            $"Linia {lineNo} ({noteLine.VariantCode}): cantitatea depășește ce a rămas de returnat pe avizul {h.Number}.");
                    }
                }

                var cost = picked.Sum(t => t.QtyBase * (t.UnitCostRon ?? 0m));
                lines.Add(new ReturnLineSave(lineNo, lineId, noteLine.ItemVariantId, noteLine.UomId, input.Qty, input.ReasonId, noteLine.UnitPrice,
                    noteLine.DiscountPct, noteLine.VatRateId, noteLine.VatPercent, input.Qty == 0m ? null : PrecisionRounding.Stored(cost / input.Qty)));
                lots.AddRange(picked);
            }

            (targetWarehouseId, depotId, deliveryPointId, currency) = (h.WarehouseId, h.DepotId, h.DeliveryPointId, h.CurrencyCode.Trim());
        }
        else if (deposit)
        {
            // Ambalajele SGR goale (V6 3.7): garantia e pretul de lista al ambalajului pe lista clientului, fara TVA; ambalajele intra in gestiunea de ambalaje
            // SGR aleasa (S1, destinatia 3). Limita fata de ambalajele livrate (52740) o verifica sales.usp_Return_Save, in aceeasi tranzactie.
            var packaging = await warehouses.GetAsync(request.WarehouseId ?? 0, cancellationToken).ConfigureAwait(false);
            if (packaging is null || packaging.CompanyId != companyId || !packaging.IsActive || packaging.Purpose != DepositPackagingPurpose)
            {
                throw SalesErrors.InvalidReference("Ambalajele SGR intră într-o gestiune activă de ambalaje SGR a firmei.");
            }

            var data = await quotes.LoadLineDataAsync(companyId, request.PartnerId, request.DocDate,
                [.. request.Lines.Where(l => l.ItemVariantId is not null).Select(l => (l.ItemVariantId!.Value, (int?)null)).Distinct()], cancellationToken)
                .ConfigureAwait(false);
            var items = data.Items.ToDictionary(i => i.ItemVariantId);
            var listId = await prices.ResolvePriceListAsync(companyId, request.PartnerId, "RON", cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_LIST_MISSING", "Clientul nu are o listă de prețuri în lei pentru garanția SGR.");
            var priced = (await prices.PriceAsync(new PriceRequest(companyId, request.PartnerId, null, SalesDocumentType.CustomerReturn, 0, listId, request.DocDate,
                "RON", null, null, context.UserId, null, [],
                [.. request.Lines.Select((l, i) => new PriceRequestLine(i + 1, l.ItemVariantId ?? 0, null, l.Qty, packaging.Id, request.DocDate, null, null, []))]),
                cancellationToken).ConfigureAwait(false)).Lines.ToDictionary(l => l.LineKey);
            foreach (var input in request.Lines)
            {
                if (input.ItemVariantId is not { } variantId || !items.TryGetValue(variantId, out var item) || !item.IsStockable)
                {
                    throw SalesErrors.InvalidReference("Linia returului SGR are un ambalaj cu garanție al firmei.");
                }

                if (item.VatPercent != 0m)
                {
                    throw SalesErrors.InvalidReference($"Ambalajul {item.VariantCode} are TVA {item.VatPercent:0.##} %; garanția SGR e fără TVA (categoria O).");
                }

                var lineNo = (short)(lines.Count + 1);
                var price = priced.TryGetValue(lineNo, out var p) ? p.ListPrice : null;
                if (price is not { } unitPrice || unitPrice <= 0m)
                {
                    throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_MISSING", $"Ambalajul {item.VariantCode} nu are garanția în lista de prețuri a clientului.");
                }

                lines.Add(new ReturnLineSave(lineNo, null, variantId, item.UomId, input.Qty, input.ReasonId, unitPrice, 0m, item.VatRateId, item.VatPercent, null));
                lots.Add(new ReturnLotSave(lineNo, null, null, null, input.Qty, null));
            }

            (targetWarehouseId, depotId, deliveryPointId, currency) = (packaging.Id, null, null, "RON");
        }
        else
        {
            // Returul fara sursa (V6 regula 2): drept separat si motiv scris; se crediteaza separat, pe valoare.
            if (!context.HasPermission(SalesPermissions.ReturnWithoutSource) || string.IsNullOrWhiteSpace(request.ReasonNote))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "SALES_RET_MANUAL_RIGHT",
                    "Returul fără aviz sursă cere dreptul „Retur fără aviz sursă” și motivul scris.");
            }

            var data = await quotes.LoadLineDataAsync(companyId, request.PartnerId, request.DocDate,
                [.. request.Lines.Where(l => l.ItemVariantId is not null).Select(l => (l.ItemVariantId!.Value, (int?)null)).Distinct()], cancellationToken)
                .ConfigureAwait(false);
            var items = data.Items.ToDictionary(i => i.ItemVariantId);
            foreach (var input in request.Lines)
            {
                if (input.ItemVariantId is not { } variantId || !items.TryGetValue(variantId, out var item) || !item.IsStockable)
                {
                    throw SalesErrors.InvalidReference("Linia returului fără aviz are un articol stocabil al firmei.");
                }

                var lineNo = (short)(lines.Count + 1);
                lines.Add(new ReturnLineSave(lineNo, null, variantId, item.UomId, input.Qty, input.ReasonId, input.UnitPrice ?? 0m, 0m, item.VatRateId,
                    item.VatPercent, input.UnitCostRon));
                if (input.Lots is { Count: > 0 } chosen)
                {
                    lots.AddRange(chosen.Select(c => new ReturnLotSave(lineNo, null, c.LotId, null, c.QtyBase, input.UnitCostRon)));
                }
                else
                {
                    lots.Add(new ReturnLotSave(lineNo, null, null, null, input.Qty, input.UnitCostRon));
                }
            }

            var effective = await terms.GetEffectiveAsync(companyId, request.PartnerId, cancellationToken).ConfigureAwait(false);
            (targetWarehouseId, depotId, deliveryPointId, currency) = (request.WarehouseId!.Value, null, null, effective.CurrencyCode.Trim());
        }

        var target = await warehouses.GetAsync(targetWarehouseId, cancellationToken).ConfigureAwait(false);
        if (target is null || target.CompanyId != companyId || !target.IsActive)
        {
            throw SalesErrors.InvalidReference("Gestiunea în care revine marfa nu există în firmă sau este inactivă.");
        }

        if ((deposit ? target.Id : target.ReturnWarehouseId) is not { } returnWarehouseId)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_WAREHOUSE_MISSING",
                $"Gestiunea {target.Code} nu are o gestiune de retur asociată; alegeți-o în fișa gestiunii (Stocuri).");
        }

        var settings = await store.GetSettingsAsync(companyId, cancellationToken).ConfigureAwait(false);
        DocumentNumber? number = existing is null
            ? await numbers.NextAsync(companyId, SalesDocumentTypes.CustomerReturn, request.DocDate, cancellationToken,
                choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)
            : null;
        var save = new ReturnSave(existing?.Header.Id, transaction.Id, number?.Formatted, number?.Prefix, number?.Year, request.DocDate, request.PartnerId,
            deliveryPointId, noteId, Trim(request.CustomerDocRef), request.CustomerDocDate, returnWarehouseId, targetWarehouseId, depotId, request.ReasonId,
            Trim(request.ReasonNote), Trim(request.ComplaintRef), request.RequiresPickup, policy?.Id, policyOverride, currency,
            existing?.Header.QualityCheck ?? settings.ReturnQualityCheck, Trim(request.Notes));
        var written = await store.SaveAsync(companyId, save, lines, lots, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);

        if (noteId is { } linked)
        {
            await links.ConsumeAsync(companyId, ReturnErrors.Ref(written.Id), transaction.Id,
                [.. lines.Select(l => new LinkRequest(new SourceLineKey(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, linked,
                    l.DeliveryNoteLineId!.Value, SalesConsumptionGroups.Return), written.LineIds[l.LineNo], l.QtyAnnounced, null, null))],
                LinkState.Draft, cancellationToken).ConfigureAwait(false);
        }

        if (policyOverride && existing?.Header.PolicyOverride != true && exceptions is not null)
        {
            // Jurnalul de exceptii (V7 3.7): returul primit peste politica clientului (termen depasit sau motiv neacceptat), o data, la prima salvare in exceptie.
            await exceptions.WriteAsync(new SalesExceptionDto(companyId, SalesExceptionCodes.ReturnPolicyOverride, SalesDocumentTypes.CustomerReturn, written.Id, null,
                request.PartnerId, null, null, System.Text.Json.JsonSerializer.Serialize(new
                {
                    Number = number?.Formatted ?? existing?.Header.Number, Policy = policy?.Code, policy?.MaxDays, OverDays = overDays, ReasonRefused = reasonRefused,
                }), existing?.Header.CreatedBy ?? context.UserId, context.UserId, Trim(request.ReasonNote) ?? string.Empty, request.ReasonId), cancellationToken)
                .ConfigureAwait(false);
        }

        audit.Describe("Sales.CustomerReturn", written.Id, new
        {
            Number = number?.Formatted ?? existing?.Header.Number, transaction.Code, request.PartnerId, DeliveryNoteId = noteId, Lines = lines.Count,
            PolicyOverride = policyOverride,
        });
        return new SalesDocumentSaved(written.Id, written.RowVersion, warnings);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Receptia si deciziile returului (V6 3.2): miscarile de stoc prin IStockLedger, in tranzactia comenzii; evenimentele in outbox.
/// </summary>
public sealed class ReturnProcessing(ICustomerReturnStore store, IDeliveryNoteStore notes, IStockLedger ledger, IDocumentLinkService links, IPeriodLock periods,
    CreditNoteBuilder credits, IOutbox outbox, IPrecisionService precision, ICurrentContext context, TimeProvider time)
{
    public const string ReturnMovement = "RETURN_FROM_CUSTOMER";
    public const string ScrapMovement = "UNLOAD";

    /// <summary>
    /// Tipul sursei pentru miscarile deciziei de calitate (transfer in gestiunea tinta, casare). Separat de receptie (Sales.CustomerReturn, rol 1):
    /// cheia sursei e unica pe (tip document, linie, rol) si rolul are doar 1 principal / 2 contrapartida (S2 regula 6).
    /// </summary>
    public const string DecisionDocumentType = "Sales.CustomerReturnDecision";

    public async Task<ReturnState> ReceiveAsync(CustomerReturnDetail detail, IReadOnlyList<ReturnReceiptInput>? inputs, byte[] rowVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(detail);
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var h = detail.Header;
        if (h.Status is not (CustomerReturnStatus.Draft or CustomerReturnStatus.Approved))
        {
            throw ReturnErrors.Locked();
        }

        await EnsureOpenAsync(today, ct).ConfigureAwait(false);
        if (h.Status == CustomerReturnStatus.Draft && h.ReturnPolicyId is { } policyId
            && (await store.GetPoliciesAsync(companyId, null, ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == policyId) is { RequiresApproval: true })
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_RET_APPROVAL_EXPIRED",
                "Politica de retur a clientului cere autorizarea returului înainte de recepție.");
        }

        // Fara loturi date pe o linie primita partial, loturile ei se micsoreaza de la ultimul spre primul.
        var lotInputs = new List<ReturnReceivedLot>();
        foreach (var input in inputs ?? [])
        {
            var line = detail.Lines.FirstOrDefault(l => l.Id == input.LineId)
                ?? throw SalesErrors.InvalidReference("O linie primită nu este a returului.");
            var lineLots = detail.Lots.Where(t => t.LineId == line.Id).OrderBy(t => t.Id).ToList();
            if (input.Lots is { Count: > 0 } given)
            {
                lotInputs.AddRange(given);
                lotInputs.AddRange(lineLots.Where(t => given.All(g => g.Id != t.Id)).Select(t => new ReturnReceivedLot(t.Id, 0m)));
                continue;
            }

            var left = input.QtyReceived;
            foreach (var lot in lineLots)
            {
                var take = Math.Min(left, lot.QtyBase);
                lotInputs.Add(new ReturnReceivedLot(lot.Id, take));
                left -= take;
            }
        }

        await store.ReceiveAsync(companyId, h.Id, [.. (inputs ?? []).Select(i => new ReturnReceivedLine(i.LineId, i.QtyReceived))], lotInputs, today, rowVersion,
            context.UserId, ct).ConfigureAwait(false);
        if (h.DeliveryNoteId is not null)
        {
            await links.ActivateAsync(ReturnErrors.Ref(h.Id), ct).ConfigureAwait(false);
        }

        var received = await store.GetAsync(companyId, h.Id, 0, today, ct).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var variantOf = received.Lines.ToDictionary(l => l.Id, l => l.ItemVariantId);
        var movements = new List<ReturnMovement>();
        if (ledger.IsEnabled && received.Lots.Count > 0)
        {
            // Marfa intra in gestiunea de retur, pe lotul livrat, la costul iesirii initiale (V6 regula 1, 3.2 pasul 2).
            // Motivul returului e din nomenclatorul Vanzarilor (sales.ReasonCode) si ramane pe document; miscarea nu primeste motiv de stoc (inv.MovementReason).
            var posted = await ledger.PostAsync(new StockPostingRequest(companyId, SalesDocumentTypes.Module, SalesDocumentTypes.CustomerReturn, h.Id, h.Number,
                today, today, h.PartnerId, false,
                [.. received.Lots.Select(t => new StockMovementRequest(t.Id, 1, ReturnMovement, null, h.WarehouseId, variantOf[t.LineId], t.QtyBase,
                    t.UnitCostRon, t.LotId, null, null, t.SerialId, null, null, null))]), ct).ConfigureAwait(false);
            movements.AddRange(posted.Movements.Select(m => new ReturnMovement(m.SourceLineId, m.MovementId,
                m.QtyBase == 0m ? 0m : PrecisionRounding.Stored(Math.Abs(m.CostAmount) / Math.Abs(m.QtyBase)))));
        }

        var version = await store.SetMovementsAsync(companyId, h.Id, movements, ct).ConfigureAwait(false);
        received = await store.GetAsync(companyId, h.Id, 0, today, ct).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var note = h.DeliveryNoteId is { } noteId ? await notes.GetAsync(companyId, noteId, 0, today, ct).ConfigureAwait(false) : null;
        var amounts = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(ReturnEvents.Received(received, note, today, companyId, context.CorrelationId, amounts), ct).ConfigureAwait(false);

        if (!h.QualityCheck)
        {
            // Fara verificare de calitate (setarea firmei): marfa primita se repune direct in stocul vandabil.
            return await DecideAsync(received, [.. received.Lines.Where(l => l.QtyReceived > 0m)
                .Select(l => new ReturnDispositionInput(l.Id, ReturnDisposition.Restock))], version, ct).ConfigureAwait(false);
        }

        return new ReturnState(h.Id, h.Number, CustomerReturnStatus.Received, version);
    }

    public async Task<ReturnState> DecideAsync(CustomerReturnDetail detail, IReadOnlyList<ReturnDispositionInput> decisions, byte[] rowVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentNullException.ThrowIfNull(decisions);
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var h = detail.Header;
        await EnsureOpenAsync(today, ct).ConfigureAwait(false);
        var lines = detail.Lines.ToDictionary(l => l.Id);
        var saves = decisions.Select(d => new ReturnDispositionSave(d.LineId,
            d.Disposition, lines.TryGetValue(d.LineId, out var line) ? line.QtyReceived : 0m, string.IsNullOrWhiteSpace(d.Note) ? null : d.Note.Trim())).ToList();
        var (version, status) = await store.DispositionAsync(companyId, h.Id, saves, rowVersion, context.UserId, ct).ConfigureAwait(false);

        var requests = new List<StockMovementRequest>();
        foreach (var d in decisions)
        {
            var line = lines[d.LineId];
            foreach (var lot in detail.Lots.Where(t => t.LineId == line.Id && t.QtyBase > 0m))
            {
                if (d.Disposition == ReturnDisposition.Restock && h.TargetWarehouseId is { } target && target != h.WarehouseId)
                {
                    requests.Add(new StockMovementRequest(lot.Id, 1, "TRANSFER_OUT", null, h.WarehouseId, line.ItemVariantId, -lot.QtyBase, null, lot.LotId, null,
                        null, lot.SerialId, null, null, null));
                    requests.Add(new StockMovementRequest(lot.Id, 2, "TRANSFER_IN", h.DepotId, target, line.ItemVariantId, lot.QtyBase, null, lot.LotId, null, null,
                        lot.SerialId, null, null, null));
                }
                else if (d.Disposition == ReturnDisposition.Scrap)
                {
                    requests.Add(new StockMovementRequest(lot.Id, 1, ScrapMovement, null, h.WarehouseId, line.ItemVariantId, -lot.QtyBase, null, lot.LotId, null,
                        null, lot.SerialId, null, null, null));
                }
            }
        }

        if (ledger.IsEnabled && requests.Count > 0)
        {
            await ledger.PostAsync(new StockPostingRequest(companyId, SalesDocumentTypes.Module, DecisionDocumentType, h.Id, h.Number, today, today,
                h.PartnerId, false, requests), ct).ConfigureAwait(false);
        }

        foreach (var d in decisions)
        {
            var line = lines[d.LineId];
            await outbox.EnqueueAsync(new ReturClientDecizie(h.Id, h.Number, h.PartnerId, line.Id, line.ItemVariantId, d.Disposition, line.QtyReceived,
                h.WarehouseId) { CompanyId = companyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        }

        long? creditNoteId = null;
        if (status == CustomerReturnStatus.Verified)
        {
            if (detail.Lines.Sum(l => l.CreditQty) == 0m)
            {
                // Marfa nefacturata (V6 regula 6) sau returul fara sursa: nimic de creditat pe retur, deci se inchide.
                version = await store.SetCreditAsync(companyId, h.Id, null, true, context.UserId, ct).ConfigureAwait(false);
                status = CustomerReturnStatus.Closed;
            }
            else if ((await store.GetSettingsAsync(companyId, ct).ConfigureAwait(false)).AutoCreditOnReturn)
            {
                creditNoteId = (await credits.FromReturnAsync(h.Id, today, ct).ConfigureAwait(false)).Id;
                version = (await store.GetAsync(companyId, h.Id, 0, today, ct).ConfigureAwait(false))?.Header.RowVersion ?? version;
            }
        }

        return new ReturnState(h.Id, h.Number, status, version, creditNoteId);
    }

    private async Task EnsureOpenAsync(DateOnly date, CancellationToken ct)
    {
        if (await periods.IsClosedAsync(context.CompanyId, date, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna datei {date:dd.MM.yyyy} este închisă.");
        }
    }
}

/// <summary>
/// ReturClientReceptionat (V6 5.1). Blocul de contare priveste doar partea nefacturata a avizului: valoarea ei iese din 418 ca la stornarea avizului
/// („707 + 4428 = 418”, modelul AvizStornat), proportional cu cantitatea; partea facturata o conteaza nota de credit.
/// </summary>
public static class ReturnEvents
{
    public static ReturClientReceptionat Received(CustomerReturnDetail detail, SalesDeliveryNoteDetail? note, DateOnly date, int companyId, Guid correlationId,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(detail);
        var h = detail.Header;
        var noteLines = note?.Lines.ToDictionary(l => l.Id) ?? [];
        var components = new List<AccountingComponent>();
        // Avizul e citit dupa receptie, deci cantitatea iesita din linie cuprinde si returul acesta.
        var settled = detail.Lines.Where(l => l.DeliveryNoteLineId is not null).GroupBy(l => l.DeliveryNoteLineId!.Value)
            .ToDictionary(g => g.Key, g => (noteLines.GetValueOrDefault(g.Key)?.SettledQtyBase ?? 0m) - g.Sum(l => l.UninvoicedQty));
        foreach (var line in detail.Lines.Where(l => l.UninvoicedQty > 0m && l.DeliveryNoteLineId is not null))
        {
            if (!noteLines.TryGetValue(line.DeliveryNoteLineId!.Value, out var noteLine) || noteLine.QtyBase == 0m)
            {
                continue;
            }

            var before = settled[noteLine.Id];
            settled[noteLine.Id] = before + line.UninvoicedQty;
            AccountingComponent Component(string name, decimal amountRon) => new(name, amountRon, amountRon)
            {
                PartnerId = h.PartnerId, WarehouseId = note!.Header.WarehouseId, SourceLineRef = line.Id.ToString(CultureInfo.InvariantCulture),
            };

            var net = DeliveredValue.Part(noteLine.NetAmountRon, noteLine.QtyBase, before, line.UninvoicedQty, amounts);
            var vat = DeliveredValue.Part(noteLine.VatAmountRon, noteLine.QtyBase, before, line.UninvoicedQty, amounts);
            if (net != 0m)
            {
                components.Add(Component("Net", net));
            }

            if (vat != 0m)
            {
                components.Add(Component("Vat", vat));
            }
        }

        return new ReturClientReceptionat(h.Id, h.Number, h.PartnerId, h.WarehouseId, h.DeliveryNoteId, date,
            [.. detail.Lines.Where(l => l.QtyReceived > 0m).Select(l => new ReturnEventLine(l.Id, l.DeliveryNoteLineId, l.ItemVariantId, l.QtyReceived,
                l.UninvoicedQty, l.CostAmountRon ?? 0m))])
        {
            Accounting = components.Count == 0
                ? null
                : new AccountingPayload(SalesDocumentTypes.CustomerReturn, h.Number, date, date, "RON", 1m, [], components)
                {
                    SourceModule = "Sales", DocumentId = h.Id, PartnerId = h.PartnerId,
                },
            CompanyId = companyId, CorrelationId = correlationId,
        };
    }
}

internal sealed class ApproveReturnHandler(ICustomerReturnStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ApproveReturn, ReturnState>
{
    public async Task<ReturnState> Handle(ApproveReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var detail = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false) ?? throw ReturnErrors.NotFound();
        var policy = detail.Header.ReturnPolicyId is { } policyId
            ? (await store.GetPoliciesAsync(companyId, null, cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == policyId)
            : null;
        var validUntil = today.AddDays(policy?.ApprovalValidDays ?? 14);
        var version = await store.SetStatusAsync(companyId, request.Id, 1, validUntil, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CustomerReturn", request.Id, new { detail.Header.Number, Approved = true, ValidUntil = validUntil });
        return new ReturnState(request.Id, detail.Header.Number, CustomerReturnStatus.Approved, version);
    }
}

internal sealed class CancelReturnHandler(ICustomerReturnStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<CancelReturn, ReturnState>
{
    public async Task<ReturnState> Handle(CancelReturn request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw ReturnErrors.NotFound();
        var version = await store.SetStatusAsync(companyId, request.Id, 2, null, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(ReturnErrors.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CustomerReturn", request.Id, new { detail.Header.Number, Cancelled = true });
        return new ReturnState(request.Id, detail.Header.Number, CustomerReturnStatus.Cancelled, version);
    }
}

internal sealed class ReceiveReturnHandler(ICustomerReturnStore store, ReturnProcessing processing, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ReceiveReturn, ReturnState>
{
    public async Task<ReturnState> Handle(ReceiveReturn request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw ReturnErrors.NotFound();
        var state = await processing.ReceiveAsync(detail, request.Lines, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CustomerReturn", request.Id, new { state.Number, Received = true, state.Status, detail.Header.WarehouseId });
        return state;
    }
}

internal sealed class RecordReturnDispositionHandler(ICustomerReturnStore store, ReturnProcessing processing, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<RecordReturnDisposition, ReturnState>
{
    public async Task<ReturnState> Handle(RecordReturnDisposition request, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(context.CompanyId, request.Id, context.UserId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw ReturnErrors.NotFound();
        var state = await processing.DecideAsync(detail, request.Lines, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CustomerReturn", request.Id, new
        {
            state.Number, state.Status, state.CreditNoteId, Decisions = request.Lines.Select(l => new { l.LineId, l.Disposition }),
        });
        return state;
    }
}
