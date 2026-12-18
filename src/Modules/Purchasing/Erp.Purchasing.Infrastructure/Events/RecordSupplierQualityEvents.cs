using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul LotStareSchimbata (02.04, A7 5.2): lotul respins din carantina (trecerea din carantina in blocat) se noteaza pe furnizorul lui,
/// pentru nota de calitate din performanta lunara. Idempotent: un lot se noteaza o singura data.
/// </summary>
public sealed class RecordRejectedLot(IDbSession session) : IIntegrationEventHandler<LotStareSchimbata>
{
    public async Task HandleAsync(LotStareSchimbata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.SupplierPartnerId is not { } supplier || evt.FromStatus != LotStatus.Quarantine || evt.ToStatus != LotStatus.Blocked)
        {
            return;
        }

        await SupplierQualityEvents.RecordAsync(session, evt, supplier, SupplierQualityEvents.RejectedLot, evt.LotId, evt.LotCode, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Consumatorul RetragereValidata (02.04, A7 5.2): retragerea cu sursa „furnizorul” se noteaza pe furnizorul lotului. Retragerile cerute de
/// autoritate sau pornite dintr-o reclamatie proprie nu intra in nota furnizorului. Idempotent: o retragere se noteaza o singura data.
/// </summary>
public sealed class RecordSupplierRecall(IDbSession session) : IIntegrationEventHandler<RetragereValidata>
{
    public async Task HandleAsync(RetragereValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.SupplierPartnerId is not { } supplier || evt.SourceKind != RetragereValidata.SourceSupplier)
        {
            return;
        }

        await SupplierQualityEvents.RecordAsync(session, evt, supplier, SupplierQualityEvents.Recall, evt.RecallId, evt.Number, ct).ConfigureAwait(false);
    }
}

internal static class SupplierQualityEvents
{
    public const byte RejectedLot = 1;
    public const byte Recall = 2;
    private const int ReferenceLength = 60;

    public static Task RecordAsync(IDbSession session, IntegrationEvent evt, int partnerId, byte kind, int sourceId, string? reference, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("purch.usp_SupplierQualityEvent_Record", new
        {
            evt.CompanyId,
            PartnerId = partnerId,
            Kind = kind,
            SourceId = sourceId,
            Reference = reference is { Length: > ReferenceLength } ? reference[..ReferenceLength] : reference,
            // Luna notei de calitate e a zilei Romaniei a evenimentului (NET-29).
            EventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(evt.OccurredAtUtc, DateTimeKind.Utc), RomaniaTime.Zone))
                .ToDateTime(TimeOnly.MinValue),
        }, session.RequireTransaction(), commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
