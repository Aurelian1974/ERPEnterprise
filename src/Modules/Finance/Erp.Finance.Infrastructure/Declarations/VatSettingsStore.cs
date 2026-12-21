using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Declarations;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Setarile de TVA ale firmei prin fin.usp_CompanySetting_Get, fin.usp_CompanySetting_Save (C4.3b).</summary>
public sealed class VatSettingsStore(IDbSession session) : IVatSettingsStore
{
    public Task<string?> GetAsync(int companyId, string code, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(session.Proc("fin.usp_CompanySetting_Get", new { CompanyId = companyId, Code = code }, ct));

    public Task SaveAsync(int companyId, string code, string? value, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_CompanySetting_Save", new { CompanyId = companyId, Code = code, Value = value ?? string.Empty, UserId = userId }, ct));
}
