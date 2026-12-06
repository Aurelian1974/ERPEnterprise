using Erp.Core.Contracts;

namespace Erp.Finance.Application.Planning;

/// <summary>Cine trebuie anuntat pentru nivelul curent al unei propuneri de plata „In aprobare”: aprobatorii si inlocuitorii lor de azi (Nucleu 3.4, A2).</summary>
public sealed record ProposalRecipients(string Number, byte Level, int SubmissionNo, DateTime WaitingSince, IReadOnlyList<int> Approvers, IReadOnlyList<int> Substitutes);

public interface IProposalRecipientStore
{
    /// <summary>Destinatarii nivelului curent; null daca propunerea nu e in aprobare. Fara aprobatori si fara inlocuitori listele sunt goale.</summary>
    Task<ProposalRecipients?> GetAsync(int companyId, int proposalId, CancellationToken ct);

    /// <summary>Propunerile al caror nivel curent asteapta de la <paramref name="cutoffUtc"/> sau mai mult.</summary>
    Task<IReadOnlyList<int>> AwaitingSinceAsync(int companyId, DateTime cutoffUtc, CancellationToken ct);
}

/// <summary>
/// Notificarile aprobarii propunerilor de plata (F5 4.2, cazuri limita; 02.01, 4.7): la trimitere si la fiecare nivel urmator se anunta aprobatorii (si
/// inlocuitorii), dupa 24 de ore fara decizie se reaminteste o singura data pe nivel si trimitere, iar cand nu ramane nimeni care sa poata aproba
/// (rolul e gol, are doar autorul sau utilizatori dezactivati) se alerteaza Administratorul, ca propunerea sa nu ramana blocata fara semnal.
/// </summary>
public sealed class ProposalApprovalNotifier(IProposalRecipientStore store, INotificationService notifications, ICurrentContext context)
{
    public const string PendingType = "Fin.PaymentProposalPending";
    public const string NoApproverType = "Fin.PaymentProposalNoApprover";
    public const string AdministratorRole = "ADMIN";

    /// <summary>Dupa cat timp fara decizie se reaminteste nivelul curent.</summary>
    public static readonly TimeSpan ReminderAfter = TimeSpan.FromHours(24);

    public Task<int> NotifyAsync(int proposalId, CancellationToken ct) => SendAsync(proposalId, reminder: false, ct);

    public Task<int> RemindAsync(int proposalId, CancellationToken ct) => SendAsync(proposalId, reminder: true, ct);

    private async Task<int> SendAsync(int proposalId, bool reminder, CancellationToken ct)
    {
        var recipients = await store.GetAsync(context.CompanyId, proposalId, ct).ConfigureAwait(false);
        if (recipients is null)
        {
            return 0;
        }

        var link = $"/finante/planificare/propuneri/{proposalId}";
        var key = $"proposal:{proposalId}:{recipients.SubmissionNo}:{recipients.Level}:{(reminder ? "reminder" : "pending")}";
        if (recipients.Approvers.Count + recipients.Substitutes.Count == 0)
        {
            return await notifications.NotifyRoleAsync(context.CompanyId, AdministratorRole, new NotificationDto(NoApproverType,
                $"Propunerea de plată {recipients.Number} nu are cine să o aprobe",
                $"Nivelul {recipients.Level} cere un aprobator, dar rolul din regula de aprobare nu are niciun utilizator activ care s-o poată decide. Alocați rolul sau schimbați regula.",
                link, "PaymentProposal", proposalId, $"{key}:admin"), ct).ConfigureAwait(false);
        }

        var title = reminder ? $"Reamintire: propunerea de plată {recipients.Number} așteaptă aprobarea (nivelul {recipients.Level})"
            : $"Propunerea de plată {recipients.Number} așteaptă aprobarea (nivelul {recipients.Level})";
        var sent = 0;
        if (recipients.Approvers.Count > 0)
        {
            sent += await notifications.NotifyUsersAsync(recipients.Approvers, new NotificationDto(PendingType, title, null, link, "PaymentProposal", proposalId, key), ct)
                .ConfigureAwait(false);
        }

        if (recipients.Substitutes.Count > 0)
        {
            sent += await notifications.NotifyUsersAsync(recipients.Substitutes, new NotificationDto(PendingType, title,
                "Îl primiți ca înlocuitor al aprobatorului, pe perioada înlocuirii.", link, "PaymentProposal", proposalId, key), ct).ConfigureAwait(false);
        }

        return sent;
    }
}

/// <summary>
/// Reamintirea aprobatorilor (F5 4.2): propunerile al caror nivel curent asteapta de 24 de ore sau mai mult, o singura data pe nivel si trimitere
/// (cheia de deduplicare a notificarii). Ruleaza din job, in contextul de sistem al firmei. Intoarce numarul de notificari create.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PaymentProposalApprove)]
public sealed record RemindPaymentProposalApprovers : ICommand<int>;

internal sealed class RemindPaymentProposalApproversHandler(IProposalRecipientStore store, ProposalApprovalNotifier notifier, ICurrentContext context, TimeProvider time)
    : ICommandHandler<RemindPaymentProposalApprovers, int>
{
    public async Task<int> Handle(RemindPaymentProposalApprovers request, CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow().UtcDateTime - ProposalApprovalNotifier.ReminderAfter;
        var sent = 0;
        foreach (var id in await store.AwaitingSinceAsync(context.CompanyId, cutoff, cancellationToken).ConfigureAwait(false))
        {
            sent += await notifier.RemindAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return sent;
    }
}
