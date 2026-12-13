using Erp.Core.Contracts;
using Erp.Inventory.Application.Movements;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;

namespace Erp.Inventory.Application.Documents;

/// <summary>
/// Intrarea din recuperari NIR-REC (02.15 M5 3.3, pasul M5.2): documentul RC salvat si validat ca orice intrare de stoc (seria Inventory.RecoveredMaterial,
/// registrul cu miscarea RECOVERY_IN la pretul de valorificare, MiscareStocValidata cu nota „3xx = 7588”), in tranzactia casarii. Stornarea refuza daca
/// gestiunea nu mai are cantitatea intrata (materialele au fost vandute sau consumate).
/// </summary>
public sealed class RecoveredMaterialIntakePort(IStockDocumentStore store, StockLedger ledger, INumberSeriesService numbers, ICurrentContext context)
    : IRecoveredMaterialIntakePort
{
    public async Task<RecoveredMaterialIntake> CreateAsync(RecoveredMaterialIntakeRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ledger.IsEnabled)
        {
            throw new ErpException(ErpErrorKind.Validation, "INV_MODULE_INACTIVE", "Modulul Stocuri nu este activ; materialele recuperate nu pot intra în stoc.");
        }

        var kind = StockDocumentTypes.Find(StockDocumentTypes.RecoveredMaterial)!;
        var lines = request.Lines.Select((l, i) => new StockDocumentLineRecord(i + 1, l.ItemVariantId, null, l.QtyBase, 1m, l.UnitPrice, null, null, null,
            null, null, null)).ToList();
        var saved = await store.SaveAsync(new StockDocumentRecord(null, request.CompanyId, kind.Code, request.DocumentDate, request.DocumentDate, null, null,
            null, request.WarehouseId, null, null, request.CostCenterId, null, null, $"Recuperări din casarea {request.SourceNumber}", lines, null), context.UserId, ct)
            .ConfigureAwait(false);
        if (!await ledger.IsMovementDateAllowedAsync(request.CompanyId, request.DocumentDate, ct).ConfigureAwait(false))
        {
            // Decizia D2: data casarii e in afara limitei de antedatare a utilizatorului; ciorna RC asteapta validarea gestionarului (cu dreptul
            // Inv.Movement.Backdate), la aceeasi data. Separarea atributiilor: casarea nu ocoleste limita Stocurilor.
            return new RecoveredMaterialIntake(saved.Id, null);
        }

        var document = await store.GetAsync(request.CompanyId, saved.Id, ct).ConfigureAwait(false)
            ?? throw ErpException.NotFound("INV_DOCUMENT_NOT_FOUND", "Documentul de stoc nu există în firma curentă.");
        await store.BeginValidationAsync(request.CompanyId, saved.Id, saved.RowVersion, ct).ConfigureAwait(false);
        await EnsureSeriesAsync(request.CompanyId, request.DocumentDate, ct).ConfigureAwait(false);
        var number = await numbers.NextAsync(request.CompanyId, kind.NumberSeriesType, request.DocumentDate, ct).ConfigureAwait(false);
        var movements = document.Lines.Select(l => new StockMovementRequest(l.Id, 1, kind.MovementTypeCode, null, request.WarehouseId, l.ItemVariantId,
            Quantity.ParseOptional(l.QtyBase) ?? 0, Quantity.ParseOptional(l.UnitCost), null, null, null, null, request.CostCenterId, null, null)).ToList();
        await ledger.PostWithOutcomeAsync(new StockPostingRequest(request.CompanyId, "inv", kind.Code, saved.Id, number.Formatted, request.DocumentDate,
            request.DocumentDate, null, false, movements), null, ct).ConfigureAwait(false);
        await store.MarkValidatedAsync(request.CompanyId, saved.Id, number.Formatted, context.UserId, ct).ConfigureAwait(false);
        return new RecoveredMaterialIntake(saved.Id, number.Formatted);
    }

    public async Task ReverseAsync(int companyId, int stockDocumentId, DateOnly reversalDate, CancellationToken ct)
    {
        var document = await store.GetAsync(companyId, stockDocumentId, ct).ConfigureAwait(false);
        if (document is null || document.DocumentType != StockDocumentTypes.RecoveredMaterial)
        {
            throw ErpException.NotFound("INV_DOCUMENT_NOT_FOUND", "Intrarea din recuperări nu există în firma curentă.");
        }

        if (document.Status == 1)
        {
            // Ciorna in asteptare (decizia D2) se anuleaza odata cu casarea.
            await store.CancelAsync(companyId, stockDocumentId, document.RowVersion, context.UserId, ct).ConfigureAwait(false);
            return;
        }

        if (document.Status != 2)
        {
            return;
        }

        var warehouse = document.ToWarehouseId ?? 0;
        var needed = document.Lines.GroupBy(l => l.ItemVariantId).ToDictionary(g => g.Key, g => g.Sum(l => Quantity.ParseOptional(l.QtyBase) ?? 0));
        var stock = await ledger.GetAvailabilityAsync(companyId, null, warehouse, [.. needed.Keys], reversalDate, ct).ConfigureAwait(false);
        if (needed.Any(n => stock.Where(s => s.ItemVariantId == n.Key && s.WarehouseId == warehouse).Sum(s => s.OnHand) < n.Value))
        {
            throw ErpException.Conflict("INV_RECOVERY_ALREADY_ISSUED",
                $"Materialele recuperate prin {document.Number} au ieșit, total sau parțial, din gestiune; stornarea casării cere întâi stornarea ieșirii lor.");
        }

        var kind = StockDocumentTypes.Find(StockDocumentTypes.RecoveredMaterial)!;
        await EnsureSeriesAsync(companyId, reversalDate, ct).ConfigureAwait(false);
        var reversalId = await store.CreateReversalAsync(companyId, stockDocumentId, reversalDate, document.RowVersion, context.UserId, ct).ConfigureAwait(false);
        var number = await numbers.NextAsync(companyId, kind.NumberSeriesType, reversalDate, ct).ConfigureAwait(false);
        await ledger.ReverseWithOutcomeAsync(new StockReversalRequest(companyId, "inv", stockDocumentId, null, reversalDate, kind.Code, reversalId,
            number.Formatted), ct).ConfigureAwait(false);
        await store.MarkReversedAsync(companyId, stockDocumentId, reversalId, number.Formatted, context.UserId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Seria NIR-REC se creeaza la prima folosire (tipul nu e fiscal), ca o casare sa nu fie oprita de o serie neconfigurata; o serie definita de firma in
    /// Configurare › Serii are prioritate.
    /// </summary>
    private Task<bool> EnsureSeriesAsync(int companyId, DateOnly date, CancellationToken ct) => EnsureSeriesAsync(numbers, companyId, date, context.UserId, ct);

    /// <summary>Seria NIR-REC, si la validarea ciornei in asteptare din Stocuri (decizia D2).</summary>
    internal static Task<bool> EnsureSeriesAsync(INumberSeriesService numbers, int companyId, DateOnly date, int userId, CancellationToken ct) =>
        numbers.EnsureDefaultAsync(companyId, StockDocumentTypes.Find(StockDocumentTypes.RecoveredMaterial)!.NumberSeriesType, (short)date.Year, "NIRREC", 6,
            userId, ct);
}
