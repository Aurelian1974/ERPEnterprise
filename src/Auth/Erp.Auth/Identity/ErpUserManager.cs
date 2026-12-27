using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Auth.Identity;

/// <summary>
/// UserManager in care nicio incercare esuata nu se pierde (R95): la cereri simultane, scrierea numaratorii refuzata de ConcurrencyStamp se reia
/// peste starea recitita a contului. Altfel, incercari trimise deodata se numarau ca una singura, la autentificare si in sesiune.
/// </summary>
public sealed class ErpUserManager(
    IUserStore<UserAccount> store,
    IOptions<IdentityOptions> options,
    IPasswordHasher<UserAccount> hasher,
    IEnumerable<IUserValidator<UserAccount>> userValidators,
    IEnumerable<IPasswordValidator<UserAccount>> passwordValidators,
    ILookupNormalizer normalizer,
    IdentityErrorDescriber errors,
    IServiceProvider services,
    ILogger<UserManager<UserAccount>> logger,
    AccessAttempt attempt)
    : UserManager<UserAccount>(store, options, hasher, userValidators, passwordValidators, normalizer, errors, services, logger)
{
    // La fiecare reluare a trecut scrierea altcuiva; dupa MaxFailedAttempts incercari contul e blocat si nu mai e nimic de numarat.
    private const int MaxRetries = 20;

    public override async Task<IdentityResult> AccessFailedAsync(UserAccount user)
    {
        var result = await base.AccessFailedAsync(user);
        for (var retry = 0; retry < MaxRetries && result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure)); retry++)
        {
            if (await FindByIdAsync(user.SubjectId.ToString()) is not { } current)
            {
                return result;
            }

            user.CopyStateFrom(current);
            if (await IsLockedOutAsync(user))
            {
                // Blocat intre timp de alta cerere, care l-a si anuntat.
                return IdentityResult.Success;
            }

            result = await base.AccessFailedAsync(user);
        }

        attempt.LockedNow = result.Succeeded && await IsLockedOutAsync(user);
        return result;
    }

    /// <summary>
    /// Codul corect readuce incercarile la zero si cand contul s-a modificat intre timp (R139): scrierea refuzata de ConcurrencyStamp se reia peste
    /// starea recitita, ca numararea. Contul blocat intre timp ramane blocat, cu rezultatul refuzat.
    /// Contul se reciteste inainte (R140): cu numaratoarea citita la inceputul cererii la zero, UserManager nu scrie nimic, deci nu vedea
    /// blocarea facuta intre timp de cererile gresite pornite odata cu aceasta, iar parola sau codul corect deschidea contul blocat.
    /// </summary>
    public override async Task<IdentityResult> ResetAccessFailedCountAsync(UserAccount user)
    {
        if (await FindByIdAsync(user.SubjectId.ToString()) is { } fresh)
        {
            user.CopyStateFrom(fresh);
            if (await IsLockedOutAsync(user))
            {
                return IdentityResult.Failed(new IdentityError { Code = "UserLockedOut", Description = "User is locked out." });
            }
        }

        var result = await base.ResetAccessFailedCountAsync(user);
        for (var retry = 0; retry < MaxRetries && result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure)); retry++)
        {
            if (await FindByIdAsync(user.SubjectId.ToString()) is not { } current)
            {
                return result;
            }

            user.CopyStateFrom(current);
            if (await IsLockedOutAsync(user))
            {
                return result;
            }

            result = await base.ResetAccessFailedCountAsync(user);
        }

        return result;
    }

    /// <summary>
    /// Codurile de rezerva se salveaza direct in ids.UserRecoveryCode (store-ul nu le tine pe cont), deci fara scrierea contului de dupa, din
    /// UserManager: refuzata de ConcurrencyStamp, intorcea null desi codurile se schimbasera, iar ecranul nu le arata (R139).
    /// </summary>
    public override async Task<IEnumerable<string>?> GenerateNewTwoFactorRecoveryCodesAsync(UserAccount user, int number)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var codes = Enumerable.Range(0, number).Select(_ => CreateTwoFactorRecoveryCode()).ToList();
        await ((IUserTwoFactorRecoveryCodeStore<UserAccount>)Store).ReplaceCodesAsync(user, codes, CancellationToken);
        return codes;
    }

    /// <summary>
    /// Codul de rezerva se consuma direct in ids.UserRecoveryCode, tot fara scrierea contului de dupa: refuzata de ConcurrencyStamp, dadea drept
    /// gresit un cod corect, deja consumat, si il numara ca incercare esuata (R170).
    /// </summary>
    public override async Task<IdentityResult> RedeemTwoFactorRecoveryCodeAsync(UserAccount user, string code)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        if (!await ((IUserTwoFactorRecoveryCodeStore<UserAccount>)Store).RedeemCodeAsync(user, code, CancellationToken))
        {
            return IdentityResult.Failed(ErrorDescriber.RecoveryCodeRedemptionFailed());
        }

        attempt.RedeemedCode = (user, code);
        return IdentityResult.Success;
    }
}
