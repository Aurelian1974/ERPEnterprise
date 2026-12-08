using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Analysis;

namespace Erp.Purchasing.Infrastructure.Analysis;

/// <summary>Termenul mediu de plata si rapoartele de control pe jurnalul de exceptii (02.04 A7 3.5, 3.7).</summary>
public sealed class PurchaseControlReportStore(IDbSession session) : IPurchaseControlReportStore
{
    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    public async Task<IReadOnlyList<PaymentTermRow>> GetPaymentTermsAsync(int companyId, DateOnly from, DateOnly to, int? buyerId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<PaymentTermRow>(Command("purch.usp_Analysis_PaymentTerm",
            new { CompanyId = companyId, From = At(from), To = At(to), BuyerId = buyerId }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<ApproverExceptionRow>> GetExceptionsByApproverAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ApproverExceptionRow>(Command("purch.usp_ExceptionLog_ByApprover", new
        {
            CompanyId = companyId, FromUtc = PurchaseTraceStore.RomaniaMidnightUtc(from), ToUtc = PurchaseTraceStore.RomaniaMidnightUtc(to.AddDays(1)),
        }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<RepeatedExceptionRow>> GetRepeatedExceptionsAsync(int companyId, DateOnly from, DateOnly to, int minOccurrences, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<RepeatedExceptionRow>(Command("purch.usp_ExceptionLog_Repeated", new
        {
            CompanyId = companyId, FromUtc = PurchaseTraceStore.RomaniaMidnightUtc(from), ToUtc = PurchaseTraceStore.RomaniaMidnightUtc(to.AddDays(1)),
            MinOccurrences = minOccurrences,
        }, ct)).ConfigureAwait(false)];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, 120, CommandType.StoredProcedure, cancellationToken: ct);
}
