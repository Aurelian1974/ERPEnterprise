using Erp.Auth.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;

namespace Erp.Auth.Pages.Account;

/// <summary>
/// Parola noua din linkul primit prin e-mail (02.01, 11.2; R14). Un link expirat, folosit sau gresit trimite la o cerere noua. Dupa salvare,
/// utilizatorul se autentifica din nou, cu 2FA daca il are.
/// </summary>
[AllowAnonymous]
public sealed class ResetModel(PasswordRecovery recovery, SignInManager<UserAccount> signIn, IStringLocalizer<AccountText> text) : PageModel
{
    /// <summary>SubjectId-ul contului din link.</summary>
    [BindProperty(Name = "s")]
    public string? Subject { get; set; }

    [BindProperty(Name = "t")]
    public string? Token { get; set; }

    [BindProperty]
    public string? NewPassword { get; set; }

    [BindProperty]
    public string? ConfirmPassword { get; set; }

    public string? AccountUserName { get; private set; }

    /// <summary>Linkul abia deschis: pagina citeste partea de dupa # si o trimite prin POST.</summary>
    public bool Opening { get; private set; }

    public List<string> Errors { get; } = [];

    /// <summary>Pagina cu tokenul in formular nu ramane in memoria browserului.</summary>
    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        Response.Headers.CacheControl = "no-store";
    }

    public void OnGet() => Opening = true;

    public async Task OnPostOpenAsync() => AccountUserName = (await recovery.FindAsync(Subject, Token))?.UserName;

    public async Task<IActionResult> OnPostAsync()
    {
        var (password, confirm) = (NewPassword, ConfirmPassword);
        NewPassword = ConfirmPassword = null;
        var user = await recovery.FindAsync(Subject, Token);
        if (user is null)
        {
            return Page();
        }

        AccountUserName = user.UserName;
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(confirm))
        {
            Errors.Add(text["Password.Required"]);
            return Page();
        }

        if (!string.Equals(password, confirm, StringComparison.Ordinal))
        {
            Errors.Add(text["Password.Mismatch"]);
            return Page();
        }

        var result = await recovery.ResetAsync(user, Token!, password, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Errors.AddRange(result.Errors.Select(e => e.Description));
            return Page();
        }

        await signIn.SignOutAsync();
        return RedirectToPage("/Account/Login", new { Message = "changed" });
    }
}
