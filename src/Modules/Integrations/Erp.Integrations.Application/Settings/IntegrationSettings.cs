using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Integrations.Application.Settings;

/// <summary>Setarile Integrarilor, comune instalarii (02.14, 7; decizia 10).</summary>
public sealed record IntegrationSettingsDto(int CallsPerMinute, int AccessRefreshDays, int ReauthorizeAlertDays, int MaxAttempts, string? JavaPath,
    string? DukIntegratorFolder, int DukTimeoutSeconds, byte[] RowVersion);

/// <summary>Accesul la setari (intg.usp_IntegrationSettings_*).</summary>
public interface IIntegrationSettingsStore
{
    Task<IntegrationSettingsDto> GetAsync(CancellationToken ct);

    Task SaveAsync(SaveIntegrationSettings settings, int userId, CancellationToken ct);
}

[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionView)]
public sealed record GetIntegrationSettings : IQuery<IntegrationSettingsDto>;

/// <summary>Salveaza setarile; versiune diferita: 55006, valori in afara limitelor: 55008.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
[Audited("Intg.Settings.Save")]
public sealed record SaveIntegrationSettings(int CallsPerMinute, int AccessRefreshDays, int ReauthorizeAlertDays, int MaxAttempts, string? JavaPath,
    string? DukIntegratorFolder, int DukTimeoutSeconds, byte[] RowVersion) : ICommand<IntegrationSettingsDto>;

internal sealed class SaveIntegrationSettingsValidator : AbstractValidator<SaveIntegrationSettings>
{
    public SaveIntegrationSettingsValidator()
    {
        RuleFor(x => x.CallsPerMinute).InclusiveBetween(1, 1000).WithMessage("Limita ANAF este de 1.000 de apeluri pe minut.");
        RuleFor(x => x.AccessRefreshDays).InclusiveBetween(1, 80);
        RuleFor(x => x.ReauthorizeAlertDays).InclusiveBetween(1, 180);
        RuleFor(x => x.MaxAttempts).InclusiveBetween(1, 100);
        RuleFor(x => x.DukTimeoutSeconds).InclusiveBetween(10, 600);
        RuleFor(x => x.JavaPath).MaximumLength(400);
        RuleFor(x => x.DukIntegratorFolder).MaximumLength(400);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetIntegrationSettingsHandler(IIntegrationSettingsStore store) : IQueryHandler<GetIntegrationSettings, IntegrationSettingsDto>
{
    public Task<IntegrationSettingsDto> Handle(GetIntegrationSettings request, CancellationToken cancellationToken) => store.GetAsync(cancellationToken);
}

internal sealed class SaveIntegrationSettingsHandler(IIntegrationSettingsStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveIntegrationSettings, IntegrationSettingsDto>
{
    public async Task<IntegrationSettingsDto> Handle(SaveIntegrationSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        await store.SaveAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        var after = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        audit.Describe("Intg.IntegrationSettings", 1, new { Before = before with { RowVersion = [] }, After = after with { RowVersion = [] } });
        return after;
    }
}
