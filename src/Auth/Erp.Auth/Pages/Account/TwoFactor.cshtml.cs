using Erp.Auth.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace Erp.Auth.Pages.Account;

/// <summary>
/// Activarea 2FA (02.01, 11.2; macheta 09b): cod QR si cheie manuala TOTP, verificarea unui cod de 6 cifre, apoi cele
/// 10 coduri de rezerva afisate o singura data. Cheia TOTP se pastreaza criptata, codurile doar ca hash.
/// </summary>
[Authorize]
public sealed class TwoFactorModel(
    UserManager<UserAccount> users,
    AccountFlow flow,
    IStringLocalizer<AccountText> text,
    ILogger<TwoFactorModel> logger) : PageModel
{
    public const int RecoveryCodeCount = 10;

    [BindProperty]
    public string Code { get; set; } = string.Empty;

    public bool Required { get; private set; }

    public bool AlreadyEnabled { get; private set; }

    public string SharedKey { get; private set; } = string.Empty;

    public string QrSvg { get; private set; } = string.Empty;

    public IReadOnlyList<string> RecoveryCodes { get; private set; } = [];

    public string AccountUserName { get; private set; } = string.Empty;

    public string? Error { get; private set; }

    public string ContinueUrl => AccountFlow.HomePath;

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await users.GetUserAsync(User);
        if (user is null)
        {
            return RedirectToPage("/Account/Login");
        }

        Describe(user);
        if (user.MustChangePassword)
        {
            return RedirectToPage("/Account/Password");
        }

        if (!AlreadyEnabled)
        {
            await PrepareKeyAsync(user);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await users.GetUserAsync(User);
        if (user is null)
        {
            return RedirectToPage("/Account/Login");
        }

        Describe(user);
        if (user.MustChangePassword)
        {
            return RedirectToPage("/Account/Password");
        }

        if (AlreadyEnabled)
        {
            return Page();
        }

        var password = Password;
        Password = string.Empty;
        var code = AccountFlow.NormalizeCode(Code);
        Code = string.Empty;
        // Parola cu aceeași blocare ca la autentificare (revizia AUTH-03); la blocare sesiunea s-a închis.
        switch (await flow.CheckPasswordAsync(user, password, codeFollows: true))
        {
            case PasswordCheck.LockedOut:
                return RedirectToPage("/Account/Login", new { Message = "locked" });
            case PasswordCheck.Wrong:
                Error = text["Setup2fa.DisableWrongPassword"];
                await PrepareKeyAsync(user);
                return Page();
        }

        // Codul din aplicație, cu aceeași blocare ca parola (R94).
        switch (await flow.CheckAuthenticatorCodeAsync(user, code))
        {
            case PasswordCheck.LockedOut:
                return RedirectToPage("/Account/Login", new { Message = "locked" });
            case PasswordCheck.Wrong:
                Error = text["Setup2fa.Invalid"];
                await PrepareKeyAsync(user);
                return Page();
            case PasswordCheck.CodeReused:
                Error = text["TwoFactor.Reused"];
                await PrepareKeyAsync(user);
                return Page();
        }

        if (await flow.EnableTwoFactorAsync(user, RecoveryCodeCount) is not { } codes)
        {
            // Contul s-a modificat între timp (R139): 2FA nu s-a activat, se reîncearcă pe starea recitită.
            Error = text["Error.ConcurrencyFailure"];
            Describe(user);
            if (!AlreadyEnabled)
            {
                await PrepareKeyAsync(user);
            }

            return Page();
        }

        RecoveryCodes = codes;
        return Page();
    }

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    public bool Disabled { get; private set; }

    /// <summary>Dezactivarea propriului 2FA, cu parola si cu un cod din aplicatie (R95); refuzata cand 2FA este obligatoriu pentru cont.</summary>
    public async Task<IActionResult> OnPostDisableAsync()
    {
        var user = await users.GetUserAsync(User);
        if (user is null)
        {
            return RedirectToPage("/Account/Login");
        }

        Describe(user);
        if (user.MustChangePassword)
        {
            return RedirectToPage("/Account/Password");
        }

        var password = Password;
        Password = string.Empty;
        var code = AccountFlow.NormalizeCode(Code);
        Code = string.Empty;
        if (!AlreadyEnabled || Required)
        {
            return Page();
        }

        switch (await flow.CheckPasswordAsync(user, password, codeFollows: true))
        {
            case PasswordCheck.LockedOut:
                return RedirectToPage("/Account/Login", new { Message = "locked" });
            case PasswordCheck.Wrong:
                Error = text["Setup2fa.DisableWrongPassword"];
                return Page();
        }

        switch (await flow.CheckAuthenticatorCodeAsync(user, code))
        {
            case PasswordCheck.LockedOut:
                return RedirectToPage("/Account/Login", new { Message = "locked" });
            case PasswordCheck.Wrong:
                Error = text["Setup2fa.Invalid"];
                return Page();
            case PasswordCheck.CodeReused:
                Error = text["TwoFactor.Reused"];
                return Page();
        }

        if (!await flow.DisableTwoFactorAsync(user))
        {
            Error = text["Error.ConcurrencyFailure"];
            Describe(user);
            return Page();
        }

        logger.LogInformation("2FA dezactivat de utilizatorul {User}.", user.UserName);
        Describe(user);
        Disabled = true;
        return Page();
    }

    private void Describe(UserAccount user)
    {
        Required = user.TwoFactorRequired;
        AlreadyEnabled = user.TwoFactorEnabled;
        AccountUserName = user.UserName;
        ViewData["UserName"] = user.UserName;
    }

    private async Task PrepareKeyAsync(UserAccount user)
    {
        if (await flow.AuthenticatorSetupAsync(user) is not { } setup)
        {
            // 2FA activat între timp de altă cerere (R168): pagina arată starea nouă, nu o cheie.
            Describe(user);
            return;
        }

        SharedKey = setup.SharedKey;
        QrSvg = setup.QrSvg;
    }
}
