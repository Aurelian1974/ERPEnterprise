using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Application.Reports;

// Rapoartele partii M3 (02.15 M3 10; pasul M3.9): amortizarea lunii comparativ cu luna anterioara si fisele amortizate complet inca in folosinta, din
// jurnalul de valori; fisa de amortizare tiparibila pe bun e exportul planului (ExportFixedAssetReport, codul depreciation-sheet). Sumele ca text invariant.

public sealed record DepreciationMonthRow(int AssetGroupId, string AssetGroupCode, string AssetGroupName, decimal CurrentAmount, int CurrentAssets,
    decimal PreviousAmount, int PreviousAssets);

public sealed record FullyDepreciatedRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, DateOnly? CommissioningDate,
    DateOnly? LastDepreciatedMonth, decimal Gross, decimal Depreciation, string? LocationName, string? ResponsibleName);

/// <summary>Portul rapoartelor M3 (fa.usp_AssetReport_DepreciationMonth, fa.usp_AssetReport_FullyDepreciated).</summary>
public interface IDepreciationReportStore
{
    Task<IReadOnlyList<DepreciationMonthRow>> DepreciationMonthAsync(int companyId, DateOnly periodMonth, string bookCode, CancellationToken ct);

    Task<IReadOnlyList<FullyDepreciatedRow>> FullyDepreciatedAsync(int companyId, string bookCode, CancellationToken ct);
}

public sealed record DepreciationMonthGroupDto(int AssetGroupId, string Code, string Name, string Current, int CurrentAssets, string Previous,
    int PreviousAssets, string Difference);

public sealed record DepreciationMonthReportDto(DateOnly PeriodMonth, DateOnly PreviousMonth, string BookCode, IReadOnlyList<DepreciationMonthGroupDto> Groups,
    string Current, int CurrentAssets, string Previous, int PreviousAssets, string Difference);

public sealed record FullyDepreciatedAssetDto(long Id, string InventoryNumber, string Name, string AssetGroupCode, DateOnly? CommissioningDate,
    DateOnly? LastDepreciatedMonth, string? Gross, string? Depreciation, string? LocationName, string? ResponsibleName);

/// <summary>Amortizarea inregistrata a lunii pe grupe, fata de luna anterioara (neta de stornari).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record GetDepreciationMonthReport(DateOnly PeriodMonth, string BookCode = AssetBooks.Book) : IQuery<DepreciationMonthReportDto>;

/// <summary>Fisele amortizate complet si neiesite; valorile numai cu dreptul de valori.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetFullyDepreciatedAssets(string BookCode = AssetBooks.Book) : IQuery<IReadOnlyList<FullyDepreciatedAssetDto>>;

internal static class DepreciationReportChecks
{
    public static void Book(string bookCode) =>
        ReportChecks.Require(bookCode is AssetBooks.Book or AssetBooks.Tax or AssetBooks.Ifrs, "bookCode", "Alegeți regimul.");
}

internal sealed class DepreciationReportHandlers(IDepreciationReportStore store, ICurrentContext context)
    : IQueryHandler<GetDepreciationMonthReport, DepreciationMonthReportDto>, IQueryHandler<GetFullyDepreciatedAssets, IReadOnlyList<FullyDepreciatedAssetDto>>
{
    public async Task<DepreciationMonthReportDto> Handle(GetDepreciationMonthReport request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.PeriodMonth.Day == 1, "periodMonth", "Luna se dă prin prima zi a lunii.");
        DepreciationReportChecks.Book(request.BookCode);
        var rows = await store.DepreciationMonthAsync(context.CompanyId, request.PeriodMonth, request.BookCode, cancellationToken).ConfigureAwait(false);
        static string Money(decimal v) => RegisterMoney.Text(v, true)!;
        decimal current = rows.Sum(r => r.CurrentAmount), previous = rows.Sum(r => r.PreviousAmount);
        return new DepreciationMonthReportDto(request.PeriodMonth, request.PeriodMonth.AddMonths(-1), request.BookCode,
            [.. rows.Select(r => new DepreciationMonthGroupDto(r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName, Money(r.CurrentAmount), r.CurrentAssets,
                Money(r.PreviousAmount), r.PreviousAssets, Money(r.CurrentAmount - r.PreviousAmount)))],
            Money(current), rows.Sum(r => r.CurrentAssets), Money(previous), rows.Sum(r => r.PreviousAssets), Money(current - previous));
    }

    public async Task<IReadOnlyList<FullyDepreciatedAssetDto>> Handle(GetFullyDepreciatedAssets request, CancellationToken cancellationToken)
    {
        DepreciationReportChecks.Book(request.BookCode);
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        var rows = await store.FullyDepreciatedAsync(context.CompanyId, request.BookCode, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new FullyDepreciatedAssetDto(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.CommissioningDate, r.LastDepreciatedMonth,
            RegisterMoney.Text(r.Gross, visible), RegisterMoney.Text(r.Depreciation, visible), r.LocationName, r.ResponsibleName))];
    }
}
