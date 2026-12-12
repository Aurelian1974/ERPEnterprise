using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Commissioning;

// Procesul-verbal de receptie si punere in functiune (02.15 M2 3.7; ecranul m2-06): generat din liniile intrarilor validate (PIF-MFI, grupul COMMISSION),
// ciorna cu comisia si constatarile, validarea (luna de inceput pe regimuri, MijlocFixPusInFunctiune), stornarea pana la prima amortizare, anularea ciornei.

/// <summary>Un membru al comisiei: angajat al firmei; unul singur e presedinte.</summary>
public sealed record CommissioningMemberInput(int EmployeeId, bool IsChairman, string? Role = null);

/// <summary>Constatarea comisiei pe o fisa: 1 Conform · 2 Cu observatii (observatiile obligatorii). CustodyId: gestiunea fisei (M4.1c), pusa pe locul
/// fisei la validare, daca locul nu are inca gestiune.</summary>
public sealed record CommissioningFindingInput(long AssetId, byte Finding, string? Observations = null, int? CustodyId = null);

public sealed record AssetCommissioningLineDto(long Id, short LineNumber, long AssetId, string? InventoryNumber, string AssetName, byte AssetStatus,
    string SourceDocumentType, long SourceDocumentId, long SourceLineId, string? IntakeNumber, byte Finding, string? Observations,
    IReadOnlyList<AssetBookStart> Books, int? CustodyId = null);

public sealed record AssetCommissioningMemberDto(int EmployeeId, string EmployeeName, bool IsChairman, string? Role);

/// <summary>PIF-ul (m2-06). Status: 1 Ciorna · 2 Validat · 3 Stornat · 4 Anulat.</summary>
public sealed record AssetCommissioningDto(long Id, int TransactionTypeId, string TransactionCode, string? Number, DateOnly CommissioningDate, bool IsAutomatic,
    byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy,
    IReadOnlyList<AssetCommissioningLineDto> Lines, IReadOnlyList<AssetCommissioningMemberDto> Members, byte[] RowVersion);

public sealed record AssetCommissioningListItemDto(long Id, string? Number, DateOnly CommissioningDate, string TransactionCode, byte Status, bool IsAutomatic,
    int AssetCount, string? ChairmanName);

public sealed record SavedCommissioning(long Id, byte[] RowVersion);

/// <summary>Ciorna gata de scris: liniile (linia intrarii si constatarea) si comisia.</summary>
public sealed record CommissioningRecord(long? Id, int CompanyId, int TransactionTypeId, DateOnly CommissioningDate, bool IsAutomatic, string? Notes,
    IReadOnlyList<CommissioningLineRecord> Lines, IReadOnlyList<CommissioningMemberInput> Members, byte[]? RowVersion);

public sealed record CommissioningLineRecord(short LineNumber, string SourceDocumentType, long SourceDocumentId, long SourceLineId, byte Finding,
    string? Observations, int? CustodyId = null);

/// <summary>Rezultatul salvarii: Id-ul liniilor dupa numarul lor, pentru legaturi.</summary>
public sealed record WrittenCommissioning(long Id, byte[] RowVersion, IReadOnlyDictionary<short, long> LineIds);

public sealed record PostedCommissioning(IReadOnlyList<CommissionedAssetLine> Assets, byte[] RowVersion);

/// <summary>
/// Portul PIF-urilor (fa.usp_AssetCommissioning_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65108 stornare dupa prima amortizare,
/// 65117 fisa nu poate fi pusa in functiune sau date invalide, 65118 starea nu permite operatia.
/// </summary>
public interface IAssetCommissioningStore
{
    Task<IReadOnlyList<AssetCommissioningListItemDto>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, CancellationToken ct);

    Task<AssetCommissioningDto?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<WrittenCommissioning> SaveAsync(CommissioningRecord record, int userId, CancellationToken ct);

    Task<PostedCommissioning> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct);

    Task<PostedCommissioning> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason, CancellationToken ct);

    Task<SavedCommissioning> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Tranzactia livrata PIF-MFI (de sistem), folosita de PIF-ul generat la validarea intrarii.</summary>
    Task<int> AutomaticTransactionIdAsync(CancellationToken ct);
}

/// <summary>Codurile de eroare ale PIF-ului (M2 7; precizare M2.3).</summary>
public static class CommissioningErrorCodes
{
    public const string Invalid = "FA_COMMISSIONING_INVALID";
    public const string Status = "FA_COMMISSIONING_STATUS";
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetCommissionings(byte? Status = null, DateOnly? DateFrom = null, DateOnly? DateTo = null)
    : IQuery<IReadOnlyList<AssetCommissioningListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetCommissioning(long Id) : IQuery<AssetCommissioningDto>;

/// <summary>
/// PIF nou din liniile intrarilor validate (asistentul de generare: tranzactia PIF-MFI, cate o bucata pe linie). Ciorna cu comisia si, optional,
/// constatarile; validarea e separata.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CommissioningManage)]
[Audited("FixedAssets.AssetCommissioning.Generate")]
public sealed record GenerateAssetCommissioning(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, DateOnly CommissioningDate, string? Notes,
    IReadOnlyList<CommissioningMemberInput> Members, IReadOnlyList<CommissioningFindingInput>? Findings = null)
    : GenerateFromSourcesCommand<SavedCommissioning>(TransactionTypeId, Picks);

/// <summary>Modifica ciorna: data, observatiile, comisia si constatarile; fisele raman cele generate.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CommissioningManage)]
[Audited("FixedAssets.AssetCommissioning.Save")]
public sealed record SaveAssetCommissioning(long Id, DateOnly CommissioningDate, string? Notes, IReadOnlyList<CommissioningMemberInput> Members,
    IReadOnlyList<CommissioningFindingInput> Findings, byte[] RowVersion) : ICommand<SavedCommissioning>;

/// <summary>Valideaza PIF-ul: comisia cu presedinte, data PIF pe fise, luna de inceput pe regimuri, MijlocFixPusInFunctiune.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CommissioningManage)]
[Audited("FixedAssets.AssetCommissioning.Validate")]
public sealed record ValidateAssetCommissioning(long Id, byte[] RowVersion) : ICommand<SavedCommissioning>;

/// <summary>Storneaza PIF-ul validat, numai inainte de prima amortizare (65108).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CommissioningManage)]
[Audited("FixedAssets.AssetCommissioning.Reverse")]
public sealed record ReverseAssetCommissioning(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedCommissioning>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CommissioningManage)]
[Audited("FixedAssets.AssetCommissioning.Cancel")]
public sealed record CancelAssetCommissioning(long Id, byte[] RowVersion) : ICommand<SavedCommissioning>;

internal static class CommissioningRules
{
    public static void Members<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, IEnumerable<CommissioningMemberInput>>> members)
    {
        validator.RuleFor(members).NotNull().WithName("members").WithMessage("Lipsește comisia.");
        validator.RuleForEach(members).ChildRules(m =>
        {
            m.RuleFor(x => x.EmployeeId).GreaterThan(0).WithMessage("Alegeți angajatul.");
            m.RuleFor(x => x.Role).MaximumLength(100).WithMessage("Calitatea în comisie are cel mult 100 de caractere.");
        }).OverridePropertyName("members");
        validator.RuleFor(members).Must(m => m is null || m.Select(x => x.EmployeeId).Distinct().Count() == m.Count()).WithName("members")
            .WithMessage("Un angajat apare de două ori în comisie.");
        validator.RuleFor(members).Must(m => m is null || m.Count(x => x.IsChairman) <= 1).WithName("members")
            .WithMessage("Comisia are un singur președinte.");
    }

    public static void Findings<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, IEnumerable<CommissioningFindingInput>?>> findings)
    {
        validator.RuleForEach(findings).ChildRules(f =>
        {
            f.RuleFor(x => x.Finding).Must(v => v is 1 or 2).WithMessage("Constatarea este 1 (conform) sau 2 (cu observații).");
            f.RuleFor(x => x.Observations).NotEmpty().When(x => x.Finding == 2).WithMessage("Completați observațiile comisiei.");
            f.RuleFor(x => x.Observations).MaximumLength(500).WithMessage("Observațiile au cel mult 500 de caractere.");
        }).OverridePropertyName("findings");
    }
}

internal sealed class GenerateAssetCommissioningValidator : AbstractValidator<GenerateAssetCommissioning>
{
    public GenerateAssetCommissioningValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        RuleFor(x => x.Picks).NotEmpty().WithName("picks").WithMessage("Alegeți cel puțin o fișă din intrări.");
        RuleFor(x => x.Picks).Must(p => p is null || p.Count <= 500).WithName("picks").WithMessage("Un PIF are cel mult 500 de fișe.");
        RuleForEach(x => x.Picks).ChildRules(p =>
        {
            p.RuleFor(x => x.SourceDocumentType)
                .Must(t => t is FixedAssetDocumentTypes.AssetIntake or FixedAssetDocumentTypes.AssetRestructure)
                .WithMessage("PIF-ul preia numai fișe din intrări sau fișe compuse înainte de punerea în funcțiune.");
            p.RuleFor(x => x.SourceLineId).NotNull().WithMessage("Alegeți linia (fișa) intrării.");
            p.RuleFor(x => x.Qty).Equal(1m).WithMessage("Fiecare fișă se pune în funcțiune o singură dată (cantitatea 1).");
        }).OverridePropertyName("picks");
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        CommissioningRules.Members(this, x => x.Members);
        CommissioningRules.Findings(this, x => x.Findings);
    }
}

internal sealed class SaveAssetCommissioningValidator : AbstractValidator<SaveAssetCommissioning>
{
    public SaveAssetCommissioningValidator()
    {
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        CommissioningRules.Members(this, x => x.Members);
        CommissioningRules.Findings(this, x => x.Findings);
    }
}

internal sealed class ReverseAssetCommissioningValidator : AbstractValidator<ReverseAssetCommissioning>
{
    public ReverseAssetCommissioningValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}
