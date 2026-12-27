using Erp.Auth.Data;
using Erp.Auth.Identity;
using Erp.Core.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using QRCoder;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace Erp.Auth.Web;

/// <summary>Rezultatul verificarii parolei contului sau a codului din aplicatie dintr-o sesiune deschisa.</summary>
public enum PasswordCheck
{
    Ok,
    Wrong,

    /// <summary>Codul din aplicatie e corect, dar a fost deja folosit (R95): se asteapta urmatorul.</summary>
    CodeReused,

    /// <summary>Contul s-a blocat: sesiunile au fost revocate si utilizatorul a iesit.</summary>
    LockedOut,
}

/// <summary>Cheia TOTP pentru afisare: grupata cate 4 caractere si codul QR (SVG) pentru aplicatia de autentificare.</summary>
public sealed record AuthenticatorSetup(string SharedKey, string QrSvg);

/// <summary>
/// Fluxul comun al paginilor /account/* si al API-ului 2FA: jurnalul incercarilor (core.LoginEvent, cu UtilizatorBlocat in
/// outbox la blocare), verificarea parolei cu blocare, mesajul de blocare si pasul urmator dupa autentificare.
/// </summary>
public sealed class AccountFlow(
    AuthSessionStore sessions,
    ICurrentContext context,
    IHttpContextAccessor http,
    UserManager<UserAccount> users,
    SignInManager<UserAccount> signIn,
    IOptions<AuthOptions> options,
    AccessAttempt attempt,
    TimeProvider clock,
    IStringLocalizer<AccountText> text)
{
    public const string HomePath = "/";
    public const string Issuer = "ERP";

    // La fiecare reluare a trecut scrierea altei cereri pe acelasi cont.
    private const int MaxKeyRetries = 20;

    public Task RecordAsync(string userName, UserAccount? user, bool success, string? failureReason)
    {
        var request = http.HttpContext!;
        return sessions.WriteLoginEventAsync(new LoginEvent(userName, user?.SubjectId, success, success ? null : failureReason,
            request.Connection.RemoteIpAddress?.ToString(), request.Request.Headers.UserAgent.ToString(),
            failureReason == LoginFailures.LockedOut && attempt.LockedNow, context.CorrelationId), CancellationToken.None);
    }

    public async Task<bool> IsLockedOutAsync(UserAccount? user) => user is not null && await users.IsLockedOutAsync(user);

    /// <summary>
    /// Parola contului cerută într-o sesiune deschisă (activarea / dezactivarea 2FA, schimbarea parolei), cu aceeași blocare ca la
    /// autentificare (reviziile GEN-02, AUTH-03, AUTH-04): altfel, dintr-o sesiune lăsată deschisă, parola se putea ghici fără limită.
    /// La blocare: toate sesiunile contului se revocă (și o sesiune furată), încercarea intră în jurnal, administratorul e anunțat
    /// (outbox) și utilizatorul iese. Cu <paramref name="codeFollows"/> parola corectă nu readuce la zero încercările eșuate: o face
    /// codul corect din <see cref="CheckAuthenticatorCodeAsync"/>, altfel parola trimisă odată cu fiecare cod ar șterge numărătoarea codurilor.
    /// </summary>
    public async Task<PasswordCheck> CheckPasswordAsync(UserAccount user, string? password, bool codeFollows = false)
    {
        if (codeFollows)
        {
            if (await IsLockedOutAsync(user))
            {
                return await LockedOutAsync(user);
            }

            if (await users.CheckPasswordAsync(user, password ?? string.Empty))
            {
                return PasswordCheck.Ok;
            }

            return await FailedAsync(user);
        }

        var result = await signIn.CheckPasswordSignInAsync(user, password ?? string.Empty, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            return PasswordCheck.Ok;
        }

        if (!result.IsLockedOut)
        {
            return PasswordCheck.Wrong;
        }

        return await LockedOutAsync(user);
    }

    /// <summary>
    /// Codul din aplicația de autentificare cerut într-o sesiune deschisă (activarea și dezactivarea 2FA, coduri de rezervă noi), cu aceeași blocare ca
    /// parola (R94): altfel, cu parola știută, cele 6 cifre se puteau ghici fără limită. Un cod care nu are 6 cifre nu consumă o
    /// încercare, ca la autentificare; un cod corect readuce numărul încercărilor eșuate la zero. Codul deja folosit se numără ca încercare
    /// eșuată, ca la autentificare, dar utilizatorul află că trebuie să aștepte codul următor.
    /// </summary>
    public async Task<PasswordCheck> CheckAuthenticatorCodeAsync(UserAccount user, string? code)
    {
        var normalized = NormalizeCode(code);
        if (!IsTotpFormat(normalized))
        {
            return PasswordCheck.Wrong;
        }

        if (await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, normalized))
        {
            // Readucerea la zero refuzată pentru că alte cereri au blocat contul între timp: codul corect nu mai deschide nimic (R139).
            if (!(await users.ResetAccessFailedCountAsync(user)).Succeeded && await IsLockedOutAsync(user))
            {
                return await LockedOutAsync(user);
            }

            return PasswordCheck.Ok;
        }

        if (await IsLockedOutAsync(user))
        {
            return await LockedOutAsync(user);
        }

        var failed = await FailedAsync(user);
        return failed == PasswordCheck.Wrong && attempt.CodeReused ? PasswordCheck.CodeReused : failed;
    }

    /// <summary>
    /// Autentificarea cu un cod de rezervă, cu aceeași blocare ca la codul din aplicație: ASP.NET Core Identity nu numără codurile de rezervă
    /// greșite și nu verifică blocarea contului (R95). Utilizatorul e cel aflat la pasul al doilea al autentificării.
    /// </summary>
    public async Task<SignInResult> RecoveryCodeSignInAsync(UserAccount user, string code)
    {
        if (await IsLockedOutAsync(user))
        {
            return SignInResult.LockedOut;
        }

        var result = await signIn.TwoFactorRecoveryCodeSignInAsync(code);
        if (result.IsLockedOut)
        {
            // Blocat între timp de alte cereri (R140): codul nu se mai numără.
            return result;
        }

        if (!result.Succeeded && await users.GetLockoutEnabledAsync(user))
        {
            await users.AccessFailedAsync(user);
            return await IsLockedOutAsync(user) ? SignInResult.LockedOut : result;
        }

        return result;
    }

    /// <summary>O încercare eșuată (numai la conturile cu blocare, ca la autentificare); la prag contul se blochează.</summary>
    private async Task<PasswordCheck> FailedAsync(UserAccount user)
    {
        if (!await users.GetLockoutEnabledAsync(user))
        {
            return PasswordCheck.Wrong;
        }

        await users.AccessFailedAsync(user);
        return await IsLockedOutAsync(user) ? await LockedOutAsync(user) : PasswordCheck.Wrong;
    }

    private async Task<PasswordCheck> LockedOutAsync(UserAccount user)
    {
        await RecordAsync(user.UserName, user, success: false, LoginFailures.LockedOut);
        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        await signIn.SignOutAsync();
        return PasswordCheck.LockedOut;
    }

    /// <summary>Mesajul de cont blocat, cu minutele rămase (blocarea poate fi început mai devreme), nu durata configurată.</summary>
    public async Task<string> LockedOutMessageAsync(UserAccount? user)
    {
        var lockoutEnd = user is null ? null : await users.GetLockoutEndDateAsync(user);
        return text["Login.LockedOut", Minutes(RemainingLockoutMinutes(lockoutEnd, clock.GetUtcNow(), options.Value.LockoutMinutes))];
    }

    /// <summary>„un minut”, „5 minute”, „20 de minute”: în română, „de” apare de la 20 în sus (și la sute, mii).</summary>
    public string Minutes(int minutes) => text[MinutesKey(minutes), minutes];

    internal static string MinutesKey(int minutes) =>
        minutes == 1 ? "Common.MinuteOne"
        : minutes % 100 is 0 or >= 20 ? "Common.MinutesMany"
        : "Common.MinutesFew";

    /// <summary>Unde merge utilizatorul dupa autentificare: pasii obligatorii au prioritate fata de returnUrl.</summary>
    public static string NextStep(UserAccount user, string? returnUrl, IUrlHelper url) =>
        user.MustChangePassword ? "/account/password"
        : user.TwoFactorRequired && !user.TwoFactorEnabled ? "/account/2fa"
        : SafeReturnUrl(returnUrl, url);

    /// <summary>
    /// Minutele rămase până la deblocarea contului, rotunjite în sus; cel puțin 1, ca mesajul să nu spună
    /// „0 minute”. Fără un moment de deblocare cunoscut, se arată durata configurată.
    /// </summary>
    internal static int RemainingLockoutMinutes(DateTimeOffset? lockoutEnd, DateTimeOffset now, int configuredMinutes) =>
        lockoutEnd is null
            ? configuredMinutes
            : (int)Math.Max(1, Math.Ceiling((lockoutEnd.Value - now).TotalMinutes));

    public static string SafeReturnUrl(string? returnUrl, IUrlHelper url) =>
        !string.IsNullOrEmpty(returnUrl) && url.IsLocalUrl(returnUrl) && !returnUrl.StartsWith("/account", StringComparison.OrdinalIgnoreCase)
            ? returnUrl
            : HomePath;

    /// <summary>Codul TOTP fără spațiile și cratimele scrise de utilizator.</summary>
    public static string NormalizeCode(string? code) =>
        (code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal).Trim();

    /// <summary>Un cod TOTP are exact 6 cifre; altceva nu se trimite la verificare (nu consumă o încercare).</summary>
    public static bool IsTotpFormat(string code) => code.Length == 6 && code.All(char.IsAsciiDigit);

    /// <summary>
    /// Activarea 2FA, dupa parola si codul din aplicatie, cu codurile de rezerva noi; <c>null</c> = contul s-a modificat intre timp
    /// (ConcurrencyStamp), deci 2FA nu s-a activat, iar <paramref name="user"/> e recitit (R139).
    /// </summary>
    public async Task<IReadOnlyList<string>?> EnableTwoFactorAsync(UserAccount user, int recoveryCodes)
    {
        if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
        {
            await ReloadAsync(user);
            return null;
        }

        IReadOnlyList<string> codes = [.. await users.GenerateNewTwoFactorRecoveryCodesAsync(user, recoveryCodes) ?? []];
        // Amprenta de securitate s-a schimbat: cookie-ul se reemite (aceeasi sesiune), fara pasul 2FA obligatoriu.
        await signIn.RefreshSignInAsync(user);
        return codes;
    }

    /// <summary>
    /// Dezactivarea 2FA intr-o singura scriere a contului: 2FA oprit si cheia TOTP stearsa (la o activare noua se creeaza alta), apoi codurile de
    /// rezerva sterse. <c>false</c> = contul s-a modificat intre timp, nimic schimbat, iar <paramref name="user"/> e recitit (R139).
    /// </summary>
    public async Task<bool> DisableTwoFactorAsync(UserAccount user)
    {
        user.TwoFactorEnabled = false;
        user.AuthenticatorKeyEncrypted = null;
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
        {
            await ReloadAsync(user);
            return false;
        }

        await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);
        await signIn.RefreshSignInAsync(user);
        return true;
    }

    private async Task ReloadAsync(UserAccount user)
    {
        if (await users.FindByIdAsync(user.SubjectId.ToString()) is { } current)
        {
            user.CopyStateFrom(current);
        }
    }

    /// <summary>
    /// Cheia TOTP a contului (creată la prima cerere și păstrată până la confirmare, ca să nu se schimbe între afișare și
    /// verificare), cu codul QR pentru aplicația de autentificare. Comună paginii /account/2fa și API-ului din „Contul meu”.
    /// Cheia arătată e mereu cea salvată (R168): la o scriere simultană a contului se ia cheia creată de cealaltă cerere sau se reia crearea;
    /// <c>null</c> = 2FA s-a activat între timp, deci cheia nu se mai arată, iar <paramref name="user"/> e recitit.
    /// </summary>
    public async Task<AuthenticatorSetup?> AuthenticatorSetupAsync(UserAccount user)
    {
        string? key;
        for (var retry = 0; string.IsNullOrEmpty(key = await users.GetAuthenticatorKeyAsync(user)); retry++)
        {
            var created = await users.ResetAuthenticatorKeyAsync(user);
            if (created.Succeeded)
            {
                await signIn.RefreshSignInAsync(user);
                continue;
            }

            if (retry == MaxKeyRetries || created.Errors.All(e => e.Code != nameof(IdentityErrorDescriber.ConcurrencyFailure)))
            {
                throw new InvalidOperationException("Cheia 2FA nu s-a salvat: " + string.Join("; ", created.Errors.Select(e => e.Code)));
            }

            user.AuthenticatorKeyEncrypted = null; // cheia nesalvata
            await ReloadAsync(user);
            if (user.TwoFactorEnabled)
            {
                return null;
            }
        }

        var uri = $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(user.UserName)}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        var qr = new SvgQRCode(data).GetGraphic(4, "#0b1f3a", "#ffffff", drawQuietZones: false);
        return new AuthenticatorSetup(string.Join(' ', key.Chunk(4).Select(chunk => new string(chunk))), qr);
    }
}
