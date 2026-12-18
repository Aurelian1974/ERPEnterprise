using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Declarations;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Contracts.Planning;

namespace Erp.Finance.Infrastructure.Events;

/// <summary>Codurile rolurilor de sistem ale Finantelor la care ajung notificarile (seed 02_Roles).</summary>
internal static class FinanceNotificationRoles
{
    public const string ChiefAccountant = "CONTABIL_SEF";
    public const string Accountant = "CONTABIL";
    public const string Cashier = "CASIER";
    public const string Administrator = "ADMIN";
}

/// <summary>Un document nu a putut fi contat si a intrat in coada „De contat” (C2 4.4): Contabilul sef, o data pe eveniment (02.01, 4.7).</summary>
public sealed class NotifyPostingFailed(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<ContareEsuata>
{
    public async Task HandleAsync(ContareEsuata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        var document = string.IsNullOrWhiteSpace(evt.SourceDocumentNumber) ? evt.SourceDocumentType ?? evt.EventType : $"{evt.SourceDocumentType} {evt.SourceDocumentNumber}";
        await notifications.NotifyRoleAsync(evt.CompanyId, FinanceNotificationRoles.ChiefAccountant, new NotificationDto("Fin.PostingFailed",
            "Un document nu a putut fi contat", $"{document} (data contabilă {evt.AccountingDate:dd.MM.yyyy}) așteaptă în coada „De contat”.",
            "/finante/contabilitate/de-contat", evt.SourceDocumentType, evt.SourceDocumentId, $"posting-failed:{evt.SourceEventId}"), ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Soldul prognozat a trecut sub pragul unei reguli de alerta (F5 3.7): rolul ales in regula; fara rol ales sau cu un rol fara niciun utilizator
/// activ, Administratorul (02.01, 4.7), ca alerta sa nu se piarda.
/// </summary>
public sealed class NotifyCashFlowAlert(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<AlertaCashFlow>
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task HandleAsync(AlertaCashFlow evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        var body = string.Create(Romanian, $"Soldul prognozat scade la {evt.ForecastBalanceRon:N2} lei pe {evt.Date:dd.MM.yyyy}, sub pragul de {evt.MinBalanceRon:N2} lei.");
        if (evt.CauseCategoryCode is { Length: > 0 } cause)
        {
            body += $" Cauza principală: {cause}.";
        }

        var notification = new NotificationDto("Fin.CashFlowAlert", "Alertă de cash-flow", body, DedupKey: $"cashflow-alert:{evt.EventId}");
        if (evt.NotifyRoleId is { } roleId)
        {
            await notifications.NotifyRoleIdOrFallbackAsync(evt.CompanyId, roleId, FinanceNotificationRoles.Administrator, notification, ct).ConfigureAwait(false);
        }
        else
        {
            await notifications.NotifyRoleAsync(evt.CompanyId, FinanceNotificationRoles.Administrator, notification, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Ziua de casa ramasa deschisa la inchiderea automata (F1 4.2): casierii si contabilii firmei, o data pe casa si zi (02.01, 4.7).</summary>
public sealed class NotifyCashDayLeftOpen(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<ZiDeCasaLasataDeschisa>
{
    public async Task HandleAsync(ZiDeCasaLasataDeschisa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        var why = evt.Reason switch
        {
            "FIN_CASH_DAY_HAS_DRAFTS" => "are documente în ciornă",
            "FIN_CASH_PREVIOUS_DAY_OPEN" => "ziua anterioară e încă deschisă",
            _ => "soldul ar deveni negativ",
        };
        var notification = new NotificationDto("Fin.CashDayLeftOpen", $"Ziua de casă {evt.Day:dd.MM.yyyy} a rămas deschisă",
            $"Casa {evt.AccountCode} nu s-a închis automat: {why}. Rezolvați și închideți ziua.", "/finante/trezorerie/casa", "TreasuryAccount", evt.TreasuryAccountId,
            $"cash-open:{evt.TreasuryAccountId}:{evt.Day:yyyyMMdd}");
        await notifications.NotifyRoleAsync(evt.CompanyId, FinanceNotificationRoles.Cashier, notification, ct).ConfigureAwait(false);
        await notifications.NotifyRoleAsync(evt.CompanyId, FinanceNotificationRoles.Accountant, notification, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Fisierul unei declaratii a fost generat (DeclaratieGenerata, C4 5.1): Contabilul sef (Administratorul, fara Contabil sef activ) e anuntat ca
/// declaratia e gata de semnat si depus, cu termenul; o data pe declaratie generata.
/// </summary>
public sealed class NotifyTaxReturnGenerated(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<DeclaratieGenerata>
{
    public Task HandleAsync(DeclaratieGenerata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        var kind = evt.Kind == 2 ? "rectificativă " : string.Empty;
        var body = string.Create(CultureInfo.InvariantCulture, $"{evt.FormCode} {kind}pentru {evt.PeriodFrom:dd.MM.yyyy}–{evt.PeriodTo:dd.MM.yyyy} e generată; semnați-o și depuneți-o")
            + (evt.DueDate is { } due ? string.Create(CultureInfo.InvariantCulture, $" până la {due:dd.MM.yyyy}.") : ".");
        var notification = new NotificationDto("Fin.TaxReturnGenerated", $"Declarația {evt.FormCode} e generată", body, "/finante/declaratii/calendar", "TaxReturn",
            evt.ReturnId, $"tax-generated:{evt.EventId}");
        return notifications.NotifyRoleOrFallbackAsync(evt.CompanyId, FinanceNotificationRoles.ChiefAccountant, FinanceNotificationRoles.Administrator, notification, ct);
    }
}

/// <summary>Luna unei declaratii depuse s-a redeschis (DeclaratieDeVerificat, C4 4.5, 5.1): Contabilul sef verifica, dupa reinchidere, daca e nevoie de rectificativa.</summary>
public sealed class NotifyTaxReturnReview(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<DeclaratieDeVerificat>
{
    public Task HandleAsync(DeclaratieDeVerificat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        var body = string.Create(CultureInfo.InvariantCulture, $"{evt.FormCode} pentru {evt.PeriodFrom:dd.MM.yyyy}–{evt.PeriodTo:dd.MM.yyyy}: {evt.Reason} ")
            + "După reînchidere, declarația se recalculează; dacă cifrele s-au schimbat, creați rectificativa.";
        var notification = new NotificationDto("Fin.TaxReturnReview", $"Declarația {evt.FormCode} e de verificat", body, "/finante/declaratii/calendar", "TaxReturn",
            evt.ReturnId, $"tax-review:{evt.EventId}");
        return notifications.NotifyRoleOrFallbackAsync(evt.CompanyId, FinanceNotificationRoles.ChiefAccountant, FinanceNotificationRoles.Administrator, notification, ct);
    }
}

/// <summary>
/// Situatiile financiare anuale au fost depuse (SituatiiFinanciareDepuse, C5 5.1; consumatorul C3, C5.2b): Contabilul sef primeste propunerea de
/// blocare a anului, cu numarul recipisei; blocarea ramane actiunea lui (drept separat, C3), nu se face automat. Raportarea semestriala nu
/// propune nimic. O data pe eveniment.
/// </summary>
public sealed class ProposeYearLockOnStatementsSubmitted(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<Erp.Finance.Contracts.Reporting.SituatiiFinanciareDepuse>
{
    public Task HandleAsync(Erp.Finance.Contracts.Reporting.SituatiiFinanciareDepuse evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Kind != 1)
        {
            return Task.CompletedTask;
        }

        var body = string.Create(CultureInfo.InvariantCulture,
            $"Situațiile financiare {evt.Year} sunt depuse (recipisa {evt.RegistrationNumber}). Propunere: blocați anul {evt.Year}, ca nicio notă să nu-l mai modifice.");
        var notification = new NotificationDto("Fin.StatementsSubmitted", string.Create(CultureInfo.InvariantCulture, $"Blocați anul {evt.Year}?"), body,
            "/finante/inchideri/anul", "FiscalYear", evt.Year, $"statements-submitted:{evt.EventId}");
        return notifications.NotifyRoleOrFallbackAsync(evt.CompanyId, FinanceNotificationRoles.ChiefAccountant, FinanceNotificationRoles.Administrator, notification, ct);
    }
}
