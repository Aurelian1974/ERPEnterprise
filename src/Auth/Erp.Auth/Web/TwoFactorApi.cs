using Erp.Auth.Data;
using Erp.Auth.Pages.Account;
using Erp.Core.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace Erp.Auth.Web;

public sealed record TwoFactorStatusDto(bool Enabled, bool Required, string? SharedKey, string? QrSvg);

public sealed record EnableTwoFactorRequest(string Password, string Code);

public sealed record DisableTwoFactorRequest(string Password, string Code);

public sealed record RegenerateRecoveryCodesRequest(string Password, string Code);

public sealed record RecoveryCodesDto(IReadOnlyList<string> Codes);

/// <summary>
/// Activarea si dezactivarea 2FA din ecranul „Contul meu” (02.01, 11.2), cu parola contului si cu un cod din aplicatie. Cheia TOTP se pastreaza criptata,
/// codurile de rezerva se afiseaza o singura data. 2FA obligatoriu nu se poate dezactiva; activarea obligatorie ramane pe /account/2fa.
/// Codurile de rezerva se pot inlocui oricand, cu parola si cu un cod din aplicatie, fara dezactivarea 2FA.
/// </summary>
public static class TwoFactorApi
{
    public const string WrongPassword = "IDS_PASSWORD_WRONG";
    public const string InvalidCode = "IDS_TWO_FACTOR_CODE_INVALID";
    public const string ReusedCode = "IDS_TWO_FACTOR_CODE_REUSED";
    public const string DisableRefused = "IDS_TWO_FACTOR_REQUIRED";
    public const string LockedOut = "IDS_ACCOUNT_LOCKED";
    public const string NotEnabled = "IDS_TWO_FACTOR_NOT_ENABLED";
    public const string AccountChanged = "IDS_ACCOUNT_CHANGED";

    public static IEndpointRouteBuilder MapTwoFactorApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/account/two-factor").WithTags("Auth").RequireAuthorization();
        group.MapGet("/", StatusAsync).WithName("GetTwoFactorStatus");
        group.MapPost("/enable", EnableAsync).WithName("EnableTwoFactor");
        group.MapPost("/disable", DisableAsync).WithName("DisableTwoFactor");
        group.MapPost("/recovery-codes", RegenerateAsync).WithName("RegenerateRecoveryCodes");
        return endpoints;
    }

    private static async Task<TwoFactorStatusDto> StatusAsync(HttpContext http, UserManager<UserAccount> users, AccountFlow flow,
        IStringLocalizer<AccountText> text)
    {
        var user = await CurrentAsync(http, users, text);
        if (user.TwoFactorEnabled)
        {
            return new TwoFactorStatusDto(true, user.TwoFactorRequired, null, null);
        }

        var setup = await flow.AuthenticatorSetupAsync(user);
        return new TwoFactorStatusDto(false, user.TwoFactorRequired, setup.SharedKey, setup.QrSvg);
    }

    private static async Task<RecoveryCodesDto> EnableAsync(EnableTwoFactorRequest request, HttpContext http, UserManager<UserAccount> users,
        IStringLocalizer<AccountText> text, AccountFlow flow)
    {
        var user = await CurrentAsync(http, users, text);
        if (user.TwoFactorEnabled)
        {
            throw new ErpException(ErpErrorKind.Conflict, "IDS_TWO_FACTOR_ALREADY_ENABLED", text["Setup2fa.AlreadyEnabled"]);
        }

        await RequirePasswordAsync(flow, user, request.Password, text, codeFollows: true);
        await RequireCodeAsync(flow, user, request.Code, text);
        var codes = await flow.EnableTwoFactorAsync(user, TwoFactorModel.RecoveryCodeCount) ?? throw Changed(text);
        return new RecoveryCodesDto([.. codes]);
    }

    private static async Task<IResult> DisableAsync(DisableTwoFactorRequest request, HttpContext http, UserManager<UserAccount> users,
        IStringLocalizer<AccountText> text, ILoggerFactory loggers, AccountFlow flow)
    {
        var user = await CurrentAsync(http, users, text);
        if (!user.TwoFactorEnabled || user.TwoFactorRequired)
        {
            throw new ErpException(ErpErrorKind.Forbidden, DisableRefused, text["Setup2fa.DisableRefused"]);
        }

        await RequirePasswordAsync(flow, user, request.Password, text, codeFollows: true);
        await RequireCodeAsync(flow, user, request.Code, text);
        if (!await flow.DisableTwoFactorAsync(user))
        {
            throw Changed(text);
        }

        loggers.CreateLogger("Erp.Auth.TwoFactor").LogInformation("2FA dezactivat de utilizatorul {User}.", user.UserName);
        return Results.NoContent();
    }

    /// <summary>Coduri de rezerva noi pentru un cont cu 2FA activ; cele vechi nu mai sunt valabile. Cere parola si un cod din aplicatie,
    /// ca o sesiune ramasa deschisa sa nu ajunga pentru a le obtine.</summary>
    private static async Task<RecoveryCodesDto> RegenerateAsync(RegenerateRecoveryCodesRequest request, HttpContext http, UserManager<UserAccount> users,
        IStringLocalizer<AccountText> text, ILoggerFactory loggers, AccountFlow flow)
    {
        var user = await CurrentAsync(http, users, text);
        if (!user.TwoFactorEnabled)
        {
            throw new ErpException(ErpErrorKind.Conflict, NotEnabled, text["Setup2fa.NotEnabled"]);
        }

        await RequirePasswordAsync(flow, user, request.Password, text, codeFollows: true);
        await RequireCodeAsync(flow, user, request.Code, text);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, TwoFactorModel.RecoveryCodeCount) ?? [];
        loggers.CreateLogger("Erp.Auth.TwoFactor").LogInformation("Coduri de rezerva 2FA inlocuite de utilizatorul {User}.", user.UserName);
        return new RecoveryCodesDto([.. codes]);
    }

    /// <summary>Contul s-a modificat intre timp (alta sesiune, administratorul): scrierea refuzata de ConcurrencyStamp nu se raporteaza ca reusita (R139).</summary>
    private static ErpException Changed(IStringLocalizer<AccountText> text) => new(ErpErrorKind.Conflict, AccountChanged, text["Error.ConcurrencyFailure"]);

    private static async Task<UserAccount> CurrentAsync(HttpContext http, UserManager<UserAccount> users, IStringLocalizer<AccountText> text) =>
        await users.GetUserAsync(http.User) ?? throw new ErpException(ErpErrorKind.Unauthenticated, "IDS_UNAUTHENTICATED", text["Common.Unauthenticated"]);

    /// <summary>Codul din aplicatie, cu aceeasi blocare ca parola (R94): vezi <see cref="AccountFlow.CheckAuthenticatorCodeAsync"/>.</summary>
    private static async Task RequireCodeAsync(AccountFlow flow, UserAccount user, string code, IStringLocalizer<AccountText> text)
    {
        switch (await flow.CheckAuthenticatorCodeAsync(user, code))
        {
            case PasswordCheck.LockedOut:
                throw new ErpException(ErpErrorKind.Unauthenticated, LockedOut, text["Setup2fa.LockedOut"]);
            case PasswordCheck.Wrong:
                throw new ErpException(ErpErrorKind.Validation, InvalidCode, text["Setup2fa.Invalid"]);
            case PasswordCheck.CodeReused:
                throw new ErpException(ErpErrorKind.Validation, ReusedCode, text["TwoFactor.Reused"]);
        }
    }

    /// <summary>Parola contului, cu aceeasi blocare ca la autentificare (revizia GEN-02): vezi <see cref="AccountFlow.CheckPasswordAsync"/>.</summary>
    private static async Task RequirePasswordAsync(AccountFlow flow, UserAccount user, string password, IStringLocalizer<AccountText> text,
        bool codeFollows)
    {
        switch (await flow.CheckPasswordAsync(user, password, codeFollows))
        {
            case PasswordCheck.LockedOut:
                throw new ErpException(ErpErrorKind.Unauthenticated, LockedOut, text["Setup2fa.LockedOut"]);
            case PasswordCheck.Wrong:
                throw new ErpException(ErpErrorKind.Validation, WrongPassword, text["Setup2fa.DisableWrongPassword"]);
        }
    }
}
