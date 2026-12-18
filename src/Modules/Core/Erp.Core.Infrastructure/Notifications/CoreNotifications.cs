using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Dapper;
using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Notifications;

/// <summary>Tipurile si legaturile notificarilor trimise de Nucleu (02.01, 4.7 pasul 4), ca testele si joburile sa le foloseasca la fel.</summary>
public static class CoreNotificationLinks
{
    public const string Users = "/admin/utilizatori";
    public const string License = "/admin/config/licenta";
    public const string Integrations = "/admin/config/integrari";
}

/// <summary>
/// Notificarile si lucrarile zilnice ale Nucleului (02.01, 4.7 si 5), rulate de joburile din Worker, fiecare apel in tranzactia apelantului
/// (IUnitOfWork): licenta care expira, accesul extern care expira, mesajele outbox esuate definitiv, rezumatul zilnic pe email si stergerea
/// notificarilor citite. Fiecare notificare are cheie de deduplicare, deci reluarea unui job nu o dubleaza.
/// </summary>
public sealed class CoreNotificationRunner(IDbSession session, INotificationService notifications, IEmailOutbox emails, ILicenseInfo license, TimeProvider clock,
    Application.Settings.ISettingsStore settings)
{
    /// <summary>Zilele ramase pana la expirarea licentei la care se trimite notificarea (02.01, 4.7: „expira in 30 de zile”, apoi mai des).</summary>
    public static readonly IReadOnlyList<int> LicenseWarningDays = [30, 14, 7, 3, 2, 1, 0];

    public const int ExternalAccessWarningDays = 14;
    public const string AdminRole = "ADMIN";
    public const string DigestEntityType = "NotificationDigest";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateOnly Today => RomaniaTime.Today(clock);

    /// <summary>Licenta expira in curand: administratorii instalarii, o data la fiecare prag din <see cref="LicenseWarningDays"/>. Fara licenta, nimic.</summary>
    public async Task<int> NotifyLicenseExpiringAsync(CancellationToken ct)
    {
        if (license.ValidUntil is not { } until)
        {
            return 0;
        }

        var daysLeft = until.DayNumber - Today.DayNumber;
        if (daysLeft < 0 || !LicenseWarningDays.Contains(daysLeft))
        {
            return 0;
        }

        var body = daysLeft == 0 ? "Licența expiră astăzi. După expirare, aplicația rămâne doar pentru consultare." :
            string.Create(CultureInfo.InvariantCulture, $"Licența expiră în {daysLeft} zile ({until:dd.MM.yyyy}). Încărcați o licență nouă din Administrare.");
        return await notifications.NotifyRoleAsync(0, AdminRole, new NotificationDto(NotificationTypeCodes.LicenseExpiring, "Licența expiră în curând", body,
            CoreNotificationLinks.License, DedupKey: $"license:{until:yyyyMMdd}:{daysLeft}"), ct).ConfigureAwait(false);
    }

    /// <summary>Accesul unui utilizator extern expira in cel mult 14 zile: responsabilul lui (sponsorul), o singura data pe data de expirare.</summary>
    public async Task<int> NotifyExternalAccessExpiringAsync(CancellationToken ct)
    {
        var today = Today;
        var rows = (await session.Connection.QueryAsync<ExpiringAccess>(new CommandDefinition("core.usp_User_ExternalAccessExpiring",
            new { Today = today.ToDateTime(TimeOnly.MinValue), Days = ExternalAccessWarningDays }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false)).ToList();
        var created = 0;
        foreach (var row in rows)
        {
            var until = DateOnly.FromDateTime(row.ValidUntil);
            created += await notifications.NotifyUsersAsync([row.SponsorUserId], new NotificationDto(NotificationTypeCodes.ExternalAccessExpiring,
                $"Accesul expiră: {row.DisplayName}", $"Accesul utilizatorului extern {row.UserName} expiră la {until:dd.MM.yyyy}. Prelungiți-l sau lăsați-l să expire.",
                CoreNotificationLinks.Users, "User", row.UserId, $"ext-access:{row.UserId}:{until:yyyyMMdd}"), ct).ConfigureAwait(false);
        }

        return created;
    }

    /// <summary>Mesajele outbox esuate definitiv in ultimele zile: administratorii, o data pe mesaj.</summary>
    public async Task<int> NotifyFailedOutboxAsync(int days, CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-days);
        var rows = (await session.Connection.QueryAsync<FailedMessage>(new CommandDefinition("core.usp_Outbox_FailedSince", new { Since = since },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        var created = 0;
        foreach (var row in rows)
        {
            created += await notifications.NotifyRoleAsync(0, AdminRole, new NotificationDto(NotificationTypeCodes.OutboxFailed, "Un mesaj intern nu a putut fi livrat",
                $"Mesajul {row.EventType} a eșuat după {row.Attempts} încercări. Verificați eroarea și reîncercați din Configurare › Integrări.", CoreNotificationLinks.Integrations,
                "Outbox", row.Id, $"outbox-failed:{row.Id}"), ct).ConfigureAwait(false);
        }

        return created;
    }

    /// <summary>Diferenta peste care ceasul serverului aplicatiei e considerat gresit (02.01, 4.6: „diferență peste 2 minute = alertă”).</summary>
    public static readonly TimeSpan ClockSkewLimit = TimeSpan.FromMinutes(2);

    public static bool IsClockSkewed(DateTime applicationUtc, DateTime sqlUtc) => (applicationUtc - sqlUtc).Duration() > ClockSkewLimit;

    /// <summary>
    /// Ceasul serverului aplicatiei fata de serverul SQL (02.01, 4.6): peste <see cref="ClockSkewLimit"/>, administratorii primesc o alerta,
    /// cel mult una pe zi. Intoarce diferenta masurata (aplicatie - SQL) si notificarile create.
    /// </summary>
    public async Task<(TimeSpan Skew, int Created)> CheckClockAsync(CancellationToken ct)
    {
        var sqlNow = DateTime.SpecifyKind(await session.Connection.ExecuteScalarAsync<DateTime>(new CommandDefinition("SELECT SYSUTCDATETIME();",
            transaction: session.Transaction, cancellationToken: ct)).ConfigureAwait(false), DateTimeKind.Utc);
        var appNow = clock.GetUtcNow().UtcDateTime;
        var skew = appNow - sqlNow;
        if (!IsClockSkewed(appNow, sqlNow))
        {
            return (skew, 0);
        }

        var minutes = Math.Round(skew.Duration().TotalMinutes, 1).ToString("0.#", CultureInfo.GetCultureInfo("ro-RO"));
        var created = await notifications.NotifyRoleAsync(0, AdminRole, new NotificationDto(NotificationTypeCodes.ClockSkew, "Ceasul serverului este greșit",
            $"Ora serverului aplicației diferă cu {minutes} minute de ora serverului SQL ({(skew > TimeSpan.Zero ? "înainte" : "în urmă")}). "
            + "Sincronizați ora (NTP) pe ambele servere: termenele, documentele și licența depind de ea.", null,
            DedupKey: $"clock-skew:{DateOnly.FromDateTime(sqlNow):yyyyMMdd}"), ct).ConfigureAwait(false);
        return (skew, created);
    }

    /// <summary>Rezumatul zilnic (4.7 pasul 3): un email pe utilizator cu notificarile in asteptare; ele trec in „trimis” in aceeasi tranzactie. Intoarce emailurile puse in outbox.</summary>
    public async Task<int> SendDigestAsync(CancellationToken ct)
    {
        var rows = (await session.Connection.QueryAsync<DigestRow>(new CommandDefinition("core.usp_Notification_DigestPending", new { Take = 5000 },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        var sent = 0;
        foreach (var group in rows.GroupBy(r => r.UserId))
        {
            var first = group.First();
            var text = new StringBuilder();
            foreach (var row in group)
            {
                text.Append("• ").AppendLine(row.Title);
                if (!string.IsNullOrWhiteSpace(row.Body))
                {
                    text.Append("  ").AppendLine(row.Body);
                }
            }

            var count = group.Count();
            await emails.EnqueueAsync(new EmailRequest(first.Email, null, count == 1 ? "O notificare nouă" : $"{count} notificări noi", text.ToString(), false, [],
                DigestEntityType, first.UserId), ct).ConfigureAwait(false);
            await session.Connection.ExecuteAsync(new CommandDefinition("core.usp_Notification_DigestMarkSent", new { Ids = JsonSerializer.Serialize(group.Select(r => r.Id), Json) },
                session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
            sent++;
        }

        return sent;
    }

    /// <summary>Stergerea notificarilor citite de mai mult de 90 de zile (02.01, 5). Intoarce cate s-au sters.</summary>
    /// <summary>Sterge notificarile citite mai vechi decat durata din setarile de retentie (02.01, 4.9: implicit 90 de zile).</summary>
    public async Task<int> PurgeReadAsync(CancellationToken ct)
    {
        var days = (await Application.Settings.RetentionPolicy.LoadAsync(settings, ct).ConfigureAwait(false)).ReadNotificationDays;
        return await session.Connection.QuerySingleAsync<int>(new CommandDefinition("core.usp_Notification_Purge",
            new { ReadBefore = clock.GetUtcNow().UtcDateTime.AddDays(-days) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
    }

    private sealed record ExpiringAccess(int UserId, string UserName, string DisplayName, int SponsorUserId, DateTime ValidUntil);

    private sealed record FailedMessage(long Id, string EventType, int Attempts);

    private sealed record DigestRow(long Id, int UserId, string Email, string Title, string? Body, DateTime CreatedAt);
}

/// <summary>Codurile tipurilor de notificare ale Nucleului (aceleasi ca in catalogul de preferinte, Application).</summary>
public static class NotificationTypeCodes
{
    public const string LicenseExpiring = Application.Users.NotificationTypes.LicenseExpiring;
    public const string ExternalAccessExpiring = Application.Users.NotificationTypes.ExternalAccessExpiring;
    public const string OutboxFailed = Application.Users.NotificationTypes.OutboxFailed;
    public const string AccountLocked = Application.Users.NotificationTypes.AccountLocked;
    public const string ClockSkew = Application.Users.NotificationTypes.ClockSkew;
    public const string ImportCompleted = Application.Users.NotificationTypes.ImportCompleted;
}

/// <summary>Contul blocat dupa incercari gresite (4.7 pasul 4): administratorii instalarii, o data pe eveniment. Adresa IP nu intra in notificare.</summary>
public sealed class NotifyAccountLocked(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<UtilizatorBlocat>
{
    public async Task HandleAsync(UtilizatorBlocat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        await notifications.NotifyRoleAsync(0, CoreNotificationRunner.AdminRole, new NotificationDto(NotificationTypeCodes.AccountLocked, $"Cont blocat: {evt.UserName}",
            "Contul a fost blocat după prea multe încercări greșite de autentificare. Îl puteți debloca din fișa utilizatorului.", CoreNotificationLinks.Users, "User",
            evt.UserId, $"locked:{evt.EventId}"), ct).ConfigureAwait(false);
    }
}
