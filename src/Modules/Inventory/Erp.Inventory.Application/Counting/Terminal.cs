using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Counting;

/// <summary>
/// O numarare trimisa de terminal sau WMS (S6 6): codul scanat (GS1-128 / DataMatrix, cod de bare sau CKU) sau varianta (cu lotul si termenul),
/// seria, UM, cantitatea (implicit 1 bucata a UM scanate), zero confirmat, celula WMS, runda si ClientLineId (idempotenta).
/// </summary>
public sealed record TerminalCountLine(string ClientLineId, byte Round = 1, string? Code = null, int? ItemVariantId = null, int? LotId = null,
    string? LotCode = null, DateOnly? ExpiryDate = null, bool ConfirmNewExpiry = false, string? SerialNo = null, int? UomId = null, string? Qty = null,
    bool IsZeroConfirmed = false, string? BinCode = null);

public sealed record TerminalLinesRecorded(int Recorded, int Replayed, IReadOnlyList<CountLineRecorded> Lines);

/// <summary>Lista unui terminal: inventarul, lista si liniile ei (fara scriptic la numararea oarba, fara Inv.Count.ViewBook).</summary>
public sealed record TerminalListDto(long InventoryCountId, Guid Uid, string Number, string WarehouseCode, InventoryCountStatus Status, bool IsBlind,
    int ListNo, string ListName, byte ListStatus, IReadOnlyList<InventoryListLineDto> Lines);

/// <summary>Un cod scanat rezolvat: articolul, varianta (cand e unica sau din CKU), UM codului de bare, lotul (CKU).</summary>
public sealed record ResolvedCode(string Code, int ItemId, int? ItemVariantId, int? UomId, int? LotId);

/// <summary>Accesul la date al terminalelor si al rapoartelor inventarului.</summary>
public interface IInventoryTerminalStore
{
    Task<long?> FindByUidAsync(int companyId, Guid uid, CancellationToken ct);

    Task<IReadOnlyList<ResolvedCode>> ResolveCodesAsync(int companyId, IReadOnlyCollection<string> codes, CancellationToken ct);

    Task<IReadOnlyList<InventoryStatusRowDto>> StatusReportAsync(int companyId, int year, CancellationToken ct);

    Task<IReadOnlyList<StockAccuracyRowDto>> AccuracyAsync(int companyId, DateOnly from, DateOnly to, int? warehouseId, CancellationToken ct);
}

[Module(InventoryModule.Code)]
[AuthenticatedUser]
public sealed record GetTerminalList(Guid Uid, int ListNo) : IQuery<TerminalListDto>;

/// <summary>Una sau mai multe numarari pe o lista (S6 6), atomic: o linie gresita refuza tot lotul, cu ClientLineId in mesaj; retrimiterea nu dubleaza.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountEnter)]
public sealed record RecordTerminalLines(Guid Uid, int ListNo, IReadOnlyList<TerminalCountLine> Lines) : ICommand<TerminalLinesRecorded>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountEnter)]
public sealed record CloseTerminalList(Guid Uid, int ListNo) : ICommand<bool>;

internal sealed class RecordTerminalLinesValidator : AbstractValidator<RecordTerminalLines>
{
    public const int MaxLines = 1000;

    public RecordTerminalLinesValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Trimiteți cel puțin o numărare.")
            .Must(l => l.Count <= MaxLines).WithMessage($"Cel mult {MaxLines} numărări într-o cerere.")
            .Must(l => l.Select(x => x.ClientLineId).Distinct(StringComparer.Ordinal).Count() == l.Count).WithMessage("ClientLineId se repetă în cerere.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ClientLineId).NotEmpty().MaximumLength(64).WithMessage("Fiecare numărare are ClientLineId (cel mult 64 de caractere).");
            line.RuleFor(l => l.Round).InclusiveBetween((byte)1, (byte)3).WithMessage("Runda e 1, 2 sau 3.");
            line.RuleFor(l => l).Must(l => !string.IsNullOrWhiteSpace(l.Code) || l.ItemVariantId is not null)
                .WithMessage("Numărarea are codul scanat sau articolul.");
            line.RuleFor(l => l.Qty).Must(Quantity.IsValidOptional).WithMessage("Cantitatea e un număr pozitiv sau zero.");
            line.RuleFor(l => l.Code).MaximumLength(200);
        });
    }
}

internal sealed class InventoryTerminalHandler(IInventoryTerminalStore terminals, IInventoryCountStore counts, IGs1BarcodeParser gs1, ICurrentContext context)
    : IQueryHandler<GetTerminalList, TerminalListDto>, ICommandHandler<RecordTerminalLines, TerminalLinesRecorded>, ICommandHandler<CloseTerminalList, bool>
{
    private static ErpException NotFound() => ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă sau în gestiunile dumneavoastră.");

    private bool CanSee(string permission, InventoryCountDto count) =>
        context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, count.WarehouseDimensionId));

    private async Task<InventoryCountDto> EnsureAsync(Guid uid, Func<InventoryCountDto, bool> allowed, CancellationToken ct) =>
        await terminals.FindByUidAsync(context.CompanyId, uid, ct).ConfigureAwait(false) is { } id
            && await counts.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) is { } count && allowed(count)
            ? count
            : throw NotFound();

    public async Task<TerminalListDto> Handle(GetTerminalList request, CancellationToken cancellationToken)
    {
        var count = await EnsureAsync(request.Uid, c => CanSee(InventoryPermissions.CountView, c) || CanSee(InventoryPermissions.CountEnter, c), cancellationToken)
            .ConfigureAwait(false);
        var list = count.Lists.FirstOrDefault(l => l.ListNo == request.ListNo)
            ?? throw ErpException.NotFound("INV_COUNT_LIST_NOT_FOUND", $"Inventarul {count.Number} nu are lista {request.ListNo}.");
        var lines = await counts.ListLinesAsync(context.CompanyId, count.Id, request.ListNo, CanSee(InventoryPermissions.CountViewBook, count), cancellationToken)
            .ConfigureAwait(false);
        return new TerminalListDto(count.Id, count.Uid, count.Number, count.WarehouseCode, count.Status, count.IsBlind, list.ListNo, list.Name, list.Status, lines);
    }

    public async Task<TerminalLinesRecorded> Handle(RecordTerminalLines request, CancellationToken cancellationToken)
    {
        var count = await EnsureAsync(request.Uid, c => CanSee(InventoryPermissions.CountEnter, c), cancellationToken).ConfigureAwait(false);
        var scans = request.Lines.Select(l => (Line: l, Scan: Scan(l.Code))).ToList();
        var candidates = scans.SelectMany(s => s.Scan.Codes).Distinct(StringComparer.Ordinal).ToList();
        var resolved = candidates.Count == 0
            ? new Dictionary<string, ResolvedCode>(StringComparer.Ordinal)
            : (await terminals.ResolveCodesAsync(context.CompanyId, candidates, cancellationToken).ConfigureAwait(false))
                .GroupBy(r => r.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var recorded = new List<CountLineRecorded>(request.Lines.Count);
        foreach (var (line, scan) in scans)
        {
            var input = Input(count.Id, request.ListNo, line, scan, resolved);
            try
            {
                recorded.Add(await counts.RecordAsync(context.CompanyId, input, context.UserId, cancellationToken).ConfigureAwait(false));
            }
            catch (ErpException e)
            {
                throw new ErpException(e.Kind, e.Code, $"Linia {line.ClientLineId}: {e.Message}", e);
            }
        }

        return new TerminalLinesRecorded(recorded.Count(r => !r.Replayed), recorded.Count(r => r.Replayed), recorded);
    }

    public async Task<bool> Handle(CloseTerminalList request, CancellationToken cancellationToken)
    {
        var count = await EnsureAsync(request.Uid, c => CanSee(InventoryPermissions.CountEnter, c), cancellationToken).ConfigureAwait(false);
        await counts.CloseListAsync(context.CompanyId, count.Id, request.ListNo, false, context.UserId, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Un cod scanat: GS1 (GTIN, lot, termen, serie, cantitate) sau un cod simplu (cod de bare, CKU); GTIN-14 se cauta si fara zeroul initial.</summary>
    private Gs1Scan Scan(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return new Gs1Scan([], null, null, null, null, null);
        }

        var trimmed = code.Trim();
        var parsed = gs1.Parse(trimmed);
        if (parsed.Gtin is { } gtin && parsed.Errors.Count == 0)
        {
            var codes = gtin.StartsWith('0') ? new[] { gtin, gtin[1..] } : [gtin];
            return new Gs1Scan(codes, gtin, parsed.LotCode, parsed.ExpiryDate, parsed.SerialNo, parsed.Quantity);
        }

        return new Gs1Scan([trimmed], null, null, null, null, null);
    }

    private static CountLineInput Input(long countId, int listNo, TerminalCountLine line, Gs1Scan scan, IReadOnlyDictionary<string, ResolvedCode> resolved)
    {
        var code = scan.Codes.Select(c => resolved.GetValueOrDefault(c)).FirstOrDefault(r => r is not null);
        if (!string.IsNullOrWhiteSpace(line.Code) && line.ItemVariantId is null && code is null)
        {
            throw ErpException.NotFound("INV_COUNT_CODE_UNKNOWN", $"Linia {line.ClientLineId}: codul {line.Code} nu e al niciunui articol sau lot.");
        }

        var variant = line.ItemVariantId ?? code?.ItemVariantId
            ?? throw new ErpException(ErpErrorKind.Validation, "INV_COUNT_CODE_AMBIGUOUS",
                $"Linia {line.ClientLineId}: codul {line.Code} aparține unui articol cu mai multe variante; alegeți varianta.");
        var qty = Quantity.ParseOptional(line.Qty) ?? scan.Quantity ?? (line.IsZeroConfirmed ? 0 : 1);
        return new CountLineInput(countId, listNo, line.ClientLineId.Trim(), line.Round, variant, line.LotId ?? code?.LotId,
            Clean(line.LotCode) ?? scan.LotCode, line.ExpiryDate ?? scan.ExpiryDate, line.ConfirmNewExpiry, null, Clean(line.SerialNo) ?? scan.SerialNo,
            line.UomId ?? code?.UomId, qty, line.IsZeroConfirmed, Clean(line.BinCode));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record Gs1Scan(IReadOnlyList<string> Codes, string? Gtin, string? LotCode, DateOnly? ExpiryDate, string? SerialNo, decimal? Quantity);
}
