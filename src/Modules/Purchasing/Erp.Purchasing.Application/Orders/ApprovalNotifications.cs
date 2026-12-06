using Erp.Core.Contracts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Orders;

/// <summary>Cine trebuie anuntat pentru nivelul curent al unui document „De aprobat”: aprobatorii si inlocuitorii lor de azi (Nucleu 3.4, A2).</summary>
public sealed record ApprovalRecipients(string? Number, byte Level, DateTime SubmittedAt, IReadOnlyList<int> Approvers, IReadOnlyList<int> Substitutes);

public interface IApprovalRecipientStore
{
    Task<ApprovalRecipients?> GetAsync(int companyId, string documentType, long documentId, CancellationToken ct);

    /// <summary>Documentele „De aprobat” ale firmei si momentul de la care asteapta nivelul curent.</summary>
    Task<IReadOnlyList<WaitingApproval>> WaitingAsync(int companyId, CancellationToken ct);
}

public sealed record WaitingApproval(string DocumentType, long DocumentId, DateTime WaitingSince);

/// <summary>
/// Anunta aprobatorii (si pe inlocuitorii in perioada) ca un referat sau o comanda asteapta decizia nivelului curent. Cheia de deduplicare include nivelul si
/// momentul trimiterii, deci o retrimitere dupa returnare anunta din nou, dar aceeasi trimitere nu dubleaza notificarea.
/// </summary>
public sealed class ApprovalNotifier(IApprovalRecipientStore store, INotificationService notifications, ICurrentContext context)
{
    public const string TypeCode = "Purch.ApprovalPending";

    public const string ChiefRole = "SEF_ACHIZITII";
    public const string AdministratorRole = "ADMIN";

    public Task NotifyAsync(string documentType, long documentId, CancellationToken ct) => SendAsync(documentType, documentId, ApprovalMessage.Pending, ct);

    /// <summary>
    /// Reamintirea unui document nedecis dupa ApprovalReminderHours (A2 3.2 regula 6): aprobatorii si inlocuitorii primesc din nou notificarea, o singura data
    /// pe nivel si trimitere; cu <paramref name="escalate"/> (dupa de trei ori mai mult) si fara inlocuitor, o primeste si Seful achizitiilor
    /// (sau Administratorul, daca Seful e el insusi aprobator).
    /// </summary>
    public Task RemindAsync(string documentType, long documentId, bool escalate, CancellationToken ct) =>
        SendAsync(documentType, documentId, escalate ? ApprovalMessage.Escalation : ApprovalMessage.Reminder, ct);

    private async Task SendAsync(string documentType, long documentId, ApprovalMessage message, CancellationToken ct)
    {
        var recipients = await store.GetAsync(context.CompanyId, documentType, documentId, ct).ConfigureAwait(false);
        if (recipients is null || recipients.Approvers.Count + recipients.Substitutes.Count == 0)
        {
            return;
        }

        var isOrder = documentType == "PurchaseOrder";
        var what = isOrder ? "Comanda" : "Referatul";
        var link = isOrder ? $"/achizitii/comenzi/{documentId}" : $"/achizitii/referate/{documentId}";
        var baseKey = $"approval:{documentType}:{documentId}:{recipients.Level}:{recipients.SubmittedAt:yyyyMMddHHmmss}";
        var key = message == ApprovalMessage.Pending ? baseKey : $"{baseKey}:reminder";
        var title = (message == ApprovalMessage.Pending ? "" : "Reamintire: ") + $"{what} {recipients.Number} așteaptă aprobarea (nivelul {recipients.Level})";

        if (recipients.Approvers.Count > 0)
        {
            await notifications.NotifyUsersAsync(recipients.Approvers, new NotificationDto(TypeCode, title, null, link, documentType, documentId, key), ct).ConfigureAwait(false);
        }

        if (recipients.Substitutes.Count > 0)
        {
            await notifications.NotifyUsersAsync(recipients.Substitutes, new NotificationDto(TypeCode, title, "Îl primiți ca înlocuitor al aprobatorului, pe perioada înlocuirii.", link,
                documentType, documentId, key), ct).ConfigureAwait(false);
        }

        if (message == ApprovalMessage.Escalation && recipients.Substitutes.Count == 0)
        {
            var escalation = new NotificationDto(TypeCode, $"{what} {recipients.Number} așteaptă aprobarea de prea mult timp (nivelul {recipients.Level})",
                "Aprobatorul nu a decis și nu are înlocuitor pe perioada curentă.", link, documentType, documentId, $"{baseKey}:escalation");
            if (await notifications.NotifyRoleAsync(context.CompanyId, ChiefRole, escalation, ct).ConfigureAwait(false) == 0)
            {
                await notifications.NotifyRoleAsync(context.CompanyId, AdministratorRole, escalation, ct).ConfigureAwait(false);
            }
        }
    }

    private enum ApprovalMessage { Pending, Reminder, Escalation }
}

/// <summary>Retrimiterea notificarilor de aprobare ale firmei (A2 3.2 regula 6), rulata de job in contextul de sistem. Intoarce numarul de documente reamintite.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.OrderManage)]
public sealed record RemindPurchaseApprovals : ICommand<int>;

internal sealed class RemindPurchaseApprovalsHandler(IApprovalRecipientStore store, IPurchaseSettingsStore settings, ApprovalNotifier notifier, ICurrentContext context,
    TimeProvider time) : ICommandHandler<RemindPurchaseApprovals, int>
{
    public async Task<int> Handle(RemindPurchaseApprovals request, CancellationToken cancellationToken)
    {
        var hours = (await settings.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false)).ApprovalReminderHours;
        if (hours <= 0)
        {
            return 0;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var reminded = 0;
        foreach (var w in await store.WaitingAsync(context.CompanyId, cancellationToken).ConfigureAwait(false))
        {
            var waited = now - w.WaitingSince;
            if (waited < TimeSpan.FromHours(hours))
            {
                continue;
            }

            await notifier.RemindAsync(w.DocumentType, w.DocumentId, waited >= TimeSpan.FromHours(hours * 3L), cancellationToken).ConfigureAwait(false);
            reminded++;
        }

        return reminded;
    }
}
