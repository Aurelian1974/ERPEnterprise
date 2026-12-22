using System.Globalization;
using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Organization;

/// <summary>Versiunile datelor firmei (core.usp_CompanyVersion_List, usp_Company_At; NET-06).</summary>
public sealed class CompanyVersionStore(IDbSession session) : ICompanyVersionStore
{
    public async Task<IReadOnlyList<CompanyVersionDto>> ListAsync(int companyId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<VersionRow>(session.Proc("core.usp_CompanyVersion_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false))
            .Select(v => new CompanyVersionDto(v.Id, v.ValidFrom, v.ValidTo, v.Name,
                v.VatPayer, v.VatOnCollection, v.TradeRegisterNo, v.ShareCapital?.ToString("0.00", CultureInfo.InvariantCulture), v.Address, v.City,
                v.CountyCode, v.CountryCode, v.PostalCode, v.ModifiedByName, DateTime.SpecifyKind(v.ModifiedAt, DateTimeKind.Utc)))];

    public async Task<CompanySnapshotDto?> GetAtAsync(int companyId, DateOnly date, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<CompanySnapshotDto>(session.Proc("core.usp_Company_At",
            new { CompanyId = companyId, Date = date }, ct)).ConfigureAwait(false);
        return row;
    }

    private sealed record VersionRow(int Id, DateOnly ValidFrom, DateOnly? ValidTo, string Name, bool VatPayer, bool VatOnCollection, string TradeRegisterNo,
        decimal? ShareCapital, string Address, string City, string? CountyCode, string CountryCode, string? PostalCode, string ModifiedByName, DateTime ModifiedAt);
}
