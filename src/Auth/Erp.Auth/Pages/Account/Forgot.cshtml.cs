using Erp.Auth.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;

namespace Erp.Auth.Pages.Account;

/// <summary>
/// „Am uitat parola” (02.01, 11.2; R14): cere linkul de resetare dupa utilizator sau e-mail. Raspunsul e mereu acelasi, ca pagina sa nu arate cine
/// are cont. Fara server de e-mail configurat, pagina trimite la administrator.
/// </summary>
[AllowAnonymous]
public sealed class ForgotModel(PasswordRecovery recovery, IStringLocalizer<AccountText> text) : PageModel
{
    private const int MaxLength = 256;

    [BindProperty]
    public string? Account { get; set; }

    public bool Available { get; private set; }

    public bool Sent { get; private set; }

    public string? Error { get; private set; }

    public async Task OnGetAsync() => Available = await recovery.IsAvailableAsync(HttpContext.RequestAborted);

    public async Task<IActionResult> OnPostAsync()
    {
        Available = await recovery.IsAvailableAsync(HttpContext.RequestAborted);
        if (!Available)
        {
            return Page();
        }

        var account = Account?.Trim() ?? string.Empty;
        if (account.Length is 0 or > MaxLength)
        {
            Error = text["Forgot.Required"];
            return Page();
        }

        await recovery.RequestAsync(account, HttpContext.RequestAborted);
        Sent = true;
        return Page();
    }
}
