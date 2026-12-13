using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Domain;
using MediatR;

namespace Erp.FixedAssets.Application.Reports;

// Tabloul de bord al mijloacelor fixe (02.15 M7 3.5; pasul M7.7a; macheta m7-07): la o data (implicit azi), pe regimul contabil, fara obiectele de
// inventar (natura 5) in valori. Indicatorii (valoarea bruta si neta cu gradul de uzura, amortizarea lunii si starea AML-ului, investitiile in curs,
// obiectele in folosinta), valoarea pe grupe, amortizarea pe 7 luni (luna fara AML validat = estimarea din plan) si lista „De facut”. Imobilizarile
// de preluat (coada din receptii) se numara numai pentru cine are dreptul de preluare. Sumele circula ca text (FaAmounts; plan 5.1, E19a).

public sealed record FixedAssetDashboardKpisDto(int AssetCount, string Gross, string Net, decimal? WearPercent, string MonthDepreciation, byte? RunStatus,
    int ConstructionCount, string ConstructionAmount, string InUseValue, int InUsePersons);

public sealed record FixedAssetDashboardGroupDto(string GroupCode, string GroupName, string Gross, string Net);

public sealed record FixedAssetDashboardMonthDto(DateOnly PeriodMonth, string Amount, bool IsEstimate, string Planned);

public sealed record FixedAssetDashboardTodoDto(int? PendingIntakes, int AwaitingCommissioning, int UnconfirmedTransfers, int UnconfirmedInUse,
    int OpenHandovers, int WarrantiesExpiring, int FullyDepreciated, string? OpenCountNumber, long? OpenCountId, int ContractsExpiring);

public sealed record FixedAssetDashboardDto(DateOnly AsOf, FixedAssetDashboardKpisDto Kpis, IReadOnlyList<FixedAssetDashboardGroupDto> Groups,
    IReadOnlyList<FixedAssetDashboardMonthDto> Months, FixedAssetDashboardTodoDto Todo);

public interface IFixedAssetDashboardStore
{
    /// <summary>fa.usp_Dashboard; <c>PendingIntakes</c> ramane null (il completeaza handler-ul).</summary>
    Task<FixedAssetDashboardDto> GetAsync(int companyId, DateOnly asOf, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetFixedAssetDashboard(DateOnly? AsOf = null) : IQuery<FixedAssetDashboardDto>;

internal sealed class FixedAssetDashboardHandler(IFixedAssetDashboardStore store, ISender sender, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetFixedAssetDashboard, FixedAssetDashboardDto>
{
    public async Task<FixedAssetDashboardDto> Handle(GetFixedAssetDashboard request, CancellationToken cancellationToken)
    {
        var asOf = request.AsOf ?? BusinessDay.Today(time);
        var dashboard = await store.GetAsync(context.CompanyId, asOf, cancellationToken).ConfigureAwait(false);
        if (!context.HasPermission(FixedAssetsPermissions.IntakeCreate))
        {
            return dashboard;
        }

        var pending = await sender.Send(new GetPendingAssetIntakes(), cancellationToken).ConfigureAwait(false);
        return dashboard with { Todo = dashboard.Todo with { PendingIntakes = pending.Count } };
    }
}
