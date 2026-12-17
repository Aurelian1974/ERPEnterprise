using System.Net.Mail;
using Erp.Auth.Data;
using Erp.Auth.Identity;
using Erp.Core.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Erp.Auth.Web;

/// <summary>
/// Recuperarea parolei prin e-mail (02.01, 11.2; 08, 8; R14). Linkul poarta tokenul ASP.NET Core Identity, legat de SecurityStamp (deci de unica
/// folosinta) si valabil <see cref="AuthOptions.PasswordResetMinutes"/>; adresa lui vine numai din configurarea instalarii, niciodata din cerere. Tokenul sta dupa #, parte pe care browserul nu o
/// trimite serverului: nu ajunge in jurnalele aplicatiei, ale IIS sau ale unui proxy (SEC-02, NET-18).
/// Apelantul nu afla daca exista contul; motivul real ramane in core.LoginEvent. Administratorii instalarii primesc un e-mail fara link.
/// </summary>
public sealed class PasswordRecovery(
    UserManager<UserAccount> users,
    AuthSessionStore sessions,
    PasswordResetRequestStore requests,
    AccountFlow flow,
    IDbTransactionRunner transactions,
    IConfidentialEmailOutbox confidentialEmails,
    IEmailOutbox emails,
    ClientBranding branding,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    IStringLocalizer<AccountText> text)
{
    public const int MaxRequestsPerHour = 3;

    private const string EntityType = "Auth.PasswordReset";

    /// <summary>Raspunsul la o cerere nu vine mai repede, ca durata sa nu arate daca s-a trimis un e-mail.</summary>
    private static readonly TimeSpan MinimumDuration = TimeSpan.FromMilliseconds(500);

    /// <summary>Fara server de e-mail sau fara adresa publica a aplicatiei, pagina trimite la administrator.</summary>
    public async Task<bool> IsAvailableAsync(CancellationToken ct) =>
        options.Value.ResetPageUrl() is not null && await confidentialEmails.IsConfiguredAsync(ct);

    /// <summary>O cerere pentru numele de utilizator sau adresa de e-mail scrisa in pagina.</summary>
    public async Task RequestAsync(string account, CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        var user = await users.FindByNameAsync(account) ?? await users.FindByEmailAsync(account);
        if (user is null || !HasLocalPassword(user) || !HasEmail(user))
        {
            await flow.RecordAsync(account, user, success: false, LoginFailures.PasswordResetRefused, lockedOut: false);
        }
        else
        {
            await transactions.RunAsync(async () =>
            {
                if (!await requests.RegisterAsync(user.Id, MaxRequestsPerHour, ct))
                {
                    await flow.RecordAsync(account, user, success: false, LoginFailures.PasswordResetLimited, lockedOut: false);
                    return true;
                }

                await flow.RecordAsync(account, user, success: false,
                    user.IsInstallationAdmin ? LoginFailures.PasswordResetRefused : LoginFailures.PasswordResetRequested, lockedOut: false);
                await SendAsync(user, ct);
                return true;
            }, ct);
        }

        var remaining = MinimumDuration - clock.GetElapsedTime(started);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, clock, ct);
        }
    }

    /// <summary>Contul linkului, daca linkul e inca valabil; altfel null.</summary>
    public async Task<UserAccount?> FindAsync(string? subject, string? token)
    {
        if (string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(token))
        {
            return null;
        }

        var user = await users.FindByIdAsync(subject);
        return user is not null && HasLocalPassword(user) && !user.IsInstallationAdmin
            && await users.VerifyUserTokenAsync(user, users.Options.Tokens.PasswordResetTokenProvider, UserManager<UserAccount>.ResetPasswordTokenPurpose, token)
            ? user
            : null;
    }

    /// <summary>
    /// Parola noua, contul deblocat, toate sesiunile inchise si utilizatorul anuntat, in aceeasi tranzactie. 2FA ramane cerut la autentificare.
    /// Dupa un esec, <paramref name="user"/> nu se mai foloseste: se citeste din nou.
    /// </summary>
    public async Task<IdentityResult> ResetAsync(UserAccount user, string token, string newPassword, CancellationToken ct)
    {
        var result = IdentityResult.Failed();
        await transactions.RunAsync(async () =>
        {
            // Se salveaza odata cu parola noua (o singura actualizare a contului).
            user.MustChangePassword = false;
            user.LockoutEndAt = null;
            user.AccessFailedCount = 0;
            result = await users.ResetPasswordAsync(user, token, newPassword);
            if (!result.Succeeded)
            {
                return false;
            }

            await sessions.RevokeAllAsync(user.Id, ct);
            await flow.RecordAsync(user.UserName, user, success: false, LoginFailures.PasswordResetDone, lockedOut: false);
            if (HasEmail(user))
            {
                await emails.EnqueueAsync(Message(user, "RecoveryMail.Done.Subject", text["RecoveryMail.Done.Body", user.DisplayName, user.UserName]), ct);
            }

            return true;
        }, ct);
        return result;
    }

    private async Task SendAsync(UserAccount user, CancellationToken ct)
    {
        if (user.IsInstallationAdmin)
        {
            await emails.EnqueueAsync(Message(user, "RecoveryMail.Subject", text["RecoveryMail.Admin.Body", user.DisplayName, user.UserName]), ct);
            return;
        }

        var minutes = options.Value.PasswordResetMinutes;
        var page = options.Value.ResetPageUrl() ?? throw new InvalidOperationException("Erp:PublicOrigin lipsește: linkul de recuperare nu poate fi construit.");
        var link = $"{page}#s={user.SubjectId:D}&t={Uri.EscapeDataString(await users.GeneratePasswordResetTokenAsync(user))}";
        await confidentialEmails.EnqueueAsync(Message(user, "RecoveryMail.Subject", text["RecoveryMail.Body", user.DisplayName, user.UserName, link, flow.Minutes(minutes)]),
            clock.GetUtcNow().UtcDateTime.AddMinutes(minutes), ct);
    }

    private EmailRequest Message(UserAccount user, string subject, string body) =>
        new(user.Email!, null, text[subject, branding.ProductName], body, false, [], EntityType, user.Id);

    /// <summary>Aceeasi regula ca la trimitere (SmtpSettings.IsEmail): numai adresa, fara nume in fata.</summary>
    private static bool HasEmail(UserAccount user) => user.Email?.Trim() is { } email && MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;

    private static bool HasLocalPassword(UserAccount user) => user.CanSignIn && user.PasswordHash is not null;
}
