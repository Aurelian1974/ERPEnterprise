using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Erp.Auth.Data;
using Microsoft.AspNetCore.Identity;

namespace Erp.Auth.Identity;

/// <summary>Ce s-a intamplat cu incercarea din cererea curenta, dincolo de „gresit” si „blocat” din ASP.NET Core Identity.</summary>
public sealed class AccessAttempt
{
    /// <summary>Codul din aplicatie era corect, dar fusese deja folosit: pagina spune asta, nu „gresit”.</summary>
    public bool CodeReused { get; internal set; }

    /// <summary>Incercarea aceasta a blocat contul (nu era deja blocat si nu l-a blocat alta, simultana): administratorul e anuntat o singura data.</summary>
    public bool LockedNow { get; internal set; }

    /// <summary>Codul de rezerva consumat de cererea aceasta: daca autentificarea e refuzata dupa aceea, i se da inapoi (R170).</summary>
    internal (UserAccount User, string Code)? RedeemedCode { get; set; }
}

/// <summary>
/// Codul din aplicatia de autentificare (TOTP, RFC 6238: HMAC-SHA1, 30 s, 6 cifre, doua intervale in fiecare parte, ca furnizorul ASP.NET Core
/// Identity), acceptat o singura data (R95): intervalul codului corect se retine pe cont, iar acelasi cod sau unul mai vechi e refuzat.
/// </summary>
public sealed class SingleUseAuthenticatorTokenProvider(UserAccountStore store, AccessAttempt attempt, TimeProvider time)
    : AuthenticatorTokenProvider<UserAccount>
{
    internal const int StepSeconds = 30;
    private const int Window = 2;

    public override async Task<bool> ValidateAsync(string purpose, string token, UserManager<UserAccount> manager, UserAccount user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        attempt.CodeReused = false;
        var key = await manager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key) || MatchingStep(DecodeBase32(key), token, time.GetUtcNow().ToUnixTimeSeconds() / StepSeconds) is not { } step)
        {
            return false;
        }

        var accepted = await store.UseAuthenticatorStepAsync(user, step, CancellationToken.None);
        attempt.CodeReused = !accepted;
        return accepted;
    }

    /// <summary>Intervalul codului, cel mai nou intai (acelasi cod poate aparea, rar, in doua intervale); null daca nu e al cheii.</summary>
    internal static long? MatchingStep(byte[] key, string token, long currentStep)
    {
        var given = Encoding.ASCII.GetBytes(token);
        long? match = null;
        for (var step = currentStep - Window; step <= currentStep + Window; step++)
        {
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step)), given))
            {
                match = step;
            }
        }

        return match;
    }

    internal static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
#pragma warning disable CA5350 // TOTP foloseste HMAC-SHA1 (RFC 6238); aplicatiile de autentificare nu accepta altceva in mod sigur.
        HMACSHA1.HashData(key, counter, hash);
#pragma warning restore CA5350
        var binary = BinaryPrimitives.ReadInt32BigEndian(hash[(hash[^1] & 0x0f)..]) & 0x7fffffff;
        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    internal static byte[] DecodeBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>(text.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in text.TrimEnd('='))
        {
            var value = alphabet.IndexOf(char.ToUpperInvariant(c), StringComparison.Ordinal);
            if (value < 0)
            {
                throw new FormatException("Cheia aplicatiei de autentificare nu e Base32.");
            }

            buffer = ((buffer << 5) | value) & 0xfff;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        return [.. bytes];
    }
}
