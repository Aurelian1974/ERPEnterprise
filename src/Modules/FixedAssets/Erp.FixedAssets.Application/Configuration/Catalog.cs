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

/// <summary>Un format de eticheta (pasul M7.7b): Id 0 = format nou; cele livrate se pot doar activa sau dezactiva.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.NomenclatureManage)]
[Audited("FixedAssets.LabelFormat.Save")]
public sealed record SaveLabelFormat(LabelFormatDto Format) : ICommand<SavedItem>;

/// <summary>O serie a numerelor de inventar ale firmei (pasul M7.7b): Id 0 = serie noua; numarul urmator nu scade.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.NomenclatureManage)]
[Audited("FixedAssets.InventoryNumberSeries.Save")]
public sealed record SaveInventoryNumberSeries(InventoryNumberSeriesDto Series) : ICommand<SavedItem>;

/// <summary>Regulile formatului de eticheta: simbologia, dimensiunile tiparibile si campurile cunoscute (M1 3.10).</summary>
public static class LabelFormatRules
{
    public static readonly IReadOnlyList<string> Symbologies = ["Code128", "QR", "DataMatrix"];

    public static readonly IReadOnlyList<string> Fields = ["InventoryNumber", "Name", "Company", "Location", "CommissioningDate"];

    /// <summary>Campurile date sunt cunoscute, fara repetari, cel putin unul.</summary>
    public static bool ValidFields(string? fields)
    {
        var parts = (fields ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 && parts.All(p => Fields.Contains(p, StringComparer.Ordinal)) && parts.Distinct(StringComparer.Ordinal).Count() == parts.Length;
    }
}

internal sealed class SaveLabelFormatValidator : AbstractValidator<SaveLabelFormat>
{
    public SaveLabelFormatValidator()
    {
        RuleFor(x => x.Format).NotNull();
        RuleFor(x => x.Format.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9_.-]+$").WithName("code")
            .WithMessage("Codul are litere, cifre, „.”, „-” și „_”, cel mult 20 de caractere.");
        RuleFor(x => x.Format.Name).NotEmpty().MaximumLength(100).WithName("name").WithMessage("Denumirea este obligatorie (cel mult 100 de caractere).");
        RuleFor(x => x.Format.Symbology).Must(s => LabelFormatRules.Symbologies.Contains(s, StringComparer.Ordinal)).WithName("symbology")
            .WithMessage("Codul etichetei este Code128, QR sau DataMatrix.");
        RuleFor(x => x.Format.WidthMm).InclusiveBetween(10m, 200m).WithName("widthMm").WithMessage("Lățimea este între 10 și 200 mm.");
        RuleFor(x => x.Format.HeightMm).InclusiveBetween(10m, 200m).WithName("heightMm").WithMessage("Înălțimea este între 10 și 200 mm.");
        RuleFor(x => x.Format.Fields).Must(LabelFormatRules.ValidFields).WithName("fields")
            .WithMessage("Alegeți cel puțin un câmp, fiecare o dată: număr de inventar, denumire, firmă, locație, data PIF.");
        RuleFor(x => x.Format.Material).InclusiveBetween((byte)1, (byte)3).WithName("material").WithMessage("Materialul este între 1 și 3.");
        RuleFor(x => x.Format.RowVersion).NotEmpty().When(x => x.Format.Id > 0).WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveInventoryNumberSeriesValidator : AbstractValidator<SaveInventoryNumberSeries>
{
    public SaveInventoryNumberSeriesValidator()
    {
        RuleFor(x => x.Series).NotNull();
        RuleFor(x => x.Series.Kind).InclusiveBetween((byte)1, (byte)2).WithName("kind").WithMessage("Seria este pentru mijloace fixe sau obiecte de inventar.");
        RuleFor(x => x.Series.Prefix).NotEmpty().MaximumLength(20).WithName("prefix").WithMessage("Prefixul este obligatoriu (cel mult 20 de caractere).");
        RuleFor(x => x.Series.NextNumber).GreaterThanOrEqualTo(1).WithName("nextNumber").WithMessage("Numărul următor este cel puțin 1.");
        RuleFor(x => x.Series.Padding).InclusiveBetween((byte)1, (byte)12).WithName("padding").WithMessage("Numărul are între 1 și 12 cifre.");
        RuleFor(x => x.Series.RowVersion).NotEmpty().When(x => x.Series.Id > 0).WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveLabelSettingsHandlers(IFixedAssetConfigurationStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveLabelFormat, SavedItem>, ICommandHandler<SaveInventoryNumberSeries, SavedItem>
{
    public async Task<SavedItem> Handle(SaveLabelFormat request, CancellationToken cancellationToken)
    {
        var fields = string.Join(',', request.Format.Fields.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var format = request.Format with { Code = request.Format.Code.Trim(), Name = request.Format.Name.Trim(), Fields = fields };
        var saved = await store.SaveLabelFormatAsync(format, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.LabelFormat", saved.Id, format with { RowVersion = null });
        return saved;
    }

    public async Task<SavedItem> Handle(SaveInventoryNumberSeries request, CancellationToken cancellationToken)
    {
        var series = request.Series with { Prefix = request.Series.Prefix.TrimStart() };
        var saved = await store.SaveInventoryNumberSeriesAsync(context.CompanyId, series, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InventoryNumberSeries", saved.Id, series with { RowVersion = null });
        return saved;
    }
}
