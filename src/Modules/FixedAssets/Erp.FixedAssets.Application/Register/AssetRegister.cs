using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Register;

// Registrul in interfata (02.15 M2 3.1, 11; ecranele m2-01 lista fiselor si m2-02 fisa, pasul M2.7a). Sumele pleaca in JSON ca text invariant („5890.00”);
// fara dreptul FixedAssets.Asset.ViewValues (administratorul de patrimoniu, M2 8) valorile lipsesc.

/// <summary>Un rand al listei fiselor. Status: 1 In curs de PIF · 2 In functiune · 3 In conservare · 4 Amortizata complet · 7 Compusa · 8 Iesita · 9 Anulata.</summary>
public sealed record AssetListItemDto(long Id, string InventoryNumber, string Name, string? SerialNumber, string AssetGroupCode, byte Status, bool BelowThreshold,
    DateOnly? CommissioningDate, DateOnly? WarrantyUntil, string? LocationName, string? ResponsibleName, string? BookGross, string? BookDepreciation,
    string? BookNet, string? TaxNet);

/// <summary>O pagina a listei, cu totalurile filtrului (pe regimul contabil) si numaratorile filtrelor rapide pe fisele active.</summary>
public sealed record AssetPageDto(IReadOnlyList<AssetListItemDto> Items, int Total, string? BookGross, string? BookDepreciation, string? BookNet,
    int WithoutCommissioning, int BelowThreshold, int WarrantyExpiring, bool ValuesVisible);

public sealed record AssetPlacementDto(DateOnly ValidFrom, DateOnly? ValidTo, int? LocationId, string? LocationCode, string? LocationName,
    int? ResponsibleEmployeeId, string? ResponsibleName, int? CostCenterId, string? CostCenterCode, string? CostCenterName, int? DepartmentId,
    string? DepartmentName, string SourceDocumentType, long SourceDocumentId, string? SourceNumber);

/// <summary>Un regim al fisei, cu valorile curente din jurnal (null fara dreptul de valori). Method: metoda profilului (M1 3.6).</summary>
public sealed record AssetBookDetailDto(string BookCode, int DepreciationProfileId, string ProfileCode, string ProfileName, byte Method, short UsefulLifeMonths,
    short PriorDepreciationMonths, DateOnly? DepreciationStart, DateOnly? DepreciationEnd, bool IsSuspended, int DepreciatedMonths, string? IntakeValue,
    string? ImprovementValue, string? GrossValue, string? AccumulatedDepreciation, string? Impairment, string? RevaluationReserve, string? NetValue);

public sealed record AssetComponentDto(long Id, string? InventoryNumber, string Name, byte Status, short? ComponentNo, string? BookGross);

/// <summary>Un document cu efect in jurnalul fisei (intrarea, ajustarea; amortizarea si operatiile vin cu M3–M5), cu miscarea pe regimul contabil si fiscal.</summary>
public sealed record AssetHistoryDto(string DocumentType, long DocumentId, string? Number, string? TransactionCode, DateOnly? DocumentDate, string MovementType,
    DateOnly PeriodDate, string? BookGrossDelta, string? BookDepreciationDelta, string? TaxGrossDelta, string? TaxDepreciationDelta);

/// <summary>Un proces-verbal PIF al fisei. Status: 2 validat, 3 stornat.</summary>
public sealed record AssetCommissioningRefDto(long Id, string? Number, string TransactionCode, DateOnly CommissioningDate, byte Status, bool IsAutomatic,
    DateOnly? ReversalDate);

/// <summary>Intrarea care a adus fisa (sursa din tab-ul General).</summary>
public sealed record AssetSourceDto(long IntakeId, string? IntakeNumber, string TransactionCode, DateOnly DocumentDate, short LineNumber,
    string? SourceDocumentRef, string? SourceDocumentType);

/// <summary>Fisa mijlocului fix (m2-02).</summary>
public sealed record AssetDetailDto(long Id, string? InventoryNumber, string? PreviousInventoryNumber, string Name, int? ItemId, string? ItemCode, string? ItemName,
    int AssetGroupId, string AssetGroupCode, string AssetGroupName, bool SerialRequired, int? ClassificationId, string? ClassificationCode,
    string? ClassificationName, decimal? MinLifeYears, decimal? MaxLifeYears, string AcquisitionModeCode, string AcquisitionModeName, byte Status,
    DateOnly IntakeDate, DateOnly? CommissioningDate, DateOnly? DisposalDate, long? ParentAssetId, string? ParentInventoryNumber, short? ComponentNo,
    string? SerialNumber, short? ManufactureYear, int? SupplierPartnerId, string? SupplierName, DateOnly? WarrantyUntil, bool BelowThreshold, bool IsLeased,
    string? Notes, AssetSourceDto? Source, AssetPlacementDto? Placement, IReadOnlyList<AssetPlacementDto> Placements, IReadOnlyList<AssetBookDetailDto> Books,
    IReadOnlyList<AssetComponentDto> Components, IReadOnlyList<AssetHistoryDto> History, IReadOnlyList<AssetCommissioningRefDto> Commissionings,
    bool ValuesVisible, byte[] RowVersion, EntityPropertiesDto? TechnicalData = null, byte? PropertyVatClass = null, bool PropertyVatOption = false,
    bool IsProperty = false);

/// <summary>Filtrul listei (fa.usp_Asset_List). Scope: 1 active, 2 inchise, 0 toate.</summary>
public sealed record AssetListFilter(string? Search, byte Scope, int? AssetGroupId, int? LocationId, int? ResponsibleEmployeeId, bool WithoutCommissioning,
    bool BelowThreshold, DateOnly Today, bool WarrantyExpiring, int Page, int PageSize);

/// <summary>Randul listei asa cum vine din SQL; sumele se transforma in text in handler.</summary>
public sealed record AssetListRow(long Id, string InventoryNumber, string Name, string? SerialNumber, string AssetGroupCode, byte Status, bool BelowThreshold,
    DateOnly? CommissioningDate, DateOnly? WarrantyUntil, string? LocationName, string? ResponsibleName, decimal? BookGross, decimal? BookDepreciation,
    decimal? BookNet, decimal? TaxNet);

public sealed record AssetListPage(IReadOnlyList<AssetListRow> Rows, int Total, decimal BookGross, decimal BookDepreciation, decimal BookNet,
    int WithoutCommissioning, int BelowThreshold, int WarrantyExpiring);

/// <summary>Valorile unui regim din SQL.</summary>
public sealed record AssetBookRow(string BookCode, int DepreciationProfileId, string ProfileCode, string ProfileName, byte Method, short UsefulLifeMonths,
    short PriorDepreciationMonths, DateOnly? DepreciationStart, DateOnly? DepreciationEnd, bool IsSuspended, int DepreciatedMonths, decimal IntakeValue,
    decimal ImprovementValue, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment, decimal RevaluationReserve);

public sealed record AssetHistoryRow(string DocumentType, long DocumentId, string? Number, string? TransactionCode, DateOnly? DocumentDate, string MovementType,
    DateOnly PeriodDate, decimal BookGrossDelta, decimal BookDepreciationDelta, decimal TaxGrossDelta, decimal TaxDepreciationDelta);

public sealed record AssetComponentRow(long Id, string? InventoryNumber, string Name, byte Status, short? ComponentNo, decimal BookGross);

/// <summary>Fisa asa cum vine din SQL (fara transformarea sumelor).</summary>
public sealed record AssetRecord(AssetDetailDto Header, IReadOnlyList<AssetBookRow> Books, IReadOnlyList<AssetComponentRow> Components,
    IReadOnlyList<AssetHistoryRow> History);

/// <summary>Portul registrului (fa.usp_Asset_List, _Get, _SaveDescriptive). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65122 starea, 65116 date invalide.</summary>
public interface IAssetRegisterStore
{
    Task<AssetListPage> ListAsync(int companyId, AssetListFilter filter, CancellationToken ct);

    Task<AssetRecord?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<byte[]> SaveDescriptiveAsync(int companyId, int userId, long id, string name, string? serialNumber, short? manufactureYear, DateOnly? warrantyUntil,
        string? notes, byte[] rowVersion, CancellationToken ct);

    /// <summary>Clasificarea imobilului pentru TVA (fa.usp_Asset_SavePropertyVat); 65123 pe alta grupa sau optiune nepermisa. Intoarce versiunea noua.</summary>
    Task<byte[]> SavePropertyVatAsync(int companyId, int userId, long id, byte? propertyVatClass, bool propertyVatOption, byte[] rowVersion, CancellationToken ct);

    /// <summary>Blocheaza fisa si ii verifica starea si versiunea inaintea datelor tehnice (fa.usp_Asset_Touch); intoarce versiunea noua.</summary>
    Task<byte[]> TouchAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

/// <summary>Lista fiselor (m2-01), paginata pe server. WarrantyExpiring: garantia furnizorului expira in urmatoarele 60 de zile (M2 10).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssets(string? Search = null, byte Scope = 1, int? AssetGroupId = null, int? LocationId = null, int? ResponsibleEmployeeId = null,
    bool WithoutCommissioning = false, bool BelowThreshold = false, bool WarrantyExpiring = false, int Page = 1, int PageSize = 50) : IQuery<AssetPageDto>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAsset(long Id) : IQuery<AssetDetailDto>;

/// <summary>Campurile descriptive ale fisei (denumire, serie, an, garantie, observatii), salvate direct, cu audit (M2 3.1).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetEditDescriptive)]
[Audited("FixedAssets.Asset.SaveDescriptive")]
public sealed record SaveAssetDescriptive(long Id, string Name, string? SerialNumber, short? ManufactureYear, DateOnly? WarrantyUntil, string? Notes,
    byte[] RowVersion) : ICommand<byte[]>;

/// <summary>Felul imobilului pentru TVA (1 constructie noua, 2 teren construibil, 3 constructie veche, 4 teren neconstruibil) si optiunea de taxare
/// (numai 3 si 4), pe terenuri si cladiri; FV-MF deriva din ele regimul TVA propus (M5.3, raspunsul 13).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetEditDescriptive)]
[Audited("FixedAssets.Asset.SavePropertyVat")]
public sealed record SaveAssetPropertyVat(long Id, byte? PropertyVatClass, bool PropertyVatOption, byte[] RowVersion) : ICommand<byte[]>;

internal sealed class GetAssetsValidator : AbstractValidator<GetAssets>
{
    public GetAssetsValidator()
    {
        RuleFor(x => x.Scope).InclusiveBetween((byte)0, (byte)2).WithName("scope").WithMessage("Filtrul de stare nu este recunoscut.");
        RuleFor(x => x.Page).GreaterThan(0).WithName("page").WithMessage("Pagina începe de la 1.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, 200).WithName("pageSize").WithMessage("O pagină are între 1 și 200 de fișe.");
        RuleFor(x => x.Search).MaximumLength(100).WithName("search").WithMessage("Căutarea are cel mult 100 de caractere.");
    }
}

/// <summary>
/// Datele tehnice ale fisei (tab-ul „Date tehnice”, M2 3.1; pasul M2.7e): proprietatile configurabile ale Nucleului cu EntityType = Asset, inlocuite toate,
/// cu versiunea fisei si audit inainte/dupa. Regulile de tip si proprietatile obligatorii sunt ale Nucleului (02.01 3.2).
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetEditDescriptive)]
[Audited("FixedAssets.Asset.SaveTechnicalData")]
public sealed record SaveAssetTechnicalData(long Id, IReadOnlyList<EntityPropertyValue> Values, byte[] RowVersion) : ICommand<byte[]>;

internal sealed class SaveAssetTechnicalDataValidator : AbstractValidator<SaveAssetTechnicalData>
{
    public SaveAssetTechnicalDataValidator()
    {
        RuleFor(x => x.Values).NotNull().Must(v => v.Count <= 500).WithName("properties").WithMessage("Prea multe valori.");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveAssetPropertyVatValidator : AbstractValidator<SaveAssetPropertyVat>
{
    public SaveAssetPropertyVatValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0);
        RuleFor(x => x.PropertyVatClass).InclusiveBetween((byte)1, (byte)4).When(x => x.PropertyVatClass is not null);
        RuleFor(x => x.PropertyVatOption).Equal(false).When(x => x.PropertyVatClass is not (3 or 4))
            .WithMessage("Opțiunea de taxare se exercită numai pentru construcțiile vechi și terenurile neconstruibile.");
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class SaveAssetDescriptiveValidator : AbstractValidator<SaveAssetDescriptive>
{
    public SaveAssetDescriptiveValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithName("name").WithMessage("Denumirea bunului este obligatorie (cel mult 200 de caractere).");
        RuleFor(x => x.SerialNumber).MaximumLength(100).WithName("serialNumber").WithMessage("Seria are cel mult 100 de caractere.");
        RuleFor(x => x.ManufactureYear).InclusiveBetween((short)1900, (short)2200).When(x => x.ManufactureYear is not null).WithName("manufactureYear")
            .WithMessage("Anul de fabricație este între 1900 și 2200.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

/// <summary>Sumele ca text invariant cu doua zecimale (UI-ul nu calculeaza bani cu number).</summary>
internal static class RegisterMoney
{
    public static string? Text(decimal? value, bool visible) =>
        visible && value is { } v ? decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture) : null;
}

internal sealed class AssetRegisterHandlers(IAssetRegisterStore store, IEntityPropertyService properties, ICurrentContext context, TimeProvider time,
    IAuditScope audit) : IQueryHandler<GetAssets, AssetPageDto>, IQueryHandler<GetAsset, AssetDetailDto>, ICommandHandler<SaveAssetDescriptive, byte[]>, ICommandHandler<SaveAssetPropertyVat, byte[]>,
    ICommandHandler<SaveAssetTechnicalData, byte[]>
{
    public async Task<AssetPageDto> Handle(GetAssets request, CancellationToken cancellationToken)
    {
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var page = await store.ListAsync(context.CompanyId, new AssetListFilter(search, request.Scope, request.AssetGroupId, request.LocationId,
            request.ResponsibleEmployeeId, request.WithoutCommissioning, request.BelowThreshold, BusinessDay.Today(time), request.WarrantyExpiring, request.Page,
            request.PageSize), cancellationToken).ConfigureAwait(false);
        return new AssetPageDto(
            [.. page.Rows.Select(r => new AssetListItemDto(r.Id, r.InventoryNumber, r.Name, r.SerialNumber, r.AssetGroupCode, r.Status, r.BelowThreshold,
                r.CommissioningDate, r.WarrantyUntil, r.LocationName, r.ResponsibleName, RegisterMoney.Text(r.BookGross, visible),
                RegisterMoney.Text(r.BookDepreciation, visible), RegisterMoney.Text(r.BookNet, visible), RegisterMoney.Text(r.TaxNet, visible)))],
            page.Total, RegisterMoney.Text(page.BookGross, visible), RegisterMoney.Text(page.BookDepreciation, visible), RegisterMoney.Text(page.BookNet, visible),
            page.WithoutCommissioning, page.BelowThreshold, page.WarrantyExpiring, visible);
    }

    public async Task<AssetDetailDto> Handle(GetAsset request, CancellationToken cancellationToken)
    {
        var record = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa nu există în firma curentă.");
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        string? M(decimal value) => RegisterMoney.Text(value, visible);
        return record.Header with
        {
            Books = [.. record.Books.Select(b => new AssetBookDetailDto(b.BookCode, b.DepreciationProfileId, b.ProfileCode, b.ProfileName, b.Method,
                b.UsefulLifeMonths, b.PriorDepreciationMonths, b.DepreciationStart, b.DepreciationEnd, b.IsSuspended, b.DepreciatedMonths, M(b.IntakeValue),
                M(b.ImprovementValue), M(b.GrossValue), M(b.AccumulatedDepreciation), M(b.Impairment), M(b.RevaluationReserve),
                M(b.GrossValue - b.AccumulatedDepreciation - b.Impairment)))],
            Components = [.. record.Components.Select(c => new AssetComponentDto(c.Id, c.InventoryNumber, c.Name, c.Status, c.ComponentNo, M(c.BookGross)))],
            History = [.. record.History.Select(h => new AssetHistoryDto(h.DocumentType, h.DocumentId, h.Number, h.TransactionCode, h.DocumentDate, h.MovementType,
                h.PeriodDate, M(h.BookGrossDelta), M(h.BookDepreciationDelta), M(h.TaxGrossDelta), M(h.TaxDepreciationDelta)))],
            ValuesVisible = visible,
            TechnicalData = await properties.GetAsync(PropertyEntities.Asset, request.Id, cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task<byte[]> Handle(SaveAssetTechnicalData request, CancellationToken cancellationToken)
    {
        var rowVersion = await store.TouchAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        var before = await properties.GetAsync(PropertyEntities.Asset, request.Id, cancellationToken).ConfigureAwait(false);
        await properties.SaveAsync(PropertyEntities.Asset, request.Id, request.Values, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Asset", request.Id, new { Before = before.Values, After = request.Values });
        return rowVersion;
    }

    public async Task<byte[]> Handle(SaveAssetDescriptive request, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa nu există în firma curentă.");
        if (current.Header.SerialRequired && string.IsNullOrWhiteSpace(request.SerialNumber))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>
            {
                ["serialNumber"] = [$"Grupa {current.Header.AssetGroupCode} cere seria de fabricație."],
            });
        }

        var rowVersion = await store.SaveDescriptiveAsync(context.CompanyId, context.UserId, request.Id, request.Name.Trim(), request.SerialNumber?.Trim(),
            request.ManufactureYear, request.WarrantyUntil, request.Notes?.Trim(), request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Asset", request.Id, new
        {
            Before = new { current.Header.Name, current.Header.SerialNumber, current.Header.ManufactureYear, current.Header.WarrantyUntil, current.Header.Notes },
            After = new { request.Name, request.SerialNumber, request.ManufactureYear, request.WarrantyUntil, request.Notes },
        });
        return rowVersion;
    }

    public async Task<byte[]> Handle(SaveAssetPropertyVat request, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa nu există în firma curentă.");
        var rowVersion = await store.SavePropertyVatAsync(context.CompanyId, context.UserId, request.Id, request.PropertyVatClass, request.PropertyVatOption,
            request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Asset", request.Id, new
        {
            Before = new { current.Header.PropertyVatClass, current.Header.PropertyVatOption },
            After = new { request.PropertyVatClass, request.PropertyVatOption },
        });
        return rowVersion;
    }
}
