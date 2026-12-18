using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Application.Invoices;

namespace Erp.Sales.Infrastructure.Invoices;

/// <summary>Legatura facturii de penalitati prin sales.usp_PenaltyInvoice_Find si _Link.</summary>
public sealed class PenaltyInvoiceStore(IDbSession session) : IPenaltyInvoiceStore
{
    public async Task<long?> FindAsync(int companyId, int calculationId, int partnerId, string currencyCode, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(long InvoiceId, int PenaltyCalculationId)>(Command("sales.usp_PenaltyInvoice_Find", new
        {
            CompanyId = companyId, PenaltyCalculationId = calculationId, PartnerId = partnerId, CurrencyCode = currencyCode,
        }, ct)).ConfigureAwait(false)).Select(r => (long?)r.InvoiceId).FirstOrDefault();

    public async Task<int?> CalculationOfAsync(int companyId, long invoiceId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(long InvoiceId, int PenaltyCalculationId)>(Command("sales.usp_PenaltyInvoice_Find",
            new { CompanyId = companyId, InvoiceId = invoiceId }, ct)).ConfigureAwait(false)).Select(r => (int?)r.PenaltyCalculationId).FirstOrDefault();

    public Task LinkAsync(int companyId, long invoiceId, int calculationId, int partnerId, string currencyCode, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_PenaltyInvoice_Link", new
        {
            CompanyId = companyId, InvoiceId = invoiceId, PenaltyCalculationId = calculationId, PartnerId = partnerId, CurrencyCode = currencyCode, UserId = userId,
        }, ct));

    private CommandDefinition Command(string name, object parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}

/// <summary>Consumatorul PenalitatiCalculate (F3 4.7 pasul 3): ciornele facturilor de penalitati, in contextul de sistem al firmei mesajului.</summary>
public sealed class CreatePenaltyInvoices(IDbSession session, PenaltyInvoices invoices) : IIntegrationEventHandler<PenalitatiCalculate>
{
    public Task HandleAsync(PenalitatiCalculate evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return invoices.CreateAsync(evt, ct);
    }
}
