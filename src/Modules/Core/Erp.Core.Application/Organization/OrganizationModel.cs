using Erp.Core.Contracts;

namespace Erp.Core.Application.Organization;

/// <summary>Rezultatul unei salvari: cheia si RowVersion-ul nou (concurenta optimista, SQL-18).</summary>
public sealed record SavedEntity(int Id, byte[] RowVersion);

public sealed record CompanyGroupNode(int Id, string Code, string Name, int? ParentGroupId, int? ParentCompanyId, bool IsActive, byte[] RowVersion);

/// <summary>Firma din arbore; adresa e sediul social (domiciliul fiscal), cu localitatea SIRUTA din care rezulta UAT-ul.</summary>
public sealed record CompanyNode(int Id, int? GroupId, string Code, string Name, string FiscalCode, bool VatPayer, bool IsActive, string Address,
    string City, int? CitySirutaCode, string CountryCode);

/// <summary>
/// Sediu secundar (02.01, 3.1.1): BranchKind 1 sucursala (CUI si ORC proprii, direct sub firma), 2 punct de lucru (direct sub firma sau
/// sub o sucursala a ei, ParentBranchId). EmployeeCount si IsDesignatedSeat sunt datele manuale ale statutului fiscal.
/// </summary>
public sealed record BranchNode(int Id, int CompanyId, string Code, string Name, string Address, string City, int? CitySirutaCode, string? CountyCode,
    string CountryCode, string? PostalCode, bool IsActive, byte[] RowVersion, string? Phone, string? Email, byte BranchKind, int? ParentBranchId,
    string? FiscalCode, string? TradeRegisterNo, int EmployeeCount, bool IsDesignatedSeat);

/// <summary>Tipul sediului secundar (core.Branch.BranchKind).</summary>
public static class BranchKinds
{
    public const byte Subsidiary = 1;     // sucursala
    public const byte WorkPoint = 2;      // punct de lucru
}

/// <summary>
/// Participatia la capitalul unei firme; detinatorul e o firma din instalare (HolderCompanyId) sau o societate din afara grupului
/// (ExternalHolderCountryCode completat). Procentul e sir zecimal invariant, de exemplu „70.00” (UI-05). Peste 50% = filiala.
/// </summary>
public sealed record ShareholdingDto(int Id, int HeldCompanyId, string HeldCompanyName, int? HolderCompanyId, string HolderName,
    string? ExternalHolderCountryCode, string? ExternalHolderFiscalCode, string CapitalPercent, byte[] RowVersion);

/// <summary>
/// Statutul fiscal calculat al unui sediu secundar (core.fn_SecondaryEstablishmentStatus): 1 sucursala cu CUI propriu, 2 fara CIF,
/// 3 pe CIF-ul firmei, 4 pe CIF-ul sucursalei-parinte, 5 CIF propriu, 6 sediu desemnat cu CIF propriu, 7 pe CIF-ul sediului desemnat,
/// 8 lipseste sediul desemnat, 9 de clarificat (variantele firma / sucursala difera), 10 UAT nedeterminat. CifBranchId = sediul al
/// carui CIF se foloseste. NewSince = data regulii de la care sediul are CIF propriu (sub pragul regulii anterioare).
/// </summary>
public sealed record BranchFiscalStatusDto(int BranchId, byte Status, int? CifBranchId, int? UatSirutaCode, byte? CompanyVariantStatus,
    byte? BranchVariantStatus, DateOnly? NewSince);

/// <summary>LocationType: 1 birou, 2 depozit, 3 magazin, 4 fabrica, 5 santier, 6 punct de livrare.</summary>
public sealed record LocationNode(int Id, int CompanyId, int? BranchId, string Code, string Name, byte LocationType, string? Address,
    string? City, int? CitySirutaCode, string? CountyCode, string? CountryCode, string? PostalCode, bool IsActive, byte[] RowVersion, string? Phone, string? Email,
    bool IsInUseStorage);

/// <summary>Arborele structurii organizatorice (macheta 03), filtrat dupa drepturi.</summary>
public sealed record OrgTreeDto(IReadOnlyList<CompanyGroupNode> Groups, IReadOnlyList<CompanyNode> Companies,
    IReadOnlyList<BranchNode> Branches, IReadOnlyList<LocationNode> Locations, IReadOnlyList<CompanyContactDto> Contacts,
    IReadOnlyList<ShareholdingDto> Shareholdings, IReadOnlyList<BranchFiscalStatusDto> FiscalStatuses);

/// <summary>Capitalul social e sir zecimal invariant (de exemplu „200.00”), ca toate valorile banesti din API (UI-05).</summary>
public sealed record CompanyDetailDto(int Id, int? GroupId, string Code, string Name, string FiscalCode, bool VatPayer, bool VatOnCollection,
    string TradeRegisterNo, string? ShareCapital, string Address, string City, int? CitySirutaCode, string? CountyCode, string CountryCode, string? PostalCode,
    string FunctionalCurrency, int DefaultPrecisionPolicyId, bool IncludeInConsolidation, bool IsActive, string ModifiedByName,
    DateTime LastChangedAt, byte[] RowVersion, IReadOnlyList<CompanyBankAccountDto> BankAccounts, IReadOnlyList<CompanyAddressDto> Addresses,
    string? Phone, string? Email, IReadOnlyList<CompanyContactDto> Contacts);

/// <summary>Adresa firmei pe tip (core.AddressType, configurabil). Sediul social e pe fișa firmei.</summary>
public sealed record CompanyAddressDto(int Id, int CompanyId, int AddressType, string? Name, string Address, string City, int? CitySirutaCode, string? CountyCode,
    string CountryCode, string? PostalCode, string? Phone, string? Email, bool IsDefault, bool IsActive, byte[] RowVersion);

public sealed record CompanyContactDto(int Id, int CompanyId, string Name, string? Role, string? Phone, string? Email, string? Notes, bool IsActive, byte[] RowVersion, int? BranchId = null, int? LocationId = null);

public sealed record CompanyBankAccountDto(int Id, int CompanyId, string Iban, string BankName, string Currency, bool IsDefault, bool IsActive, byte[] RowVersion);

public sealed record CountryDto(string Code, string Name);

public sealed record CountyDto(string Code, string CountryCode, string Name);

public sealed record PrecisionPolicyDto(int Id, string Code, string Name);

public sealed record DocumentTypeDto(string Code, string ModuleCode, string Name, bool IsFiscalDefault);

public sealed record AddressTypeDto(int Id, string Code, string Name, int SortOrder, bool IsSystem, bool IsActive, byte[] RowVersion);

public sealed record OrgLookupsDto(IReadOnlyList<CountryDto> Countries, IReadOnlyList<CountyDto> Counties,
    IReadOnlyList<PrecisionPolicyDto> PrecisionPolicies, IReadOnlyList<DocumentTypeDto> DocumentTypes, IReadOnlyList<AddressTypeDto> AddressTypes);

/// <summary>O firma din selectorul de firma (antet).</summary>
public sealed record CompanySummaryDto(int Id, string Code, string Name);

public sealed record NumberSeriesDto(int Id, int CompanyId, int? BranchId, string? BranchCode, string? BranchName, string DocumentTypeCode,
    string DocumentTypeName, string Prefix, short Year, long NextNumber, long FirstNumber, long UsedCount, byte Padding, bool IsFiscal,
    bool IsDefault, bool AutoRollover, DateTime? LastUsedAt, DateTime? ClosedAt, byte[] RowVersion);

/// <summary>Accesul la date pentru structura organizatorica si serii (implementat in Infrastructure, NET-06).</summary>
public interface IOrganizationStore
{
    Task<OrgTreeDto> GetTreeAsync(int userId, DateOnly atDate, CancellationToken ct);

    Task<CompanyDetailDto?> GetCompanyAsync(int companyId, CancellationToken ct);

    Task<OrgLookupsDto> GetLookupsAsync(CancellationToken ct);

    Task<IReadOnlyList<CompanySummaryDto>> GetUserCompaniesAsync(int userId, CancellationToken ct);

    /// <summary>Rolul pe toata firma si nodurile firmei pe care utilizatorul are un rol (selectorul din antet).</summary>
    Task<(bool WholeCompany, IReadOnlyList<Me.ContextNodeDto> Nodes)> GetUserNodesAsync(int userId, int companyId, CancellationToken ct);

    Task<SavedEntity> SaveGroupAsync(SaveCompanyGroup command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveCompanyAsync(SaveCompany command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveBranchAsync(SaveBranch command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveLocationAsync(SaveLocation command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveShareholdingAsync(SaveCompanyShareholding command, int userId, CancellationToken ct);

    Task DeleteShareholdingAsync(DeleteCompanyShareholding command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveBankAccountAsync(SaveCompanyBankAccount command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveAddressAsync(SaveCompanyAddress command, int userId, CancellationToken ct);
    Task<SavedEntity> SaveContactAsync(SaveCompanyContact command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveAddressTypeAsync(SaveAddressType command, int userId, CancellationToken ct);

    Task<IReadOnlyList<NumberSeriesDto>> ListNumberSeriesAsync(int companyId, short? year, CancellationToken ct);

    Task<SavedEntity> SaveNumberSeriesAsync(NumberSeries.SaveNumberSeries command, int userId, CancellationToken ct);

    Task<SavedEntity> CloseNumberSeriesAsync(NumberSeries.CloseNumberSeries command, int userId, CancellationToken ct);
}

/// <summary>
/// Firma asupra careia se lucreaza trebuie sa fie firma contextului (antetul X-Company-Id; permisiunile sunt pe ea) sau
/// contextul instalarii (X-Company-Id: 0, doar rolurile la nivel de instalare). Grupurile si firmele noi cer instalarea.
/// </summary>
internal static class CompanyScope
{
    public static void Ensure(ICurrentContext context, int companyId)
    {
        if (context.CompanyId != 0 && context.CompanyId != companyId)
        {
            throw Forbidden("Operațiunea privește altă firmă decât firma curentă.");
        }
    }

    public static void EnsureInstallation(ICurrentContext context, string? message = null)
    {
        if (context.CompanyId != 0)
        {
            throw Forbidden(message ?? "Grupurile și firmele noi se administrează la nivelul instalării, de către administrator.");
        }
    }

    private static ErpException Forbidden(string message) => new(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, message);
}
