using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Intakes;

// Intrarea de mijloc fix (02.15 M2 3.4; ecranul m2-04): ciorna cu liniile (o linie = o fisa) si regimurile lor, validarea, stornarea, anularea.
// M2.2 acopera tranzactiile fara sursa (productie proprie, aport, donatie, leasing financiar); cele din surse vin cu M2.4–M2.6.

/// <summary>Un regim al liniei; lipsind, regimurile se iau din grupa (profilul si durata propusa).</summary>
public sealed record AssetIntakeBookInput(string BookCode, int DepreciationProfileId, short UsefulLifeMonths, int? LifeReasonId = null,
    short PriorDepreciationMonths = 0, decimal PriorAccumulatedDepreciation = 0m, decimal SalvageValue = 0m, decimal? UnitsTotal = null);

/// <summary>
/// O linie a intrarii, in lei, fara TVA. Pieces &gt; 1 desface linia la salvare in fise de cate o bucata, cu valoarea unitara si diferenta de rotunjire
/// pe ultima (M2 2 regula 1). ParentLineNumber: numarul (de la 1) liniei principale, pentru componente.
/// </summary>
public sealed record AssetIntakeLineInput(string Name, int AssetGroupId, int? ClassificationId, decimal IntakeValue, int Pieces = 1,
    decimal NonDeductibleVat = 0m, decimal AdditionalCost = 0m, int? ItemId = null, int? ItemVariantId = null, int? LocationId = null,
    int? ResponsibleEmployeeId = null, int? CostCenterId = null, int? DepartmentId = null, string? SerialNumber = null, short? ManufactureYear = null,
    DateOnly? WarrantyUntil = null, short? ParentLineNumber = null, int? SupplierPartnerId = null, string? Notes = null,
    IReadOnlyList<AssetIntakeBookInput>? Books = null, int? CustodyId = null);

/// <summary>Un regim al liniei. Opening*: valorile preluarii initiale (MFI-INI, M2.6): valoarea de intrare a regimului (null = a liniei), deprecierea, rezerva.</summary>
public sealed record AssetIntakeBookData(string BookCode, int DepreciationProfileId, short UsefulLifeMonths, int? LifeReasonId, short PriorDepreciationMonths,
    decimal PriorAccumulatedDepreciation, decimal SalvageValue, decimal? UnitsTotal, DateOnly? DepreciationStart, decimal? OpeningGrossValue = null,
    decimal OpeningImpairment = 0m, decimal OpeningRevaluationReserve = 0m);

public sealed record AssetIntakeLineData(long Id, short LineNumber, long AssetId, string? InventoryNumber, string Name, int? ItemId, int? ItemVariantId,
    int AssetGroupId, string AssetGroupCode, int? ClassificationId, string? ClassificationCode, decimal IntakeValue, decimal NonDeductibleVat,
    decimal AdditionalCost, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId, string? SerialNumber, short? ManufactureYear,
    DateOnly? WarrantyUntil, short? ParentLineNumber, int? SupplierPartnerId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
    string? Notes, byte AssetStatus, IReadOnlyList<AssetIntakeBookData> Books, DateOnly? OpeningIntakeDate = null, DateOnly? OpeningCommissioningDate = null,
    int? CustodyId = null);

/// <summary>Intrarea (m2-04). Status: 1 Ciorna · 2 Validata · 3 Stornata · 4 Anulata.</summary>
public sealed record AssetIntakeData(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string? Number, DateOnly DocumentDate,
    DateOnly AccountingDate, int AcquisitionModeId, string AcquisitionModeCode, int? PartnerId, string? PartnerName, string? SourceDocumentRef,
    string? CurrencyCode, decimal? ExchangeRate, bool CommissionImmediately, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate,
    string? ReversalReason, DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetIntakeLineData> Lines, byte[] RowVersion);

public sealed record AssetIntakeListItemDto(long Id, string? Number, DateOnly DocumentDate, string TransactionCode, string AcquisitionModeCode, int? PartnerId,
    string? PartnerName, byte Status, int LineCount, string TotalValue);

public sealed record SavedIntake(long Id, byte[] RowVersion);

/// <summary>Ciorna gata de scris: liniile desfacute pe bucati si regimurile completate.</summary>
public sealed record AssetIntakeRecord(long? Id, int CompanyId, int TransactionTypeId, DateOnly DocumentDate, DateOnly AccountingDate, int AcquisitionModeId,
    int? PartnerId, string? SourceDocumentRef, string? CurrencyCode, decimal? ExchangeRate, bool CommissionImmediately, bool IsLeased, string? Notes,
    IReadOnlyList<AssetIntakeLineRecord> Lines, byte[]? RowVersion);

public sealed record AssetIntakeLineRecord(short LineNumber, string Name, int? ItemId, int? ItemVariantId, int AssetGroupId, int? ClassificationId,
    decimal IntakeValue, decimal NonDeductibleVat, decimal AdditionalCost, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId,
    string? SerialNumber, short? ManufactureYear, DateOnly? WarrantyUntil, short? ParentLineNumber, int? SupplierPartnerId, string? SourceDocumentType,
    long? SourceDocumentId, long? SourceLineId, string? Notes, IReadOnlyList<AssetIntakeBookInput> Books, int? CustodyId = null);

/// <summary>O fisa dupa validare sau stornare: numarul, grupa, clasa, centrul de cost si valorile pe regim (pentru evenimente).</summary>
public sealed record PostedIntakeAsset(long AssetId, short LineNumber, string InventoryNumber, int AssetGroupId, int? ClassificationId, long? ParentAssetId,
    int? CostCenterId, IReadOnlyList<Contracts.AssetBookAmount> Books);

/// <summary>Commissionings: PIF-urile stornate sau anulate odata cu intrarea (la stornare), ale caror legaturi se dezactiveaza.</summary>
public sealed record PostedIntake(IReadOnlyList<PostedIntakeAsset> Assets, byte[] RowVersion, IReadOnlyList<long>? Commissionings = null);

/// <summary>
/// Portul intrarilor (fa.usp_AssetIntake_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65010 documente ulterioare, 65110 componente ulterioare,
/// 65115 starea nu permite operatia, 65116 date invalide, plus cele ale numerelor de inventar (65112–65114).
/// </summary>
public interface IAssetIntakeStore
{
    Task<IReadOnlyList<AssetIntakeListItemDto>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, CancellationToken ct);

    Task<AssetIntakeData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedIntake> SaveAsync(AssetIntakeRecord intake, int userId, CancellationToken ct);

    Task<PostedIntake> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyCollection<long> belowThresholdAssetIds,
        CancellationToken ct);

    Task<PostedIntake> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason, CancellationToken ct);

    Task<SavedIntake> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Intrările MFI-GRP ciornă sau validate de la partenerul dat, cu numărul FV-MF (M5.8, legarea facturii de grup).</summary>
    Task<IReadOnlyList<GroupIntakeRef>> ListGroupIntakesAsync(int companyId, int partnerId, CancellationToken ct);

    /// <summary>Originea liniilor unei intrari MFI-GRP (fa.usp_GroupTransfer_Origin; plan 5.1, E13).</summary>
    Task<IReadOnlyList<GroupTransferOriginDto>> GroupTransferOriginAsync(int companyId, long intakeId, CancellationToken ct);
}

/// <summary>O intrare MFI-GRP: SourceDocumentRef = numărul facturii FV-MF a firmei vânzătoare.</summary>
public sealed record GroupIntakeRef(long Id, string? Number, byte Status, string SourceDocumentRef);

/// <summary>Codurile de eroare ale intrarilor ridicate din handler-e (M2 7).</summary>
public static class IntakeErrorCodes
{
    public const string ClassificationRequired = "FA_CLASSIFICATION_REQUIRED";
    public const string PlacementRequired = "FA_PLACEMENT_REQUIRED";
    public const string SerialRequired = "FA_SERIAL_REQUIRED";
    public const string PriorDepreciationInvalid = "FA_PRIOR_DEPRECIATION_INVALID";
    public const string BelowThreshold = "FA_BELOW_THRESHOLD";
    public const string IntakeInvalid = "FA_INTAKE_INVALID";
    public const string TransactionNotSupported = "FA_INTAKE_TRANSACTION_NOT_SUPPORTED";
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetIntakes(byte? Status = null, DateOnly? DateFrom = null, DateOnly? DateTo = null) : IQuery<IReadOnlyList<AssetIntakeListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetIntake(long Id) : IQuery<AssetIntakeDto>;

/// <summary>Ciorna noua (Id null) sau modificata; liniile se inlocuiesc la fiecare salvare.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
[Audited("FixedAssets.AssetIntake.Save")]
public sealed record SaveAssetIntake(long? Id, int TransactionTypeId, DateOnly DocumentDate, DateOnly? AccountingDate, int? PartnerId,
    string? SourceDocumentRef, string? CurrencyCode, decimal? ExchangeRate, bool CommissionImmediately, string? Notes,
    IReadOnlyList<AssetIntakeLineInput> Lines, byte[]? RowVersion) : ICommand<SavedIntake>;

/// <summary>Valideaza intrarea: regulile, numerele de inventar, jurnalul, PIF-ul la intrare si nota (MijlocFixIntrat), in aceeasi tranzactie.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeValidate)]
[Audited("FixedAssets.AssetIntake.Validate")]
public sealed record ValidateAssetIntake(long Id, byte[] RowVersion) : ICommand<SavedIntake>;

/// <summary>Storneaza o intrare validata, cat fisele nu au amortizare sau alte documente (65010).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeReverse)]
[Audited("FixedAssets.AssetIntake.Reverse")]
public sealed record ReverseAssetIntake(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedIntake>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
[Audited("FixedAssets.AssetIntake.Cancel")]
public sealed record CancelAssetIntake(long Id, byte[] RowVersion) : ICommand<SavedIntake>;

internal sealed class SaveAssetIntakeValidator : AbstractValidator<SaveAssetIntake>
{
    public SaveAssetIntakeValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        RuleFor(x => x.Lines).NotEmpty().WithName("lines").WithMessage("Intrarea are cel puțin o linie.");
        RuleFor(x => x.Lines).Must(l => l is null || l.Sum(x => Math.Max(x.Pieces, 1)) <= 500).WithName("lines")
            .WithMessage("O intrare are cel mult 500 de fișe.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithMessage("Denumirea bunului este obligatorie (cel mult 200 de caractere).");
            l.RuleFor(x => x.AssetGroupId).GreaterThan(0).WithMessage("Alegeți grupa.");
            l.RuleFor(x => x.IntakeValue).GreaterThanOrEqualTo(0m).WithMessage("Valoarea de intrare nu poate fi negativă.");
            l.RuleFor(x => x.NonDeductibleVat).GreaterThanOrEqualTo(0m).WithMessage("TVA-ul nedeductibil nu poate fi negativ.");
            l.RuleFor(x => x.AdditionalCost).GreaterThanOrEqualTo(0m).WithMessage("Costul suplimentar nu poate fi negativ.");
            l.RuleFor(x => x.Pieces).InclusiveBetween(1, 500).WithMessage("Numărul de bucăți este între 1 și 500.");
            l.RuleFor(x => x.SerialNumber).Null().When(x => x.Pieces > 1).WithMessage("Seria se completează pe fiecare fișă: lăsați o bucată pe linie.");
            l.RuleFor(x => x.Pieces).Equal(1).When(x => x.ParentLineNumber is not null).WithMessage("O componentă are o singură bucată.");
            l.RuleFor(x => x.SerialNumber).MaximumLength(100).WithMessage("Seria are cel mult 100 de caractere.");
            l.RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("Observațiile au cel mult 1000 de caractere.");
            l.RuleForEach(x => x.Books).ChildRules(b =>
            {
                b.RuleFor(x => x.BookCode).Must(c => c is Contracts.AssetBooks.Book or Contracts.AssetBooks.Tax or Contracts.AssetBooks.Ifrs)
                    .WithMessage("Regimul nu este recunoscut.");
                b.RuleFor(x => x.UsefulLifeMonths).GreaterThan((short)0).WithMessage("Durata este pozitivă.");
                b.RuleFor(x => x.PriorDepreciationMonths).GreaterThanOrEqualTo((short)0).WithMessage("Lunile anterioare nu pot fi negative.");
                b.RuleFor(x => x.PriorAccumulatedDepreciation).GreaterThanOrEqualTo(0m).WithMessage("Amortizarea anterioară nu poate fi negativă.");
                b.RuleFor(x => x.SalvageValue).GreaterThanOrEqualTo(0m).WithMessage("Valoarea reziduală nu poate fi negativă.");
                b.RuleFor(x => x.SalvageValue).Equal(0m).When(x => x.BookCode == Contracts.AssetBooks.Tax)
                    .WithMessage("Regimul fiscal nu are valoare reziduală.");
            });
            l.RuleFor(x => x.Books).Must(b => b is null || b.Select(x => x.BookCode).Distinct(StringComparer.Ordinal).Count() == b.Count)
                .WithMessage("Un regim apare de două ori pe linie.");
        }).OverridePropertyName("lines");
        RuleFor(x => x).Must(x => x.Lines is null || x.Lines.All(l => l.ParentLineNumber is null || IsMainLine(x.Lines, l.ParentLineNumber.Value)))
            .WithName("lines").WithMessage("Componenta trebuie legată de o linie principală, de o singură bucată.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x.SourceDocumentRef).MaximumLength(100).WithName("sourceDocumentRef").WithMessage("Documentul sursă are cel mult 100 de caractere.");
        RuleFor(x => x.ExchangeRate).GreaterThan(0m).When(x => x.ExchangeRate is not null).WithName("exchangeRate").WithMessage("Cursul este pozitiv.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }

    private static bool IsMainLine(IReadOnlyList<AssetIntakeLineInput> lines, short number) =>
        number >= 1 && number <= lines.Count && lines[number - 1].ParentLineNumber is null && lines[number - 1].Pieces == 1;
}

internal sealed class ReverseAssetIntakeValidator : AbstractValidator<ReverseAssetIntake>
{
    public ReverseAssetIntakeValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}
