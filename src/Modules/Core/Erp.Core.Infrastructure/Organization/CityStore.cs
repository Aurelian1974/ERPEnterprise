using System.Text.Json;
using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Organization;

/// <summary>Nomenclatorul SIRUTA prin core.usp_City_Search (NET-06).</summary>
public sealed class CityStore(IDbSession session) : ICityStore
{
    public async Task<IReadOnlyList<CityOptionDto>> SearchAsync(string countyCode, string? search, int? sirutaCode, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CityOptionDto>(session.Proc("core.usp_City_Search", new
        {
            CountyCode = new DbString { Value = countyCode, Length = 3 }, Search = new DbString { Value = search, Length = 100 }, SirutaCode = sirutaCode,
        }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<CityMatchDto>> MatchManyAsync(IReadOnlyCollection<(string CountyCode, string City)> cities, CancellationToken ct)
    {
        if (cities.Count == 0)
        {
            return [];
        }

        var table = Tvp.Create(("CountyCode", typeof(string)), ("City", typeof(string)));
        foreach (var (county, city) in cities.Distinct())
        {
            table.AddRow(county, city);
        }

        return [.. (await session.Connection.QueryAsync<MatchRow>(session.Proc("core.usp_City_MatchMany",
                new { Cities = table.AsTableValuedParameter("core.CityMatchList") }, ct)).ConfigureAwait(false))
            .Select(r => new CityMatchDto(r.CountyCode, r.City, r.SirutaCode, r.Name,
                r.Proposals is null ? [] : JsonSerializer.Deserialize<List<CityProposalDto>>(r.Proposals, Json) ?? []))];
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record MatchRow(string CountyCode, string City, int? SirutaCode, string? Name, string? Proposals);
}
