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
}
