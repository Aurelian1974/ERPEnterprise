using Dapper;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Employees;

/// <summary>Listele de alegere din structura firmei (IOrganizationChoices) prin core.usp_EmployeeChoice_Search si core.usp_LocationChoice_List.</summary>
public sealed class OrganizationChoices(IDbSession session) : IOrganizationChoices
{
    public async Task<IReadOnlyList<EmployeeChoice>> SearchEmployeesAsync(int companyId, string? search, int take, CancellationToken ct)
    {
        var pattern = string.IsNullOrWhiteSpace(search) ? null
            : search.Trim().Replace("[", "[[]", StringComparison.Ordinal).Replace("%", "[%]", StringComparison.Ordinal)
                .Replace("_", "[_]", StringComparison.Ordinal);
        return [.. await session.Connection.QueryAsync<EmployeeChoice>(session.Proc("core.usp_EmployeeChoice_Search",
            new { CompanyId = companyId, Search = pattern, Take = Math.Clamp(take, 1, 100) }, ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<LocationChoice>> ActiveLocationsAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<LocationChoice>(session.Proc("core.usp_LocationChoice_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false)];
}
