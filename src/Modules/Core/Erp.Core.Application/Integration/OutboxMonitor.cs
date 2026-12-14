using Erp.Core.Application.Audit;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Integration;

/// <summary>Starea unui mesaj outbox (core.Outbox.Status; 02.01, 4.5).</summary>
public static class OutboxStatus
{
    public const byte Pending = 0;
    public const byte Processed = 1;
    public const byte Failed = 2;
}

/// <summary>Contoarele monitorului de integrari (macheta 07i). AverageProcessingMs = de la scriere la livrare, pe ultimele 24 de ore.</summary>
public sealed record OutboxSummaryDto(int Pending, DateTime? OldestPendingAt, int Failed, int ProcessedLast24h, long? AverageProcessingMs);

/// <summary>Un rand din lista monitorului. DurationMs = de la scriere la livrare, doar pentru cele procesate.</summary>
public sealed record OutboxMessageRowDto(long Id, DateTime CreatedAt, string EventType, int EventVersion, string? CompanyName, byte Status, int Attempts,
    DateTime? ProcessedAt, long? DurationMs, string? LastError);

/// <summary>Pagina listei si tipurile de evenimente vizibile (pentru filtru).</summary>
public sealed record OutboxPageDto(IReadOnlyList<OutboxMessageRowDto> Items, int Total, IReadOnlyList<string> EventTypes);

/// <summary>Un consumator care a procesat deja mesajul (core.InboxProcessed); la reluare nu ruleaza din nou.</summary>
public sealed record OutboxConsumerDto(string Consumer, DateTime ProcessedAt);

/// <summary>Detaliul unui mesaj: continutul (JSON), ultima eroare si consumatorii care l-au procesat.</summary>
public sealed record OutboxMessageDetailDto(long Id, Guid EventId, string EventType, int EventVersion, int? CompanyId, string? CompanyName,
    Guid CorrelationId, DateTime OccurredAt, DateTime CreatedAt, byte Status, int Attempts, DateTime? NextAttemptAt, DateTime? ProcessedAt,
    string? LastError, string Payload, IReadOnlyList<OutboxConsumerDto> Consumers);

public sealed record OutboxRetryResultDto(int Retried);

public sealed record OutboxSearchCriteria(int UserId, byte? Status, string? EventType, DateTime? From, DateTime? To, string? Search, int Offset,
    int PageSize);

/// <summary>Monitorul outbox-ului prin core.usp_Outbox_Summary / _Search / _Get / _Retry (NET-06); vizibilitatea pe firme e in SQL.</summary>
public interface IOutboxMonitorStore
{
    Task<OutboxSummaryDto> GetSummaryAsync(int userId, DateTime now, CancellationToken ct);

    Task<OutboxPageDto> SearchAsync(OutboxSearchCriteria criteria, CancellationToken ct);

    Task<OutboxMessageDetailDto?> GetAsync(int userId, long id, CancellationToken ct);

    /// <summary>Ids null = toate esuatele vizibile; 50090 daca nu s-a reluat nimic.</summary>
    Task<int> RetryAsync(int userId, IReadOnlyCollection<long>? ids, CancellationToken ct);
}

/// <summary>Configurare › Integrari: contoarele (si contorul tab-ului, numarul esuatelor).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.IntegrationMonitor)]
public sealed record GetOutboxSummary : IQuery<OutboxSummaryDto>;

/// <summary>Lista mesajelor, cele mai noi intai. Status: 0 in asteptare, 1 procesat, 2 esuat; From inclusiv, To exclusiv.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.IntegrationMonitor)]
public sealed record SearchOutbox(byte? Status = null, string? EventType = null, DateTimeOffset? From = null, DateTimeOffset? To = null,
    string? Search = null, int Page = 1, int PageSize = 50) : IQuery<OutboxPageDto>;

[Module("Core")]
[RequiresPermission(CorePermissions.IntegrationMonitor)]
public sealed record GetOutboxMessage(long Id) : IQuery<OutboxMessageDetailDto>;

/// <summary>Reia mesajele esuate alese (Ids) sau, fara Ids, toate esuatele vizibile („Reîncearcă toate eșuatele”).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.IntegrationMonitor)]
[Audited("Core.Outbox.Retry")]
public sealed record RetryOutboxMessages(IReadOnlyList<long>? Ids) : ICommand<OutboxRetryResultDto>;

internal sealed class SearchOutboxValidator : AbstractValidator<SearchOutbox>
{
    public SearchOutboxValidator()
    {
        RuleFor(x => x.Status).Must(s => s is null or <= OutboxStatus.Failed).WithMessage("Starea este 0 (în așteptare), 1 (procesat) sau 2 (eșuat).");
    }
}

internal sealed class RetryOutboxMessagesValidator : AbstractValidator<RetryOutboxMessages>
{
    public RetryOutboxMessagesValidator()
    {
        RuleFor(x => x.Ids).Must(ids => ids is null || ids.Count <= 1000).WithMessage("Se pot relua cel mult 1.000 de mesaje odată.");
    }
}

internal sealed class GetOutboxSummaryHandler(IOutboxMonitorStore store, ICurrentContext context, TimeProvider clock)
    : IQueryHandler<GetOutboxSummary, OutboxSummaryDto>
{
    public Task<OutboxSummaryDto> Handle(GetOutboxSummary request, CancellationToken cancellationToken) =>
        store.GetSummaryAsync(context.UserId, clock.GetUtcNow().UtcDateTime, cancellationToken);
}

internal sealed class SearchOutboxHandler(IOutboxMonitorStore store, ICurrentContext context) : IQueryHandler<SearchOutbox, OutboxPageDto>
{
    public Task<OutboxPageDto> Handle(SearchOutbox request, CancellationToken cancellationToken)
    {
        var (offset, size) = AuditSearchText.Page(request.Page, request.PageSize);
        return store.SearchAsync(new OutboxSearchCriteria(context.UserId, request.Status,
            string.IsNullOrWhiteSpace(request.EventType) ? null : request.EventType.Trim(), request.From?.UtcDateTime, request.To?.UtcDateTime,
            AuditSearchText.Like(request.Search), offset, size), cancellationToken);
    }
}

internal sealed class GetOutboxMessageHandler(IOutboxMonitorStore store, ICurrentContext context) : IQueryHandler<GetOutboxMessage, OutboxMessageDetailDto>
{
    public async Task<OutboxMessageDetailDto> Handle(GetOutboxMessage request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.UserId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ENTITY_NOT_FOUND", "Mesajul nu există.");
}

internal sealed class RetryOutboxMessagesHandler(IOutboxMonitorStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RetryOutboxMessages, OutboxRetryResultDto>
{
    public async Task<OutboxRetryResultDto> Handle(RetryOutboxMessages request, CancellationToken cancellationToken)
    {
        var ids = request.Ids is { Count: > 0 } list ? list.Distinct().ToArray() : null;
        var retried = await store.RetryAsync(context.UserId, ids, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.Outbox", ids is { Length: 1 } ? ids[0] : null, new { Ids = ids, All = ids is null, Retried = retried });
        return new OutboxRetryResultDto(retried);
    }
}
