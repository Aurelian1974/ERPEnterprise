using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Receipts;

// Recepția oarbă, diferențele, comisia și procesul-verbal (02.04, A4 3.4, 3.6, 4.3–4.5): modelele, accesul la date, serviciul care ține diferențele la zi și comenzile.

/// <summary>Un membru al comisiei de recepție a gestiunii (A4 3.4).</summary>
public sealed record ReceiptCommitteeMemberDto(int UserId, CommitteeRole Role);

/// <summary>Un membru al procesului-verbal: utilizator (președinte, membru) sau delegat extern cu nume, act și calitate (A4 3.4).</summary>
public sealed record ReceiptReportMemberDto(int? UserId, string? ExternalName, string? ExternalDocument, string? ExternalCapacity, CommitteeRole Role, bool Signed);

/// <summary>Procesul-verbal de constatare al unui NIR; numărul PVR vine la validarea NIR-ului. Constatările sunt diferențele NIR-ului (nu se copiază).</summary>
public sealed record ReceiptReportDto(long Id, long ReceiptId, string? Number, DateOnly ReportDate, string? Conclusion, DateTime? SentToSupplierAt,
    IReadOnlyList<ReceiptReportMemberDto> Members, byte[] RowVersion);

/// <summary>Setările recepției ale firmei (A4 3.6): recepția oarbă, renumărarea, comisia, termenul minim rămas.</summary>
/// <summary>Setările recepției (A4 3.6); RowVersion e a rândului de setări al firmei, comună cu Configurare › Achiziții (aceeași concurență optimistă).</summary>
public sealed record ReceiptSettingsDto(bool BlindReceipt, bool BlindRecountAllowed, byte ReceiptCommitteeMode, decimal? ReceiptCommitteeAboveRon, decimal ReceiptMinShelfLifePct,
    byte[] RowVersion);

/// <summary>Accesul la date pentru comisie, procese-verbale și setările recepției (usp_ReceiptCommittee_*, usp_ReceiptReport_*, usp_ReceiptSettings_*).</summary>
public interface IReceiptCommitteeStore
{
    Task<IReadOnlyList<ReceiptCommitteeMemberDto>> GetCommitteeAsync(int companyId, int warehouseId, CancellationToken ct);

    Task SaveCommitteeAsync(int companyId, int warehouseId, IReadOnlyList<ReceiptCommitteeMemberDto> members, int userId, CancellationToken ct);

    Task<ReceiptReportDto?> GetReportAsync(int companyId, long receiptId, CancellationToken ct);

    Task<byte[]> SaveReportAsync(int companyId, long receiptId, DateOnly reportDate, string? conclusion, IReadOnlyList<ReceiptReportMemberDto> members, int userId, CancellationToken ct);

    Task SetReportNumberAsync(int companyId, long receiptId, string number, CancellationToken ct);

    Task MarkReportSentAsync(int companyId, long receiptId, CancellationToken ct);

    Task<ReceiptSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct);

    /// <summary>Salvează setările recepției cu versiunea văzută (53014 dacă altcineva a salvat între timp); întoarce versiunea nouă.</summary>
    Task<byte[]> SaveSettingsAsync(int companyId, ReceiptSettingsDto settings, int userId, CancellationToken ct);
}

/// <summary>
/// Ține diferențele NIR-ului la zi (A4 4.5): le recalculează din numărare, termene și cantitatea refuzată, păstrând deciziile deja luate, și aplică deciziile
/// gestionarului asupra cantităților refuzate (cantitatea refuzată a liniei = suma diferențelor refuzate, A4 3.4).
/// </summary>
public sealed class ReceiptDiscrepancyService(IGoodsReceiptStore store, GoodsReceiptBuilder builder, ReceiptLinker linker, SourceStateRefresher refresher, ICurrentContext context)
{
    /// <summary>Recalculează diferențele unui NIR în ciornă și le scrie; întoarce NIR-ul recitit.</summary>
    public async Task<GoodsReceiptDetail> RefreshAsync(GoodsReceiptDetail detail, CancellationToken ct)
    {
        var h = detail.Header;
        var rule = await store.GetRuleDataAsync(context.CompanyId, h.PartnerId, ct).ConfigureAwait(false);
        var previous = (detail.Discrepancies ?? []).ToLookup(d => d.LineId);
        var tracking = detail.Tracking.ToLookup(t => t.LineId);
        var rows = detail.Lines.SelectMany(l => GoodsReceiptRules.Compute(l, [.. tracking[l.Id]], h.ReceiptDate, rule.ReceiptMinShelfLifePct, [.. previous[l.Id]])).ToList();
        await store.SaveDiscrepanciesAsync(context.CompanyId, h.Id, rows, context.UserId, ct).ConfigureAwait(false);

        // Decizia implicită „refuzat” (termen scurt) sau o decizie luată înainte scoate cantitatea din stoc: refuzul liniei urmează diferențele, apoi acestea se recalculează o dată.
        var wanted = detail.Lines.ToDictionary(l => l.Id, l => GoodsReceiptRules.RefusedFrom(rows.Where(r => r.LineId == l.Id), l.CountedQty));
        if (detail.Lines.Any(l => wanted[l.Id] != l.RefusedQty))
        {
            await ResaveAsync(detail, wanted, ct).ConfigureAwait(false);
            var after = await store.GetAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
            var previous2 = (after.Discrepancies ?? []).ToLookup(d => d.LineId);
            var tracking2 = after.Tracking.ToLookup(t => t.LineId);
            var rows2 = after.Lines.SelectMany(l => GoodsReceiptRules.Compute(l, [.. tracking2[l.Id]], h.ReceiptDate, rule.ReceiptMinShelfLifePct, [.. previous2[l.Id]])).ToList();
            await store.SaveDiscrepanciesAsync(context.CompanyId, h.Id, rows2, context.UserId, ct).ConfigureAwait(false);
        }

        return await store.GetAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
    }

    /// <summary>
    /// Rescrie liniile cu cantitățile refuzate date (acceptat = numărat − refuzat), cu rândurile de urmărire potrivite la noua cantitate acceptată, apoi reface legăturile
    /// în ciornă ale NIR-ului generat din surse. Prețul și celelalte câmpuri ale liniilor rămân cele salvate.
    /// </summary>
    public async Task ResaveAsync(GoodsReceiptDetail detail, IReadOnlyDictionary<long, decimal> refusedByLine, CancellationToken ct)
    {
        var h = detail.Header;
        var minPct = (await store.GetRuleDataAsync(context.CompanyId, h.PartnerId, ct).ConfigureAwait(false)).ReceiptMinShelfLifePct;
        var tracking = detail.Tracking.ToLookup(t => t.LineId);
        var drafts = detail.Lines.Select(l =>
        {
            var refused = refusedByLine.TryGetValue(l.Id, out var r) ? r : l.RefusedQty;
            var rows = GoodsReceiptRules.TrimTracking([.. tracking[l.Id]], l.CountedQty - refused,
                t => minPct > 0m && GoodsReceiptRules.RemainingShelfLifePct(h.ReceiptDate, t.ProductionDate, t.ExpiryDate) is { } pct && pct < minPct);
            return new ReceiptLineDraft(l.Id, l.ItemVariantId, l.UomId, l.UomFactor, l.DocQty, l.ExpectedQty, l.CountedQty, refused, l.UnitPrice, l.DiscountPct, l.VatRateId,
                l.VatPercent, l.CostCenterId, l.ProjectId, l.CloseSourceRemainder, l.OverToleranceReason, l.Notes, rows, l.NonStockAssetKind);
        }).ToList();
        var header = new ReceiptHeaderDraft(h.Id, h.TransactionTypeId, h.PartnerId, h.DepotId, h.WarehouseId, h.ReceiptDate, h.CurrencyCode, h.SupplierDocKind, h.SupplierDocNo,
            h.SupplierDocDate, h.Notes, h.RowVersion);
        var save = await builder.BuildAsync(header, h.ExchangeRate, h.ExchangeRateDate, drafts, ct).ConfigureAwait(false);
        await store.SaveAsync(context.CompanyId, save with { IsBlind = h.IsBlind }, context.UserId, ct).ConfigureAwait(false);
        await SyncLinksAsync(h, ct).ConfigureAwait(false);
    }

    /// <summary>Refă legăturile RECEIVE în ciornă după o schimbare a cantităților acceptate (doar la NIR generat din surse).</summary>
    public async Task SyncLinksAsync(GoodsReceiptHeaderDto h, CancellationToken ct)
    {
        var transaction = await linker.TransactionAsync(h.TransactionTypeId, ct).ConfigureAwait(false);
        if (transaction.Mode != TransactionMode.FromSource)
        {
            return;
        }

        var detail = await store.GetAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var touched = await linker.SyncDraftAsync(detail, transaction, ct).ConfigureAwait(false);
        await refresher.RefreshAsync(touched, null, ct).ConfigureAwait(false);
    }
}

// ---------- Comenzi ----------

/// <summary>O decizie asupra unei diferențe (A4 3.4). Lipsa, plusul și termenul scurt se identifică după linie și tip; deteriorat și articol greșit se introduc cu cantitatea lor.</summary>
public sealed record DiscrepancyDecisionInput(long LineId, DiscrepancyKind Kind, decimal? Qty, DiscrepancyDecision Decision, int? ReasonId, string? Notes);

/// <summary>
/// Stabilește deciziile asupra diferențelor unui NIR în ciornă (A4 4.5): decizia, motivul și notele pentru lipsă, plus și termen scurt, plus rândurile de deteriorat și articol
/// greșit (cantitatea 0 le șterge). Cantitatea refuzată a fiecărei linii devine suma diferențelor refuzate, iar cantitatea acceptată și legăturile se refac.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.DecideDiscrepancies")]
public sealed record DecideReceiptDiscrepancy(long Id, IReadOnlyList<DiscrepancyDecisionInput> Items) : ICommand<GoodsReceiptSaved>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetReceiptCommittee(int WarehouseId) : IQuery<IReadOnlyList<ReceiptCommitteeMemberDto>>;

/// <summary>Înlocuiește comisia de recepție a gestiunii (A4 3.4): cel mult un președinte, membri fără dubluri.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptCommitteeManage)]
[Audited("Purch.ReceiptCommittee.Save")]
public sealed record SaveReceiptCommittee(int WarehouseId, IReadOnlyList<ReceiptCommitteeMemberDto> Members) : ICommand<bool>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetReceiptReport(long ReceiptId) : IQuery<ReceiptReportDto?>;

/// <summary>Creează sau înlocuiește procesul-verbal al unui NIR în ciornă (A4 4.5 pasul 3); membrii se propun din comisia gestiunii, plus delegați externi.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.ReceiptReport.Save")]
public sealed record SaveReceiptReport(long ReceiptId, DateOnly? ReportDate, string? Conclusion, IReadOnlyList<ReceiptReportMemberDto> Members) : ICommand<byte[]>;

/// <summary>Trimite furnizorului procesul-verbal al unui NIR validat, cu lista lipsurilor și refuzurilor, prin outbox-ul de email (A4 4.5 pasul 4).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.ReceiptReport.Send")]
public sealed record SendReceiptReport(long ReceiptId) : ICommand<bool>;

[Module(PurchasingModule.Code)]
[AuthenticatedUser]
public sealed record GetReceiptSettings : IQuery<ReceiptSettingsDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SettingsManage)]
[Audited("Purch.ReceiptSettings.Save")]
public sealed record SaveReceiptSettings(bool BlindReceipt, bool BlindRecountAllowed, byte ReceiptCommitteeMode, decimal? ReceiptCommitteeAboveRon, decimal ReceiptMinShelfLifePct,
    byte[] RowVersion) : ICommand<byte[]>;

internal sealed class SaveReceiptCommitteeValidator : AbstractValidator<SaveReceiptCommittee>
{
    public SaveReceiptCommitteeValidator()
    {
        RuleFor(x => x.WarehouseId).GreaterThan(0).WithMessage("Alegeți gestiunea.");
        RuleForEach(x => x.Members).ChildRules(m =>
        {
            m.RuleFor(x => x.UserId).GreaterThan(0).WithMessage("Alegeți utilizatorul.");
            m.RuleFor(x => x.Role).Must(r => r is CommitteeRole.Chairperson or CommitteeRole.Member).WithMessage("Rolul în comisie este președinte sau membru.");
        });
        RuleFor(x => x.Members).Must(m => m.Count(x => x.Role == CommitteeRole.Chairperson) <= 1).WithMessage("Comisia are cel mult un președinte.")
            .Must(m => m.Select(x => x.UserId).Distinct().Count() == m.Count).WithMessage("Un utilizator apare o singură dată în comisie.");
    }
}

internal sealed class SaveReceiptReportValidator : AbstractValidator<SaveReceiptReport>
{
    public SaveReceiptReportValidator()
    {
        RuleFor(x => x.Conclusion).MaximumLength(2000).WithMessage("Concluzia are cel mult 2000 de caractere.");
        RuleForEach(x => x.Members).ChildRules(m =>
        {
            m.RuleFor(x => x).Must(x => x.Role == CommitteeRole.External ? x.UserId is null && !string.IsNullOrWhiteSpace(x.ExternalName) : x.UserId is > 0)
                .WithMessage("Un membru intern are utilizator, iar un delegat extern are nume.");
            m.RuleFor(x => x.ExternalName).MaximumLength(150).WithMessage("Numele delegatului are cel mult 150 de caractere.");
        });
    }
}

internal sealed class SaveReceiptSettingsValidator : AbstractValidator<SaveReceiptSettings>
{
    public SaveReceiptSettingsValidator()
    {
        RuleFor(x => x.ReceiptCommitteeMode).InclusiveBetween((byte)0, (byte)2).WithMessage("Alegeți când se cere comisia: niciodată, la diferențe sau și peste un prag.");
        RuleFor(x => x.ReceiptMinShelfLifePct).InclusiveBetween(0m, 100m).WithMessage("Termenul rămas minim este între 0 și 100%.");
        RuleFor(x => x.ReceiptCommitteeAboveRon).GreaterThanOrEqualTo(0m).When(x => x.ReceiptCommitteeAboveRon is not null).WithMessage("Pragul comisiei nu poate fi negativ.");
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("Lipsește versiunea înregistrării.");
    }
}

// ---------- Handlere ----------

internal sealed class FinishReceiptCountHandler(IGoodsReceiptStore store, ReceiptDiscrepancyService discrepancies, ReceiptWarehouseAccess access, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<FinishReceiptCount, GoodsReceiptSaved>
{
    public async Task<GoodsReceiptSaved> Handle(FinishReceiptCount request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        if (detail.Header.Status != GoodsReceiptStatus.Counting)
        {
            throw ReceiptErrors.NotEditable();
        }

        await store.FinishCountingAsync(companyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        var closed = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var refreshed = await discrepancies.RefreshAsync(closed, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", request.Id, new { CountFinished = true, Discrepancies = refreshed.Discrepancies?.Count ?? 0 });
        return new GoodsReceiptSaved(request.Id, refreshed.Header.RowVersion, []);
    }
}

internal sealed class RequestRecountHandler(IGoodsReceiptStore store, ReceiptDiscrepancyService discrepancies, ReceiptWarehouseAccess access, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RequestReceiptRecount, GoodsReceiptSaved>
{
    public async Task<GoodsReceiptSaved> Handle(RequestReceiptRecount request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        var rule = await store.GetRuleDataAsync(companyId, detail.Header.PartnerId, cancellationToken).ConfigureAwait(false);
        if (!rule.BlindRecountAllowed)
        {
            throw ReceiptErrors.NotEditable();
        }

        // Renumărarea e a liniilor cu diferență de cantitate (lipsă sau plus) față de documentul furnizorului (A4 4.3 pasul 4).
        var counted = (detail.Discrepancies ?? []).Where(d => d.Kind is DiscrepancyKind.Shortage or DiscrepancyKind.Surplus).Select(d => d.LineId).ToHashSet();
        if (request.LineIds.Any(id => !counted.Contains(id)))
        {
            throw ReceiptErrors.Invalid("Se poate renumăra doar o linie cu lipsă sau plus față de documentul furnizorului.");
        }

        var version = await store.RecountAsync(companyId, request.Id, request.LineIds, context.UserId, cancellationToken).ConfigureAwait(false);
        await discrepancies.SyncLinksAsync(detail.Header, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", request.Id, new { Recount = true, Lines = request.LineIds.Count });
        return new GoodsReceiptSaved(request.Id, version, []);
    }
}

internal sealed class DecideReceiptDiscrepancyHandler(IGoodsReceiptStore store, ReceiptDiscrepancyService discrepancies, ReceiptWarehouseAccess access,
    IPurchaseExceptionWriter exceptions, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DecideReceiptDiscrepancy, GoodsReceiptSaved>
{
    public async Task<GoodsReceiptSaved> Handle(DecideReceiptDiscrepancy request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        if (detail.Header.Status != GoodsReceiptStatus.Draft)
        {
            throw ReceiptErrors.NotEditable();
        }

        detail = await discrepancies.RefreshAsync(detail, cancellationToken).ConfigureAwait(false);
        var lineIds = detail.Lines.Select(l => l.Id).ToHashSet();
        var rows = (detail.Discrepancies ?? []).ToList();
        var manualTouched = new HashSet<(long, DiscrepancyKind)>();
        var manualNew = new List<ReceiptDiscrepancyDto>();
        foreach (var item in request.Items)
        {
            if (!lineIds.Contains(item.LineId))
            {
                throw ReceiptErrors.Reference("O diferență aparține unei linii care nu e a acestui NIR.");
            }

            if (!GoodsReceiptRules.DecisionAllowed(item.Kind, item.Decision))
            {
                throw ReceiptErrors.Invalid("Decizia aleasă nu e permisă pentru acest tip de diferență.");
            }

            if (item.Kind is DiscrepancyKind.Damaged or DiscrepancyKind.WrongItem)
            {
                manualTouched.Add((item.LineId, item.Kind));
                if (item.Qty is > 0m and var qty)
                {
                    manualNew.Add(new ReceiptDiscrepancyDto(0, item.LineId, item.Kind, qty, item.Decision, item.ReasonId, item.Notes, false));
                }

                continue;
            }

            var index = rows.FindIndex(r => r.LineId == item.LineId && r.Kind == item.Kind && r.IsAuto);
            if (index < 0)
            {
                throw ReceiptErrors.Invalid("Diferența nu există pe linie; ea apare din numărare sau din termenul lotului.");
            }

            rows[index] = rows[index] with { Decision = item.Decision, ReasonId = item.ReasonId, Notes = item.Notes };
        }

        // Rândurile de deteriorat și articol greșit ale liniilor atinse se înlocuiesc; „deteriorat” calculat din cantitatea refuzată cedează locul celui introdus.
        rows.RemoveAll(r => !r.IsAuto && manualTouched.Contains((r.LineId, r.Kind)));
        rows.RemoveAll(r => r.IsAuto && r.Kind == DiscrepancyKind.Damaged && manualNew.Any(m => m.LineId == r.LineId && m.Kind == DiscrepancyKind.Damaged));
        rows.AddRange(manualNew);

        var refused = detail.Lines.ToDictionary(l => l.Id, l => GoodsReceiptRules.RefusedFrom(rows.Where(r => r.LineId == l.Id), l.CountedQty));
        await store.SaveDiscrepanciesAsync(companyId, request.Id, rows, context.UserId, cancellationToken).ConfigureAwait(false);
        await discrepancies.ResaveAsync(detail, refused, cancellationToken).ConfigureAwait(false);
        var final = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        final = await discrepancies.RefreshAsync(final, cancellationToken).ConfigureAwait(false);
        foreach (var item in request.Items)
        {
            await exceptions.WriteAsync(new PurchaseExceptionDto(companyId, PurchaseExceptionCodes.ReceiptDiscrepancyDecided, PurchaseDocumentTypes.GoodsReceipt, request.Id,
                item.LineId, detail.Header.PartnerId, null, System.Text.Json.JsonSerializer.Serialize(new { item.Kind, item.Decision, item.Qty }), detail.Header.CreatedBy,
                context.UserId, string.IsNullOrWhiteSpace(item.Notes) ? $"Diferență {item.Kind}: {item.Decision}" : item.Notes.Trim()), cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.GoodsReceipt", request.Id, new { Decided = request.Items.Count, Refused = refused.Values.Sum() });
        return new GoodsReceiptSaved(request.Id, final.Header.RowVersion, []);
    }
}

internal sealed class GetReceiptCommitteeHandler(IReceiptCommitteeStore store, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<GetReceiptCommittee, IReadOnlyList<ReceiptCommitteeMemberDto>>
{
    public async Task<IReadOnlyList<ReceiptCommitteeMemberDto>> Handle(GetReceiptCommittee request, CancellationToken cancellationToken)
    {
        await access.EnsureAsync(request.WarehouseId, ReceiptErrors.WarehouseInvalid, cancellationToken).ConfigureAwait(false);
        return await store.GetCommitteeAsync(context.CompanyId, request.WarehouseId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveReceiptCommitteeHandler(IReceiptCommitteeStore store, Erp.Inventory.Contracts.IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveReceiptCommittee, bool>
{
    public async Task<bool> Handle(SaveReceiptCommittee request, CancellationToken cancellationToken)
    {
        await ReceiptWarehouses.EnsureUsableAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        await store.SaveCommitteeAsync(context.CompanyId, request.WarehouseId, request.Members, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.ReceiptCommittee", request.WarehouseId, new { Members = request.Members.Count });
        return true;
    }
}

internal sealed class GetReceiptReportHandler(IReceiptCommitteeStore store, IGoodsReceiptStore receipts, ReceiptWarehouseAccess access, ICurrentContext context)
    : IQueryHandler<GetReceiptReport, ReceiptReportDto?>
{
    public async Task<ReceiptReportDto?> Handle(GetReceiptReport request, CancellationToken cancellationToken)
    {
        var detail = await receipts.GetAsync(context.CompanyId, request.ReceiptId, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        return await store.GetReportAsync(context.CompanyId, request.ReceiptId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveReceiptReportHandler(IReceiptCommitteeStore store, IGoodsReceiptStore receipts, TimeProvider time, ReceiptWarehouseAccess access, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveReceiptReport, byte[]>
{
    public async Task<byte[]> Handle(SaveReceiptReport request, CancellationToken cancellationToken)
    {
        var detail = await receipts.GetAsync(context.CompanyId, request.ReceiptId, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        if (detail.Header.Status != GoodsReceiptStatus.Draft)
        {
            throw ReceiptErrors.NotEditable();
        }

        var version = await store.SaveReportAsync(context.CompanyId, request.ReceiptId, request.ReportDate ?? OrderDays.Today(time), request.Conclusion, request.Members, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.ReceiptReport", request.ReceiptId, new { Members = request.Members.Count });
        return version;
    }
}

internal sealed class SendReceiptReportHandler(IReceiptCommitteeStore store, IGoodsReceiptStore receipts, IPurchaseOrderStore orders, IEmailOutbox email, ReceiptWarehouseAccess access, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SendReceiptReport, bool>
{
    public async Task<bool> Handle(SendReceiptReport request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await receipts.GetAsync(companyId, request.ReceiptId, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        await access.EnsureAsync(detail.Header.WarehouseId, ReceiptErrors.NotFound, cancellationToken).ConfigureAwait(false);
        var report = await store.GetReportAsync(companyId, request.ReceiptId, cancellationToken).ConfigureAwait(false)
            ?? throw ReceiptErrors.Invalid("NIR-ul nu are proces-verbal.");
        if (detail.Header.Status != GoodsReceiptStatus.Validated || report.Number is null)
        {
            throw ReceiptErrors.Invalid("Procesul-verbal se trimite furnizorului după validarea NIR-ului, când primește numărul.");
        }

        var terms = (await orders.LoadLineDataAsync(companyId, detail.Header.PartnerId, [], cancellationToken).ConfigureAwait(false)).Terms;
        var recipient = terms?.OrderEmail;
        if (string.IsNullOrWhiteSpace(recipient))
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_ORDER_NO_RECIPIENT", "Furnizorul nu are adresă de email pentru comenzi; completați-o în fișa lui.");
        }

        await email.EnqueueAsync(new EmailRequest(recipient.Trim(), null, $"Proces-verbal de constatare {report.Number} · NIR {detail.Header.Number}", GoodsReceiptRules.ReportBody(detail, report),
            false, [], PurchaseDocumentTypes.GoodsReceipt, detail.Header.Id), cancellationToken).ConfigureAwait(false);
        await store.MarkReportSentAsync(companyId, request.ReceiptId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.ReceiptReport", request.ReceiptId, new { report.Number, Sent = true });
        return true;
    }
}

/// <summary>Ca la setările generale: firma neactivată primește setările și seriile la prima deschidere, ca ecranul să aibă o versiune reală de salvat.</summary>
internal sealed class GetReceiptSettingsHandler(IReceiptCommitteeStore store, Settings.IPurchaseSettingsStore settings, ICurrentContext context)
    : IQueryHandler<GetReceiptSettings, ReceiptSettingsDto>
{
    public async Task<ReceiptSettingsDto> Handle(GetReceiptSettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveReceiptSettingsHandler(IReceiptCommitteeStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveReceiptSettings, byte[]>
{
    public async Task<byte[]> Handle(SaveReceiptSettings request, CancellationToken cancellationToken)
    {
        var settings = new ReceiptSettingsDto(request.BlindReceipt, request.BlindRecountAllowed, request.ReceiptCommitteeMode, request.ReceiptCommitteeAboveRon,
            request.ReceiptMinShelfLifePct, request.RowVersion);
        var before = await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var version = await store.SaveSettingsAsync(context.CompanyId, settings, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.ReceiptSettings", context.CompanyId, new { Before = before with { RowVersion = [] }, After = settings with { RowVersion = [] } });
        return version;
    }
}
