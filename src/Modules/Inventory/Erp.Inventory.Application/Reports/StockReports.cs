using System.Text.Json.Serialization;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Reports;

/// <summary>Stocul unei chei la o data (macheta s7-07); valorile doar cu Inv.Report.ViewValue, altfel null.</summary>
public sealed record StockAtDateRowDto(int WarehouseId, string WarehouseCode, string WarehouseName, int ItemVariantId, string VariantCode, string VariantName,
    string? BaseUomCode, int? LotId, string? LotCode, DateOnly? ExpiryDate, ValuationMethod? ValuationMethod, string Qty, string? Value, string? UnitCost)
{
    [JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>Un rand al stocului pe interval sau al balantei de stocuri (machetele s7-01, s7-08): initial, intrari, iesiri, ajustari, final.</summary>
public sealed record StockIntervalRowDto(int WarehouseId, string WarehouseCode, string WarehouseName, int? ItemVariantId, string? VariantCode, string? VariantName,
    string? BaseUomCode, int? LotId, string? LotCode, string OpeningQty, string? OpeningValue, string InQty, string? InValue, string OutQty, string? OutValue,
    string? AdjustValue, string ClosingQty, string? ClosingValue)
{
    [JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>Un rand al fisei de magazie: miscarea (sau ajustarea de cost) cu documentul si stocul dupa ea.</summary>
public sealed record StockCardRowDto(long? MovementId, long? AdjustmentId, DateOnly Date, string MovementTypeCode, string? SourceModule, string? SourceDocumentType,
    long? SourceDocumentId, string? SourceDocumentNumber, string? PartnerName, string? CounterWarehouseCode, string? LotCode, string? SerialNo, string QtyIn,
    string QtyOut, string? UnitCost, string? Value, string BalanceQty, string? BalanceValue);

/// <summary>Fisa de magazie (formularul 14-3-8; macheta s7-09): soldul initial, miscarile si soldul final.</summary>
public sealed record StockCardDto(int WarehouseId, string WarehouseCode, string WarehouseName, int ItemVariantId, string VariantCode, string VariantName,
    string? BaseUomCode, DateOnly From, DateOnly To, string OpeningQty, string? OpeningValue, IReadOnlyList<StockCardRowDto> Rows, string ClosingQty,
    string? ClosingValue);

public sealed record MonthlyBalanceBuiltDto(DateOnly PeriodEnd, int Rows);

/// <summary>Randurile brute ale rapoartelor, cu valorile; handlerul le ascunde fara drept.</summary>
public sealed record StockAtDateRow(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int ItemVariantId, string VariantCode,
    string VariantName, string? BaseUomCode, int? LotId, string? LotCode, DateOnly? ExpiryDate, ValuationMethod? ValuationMethod, decimal Qty, decimal Value);

public sealed record StockIntervalRow(int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, int? ItemVariantId, string? VariantCode,
    string? VariantName, string? BaseUomCode, int? LotId, string? LotCode, decimal OpeningQty, decimal OpeningValue, decimal InQty, decimal InValue, decimal OutQty,
    decimal OutValue, decimal AdjustValue, decimal ClosingQty, decimal ClosingValue);

public sealed record StockCardHead(string WarehouseCode, string WarehouseName, int WarehouseDimensionId, string VariantCode, string VariantName,
    string? BaseUomCode, decimal OpeningQty, decimal OpeningValue);

public sealed record StockCardRow(long? MovementId, long? AdjustmentId, DateOnly Date, string MovementTypeCode, string? SourceModule, string? SourceDocumentType,
    long? SourceDocumentId, string? SourceDocumentNumber, string? PartnerName, string? CounterWarehouseCode, string? LotCode, string? SerialNo, decimal QtyIn,
    decimal QtyOut, decimal? UnitCost, decimal Value, decimal BalanceQty, decimal BalanceValue);

/// <summary>Accesul la date al rapoartelor de stoc (inv.usp_StockAtDate_Get, _StockInterval_Report, _StockCard_Get, inv.usp_StockMonthlyBalance_*).</summary>
public interface IStockReportStore
{
    Task<IReadOnlyList<StockAtDateRow>> AtDateAsync(int companyId, DateOnly atDate, int? warehouseId, int? itemVariantId, bool byLot, bool includeCustody,
        CancellationToken ct);

    Task<IReadOnlyList<StockIntervalRow>> IntervalAsync(int companyId, DateOnly from, DateOnly to, int? warehouseId, int? itemVariantId, byte level,
        bool includeCustody, CancellationToken ct);

    Task<(StockCardHead? Head, IReadOnlyList<StockCardRow> Rows)> CardAsync(int companyId, int warehouseId, int itemVariantId, DateOnly from, DateOnly to,
        CancellationToken ct);

    Task<IReadOnlyList<MonthlyBalanceBuiltDto>> RefreshAsync(int companyId, DateOnly? periodEnd, int userId, CancellationToken ct);

    Task<int> InvalidateAsync(int companyId, DateOnly fromDate, CancellationToken ct);
}

/// <summary>Stocul la o data (S7 3.1): pe gestiune, SKU si, cu ByLot, pe lot.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
public sealed record GetStockAtDate(DateOnly AtDate, int? WarehouseId = null, int? ItemVariantId = null, bool ByLot = false, bool IncludeCustody = false)
    : IQuery<IReadOnlyList<StockAtDateRowDto>>;

/// <summary>Stocul pe interval (Level 2 SKU, 3 lot) si balanta de stocuri (Level 1, pe gestiune) (S7 3.1).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
public sealed record GetStockInterval(DateOnly From, DateOnly To, int? WarehouseId = null, int? ItemVariantId = null, byte Level = 2, bool IncludeCustody = false)
    : IQuery<IReadOnlyList<StockIntervalRowDto>>;

/// <summary>Fisa de magazie a unui SKU intr-o gestiune (S7 3.1); gestionarul fara Inv.Report.ViewValue o vede cantitativ.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportView)]
public sealed record GetStockCard(int WarehouseId, int ItemVariantId, DateOnly From, DateOnly To) : IQuery<StockCardDto>;

/// <summary>Construirea la cerere a soldurilor lunare: luna data (sfarsitul ei) si lunile de refacut (S7 3.2).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
[Audited("Inv.MonthlyBalance.Build")]
public sealed record BuildMonthlyBalances(DateOnly? PeriodEnd) : ICommand<IReadOnlyList<MonthlyBalanceBuiltDto>>;

internal sealed class GetStockIntervalValidator : AbstractValidator<GetStockInterval>
{
    public GetStockIntervalValidator()
    {
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).WithMessage("Sfârșitul intervalului e după început.");
        RuleFor(x => x.Level).InclusiveBetween((byte)1, (byte)3).WithMessage("Nivelul e gestiunea, SKU-ul sau lotul.");
    }
}

internal sealed class GetStockCardValidator : AbstractValidator<GetStockCard>
{
    public GetStockCardValidator() => RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).WithMessage("Sfârșitul perioadei e după început.");
}

internal sealed class StockReportHandler(IStockReportStore store, ICurrentContext context)
    : IQueryHandler<GetStockAtDate, IReadOnlyList<StockAtDateRowDto>>, IQueryHandler<GetStockInterval, IReadOnlyList<StockIntervalRowDto>>,
    IQueryHandler<GetStockCard, StockCardDto>, ICommandHandler<BuildMonthlyBalances, IReadOnlyList<MonthlyBalanceBuiltDto>>
{
    private bool Can(string permission, int warehouseDimensionId) =>
        context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, warehouseDimensionId));

    private static string? Money(decimal value, bool show) => show ? Quantity.Format(value) : null;

    public async Task<IReadOnlyList<StockAtDateRowDto>> Handle(GetStockAtDate request, CancellationToken cancellationToken) =>
        (await store.AtDateAsync(context.CompanyId, request.AtDate, request.WarehouseId, request.ItemVariantId, request.ByLot, request.IncludeCustody,
            cancellationToken).ConfigureAwait(false))
        .Where(r => Can(InventoryPermissions.ReportView, r.WarehouseDimensionId))
        .Select(r =>
        {
            var show = Can(InventoryPermissions.ReportViewValue, r.WarehouseDimensionId);
            return new StockAtDateRowDto(r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.ItemVariantId, r.VariantCode, r.VariantName, r.BaseUomCode, r.LotId,
                r.LotCode, r.ExpiryDate, r.ValuationMethod, Quantity.Format(r.Qty), Money(r.Value, show),
                show && r.Qty != 0 ? Quantity.Format(PrecisionRounding.Stored(r.Value / r.Qty)) : null)
            {
                WarehouseDimensionId = r.WarehouseDimensionId,
            };
        })
        .ToList();

    public async Task<IReadOnlyList<StockIntervalRowDto>> Handle(GetStockInterval request, CancellationToken cancellationToken) =>
        (await store.IntervalAsync(context.CompanyId, request.From, request.To, request.WarehouseId, request.ItemVariantId, request.Level, request.IncludeCustody,
            cancellationToken).ConfigureAwait(false))
        .Where(r => Can(InventoryPermissions.ReportView, r.WarehouseDimensionId))
        .Select(r =>
        {
            var show = Can(InventoryPermissions.ReportViewValue, r.WarehouseDimensionId);
            return new StockIntervalRowDto(r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.ItemVariantId, r.VariantCode, r.VariantName, r.BaseUomCode, r.LotId,
                r.LotCode, Quantity.Format(r.OpeningQty), Money(r.OpeningValue, show), Quantity.Format(r.InQty), Money(r.InValue, show), Quantity.Format(r.OutQty),
                Money(r.OutValue, show), Money(r.AdjustValue, show), Quantity.Format(r.ClosingQty), Money(r.ClosingValue, show))
            {
                WarehouseDimensionId = r.WarehouseDimensionId,
            };
        })
        .ToList();

    public async Task<StockCardDto> Handle(GetStockCard request, CancellationToken cancellationToken)
    {
        var (head, rows) = await store.CardAsync(context.CompanyId, request.WarehouseId, request.ItemVariantId, request.From, request.To, cancellationToken)
            .ConfigureAwait(false);
        if (head is null || !Can(InventoryPermissions.ReportView, head.WarehouseDimensionId))
        {
            throw ErpException.NotFound(InventoryErrorCodes.WarehouseNotFound, "Gestiunea sau articolul nu există în firma curentă sau în gestiunile dumneavoastră.");
        }

        var show = Can(InventoryPermissions.ReportViewValue, head.WarehouseDimensionId);
        var last = rows.Count == 0 ? null : rows[^1];
        return new StockCardDto(request.WarehouseId, head.WarehouseCode, head.WarehouseName, request.ItemVariantId, head.VariantCode, head.VariantName,
            head.BaseUomCode, request.From, request.To, Quantity.Format(head.OpeningQty), Money(head.OpeningValue, show),
            rows.Select(r => new StockCardRowDto(r.MovementId, r.AdjustmentId, r.Date, r.MovementTypeCode, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId,
                r.SourceDocumentNumber, r.PartnerName, r.CounterWarehouseCode, r.LotCode, r.SerialNo, Quantity.Format(r.QtyIn), Quantity.Format(r.QtyOut),
                show ? Quantity.Format(r.UnitCost) : null, Money(r.Value, show), Quantity.Format(r.BalanceQty), Money(r.BalanceValue, show))).ToList(),
            Quantity.Format(last?.BalanceQty ?? head.OpeningQty), Money(last?.BalanceValue ?? head.OpeningValue, show));
    }

    public Task<IReadOnlyList<MonthlyBalanceBuiltDto>> Handle(BuildMonthlyBalances request, CancellationToken cancellationToken) =>
        store.RefreshAsync(context.CompanyId, request.PeriodEnd, context.UserId, cancellationToken);
}
