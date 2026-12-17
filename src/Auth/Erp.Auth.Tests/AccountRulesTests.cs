using System.Security.Claims;
using Erp.Auth.Data;
using Erp.Auth.Identity;
using Erp.Auth.Web;
using Erp.Core.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Localization;

namespace Erp.Auth.Tests;

/// <summary>Regulile fara baza de date: pasul urmator dupa autentificare, pasii obligatorii, codurile de rezerva.</summary>
public sealed class AccountRulesTests
{
    private static readonly IUrlHelper Url = new UrlHelper(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()));

    [Theory]
    [InlineData(true, false, false, "/rapoarte", "/account/password")]
    [InlineData(false, true, false, "/rapoarte", "/account/2fa")]
    [InlineData(false, true, true, "/rapoarte", "/rapoarte")]
    [InlineData(false, false, false, "https://atacator.example/", "/")]
    [InlineData(false, false, false, "//atacator.example/", "/")]
    [InlineData(false, false, false, "/account/logout", "/")]
    [InlineData(false, false, false, null, "/")]
    public void Next_step_puts_mandatory_steps_first_and_accepts_only_local_return_urls(
        bool mustChangePassword, bool twoFactorRequired, bool twoFactorEnabled, string? returnUrl, string expected)
    {
        var user = new UserAccount { MustChangePassword = mustChangePassword, TwoFactorRequired = twoFactorRequired, TwoFactorEnabled = twoFactorEnabled };

        Assert.Equal(expected, AccountFlow.NextStep(user, returnUrl, Url));
    }

    [Theory]
    [Trait("Criteriu", "02.01-11.2")]
    [InlineData("https://erp.exemplu.ro", "https://erp.exemplu.ro/account/reset")]
    [InlineData("https://erp.exemplu.ro:8443/", "https://erp.exemplu.ro:8443/account/reset")]
    [InlineData("http://erp.exemplu.ro", null)]
    [InlineData("erp.exemplu.ro", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Recovery_link_uses_only_the_https_address_of_the_installation(string? origin, string? expected) =>
        Assert.Equal(expected, new AuthOptions { PublicOrigin = origin }.ResetPageUrl());

    [Theory]
    [InlineData(4, 5, false)]
    [InlineData(0, 5, false)]
    [InlineData(1441, 5, false)]
    [InlineData(30, 0, false)]
    [InlineData(5, 5, true)]
    [InlineData(1440, 5, true)]
    public void Auth_options_with_a_zero_or_excessive_value_are_refused_at_startup(int resetMinutes, int maxFailed, bool valid) =>
        Assert.Equal(valid, new AuthOptions { PasswordResetMinutes = resetMinutes, MaxFailedAttempts = maxFailed }.IsValid());

    [Fact]
    public void Lockout_message_counts_the_minutes_left_not_the_configured_duration()
    {
        var now = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

        // Blocarea a inceput acum 26 de minute din 30: au mai rămas 4, nu 30.
        Assert.Equal(4, AccountFlow.RemainingLockoutMinutes(now.AddMinutes(4), now, 30));
        // Rotunjire in sus, ca 3 minute si 10 secunde sa nu apara ca 3.
        Assert.Equal(4, AccountFlow.RemainingLockoutMinutes(now.AddMinutes(3).AddSeconds(10), now, 30));
        // Niciodata „0 de minute”, nici la blocare deja expirata.
        Assert.Equal(1, AccountFlow.RemainingLockoutMinutes(now.AddSeconds(-5), now, 30));
        // Fara moment de deblocare cunoscut: durata configurata.
        Assert.Equal(30, AccountFlow.RemainingLockoutMinutes(null, now, 30));
    }

    [Theory]
    [InlineData(1, "Common.MinuteOne")]
    [InlineData(2, "Common.MinutesFew")]
    [InlineData(15, "Common.MinutesFew")]
    [InlineData(19, "Common.MinutesFew")]
    [InlineData(20, "Common.MinutesMany")]
    [InlineData(30, "Common.MinutesMany")]
    [InlineData(100, "Common.MinutesMany")]
    [InlineData(101, "Common.MinutesFew")]
    public void Lockout_minutes_use_the_romanian_plural(int minutes, string key) =>
        Assert.Equal(key, AccountFlow.MinutesKey(minutes));

    [Theory]
    [InlineData("123456", true)]
    [InlineData("123 456", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12a456", false)]
    [InlineData("١٢٣٤٥٦", false)]
    public void Totp_code_has_exactly_six_ascii_digits(string code, bool valid) =>
        Assert.Equal(valid, AccountFlow.IsTotpFormat(AccountFlow.NormalizeCode(code)));

    [Fact]
    public void Recovery_codes_match_regardless_of_case_spaces_and_dashes()
    {
        Assert.Equal(UserAccountStore.HashRecoveryCode("ABCDE-12345"), UserAccountStore.HashRecoveryCode(" abcde 12345 "));
        Assert.Equal(UserAccountStore.HashRecoveryCode("ABCDE-12345"), UserAccountStore.HashRecoveryCode("abcde12345"));
        Assert.NotEqual(UserAccountStore.HashRecoveryCode("ABCDE-12345"), UserAccountStore.HashRecoveryCode("ABCDE-12346"));
        Assert.Equal(64, UserAccountStore.HashRecoveryCode("x").Length);
    }

    [Theory]
    [InlineData(ErpClaims.MustChangePassword, "/api/core/me", AccountGateMiddleware.PasswordChangeRequired, null)]
    [InlineData(ErpClaims.TwoFactorSetupRequired, "/api/core/me", AccountGateMiddleware.TwoFactorSetupRequired, null)]
    [InlineData(ErpClaims.MustChangePassword, "/", null, "/account/password")]
    [InlineData(ErpClaims.TwoFactorSetupRequired, "/rapoarte", null, "/account/2fa")]
    [InlineData(ErpClaims.MustChangePassword, "/account/logout", null, null)]
    [InlineData(ErpClaims.MustChangePassword, "/health/live", null, null)]
    public async Task Pending_account_steps_block_the_api_and_redirect_pages(string claim, string path, string? apiCode, string? redirect)
    {
        var called = false;
        var gate = new AccountGateMiddleware(_ =>
        {
            called = true;
            return Task.CompletedTask;
        });
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(claim, "true")], "Identity.Application")) };
        http.Request.Path = path;

        if (apiCode is not null)
        {
            var ex = await Assert.ThrowsAsync<ErpException>(() => gate.InvokeAsync(http, new KeyText()));
            Assert.Equal((ErpErrorKind.Forbidden, apiCode), (ex.Kind, ex.Code));
            return;
        }

        await gate.InvokeAsync(http, new KeyText());

        Assert.Equal(redirect is null, called);
        Assert.Equal(redirect, redirect is null ? null : http.Response.Headers.Location.ToString());
    }

    /// <summary>Valorile din RFC 6238, anexa B (SHA-1), reduse la ultimele 6 cifre.</summary>
    [Theory]
    [Trait("Criteriu", "02.01-11.2")]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void The_app_code_follows_rfc_6238(long unixTime, string expected)
    {
        var key = SingleUseAuthenticatorTokenProvider.DecodeBase32("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ");
        Assert.Equal("12345678901234567890"u8.ToArray(), key);
        Assert.Equal(expected, SingleUseAuthenticatorTokenProvider.Code(key, unixTime / 30));
    }

    /// <summary>Toleranta e de doua intervale in fiecare parte, iar intervalul intors e al codului, nu cel de acum.</summary>
    [Theory]
    [Trait("Criteriu", "02.01-11.2")]
    [InlineData(-3, false)]
    [InlineData(-2, true)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void The_app_code_is_matched_to_its_own_interval(int offset, bool matched)
    {
        var key = "12345678901234567890"u8.ToArray();
        const long now = 37037036;
        var step = SingleUseAuthenticatorTokenProvider.MatchingStep(key, SingleUseAuthenticatorTokenProvider.Code(key, now + offset), now);
        Assert.Equal(matched ? now + offset : null, step);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("ăâîșț6")]
    public void A_text_that_is_not_a_code_matches_nothing(string token) =>
        Assert.Null(SingleUseAuthenticatorTokenProvider.MatchingStep("12345678901234567890"u8.ToArray(), token, 37037036));

    private sealed class KeyText : IStringLocalizer<AccountText>
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
