using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Reports;

/// <summary>Un interval de vechime: de la FromDays la ToDays (ultimul deschis), cu procentul de depreciere propus.</summary>
public sealed record AgingBucketDto(short FromDays, short? ToDays, decimal DepreciationPct);

public sealed record AgingBucketInput(short FromDays, decimal DepreciationPct);

/// <summary>Cantitatea si valoarea unei chei intr-un interval de vechime.</summary>
public sealed record StockAgingBucketDto(short FromDays, string Qty, string? Value);

/// <summary>O cheie a vechimii stocului (macheta s7-02): stocul, intervalele, cea mai veche intrare, ultima iesire, „fara miscare”, deprecierea propusa.</summary>
public sealed record StockAgingRowDto(int WarehouseId, string WarehouseCode, string WarehouseName, int ItemVariantId, string VariantCode, string VariantName,
    string? BaseUomCode, int? LotId, string? LotCode, ValuationMethod? ValuationMethod, string Qty, string? Value, IReadOnlyList<StockAgingBucketDto> Buckets,
    DateOnly? OldestDate, DateOnly? LastIssueDate, bool IsNoMovement, string? ProposedDepreciation);

public sealed record StockAgingDto(DateOnly AtDate, short NoMovementDays, IReadOnlyList<AgingBucketDto> Buckets, IReadOnlyList<StockAgingRowDto> Rows);

public sealed record StockAgingKey(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int ItemVariantId, string VariantCode,
    string VariantName, string? BaseUomCode, int? LotId, string? LotCode, byte? ValuationMethod, decimal Qty, decimal Value, DateTime? OldestDate,
    DateTime? LastIssueDate, bool IsNoMovement);

public sealed record StockAgingPiece(int WarehouseId, int ItemVariantId, int? LotId, short FromDays, decimal Qty, decimal Value);

public sealed record StockAgingData(IReadOnlyList<AgingBucketDto> Buckets, IReadOnlyList<StockAgingKey> Keys, IReadOnlyList<StockAgingPiece> Pieces);

/// <summary>Propunerea de depreciere din vechime (ciorna, aprobata, anulata) cu liniile ei.</summary>
public sealed record DepreciationProposalDto(int Id, string Number, int WarehouseId, string WarehouseCode, string WarehouseName, DateOnly AtDate, byte Status,
    string TotalValue, string TotalDepreciation, string? CreatedByName, DateTime CreatedAt, string? DecidedByName, DateTime? DecidedAt, byte[] RowVersion,
    IReadOnlyList<DepreciationProposalLineDto> Lines);

public sealed record DepreciationProposalLineDto(long Id, int ItemVariantId, string VariantCode, string VariantName, int? LotId, string? LotCode, short FromDays,
    string Qty, string Value, string Percent, string Amount, string Reason);

public sealed record DepreciationProposalHead(int Id, string Number, int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId,
    DateTime AtDate, byte Status, decimal TotalValue, decimal TotalDepreciation, string? CreatedByName, DateTime CreatedAt, string? DecidedByName,
    DateTime? DecidedAt, byte[] RowVersion);

public sealed record DepreciationProposalLineRow(long Id, int ItemVariantId, string VariantCode, string VariantName, int? LotId, string? LotCode, short FromDays,
    decimal Qty, decimal Value, decimal Percent, decimal Amount, string Reason);

public sealed record DepreciationProposalLineInput(int ItemVariantId, int? LotId, short FromDays, decimal Qty, decimal Value, decimal Percent, decimal Amount,
    string Reason);

/// <summary>Un SKU sub minim pe o gestiune (macheta s7-02): stocul, disponibilul de azi, cel mai mic disponibil proiectat, minimul, maximul, propunerea.</summary>
public sealed record StockBelowMinRowDto(int WarehouseId, string WarehouseCode, string WarehouseName, int ItemVariantId, string VariantCode, string VariantName,
    string? BaseUomCode, string OnHand, string Available, string LowestProjected, string MinQty, string? MaxQty, string ProposedQty, DateOnly NeededDate);

public sealed record StockBelowMinCandidate(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int ItemVariantId,
    string VariantCode, string VariantName, string? BaseUomCode, decimal OnHand, decimal MinQty, decimal? MaxQty);

/// <summary>Un rand al rotatiei stocului (pe SKU, grupa sau gestiune): stocul mediu, consumul la cost, numarul de rotatii si zilele de stoc.</summary>
public sealed record StockRotationRowDto(int? Id, string Code, string Name, string? BaseUomCode, string? AverageQty, string? ConsumedQty, string OpeningValue,
    string ClosingValue, string AverageValue, string ConsumedValue, string? Rotations, string? DaysOfStock);

public sealed record StockRotationSource(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int ItemVariantId,
    string VariantCode, string VariantName, string? BaseUomCode, int? ItemGroupId, string? GroupCode, string? GroupName, decimal OpeningQty,
    decimal OpeningValue, decimal ClosingQty, decimal ClosingValue, decimal ConsumedQty, decimal ConsumedValue);

/// <summary>
/// Accesul la date al vechimii, deprecierii, stocului sub minim si rotatiei (inv.usp_StockAging_Report, inv.usp_AgingBucket_*,
/// inv.usp_DepreciationProposal_*, inv.usp_StockBelowMin_Report, inv.usp_StockRotation_Report).
/// </summary>
public interface IStockAnalysisStore
{
    Task<StockAgingData> AgingAsync(int companyId, DateOnly atDate, int? warehouseId, int? itemVariantId, short? noMovementDays, CancellationToken ct);

    Task<short> NoMovementDaysAsync(int companyId, CancellationToken ct);

    Task<IReadOnlyList<AgingBucketDto>> BucketsAsync(int companyId, CancellationToken ct);

    Task<IReadOnlyList<AgingBucketDto>> SaveBucketsAsync(int companyId, IReadOnlyList<AgingBucketInput> buckets, int userId, CancellationToken ct);

    Task<int> CreateProposalAsync(int companyId, int warehouseId, DateOnly atDate, IReadOnlyList<DepreciationProposalLineInput> lines, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<DepreciationProposalHead>> ProposalsAsync(int companyId, int? warehouseId, byte? status, CancellationToken ct);

    Task<(DepreciationProposalHead? Head, IReadOnlyList<DepreciationProposalLineRow> Lines)> ProposalAsync(int companyId, int id, CancellationToken ct);

    Task DecideProposalAsync(int companyId, int id, bool approve, byte[] rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<StockBelowMinCandidate>> BelowMinAsync(int companyId, int? warehouseId, int? itemVariantId, CancellationToken ct);

    Task<IReadOnlyList<StockRotationSource>> RotationAsync(int companyId, DateOnly from, DateOnly to, int? warehouseId, CancellationToken ct);
}

/// <summary>Vechimea stocului curent (S7 3.4); valorile si deprecierea doar cu Inv.Report.ViewValue pe gestiune.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
public sealed record GetStockAging(int? WarehouseId = null, int? ItemVariantId = null, bool NoMovementOnly = false, short? NoMovementDays = null)
    : IQuery<StockAgingDto>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
public sealed record GetAgingBuckets : IQuery<IReadOnlyList<AgingBucketDto>>;

/// <summary>Intervalele de vechime ale firmei cu procentele de depreciere (S7 3.4, 3.8): primul de la 0 zile, cel mult 10 (54809).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
[Audited("Inv.AgingBucket.Save")]
public sealed record SaveAgingBuckets(IReadOnlyList<AgingBucketInput> Buckets) : ICommand<IReadOnlyList<AgingBucketDto>>;

/// <summary>Propunerea de depreciere a unei gestiuni din vechimea de azi (intervalele cu procent); inlocuieste ciorna anterioara a gestiunii.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportViewValue)]
[Audited("Inv.Depreciation.Propose")]
public sealed record CreateDepreciationProposal(int WarehouseId) : ICommand<DepreciationProposalDto>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportViewValue)]
public sealed record GetDepreciationProposals(int? WarehouseId = null, byte? Status = null) : IQuery<IReadOnlyList<DepreciationProposalDto>>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportViewValue)]
public sealed record GetDepreciationProposal(int Id) : IQuery<DepreciationProposalDto>;

/// <summary>Aprobarea propunerii de depreciere (Directorul economic): o trimite la C2 prin PropunereDepreciere; Stocurile nu fac nota (S7 3.4).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.DepreciationApprove)]
[Audited("Inv.Depreciation.Approve")]
public sealed record ApproveDepreciationProposal(int Id, byte[] RowVersion) : ICommand<DepreciationProposalDto>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.DepreciationApprove)]
[Audited("Inv.Depreciation.Cancel")]
public sealed record CancelDepreciationProposal(int Id, byte[] RowVersion) : ICommand<DepreciationProposalDto>;

/// <summary>Stocul sub minim (S7 3.5): disponibilul proiectat (S5) pe orizontul de Days zile, cantitatea propusa pana la maxim.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
public sealed record GetStockBelowMin(int? WarehouseId = null, int? ItemVariantId = null, int Days = 14) : IQuery<IReadOnlyList<StockBelowMinRowDto>>;

/// <summary>Trimiterea propunerii de aprovizionare la Achizitii (PropunereAprovizionare); Achizitiile decid comanda (S7 3.5).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
[Audited("Inv.Replenishment.Send")]
public sealed record SendReplenishmentProposal(IReadOnlyList<ReplenishmentProposalInput> Lines) : ICommand<int>;

public sealed record ReplenishmentProposalInput(int WarehouseId, int ItemVariantId, string Qty, DateOnly NeededDate);

/// <summary>Rotatia stocului pe perioada (S7 3.1): GroupBy 1 SKU, 2 grupa articolului, 3 gestiune.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportViewValue)]
public sealed record GetStockRotation(DateOnly From, DateOnly To, byte GroupBy = 1, int? WarehouseId = null) : IQuery<IReadOnlyList<StockRotationRowDto>>;

internal sealed class SaveAgingBucketsValidator : AbstractValidator<SaveAgingBuckets>
{
    public SaveAgingBucketsValidator()
    {
        RuleFor(x => x.Buckets).NotEmpty().Must(b => b.Count <= 10).WithMessage("Între 1 și 10 intervale de vechime.")
            .Must(b => b.Any(x => x.FromDays == 0)).WithMessage("Primul interval începe de la 0 zile.")
            .Must(b => b.Select(x => x.FromDays).Distinct().Count() == b.Count).WithMessage("Intervalele nu se repetă.");
        RuleForEach(x => x.Buckets).ChildRules(b =>
        {
            b.RuleFor(x => x.FromDays).GreaterThanOrEqualTo((short)0);
            b.RuleFor(x => x.DepreciationPct).InclusiveBetween(0m, 100m).WithMessage("Procentul de depreciere este între 0 și 100.");
        });
    }
}

internal sealed class GetStockBelowMinValidator : AbstractValidator<GetStockBelowMin>
{
    public GetStockBelowMinValidator() =>
        RuleFor(x => x.Days).InclusiveBetween(1, Reservations.ProjectedAvailabilityService.MaxDays).WithMessage("Orizontul este între 1 și 366 de zile.");
}

internal sealed class SendReplenishmentProposalValidator : AbstractValidator<SendReplenishmentProposal>
{
    public SendReplenishmentProposalValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().Must(l => l.Count <= 1000).WithMessage("Între 1 și 1000 de linii.");
        RuleForEach(x => x.Lines).ChildRules(l =>
            l.RuleFor(x => x.Qty).Must(q => Quantity.ParseOptional(q) is > 0).WithMessage("Cantitatea propusă este pozitivă."));
    }
}

internal sealed class GetStockRotationValidator : AbstractValidator<GetStockRotation>
{
    public GetStockRotationValidator()
    {
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).WithMessage("Sfârșitul perioadei e după început.");
        RuleFor(x => x.GroupBy).InclusiveBetween((byte)1, (byte)3).WithMessage("Rotația este pe SKU, grupă sau gestiune.");
    }
}

/// <summary>Deprecierea propusa pe vechime (S5): valoarea transei × procentul ei, rotunjita cu precizia firmei (NET-14).</summary>
internal static class StockAgingRules
{
    public static decimal Depreciation(decimal value, decimal pct, PrecisionInfo amounts) => PrecisionRounding.Amount(value * pct / 100m, amounts);

    /// <summary>Stocul mediu valoric al perioadei, din valoarea de la inceput si de la sfarsit.</summary>
    public static decimal Average(decimal opening, decimal closing, PrecisionInfo amounts) => PrecisionRounding.Amount((opening + closing) / 2m, amounts);
}

internal sealed class StockAnalysisHandler(IStockAnalysisStore store, Reservations.ProjectedAvailabilityService projected, IOutbox outbox,
    IPrecisionService precision, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetStockAging, StockAgingDto>, IQueryHandler<GetAgingBuckets, IReadOnlyList<AgingBucketDto>>,
    ICommandHandler<SaveAgingBuckets, IReadOnlyList<AgingBucketDto>>, ICommandHandler<CreateDepreciationProposal, DepreciationProposalDto>,
    IQueryHandler<GetDepreciationProposals, IReadOnlyList<DepreciationProposalDto>>, IQueryHandler<GetDepreciationProposal, DepreciationProposalDto>,
    ICommandHandler<ApproveDepreciationProposal, DepreciationProposalDto>, ICommandHandler<CancelDepreciationProposal, DepreciationProposalDto>,
    IQueryHandler<GetStockBelowMin, IReadOnlyList<StockBelowMinRowDto>>, ICommandHandler<SendReplenishmentProposal, int>,
    IQueryHandler<GetStockRotation, IReadOnlyList<StockRotationRowDto>>
{
    private bool Can(string permission, int warehouseDimensionId) =>
        context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, warehouseDimensionId));

    private static string F(decimal value) => Quantity.Format(value);

    private static string Reason(AgingBucketDto bucket) =>
        bucket.ToDays is { } to ? $"Vechime {bucket.FromDays}–{to} zile" : $"Vechime peste {bucket.FromDays - 1} zile";

    public async Task<StockAgingDto> Handle(GetStockAging request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var days = request.NoMovementDays ?? await store.NoMovementDaysAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var data = await store.AgingAsync(context.CompanyId, today, request.WarehouseId, request.ItemVariantId, days, cancellationToken).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var pct = data.Buckets.ToDictionary(b => b.FromDays, b => b.DepreciationPct);
        var pieces = data.Pieces.ToLookup(p => (p.WarehouseId, p.ItemVariantId, p.LotId));
        var rows = data.Keys
            .Where(k => (!request.NoMovementOnly || k.IsNoMovement) && Can(InventoryPermissions.ReportView, k.WarehouseDimensionId))
            .Select(k =>
            {
                var show = Can(InventoryPermissions.ReportViewValue, k.WarehouseDimensionId);
                var own = pieces[(k.WarehouseId, k.ItemVariantId, k.LotId)].OrderBy(p => p.FromDays).ToList();
                var depreciation = own.Sum(p => StockAgingRules.Depreciation(p.Value, pct.GetValueOrDefault(p.FromDays), amounts));
                return new StockAgingRowDto(k.WarehouseId, k.WarehouseCode, k.WarehouseName, k.ItemVariantId, k.VariantCode, k.VariantName, k.BaseUomCode,
                    k.LotId, k.LotCode, (ValuationMethod?)k.ValuationMethod, F(k.Qty), show ? F(k.Value) : null,
                    own.Select(p => new StockAgingBucketDto(p.FromDays, F(p.Qty), show ? F(p.Value) : null)).ToList(),
                    k.OldestDate is { } o ? DateOnly.FromDateTime(o) : null, k.LastIssueDate is { } l ? DateOnly.FromDateTime(l) : null, k.IsNoMovement,
                    show ? F(depreciation) : null);
            })
            .ToList();
        return new StockAgingDto(today, days, data.Buckets, rows);
    }

    public Task<IReadOnlyList<AgingBucketDto>> Handle(GetAgingBuckets request, CancellationToken cancellationToken) =>
        store.BucketsAsync(context.CompanyId, cancellationToken);

    public Task<IReadOnlyList<AgingBucketDto>> Handle(SaveAgingBuckets request, CancellationToken cancellationToken) =>
        store.SaveBucketsAsync(context.CompanyId, request.Buckets, context.UserId, cancellationToken);

    public async Task<DepreciationProposalDto> Handle(CreateDepreciationProposal request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var data = await store.AgingAsync(context.CompanyId, today, request.WarehouseId, null, null, cancellationToken).ConfigureAwait(false);
        var key = data.Keys.FirstOrDefault();
        if (key is not null && !Can(InventoryPermissions.ReportViewValue, key.WarehouseDimensionId))
        {
            throw ErpException.NotFound(InventoryErrorCodes.WarehouseNotFound, "Gestiunea nu există în firma curentă sau în gestiunile dumneavoastră.");
        }

        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var buckets = data.Buckets.Where(b => b.DepreciationPct > 0).ToDictionary(b => b.FromDays);
        var lines = data.Pieces
            .Where(p => buckets.ContainsKey(p.FromDays) && p.Qty > 0 && p.Value > 0)
            .Select(p =>
            {
                var b = buckets[p.FromDays];
                return new DepreciationProposalLineInput(p.ItemVariantId, p.LotId, p.FromDays, p.Qty, p.Value, b.DepreciationPct,
                    StockAgingRules.Depreciation(p.Value, b.DepreciationPct, amounts), Reason(b));
            })
            .ToList();
        var id = await store.CreateProposalAsync(context.CompanyId, request.WarehouseId, today, lines, context.UserId, cancellationToken).ConfigureAwait(false);
        return await LoadAsync(id, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DepreciationProposalDto> LoadAsync(int id, CancellationToken ct)
    {
        var (head, lines) = await store.ProposalAsync(context.CompanyId, id, ct).ConfigureAwait(false);
        if (head is null || !Can(InventoryPermissions.ReportViewValue, head.WarehouseDimensionId))
        {
            throw ErpException.NotFound(InventoryErrorCodes.WarehouseNotFound, "Propunerea de depreciere nu există în firma curentă sau în gestiunile dumneavoastră.");
        }

        return Map(head, lines);
    }

    private static DepreciationProposalDto Map(DepreciationProposalHead h, IReadOnlyList<DepreciationProposalLineRow> lines) =>
        new(h.Id, h.Number, h.WarehouseId, h.WarehouseCode, h.WarehouseName, DateOnly.FromDateTime(h.AtDate), h.Status, F(h.TotalValue), F(h.TotalDepreciation),
            h.CreatedByName, h.CreatedAt, h.DecidedByName, h.DecidedAt, h.RowVersion,
            lines.Select(l => new DepreciationProposalLineDto(l.Id, l.ItemVariantId, l.VariantCode, l.VariantName, l.LotId, l.LotCode, l.FromDays, F(l.Qty),
                F(l.Value), F(l.Percent), F(l.Amount), l.Reason)).ToList());

    public async Task<IReadOnlyList<DepreciationProposalDto>> Handle(GetDepreciationProposals request, CancellationToken cancellationToken) =>
        (await store.ProposalsAsync(context.CompanyId, request.WarehouseId, request.Status, cancellationToken).ConfigureAwait(false))
        .Where(h => Can(InventoryPermissions.ReportViewValue, h.WarehouseDimensionId))
        .Select(h => Map(h, []))
        .ToList();

    public Task<DepreciationProposalDto> Handle(GetDepreciationProposal request, CancellationToken cancellationToken) => LoadAsync(request.Id, cancellationToken);

    public async Task<DepreciationProposalDto> Handle(ApproveDepreciationProposal request, CancellationToken cancellationToken)
    {
        var current = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        await store.DecideProposalAsync(context.CompanyId, request.Id, true, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        var (_, lines) = await store.ProposalAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new PropunereDepreciere(2, current.Id, current.Number, current.WarehouseId,
            lines.Select(l => new DepreciationProposalLine(l.ItemVariantId, l.VariantCode, l.LotId, l.LotCode, null, l.Qty, l.Value, l.Percent, l.Reason))
                .ToList()) { CompanyId = context.CompanyId }, cancellationToken).ConfigureAwait(false);
        return await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DepreciationProposalDto> Handle(CancelDepreciationProposal request, CancellationToken cancellationToken)
    {
        await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        await store.DecideProposalAsync(context.CompanyId, request.Id, false, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        return await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StockBelowMinRowDto>> Handle(GetStockBelowMin request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var result = new List<StockBelowMinRowDto>();
        foreach (var c in await store.BelowMinAsync(context.CompanyId, request.WarehouseId, request.ItemVariantId, cancellationToken).ConfigureAwait(false))
        {
            if (!Can(InventoryPermissions.ReportView, c.WarehouseDimensionId))
            {
                continue;
            }

            var calc = await projected.CalculateAsync(context.CompanyId, c.WarehouseId, null, c.ItemVariantId, today, request.Days, cancellationToken)
                .ConfigureAwait(false);
            var lowest = calc.Days.Count == 0 ? calc.Available : Math.Min(calc.Available, calc.Days.Min(d => d.Projected));
            if (lowest >= c.MinQty)
            {
                continue;
            }

            var needed = calc.Available < c.MinQty ? today : calc.Days.Where(d => d.Projected < c.MinQty).Select(d => d.Day).DefaultIfEmpty(today).First();
            result.Add(new StockBelowMinRowDto(c.WarehouseId, c.WarehouseCode, c.WarehouseName, c.ItemVariantId, c.VariantCode, c.VariantName, c.BaseUomCode,
                F(c.OnHand), F(calc.Available), F(lowest), F(c.MinQty), c.MaxQty is { } max ? F(max) : null, F((c.MaxQty ?? c.MinQty) - lowest), needed));
        }

        return result;
    }

    public async Task<int> Handle(SendReplenishmentProposal request, CancellationToken cancellationToken)
    {
        var lines = request.Lines.Select(l => new ReplenishmentProposalLine(l.WarehouseId, l.ItemVariantId, Quantity.ParseOptional(l.Qty)!.Value, l.NeededDate))
            .ToList();
        await outbox.EnqueueAsync(new PropunereAprovizionare(lines) { CompanyId = context.CompanyId }, cancellationToken).ConfigureAwait(false);
        return lines.Count;
    }

    public async Task<IReadOnlyList<StockRotationRowDto>> Handle(GetStockRotation request, CancellationToken cancellationToken)
    {
        var periodDays = request.To.DayNumber - request.From.DayNumber + 1;
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var rows = (await store.RotationAsync(context.CompanyId, request.From, request.To, request.WarehouseId, cancellationToken).ConfigureAwait(false))
            .Where(r => Can(InventoryPermissions.ReportViewValue, r.WarehouseDimensionId))
            .ToList();
        var groups = request.GroupBy switch
        {
            2 => rows.GroupBy(r => (Id: r.ItemGroupId, Code: r.GroupCode ?? "—", Name: r.GroupName ?? "Fără grupă", Uom: (string?)null)),
            3 => rows.GroupBy(r => (Id: (int?)r.WarehouseId, Code: r.WarehouseCode, Name: r.WarehouseName, Uom: (string?)null)),
            _ => rows.GroupBy(r => (Id: (int?)r.ItemVariantId, Code: r.VariantCode, Name: r.VariantName, Uom: r.BaseUomCode)),
        };
        return groups.Select(g =>
        {
            var bySku = request.GroupBy == 1;
            var opening = g.Sum(r => r.OpeningValue);
            var closing = g.Sum(r => r.ClosingValue);
            var average = StockAgingRules.Average(opening, closing, amounts);
            var consumed = g.Sum(r => r.ConsumedValue);
            var rotations = average > 0 && consumed > 0 ? Indicator.Round(consumed / average, 2) : (decimal?)null;
            var daysOfStock = consumed > 0 ? Indicator.Round(average * periodDays / consumed, 1) : (decimal?)null;
            return new StockRotationRowDto(g.Key.Id, g.Key.Code, g.Key.Name, g.Key.Uom,
                bySku ? F(PrecisionRounding.Stored((g.Sum(r => r.OpeningQty) + g.Sum(r => r.ClosingQty)) / 2m)) : null, bySku ? F(g.Sum(r => r.ConsumedQty)) : null,
                F(opening), F(closing), F(average), F(consumed), rotations is { } x ? F(x) : null, daysOfStock is { } d ? F(d) : null);
        })
        .OrderBy(r => r.Code, StringComparer.Ordinal)
        .ToList();
    }
}
