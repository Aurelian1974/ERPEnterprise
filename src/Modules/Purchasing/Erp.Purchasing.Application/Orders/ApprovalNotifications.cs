using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Orders;

/// <summary>Cine trebuie anuntat pentru nivelul curent al unui document „De aprobat”: aprobatorii si inlocuitorii lor de azi (Nucleu 3.4, A2).</summary>
public sealed record ApprovalRecipients(string? Number, byte Level, DateTime SubmittedAt, IReadOnlyList<int> Approvers, IReadOnlyList<int> Substitutes);

public interface IApprovalRecipientStore
{
    Task<ApprovalRecipients?> GetAsync(int companyId, string documentType, long documentId, CancellationToken ct);
}

/// <summary>
/// Anunta aprobatorii (si pe inlocuitorii in perioada) ca un referat sau o comanda asteapta decizia nivelului curent. Cheia de deduplicare include nivelul si
/// momentul trimiterii, deci o retrimitere dupa returnare anunta din nou, dar aceeasi trimitere nu dubleaza notificarea.
/// </summary>
public sealed class ApprovalNotifier(IApprovalRecipientStore store, INotificationService notifications, ICurrentContext context)
{
    public const string TypeCode = "Purch.ApprovalPending";

    public async Task NotifyAsync(string documentType, long documentId, CancellationToken ct)
    {
        var recipients = await store.GetAsync(context.CompanyId, documentType, documentId, ct).ConfigureAwait(false);
        if (recipients is null || recipients.Approvers.Count + recipients.Substitutes.Count == 0)
        {
            return;
        }

        var isOrder = documentType == "PurchaseOrder";
        var what = isOrder ? "Comanda" : "Referatul";
        var link = isOrder ? $"/achizitii/comenzi/{documentId}" : $"/achizitii/referate/{documentId}";
        var key = $"approval:{documentType}:{documentId}:{recipients.Level}:{recipients.SubmittedAt:yyyyMMddHHmmss}";
        var title = $"{what} {recipients.Number} așteaptă aprobarea (nivelul {recipients.Level})";

        if (recipients.Approvers.Count > 0)
        {
            await notifications.NotifyUsersAsync(recipients.Approvers, new NotificationDto(TypeCode, title, null, link, documentType, documentId, key), ct).ConfigureAwait(false);
        }

        if (recipients.Substitutes.Count > 0)
        {
            await notifications.NotifyUsersAsync(recipients.Substitutes, new NotificationDto(TypeCode, title, "Îl primiți ca înlocuitor al aprobatorului, pe perioada înlocuirii.", link,
                documentType, documentId, key), ct).ConfigureAwait(false);
        }
    }
}
