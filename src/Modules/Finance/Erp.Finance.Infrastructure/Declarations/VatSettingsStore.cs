using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Setarile de TVA ale firmei prin fin.usp_CompanySetting_Get, fin.usp_CompanySetting_Save (C4.3b).</summary>
public sealed class VatSettingsStore(IDbSession session) : IVatSettingsStore
{
    public Task<string?> GetAsync(int companyId, string code, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition("fin.usp_CompanySetting_Get", new { CompanyId = companyId, Code = code },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    public Task SaveAsync(int companyId, string code, string? value, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fin.usp_CompanySetting_Save", new { CompanyId = companyId, Code = code, Value = value ?? string.Empty, UserId = userId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
