using System.Data;
using Dapper;
using Erp.Core.Contracts;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul UtilizatorDezactivat (02.04, A2 5.2): documentele „De aprobat” (referate, comenzi) ale caror aprobator desemnat a fost dezactivat trec la
/// inlocuitorii lui de azi (core.fn_ActingUsers le da dreptul de decizie), care sunt anuntati. Fara inlocuitor si fara alt aprobator activ pe nivel, le primeste
/// Seful achizitiilor, iar fara el Administratorul. Regulile cu utilizatori anume ramase sub MinApprovers merg la aceiasi, ca sa fie corectate. Idempotent pe cheia
/// de deduplicare a notificarii (02.01, 4.5).
/// </summary>
public sealed class ApprovalsOnUserDeactivated(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<UtilizatorDezactivat>
{
    private const string ChiefRole = "SEF_ACHIZITII";
    private const string AdminRole = "ADMIN";

    public async Task HandleAsync(UtilizatorDezactivat evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        using var sets = await session.Connection.QueryMultipleAsync(new CommandDefinition("purch.usp_PurchaseApproval_UserDeactivated", new { evt.UserId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var documents = (await sets.ReadAsync<DocumentRow>().ConfigureAwait(false)).ToList();
        var rules = (await sets.ReadAsync<RuleRow>().ConfigureAwait(false)).ToList();

        foreach (var d in documents)
        {
            var link = d.DocumentType == "PurchaseOrder" ? $"/achizitii/comenzi/{d.DocumentId}" : $"/achizitii/referate/{d.DocumentId}";
            var what = d.DocumentType == "PurchaseOrder" ? "Comanda" : "Referatul";
            var key = $"approver-left:{d.DocumentType}:{d.DocumentId}:{d.Level}:{evt.UserId}";
            var substitutes = (d.SubstituteIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
            if (substitutes.Count > 0)
            {
                await notifications.NotifyUsersInCompanyAsync(d.CompanyId, substitutes, new NotificationDto("Purch.ApprovalPending", $"{what} {d.Number} așteaptă aprobarea dumneavoastră",
                    "Aprobatorul al cărui înlocuitor sunteți a fost dezactivat; documentul vi s-a mutat pe perioada înlocuirii.", link, d.DocumentType, d.DocumentId, key), ct).ConfigureAwait(false);
            }
            else if (d.ApproverKind == 3 || d.ActiveApprovers == 0)
            {
                await NotifyChiefAsync(d.CompanyId, new NotificationDto("Purch.ApprovalPending", $"{what} {d.Number} nu mai are aprobator activ",
                    $"Aprobatorul nivelului {d.Level} a fost dezactivat și nu are înlocuitor. Desemnați alt aprobator în regulile de aprobare.", link, d.DocumentType, d.DocumentId, key), ct)
                    .ConfigureAwait(false);
            }
        }

        foreach (var r in rules)
        {
            await NotifyChiefAsync(r.CompanyId, new NotificationDto("Purch.ApprovalPending", "Regulă de aprobare cu prea puțini aprobatori activi",
                $"Regula nivelului {r.Level} ({r.DocumentType}) cere {r.MinApprovers} aprobatori, dar mai are {r.ActiveApprovers} activi.", "/achizitii/reguli-aprobare", null, null,
                $"approver-rule:{r.CompanyId}:{r.DocumentType}:{r.Level}:{evt.UserId}"), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Seful achizitiilor; fara niciun utilizator activ cu acest rol, Administratorul (02.01, 4.7).</summary>
    private async Task NotifyChiefAsync(int companyId, NotificationDto notification, CancellationToken ct)
    {
        if (await notifications.NotifyRoleAsync(companyId, ChiefRole, notification, ct).ConfigureAwait(false) == 0)
        {
            await notifications.NotifyRoleAsync(companyId, AdminRole, notification, ct).ConfigureAwait(false);
        }
    }

    private sealed record DocumentRow(int CompanyId, string DocumentType, long DocumentId, string? Number, byte Level, int ActiveApprovers, byte ApproverKind, string? SubstituteIds);

    private sealed record RuleRow(int CompanyId, string DocumentType, byte Level, byte MinApprovers, int ActiveApprovers);
}
