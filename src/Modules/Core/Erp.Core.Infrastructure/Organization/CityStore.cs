using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Organization;

/// <summary>Nomenclatorul SIRUTA prin core.usp_City_Search (NET-06).</summary>
public sealed class CityStore(IDbSession session) : ICityStore
{
    public async Task<IReadOnlyList<CityOptionDto>> SearchAsync(string countyCode, string? search, int? sirutaCode, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CityOptionDto>(new CommandDefinition("core.usp_City_Search", new
        {
            CountyCode = new DbString { Value = countyCode, Length = 3 }, Search = new DbString { Value = search, Length = 100 }, SirutaCode = sirutaCode,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<CityMatchDto>> MatchManyAsync(IReadOnlyCollection<(string CountyCode, string City)> cities, CancellationToken ct)
    {
        if (cities.Count == 0)
        {
            return [];
        }

        var table = new DataTable();
        table.Columns.Add("CountyCode", typeof(string));
        table.Columns.Add("City", typeof(string));
        foreach (var (county, city) in cities.Distinct())
        {
            table.Rows.Add(county, city);
        }

        return [.. (await session.Connection.QueryAsync<MatchRow>(new CommandDefinition("core.usp_City_MatchMany",
                new { Cities = table.AsTableValuedParameter("core.CityMatchList") }, session.Transaction, commandType: CommandType.StoredProcedure,
                cancellationToken: ct)).ConfigureAwait(false))
            .Select(r => new CityMatchDto(r.CountyCode, r.City, r.SirutaCode, r.Name,
                r.Proposals is null ? [] : JsonSerializer.Deserialize<List<CityProposalDto>>(r.Proposals, Json) ?? []))];
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record MatchRow(string CountyCode, string City, int? SirutaCode, string? Name, string? Proposals);
}
