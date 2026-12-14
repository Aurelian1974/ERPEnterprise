using System.Text.Json;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Settings;

/// <summary>
/// Duratele de pastrare ale datelor tehnice (02.01, 4.9: „cele tehnice raman configurabile”), salvate ca un singur JSON in setarea instalarii
/// <see cref="SettingKeys.Retention"/>. Un camp lipsa sau in afara limitelor ia valoarea implicita din 4.9. Jurnalul de autentificari (securitate)
/// se poate doar prelungi peste un an.
/// </summary>
public sealed record RetentionPolicy(int OutboxDays, int IdempotencyHours, int LoginEventDays, int ReadNotificationDays, int ReportAttachmentDays)
{
    public static RetentionPolicy Default { get; } = new(30, 24, 365, 90, 30);

    public static readonly (int Min, int Max) OutboxDaysRange = (7, 365);
    public static readonly (int Min, int Max) IdempotencyHoursRange = (24, 720);
    public static readonly (int Min, int Max) LoginEventDaysRange = (365, 3650);
    public static readonly (int Min, int Max) ReadNotificationDaysRange = (7, 3650);
    public static readonly (int Min, int Max) ReportAttachmentDaysRange = (7, 3650);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Valoarea setarii; JSON invalid sau lipsa = valorile implicite, camp cu camp.</summary>
    public static RetentionPolicy Parse(string? json)
    {
        Stored? stored = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                stored = JsonSerializer.Deserialize<Stored>(json, Json);
            }
            catch (JsonException)
            {
                stored = null;
            }
        }

        var d = Default;
        return new RetentionPolicy(
            Pick(stored?.OutboxDays, OutboxDaysRange, d.OutboxDays),
            Pick(stored?.IdempotencyHours, IdempotencyHoursRange, d.IdempotencyHours),
            Pick(stored?.LoginEventDays, LoginEventDaysRange, d.LoginEventDays),
            Pick(stored?.ReadNotificationDays, ReadNotificationDaysRange, d.ReadNotificationDays),
            Pick(stored?.ReportAttachmentDays, ReportAttachmentDaysRange, d.ReportAttachmentDays));
    }

    /// <summary>JSON-ul salvat in core.Setting (camelCase; procedura de idempotenta citeste <c>$.idempotencyHours</c>).</summary>
    public string ToJson() => JsonSerializer.Serialize(new Stored(OutboxDays, IdempotencyHours, LoginEventDays, ReadNotificationDays, ReportAttachmentDays), Json);

    public static async Task<RetentionPolicy> LoadAsync(ISettingsStore settings, CancellationToken ct) =>
        Parse((await settings.GetInstallationAsync(SettingKeys.Retention, ct).ConfigureAwait(false)).Value);

    private static int Pick(int? value, (int Min, int Max) range, int fallback) =>
        value is { } v && v >= range.Min && v <= range.Max ? v : fallback;

    private sealed record Stored(int? OutboxDays, int? IdempotencyHours, int? LoginEventDays, int? ReadNotificationDays, int? ReportAttachmentDays);
}

/// <summary>Duratele de pastrare din Configurare › Setari, cu valorile implicite din 4.9.</summary>
public sealed record RetentionSettingsDto(int OutboxDays, int IdempotencyHours, int LoginEventDays, int ReadNotificationDays, int ReportAttachmentDays,
    RetentionDefaultsDto Defaults, byte[]? RowVersion);

public sealed record RetentionDefaultsDto(int OutboxDays, int IdempotencyHours, int LoginEventDays, int ReadNotificationDays, int ReportAttachmentDays);

[Module("Core")]
[RequiresPermission(CorePermissions.SettingsManage)]
public sealed record GetRetentionSettings : IQuery<RetentionSettingsDto>;

[Module("Core")]
[RequiresPermission(CorePermissions.SettingsManage)]
[Audited("Core.Settings.Save")]
public sealed record SaveRetentionSettings(int OutboxDays, int IdempotencyHours, int LoginEventDays, int ReadNotificationDays, int ReportAttachmentDays,
    byte[]? RowVersion) : ICommand<RetentionSettingsDto>;

internal static class RetentionSettingsMapping
{
    public static RetentionSettingsDto ToDto(RetentionPolicy p, byte[]? rowVersion)
    {
        var d = RetentionPolicy.Default;
        return new RetentionSettingsDto(p.OutboxDays, p.IdempotencyHours, p.LoginEventDays, p.ReadNotificationDays, p.ReportAttachmentDays,
            new RetentionDefaultsDto(d.OutboxDays, d.IdempotencyHours, d.LoginEventDays, d.ReadNotificationDays, d.ReportAttachmentDays), rowVersion);
    }
}

internal sealed class GetRetentionSettingsHandler(ISettingsStore store) : IQueryHandler<GetRetentionSettings, RetentionSettingsDto>
{
    public async Task<RetentionSettingsDto> Handle(GetRetentionSettings request, CancellationToken cancellationToken)
    {
        var value = await store.GetInstallationAsync(SettingKeys.Retention, cancellationToken).ConfigureAwait(false);
        return RetentionSettingsMapping.ToDto(RetentionPolicy.Parse(value.Value), value.RowVersion);
    }
}

internal sealed class SaveRetentionSettingsValidator : AbstractValidator<SaveRetentionSettings>
{
    public SaveRetentionSettingsValidator()
    {
        Range(RuleFor(x => x.OutboxDays), RetentionPolicy.OutboxDaysRange, "zile");
        Range(RuleFor(x => x.IdempotencyHours), RetentionPolicy.IdempotencyHoursRange, "ore");
        Range(RuleFor(x => x.LoginEventDays), RetentionPolicy.LoginEventDaysRange, "zile");
        Range(RuleFor(x => x.ReadNotificationDays), RetentionPolicy.ReadNotificationDaysRange, "zile");
        Range(RuleFor(x => x.ReportAttachmentDays), RetentionPolicy.ReportAttachmentDaysRange, "zile");
    }

    private static void Range<T>(IRuleBuilderInitial<T, int> rule, (int Min, int Max) range, string unit) =>
        rule.InclusiveBetween(range.Min, range.Max).WithMessage($"Valoarea este între {range.Min} și {range.Max} {unit}.");
}

internal sealed class SaveRetentionSettingsHandler(ISettingsStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveRetentionSettings, RetentionSettingsDto>
{
    public async Task<RetentionSettingsDto> Handle(SaveRetentionSettings request, CancellationToken cancellationToken)
    {
        var policy = new RetentionPolicy(request.OutboxDays, request.IdempotencyHours, request.LoginEventDays, request.ReadNotificationDays,
            request.ReportAttachmentDays);
        var json = policy.ToJson();
        var rowVersion = await store.SaveInstallationAsync(SettingKeys.Retention, json, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Core.Setting", null, new { Key = SettingKeys.Retention, Value = json });
        return RetentionSettingsMapping.ToDto(policy, rowVersion);
    }
}
