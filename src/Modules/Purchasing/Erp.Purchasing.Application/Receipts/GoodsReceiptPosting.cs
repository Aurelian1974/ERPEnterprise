using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Receipts;

/// <summary>
/// Validarea NIR-ului (A4 4.6), comună comenzii ValidateGoodsReceipt și facturii cu recepție (FF-REC, A5 4.8 pasul 3): verificările, numărul, stocul, legăturile, restul surselor
/// și evenimentul contabil. Rulează în tranzacția comenzii care o cheamă, deci o eroare anulează și documentul ei.
/// </summary>
public sealed class GoodsReceiptPosting(IGoodsReceiptStore store, SourceStateRefresher refresher, IDocumentLinkService links, IStockLedger ledger,
    INumberSeriesService numbers, IPurchaseSettingsProvider settingsProvider, IWarehouseLookup warehouses, IOutbox outbox, ReceiptDiscrepancyService discrepancies,
    IReceiptCommitteeStore committees, IEnumerable<IStockPolicyProvider> policies, IPeriodLock periods, ReceiptRetailService retail,
    Import.ImportReceiptCosts importCosts, IPurchaseExceptionWriter exceptions, ICurrentContext context, TimeProvider time)
{
    private const string MovementType = "RECEIPT_PURCHASE";

    /// <param name="confirmNegativeMarkup">În gestiunea la preț cu amănuntul, adaosul negativ pe o linie cere confirmarea explicită (A4 4.8).</param>
    public async Task<GoodsReceiptValidated> ValidateAsync(long receiptId, bool confirmNegativeMarkup, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, receiptId, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var h = detail.Header;
        if (h.Status == GoodsReceiptStatus.Counting)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptCountNotFinished, "Numărarea NIR-ului nu e încheiată; închideți numărarea înainte de validare.");
        }

        if (h.Status != GoodsReceiptStatus.Draft)
        {
            throw ReceiptErrors.NotEditable();
        }

        // Diferențele se recalculează chiar înainte de verificări, ca decizia să se ia pe cifrele de acum (A4 4.5).
        detail = await discrepancies.RefreshAsync(detail, cancellationToken).ConfigureAwait(false);
        h = detail.Header;
        var report = await CheckReceiptRulesAsync(detail, cancellationToken).ConfigureAwait(false);

        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, h.WarehouseId, cancellationToken).ConfigureAwait(false);
        if (h.SupplierDocKind == SupplierDocKind.None && !context.HasPermission(PurchasingPermissions.ReceiptNoSupplierDoc))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "PURCH_RECEIPT_NO_SUPPLIER_DOC",
                "NIR-ul fără document al furnizorului cere dreptul Purch.Receipt.NoSupplierDoc; completați avizul sau factura furnizorului.");
        }

        if (h.CurrencyCode != "RON" && h.ExchangeRateDate is null)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptExchangeRateMissing, "NIR-ul în valută nu are curs BNR la data recepției.");
        }

        // Luna închisă se refuză aici, nu doar în Stocuri: fără Stocuri licențiate nu se scrie nicio mișcare (A4 4.12), iar nota ar ajunge târziu la contare.
        await ReceiptPeriods.EnsureOpenAsync(periods, companyId, h.AccountingDate, cancellationToken).ConfigureAwait(false);
        // Gestiunea la preț cu amănuntul (A4 4.8): adaosul negativ nu blochează, dar cere confirmarea explicită; prețul lipsă îl refuză Stocurile (54008).
        var retailView = await retail.ComputeAsync(detail, cancellationToken).ConfigureAwait(false);
        if (retailView.IsRetail && !confirmNegativeMarkup && retailView.Lines.Any(l => !l.MissingPrice && l.Markup < 0m))
        {
            throw new ErpException(ErpErrorKind.Conflict, ReceiptRetailRules.NegativeMarkup,
                "O linie are adaosul negativ (prețul de vânzare fără TVA sub cost); confirmați validarea sau corectați prețul.");
        }

        // NIR-ul de import (A6 4.4): costul unitar din componente, DVI-ul validat (53654), diferența de curs de închis la contare.
        var importFx = await importCosts.PrepareAsync(h.Id, cancellationToken).ConfigureAwait(false);
        if (importFx is not null)
        {
            detail = await store.GetAsync(companyId, receiptId, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        }

        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.GoodsReceipt, h.ReceiptDate, cancellationToken).ConfigureAwait(false)).Formatted;
        await store.ValidateAsync(companyId, h.Id, number, OrderDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);
        if (report is not null)
        {
            var reportNumber = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.ReceiptReport, report.ReportDate, cancellationToken).ConfigureAwait(false)).Formatted;
            await committees.SetReportNumberAsync(companyId, h.Id, reportNumber, cancellationToken).ConfigureAwait(false);
        }

        var movementIds = await PostStockAsync(detail, number, importFx is not null, cancellationToken).ConfigureAwait(false);

        var dest = new DocumentRef(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, h.Id);
        await links.ActivateAsync(dest, cancellationToken).ConfigureAwait(false);
        var sources = await store.GetSourcesAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false);
        await RecordOverReceiptsAsync(detail, sources, cancellationToken).ConfigureAwait(false);
        var closedByOrder = await CloseRemaindersAsync(detail, sources, cancellationToken).ConfigureAwait(false);
        await refresher.RefreshAsync(sources.Select(s => (s.SourceDocumentType, s.SourceDocumentId)), closedByOrder, cancellationToken).ConfigureAwait(false);

        var validated = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var accounting = Import.ImportReceiptCosts.WithFx(GoodsReceiptRules.Accounting(validated, number, ledger.IsEnabled), validated, number, importFx ?? 0m);
        await outbox.EnqueueAsync(GoodsReceiptRules.ToEvent(validated, number, accounting, companyId, context.CorrelationId), cancellationToken).ConfigureAwait(false);

        return new GoodsReceiptValidated(h.Id, number, GoodsReceiptStatus.Validated, validated.Header.NetAmountRon, validated.Header.VatAmountRon, movementIds, validated.Header.RowVersion);
    }

    /// <summary>
    /// Verificările de recepție ale validării (A4 4.6 pasul 1): urmărirea după modul articolului (53304), termenul scurt acceptat (53312), diferențele fără motiv (53306) și comisia
    /// cu procesul-verbal (53307). Întoarce procesul-verbal al NIR-ului, dacă există, ca să primească numărul din seria PVR.
    /// </summary>
    private async Task<ReceiptReportDto?> CheckReceiptRulesAsync(GoodsReceiptDetail detail, CancellationToken ct)
    {
        var h = detail.Header;
        if (ledger.IsEnabled && policies.FirstOrDefault() is { } provider)
        {
            var accepted = detail.Lines.Where(l => l.AcceptedQty > 0m && l.IsStockable).ToList();
            var policy = await provider.GetManyAsync(h.WarehouseId, [.. accepted.Select(l => l.ItemVariantId).Distinct()], ct).ConfigureAwait(false);
            var tracking = detail.Tracking.ToLookup(t => t.LineId);
            foreach (var line in accepted)
            {
                if (policy.TryGetValue(line.ItemVariantId, out var p) && GoodsReceiptRules.TrackingProblem(p.Tracking, line.VariantCode, [.. tracking[line.Id]]) is { } problem)
                {
                    throw new ErpException(ErpErrorKind.Validation, PurchaseReceiptErrorCodes.ReceiptTrackingIncomplete, problem);
                }
            }
        }

        var rows = detail.Discrepancies ?? [];
        if (rows.Any(r => r.Kind == DiscrepancyKind.ShortShelfLife && r.Decision == DiscrepancyDecision.Accepted) && !context.HasPermission(PurchasingPermissions.ReceiptAcceptShortShelfLife))
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptShelfLifeShort,
                "Un lot are termenul rămas sub pragul setat; acceptarea cere dreptul Purch.Receipt.AcceptShortShelfLife.");
        }

        if (rows.Any(r => GoodsReceiptRules.NeedsReason(r.Kind, r.Decision, r.IsAuto) && r.ReasonId is null && string.IsNullOrWhiteSpace(r.Notes)))
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptDiscrepancyUndecided, "O diferență cere un motiv (nomenclatorul sau o notă).");
        }

        var rule = await store.GetRuleDataAsync(context.CompanyId, h.PartnerId, ct).ConfigureAwait(false);
        var report = await committees.GetReportAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false);
        if (GoodsReceiptRules.CommitteeRequired(rule.ReceiptCommitteeMode, rule.ReceiptCommitteeAboveRon, h.NetAmountRon, rows))
        {
            var committee = await committees.GetCommitteeAsync(context.CompanyId, h.WarehouseId, ct).ConfigureAwait(false);
            if (report is null || !GoodsReceiptRules.CommitteeQuorum(report.Members, committee))
            {
                throw new ErpException(ErpErrorKind.Conflict, PurchaseReceiptErrorCodes.ReceiptCommitteeRequired,
                    "Diferențele cer comisie de recepție: procesul-verbal trebuie să aibă cel puțin doi membri ai comisiei gestiunii, dintre care președintele ei.");
            }
        }

        return report;
    }

    /// <summary>
    /// Mișcările RECEIPT_PURCHASE, câte una pe rând de urmărire; fără Stocuri licențiat, numai valoarea rândului, pentru retur (A4 4.12). Intră cu valoarea liniei, nu cu cantitatea × costul rotunjit:
    /// 2.000 de baxuri a 10,00 lei, cu 12 bucăți în bax, sunt 20.000,00 lei, nu 24.000 × 0,833333. Costul complet al importului (<paramref name="importCosts"/>) e numai pe unitate.
    /// </summary>
    private async Task<IReadOnlyList<long>> PostStockAsync(GoodsReceiptDetail detail, string number, bool importCosts, CancellationToken ct)
    {
        var h = detail.Header;
        var tracking = detail.Tracking.ToLookup(t => t.LineId);
        var lines = new List<StockMovementRequest>();
        // Liniile de servicii (confirmarea prestării, A4 4.9) nu mișcă stocul.
        foreach (var line in detail.Lines.Where(l => l.AcceptedQty > 0m && l.IsStockable))
        {
            var parts = tracking[line.Id].ToList();
            var shares = PrecisionRounding.Shares(line.NetAmountRon, [.. parts.Select(t => t.QtyBase)]);
            foreach (var (t, i) in parts.Select((t, i) => (t, i)))
            {
                lines.Add(new StockMovementRequest(t.Id, 1, MovementType, h.DepotId, h.WarehouseId, line.ItemVariantId, t.QtyBase, line.UnitCostRon, null, t.LotCode, t.ExpiryDate, null,
                    line.CostCenterId, line.ProjectId, null) { ProductionDate = t.ProductionDate, NewSerialNo = t.SerialNo, InboundAmount = importCosts ? null : shares[i] });
            }
        }

        if (lines.Count == 0)
        {
            return [];
        }

        if (!ledger.IsEnabled)
        {
            await store.SetMovementsAsync(context.CompanyId, [.. lines.Select(l => new ReceiptMovementRow(l.SourceLineId, null, null, null, l.InboundAmount))], ct).ConfigureAwait(false);
            return [];
        }

        var posted = await ledger.PostAsync(new StockPostingRequest(context.CompanyId, PurchaseDocumentTypes.Module, PurchaseDocumentTypes.GoodsReceipt, h.Id, number, h.ReceiptDate,
            h.ReceiptDate, h.PartnerId, false, lines), ct).ConfigureAwait(false);

        // Lotul și seria sunt ale mișcării scrise, nu căutate după cod și termen: la articolul urmărit numai pe lot, Stocurile nu țin termenul scris pe NIR.
        await store.SetMovementsAsync(context.CompanyId,
            [.. posted.Movements.Select(m => new ReceiptMovementRow(m.SourceLineId, m.MovementId, m.LotId, m.SerialId, m.CostAmount))], ct).ConfigureAwait(false);
        return [.. posted.Movements.Select(m => m.MovementId)];
    }

    /// <summary>
    /// Recepția peste sursă (A7 3.5, `RECEIVE`): după activarea legăturilor, ce depășește cantitatea sursei (comandă sau aviz) e o excepție aprobată de cine validează,
    /// în toleranța tranzacției sau peste ea, cu motivul liniei. Plusul se atribuie liniilor NIR-ului în ordine, cel mult cantitatea fiecăreia.
    /// </summary>
    private async Task RecordOverReceiptsAsync(GoodsReceiptDetail detail, IReadOnlyList<ReceiptSourceRow> sources, CancellationToken ct)
    {
        if (sources.Count == 0)
        {
            return;
        }

        var h = detail.Header;
        SourceLineKey Key(ReceiptSourceRow s) => new(PurchaseDocumentTypes.Module, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, PurchaseConsumptionGroups.Receive);
        var over = (await links.GetAvailableAsync([.. sources.Select(Key).Distinct()], ct).ConfigureAwait(false))
            .Where(a => a.Consumed > a.Total).ToDictionary(a => a.Line, a => (a.Total, a.Consumed, Left: a.Consumed - a.Total));
        var lines = detail.Lines.ToDictionary(l => l.Id);
        foreach (var source in sources)
        {
            var key = Key(source);
            if (!over.TryGetValue(key, out var o) || o.Left <= 0m || !lines.TryGetValue(source.DestLineId, out var line))
            {
                continue;
            }

            var qty = Math.Min(o.Left, line.AcceptedQtyBase);
            if (qty <= 0m)
            {
                continue;
            }

            over[key] = o with { Left = o.Left - qty };
            var details = System.Text.Json.JsonSerializer.Serialize(new { source.SourceDocumentType, source.SourceDocumentId, source.SourceLineId, SourceQty = o.Total,
                ReceivedQty = o.Consumed, OverQty = qty, line.VariantCode });
            await exceptions.WriteAsync(new PurchaseExceptionDto(context.CompanyId, PurchaseExceptionCodes.ReceiptOverTolerance, PurchaseDocumentTypes.GoodsReceipt, h.Id,
                line.Id, h.PartnerId, null, details, h.CreatedBy, context.UserId,
                string.IsNullOrWhiteSpace(line.OverToleranceReason) ? "Recepție peste comandă, în toleranța tranzacției" : line.OverToleranceReason.Trim()), ct)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Inchiderea restului liniilor sursa dupa activarea legaturilor (A4 4.6 pasul 4): explicit, pe liniile marcate (cere Purch.Order.Manage), sau automat sub
    /// UnderDeliveryAutoClosePct pe liniile de comanda. Intoarce cantitatile inchise pe comanda, pentru evenimentul de inchidere.
    /// </summary>
    private async Task<IReadOnlyDictionary<long, List<OrderClosedLine>>> CloseRemaindersAsync(GoodsReceiptDetail detail, IReadOnlyList<ReceiptSourceRow> sources, CancellationToken ct)
    {
        var closed = new Dictionary<long, List<OrderClosedLine>>();
        if (sources.Count == 0)
        {
            return closed;
        }

        var settings = await settingsProvider.GetAsync(context.CompanyId, ct).ConfigureAwait(false);
        var lines = detail.Lines.ToDictionary(l => l.Id);
        var keys = sources.Select(s => new SourceLineKey(PurchaseDocumentTypes.Module, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId, PurchaseConsumptionGroups.Receive))
            .Distinct().ToList();
        var available = (await links.GetAvailableAsync(keys, ct).ConfigureAwait(false)).ToDictionary(a => (a.Line.DocumentType, a.Line.LineId!.Value));
        foreach (var s in sources)
        {
            var a = available[(s.SourceDocumentType, s.SourceLineId)];
            if (a.Available <= 0m)
            {
                continue;
            }

            var line = lines[s.DestLineId];
            var isOrder = s.SourceDocumentType == PurchaseDocumentTypes.PurchaseOrder;
            var explicitClose = line.CloseSourceRemainder;
            var auto = isOrder && GoodsReceiptRules.ShouldAutoClose(a.Available, a.Total, settings.UnderDeliveryAutoClosePct);
            if (!explicitClose && !auto)
            {
                continue;
            }

            if (explicitClose && isOrder && !context.HasPermission(PurchasingPermissions.OrderManage))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "PURCH_ORDER_CLOSE_NOT_ALLOWED", "Închiderea restului liniei de comandă la recepție cere dreptul Purch.Order.Manage.");
            }

            await links.CloseLineAsync(a.Line, a.Available, explicitClose ? "Rest închis la recepție" : "Rest închis automat sub pragul de livrare incompletă", ct).ConfigureAwait(false);
            if (isOrder)
            {
                if (!closed.TryGetValue(s.SourceDocumentId, out var list))
                {
                    closed[s.SourceDocumentId] = list = [];
                }

                list.Add(new OrderClosedLine(line.ItemVariantId, a.Available));
            }
        }

        return closed;
    }
}
