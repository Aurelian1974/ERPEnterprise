using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Analysis;

// Rapoartele A7 de analiza si control care completeaza A7.4 (02.04 A7 3.5, 3.7, 10): comparatia cu anul trecut, termenul mediu de plata, exceptiile pe aprobator
// si exceptiile repetate.

/// <summary>Un rand al comparatiei cu anul trecut: cheltuiala perioadei si a aceleiasi perioade din anul anterior; DeltaPct lipseste fara cheltuiala anterioara.</summary>
public sealed record SpendComparisonRow(int Key, string Label, decimal CurrentRon, decimal PreviousRon, decimal DeltaRon, decimal? DeltaPct);

public sealed record SpendComparisonDto(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo, IReadOnlyList<SpendComparisonRow> Rows);

/// <summary>
/// Termenul de plata al unui furnizor (A7 3.7): TermsDays din conditiile furnizorului; ContractualDays = zilele pana la scadente, ActualDays = zilele pana la achitare
/// (doar facturile achitate), ambele ponderate cu valoarea facturii in lei.
/// </summary>
public sealed record PaymentTermRow(int PartnerId, string PartnerName, short? TermsDays, int Invoices, decimal InvoicedRon, decimal? ContractualDays, int PaidInvoices,
    decimal? ActualDays);

/// <summary>Exceptiile aprobate de un utilizator, pe tip (A7 3.5); SelfApproved = cele cerute tot de el (separarea atributiilor).</summary>
public sealed record ApproverExceptionRow(int ApprovedBy, string ApprovedByName, string ExceptionCode, int Exceptions, decimal? AmountRon, int SelfApproved, int Suppliers);

/// <summary>O exceptie repetata (A7 3.5): furnizorul, articolul (lipsa = la nivel de document), tipul, aparitiile, lunile in care apare, valoarea si ultima aparitie.</summary>
public sealed record RepeatedExceptionRow(int PartnerId, string PartnerName, int? ItemVariantId, string? VariantLabel, string ExceptionCode, int Occurrences, int Months,
    decimal? AmountRon, DateTime LastAt);

public interface IPurchaseControlReportStore
{
    Task<IReadOnlyList<PaymentTermRow>> GetPaymentTermsAsync(int companyId, DateOnly from, DateOnly to, int? buyerId, CancellationToken ct);

    Task<IReadOnlyList<ApproverExceptionRow>> GetExceptionsByApproverAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<RepeatedExceptionRow>> GetRepeatedExceptionsAsync(int companyId, DateOnly from, DateOnly to, int minOccurrences, CancellationToken ct);
}

/// <summary>Comparatia cu anul trecut (A7 3.7): aceeasi perioada mutata cu un an; randurile din oricare perioada, ordonate dupa cheltuiala curenta.</summary>
public static class SpendComparisonRules
{
    public static (DateOnly From, DateOnly To) PreviousYear(DateOnly from, DateOnly to) => (from.AddYears(-1), to.AddYears(-1));

    public static IReadOnlyList<SpendComparisonRow> Compare(IReadOnlyList<SpendData> current, IReadOnlyList<SpendData> previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);
        var now = current.ToDictionary(r => r.Key);
        var before = previous.ToDictionary(r => r.Key);
        return [.. now.Keys.Union(before.Keys).Select(key =>
            {
                var c = now.GetValueOrDefault(key);
                var p = before.GetValueOrDefault(key);
                var cur = c?.SpendRon ?? 0m;
                var prev = p?.SpendRon ?? 0m;
                return new SpendComparisonRow(key, c?.Label ?? p?.Label ?? string.Empty, cur, prev, cur - prev,
                    prev > 0m ? Math.Round((cur - prev) / prev * 100m, 2, MidpointRounding.AwayFromZero) : null);
            })
            .OrderByDescending(r => r.CurrentRon).ThenByDescending(r => r.PreviousRon).ThenBy(r => r.Key)];
    }
}

/// <summary>Cheltuiala pe furnizori (GroupBy 1) sau pe articole (2) fata de aceeasi perioada din anul anterior.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportViewValue)]
public sealed record GetSpendComparison(DateOnly? From = null, DateOnly? To = null, byte GroupBy = 1) : IQuery<SpendComparisonDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReportViewValue)]
public sealed record GetPaymentTermAnalysis(DateOnly? From = null, DateOnly? To = null) : IQuery<IReadOnlyList<PaymentTermRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ExceptionLogView)]
public sealed record GetExceptionsByApprover(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<ApproverExceptionRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ExceptionLogView)]
public sealed record GetRepeatedExceptions(DateOnly From, DateOnly To, int MinOccurrences = 2) : IQuery<IReadOnlyList<RepeatedExceptionRow>>;

internal sealed class GetSpendComparisonHandler(IPurchaseAnalysisStore store, BuyerVisibility visibility, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetSpendComparison, SpendComparisonDto>
{
    public async Task<SpendComparisonDto> Handle(GetSpendComparison request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        var (previousFrom, previousTo) = SpendComparisonRules.PreviousYear(from, to);
        var groupBy = request.GroupBy == 2 ? (byte)2 : (byte)1;
        var buyer = await visibility.RestrictToAsync(cancellationToken).ConfigureAwait(false);
        var current = await store.GetSpendAsync(context.CompanyId, from, to, groupBy, buyer, cancellationToken).ConfigureAwait(false);
        var previous = await store.GetSpendAsync(context.CompanyId, previousFrom, previousTo, groupBy, buyer, cancellationToken).ConfigureAwait(false);
        return new SpendComparisonDto(from, to, previousFrom, previousTo, SpendComparisonRules.Compare(current, previous));
    }
}

internal sealed class GetPaymentTermAnalysisHandler(IPurchaseControlReportStore store, BuyerVisibility visibility, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetPaymentTermAnalysis, IReadOnlyList<PaymentTermRow>>
{
    public async Task<IReadOnlyList<PaymentTermRow>> Handle(GetPaymentTermAnalysis request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportPeriods.Resolve(request.From, request.To, OrderDays.Today(time));
        var buyer = await visibility.RestrictToAsync(cancellationToken).ConfigureAwait(false);
        return await store.GetPaymentTermsAsync(context.CompanyId, from, to, buyer, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetExceptionsByApproverHandler(IPurchaseControlReportStore store, ICurrentContext context)
    : IQueryHandler<GetExceptionsByApprover, IReadOnlyList<ApproverExceptionRow>>
{
    public Task<IReadOnlyList<ApproverExceptionRow>> Handle(GetExceptionsByApprover request, CancellationToken cancellationToken) =>
        store.GetExceptionsByApproverAsync(context.CompanyId, request.From, request.To, cancellationToken);
}

internal sealed class GetRepeatedExceptionsHandler(IPurchaseControlReportStore store, ICurrentContext context)
    : IQueryHandler<GetRepeatedExceptions, IReadOnlyList<RepeatedExceptionRow>>
{
    public Task<IReadOnlyList<RepeatedExceptionRow>> Handle(GetRepeatedExceptions request, CancellationToken cancellationToken) =>
        store.GetRepeatedExceptionsAsync(context.CompanyId, request.From, request.To, Math.Clamp(request.MinOccurrences, 2, 1000), cancellationToken);
}
