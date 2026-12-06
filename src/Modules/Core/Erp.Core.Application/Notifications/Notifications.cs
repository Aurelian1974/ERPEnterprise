using Erp.Core.Application.Users;
using Erp.Core.Contracts;

namespace Erp.Core.Application.Notifications;

/// <summary>O notificare in clopotelul din antet; ReadAt gol = necitita.</summary>
public sealed record NotificationItemDto(long Id, string TypeCode, string Title, string? Body, string? Link, string? EntityType, long? EntityId,
    DateTime CreatedAt, DateTime? ReadAt);

/// <param name="Unread">Cate notificari necitite are utilizatorul in firma curenta (insigna clopotelului).</param>
public sealed record NotificationListDto(IReadOnlyList<NotificationItemDto> Items, int Unread);

/// <summary>Notificarile utilizatorului curent, in firma curenta, cele mai noi intai (clopotelul din antet).</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record GetMyNotifications(bool UnreadOnly = false, int Skip = 0, int Take = 20) : IQuery<NotificationListDto>;

/// <summary>Marcheaza o notificare ca citita; a altui utilizator sau deja citita nu da eroare.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.NotificationManageOwn)]
public sealed record MarkNotificationRead(long Id) : ICommand<bool>;

/// <summary>Marcheaza ca citite toate notificarile utilizatorului din firma curenta.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.NotificationManageOwn)]
public sealed record MarkAllNotificationsRead : ICommand<bool>;

/// <summary>Citirea si marcarea notificarilor prin procedurile core.usp_Notification_*.</summary>
public interface INotificationStore
{
    Task<NotificationListDto> ListAsync(int userId, int companyId, bool unreadOnly, int skip, int take, CancellationToken ct);

    /// <summary>Marcheaza o notificare (id dat) sau pe toate (null); intoarce cate s-au schimbat.</summary>
    Task<int> MarkReadAsync(int userId, int companyId, long? id, CancellationToken ct);
}

/// <summary>Cum se aplica preferintele unui utilizator unei notificari (4.7 pasul 3).</summary>
public static class NotificationDelivery
{
    public const byte NoEmail = 0;
    public const byte EmailImmediate = 1;
    public const byte EmailDigestPending = 2;

    /// <summary>
    /// In aplicatie si modul emailului pentru un tip: tipurile critice apar mereu in aplicatie; fara adresa de email nu se trimite email.
    /// Un tip necunoscut de catalog se trateaza ca unul obisnuit (in aplicatie, fara email) pana isi inregistreaza modulul preferintele.
    /// </summary>
    public static (bool InApp, byte EmailMode) Resolve(string? preferencesJson, string typeCode, bool hasEmail)
    {
        var effective = NotificationPreferenceRules.Effective(preferencesJson).FirstOrDefault(p => string.Equals(p.Code, typeCode, StringComparison.Ordinal));
        if (effective is null)
        {
            return (true, NoEmail);
        }

        var mode = !effective.Email || !hasEmail
            ? NoEmail
            : string.Equals(effective.EmailMode, EmailModes.Immediate, StringComparison.Ordinal) ? EmailImmediate : EmailDigestPending;
        return (effective.InApp, mode);
    }
}

internal sealed class GetMyNotificationsHandler(INotificationStore store, ICurrentContext context) : IQueryHandler<GetMyNotifications, NotificationListDto>
{
    public Task<NotificationListDto> Handle(GetMyNotifications request, CancellationToken cancellationToken) =>
        store.ListAsync(context.UserId, context.CompanyId, request.UnreadOnly, Math.Max(0, request.Skip), Math.Clamp(request.Take, 1, 100), cancellationToken);
}

internal sealed class MarkNotificationReadHandler(INotificationStore store, ICurrentContext context) : ICommandHandler<MarkNotificationRead, bool>
{
    public async Task<bool> Handle(MarkNotificationRead request, CancellationToken cancellationToken) =>
        await store.MarkReadAsync(context.UserId, context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) > 0;
}

internal sealed class MarkAllNotificationsReadHandler(INotificationStore store, ICurrentContext context) : ICommandHandler<MarkAllNotificationsRead, bool>
{
    public async Task<bool> Handle(MarkAllNotificationsRead request, CancellationToken cancellationToken) =>
        await store.MarkReadAsync(context.UserId, context.CompanyId, null, cancellationToken).ConfigureAwait(false) > 0;
}
