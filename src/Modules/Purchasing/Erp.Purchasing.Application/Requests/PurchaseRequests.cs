using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Requests;

// Referatul de necesitate (02.04 A2 3.1, 3.2, 4.1; pasul A2.1): liniile codificate sau necodificate cu pretul estimat propus, trimiterea cu numarul din seria RF si
// nivelul de aprobare calculat pe regulile „PurchaseRequest”, aprobarea pe niveluri cu micsorarea sau respingerea liniilor, returnarea, respingerea, anularea.

public enum PurchaseRequestStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Closed = 4,
    Rejected = 7,
    Cancelled = 9,
}

/// <summary>Sursa pretului estimat (A2 4.1 pasul 1).</summary>
public enum EstimatedPriceSource : byte
{
    SupplierPriceList = 1,
    LastPurchasePrice = 2,
    AverageStockCost = 3,
    Requester = 4,
}

public static class RequestDocumentTypes
{
    public const string Approval = "PurchaseRequest";
}

public sealed record PurchaseRequestRow(long Id, string? Number, DateOnly DocDate, int RequesterUserId, string RequesterName, int? CostCenterId, DateOnly NeededBy,
    byte Priority, PurchaseRequestStatus Status, decimal EstimatedValueRon, byte RequiredLevel, byte CurrentLevel);

public sealed record PurchaseRequestHeaderDto(long Id, string? Number, DateOnly DocDate, int TransactionTypeId, int RequesterUserId, string RequesterName, int? CostCenterId,
    int? ProjectId, int? WarehouseId, DateOnly NeededBy, byte Priority, string? Justification, PurchaseRequestStatus Status, decimal EstimatedValueRon, byte RequiredLevel,
    byte CurrentLevel, DateTime? SubmittedAt, DateTime? ApprovedAt, int CreatedBy, byte[] RowVersion);

public sealed record PurchaseRequestLineDto(long Id, short LineNumber, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, byte ItemKind, int UomId,
    string UomCode, decimal UomFactor, decimal Qty, decimal? ApprovedQty, decimal EstimatedUnitPrice, EstimatedPriceSource EstimatedPriceSource, int? SuggestedPartnerId,
    DateOnly NeededBy, int? WarehouseId, int? CostCenterId, int? ProjectId, byte LineStatus, string? RejectReason, string? Notes);

public sealed record PurchaseRequestDetail(PurchaseRequestHeaderDto Header, IReadOnlyList<PurchaseRequestLineDto> Lines, IReadOnlyList<PurchaseOrderApprovalDto> Approvals);

public sealed record PurchaseRequestLineInput(int? ItemVariantId, string? Description, byte? ItemKind, int? UomId, decimal Qty, decimal? EstimatedUnitPrice,
    int? SuggestedPartnerId, DateOnly? NeededBy, int? WarehouseId, int? CostCenterId, int? ProjectId, string? Notes);

/// <summary>O linie gata de scris: UM-ul, factorul, pretul estimat si sursa lui sunt completate de handler.</summary>
public sealed record PurchaseRequestLineSave(short LineNumber, int? ItemVariantId, string? Description, byte ItemKind, int UomId, decimal UomFactor, decimal Qty,
    decimal EstimatedUnitPrice, EstimatedPriceSource EstimatedPriceSource, int? SuggestedPartnerId, DateOnly NeededBy, int? WarehouseId, int? CostCenterId, int? ProjectId,
    string? Notes);

public sealed record PurchaseRequestSave(long? Id, int TransactionTypeId, int RequesterUserId, DateOnly DocDate, int? CostCenterId, int? ProjectId, int? WarehouseId,
    DateOnly NeededBy, byte Priority, string? Justification, decimal EstimatedValueRon, IReadOnlyList<PurchaseRequestLineSave> Lines, byte[]? RowVersion);

/// <summary>Datele variantei pentru linia codificata: UM-ul de cumparare implicit, felul articolului si propunerile de pret, in lei.</summary>
public sealed record RequestItemData(int ItemVariantId, int ItemId, bool IsStockable, byte ItemType, int UomId, decimal UomFactor, decimal? PreferredListPrice,
    decimal? LastPurchasePrice, decimal? AverageCost);

/// <summary>O linie schimbata de aprobator: cantitatea noua (≤ cea solicitata) sau respingerea, cu motiv.</summary>
public sealed record ApprovalLineChange(long LineId, decimal? ApprovedQty, bool Reject, string? Reason);

public sealed record PurchaseRequestDecided(long Id, string Number, PurchaseRequestStatus Status, byte CurrentLevel, byte RequiredLevel, decimal EstimatedValueRon, byte[] RowVersion);

public interface IPurchaseRequestStore
{
    Task<IReadOnlyList<PurchaseRequestRow>> ListAsync(int companyId, int? requesterUserId, PurchaseRequestStatus? status, bool all, CancellationToken ct);

    Task<PurchaseRequestDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<RequestItemData>> GetItemDataAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, CancellationToken ct);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, PurchaseRequestSave save, int userId, CancellationToken ct);

    /// <summary>Trimiterea: numarul (o singura data), nivelul cerut din reguli, aprobarea automata sub pragul nivelului 1 (53101 justificarea peste nivelul 2).
    /// Valoarea si cea mai mare linie sunt ale ciornei cu versiunea data; o ciorna schimbata intre timp e refuzata (53014).</summary>
    Task<PurchaseRequestDecided> SubmitAsync(int companyId, long id, string number, decimal value, decimal maxLine, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Scrie valoarea liniilor ramase, in tranzactia deciziei sau a retragerii; intoarce versiunea noua.</summary>
    Task<byte[]> SetValueAsync(int companyId, long id, decimal value, CancellationToken ct);

    Task<PurchaseRequestDecided> WithdrawAsync(int companyId, long id, int userId, CancellationToken ct);

    Task<PurchaseRequestDecided> DecideAsync(int companyId, long id, int userId, ApprovalDecision decision, string? comment, string? changedLinesJson, CancellationToken ct);

    Task<PurchaseRequestDecided> CancelAsync(int companyId, long id, string reason, int userId, CancellationToken ct);

    /// <summary>Trece referatul aprobat in „Inchis” daca nu mai are rest pe nicio linie (NEED activ sau inchis manual); intoarce starea.</summary>
    Task<PurchaseRequestStatus> RefreshClosedAsync(int companyId, long id, string? reason, int userId, CancellationToken ct);
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
public sealed record ListPurchaseRequests(bool OnlyMine = true, PurchaseRequestStatus? Status = null, bool All = false) : IQuery<IReadOnlyList<PurchaseRequestRow>>;

[Module(PurchasingModule.Code)]
[AuthenticatedUser]
public sealed record GetPurchaseRequest(long Id) : IQuery<PurchaseRequestDetail>;

/// <summary>Ciorna referatului (A2 3.1): liniile se rescriu; pretul estimat al liniei codificate se propune (lista, ultimul pret, costul mediu), cel scris ramane.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
[Audited("Purch.PurchaseRequest.Save")]
public sealed record SavePurchaseRequest(long? Id, int? RequesterUserId, int? CostCenterId, int? ProjectId, int? WarehouseId, DateOnly NeededBy, byte Priority,
    string? Justification, IReadOnlyList<PurchaseRequestLineInput> Lines, byte[]? RowVersion) : ICommand<PurchasingDocumentSaved>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
[Audited("Purch.PurchaseRequest.Submit")]
public sealed record SubmitPurchaseRequest(long Id) : ICommand<PurchaseRequestDecided>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
[Audited("Purch.PurchaseRequest.Withdraw")]
public sealed record WithdrawPurchaseRequest(long Id) : ICommand<PurchaseRequestDecided>;

/// <summary>
/// Decizia aprobatorului nivelului curent (A2 3.2): aprobare (cu liniile micsorate sau respinse), returnare sau respingere, cu comentariu. Pipeline-ul cere
/// Purch.Request.Create (rolul Solicitant e al oricarui angajat); aprobatorul il verifica procedura, dupa regula nivelului.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
[Audited("Purch.PurchaseRequest.Decide")]
public sealed record DecidePurchaseRequest(long Id, ApprovalDecision Decision, string? Comment, IReadOnlyList<ApprovalLineChange>? Lines) : ICommand<PurchaseRequestDecided>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
[Audited("Purch.PurchaseRequest.Cancel")]
public sealed record CancelPurchaseRequest(long Id, string Reason) : ICommand<PurchaseRequestDecided>;

/// <summary>
/// Inchide manual restul unei linii de referat aprobat, cu motiv (A2 3.1; Nucleu: DocumentLineClosure pe grupul NEED): restul nu mai intra in necesar.
/// Cand fiecare linie e preluata in necesar validat sau inchisa, referatul trece in „Inchis”. Intoarce starea referatului.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.NeedManage)]
[Audited("Purch.PurchaseRequest.CloseLine")]
public sealed record ClosePurchaseRequestLine(long RequestId, long LineId, string Reason) : ICommand<PurchaseRequestStatus>;

/// <summary>Valoarea estimata a liniilor ramase in referat dupa micsorarile aprobatorului, inainte de decizie (UI-05): fiecare linie rotunjita, ca in decizie.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.RequestCreate)]
public sealed record PreviewRequestValue(IReadOnlyList<RequestValueLine> Lines) : IQuery<RequestValue>;

public sealed record RequestValueLine(decimal Qty, decimal EstimatedUnitPrice);

public sealed record RequestValue(decimal EstimatedValueRon);

internal sealed class PreviewRequestValueValidator : AbstractValidator<PreviewRequestValue>
{
    public PreviewRequestValueValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => PreviewLimits.Accepts(l.Qty) && PreviewLimits.Accepts(l.EstimatedUnitPrice))
            .WithMessage("Cantitatea sau prețul estimat nu sunt valide.");
    }
}

internal sealed class PreviewRequestValueHandler(IPrecisionService precision, ICurrentContext context) : IQueryHandler<PreviewRequestValue, RequestValue>
{
    public async Task<RequestValue> Handle(PreviewRequestValue request, CancellationToken cancellationToken)
    {
        var (total, _) = await RequestValues.OfAsync(precision, context.CompanyId, request.Lines.Select(l => (l.Qty, l.EstimatedUnitPrice)), cancellationToken)
            .ConfigureAwait(false);
        return new RequestValue(total);
    }
}

/// <summary>Valoarea estimata a referatului: fiecare linie rotunjita, apoi suma, aceeasi la salvare, trimitere, decizie, retragere si in previzualizare.</summary>
internal static class RequestValues
{
    public static async Task<(decimal Total, decimal MaxLine)> OfAsync(IPrecisionService precision, int companyId, IEnumerable<(decimal Qty, decimal Price)> lines,
        CancellationToken ct)
    {
        var info = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var amounts = lines.Select(l => precision.RoundAmount(l.Qty * l.Price, info)).ToList();
        return (amounts.Sum(), amounts.DefaultIfEmpty().Max());
    }

    /// <summary>Dupa decizie sau retragere: valoarea liniilor ramase, la cantitatea aprobata sau, in ciorna, la cea solicitata.</summary>
    public static async Task<PurchaseRequestDecided> RefreshAsync(IPurchaseRequestStore store, IPrecisionService precision, int companyId, PurchaseRequestDecided decided,
        CancellationToken ct)
    {
        var detail = await store.GetAsync(companyId, decided.Id, ct).ConfigureAwait(false) ?? throw RequestErrors.NotFound();
        var (total, _) = await OfAsync(precision, companyId, detail.Lines.Where(l => l.LineStatus == 1).Select(l => (l.ApprovedQty ?? l.Qty, l.EstimatedUnitPrice)), ct)
            .ConfigureAwait(false);
        return total == decided.EstimatedValueRon ? decided
            : decided with { EstimatedValueRon = total, RowVersion = await store.SetValueAsync(companyId, decided.Id, total, ct).ConfigureAwait(false) };
    }
}

/// <summary>Salvarea unui document cu identificator bigint si versiunea lui.</summary>
public sealed record PurchasingDocumentSaved(long Id, byte[] RowVersion);

public static class RequestErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Referatul nu există.");
}

internal sealed class ListPurchaseRequestsHandler(IPurchaseRequestStore store, ICurrentContext context) : IQueryHandler<ListPurchaseRequests, IReadOnlyList<PurchaseRequestRow>>
{
    public Task<IReadOnlyList<PurchaseRequestRow>> Handle(ListPurchaseRequests request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.OnlyMine || !context.HasPermission(PurchasingPermissions.RequestViewAll) ? context.UserId : null, request.Status,
            request.All, cancellationToken);
}

internal sealed class GetPurchaseRequestHandler(IPurchaseRequestStore store, ICurrentContext context) : IQueryHandler<GetPurchaseRequest, PurchaseRequestDetail>
{
    public async Task<PurchaseRequestDetail> Handle(GetPurchaseRequest request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RequestErrors.NotFound();
}

internal sealed class SavePurchaseRequestValidator : AbstractValidator<SavePurchaseRequest>
{
    public SavePurchaseRequestValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Referatul are cel puțin o linie.");
        RuleFor(x => x.Priority).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.Justification).MaximumLength(1000);
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Qty).GreaterThan(0m).WithMessage("Cantitatea este pozitivă.");
            line.RuleFor(l => l.Description).NotEmpty().When(l => l.ItemVariantId is null).WithMessage("Linia necodificată are descriere.")
                .WithErrorCode(PurchaseRequestErrorCodes.FieldRequired);
            line.RuleFor(l => l.EstimatedUnitPrice).NotNull().When(l => l.ItemVariantId is null).WithMessage("Linia necodificată are preț estimat.")
                .WithErrorCode(PurchaseRequestErrorCodes.FieldRequired);
            line.RuleFor(l => l.UomId).NotNull().When(l => l.ItemVariantId is null).WithMessage("Linia necodificată are unitatea de măsură.");
            line.RuleFor(l => l.ItemKind).NotNull().InclusiveBetween((byte)1, (byte)4).When(l => l.ItemVariantId is null)
                .WithMessage("Linia necodificată are felul bunului (stocabil, nestocabil, serviciu, imobilizare).");
            line.RuleFor(l => l.EstimatedUnitPrice).GreaterThanOrEqualTo(0m).When(l => l.EstimatedUnitPrice is not null);
            // Baza tine sase zecimale: mai multe ar da la salvare alta valoare decat la trimitere, care citeste liniile din baza.
            line.RuleFor(l => l.Qty).Must(q => DecimalScale.Fits(q, 6)).WithMessage("Cantitatea are cel mult șase zecimale.");
            line.RuleFor(l => l.EstimatedUnitPrice).Must(p => p is not { } v || DecimalScale.Fits(v, 6)).WithMessage("Prețul estimat are cel mult șase zecimale.");
            line.RuleFor(l => l.Description).MaximumLength(300);
        });
    }
}

internal sealed class SavePurchaseRequestHandler(IPurchaseRequestStore store, ITransactionTypeService transactions, Erp.Inventory.Contracts.IStockCostReader stockCosts,
    Erp.Inventory.Contracts.IWarehouseLookup warehouses, IPrecisionService precision, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<SavePurchaseRequest, PurchasingDocumentSaved>
{
    public async Task<PurchasingDocumentSaved> Handle(SavePurchaseRequest request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var existing = request.Id is { } id ? await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw RequestErrors.NotFound() : null;
        if (existing is not null && existing.Header.Status != PurchaseRequestStatus.Draft)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseRequestErrorCodes.NotEditable, "Referatul se modifică doar în ciornă.");
        }

        var requester = request.RequesterUserId ?? existing?.Header.RequesterUserId ?? context.UserId;
        if (requester != context.UserId && !context.HasPermission(PurchasingPermissions.RequestViewAll))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "CORE_FORBIDDEN", "Referatul în numele altui utilizator cere dreptul Purch.Request.ViewAll.");
        }

        var transaction = existing?.Header.TransactionTypeId
            ?? (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.PurchaseRequest, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(t => t.Code == "RF-MAN")?.Id
            ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Tranzacția RF-MAN nu e activă pentru utilizator.");
        await Receipts.ReceiptWarehouses.EnsureOfCompanyAsync(warehouses, companyId, request.Lines.Select(l => l.WarehouseId).Prepend(request.WarehouseId), cancellationToken)
            .ConfigureAwait(false);
        var items = (await store.GetItemDataAsync(companyId, [.. request.Lines.Where(l => l.ItemVariantId is not null).Select(l => l.ItemVariantId!.Value).Distinct()],
            cancellationToken).ConfigureAwait(false)).ToDictionary(i => i.ItemVariantId);
        // Costul mediu din stoc (sursa 3) se cere Stocurilor doar pentru liniile fara pret scris, fara lista si fara ultimul pret de achizitie.
        var withoutPrice = request.Lines.Where(l => l.EstimatedUnitPrice is null && l.ItemVariantId is { } v && items.TryGetValue(v, out var i)
            && i.PreferredListPrice is null && i.LastPurchasePrice is null).Select(l => l.ItemVariantId!.Value).Distinct().ToList();
        if (withoutPrice.Count > 0)
        {
            foreach (var (variant, cost) in await stockCosts.GetAverageCostsAsync(companyId, withoutPrice, cancellationToken).ConfigureAwait(false))
            {
                items[variant] = items[variant] with { AverageCost = cost };
            }
        }

        var lines = new List<PurchaseRequestLineSave>();
        short no = 0;
        foreach (var l in request.Lines)
        {
            no++;
            if (l.ItemVariantId is { } variant)
            {
                var item = items.TryGetValue(variant, out var found) ? found
                    : throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", $"Linia {no}: varianta nu există.");
                var (price, source) = l.EstimatedUnitPrice is { } given ? (given, EstimatedPriceSource.Requester)
                    : item.PreferredListPrice is { } list ? (list * item.UomFactor, EstimatedPriceSource.SupplierPriceList)
                    : item.LastPurchasePrice is { } last ? (last * item.UomFactor, EstimatedPriceSource.LastPurchasePrice)
                    : item.AverageCost is { } avg ? (avg * item.UomFactor, EstimatedPriceSource.AverageStockCost)
                    : (0m, EstimatedPriceSource.Requester);
                var kind = item.ItemType == 6 ? (byte)3 : item.ItemType == 8 ? (byte)4 : item.IsStockable ? (byte)1 : (byte)2;
                lines.Add(new PurchaseRequestLineSave(no, variant, l.Description?.Trim(), kind, l.UomId ?? item.UomId, l.UomId is null || l.UomId == item.UomId ? item.UomFactor : 1m, l.Qty,
                    PrecisionRounding.Stored(price), source, l.SuggestedPartnerId, l.NeededBy ?? request.NeededBy, l.WarehouseId ?? request.WarehouseId,
                    l.CostCenterId ?? request.CostCenterId, l.ProjectId ?? request.ProjectId, l.Notes?.Trim()));
            }
            else
            {
                lines.Add(new PurchaseRequestLineSave(no, null, l.Description!.Trim(), l.ItemKind!.Value, l.UomId!.Value, 1m, l.Qty, l.EstimatedUnitPrice!.Value,
                    EstimatedPriceSource.Requester, l.SuggestedPartnerId, l.NeededBy ?? request.NeededBy, l.WarehouseId ?? request.WarehouseId,
                    l.CostCenterId ?? request.CostCenterId, l.ProjectId ?? request.ProjectId, l.Notes?.Trim()));
            }
        }

        var (value, _) = await RequestValues.OfAsync(precision, companyId, lines.Select(l => (l.Qty, l.EstimatedUnitPrice)), cancellationToken).ConfigureAwait(false);
        var save = new PurchaseRequestSave(request.Id, transaction, requester, existing?.Header.DocDate ?? OrderDays.Today(time), request.CostCenterId, request.ProjectId,
            request.WarehouseId, request.NeededBy, request.Priority, request.Justification?.Trim(), value, lines, request.RowVersion);
        var (savedId, rowVersion) = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseRequest", savedId, new { Lines = lines.Count, value });
        return new PurchasingDocumentSaved(savedId, rowVersion);
    }
}

internal sealed class SubmitPurchaseRequestHandler(IPurchaseRequestStore store, INumberSeriesService numbers, IPrecisionService precision, IOutbox outbox, ApprovalNotifier approvals,
    ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SubmitPurchaseRequest, PurchaseRequestDecided>
{
    public async Task<PurchaseRequestDecided> Handle(SubmitPurchaseRequest request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var detail = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RequestErrors.NotFound();
        if (detail.Header.Status != PurchaseRequestStatus.Draft)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseRequestErrorCodes.NotEditable, "Doar o ciornă se trimite la aprobare.");
        }

        // Numarul se aloca la prima trimitere (A2 3.1); o retrimitere dupa returnare il pastreaza.
        var number = detail.Header.Number
            ?? (await numbers.NextAsync(companyId, PurchaseDocumentTypes.PurchaseRequest, detail.Header.DocDate, cancellationToken).ConfigureAwait(false)).Formatted;
        var (value, maxLine) = await RequestValues.OfAsync(precision, companyId, detail.Lines.Select(l => (l.Qty, l.EstimatedUnitPrice)), cancellationToken)
            .ConfigureAwait(false);
        var result = await store.SubmitAsync(companyId, request.Id, number, value, maxLine, detail.Header.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        if (result.Status == PurchaseRequestStatus.Approved)
        {
            await RequestEvents.ApprovedAsync(store, outbox, context, request.Id, cancellationToken).ConfigureAwait(false);
        }
        else if (result.Status == PurchaseRequestStatus.PendingApproval)
        {
            await approvals.NotifyAsync("PurchaseRequest", request.Id, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.PurchaseRequest", request.Id, new { number, result.RequiredLevel, result.Status });
        return result;
    }
}

internal static class RequestEvents
{
    public static async Task ApprovedAsync(IPurchaseRequestStore store, IOutbox outbox, ICurrentContext context, long id, CancellationToken ct)
    {
        var detail = (await store.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false))!;
        var h = detail.Header;
        await outbox.EnqueueAsync(new ReferatAprobat(h.Id, h.Number!, h.RequesterUserId, h.CostCenterId, h.ProjectId, h.EstimatedValueRon,
            [.. detail.Lines.Where(l => l.LineStatus == 1).Select(l => new ReferatAprobatLine(l.ItemVariantId, l.Description, l.ApprovedQty ?? l.Qty, l.WarehouseId, l.NeededBy))])
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct).ConfigureAwait(false);
    }
}

internal sealed class WithdrawPurchaseRequestHandler(IPurchaseRequestStore store, IPrecisionService precision, ICurrentContext context)
    : ICommandHandler<WithdrawPurchaseRequest, PurchaseRequestDecided>
{
    public async Task<PurchaseRequestDecided> Handle(WithdrawPurchaseRequest request, CancellationToken cancellationToken) =>
        await RequestValues.RefreshAsync(store, precision, context.CompanyId,
            await store.WithdrawAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
}

internal sealed class DecidePurchaseRequestValidator : AbstractValidator<DecidePurchaseRequest>
{
    public DecidePurchaseRequestValidator()
    {
        RuleFor(x => x.Decision).IsInEnum();
        RuleFor(x => x.Comment).NotEmpty().When(x => x.Decision != ApprovalDecision.Approved).WithMessage("Returnarea și respingerea cer un comentariu.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Reason).NotEmpty().When(l => l.Reject || l.ApprovedQty is not null).WithMessage("Linia schimbată de aprobator are motiv.");
            line.RuleFor(l => l.ApprovedQty).GreaterThanOrEqualTo(0m).When(l => l.ApprovedQty is not null).WithErrorCode(PurchaseRequestErrorCodes.ApprovedQtyInvalid);
        });
    }
}

internal sealed class DecidePurchaseRequestHandler(IPurchaseRequestStore store, IPrecisionService precision, IOutbox outbox, ApprovalNotifier approvals, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DecidePurchaseRequest, PurchaseRequestDecided>
{
    public async Task<PurchaseRequestDecided> Handle(DecidePurchaseRequest request, CancellationToken cancellationToken)
    {
        var changes = request.Decision == ApprovalDecision.Approved && request.Lines is { Count: > 0 } lines
            ? System.Text.Json.JsonSerializer.Serialize(lines.Select(l => new { l.LineId, l.ApprovedQty, l.Reject, l.Reason }))
            : null;
        var result = await store.DecideAsync(context.CompanyId, request.Id, context.UserId, request.Decision, request.Comment?.Trim(), changes, cancellationToken)
            .ConfigureAwait(false);
        result = await RequestValues.RefreshAsync(store, precision, context.CompanyId, result, cancellationToken).ConfigureAwait(false);
        if (result.Status == PurchaseRequestStatus.Approved)
        {
            await RequestEvents.ApprovedAsync(store, outbox, context, request.Id, cancellationToken).ConfigureAwait(false);
        }
        else if (result.Status == PurchaseRequestStatus.Rejected)
        {
            var h = (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))!.Header;
            await outbox.EnqueueAsync(new ReferatRespins(h.Id, h.Number!, h.RequesterUserId, result.CurrentLevel, request.Comment)
            {
                CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            }, cancellationToken).ConfigureAwait(false);
        }
        else if (result.Status == PurchaseRequestStatus.PendingApproval && request.Decision == ApprovalDecision.Approved)
        {
            await approvals.NotifyAsync("PurchaseRequest", request.Id, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.PurchaseRequest", request.Id, new { request.Decision, request.Comment, Lines = request.Lines?.Count ?? 0, result.Status });
        return result;
    }
}

internal sealed class CancelPurchaseRequestHandler(IPurchaseRequestStore store, ICurrentContext context) : ICommandHandler<CancelPurchaseRequest, PurchaseRequestDecided>
{
    public Task<PurchaseRequestDecided> Handle(CancelPurchaseRequest request, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(request.Reason)
            ? throw new ErpException(ErpErrorKind.Validation, PurchaseRequestErrorCodes.FieldRequired, "Anularea cere un motiv.")
            : store.CancelAsync(context.CompanyId, request.Id, request.Reason.Trim(), context.UserId, cancellationToken);
}

internal sealed class ClosePurchaseRequestLineHandler(IPurchaseRequestStore store, IDocumentLinkService links, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ClosePurchaseRequestLine, PurchaseRequestStatus>
{
    public async Task<PurchaseRequestStatus> Handle(ClosePurchaseRequestLine request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ErpException(ErpErrorKind.Validation, PurchaseRequestErrorCodes.FieldRequired, "Închiderea liniei cere un motiv.");
        }

        var detail = await store.GetAsync(context.CompanyId, request.RequestId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Referatul nu există.");
        if (detail.Header.Status != PurchaseRequestStatus.Approved)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseRequestErrorCodes.NotEditable, "Se închide restul unei linii doar pe un referat aprobat.");
        }

        var line = detail.Lines.SingleOrDefault(l => l.Id == request.LineId && l.LineStatus == 1)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Linia nu există în referat sau a fost respinsă la aprobare.");
        var key = new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.PurchaseRequest, request.RequestId, line.Id, PurchaseConsumptionGroups.Need);
        var available = (await links.GetAvailableAsync([key], cancellationToken).ConfigureAwait(false)).Single().Available;
        if (available <= 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, PurchaseRequestErrorCodes.NotEditable, "Linia nu mai are rest de închis (e preluată în necesar sau închisă).");
        }

        var reason = request.Reason.Trim();
        await links.CloseLineAsync(key, available, reason, cancellationToken).ConfigureAwait(false);
        var status = await store.RefreshClosedAsync(context.CompanyId, request.RequestId, reason, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseRequest", request.RequestId, new { request.LineId, ClosedQtyBase = available, Reason = reason, Status = status.ToString() });
        return status;
    }
}
