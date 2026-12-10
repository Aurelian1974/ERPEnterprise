using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Configuration;

// Catalogul HG 2139/2004, nomenclatoarele, formatele de eticheta si seriile numerelor de inventar (02.15 M1 3.4, 3.8, 3.10; ecranele m1-02, m1-06).

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetAssetClassifications : IQuery<IReadOnlyList<ClassificationNodeDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetFixedAssetNomenclatures : IQuery<FixedAssetNomenclaturesDto>;

public sealed record FixedAssetNomenclaturesDto(IReadOnlyList<NomenclatureItemDto> Items, IReadOnlyList<LabelFormatDto> LabelFormats,
    IReadOnlyList<InventoryNumberSeriesDto> InventoryNumberSeries);

/// <summary>Un motiv, un mod de obtinere sau o stare fizica; la valorile livrate codul nu se schimba (se pastreaza cel livrat).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.NomenclatureManage)]
[Audited("FixedAssets.Nomenclature.Save")]
public sealed record SaveFixedAssetNomenclature(NomenclatureItemDto Item) : ICommand<SavedItem>;

public static class NomenclatureKinds
{
    public const string Reason = "REASON";
    public const string Mode = "MODE";
    public const string Condition = "CONDITION";

    /// <summary>Gestiunile de mijloace fixe ale firmei (M4.1b): segmentul analiticului 21x/28xx/29x si gestiunea de pe loc si bon.</summary>
    public const string Custody = "CUSTODY";
}

internal sealed class SaveFixedAssetNomenclatureValidator : AbstractValidator<SaveFixedAssetNomenclature>
{
    public SaveFixedAssetNomenclatureValidator()
    {
        RuleFor(x => x.Item).NotNull();
        RuleFor(x => x.Item.Kind).Must(k => k is NomenclatureKinds.Reason or NomenclatureKinds.Mode or NomenclatureKinds.Condition or NomenclatureKinds.Custody)
            .WithName("kind")
            .WithMessage("Nomenclatorul nu este recunoscut.");
        RuleFor(x => x.Item.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9_.-]+$").WithName("code")
            .WithMessage("Codul are litere, cifre, „.”, „-” și „_”, cel mult 20 de caractere.");
        RuleFor(x => x.Item.Name).NotEmpty().MaximumLength(100).WithName("name").WithMessage("Denumirea este obligatorie (cel mult 100 de caractere).");
        RuleFor(x => x.Item.ReasonKind).NotNull().InclusiveBetween((byte)1, (byte)7).When(x => x.Item.Kind == NomenclatureKinds.Reason)
            .WithName("reasonKind").WithMessage("Tipul motivului este între 1 și 7.");
        RuleFor(x => x.Item.IntakeBehavior).MaximumLength(60).WithName("intakeBehavior").WithMessage("Comportamentul are cel mult 60 de caractere.");
        RuleFor(x => x.Item.RowVersion).NotEmpty().When(x => x.Item.Id is not null).WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetAssetClassificationsHandler(IFixedAssetConfigurationStore store)
    : IQueryHandler<GetAssetClassifications, IReadOnlyList<ClassificationNodeDto>>
{
    public Task<IReadOnlyList<ClassificationNodeDto>> Handle(GetAssetClassifications request, CancellationToken cancellationToken) =>
        store.ListClassificationsAsync(cancellationToken);
}

internal sealed class GetFixedAssetNomenclaturesHandler(IFixedAssetConfigurationStore store, ICurrentContext context)
    : IQueryHandler<GetFixedAssetNomenclatures, FixedAssetNomenclaturesDto>
{
    public Task<FixedAssetNomenclaturesDto> Handle(GetFixedAssetNomenclatures request, CancellationToken cancellationToken) =>
        store.ListNomenclaturesAsync(context.CompanyId, cancellationToken);
}

internal sealed class SaveFixedAssetNomenclatureHandler(IFixedAssetConfigurationStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveFixedAssetNomenclature, SavedItem>
{
    public async Task<SavedItem> Handle(SaveFixedAssetNomenclature request, CancellationToken cancellationToken)
    {
        var item = request.Item with
        {
            Code = request.Item.Code.Trim(),
            Name = request.Item.Name.Trim(),
            ReasonKind = request.Item.Kind == NomenclatureKinds.Reason ? request.Item.ReasonKind : null,
            IntakeBehavior = request.Item.Kind == NomenclatureKinds.Mode ? request.Item.IntakeBehavior?.Trim() : null,
        };
        var saved = await store.SaveNomenclatureAsync(context.CompanyId, item, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Nomenclature." + item.Kind, saved.Id, item with { RowVersion = null });
        return saved;
    }
}
