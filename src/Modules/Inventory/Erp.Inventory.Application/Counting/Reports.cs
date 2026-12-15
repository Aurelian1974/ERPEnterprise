using System.Text.Json.Serialization;
using Erp.Core.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Counting;

/// <summary>Un fisier generat de Stocuri (PDF), descarcat ca JSON (continutul Base64), ca in celelalte module.</summary>
public sealed record InventoryFile(string FileName, string ContentType, byte[] Content);

/// <summary>Situatia inventarelor pe o gestiune (S6 10): ultimul inventar finalizat, rezultatul lui si cate inventare are in an.</summary>
public sealed record InventoryStatusRowDto(int WarehouseId, string WarehouseCode, string WarehouseName, byte WarehouseKind, long? LastCountId, string? LastNumber,
    DateTime? LastReferenceAt, InventoryCountType? LastCountType, string LastPlusValue, string LastMinusValue, int CountsInYear, int OpenCounts)
{
    [JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>Precizia stocului pe gestiune si luna (S6 10): cheile fara diferenta din cele numarate si valoarea absoluta a diferentelor.</summary>
public sealed record StockAccuracyRowDto(int WarehouseId, string WarehouseCode, DateOnly Month, int Counts, int KeyLines, int ExactLines, string AccuracyPct,
    string AbsDiffValue, string NetDiffValue)
{
    [JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>Tiparirea inventarului (OMFP 2634/2015, 2861/2009), PDF generat de gazda (QuestPDF).</summary>
public interface IInventoryCountPrinter
{
    /// <summary>Lista de inventariere (14-3-12): scripticul si diferentele doar pe exemplarul comisiei (cand liniile le au).</summary>
    byte[] PrintList(InventoryCountDto count, InventoryListDto list, IReadOnlyList<InventoryListLineDto> lines, CompanySnapshotDto company);

    /// <summary>Procesul-verbal de inventariere: comisia, perimetrul, totalurile, diferentele cu cauzele, perisabilitatile, compensarile, imputarile.</summary>
    byte[] PrintMinutes(InventoryCountDto count, InventorySettlementDto settlement, IReadOnlyList<InventoryDifferenceDto> differences, CompanySnapshotDto company);
}

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetInventoryStatusReport(int Year) : IQuery<IReadOnlyList<InventoryStatusRowDto>>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetStockAccuracy(DateOnly From, DateOnly To, int? WarehouseId = null) : IQuery<IReadOnlyList<StockAccuracyRowDto>>;

/// <summary>Plaja anilor si a zilelor din rapoartele de inventar: procedurile calculeaza margini de an si de zi, care ies din tipul date la capete.</summary>
internal static class CountReportRange
{
    public const int MinYear = 2000;
    public const int MaxYear = 2100;
    public static readonly DateOnly MinDay = new(MinYear, 1, 1);
    public static readonly DateOnly MaxDay = new(MaxYear, 12, 31);
}

internal sealed class GetInventoryStatusReportValidator : AbstractValidator<GetInventoryStatusReport>
{
    public GetInventoryStatusReportValidator() =>
        RuleFor(x => x.Year).InclusiveBetween(CountReportRange.MinYear, CountReportRange.MaxYear).WithMessage("Anul e între 2000 și 2100.");
}

internal sealed class GetStockAccuracyValidator : AbstractValidator<GetStockAccuracy>
{
    public GetStockAccuracyValidator()
    {
        RuleFor(x => x.From).InclusiveBetween(CountReportRange.MinDay, CountReportRange.MaxDay).WithMessage("Începutul perioadei e între anii 2000 și 2100.");
        RuleFor(x => x.To).InclusiveBetween(CountReportRange.MinDay, CountReportRange.MaxDay).WithMessage("Sfârșitul perioadei e între anii 2000 și 2100.");
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).WithMessage("Sfârșitul perioadei e după început.");
    }
}

/// <summary>Lista de inventariere tiparita; o tiparesc cei cu Inv.Count.View sau Inv.Count.Enter (scripticul doar cu Inv.Count.ViewBook in numararea oarba).</summary>
[Module(InventoryModule.Code)]
[AuthenticatedUser]
public sealed record PrintInventoryList(long Id, int ListNo) : IQuery<InventoryFile>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record PrintInventoryMinutes(long Id) : IQuery<InventoryFile>;

internal sealed class InventoryReportHandler(IInventoryTerminalStore reports, IInventoryCountStore counts, IInventorySettlementStore settlements,
    IInventoryCountPrinter printer, ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetInventoryStatusReport, IReadOnlyList<InventoryStatusRowDto>>, IQueryHandler<GetStockAccuracy, IReadOnlyList<StockAccuracyRowDto>>,
    IQueryHandler<PrintInventoryList, InventoryFile>, IQueryHandler<PrintInventoryMinutes, InventoryFile>
{
    private bool CanSee(string permission, int warehouseDimensionId) =>
        context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, warehouseDimensionId));

    public async Task<IReadOnlyList<InventoryStatusRowDto>> Handle(GetInventoryStatusReport request, CancellationToken cancellationToken) =>
        (await reports.StatusReportAsync(context.CompanyId, request.Year, cancellationToken).ConfigureAwait(false))
        .Where(r => CanSee(InventoryPermissions.CountView, r.WarehouseDimensionId)).ToList();

    public async Task<IReadOnlyList<StockAccuracyRowDto>> Handle(GetStockAccuracy request, CancellationToken cancellationToken) =>
        (await reports.AccuracyAsync(context.CompanyId, request.From, request.To, request.WarehouseId, cancellationToken).ConfigureAwait(false))
        .Where(r => CanSee(InventoryPermissions.CountView, r.WarehouseDimensionId)).ToList();

    public async Task<InventoryFile> Handle(PrintInventoryList request, CancellationToken cancellationToken)
    {
        var count = await counts.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        if (count is null || !(CanSee(InventoryPermissions.CountView, count.WarehouseDimensionId) || CanSee(InventoryPermissions.CountEnter, count.WarehouseDimensionId)))
        {
            throw ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă sau în gestiunile dumneavoastră.");
        }

        var list = count.Lists.FirstOrDefault(l => l.ListNo == request.ListNo)
            ?? throw ErpException.NotFound("INV_COUNT_LIST_NOT_FOUND", $"Inventarul {count.Number} nu are lista {request.ListNo}.");
        var lines = await counts.ListLinesAsync(context.CompanyId, count.Id, request.ListNo, CanSee(InventoryPermissions.CountViewBook, count.WarehouseDimensionId),
            cancellationToken).ConfigureAwait(false);
        var company = await CompanyAsync(count, cancellationToken).ConfigureAwait(false);
        return new InventoryFile($"Lista inventariere {count.Number} - {list.ListNo}.pdf", "application/pdf", printer.PrintList(count, list, lines, company));
    }

    public async Task<InventoryFile> Handle(PrintInventoryMinutes request, CancellationToken cancellationToken)
    {
        var count = await counts.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        if (count is null || !CanSee(InventoryPermissions.CountView, count.WarehouseDimensionId))
        {
            throw ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă sau în gestiunile dumneavoastră.");
        }

        if (count.Status is InventoryCountStatus.Draft or InventoryCountStatus.Counting or InventoryCountStatus.Cancelled)
        {
            throw ErpException.Conflict("INV_COUNT_STATUS_INVALID", "Procesul-verbal se tipărește după închiderea numărării.");
        }

        var settlement = await settlements.GetAsync(context.CompanyId, count.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă.");
        var differences = await counts.DifferencesAsync(context.CompanyId, count.Id, true, cancellationToken).ConfigureAwait(false);
        var company = await CompanyAsync(count, cancellationToken).ConfigureAwait(false);
        return new InventoryFile($"PV inventariere {count.Number}.pdf", "application/pdf", printer.PrintMinutes(count, settlement, differences, company));
    }

    /// <summary>Datele firmei la data de referinta; pentru o data dinaintea primei versiuni a firmei in sistem, datele ei actuale.</summary>
    private async Task<CompanySnapshotDto> CompanyAsync(InventoryCountDto count, CancellationToken ct)
    {
        var date = count.ReferenceAt is { } at ? DateOnly.FromDateTime(at) : BusinessDay.Today(time);
        try
        {
            return await companies.GetAtAsync(context.CompanyId, date, ct).ConfigureAwait(false);
        }
        catch (ErpException e) when (e.Kind == ErpErrorKind.NotFound)
        {
            return await companies.GetAtAsync(context.CompanyId, BusinessDay.Today(time), ct).ConfigureAwait(false);
        }
    }
}
