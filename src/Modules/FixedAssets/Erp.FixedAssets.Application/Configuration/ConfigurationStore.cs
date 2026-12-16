using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Configuration;

// Configurarea Mijloacelor fixe (02.15 M1 3.4–3.11): DTO-urile ecranelor m1-02..m1-06 si portul de date, implementat in Infrastructure.

/// <summary>
/// Setarile firmei (3.11); IfrsEnabledAt e pus de server la activarea regimului IFRS. CapitalizeBorrowingCostsInBook (M2 3.5, pasul M2.5b): politica firmei de a
/// capitaliza dobanda si in BOOK; fara ea, dobanda investitiei intra doar in IFRS. PlacementAccountAnalytics (M4.1b): 0 fara analitic de loc, 1 pe
/// locatie, 2 pe punctul de lucru al locatiei; CustodyAccountAnalytics adauga segmentul gestiunii (21x/28xx/29x „.loc.gestiune”).
/// RevaluationPolicyText (plan 5.1, E12): textul politicii contabile din procesul-verbal de reevaluare, pentru fisele cu valoarea neta zero; la salvare
/// null = neschimbat, gol = sters. ContributionReserveTaxable (plan 5.4): rezerva din reevaluare ramasa la aportul simplu devine impozabila la aport
/// (implicit, citirea A) sau ramane latenta (citirea B). LabelLinkBaseUrl (plan 5.3, punctul 9): adresa aplicatiei pentru linkul din QR-ul fisei; la salvare
/// null = neschimbata, gol = stearsa.
/// </summary>
public sealed record FixedAssetSettingsDto(bool IfrsBookEnabled, byte IntakeFromInvoiceMode, bool AutoCommissionOnIntake, byte DepreciationRunDay,
    bool DepreciationByCostCenter, byte DepreciationPostingDetail, bool ConservationSuspendsBook, bool ConservationSuspendsTax, byte RevaluationMethod,
    byte RevaluationSurplusTransfer, byte BelowThresholdPolicy, byte InUseTracking, bool AutoInUseFromStockIssue, bool InUseIndividualNumbers,
    string RequireApprovalKinds, byte ComponentDefault, bool CountRequiresScan, DateOnly? IfrsEnabledAt, byte[] RowVersion,
    bool CapitalizeBorrowingCostsInBook = false, byte PlacementAccountAnalytics = 0, bool CustodyAccountAnalytics = false,
    bool InUsePersonAnalytics = false, bool OpeningRequiresBalance = false, string? RevaluationPolicyText = null,
    bool ContributionReserveTaxable = true, string? LabelLinkBaseUrl = null);

/// <summary>Un rand al istoricului pragului (3.7).</summary>
public sealed record AssetThresholdDto(int Id, DateOnly ValidFrom, decimal Amount, string LegalReference);

/// <summary>Un profil de amortizare (3.6); Id null = profil nou (copie). Profilurile livrate (IsSystem) sunt doar de citit.</summary>
public sealed record DepreciationProfileDto(int? Id, string Code, string Name, byte Method, string? DegressiveCoefficients, decimal? AcceleratedFirstYearPct,
    bool SwitchToLinear, byte StartConvention, byte StopConvention, byte RoundingMode, string? UnitsBasis, byte AllowedBooks, short? DefaultLifeMonths,
    bool IsSystem, bool IsActive, byte[]? RowVersion);

/// <summary>Regimul unei grupe (3.5 AssetGroupBook): profilul propus, durata propusa, profilurile permise (gol = toate cele permise legal).</summary>
public sealed record AssetGroupBookDto(string BookCode, int DepreciationProfileId, short? DefaultLifeMonths, byte? StartConvention,
    IReadOnlyList<int> AllowedProfileIds);

/// <summary>Grupa de mijloace fixe a firmei (3.5); Id null = grupa noua.</summary>
public sealed record AssetGroupEditDto(int? Id, string Code, string Name, byte Nature, int? DefaultClassificationId, string AssetAccountCode,
    string? DepreciationAccountCode, string? DepreciationExpenseAccountCode, string? ImpairmentAccountCode, string? RevaluationReserveAccountCode,
    bool RevaluationAffectsTax, decimal? NonDeductibleShare, decimal? FiscalDepreciationCap, decimal? MinCapitalizationAmount, bool AllowBelowThreshold,
    byte ComponentPolicy, bool TrackSerialNumber, bool RequireResponsible, bool RequireLocation, int? LabelFormatId, int? InventoryNumberSeriesId,
    bool IsActive, IReadOnlyList<AssetGroupBookDto> Books, byte[]? RowVersion, byte IntangibleKind = 0);

/// <summary>Randul din lista grupelor (m1-03).</summary>
public sealed record AssetGroupListItemDto(int Id, string Code, string Name, byte Nature, string AssetAccountCode, string? DepreciationAccountCode,
    string? ClassificationCode, string? TaxProfileCode, short? TaxLifeMonths, bool IsActive);

/// <summary>Un nod al catalogului HG 2139/2004 (m1-02), lista plata ordonata dupa cod; arborele se construieste din ParentId.</summary>
public sealed record ClassificationNodeDto(int Id, string Code, int? ParentId, byte Level, string Name, decimal? MinLifeYears, decimal? MaxLifeYears,
    byte FiscalCategory, bool IsSelectable, DateOnly? ValidTo)
{
    /// <summary>Durata propusa pe regimul fiscal, in luni (maximul clasei); gol fara interval.</summary>
    public int? ProposedTaxLifeMonths => FiscalRules.ProposedLifeMonths(true, MinLifeYears, MaxLifeYears);

    /// <summary>Durata propusa pe celelalte regimuri, in luni (media intervalului).</summary>
    public int? ProposedLifeMonths => FiscalRules.ProposedLifeMonths(false, MinLifeYears, MaxLifeYears);
}

/// <summary>Un element de nomenclator (3.10). Kind: REASON, MODE, CONDITION; ReasonKind doar la motive; Flag = RequiresAttachment / SuggestsImpairment.</summary>
public sealed record NomenclatureItemDto(int? Id, string Kind, string Code, string Name, byte? ReasonKind, string? IntakeBehavior, bool Flag, bool IsSystem,
    bool IsActive, byte[]? RowVersion);

/// <summary>Un format de eticheta (3.10), doar de citit in M1.</summary>
public sealed record LabelFormatDto(int Id, string Code, string Name, string Symbology, decimal WidthMm, decimal HeightMm, string Fields, byte Material,
    bool IsSystem, bool IsActive, byte[]? RowVersion = null);

/// <summary>O serie de numere de inventar (3.8), doar de citit in M1 (alocarea e in M2).</summary>
public sealed record InventoryNumberSeriesDto(int Id, byte Kind, string Prefix, long NextNumber, byte Padding, bool IsDefault, bool IsActive,
    byte[]? RowVersion = null);

public sealed record SavedItem(int Id, byte[] RowVersion);

/// <summary>Portul configurarii (fa.usp_*). Erorile SQL: 65002, 65006, 65008, 65015 inexistent, 65016 versiune, 65017 cod repetat.</summary>
public interface IFixedAssetConfigurationStore
{
    Task<FixedAssetSettingsDto?> GetSettingsAsync(int companyId, CancellationToken ct);

    Task<byte[]> SaveSettingsAsync(int companyId, FixedAssetSettingsDto settings, int userId, CancellationToken ct);

    Task<IReadOnlyList<AssetThresholdDto>> ListThresholdsAsync(int companyId, CancellationToken ct);

    Task<int> AddThresholdAsync(int companyId, DateOnly validFrom, decimal amount, string legalReference, int userId, CancellationToken ct);

    Task<IReadOnlyList<DepreciationProfileDto>> ListProfilesAsync(CancellationToken ct);

    Task<SavedItem> SaveProfileAsync(DepreciationProfileDto profile, int userId, CancellationToken ct);

    Task<IReadOnlyList<AssetGroupListItemDto>> ListGroupsAsync(int companyId, CancellationToken ct);

    Task<AssetGroupEditDto?> GetGroupAsync(int companyId, int id, CancellationToken ct);

    Task<SavedItem> SaveGroupAsync(int companyId, AssetGroupEditDto group, int userId, CancellationToken ct);

    Task<IReadOnlyList<ClassificationNodeDto>> ListClassificationsAsync(CancellationToken ct);

    /// <summary>Motivele, modurile, starile, formatele de eticheta si seriile numerelor de inventar ale firmei.</summary>
    Task<FixedAssetNomenclaturesDto> ListNomenclaturesAsync(int companyId, CancellationToken ct);

    /// <summary>Gestiunile (CUSTODY, M4.1b) sunt ale firmei; celelalte nomenclatoare sunt comune.</summary>
    Task<SavedItem> SaveNomenclatureAsync(int companyId, NomenclatureItemDto item, int userId, CancellationToken ct);

    /// <summary>fa.usp_LabelFormat_Save (pasul M7.7b); Id 0 = format nou.</summary>
    Task<SavedItem> SaveLabelFormatAsync(LabelFormatDto format, int userId, CancellationToken ct);

    /// <summary>fa.usp_InventoryNumberSeries_Save (pasul M7.7b); Id 0 = serie noua.</summary>
    Task<SavedItem> SaveInventoryNumberSeriesAsync(int companyId, InventoryNumberSeriesDto series, int userId, CancellationToken ct);

}

/// <summary>Codurile de eroare ale configurarii ridicate din handler-e (aceleasi nume ca in M1 7).</summary>
public static class FixedAssetErrorCodes
{
    public const string TaxLifeOutOfRange = "FA_TAX_LIFE_OUT_OF_RANGE";
    public const string ClassificationNotSelectable = "FA_CLASSIFICATION_NOT_SELECTABLE";
    public const string GroupAccountInvalid = "FA_GROUP_ACCOUNT_INVALID";
    public const string TaxMethodNotAllowed = "FA_TAX_METHOD_NOT_ALLOWED";
    public const string ThresholdDateConflict = "FA_THRESHOLD_DATE_CONFLICT";
    public const string UsefulLifeReasonRequired = "FA_USEFUL_LIFE_REASON_REQUIRED";
    public const string ProfileBookNotAllowed = "FA_PROFILE_BOOK_NOT_ALLOWED";
    public const string DegressiveLifeUnsupported = "FA_DEGRESSIVE_LIFE_UNSUPPORTED";
    public const string NotFound = "FA_NOT_FOUND";
    public const string SplitSharesInvalid = "FA_SPLIT_SHARES_INVALID";
}
