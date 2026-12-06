using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Notifications;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Notifications;

/// <summary>Notificarile prin procedurile core.usp_Notification_* (NET-06), in tranzactia cererii.</summary>
public sealed class NotificationStore(IDbSession session) : INotificationStore
{
    public async Task<NotificationListDto> ListAsync(int userId, int companyId, bool unreadOnly, int skip, int take, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("core.usp_Notification_List",
            new { UserId = userId, CompanyId = Company(companyId), UnreadOnly = unreadOnly, Skip = skip, Take = take }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<Row>().ConfigureAwait(false)).ToList();
        var unread = await grid.ReadSingleAsync<int>().ConfigureAwait(false);
        return new NotificationListDto([.. rows.Select(r => new NotificationItemDto(r.Id, r.TypeCode, r.Title, r.Body, r.Link, r.EntityType, r.EntityId,
            DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), r.ReadAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null))], unread);
    }

    public Task<int> MarkReadAsync(int userId, int companyId, long? id, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(new CommandDefinition("core.usp_Notification_MarkRead",
            new { UserId = userId, CompanyId = Company(companyId), Id = id }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct));

    internal static int? Company(int companyId) => companyId == 0 ? null : companyId;

    private sealed record Row(long Id, string TypeCode, string Title, string? Body, string? Link, string? EntityType, long? EntityId, DateTime CreatedAt,
        DateTime? ReadAt);
}

/// <summary>
/// INotificationService (02.01, 4.7): destinatarii se afla prin core.usp_Notification_Recipients, preferintele fiecaruia hotarasc ce se scrie, iar emailul
/// imediat intra in outbox prin IEmailOutbox, in aceeasi tranzactie. Emailul rezumatului zilnic ramane in asteptare (EmailMode 2).
/// </summary>
public sealed class NotificationService(IDbSession session, IEmailOutbox emails, ICurrentContext context) : INotificationService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<int> NotifyUsersAsync(IReadOnlyList<int> userIds, NotificationDto notification, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        return userIds.Count == 0
            ? Task.FromResult(0)
            : SendAsync(context.CompanyId, null, null, JsonSerializer.Serialize(userIds.Distinct(), Json), notification, ct);
    }

    public Task<int> NotifyUsersInCompanyAsync(int companyId, IReadOnlyList<int> userIds, NotificationDto notification, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        return userIds.Count == 0
            ? Task.FromResult(0)
            : SendAsync(companyId, null, null, JsonSerializer.Serialize(userIds.Distinct(), Json), notification, ct);
    }

    public Task<int> NotifyRoleAsync(int companyId, string roleCode, NotificationDto notification, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roleCode);
        return SendAsync(companyId, roleCode, null, null, notification, ct);
    }

    public Task<int> NotifyRoleIdAsync(int companyId, int roleId, NotificationDto notification, CancellationToken ct) =>
        SendAsync(companyId, null, roleId, null, notification, ct);

    public Task<int> NotifyRoleOrFallbackAsync(int companyId, string roleCode, string fallbackRoleCode, NotificationDto notification, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roleCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackRoleCode);
        return SendAsync(companyId, roleCode, null, null, notification, ct, fallbackRoleCode);
    }

    public Task<int> NotifyRoleIdOrFallbackAsync(int companyId, int roleId, string fallbackRoleCode, NotificationDto notification, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackRoleCode);
        return SendAsync(companyId, null, roleId, null, notification, ct, fallbackRoleCode);
    }

    private async Task<int> SendAsync(int companyId, string? roleCode, int? roleId, string? userIdsJson, NotificationDto notification, CancellationToken ct,
        string? fallbackRoleCode = null)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var recipients = (await session.Connection.QueryAsync<Recipient>(new CommandDefinition("core.usp_Notification_Recipients",
            new { CompanyId = NotificationStore.Company(companyId), RoleCode = roleCode, RoleId = roleId, UserIds = userIdsJson }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        if (recipients.Count == 0)
        {
            return fallbackRoleCode is null ? 0 : await SendAsync(companyId, fallbackRoleCode, null, null, notification, ct).ConfigureAwait(false);
        }

        var plan = recipients.ToDictionary(r => r.UserId, r =>
        {
            var (inApp, mode) = Application.Notifications.NotificationDelivery.Resolve(r.NotificationPreferences, notification.TypeCode,
                !string.IsNullOrWhiteSpace(r.Email));
            return new { r.UserId, r.Email, InApp = inApp, EmailMode = mode };
        });
        var created = (await session.Connection.QueryAsync<Created>(new CommandDefinition("core.usp_Notification_Create", new
        {
            CompanyId = NotificationStore.Company(companyId),
            notification.TypeCode,
            Title = Trim(notification.Title, 200),
            Body = notification.Body is null ? null : Trim(notification.Body, 1000),
            Link = notification.Link is null ? null : Trim(notification.Link, 400),
            notification.EntityType,
            notification.EntityId,
            notification.DedupKey,
            Recipients = JsonSerializer.Serialize(plan.Values.Select(p => new { p.UserId, p.InApp, p.EmailMode }), Json),
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();

        foreach (var row in created.Where(c => c.EmailMode == Application.Notifications.NotificationDelivery.EmailImmediate))
        {
            var email = plan[row.UserId].Email!;
            await emails.EnqueueAsync(new EmailRequest(email, null, notification.Title, notification.Body ?? notification.Title, false, [], "Notification", row.Id), ct)
                .ConfigureAwait(false);
        }

        return created.Count;
    }

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];

    private sealed record Recipient(int UserId, string? Email, string? NotificationPreferences);

    private sealed record Created(long Id, int UserId, byte EmailMode);
}
