using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Infrastructure.Events;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>
/// Evenimentele contabile in asteptare prin fin.usp_PostingInTransit_Summary si _Claim (NET-06). Tipurile si traducerea lor sunt cele ale
/// consumatorului contabil (PostEvents.Adapters), iar preluarea se noteaza pe numele lui, ca Worker-ul sa nu le mai conteze.
/// </summary>
public sealed class PostingInTransitStore(IDbSession session) : IPostingInTransitStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string, Type> Types = PostEvents.Adapters.Keys.ToDictionary(t => t.FullName!, StringComparer.Ordinal);
    private static readonly string TypeList = JsonSerializer.Serialize(Types.Keys);

    public async Task<PostingInTransitDto> SummaryAsync(int companyId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<(int Count, DateTime? OldestAt)>(new CommandDefinition("fin.usp_PostingInTransit_Summary",
            new { CompanyId = companyId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return new PostingInTransitDto(row.Count, row.OldestAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null);
    }

    public async Task<IReadOnlyList<PostingRequest?>> ClaimAsync(int companyId, int take, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<(Guid EventId, string EventType, string Payload)>(new CommandDefinition("fin.usp_PostingInTransit_Claim",
            new { CompanyId = companyId, EventTypes = TypeList, Consumer = new DbString { Value = PostEvents.ConsumerName, Length = 200 }, Take = take },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r =>
        {
            var type = Types[r.EventType];
            var evt = (IntegrationEvent)(JsonSerializer.Deserialize(r.Payload, type, Json)
                ?? throw new InvalidOperationException($"Evenimentul {r.EventId} nu are conținut."));
            return PostEvents.Adapters[type](evt);
        }).ToList();
    }
}
