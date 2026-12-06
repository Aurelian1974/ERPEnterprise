namespace Erp.Core.Contracts;

/// <summary>
/// O notificare de trimis (02.01, 4.7). TypeCode e tipul din catalogul de preferinte (de exemplu „Core.LicenseExpiring”); Link e o cale relativa a
/// aplicatiei. DedupKey face cererea idempotenta: aceeasi cheie pentru acelasi utilizator nu mai creeaza o notificare (retrimiterile, joburile zilnice).
/// </summary>
public sealed record NotificationDto(string TypeCode, string Title, string? Body = null, string? Link = null, string? EntityType = null, long? EntityId = null,
    string? DedupKey = null);

/// <summary>
/// Notificarile modulelor (02.01, 4.7): se scriu in core.Notification in tranzactia operatiei care le cere, dupa preferintele fiecarui destinatar
/// (in aplicatie; email imediat prin outbox sau in rezumatul zilnic). Firma e cea din contextul curent; in Worker, cea a scope-ului de sistem.
/// Utilizatorii dezactivati sau cu accesul expirat sunt omisi. Intoarce numarul de notificari create (cele deduplicate nu se numara).
/// </summary>
public interface INotificationService
{
    Task<int> NotifyUsersAsync(IReadOnlyList<int> userIds, NotificationDto notification, CancellationToken ct);

    /// <summary>Utilizatorii activi care au rolul dat in firma (sau pe toata instalarea).</summary>
    Task<int> NotifyRoleAsync(int companyId, string roleCode, NotificationDto notification, CancellationToken ct);

    /// <summary>La fel ca <see cref="NotifyUsersAsync"/>, dar pentru firma data (consumatorii de evenimente globale nu au o firma curenta).</summary>
    Task<int> NotifyUsersInCompanyAsync(int companyId, IReadOnlyList<int> userIds, NotificationDto notification, CancellationToken ct);

    /// <summary>La fel, pentru un rol identificat prin id (de exemplu rolul ales intr-o regula de alerta). Un rol fara niciun utilizator activ nu notifica pe nimeni: apelantul alege atunci altul.</summary>
    Task<int> NotifyRoleIdAsync(int companyId, int roleId, NotificationDto notification, CancellationToken ct);

    /// <summary>
    /// Ca <see cref="NotifyRoleAsync"/>, dar un rol fara niciun utilizator activ trimite notificarea rolului de rezerva (de obicei Administratorul). Rezerva se
    /// foloseste doar cand rolul nu are destinatari, nu si cand destinatarii au primit deja cheia de deduplicare (redelivrare, job zilnic): altfel
    /// Administratorul ar primi notificarea a doua zi, desi rolul exista.
    /// </summary>
    Task<int> NotifyRoleOrFallbackAsync(int companyId, string roleCode, string fallbackRoleCode, NotificationDto notification, CancellationToken ct);

    /// <summary>La fel ca <see cref="NotifyRoleOrFallbackAsync"/>, pentru un rol identificat prin id.</summary>
    Task<int> NotifyRoleIdOrFallbackAsync(int companyId, int roleId, string fallbackRoleCode, NotificationDto notification, CancellationToken ct);
}
