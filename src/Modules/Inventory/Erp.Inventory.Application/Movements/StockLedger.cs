using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;

namespace Erp.Inventory.Application.Movements;

/// <summary>Rezultatul unei inregistrari: miscarile si daca apelul a fost o reluare (sursa deja inregistrata, S2 regula 6).</summary>
public sealed record StockPostingOutcome(IReadOnlyList<PostedStockMovement> Movements, bool Replayed);

public sealed record PostedStockMovement(long MovementId, long SourceLineId, byte SourceRole, int WarehouseId, int? DepotId, int ItemVariantId, decimal QtyBase,
    decimal UnitCost, decimal CostAmount, bool IsForcedNegative, string MovementTypeCode, string? ReasonCode)
{
    /// <summary>Gestiunile la pret cu amanuntul (S3 3.7): valoarea cu amanuntul (cu TVA), TVA-ul inclus si metoda de descarcare.</summary>
    public decimal? RetailAmount { get; init; }

    public decimal? RetailVatAmount { get; init; }

    public byte? RetailDischargeMethod { get; init; }

    public int? CostCenterId { get; init; }

    /// <summary>Lotul miscarii (S4): Id-ul, codul, CKU-ul si termenul.</summary>
    public int? LotId { get; init; }

    public string? LotCode { get; init; }

    public string? CkuCode { get; init; }

    public Guid? CkuUid { get; init; }

    public DateOnly? ExpiryDate { get; init; }

    /// <summary>Seria miscarii (S4 3.4) si garantia ei, la vanzare.</summary>
    public int? SerialId { get; init; }

    public string? SerialNo { get; init; }

    public DateOnly? WarrantyUntil { get; init; }
}

/// <summary>
/// Loturile unui apel (inv.usp_Lot_ResolveForMovements): reluarea cu miscarile existente, felul fiecarui rand (0 fara lot, 1 intrare, 2 iesire
/// de alocat, 3 pereche sau stornare) cu lotul rezolvat, loturile cheilor cu iesiri, lotul tehnic pe varianta si regula de alegere.
/// </summary>
public sealed record LotResolution(bool Replayed, IReadOnlyList<(int Row, int? LotId, decimal Qty)> Existing,
    IReadOnlyDictionary<int, (byte Kind, int? LotId, int MinRemainingDays)> Rows, IReadOnlyList<Domain.Lots.LotCandidate> Candidates, IReadOnlyDictionary<int, int> TechnicalLots,
    byte PickRule);

/// <summary>Setarile de data ale firmei (S1 3.3), citite la fiecare inregistrare.</summary>
public sealed record BackdatingSettings(short BackdatingDays, bool BackdatingWithRight);

/// <summary>Accesul la date pentru registru (inv.usp_StockMovement_Post, _Reverse, inv.usp_Stock_Availability).</summary>
public interface IStockMovementStore
{
    Task<BackdatingSettings> GetBackdatingAsync(int companyId, CancellationToken ct);

    Task<IReadOnlyList<(string Code, string? Mask, byte CheckKind)>> SerialIdentifierTypesAsync(CancellationToken ct);

    /// <summary>Seriile liniilor (inv.usp_Serial_ResolveForMovements): seria si lotul ei, pe randurile urmarite pe serie.</summary>
    Task<IReadOnlyDictionary<int, (int SerialId, int? LotId)>> ResolveSerialsAsync(StockPostingRequest request, IReadOnlyList<CostedPostingLine> lines, int userId,
        CancellationToken ct);

    Task<LotResolution> ResolveLotsAsync(StockPostingRequest request, IReadOnlyList<CostedPostingLine> lines, bool allowExpiredReceipt, int userId, CancellationToken ct);

    Task<CostLoad> LoadCostAsync(int companyId, IReadOnlyCollection<CostKey> keys, IReadOnlyCollection<long> reversalOf, CancellationToken ct);

    Task<StockPostingOutcome> PostAsync(StockPostingRequest request, CostedPosting costed, int? employeeId, int userId, CancellationToken ct);

    /// <summary>Miscarile de stornat ale unui document sursa (inv.usp_StockMovement_ForReversal), ca cereri cu semn opus.</summary>
    Task<IReadOnlyList<(long MovementId, StockMovementRequest Request)>> ForReversalAsync(StockReversalRequest request, CancellationToken ct);

    Task<IReadOnlyList<StockAvailabilityDto>> GetAvailabilityAsync(int companyId, int? depotId, int? warehouseId, IReadOnlyCollection<int> itemVariantIds,
        DateOnly onDate, CancellationToken ct);
}

/// <summary>
/// Portul de stoc implementat de Stocuri (02.05, S2 4.1 si 6): data miscarii (BackdatingDays, dreptul Inv.Movement.Backdate, 54103), luna
/// deschisa (Nucleu, IPeriodLock), inregistrarea in tranzactia apelantului si evenimentele MiscareStocValidata si StocNegativFortat in
/// outbox, oricare ar fi sursa. Faptele din afara ERP (POS) nu trec prin verificarea datei. Rezervarile (S5) se tin in aceeasi tranzactie: consumul
/// la livrare, refuzul iesirii din marfa rezervata pentru alta linie, Neacoperita dupa faptele POS. Fara modulul Stocuri licentiat nu scrie nimic.
/// </summary>
public sealed class StockLedger(IStockMovementStore store, ILicenseInfo license, IPeriodLock periods, ICurrentContext context, IOutbox outbox,
    TimeProvider time, CostRecalculator recalculator, Costing.LandedCostService landedCosts, Lots.LotService lots, Lots.ILotStore lotStore,
    Lots.ISerialStore serialStore, Reservations.ReservationService reservations, Reservations.ProjectedAvailabilityService projected, IItemVariantService variants,
    IPrecisionService precision) : IStockLedger
{
    public bool IsEnabled => license.IsModuleActive(InventoryModule.Code);

    /// <summary>Data miscarii e permisa utilizatorului curent (BackdatingDays si dreptul Inv.Movement.Backdate), fara verificarea lunii (decizia D2).</summary>
    public async Task<bool> IsMovementDateAllowedAsync(int companyId, DateOnly movementDate, CancellationToken ct)
    {
        var settings = await store.GetBackdatingAsync(companyId, ct).ConfigureAwait(false);
        return MovementRules.IsDateAllowed(BusinessDay.Today(time), movementDate, settings.BackdatingDays,
            context.HasPermission(InventoryPermissions.MovementBackdate), settings.BackdatingWithRight);
    }

    public async Task<StockPostingResult> PostAsync(StockPostingRequest request, CancellationToken ct) =>
        Result(await PostWithOutcomeAsync(request, null, ct).ConfigureAwait(false));

    /// <summary>Inregistrarea cu angajatul documentului (bon de consum) si cu rezultatul complet, pentru documentele Stocurilor.</summary>
    /// <param name="constructionLines">Liniile bonului de consum pe investitia in curs (02.15 M2.5b), cu proiectul: contate pe 231.INV, nu pe cheltuiala.</param>
    public async Task<StockPostingOutcome> PostWithOutcomeAsync(StockPostingRequest request, int? employeeId, CancellationToken ct,
        IReadOnlyDictionary<long, int>? constructionLines = null)
    {
        if (!IsEnabled || request.Lines.Count == 0)
        {
            return new StockPostingOutcome([], false);
        }

        if (!request.IsExternalFact)
        {
            await EnsureDateAsync(request.CompanyId, request.MovementDate, request.AccountingDate, ct).ConfigureAwait(false);
        }

        var lines = request.Lines.Select((l, i) => new CostedPostingLine(i + 1, l, null, l.SourceRole == 2
            ? request.Lines.Select((x, j) => (x, j)).Where(p => p.x.SourceLineId == l.SourceLineId && p.x.SourceRole == 1).Select(p => (int?)(p.j + 1)).FirstOrDefault()
            : null)).ToList();
        var outcome = await PostCostedAsync(request, lines, employeeId, ct).ConfigureAwait(false);
        if (!outcome.Replayed)
        {
            // Prima miscare a unei variante o blocheaza (Nucleu 3.3.1): modelul articolului, axele familiei, SKU-ul si UM nu se mai schimba.
            foreach (var variantId in request.Lines.Select(l => l.ItemVariantId).Distinct())
            {
                await variants.MarkUsedAsync(variantId, ct).ConfigureAwait(false);
            }

            await PublishAsync(request.CompanyId, request.SourceModule, request.SourceDocumentType, request.SourceDocumentId, request.SourceDocumentNumber,
                request.MovementDate, request.AccountingDate, false, outcome, ct, request.PartnerId, constructionLines).ConfigureAwait(false);
        }

        return outcome;
    }

    public async Task<StockPostingResult> ReverseAsync(StockReversalRequest request, CancellationToken ct) =>
        Result(await ReverseWithOutcomeAsync(request, ct).ConfigureAwait(false));

    /// <param name="constructionLines">Liniile originale pe investitia in curs (02.15 M2.5b): stornarea lor iese tot din 231.INV.</param>
    public async Task<StockPostingOutcome> ReverseWithOutcomeAsync(StockReversalRequest request, CancellationToken ct,
        IReadOnlyDictionary<long, int>? constructionLines = null)
    {
        if (!IsEnabled)
        {
            return new StockPostingOutcome([], false);
        }

        await EnsureDateAsync(request.CompanyId, request.MovementDate, request.MovementDate, ct).ConfigureAwait(false);
        var originals = await store.ForReversalAsync(request, ct).ConfigureAwait(false);
        var posting = new StockPostingRequest(request.CompanyId, request.SourceModule, request.ReversalDocumentType, request.ReversalDocumentId,
            request.ReversalDocumentNumber, request.MovementDate, request.MovementDate, null, false, originals.Select(o => o.Request).ToList());
        var lines = originals.Select((o, i) => new CostedPostingLine(i + 1, o.Request, o.MovementId, null)).ToList();
        var outcome = await PostCostedAsync(posting, lines, null, ct).ConfigureAwait(false);
        if (!outcome.Replayed)
        {
            await PublishAsync(request.CompanyId, request.SourceModule, request.ReversalDocumentType, request.ReversalDocumentId,
                request.ReversalDocumentNumber, request.MovementDate, request.MovementDate, true, outcome, ct, constructionLines: constructionLines).ConfigureAwait(false);
        }

        return outcome;
    }

    public Task<IReadOnlyList<StockAvailabilityDto>> GetAvailabilityAsync(int companyId, int? depotId, int? warehouseId,
        IReadOnlyCollection<int> itemVariantIds, DateOnly onDate, CancellationToken ct) =>
        IsEnabled ? store.GetAvailabilityAsync(companyId, depotId, warehouseId, itemVariantIds, onDate, ct)
            : Task.FromResult<IReadOnlyList<StockAvailabilityDto>>([]);

    /// <summary>
    /// Costul adaugat din Achizitii (S3 3.3, 4.2): documentul CA cu tintele date prin liniile sursa (pe module), repartizat dupa baza ceruta; validat
    /// imediat daca apelantul o cere, altfel ramane in ciorna pentru contabilul de stocuri.
    /// </summary>
    public async Task<int> AdjustInboundCostAsync(InboundCostAdjustmentRequest request, CancellationToken ct)
    {
        if (!IsEnabled || request.Targets.Count == 0)
        {
            return 0;
        }

        // La repartizarea manuala cu toate sumele date, o intrare vizata de mai multe linii ale documentului (doua linii de factura din aceeasi linie de receptie) se
        // corecteaza o data, cu suma lor, iar cele fara suma ies. In rest cererea merge neschimbata la documentul CA, care isi face verificarile.
        var manual = request.Basis == AllocationBasis.Manual && request.Targets.All(t => t.ManualAmountRon is not null);
        IReadOnlyList<InboundCostTarget> targets = !manual
            ? request.Targets
            : [.. request.Targets.GroupBy(t => (t.SourceModule, t.SourceLineId))
                .Select(g => new InboundCostTarget(g.Key.SourceModule, g.Key.SourceLineId, g.Sum(t => t.ManualAmountRon))).Where(t => t.ManualAmountRon != 0m)];
        if (targets.Count == 0)
        {
            return 0;
        }

        // Un document CA nu poate avea suma 0 (CK_LandedCost_Amount): corectiile care se compenseaza intre ele fac doua, cele cu plus si cele cu minus.
        if (manual && request.AmountRon == 0m && targets.Sum(t => t.ManualAmountRon ?? 0m) == 0m)
        {
            var first = 0;
            foreach (var side in targets.GroupBy(t => t.ManualAmountRon > 0m).OrderByDescending(g => g.Key))
            {
                var id = await AdjustInboundCostAsync(request with { Targets = [.. side], AmountRon = side.Sum(t => t.ManualAmountRon ?? 0m) }, ct).ConfigureAwait(false);
                first = first == 0 ? id : first;
            }

            return first;
        }

        var modules = targets.Select(t => t.SourceModule).Distinct().ToList();
        if (modules.Count != 1)
        {
            throw new ErpException(ErpErrorKind.Validation, "INV_LANDED_COST_TARGET_INVALID", "Liniile vizate de costul adăugat trebuie să fie din același modul.");
        }

        var saved = await landedCosts.SaveAsync(request.CompanyId, new Costing.LandedCostDraft(null, request.AccountingDate, request.AccountingDate,
            (byte)request.Kind, request.SupplierInvoiceId, null, request.AmountRon, (byte)request.Basis, null, modules[0],
            targets.Select(t => (t.SourceLineId, t.ManualAmountRon)).ToList(), null), ct).ConfigureAwait(false);
        if (request.ValidateImmediately)
        {
            await landedCosts.ValidateAsync(request.CompanyId, saved.Id, null, ct).ConfigureAwait(false);
        }

        return saved.Id;
    }

    public async Task ReverseInboundCostAsync(InboundCostReversalRequest request, CancellationToken ct)
    {
        if (!IsEnabled)
        {
            return;
        }

        // Pe miscari, nu pe liniile sursa: corectia se intoarce exact unde s-a facut. Suma fiecarui document e a semnului lui, deci nu e niciodata 0.
        var allocated = await landedCosts.AllocatedOfInvoiceAsync(request.CompanyId, (byte)request.Kind, request.SupplierInvoiceId, ct).ConfigureAwait(false);
        foreach (var side in allocated.Where(a => a.Amount != 0m).GroupBy(a => a.Amount > 0m).OrderByDescending(g => g.Key))
        {
            var targets = side.Select(a => (a.MovementId, (decimal?)-a.Amount)).ToList();
            var saved = await landedCosts.SaveAsync(request.CompanyId, new Costing.LandedCostDraft(null, request.AccountingDate, request.AccountingDate, (byte)request.Kind,
                request.ReversalInvoiceId, null, -side.Sum(a => a.Amount), (byte)AllocationBasis.Manual, null, null, targets, null), ct).ConfigureAwait(false);
            await landedCosts.ValidateAsync(request.CompanyId, saved.Id, null, ct).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyDictionary<long, decimal>> InboundCostsAsync(int companyId, string sourceModule, IReadOnlyCollection<long> sourceLineIds, CancellationToken ct) =>
        IsEnabled && sourceLineIds.Count > 0 ? await landedCosts.InboundCostsAsync(companyId, sourceModule, sourceLineIds, ct).ConfigureAwait(false)
            : new Dictionary<long, decimal>();

    /// <summary>Rezervarea unei linii (S5 3.2, 6); fara Stocuri licentiat nu rezerva nimic.</summary>
    public Task<ReservationResult> ReserveAsync(ReservationRequest request, CancellationToken ct) =>
        IsEnabled ? reservations.ReserveAsync(request, null, ct) : Task.FromResult(new ReservationResult(0, 0, 0, ReservationStatus.Active));

    public async Task ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, CancellationToken ct)
    {
        if (IsEnabled)
        {
            await reservations.ReleaseAsync(companyId, sourceModule, sourceLineId, reason, null, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Disponibilul proiectat pe zile (S5 3.4, 6); fara Stocuri licentiat, nimic.</summary>
    public async Task<IReadOnlyList<ProjectedAvailabilityDto>> GetProjectedAvailabilityAsync(int companyId, int? depotId, int warehouseId, int itemVariantId,
        DateOnly from, int days, CancellationToken ct) =>
        IsEnabled ? (await projected.CalculateAsync(companyId, warehouseId, depotId, itemVariantId, from, days, ct).ConfigureAwait(false)).Days : [];

    public Task<IReadOnlyList<LotAllocationDto>> ProposeLotsAsync(LotProposalRequest request, CancellationToken ct) =>
        IsEnabled ? lots.ProposeAsync(request, ct) : Task.FromResult<IReadOnlyList<LotAllocationDto>>([]);

    public async Task<LotInfoDto?> FindLotAsync(int companyId, int itemVariantId, string lotCode, DateOnly? expiryDate, CancellationToken ct) =>
        Info(await lotStore.GetAsync(companyId, new Lots.LotLookup(ItemVariantId: itemVariantId, LotCode: lotCode, ExpiryDate: expiryDate), ct).ConfigureAwait(false));

    public async Task<LotInfoDto?> FindCkuAsync(int companyId, string ckuCodeOrUid, CancellationToken ct) =>
        Info(await lotStore.GetAsync(companyId, Guid.TryParse(ckuCodeOrUid, out var uid) ? new Lots.LotLookup(CkuUid: uid) : new Lots.LotLookup(CkuCode: ckuCodeOrUid),
            ct).ConfigureAwait(false));

    public async Task<SerialInfoDto?> FindSerialAsync(int itemVariantId, string serialNo, CancellationToken ct) =>
        (await serialStore.FindAsync(null, itemVariantId, serialNo, null, true, ct).ConfigureAwait(false)).FirstOrDefault(s => s.SerialNo == serialNo);

    public Task<IReadOnlyList<SerialInfoDto>> FindSerialByIdentifierAsync(string value, string? identifierTypeCode, CancellationToken ct) =>
        serialStore.FindAsync(null, null, value.Trim(), identifierTypeCode, true, ct);

    private static LotInfoDto? Info(Lots.LotDto? lot) =>
        lot is null ? null : new LotInfoDto(lot.LotId, lot.CkuUid, lot.CkuCode, lot.LotCode, lot.SupplierLotCode, lot.ExpiryDate, lot.Status);

    /// <summary>Starea de cost a cheilor (blocate), costul calculat de motor (S3), apoi scrierea intr-un singur apel SQL.</summary>
    private async Task<StockPostingOutcome> PostCostedAsync(StockPostingRequest request, IReadOnlyList<CostedPostingLine> lines, int? employeeId, CancellationToken ct)
    {
        lines = await ResolveSerialsAsync(request, lines, ct).ConfigureAwait(false);
        lines = await ResolveLotsAsync(request, lines, ct).ConfigureAwait(false);
        var keys = lines.Select(l => new CostKey(l.Request.WarehouseId, l.Request.DepotId, l.Request.ItemVariantId, l.Request.LotId)).Distinct().ToList();
        var load = await store.LoadCostAsync(request.CompanyId, keys, lines.Select(l => l.ReversalOfId).OfType<long>().ToList(), ct).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(request.CompanyId, null, null, ct).ConfigureAwait(false);
        CostedPosting costed;
        try
        {
            costed = CostCalculator.Calculate(lines, request.MovementDate, load, amounts);
        }
        catch (Domain.Costing.CostLayerConsumedException e)
        {
            throw ErpException.Conflict("INV_COST_REVERSAL_LAYER_CONSUMED", e.Message);
        }

        var outcome = await store.PostAsync(request, costed, employeeId, context.UserId, ct).ConfigureAwait(false);
        if (!outcome.Replayed)
        {
            // Rezervarile (S5 3.2, 3.6): consumul liniilor livrate, refuzul iesirii din marfa rezervata (54552), Neacoperita la POS.
            await reservations.AfterPostingAsync(request, lines.Select(l => new Reservations.ReservationMove(l.Request.WarehouseId, l.Request.DepotId,
                l.Request.ItemVariantId, l.Request.LotId, l.Request.SerialId, l.Request.QtyBase, l.ReversalOfId is not null,
                l.Request.ConsumesReservationOfSourceLineId)).ToList(), ct).ConfigureAwait(false);
        }
        if (!outcome.Replayed && costed.Adjustments.Count > 0)
        {
            // Regularizarea iesirilor pe minus (S3 3.4) schimba valoarea stocului: 371 fata de costul vanzarilor, pe iesirea regularizata.
            var regularized = costed.Adjustments.Select(a => new CostAdjustmentEventLine(a.Key.WarehouseId, a.Key.ItemVariantId,
                a.MovementId ?? (a.Row is { } row ? outcome.Movements[row - 1].MovementId : null), a.Amount, "Stock")).ToList();
            await outbox.EnqueueAsync(new CostStocAjustat(CostCalculator.NegativeRegularization, request.SourceModule, request.SourceDocumentType,
                request.SourceDocumentId, request.AccountingDate, regularized)
            {
                CompanyId = request.CompanyId,
                Accounting = Costing.StockAccounting.Adjustment(CostCalculator.NegativeRegularization, request.SourceDocumentType, request.SourceDocumentId,
                    request.AccountingDate, regularized),
            }, ct).ConfigureAwait(false);
        }

        if (!outcome.Replayed)
        {
            // Miscarea cu data anterioara altor miscari ale cheii reface costul ieșirilor ulterioare (S3 3.5).
            await recalculator.AfterPostingAsync(request.CompanyId, keys, request.MovementDate, ct).ConfigureAwait(false);
        }

        return outcome;
    }

    /// <summary>
    /// Seriile (02.05, S4 3.4): formatul identificatorilor (masca, Luhn, VIN) se verifica aici, apoi SQL creeaza sau verifica seria si
    /// identificatorii; linia primeste seria si, la urmarirea pe serie si lot, lotul seriei; perechea unui transfer primeste seria iesirii.
    /// </summary>
    private async Task<IReadOnlyList<CostedPostingLine>> ResolveSerialsAsync(StockPostingRequest request, IReadOnlyList<CostedPostingLine> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return lines;
        }

        if (lines.Any(l => l.Request.SerialIdentifiers is { Count: > 0 }))
        {
            var types = (await store.SerialIdentifierTypesAsync(ct).ConfigureAwait(false)).ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);
            foreach (var value in lines.SelectMany(l => l.Request.SerialIdentifiers ?? []))
            {
                if (types.TryGetValue(value.TypeCode, out var type) && !Domain.Lots.SerialIdentifierRules.IsValid(value.Value, type.Mask, type.CheckKind))
                {
                    throw new ErpException(ErpErrorKind.Validation, Domain.Lots.SerialIdentifierRules.Invalid,
                        $"Identificatorul {value.TypeCode} „{value.Value}” nu are formatul cerut.");
                }
            }
        }

        var serials = await store.ResolveSerialsAsync(request, lines, context.UserId, ct).ConfigureAwait(false);
        var result = lines.Select(l => serials.TryGetValue(l.Row, out var s)
            ? l with { Request = l.Request with { SerialId = s.SerialId, LotId = l.Request.LotId ?? (l.Request.QtyBase < 0 ? s.LotId : null) } }
            : l).ToList();
        return result.Select(l => l.CounterRow is { } counter && result[counter - 1].Request.SerialId is { } serial
            ? l with { Request = l.Request with { SerialId = serial } }
            : l).ToList();
    }

    /// <summary>
    /// Loturile (02.05, S4 3.2, 3.5): intrarile primesc lotul gasit sau creat de SQL; iesirile fara lot se impart pe loturi prin FEFO
    /// (LotAllocator), cele cu lot se verifica; perechea unui transfer primeste aceleasi loturi ca iesirea ei; la reluare, aceleasi miscari.
    /// </summary>
    private async Task<IReadOnlyList<CostedPostingLine>> ResolveLotsAsync(StockPostingRequest request, IReadOnlyList<CostedPostingLine> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return lines;
        }

        var resolution = await store.ResolveLotsAsync(request, lines, context.HasPermission(InventoryPermissions.LotReceiveExpired), context.UserId, ct)
            .ConfigureAwait(false);
        var parts = new Dictionary<int, List<(int? LotId, decimal Qty)>>();
        if (resolution.Replayed)
        {
            foreach (var e in resolution.Existing)
            {
                (parts.TryGetValue(e.Row, out var list) ? list : parts[e.Row] = []).Add((e.LotId, e.Qty));
            }
        }
        else
        {
            var demands = lines.Where(l => resolution.Rows[l.Row].Kind == 2)
                .Select(l => new Domain.Lots.LotDemand(l.Row, l.Request.WarehouseId, l.Request.DepotId, l.Request.ItemVariantId, -l.Request.QtyBase,
                    resolution.Rows[l.Row].LotId ?? l.Request.LotId, l.Request.MovementTypeCode, resolution.Rows[l.Row].MinRemainingDays,
                    l.Request.LotOverrideReason))
                .ToList();
            IReadOnlyList<Domain.Lots.LotAllocation> allocations;
            try
            {
                allocations = Domain.Lots.LotAllocator.Allocate(demands, resolution.Candidates, resolution.TechnicalLots, request.MovementDate,
                    resolution.PickRule, request.IsExternalFact, new Domain.Lots.LotRights(context.HasPermission(InventoryPermissions.LotSellAfterBestBefore),
                        context.HasPermission(InventoryPermissions.LotOverrideShelfLife)));
            }
            catch (Domain.Lots.LotAllocationException e)
            {
                throw new ErpException(ErpErrorKind.Conflict, e.Code, e.Message);
            }

            foreach (var line in lines.Where(l => l.CounterRow is null))
            {
                var (kind, lotId, _) = resolution.Rows[line.Row];
                parts[line.Row] = kind == 2
                    ? allocations.Where(a => a.Row == line.Row).Select(a => ((int?)a.LotId, -a.Qty)).ToList()
                    : [(kind == 0 ? null : lotId ?? line.Request.LotId, line.Request.QtyBase)];
            }
        }

        // Randurile noi: fiecare linie pe loturile ei; perechea unui transfer urmeaza, parte cu parte, loturile iesirii.
        var result = new List<CostedPostingLine>();
        var newRows = new Dictionary<int, List<(int Row, int? LotId, decimal Qty)>>();
        foreach (var line in lines.Where(l => l.CounterRow is null))
        {
            newRows[line.Row] = [];
            var own = parts.GetValueOrDefault(line.Row) ?? [(line.Request.LotId, line.Request.QtyBase)];
            // Valoarea data de document (returul la furnizor) e a liniei intregi: fiecare lot ia partea lui.
            var amounts = line.Request.InboundAmount is { } given ? PrecisionRounding.Shares(given, [.. own.Select(p => p.Qty)]) : null;
            foreach (var ((lotId, qty), i) in own.Select((p, i) => (p, i)))
            {
                var row = result.Count + 1;
                result.Add(line with { Row = row, Request = line.Request with { LotId = lotId, QtyBase = qty, InboundAmount = amounts?[i], NewLotCode = null, CkuUid = null } });
                newRows[line.Row].Add((row, lotId, qty));
            }
        }

        foreach (var line in lines.Where(l => l.CounterRow is not null))
        {
            var counterParts = newRows.GetValueOrDefault(line.CounterRow!.Value) ?? [];
            if (counterParts.Count == 0 || (!resolution.Replayed && resolution.Rows[line.Row].Kind == 0))
            {
                result.Add(line with { Row = result.Count + 1, CounterRow = counterParts.FirstOrDefault().Row });
                continue;
            }

            foreach (var part in counterParts)
            {
                // Perechea pastreaza lotul iesirii (transferul), cu exceptia schimbarii lotului (SL), unde intrarea are lotul ei (S4 3.7).
                var lot = line.Request.MovementTypeCode != "LOT_CHANGE_IN" ? part.LotId
                    : resolution.Replayed && parts.TryGetValue(line.Row, out var own) ? own[0].LotId
                    : resolution.Rows.GetValueOrDefault(line.Row).LotId ?? line.Request.LotId;
                result.Add(line with { Row = result.Count + 1, CounterRow = part.Row, Request = line.Request with { LotId = lot, QtyBase = -part.Qty } });
            }
        }

        return result;
    }

    private async Task EnsureDateAsync(int companyId, DateOnly movementDate, DateOnly accountingDate, CancellationToken ct)
    {
        var settings = await store.GetBackdatingAsync(companyId, ct).ConfigureAwait(false);
        if (!MovementRules.IsDateAllowed(BusinessDay.Today(time), movementDate, settings.BackdatingDays,
                context.HasPermission(InventoryPermissions.MovementBackdate), settings.BackdatingWithRight))
        {
            throw new ErpException(ErpErrorKind.Forbidden, InventoryErrorCodes.BackdateNotAllowed,
                $"Mișcarea nu poate fi datată {movementDate:dd.MM.yyyy}: limita firmei e de {settings.BackdatingDays} zile în urmă, iar data din viitor nu e permisă.");
        }

        if (await periods.IsClosedAsync(companyId, accountingDate, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna datei {accountingDate:dd.MM.yyyy} este închisă.");
        }
    }

    private async Task PublishAsync(int companyId, string module, string documentType, long documentId, string? number, DateOnly movementDate,
        DateOnly accountingDate, bool reversal, StockPostingOutcome outcome, CancellationToken ct, int? partnerId = null,
        IReadOnlyDictionary<long, int>? constructionLines = null)
    {
        var lines = outcome.Movements.Select(m => new StockMovementEventLine(m.MovementId, m.WarehouseId, m.DepotId, m.ItemVariantId, m.QtyBase, m.UnitCost,
            m.CostAmount, m.MovementTypeCode, m.ReasonCode, m.IsForcedNegative)
        {
            RetailAmount = m.RetailAmount, RetailVatAmount = m.RetailVatAmount, RetailDischargeMethod = m.RetailDischargeMethod, CostCenterId = m.CostCenterId,
            LotId = m.LotId, LotCode = m.LotCode, CkuCode = m.CkuCode, CkuUid = m.CkuUid, ExpiryDate = m.ExpiryDate, SerialId = m.SerialId, SerialNo = m.SerialNo,
            ToConstruction = constructionLines?.ContainsKey(m.SourceLineId) == true,
            ProjectId = constructionLines is not null && constructionLines.TryGetValue(m.SourceLineId, out var project) ? project : null,
        }).ToList();
        await outbox.EnqueueAsync(new MiscareStocValidata(module, documentType, documentId, number, movementDate, accountingDate, reversal, lines)
        {
            CompanyId = companyId,
            Accounting = Costing.StockAccounting.Movements(module, documentType, documentId, number, movementDate, accountingDate, reversal, lines),
        }, ct).ConfigureAwait(false);
        // Seria vanduta (S4 5.1), pentru Service (garantia).
        foreach (var sold in outcome.Movements.Where(m => m.SerialId is not null && !reversal && m.MovementTypeCode is "ISSUE_SALE" or "POS_SALE"))
        {
            await outbox.EnqueueAsync(new SerieVanduta(sold.SerialId!.Value, sold.SerialNo ?? "", sold.ItemVariantId, partnerId, movementDate, sold.WarrantyUntil)
            {
                CompanyId = companyId,
            }, ct).ConfigureAwait(false);
        }

        foreach (var forced in outcome.Movements.Where(m => m.IsForcedNegative))
        {
            await outbox.EnqueueAsync(new StocNegativFortat(forced.WarehouseId, forced.ItemVariantId, forced.MovementId, module, documentId)
            {
                CompanyId = companyId,
            }, ct).ConfigureAwait(false);
        }
    }

    private static StockPostingResult Result(StockPostingOutcome outcome) =>
        new(outcome.Movements.Select(m => new PostedMovementDto(m.MovementId, m.SourceLineId, m.QtyBase, m.UnitCost, m.CostAmount, m.IsForcedNegative, m.LotId, m.SerialId))
            .ToList());
}
