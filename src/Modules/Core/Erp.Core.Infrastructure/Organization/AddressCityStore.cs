using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Organization;

/// <summary>Lista adreselor fara localitate SIRUTA si alegerea localitatii (core.usp_AddressCity_*, NET-06; PLAN-NUCLEU N1.8).</summary>
public sealed class AddressCityStore(IDbSession session) : IAddressCityStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<UnresolvedAddressDto>> ListUnresolvedAsync(byte area, int userId, int companyId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<Row>(new CommandDefinition("core.usp_AddressCity_Unresolved",
                new { Area = area, UserId = userId, CompanyId = companyId }, session.Transaction, commandType: CommandType.StoredProcedure,
                cancellationToken: ct)).ConfigureAwait(false))
            .Select(r => new UnresolvedAddressDto((AddressCityKind)r.Kind, r.Id, r.OwnerId, r.OwnerCode, r.OwnerName, r.Label, r.Address, r.CountyCode,
                r.City, r.Proposals is null ? [] : JsonSerializer.Deserialize<List<CityProposalDto>>(r.Proposals, Json) ?? []))];

    public Task SetCityAsync(AddressCityKind kind, int id, int? partnerId, int citySirutaCode, int companyId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("core.usp_AddressCity_Set",
            new { Kind = (byte)kind, Id = id, PartnerId = partnerId, CitySirutaCode = citySirutaCode, CompanyId = companyId, UserId = userId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(byte Kind, int Id, int OwnerId, string? OwnerCode, string OwnerName, string? Label, string? Address, string? CountyCode,
        string? City, string? Proposals);
}
