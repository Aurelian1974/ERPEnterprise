using Erp.Integrations.Contracts;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Facturile din SPV fara modulul Integrari (02.14, 4.6): nicio factura. Integrarile le inlocuiesc (AddScoped dupa acest TryAddScoped).</summary>
public sealed class NoEInvoiceSpvQueries : IEInvoiceSpvQueries
{
    public Task<IReadOnlyList<SpvInvoiceDto>> ListAsync(int companyId, DateOnly from, DateOnly to, SpvDirection direction, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SpvInvoiceDto>>([]);
}
