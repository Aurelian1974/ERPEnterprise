using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Setup;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Configuration;

// Setarile firmei si pragul de incadrare (02.15 M1 3.7, 3.11, 4.3; ecranul m1-05).

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetFixedAssetSettings : IQuery<FixedAssetSettingsDto>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.Settings.Save")]
public sealed record SaveFixedAssetSettings(FixedAssetSettingsDto Settings) : ICommand<byte[]>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetAssetThresholds : IQuery<IReadOnlyList<AssetThresholdDto>>;

/// <summary>Rand nou de prag (4.3): refuzat intr-o luna in care nu se mai scriu documente (65006).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.Threshold.Add")]
public sealed record AddAssetThreshold(DateOnly ValidFrom, decimal Amount, string LegalReference) : ICommand<int>;

internal sealed class SaveFixedAssetSettingsValidator : AbstractValidator<SaveFixedAssetSettings>
{
    private static readonly HashSet<string> ApprovalKinds = new(StringComparer.Ordinal)
    {
        "INTAKE", "DISPOSAL", "REVALUATION", "IMPAIRMENT", "RESTRUCTURE", "TRANSFER", "CONSERVATION", "INUSE",
    };

    public SaveFixedAssetSettingsValidator()
    {
        RuleFor(x => x.Settings).NotNull();
        RuleFor(x => x.Settings.IntakeFromInvoiceMode).InclusiveBetween((byte)1, (byte)3).WithName("intakeFromInvoiceMode")
            .WithMessage("Modul de preluare din factură este 1, 2 sau 3.");
        RuleFor(x => x.Settings.DepreciationRunDay).LessThanOrEqualTo((byte)28).WithName("depreciationRunDay")
            .WithMessage("Ziua calculului este între 0 (doar manual) și 28.");
        RuleFor(x => x.Settings.DepreciationPostingDetail).Must(v => v is 1 or 2).WithName("depreciationPostingDetail")
            .WithMessage("Detalierea notei este pe grupă și centru de cost sau pe bun.");
        RuleFor(x => x.Settings.RevaluationMethod).Must(v => v is 1 or 2).WithName("revaluationMethod").WithMessage("Metoda reevaluării este netă sau brută.");
        RuleFor(x => x.Settings.RevaluationSurplusTransfer).Must(v => v is 1 or 2).WithName("revaluationSurplusTransfer")
            .WithMessage("Transferul rezervei este lunar sau la ieșire.");
        RuleFor(x => x.Settings.BelowThresholdPolicy).InclusiveBetween((byte)1, (byte)3).WithName("belowThresholdPolicy")
            .WithMessage("Politica pentru bunurile sub prag este 1, 2 sau 3.");
        RuleFor(x => x.Settings.InUseTracking).Must(v => v is 0 or 1).WithName("inUseTracking").WithMessage("Evidența de folosință este 0 sau 1.");
        RuleFor(x => x.Settings.ComponentDefault).LessThanOrEqualTo((byte)2).WithName("componentDefault")
            .WithMessage("Politica implicită a componentelor este 0, 1 sau 2.");
        RuleFor(x => x.Settings.PlacementAccountAnalytics).LessThanOrEqualTo((byte)2).WithName("placementAccountAnalytics")
            .WithMessage("Analiticul de loc este 0 (fără), 1 (locația) sau 2 (punctul de lucru).");
        RuleFor(x => x.Settings.RequireApprovalKinds).NotNull().MaximumLength(100)
            .Must(v => v is null || v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(ApprovalKinds.Contains))
            .WithName("requireApprovalKinds").WithMessage("Documentele care cer aprobare nu sunt recunoscute.");
        RuleFor(x => x.Settings.LabelLinkBaseUrl).MaximumLength(300).WithName("labelLinkBaseUrl").WithMessage("Adresa are cel mult 300 de caractere.");
        RuleFor(x => x.Settings.LabelLinkBaseUrl)
            .Must(v => string.IsNullOrWhiteSpace(v) || (Uri.TryCreate(v.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
                && string.IsNullOrEmpty(u.Query)))
            .WithName("labelLinkBaseUrl").WithMessage("Treceți adresa completă a aplicației, de exemplu https://erp.firma.ro.");
        RuleFor(x => x.Settings.RevaluationPolicyText).MaximumLength(2000).WithName("revaluationPolicyText")
            .WithMessage("Textul politicii contabile are cel mult 2.000 de caractere.");
        RuleFor(x => x.Settings.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class AddAssetThresholdValidator : AbstractValidator<AddAssetThreshold>
{
    public AddAssetThresholdValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Pragul este pozitiv.");
        RuleFor(x => x.LegalReference).NotEmpty().MaximumLength(200).WithMessage("Actul normativ este obligatoriu (cel mult 200 de caractere).");
    }
}

/// <summary>Firma fara setari (modul activat dupa crearea ei, fara FirmaModificata) le primeste la prima deschidere, ca ecranul sa aiba o versiune.</summary>
internal sealed class GetFixedAssetSettingsHandler(IFixedAssetConfigurationStore store, IFixedAssetCompanySetup setup, ICurrentContext context)
    : IQueryHandler<GetFixedAssetSettings, FixedAssetSettingsDto>
{
    public async Task<FixedAssetSettingsDto> Handle(GetFixedAssetSettings request, CancellationToken cancellationToken)
    {
        var settings = await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (settings is not null)
        {
            return settings;
        }

        await setup.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Firma nu are setări de mijloace fixe.");
    }
}

internal sealed class SaveFixedAssetSettingsHandler(IFixedAssetConfigurationStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveFixedAssetSettings, byte[]>
{
    public async Task<byte[]> Handle(SaveFixedAssetSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var version = await store.SaveSettingsAsync(context.CompanyId, request.Settings, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Settings", context.CompanyId,
            new { Before = before is null ? null : before with { RowVersion = [] }, After = request.Settings with { RowVersion = [] } });
        return version;
    }
}

internal sealed class GetAssetThresholdsHandler(IFixedAssetConfigurationStore store, ICurrentContext context)
    : IQueryHandler<GetAssetThresholds, IReadOnlyList<AssetThresholdDto>>
{
    public Task<IReadOnlyList<AssetThresholdDto>> Handle(GetAssetThresholds request, CancellationToken cancellationToken) =>
        store.ListThresholdsAsync(context.CompanyId, cancellationToken);
}

internal sealed class AddAssetThresholdHandler(IFixedAssetConfigurationStore store, IAccountingPeriodGuard periods, IOutbox outbox, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<AddAssetThreshold, int>
{
    public async Task<int> Handle(AddAssetThreshold request, CancellationToken cancellationToken)
    {
        // Un prag cu data intr-o luna in care modulele nu mai scriu documente ar reincadra retroactiv intrari contate (4.5).
        if (!await periods.CanWriteAsync(context.CompanyId, request.ValidFrom, PeriodWriteKind.SourceDocument, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict(FixedAssetErrorCodes.ThresholdDateConflict,
                $"Luna lui {request.ValidFrom:dd.MM.yyyy} este închisă; pragul nu se poate aplica de la această dată.");
        }

        var id = await store.AddThresholdAsync(context.CompanyId, request.ValidFrom, request.Amount, request.LegalReference.Trim(), context.UserId,
            cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new PragMijloaceFixeModificat(request.ValidFrom, request.Amount)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Threshold", id, new { request.ValidFrom, request.Amount, request.LegalReference });
        return id;
    }
}
