using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Accounts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Inventory.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Disposals;

// Iesirile (02.15 M5; pasul M5.1): documentul IMF cu fisele (componentele active adaugate automat), comisia si aprobarea Sefului administrativ la
// casare; validarea scrie cota lunii iesirii, valorile la iesire pe regim si randul DISPOSAL, trece fisele in starea 8 si publica MijlocFixIesit cu
// nota (numai BOOK). Stornarea numai in luna deschisa si fara amortizare validata dupa iesire (65690); vanzarea doar prin stornarea facturii (M5.3).
// Materialele recuperate la casare (pasul M5.2) intra in stoc la validare prin IRecoveredMaterialIntakePort (NIR-REC, „3xx = 7588”) si se storneaza odata cu
// casarea, numai daca sunt inca in gestiune.

/// <summary>O fisa a iesirii: componenta are linia parintelui; venitul (pretul facturii, valoarea de aport) cand exista; starea bunului constatata de comisie.</summary>
public sealed record AssetDisposalLineData(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    int AssetGroupId, string AssetGroupCode, long? ParentLineId, string? ParentInventoryNumber, long? SourceLineId, decimal? IncomeAmount,
    byte? PriorAssetStatus, bool IsPosted, string? ConditionNote = null, decimal? ContractValue = null);

/// <summary>Valorile la iesire ale unei linii pe un regim: la ciorna estimate la data documentului, dupa validare cele fixate.</summary>
public sealed record AssetDisposalBookData(long LineId, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation, decimal ExitDepreciation,
    short ExitMonths, decimal Impairment, decimal RevaluationReserve, decimal NetValue);

public sealed record AssetDisposalMemberDto(int EmployeeId, string EmployeeName, bool IsChairman, string? Role);

/// <summary>Un material recuperat la casare: varianta, cantitatea in UM de baza, pretul de valorificare si valoarea.</summary>
public sealed record AssetDisposalRecoveryData(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, string UomCode,
    decimal Qty, decimal UnitPrice, decimal Amount);

/// <summary>Materialul recuperat din ciorna: valoarea o calculeaza serverul (cantitatea × pretul, rotunjita la valoare).</summary>
public sealed record AssetDisposalRecoveryInput(int ItemVariantId, decimal Qty, decimal UnitPrice);

/// <summary>Materialul recuperat salvat: cu valoarea calculata.</summary>
public sealed record AssetDisposalRecoveryRecord(int ItemVariantId, decimal Qty, decimal UnitPrice, decimal Amount);

/// <summary>O varianta stocabila pentru materialele recuperate.</summary>
public sealed record RecoveryVariantDto(int Id, string Code, string Name, string UomCode);

/// <summary>Gestiunile in care pot intra materialele recuperate (cele active ale firmei vazute de utilizator, fara tranzit si custodie).</summary>
public sealed record RecoveryWarehouseDto(int Id, string Code, string Name);

/// <summary>Iesirea (m5-03). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat. Books e gol fara dreptul de valori.</summary>
public sealed record AssetDisposalData(long Id, int TransactionTypeId, string TransactionCode, string TransactionName, string DisposalKind, string? Number,
    DateOnly DocumentDate, int? ReasonId, string? ReasonName, int? PartnerId, string? PartnerName, string? SourceDocumentType, long? SourceDocumentId,
    DateTime? ApprovedAt, string? ApprovedByName, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason,
    DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetDisposalLineData> Lines, IReadOnlyList<AssetDisposalBookData> Books,
    IReadOnlyList<AssetDisposalMemberDto> Members, int? RecoveryWarehouseId, int? RecoveryStockDocumentId, string? RecoveryStockNumber,
    IReadOnlyList<AssetDisposalRecoveryData> Recoveries, byte[] RowVersion)
{
    /// <summary>Contractul de donatie sau sponsorizare ori actul aportului (M5.5).</summary>
    public string? ContractRef { get; init; }

    public bool IsSponsorship { get; init; }

    /// <summary>Contul titlurilor primite la aport (261, 262, 263, 265 sau analitic).</summary>
    public string? InvestmentAccountCode { get; init; }

    /// <summary>Motivul trecerii in OB (M5 3.7, raspunsul 2): 1 eroare curenta, 2 eroare din exercitii anterioare (1174), 3 nu mai e mijloc fix.</summary>
    public byte? ToInUseCause { get; init; }

    /// <summary>Tratamentul fiselor lipsa (M5.6): imputata, neimputabila sau acoperita de asigurare.</summary>
    public IReadOnlyList<AssetDisposalChargeData> Charges { get; init; } = [];

    /// <summary>Articolul obiect de inventar ales pentru fiecare fisa principala a trecerii in OB (M5 3.7; pasul M6.4).</summary>
    public IReadOnlyList<AssetDisposalInUseItemDto> InUseItems { get; init; } = [];

    /// <summary>Darea OBF-MF creata la validarea trecerii in OB (pasul M6.4).</summary>
    public long? InUseIssueId { get; init; }

    public string? InUseIssueNumber { get; init; }

    /// <summary>Valoarea neta BOOK a documentului (fisele si componentele), adunata pe server pentru nota ecranului (M5.7).</summary>
    public decimal BookNetValue => Books.Where(b => b.BookCode == AssetBooks.Book).Sum(b => b.NetValue);
}

/// <summary>Tratamentul lipsei unei fise (M5 3.4, pasul M5.6).</summary>
public static class ShortageTreatments
{
    public const byte Imputed = 1;
    public const byte NonImputable = 2;
    public const byte Insured = 3;
}

/// <summary>Tratamentul unei fise lipsa, cu persoana (angajatul sau tertul), suma fara TVA, scadenta si actul de imputare la lipsa imputata.</summary>
/// <summary>IsCalamity: lipsa neimputabila din calamitate sau forta majora (raspunsul 7), cu valoarea fiscala ramasa deductibila.</summary>
public sealed record AssetDisposalChargeInput(long AssetId, byte Treatment, int? EmployeeId = null, int? PartnerId = null, decimal? Amount = null,
    DateOnly? DueDate = null, string? DecisionRef = null, bool IsCalamity = false);

public sealed record AssetDisposalChargeData(long AssetId, byte Treatment, int? EmployeeId, string? EmployeeName, int? PartnerId, string? PartnerName,
    decimal? Amount, DateOnly? DueDate, string? DecisionRef, bool IsCalamity = false);

public sealed record AssetDisposalListItemDto(long Id, string? Number, DateOnly DocumentDate, string TransactionCode, string DisposalKind, byte Status,
    string? ReasonName, string? PartnerName, DateTime? ApprovedAt, int AssetCount, string? GrossValue, string? NetValue);

public sealed record SavedAssetDisposal(long Id, byte[] RowVersion);

public sealed record AssetDisposalLineInput(long AssetId, decimal? IncomeAmount = null, long? SourceLineId = null, string? ConditionNote = null,
    decimal? ContractValue = null);

public sealed record DisposalMemberInput(int EmployeeId, bool IsChairman, string? Role);

/// <summary>Articolul obiect de inventar (ItemType 9) in care trece fisa la IMF-OB (M5 3.7; pasul M6.4).</summary>
public sealed record DisposalInUseItemInput(long AssetId, int ItemId);

public sealed record AssetDisposalInUseItemDto(long AssetId, int ItemId, string ItemCode, string ItemName);

/// <summary>O fisa principala a trecerii in OB cu articolul ales si amplasarea ei la data iesirii (fa.usp_AssetDisposal_InUseSources).</summary>
public sealed record DisposalInUseSource(long LineId, short LineNumber, long AssetId, string InventoryNumber, string AssetName, int? ItemId,
    int? EmployeeId, int? LocationId, int? CostCenterId);

/// <summary>Fisele trecerii in OB, tranzactia OBF-MF activa si darea deja legata.</summary>
public sealed record DisposalInUseContext(IReadOnlyList<DisposalInUseSource> Lines, int? TransactionTypeId, long? InUseIssueId);

public sealed record AssetDisposalRecord(long? Id, int CompanyId, int TransactionTypeId, string DisposalKind, DateOnly DocumentDate, int? ReasonId,
    int? PartnerId, string? SourceDocumentType, long? SourceDocumentId, string? Notes, IReadOnlyList<AssetDisposalLineInput> Lines,
    IReadOnlyList<DisposalMemberInput> Members, byte[]? RowVersion)
{
    public int? RecoveryWarehouseId { get; init; }

    public IReadOnlyList<AssetDisposalRecoveryRecord> Recoveries { get; init; } = [];

    public string? ContractRef { get; init; }

    public bool IsSponsorship { get; init; }

    public string? InvestmentAccountCode { get; init; }

    public byte? ToInUseCause { get; init; }

    public IReadOnlyList<AssetDisposalChargeInput> Charges { get; init; } = [];
}

/// <summary>Valorile unei linii pe un regim dupa validare sau stornare (fa.usp_AssetDisposal_Effects).</summary>
public sealed record DisposalEffect(long LineId, long AssetId, string InventoryNumber, int? AssetGroupId, int? CostCenterId, long? ParentLineId,
    decimal? IncomeAmount, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation, decimal ExitDepreciation, short ExitMonths,
    decimal Impairment, decimal RevaluationReserve, decimal NetValue, decimal GrantRelease = 0m, string? GrantOperation = null);

/// <summary>IsLate: stornarea facturii a refacut fisa in luna stornarii (luna iesirii inchisa, M5 4.5); cota lunii iesirii ramane.</summary>
public sealed record PostedAssetDisposal(IReadOnlyList<DisposalEffect> Effects, byte[] RowVersion, bool IsLate = false);

/// <summary>
/// Portul iesirilor (fa.usp_AssetDisposal_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65110 componente lipsa, 65405 starea documentului,
/// 65406 date invalide, 65601 fisa nu poate iesi, 65602 iesire inaintea ultimei operatii, 65604 fisa pe alta iesire, 65610 vanzarea numai din factura,
/// 65620 comisia si aprobarea, 65690 stornarea blocata.
/// </summary>
public interface IAssetDisposalStore
{
    Task<IReadOnlyList<AssetDisposalListItemDto>> ListAsync(int companyId, byte? status, string? kind, CancellationToken ct);

    Task<AssetDisposalData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedAssetDisposal> SaveAsync(AssetDisposalRecord record, int userId, CancellationToken ct);

    Task<SavedAssetDisposal> ApproveAsync(int companyId, int userId, long id, byte[] rowVersion, bool approve, CancellationToken ct);

    Task<PostedAssetDisposal> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct);

    /// <summary>late: stornarea facturii cu luna iesirii inchisa reface fisa in luna stornarii (M5 4.5); procedura o alege si singura cand amortizarea
    /// s-a validat dupa iesire.</summary>
    Task<PostedAssetDisposal> ReverseAsync(int companyId, int userId, long id, byte[]? rowVersion, DateOnly reversalDate, string reason, bool fromInvoice,
        CancellationToken ct, bool late = false);

    Task<SavedAssetDisposal> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Legatura spre intrarea NIR-REC creata la validare (fa.usp_AssetDisposal_SetRecovery); intoarce RowVersion.</summary>
    Task<byte[]> SetRecoveryAsync(int companyId, long id, int? stockDocumentId, string? stockNumber, CancellationToken ct);

    Task<IReadOnlyList<RecoveryVariantDto>> SearchRecoveryVariantsAsync(string? search, CancellationToken ct);

    /// <summary>Articolele obiectelor de inventar ale ciornei IMF-OB (fa.usp_AssetDisposal_SetInUseItems, pasul M6.4).</summary>
    Task SetInUseItemsAsync(int companyId, long id, IReadOnlyList<DisposalInUseItemInput> items, CancellationToken ct);

    Task<DisposalInUseContext> InUseContextAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Legatura spre darea OBF-MF (fa.usp_AssetDisposal_SetInUseIssue); intoarce RowVersion.</summary>
    Task<byte[]> SetInUseIssueAsync(int companyId, long id, long inUseIssueId, CancellationToken ct);

    /// <summary>Fisele vandabile pe factura FV-MF (fa.usp_AssetSale_Search, pasul M5.3).</summary>
    Task<IReadOnlyList<SaleableAssetDto>> SearchSaleableAsync(int companyId, string? search, long? salesInvoiceId, DateOnly date, CancellationToken ct);

    /// <summary>Fisele firmei dupa Id (fa.usp_AssetSale_Get).</summary>
    Task<IReadOnlyList<SaleableAssetDto>> GetSaleableAsync(int companyId, IReadOnlyList<long> assetIds, DateOnly date, CancellationToken ct);

    /// <summary>Rezervarile facturii (fa.usp_AssetSale_Reserve): 65015, 65601, 65603, 65604.</summary>
    Task<IReadOnlyList<SaleableAssetDto>> ReserveForSaleAsync(int companyId, int userId, long salesInvoiceId, DateOnly date, IReadOnlyList<long> assetIds,
        CancellationToken ct);

    /// <summary>Valorile estimate ale fisei (cu componentele) pe regim la data facturii (fa.usp_AssetSale_Preview); 65015.</summary>
    Task<IReadOnlyList<AssetSalePreviewBook>> PreviewSaleAsync(int companyId, long assetId, DateOnly date, CancellationToken ct);

    /// <summary>Tranzactia IMF-VZ (Disposal.Sale) activa a firmei; null daca lipseste.</summary>
    /// <summary>Tranzactia iesirii facturii FV-MF: IMF-GRP catre o firma a grupului, altfel IMF-VZ (65650 partenerul e chiar firma); null daca lipseste.</summary>
    Task<AssetSaleTransaction?> SaleTransactionAsync(int companyId, int partnerId, CancellationToken ct);

    /// <summary>Datele ciornei MFI-GRP din iesirea IMF-GRP validata (fa.usp_GroupTransfer_Source; 65651 firma primitoare nepregatita).</summary>
    /// <summary>Ciorna sau intrarea MFI-GRP (neanulata) creata de iesire, din orice firma primitoare; null daca nu exista.</summary>
    Task<GroupTransferIntake?> GroupTransferIntakeAsync(int companyId, long disposalId, CancellationToken ct);

    Task<GroupTransferSource> GroupTransferSourceAsync(int companyId, long disposalId, int targetCompanyId, CancellationToken ct);

    /// <summary>Lunile ramase la vanzator pe liniile si regimurile ciornei MFI-GRP a firmei curente (fa.usp_GroupTransfer_Lives).</summary>
    Task<IReadOnlyList<GroupTransferRemaining>> GroupTransferRemainingAsync(int companyId, long intakeId, CancellationToken ct);

    /// <summary>Iesirea validata a unui document sursa (factura); null daca nu exista.</summary>
    Task<long?> FindBySourceAsync(int companyId, string sourceDocumentType, long sourceDocumentId, CancellationToken ct);

    /// <summary>Numarul NIR-REC al intrarii din recuperari validate de gestionar, pe casare sau pe scoaterea din folosinta (fa.usp_Recovery_Confirm; D2).</summary>
    Task ConfirmRecoveryAsync(int companyId, int stockDocumentId, string stockNumber, CancellationToken ct);

    /// <summary>Ajustarea venitului vanzarii validate a facturii din nota de credit valorica (fa.usp_AssetDisposal_AdjustIncome; 65660; decizia D4).</summary>
    Task AdjustIncomeAsync(int companyId, int userId, string sourceDocumentType, long salesInvoiceId, long creditNoteId, DateOnly date,
        IReadOnlyList<AssetSaleIncomeAdjustmentLine> lines, CancellationToken ct);
}

public sealed record GroupTransferIntake(long Id, int CompanyId, byte Status, string? Number, byte[] RowVersion);

public sealed record AssetSaleTransaction(int Id, string DisposalKind, int? GroupCompanyId);

public sealed record GroupTransferSource(int TransactionTypeId, int? SellerPartnerId, string? Number, DateOnly DocumentDate,
    IReadOnlyList<GroupTransferLine> Lines, IReadOnlyList<GroupTransferBook> Books);

public sealed record GroupTransferLine(long DisposalLineId, long AssetId, string InventoryNumber, string Name, int? ItemId, int? ItemVariantId, int? ClassificationId,
    string GroupCode, int TargetGroupId, decimal IncomeAmount, string? SerialNumber, short? ManufactureYear, DateOnly? WarrantyUntil);

public sealed record GroupTransferRemaining(short LineNumber, string BookCode, int DepreciationProfileId, short RemainingMonths);

public sealed record GroupTransferBook(long DisposalLineId, string BookCode, int DepreciationProfileId, short UsefulLifeMonths, short RemainingMonths);

/// <summary>Valorile estimate ale unei fise vandute, pe un regim.</summary>
public sealed record AssetSalePreviewBook(long AssetId, string InventoryNumber, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation,
    decimal ExitDepreciation, decimal Impairment, decimal RevaluationReserve, decimal NetValue, byte? PropertyVatClass = null, bool PropertyVatOption = false);

/// <summary>Felurile iesirii (M5 3.1) dupa comportamentul tranzactiei.</summary>
public static class DisposalKinds
{
    public const string Sale = "SALE";
    public const string Scrap = "SCRAP";
    public const string Shortage = "SHORTAGE";
    public const string Donation = "DONATION";
    public const string Contribution = "CONTRIBUTION";
    public const string Group = "GROUP";
    public const string ToInventoryObject = "TO_OB";

    public static string? FromBehavior(string behavior) => behavior switch
    {
        "Disposal.Sale" => Sale,
        "Disposal.Scrap" => Scrap,
        "Disposal.CountShortage" => Shortage,
        "Disposal.Donation" => Donation,
        "Disposal.Contribution" => Contribution,
        "Disposal.IntraGroup" => Group,
        "Disposal.ToInventoryObject" => ToInventoryObject,
        _ => null,
    };

    /// <summary>Felurile create manual: casarea (M5.1), donatia si aportul (M5.5), lipsa (M5.6), trecerea in OB (M6.4).</summary>
    public static bool IsManual(string kind) => kind is Scrap or Donation or Contribution or Shortage or ToInventoryObject;

    /// <summary>Vanzarea si transferul in grup pornesc numai din factura FV-MF (65610).</summary>
    public static bool FromInvoiceOnly(string kind) => kind is Sale or Group;
}

/// <summary>Motivul trecerii in obiecte de inventar (M5 3.7; raspunsul 2 al expertului contabil), obligatoriu numai la IMF-OB.</summary>
public static class ToInUseCauses
{
    /// <summary>Corectia unei erori de incadrare din exercitiul curent: „603 = 303”.</summary>
    public const byte CurrentError = 1;

    /// <summary>Corectia unei erori din exercitiile anterioare: „1174 = 303” (OMFP 1802, rezultatul reportat din corectarea erorilor).</summary>
    public const byte PriorYearsError = 2;

    /// <summary>Bunul nu mai indeplineste conditiile de mijloc fix: „603 = 303”.</summary>
    public const byte NoLongerFixedAsset = 3;
}

public static class DisposalErrorCodes
{
    public const string CannotExit = "FA_ASSET_CANNOT_EXIT";
    public const string ExitBeforeLastOperation = "FA_EXIT_BEFORE_LAST_OPERATION";
    public const string AssetOnOtherDisposal = "FA_ASSET_ON_OTHER_DISPOSAL";
    public const string SaleOnlyFromSales = "FA_SALE_ONLY_FROM_SALES";
    public const string CommitteeRequired = "FA_COMMITTEE_REQUIRED";
    public const string ReverseBlocked = "FA_EXIT_REVERSE_BLOCKED";
    public const string RecoveryNeedsStock = "FA_RECOVERY_NEEDS_STOCK";
    public const string DetailsRequired = "FA_DISPOSAL_DETAILS_REQUIRED";
    public const string ToInventoryObjectNotAllowed = "FA_TO_OB_NOT_ALLOWED";
}

/// <summary>
/// Nota iesirii (M5 3.2; C2, modelul MijlocFixIesit): pe fiecare linie, din valorile BOOK, componenta AssetDisposal cu grupa, fisa si operatia:
/// cota lunii iesirii „6811 = 28xx” (cu centrul de cost), amortizarea „28xx = 21x”, deprecierea „29xx = 21x”, valoarea neta „6583 = 21x” (cu centrul
/// de cost), rezerva „105 = 1175”. La stornare sumele au semn opus.
/// </summary>
public static class DisposalAccounting
{
    public const string Component = "AssetDisposal";
    public const string ExitDepreciation = "EXIT_DEPRECIATION";
    public const string Depreciation = "DISPOSAL_DEPRECIATION";
    public const string Impairment = "DISPOSAL_IMPAIRMENT";
    public const string Net = "DISPOSAL_NET";
    public const string Reserve = "DISPOSAL_RESERVE";

    /// <summary>Donatia (M5.5): valoarea neta „6582 = 21x” (cheia DonationExpense, cu centrul de cost) in locul lui 6583.</summary>
    public const string DonationNet = "DONATION_NET";

    /// <summary>
    /// Trecerea in OB (M5 3.7, raspunsul 2): bunul nu iese din entitate, deci fara 6583. Valoarea neta „303 = 21x” (cheia InventoryObjectStock), apoi
    /// darea in folosinta in aceeasi zi „603 = 303” (cheia InventoryObjectExpense, cu centrul de cost) sau, la eroarea din exercitiile anterioare,
    /// „1174 = 303” (cheia PriorYearsErrorCorrection). Rezerva ramasa trece pe 1175 ca la orice iesire.
    /// </summary>
    public const string ToInUseNet = "TO_OB_NET";
    public const string ToInUseExpense = "TO_OB_EXPENSE";
    public const string ToInUsePriorYears = "TO_OB_PRIOR_YEARS";

    /// <summary>
    /// Trecerea in OB fara evidenta de folosinta (InUseTracking = 0; plan 5.3, punctul 10): fara pozitii, se pastreaza inregistrarea valorica „8035” debit
    /// (cheia InventoryObjectInUse, partida simpla) cu valoarea bruta, ca darea in folosinta din evidenta; scoaterea din 8035 o face contabilul.
    /// </summary>
    public const string ToInUseOffBalance = "TO_OB_OFF_BALANCE";

    /// <summary>
    /// Aportul (M5.5; OMFP 1802 pct. 264 si 438, functiunea conturilor 261-265): valoarea neta „26x = 21x”, apoi diferenta fata de valoarea de aport
    /// „26x = 768” (CONTRIBUTION_GAIN) sau „668 = 26x” (CONTRIBUTION_LOSS). Partea 26x este componenta AssetContribution, cu contul titlurilor ca
    /// override; partea 21x, 768 si 668 ramane pe AssetDisposal.
    /// </summary>
    public const string ContributionNet = "CONTRIBUTION_NET";
    public const string ContributionGain = "CONTRIBUTION_GAIN";
    public const string ContributionLoss = "CONTRIBUTION_LOSS";
    public const string ContributionComponent = "AssetContribution";

    /// <summary>
    /// Reluarea la venituri a soldului donatiei sau al plusului la inventar (M7.8): „4753/4754 = 7584”, componenta GrantRelease cu operatia intrarii
    /// (DONATION sau COUNT_SURPLUS), ca la amortizarea lunara.
    /// </summary>
    public const string GrantComponent = "GrantRelease";

    /// <summary>Lipsa imputata (M5.6): „4282 = 7581” pentru angajat, „461 = 7581” pentru tert (cu partenerul), fara TVA.</summary>
    public const string ChargeComponent = "AssetCharge";
    public const string ChargeEmployee = "CHARGE_EMPLOYEE";
    public const string ChargeThirdParty = "CHARGE_THIRD_PARTY";

    public static IReadOnlyList<AccountingComponent> Components(IEnumerable<DisposalEffect> effects, bool reversal, string? kind = null,
        string? investmentAccount = null, IReadOnlyList<AssetDisposalChargeData>? charges = null, byte? toInUseCause = null, bool offBalanceInUse = false)
    {
        var sign = reversal ? -1m : 1m;
        var book = effects.Where(e => e.BookCode == AssetBooks.Book).ToList();
        var components = new List<AccountingComponent>();
        var net = kind switch
        {
            DisposalKinds.Donation => DonationNet,
            DisposalKinds.Contribution => ContributionNet,
            DisposalKinds.ToInventoryObject => ToInUseNet,
            _ => Net,
        };
        foreach (var e in book)
        {
            Add(e, Component, ExitDepreciation, e.ExitDepreciation, e.CostCenterId);
            Add(e, Component, Depreciation, e.AccumulatedDepreciation, null);
            Add(e, Component, Impairment, e.Impairment, null);
            Add(e, Component, net, e.NetValue, e.CostCenterId);
            Add(e, Component, Reserve, e.RevaluationReserve, null);
            if (e.GrantOperation is { } grant)
            {
                Add(e, GrantComponent, grant, e.GrantRelease, e.CostCenterId);
            }

            if (kind == DisposalKinds.ToInventoryObject)
            {
                if (toInUseCause == ToInUseCauses.PriorYearsError)
                {
                    Add(e, Component, ToInUsePriorYears, e.NetValue, null);
                }
                else
                {
                    Add(e, Component, ToInUseExpense, e.NetValue, e.CostCenterId);
                }

                if (offBalanceInUse)
                {
                    Add(e, Component, ToInUseOffBalance, e.GrossValue, null);
                }
            }

            if (kind != DisposalKinds.Contribution)
            {
                continue;
            }

            Add(e, ContributionComponent, ContributionNet, e.NetValue, null);
            if (e.ParentLineId is null && e.IncomeAmount is { } value)
            {
                // Valoarea de aport acopera fisa si componentele ei (liniile copil): diferenta fata de valoarea lor neta totala.
                var difference = value - e.NetValue - book.Where(c => c.ParentLineId == e.LineId).Sum(c => c.NetValue);
                var operation = difference > 0m ? ContributionGain : ContributionLoss;
                Add(e, ContributionComponent, operation, Math.Abs(difference), null);
                Add(e, Component, operation, Math.Abs(difference), e.CostCenterId);
            }
        }

        foreach (var c in (charges ?? []).Where(c => c.Treatment == ShortageTreatments.Imputed && c.Amount is > 0m))
        {
            var e = book.FirstOrDefault(x => x.AssetId == c.AssetId);
            if (e is null)
            {
                continue;
            }

            components.Add(new AccountingComponent(ChargeComponent, sign * c.Amount!.Value, sign * c.Amount!.Value)
            {
                AssetGroupId = e.AssetGroupId, AssetId = e.AssetId, InventoryNumber = e.InventoryNumber,
                OperationTypeCode = c.EmployeeId is null ? ChargeThirdParty : ChargeEmployee, CostCenterId = e.CostCenterId, PartnerId = c.PartnerId,
                EmployeeId = c.EmployeeId,
                SourceLineRef = e.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        }

        return components;

        void Add(DisposalEffect e, string component, string operation, decimal amount, int? costCenter)
        {
            if (amount == 0m)
            {
                return;
            }

            components.Add(new AccountingComponent(component, sign * amount, sign * amount)
            {
                AssetGroupId = e.AssetGroupId, AssetId = e.AssetId, InventoryNumber = e.InventoryNumber, OperationTypeCode = operation,
                CostCenterId = costCenter, SourceLineRef = e.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                GlAccountOverride = component == ContributionComponent ? investmentAccount : null,
            });
        }
    }

    public static AccountingPayload? Build(long id, string? number, int? partnerId, DateOnly date, IEnumerable<DisposalEffect> effects, bool reversal,
        string? kind = null, string? investmentAccount = null, IReadOnlyList<AssetDisposalChargeData>? charges = null, byte? toInUseCause = null,
        bool offBalanceInUse = false)
    {
        var components = Components(effects, reversal, kind, investmentAccount, charges, toInUseCause, offBalanceInUse);
        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetDisposal, number, date, date, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = id, PartnerId = partnerId, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
                // Analiticul de angajat al lui 4282 vine de pe componenta imputarii (fiecare angajat al lui); antetul il are numai cand e unul singur.
                EmployeeId = ChargedEmployee(charges),
            };
    }

    private static int? ChargedEmployee(IReadOnlyList<AssetDisposalChargeData>? charges)
    {
        var employees = (charges ?? []).Where(c => c.Treatment == ShortageTreatments.Imputed && c.EmployeeId is not null).Select(c => c.EmployeeId)
            .Distinct().ToList();
        return employees.Count == 1 ? employees[0] : null;
    }

    /// <summary>
    /// MijlocFixIesit cu nota: la validare pe data documentului, la stornare pe data stornarii. OffBalanceInUse: trecerea in OB fara darea in folosinta
    /// (evidenta oprita) poarta inregistrarea valorica 8035.
    /// </summary>
    public static MijlocFixIesit Event(AssetDisposalData document, PostedAssetDisposal posted, DateOnly date, bool reversal, int companyId, Guid correlationId,
        bool offBalanceInUse = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(posted);
        return new MijlocFixIesit(document.Id, document.Number ?? string.Empty, document.TransactionCode, document.DisposalKind, document.DocumentDate,
            document.PartnerId, reversal, Values(posted.Effects, reversal, document.DisposalKind == DisposalKinds.Shortage ? document.Charges : null))
        {
            CompanyId = companyId, CorrelationId = correlationId,
            IsSponsorship = document.IsSponsorship,
            IsFreeSupply = document.DisposalKind == DisposalKinds.Donation,
            Accounting = Build(document.Id, document.Number, document.PartnerId, reversal ? date : document.DocumentDate, posted.Effects, reversal,
                document.DisposalKind, document.InvestmentAccountCode, document.DisposalKind == DisposalKinds.Shortage ? document.Charges : null,
                document.ToInUseCause, offBalanceInUse && document.DisposalKind == DisposalKinds.ToInventoryObject),
        };
    }

    /// <summary>
    /// Valorile pe fisa si regim; la lipsa (charges), marcajele fiscale dupa tratamentul fisei alese (componentele il mostenesc): neimputabila =
    /// nedeductibila; imputata sau neimputabila = ajustarea TVA dedus (acoperita de asigurare: fara marcaje, C4 decide pe baza dovezilor).
    /// </summary>
    public static IReadOnlyList<DisposedAssetValue> Values(IEnumerable<DisposalEffect> effects, bool reversal,
        IReadOnlyList<AssetDisposalChargeData>? charges = null)
    {
        var sign = reversal ? -1m : 1m;
        var list = effects.ToList();
        var assetOfLine = list.GroupBy(e => e.LineId).ToDictionary(g => g.Key, g => g.First().AssetId);
        var treatment = (charges ?? []).ToDictionary(c => c.AssetId, c => c.Treatment);
        var calamity = (charges ?? []).Where(c => c.IsCalamity).Select(c => c.AssetId).ToHashSet();
        return [.. list.Select(e =>
        {
            var owner = e.ParentLineId is { } parent && assetOfLine.TryGetValue(parent, out var p) ? p : e.AssetId;
            var t = treatment.TryGetValue(owner, out var x) ? x : (byte)0;
            return new DisposedAssetValue(e.AssetId, e.InventoryNumber, e.BookCode, sign * e.GrossValue, sign * e.AccumulatedDepreciation,
                sign * e.ExitDepreciation, sign * e.Impairment, sign * e.RevaluationReserve, sign * e.NetValue, e.IncomeAmount)
            {
                // Lipsa din calamitate sau forta majora e deductibila (raspunsul 7); ajustarea TVA ramane marcata, C4 decide pe baza dovezilor.
                IsNonDeductible = t == ShortageTreatments.NonImputable && !calamity.Contains(owner),
                RequiresVatAdjustment = t is ShortageTreatments.Imputed or ShortageTreatments.NonImputable,
            };
        })];
    }

    /// <summary>Imputarile lipsei (M5.6), la validare sau stornare.</summary>
    public static IReadOnlyList<ImputareInregistrata> Charges(AssetDisposalData document, string number, bool reversal, int companyId, Guid correlationId)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sign = reversal ? -1m : 1m;
        return [.. document.Charges.Where(c => c.Treatment == ShortageTreatments.Imputed && c.Amount is not null).Select(c =>
            new ImputareInregistrata(document.Id, number, document.DocumentDate, c.AssetId,
                document.Lines.FirstOrDefault(l => l.AssetId == c.AssetId)?.InventoryNumber ?? string.Empty, c.EmployeeId, c.PartnerId,
                sign * c.Amount!.Value, c.DueDate, c.DecisionRef, reversal)
            {
                CompanyId = companyId, CorrelationId = correlationId,
            })];
    }
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetDisposals(byte? Status = null, string? Kind = null) : IQuery<IReadOnlyList<AssetDisposalListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetDisposal(long Id) : IQuery<AssetDisposalDto>;

/// <summary>Ciorna iesirii (in M5.1 casarea IMF-CAS): fisele, data, motivul, partenerul si comisia.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalCreate)]
[Audited("FixedAssets.AssetDisposal.Create")]
public sealed record CreateAssetDisposal(int TransactionTypeId, DateOnly DocumentDate, int? ReasonId, int? PartnerId, string? Notes,
    IReadOnlyList<AssetDisposalLineInput> Lines, IReadOnlyList<DisposalMemberInput>? Members, int? RecoveryWarehouseId = null,
    IReadOnlyList<AssetDisposalRecoveryInput>? Recoveries = null, string? ContractRef = null, bool IsSponsorship = false,
    string? InvestmentAccountCode = null, IReadOnlyList<AssetDisposalChargeInput>? Charges = null,
    IReadOnlyList<DisposalInUseItemInput>? InUseItems = null, byte? ToInUseCause = null) : ICommand<SavedAssetDisposal>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalCreate)]
[Audited("FixedAssets.AssetDisposal.Save")]
public sealed record SaveAssetDisposal(long Id, DateOnly DocumentDate, int? ReasonId, int? PartnerId, string? Notes, IReadOnlyList<AssetDisposalLineInput> Lines,
    IReadOnlyList<DisposalMemberInput>? Members, byte[] RowVersion, int? RecoveryWarehouseId = null,
    IReadOnlyList<AssetDisposalRecoveryInput>? Recoveries = null, string? ContractRef = null, bool IsSponsorship = false,
    string? InvestmentAccountCode = null, IReadOnlyList<AssetDisposalChargeInput>? Charges = null,
    IReadOnlyList<DisposalInUseItemInput>? InUseItems = null, byte? ToInUseCause = null) : ICommand<SavedAssetDisposal>;

/// <summary>Aprobarea ciornei (Seful administrativ) sau retragerea ei (Approve = false).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalApprove)]
[Audited("FixedAssets.AssetDisposal.Approve")]
public sealed record ApproveAssetDisposal(long Id, bool Approve, byte[] RowVersion) : ICommand<SavedAssetDisposal>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalValidate)]
[Audited("FixedAssets.AssetDisposal.Validate")]
public sealed record ValidateAssetDisposal(long Id, byte[] RowVersion) : ICommand<SavedAssetDisposal>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalReverse)]
[Audited("FixedAssets.AssetDisposal.Reverse")]
public sealed record ReverseAssetDisposal(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedAssetDisposal>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalCreate)]
[Audited("FixedAssets.AssetDisposal.Cancel")]
public sealed record CancelAssetDisposal(long Id, byte[] RowVersion) : ICommand<SavedAssetDisposal>;

/// <summary>Variantele stocabile pentru materialele recuperate, dupa prefixul codului sau al denumirii.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalCreate)]
public sealed record GetRecoveryVariants(string? Search = null) : IQuery<IReadOnlyList<RecoveryVariantDto>>;

/// <summary>Gestiunile pentru materialele recuperate.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalCreate)]
public sealed record GetRecoveryWarehouses : IQuery<IReadOnlyList<RecoveryWarehouseDto>>;

internal static class DisposalRules
{
    public static void Lines<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<AssetDisposalLineInput>>> lines,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<DisposalMemberInput>?>> members,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<AssetDisposalRecoveryInput>?>> recoveries)
    {
        validator.RuleFor(recoveries).Must(r => r is null || r.Count <= 100).WithName("recoveries").WithMessage("O casare are cel mult 100 de materiale recuperate.");
        validator.RuleFor(recoveries).Must(r => r is null || r.Select(x => x.ItemVariantId).Distinct().Count() == r.Count).WithName("recoveries")
            .WithMessage("Un material recuperat apare de două ori.");
        validator.RuleFor(recoveries).Must(r => r is null || r.All(x => x.Qty > 0m && x.UnitPrice >= 0m && decimal.Round(x.Qty, 6) == x.Qty
            && decimal.Round(x.UnitPrice, 6) == x.UnitPrice)).WithName("recoveries")
            .WithMessage("Materialul recuperat are cantitate pozitivă și preț cel puțin zero, cu cel mult șase zecimale.");
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o fișă.");
        validator.RuleFor(lines).Must(l => l is null || l.Count <= 1000).WithName("lines").WithMessage("O ieșire are cel mult 1000 de fișe.");
        validator.RuleFor(lines).Must(l => l is null || l.Select(x => x.AssetId).Distinct().Count() == l.Count).WithName("lines")
            .WithMessage("O fișă apare de două ori în document.");
        validator.RuleFor(lines).Must(l => l is null || l.All(x => x.IncomeAmount is null or >= 0m)).WithName("lines")
            .WithMessage("Venitul liniei nu poate fi negativ.");
        validator.RuleFor(lines).Must(l => l is null || l.All(x => x.ContractValue is null or >= 0m)).WithName("lines")
            .WithMessage("Valoarea din contract nu poate fi negativă.");
        validator.RuleFor(lines).Must(l => l is null || l.All(x => x.ConditionNote is null || x.ConditionNote.Length <= 500)).WithName("lines")
            .WithMessage("Starea bunului are cel mult 500 de caractere.");
        validator.RuleFor(members).Must(m => m is null || m.Count(x => x.IsChairman) <= 1).WithName("members")
            .WithMessage("Comisia are un singur președinte.");
        validator.RuleFor(members).Must(m => m is null || m.Select(x => x.EmployeeId).Distinct().Count() == m.Count).WithName("members")
            .WithMessage("Un membru apare de două ori în comisie.");
        validator.RuleFor(members).Must(m => m is null || m.All(x => x.Role is null || x.Role.Length <= 100)).WithName("members")
            .WithMessage("Rolul în comisie are cel mult 100 de caractere.");
    }

    /// <summary>
    /// Datele cerute de fel (M5.5): donatia are beneficiarul si contractul, fara venit pe linii; aportul are societatea beneficiara, contractul, contul
    /// titlurilor primite (261, 262, 263, 265 sau un analitic al lor) si valoarea de aport pe fiecare fisa aleasa. Sponsorizarea e numai la donatie,
    /// contul titlurilor numai la aport.
    /// </summary>
    public static void Details(string kind, int? partnerId, string? contractRef, bool isSponsorship, string? investmentAccount,
        IReadOnlyList<AssetDisposalLineInput> lines, byte? toInUseCause = null)
    {
        var donation = kind == DisposalKinds.Donation;
        var contribution = kind == DisposalKinds.Contribution;
        string? error = null;
        if (isSponsorship && !donation)
        {
            error = "Sponsorizarea se marchează numai la donație.";
        }
        else if (investmentAccount is not null && !contribution)
        {
            error = "Contul titlurilor primite se trece numai la aport.";
        }
        else if ((donation || contribution) && partnerId is null)
        {
            error = donation ? "Alegeți beneficiarul donației." : "Alegeți societatea la care se face aportul.";
        }
        else if ((donation || contribution) && string.IsNullOrWhiteSpace(contractRef))
        {
            error = donation ? "Treceți contractul de donație sau de sponsorizare." : "Treceți actul de aport (hotărârea sau contractul).";
        }
        else if (donation && lines.Any(l => l.IncomeAmount is not null))
        {
            error = "Donația nu are venit pe fișe.";
        }
        else if (contribution && (investmentAccount is null || !InvestmentAccount(investmentAccount)))
        {
            error = "Alegeți contul titlurilor primite: 261, 262, 263, 265 sau un analitic al lor.";
        }
        else if (contribution && lines.Any(l => l.IncomeAmount is null))
        {
            error = "Treceți valoarea de aport a fiecărei fișe.";
        }
        else if (kind == DisposalKinds.ToInventoryObject && toInUseCause is not (>= ToInUseCauses.CurrentError and <= ToInUseCauses.NoLongerFixedAsset))
        {
            error = "Alegeți motivul trecerii în obiecte de inventar: eroare din exercițiul curent, eroare din exercițiile anterioare sau bunul nu mai este mijloc fix.";
        }
        else if (kind != DisposalKinds.ToInventoryObject && toInUseCause is not null)
        {
            error = "Motivul trecerii în obiecte de inventar se alege numai la trecerea în OB.";
        }

        if (error is not null)
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.DetailsRequired, error);
        }
    }

    public static bool InvestmentAccount(string code) =>
        code.Length >= 3 && code[..3] is "261" or "262" or "263" or "265" && (code.Length == 3 || code[3] == '.');

    public static void Charges<T>(AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<AssetDisposalChargeInput>?>> charges)
    {
        validator.RuleFor(charges).Must(c => c is null || c.Select(x => x.AssetId).Distinct().Count() == c.Count).WithName("charges")
            .WithMessage("O fișă are un singur tratament al lipsei.");
        validator.RuleFor(charges).Must(c => c is null || c.All(x => x.Treatment is >= ShortageTreatments.Imputed and <= ShortageTreatments.Insured))
            .WithName("charges").WithMessage("Tratamentul lipsei este imputată, neimputabilă sau acoperită de asigurare.");
        validator.RuleFor(charges).Must(c => c is null || c.All(x => !x.IsCalamity || x.Treatment == ShortageTreatments.NonImputable)).WithName("charges")
            .WithMessage("Calamitatea sau forța majoră se marchează numai la lipsa neimputabilă.");
        validator.RuleFor(charges).Must(c => c is null || c.All(x => x.Amount is null || (x.Amount > 0m && decimal.Round(x.Amount.Value, 2) == x.Amount)))
            .WithName("charges").WithMessage("Suma imputată este pozitivă, cu cel mult două zecimale.");
        validator.RuleFor(charges).Must(c => c is null || c.All(x => x.DecisionRef is null || x.DecisionRef.Length <= 100)).WithName("charges")
            .WithMessage("Actul de imputare are cel mult 100 de caractere.");
    }

    public static IReadOnlyList<AssetDisposalChargeInput> Clean(IReadOnlyList<AssetDisposalChargeInput>? charges) =>
        [.. (charges ?? []).Select(c => c with { DecisionRef = TransferErrors.Text(c.DecisionRef) })];

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Ieșirea nu există în firma curentă.");
}

internal sealed class CreateAssetDisposalValidator : AbstractValidator<CreateAssetDisposal>
{
    public CreateAssetDisposalValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        DisposalRules.Lines(this, x => x.Notes, x => x.Lines, x => x.Members, x => x.Recoveries);
        RuleFor(x => x.ContractRef).MaximumLength(100).WithName("contractRef").WithMessage("Contractul are cel mult 100 de caractere.");
        RuleFor(x => x.InvestmentAccountCode).MaximumLength(20).WithName("investmentAccountCode")
            .WithMessage("Contul titlurilor are cel mult 20 de caractere.");
        DisposalRules.Charges(this, x => x.Charges);
    }
}

internal sealed class SaveAssetDisposalValidator : AbstractValidator<SaveAssetDisposal>
{
    public SaveAssetDisposalValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        DisposalRules.Lines(this, x => x.Notes, x => x.Lines, x => x.Members, x => x.Recoveries);
        RuleFor(x => x.ContractRef).MaximumLength(100).WithName("contractRef").WithMessage("Contractul are cel mult 100 de caractere.");
        RuleFor(x => x.InvestmentAccountCode).MaximumLength(20).WithName("investmentAccountCode")
            .WithMessage("Contul titlurilor are cel mult 20 de caractere.");
        DisposalRules.Charges(this, x => x.Charges);
    }
}

internal sealed class ReverseAssetDisposalValidator : AbstractValidator<ReverseAssetDisposal>
{
    public ReverseAssetDisposalValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class AssetDisposalQueryHandlers(IAssetDisposalStore store, IEnumerable<IWarehouseLookup> warehouses, ICurrentContext context)
    : IQueryHandler<GetAssetDisposals, IReadOnlyList<AssetDisposalListItemDto>>, IQueryHandler<GetAssetDisposal, AssetDisposalDto>,
    IQueryHandler<GetRecoveryVariants, IReadOnlyList<RecoveryVariantDto>>, IQueryHandler<GetRecoveryWarehouses, IReadOnlyList<RecoveryWarehouseDto>>
{
    public Task<IReadOnlyList<RecoveryVariantDto>> Handle(GetRecoveryVariants request, CancellationToken cancellationToken) =>
        store.SearchRecoveryVariantsAsync(request.Search, cancellationToken);

    public async Task<IReadOnlyList<RecoveryWarehouseDto>> Handle(GetRecoveryWarehouses request, CancellationToken cancellationToken)
    {
        var lookup = warehouses.FirstOrDefault();
        if (lookup is null)
        {
            return [];
        }

        var rows = await lookup.ListForUserAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(w => w.Kind is not (WarehouseKind.Transit or WarehouseKind.Custody)).OrderBy(w => w.Code, StringComparer.Ordinal)
            .Select(w => new RecoveryWarehouseDto(w.Id, w.Code, w.Name))];
    }

    public async Task<IReadOnlyList<AssetDisposalListItemDto>> Handle(GetAssetDisposals request, CancellationToken cancellationToken)
    {
        var rows = await store.ListAsync(context.CompanyId, request.Status, request.Kind, cancellationToken).ConfigureAwait(false);
        return context.HasPermission(FixedAssetsPermissions.AssetViewValues)
            ? rows
            : [.. rows.Select(r => r with { GrossValue = null, NetValue = null })];
    }

    public async Task<AssetDisposalDto> Handle(GetAssetDisposal request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        return (context.HasPermission(FixedAssetsPermissions.AssetViewValues)
            ? document
            : document with { Books = [], Lines = [.. document.Lines.Select(l => l with { IncomeAmount = null })] }).ToDto();
    }
}

internal sealed class AssetDisposalCommandHandlers(IAssetDisposalStore store, ITransactionTypeService transactions, INumberSeriesService numbers,
    OperationPeriodGuard periods, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit, IPrecisionService precision,
    IEnumerable<IRecoveredMaterialIntakePort> intakes, IInUseIssueStore inUseIssues, InUseIssueService inUseService,
    IFixedAssetConfigurationStore configuration, IGlAccountValidator accounts)
    : ICommandHandler<CreateAssetDisposal, SavedAssetDisposal>, ICommandHandler<SaveAssetDisposal, SavedAssetDisposal>,
    ICommandHandler<ApproveAssetDisposal, SavedAssetDisposal>, ICommandHandler<ValidateAssetDisposal, SavedAssetDisposal>,
    ICommandHandler<ReverseAssetDisposal, SavedAssetDisposal>, ICommandHandler<CancelAssetDisposal, SavedAssetDisposal>
{
    public async Task<SavedAssetDisposal> Handle(CreateAssetDisposal request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        var kind = tx.DocumentType == FixedAssetDocumentTypes.AssetDisposal ? DisposalKinds.FromBehavior(tx.Behavior) : null;
        if (kind is null)
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, $"Tranzacția {tx.Code} nu creează o ieșire de mijloace fixe.");
        }

        if (DisposalKinds.FromInvoiceOnly(kind))
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.SaleOnlyFromSales,
                "Vânzarea și transferul în grup pornesc numai din factura de vânzare (FV-MF), în Vânzări.");
        }

        if (!DisposalKinds.IsManual(kind))
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, $"Ieșirea {tx.Code} nu se creează încă din acest ecran.");
        }

        var investment = TransferErrors.Text(request.InvestmentAccountCode);
        DisposalRules.Details(kind, request.PartnerId, request.ContractRef, request.IsSponsorship, investment, request.Lines, request.ToInUseCause);
        await EnsureInvestmentAccountAsync(investment, request.DocumentDate, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(new AssetDisposalRecord(null, context.CompanyId, tx.Id, kind, request.DocumentDate, request.ReasonId,
            request.PartnerId, null, null, TransferErrors.Text(request.Notes), request.Lines, request.Members ?? [], null)
        {
            ContractRef = TransferErrors.Text(request.ContractRef), IsSponsorship = request.IsSponsorship, InvestmentAccountCode = investment, ToInUseCause = request.ToInUseCause,
            Charges = DisposalRules.Clean(request.Charges),
            RecoveryWarehouseId = request.RecoveryWarehouseId,
            Recoveries = await RecoveriesAsync(request.Recoveries, cancellationToken).ConfigureAwait(false),
        }, context.UserId, cancellationToken).ConfigureAwait(false);
        if (kind == DisposalKinds.ToInventoryObject)
        {
            await store.SetInUseItemsAsync(context.CompanyId, saved.Id, request.InUseItems ?? [], cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.AssetDisposal", saved.Id, new { tx.Code, request.DocumentDate, Assets = request.Lines.Count });
        return saved;
    }

    /// <summary>
    /// Contul titlurilor primite la aport (forma 261-265 verificata de DisposalRules) trebuie sa existe in planul de conturi si sa primeasca inregistrari la
    /// data documentului (IGlAccountValidator al Finantelor: activ, fara analitice in vigoare; plan 5.1, M5.5).
    /// </summary>
    private async Task EnsureInvestmentAccountAsync(string? code, DateOnly date, CancellationToken ct)
    {
        if (code is null)
        {
            return;
        }

        var check = await accounts.ValidateAsync(context.CompanyId, code, date, ct).ConfigureAwait(false);
        if (!check.IsValid)
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.DetailsRequired, check.Reason ?? $"Contul {code} nu poate fi folosit.");
        }
    }

    public async Task<SavedAssetDisposal> Handle(SaveAssetDisposal request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        if (DisposalKinds.FromInvoiceOnly(document.DisposalKind))
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.SaleOnlyFromSales, "Ieșirea prin vânzare se modifică din factură, în Vânzări.");
        }

        var investment = TransferErrors.Text(request.InvestmentAccountCode);
        DisposalRules.Details(document.DisposalKind, request.PartnerId, request.ContractRef, request.IsSponsorship, investment, request.Lines,
            request.ToInUseCause);
        await EnsureInvestmentAccountAsync(investment, request.DocumentDate, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(new AssetDisposalRecord(document.Id, context.CompanyId, document.TransactionTypeId, document.DisposalKind,
            request.DocumentDate, request.ReasonId, request.PartnerId, document.SourceDocumentType, document.SourceDocumentId, TransferErrors.Text(request.Notes),
            request.Lines, request.Members ?? [], request.RowVersion)
        {
            ContractRef = TransferErrors.Text(request.ContractRef), IsSponsorship = request.IsSponsorship, InvestmentAccountCode = investment, ToInUseCause = request.ToInUseCause,
            Charges = DisposalRules.Clean(request.Charges),
            RecoveryWarehouseId = request.RecoveryWarehouseId,
            Recoveries = await RecoveriesAsync(request.Recoveries, cancellationToken).ConfigureAwait(false),
        }, context.UserId, cancellationToken).ConfigureAwait(false);
        if (document.DisposalKind == DisposalKinds.ToInventoryObject)
        {
            await store.SetInUseItemsAsync(context.CompanyId, saved.Id, request.InUseItems ?? [], cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.AssetDisposal", saved.Id, new { request.DocumentDate, Assets = request.Lines.Count, Recoveries = request.Recoveries?.Count ?? 0 });
        return saved;
    }

    public async Task<SavedAssetDisposal> Handle(ApproveAssetDisposal request, CancellationToken cancellationToken)
    {
        var saved = await store.ApproveAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, request.Approve, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", request.Id, new { Approved = request.Approve });
        return saved;
    }

    public async Task<SavedAssetDisposal> Handle(ValidateAssetDisposal request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        if (DisposalKinds.FromInvoiceOnly(document.DisposalKind))
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.SaleOnlyFromSales, "Ieșirea prin vânzare se validează odată cu factura.");
        }

        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetDisposal, document.DocumentDate, cancellationToken)
            .ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, number.Formatted, cancellationToken)
            .ConfigureAwait(false);
        var rowVersion = posted.RowVersion;
        string? intakeNumber = null;
        if (document.Recoveries.Count > 0)
        {
            var intake = await Intake().CreateAsync(new RecoveredMaterialIntakeRequest(context.CompanyId, document.RecoveryWarehouseId ?? 0, document.DocumentDate,
                number.Formatted, [.. document.Recoveries.Select(r => new RecoveredMaterialLine(r.ItemVariantId, r.Qty, r.UnitPrice))],
                posted.Effects.Select(e => e.CostCenterId).FirstOrDefault(c => c is not null)), cancellationToken)
                .ConfigureAwait(false);
            intakeNumber = intake.Number;
            rowVersion = await store.SetRecoveryAsync(context.CompanyId, document.Id, intake.StockDocumentId, intake.Number, cancellationToken).ConfigureAwait(false);
        }

        var offBalanceInUse = false;
        if (document.DisposalKind == DisposalKinds.ToInventoryObject)
        {
            var issued = await InUseFromAssetsAsync(document, number.Formatted, posted, cancellationToken).ConfigureAwait(false);
            offBalanceInUse = issued is null;
            rowVersion = issued ?? rowVersion;
        }

        await EnqueueAsync(document with { Number = number.Formatted }, posted, document.DocumentDate, reversal: false, cancellationToken, offBalanceInUse)
            .ConfigureAwait(false);
        foreach (var charge in DisposalAccounting.Charges(document, number.Formatted, reversal: false, context.CompanyId, context.CorrelationId))
        {
            await outbox.EnqueueAsync(charge, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.AssetDisposal", document.Id, new
        {
            Validated = true, Number = number.Formatted, Assets = document.Lines.Count, Recovery = intakeNumber,
            RecoveryPending = document.Recoveries.Count > 0 && intakeNumber is null,
        });
        return new SavedAssetDisposal(document.Id, rowVersion);
    }

    public async Task<SavedAssetDisposal> Handle(ReverseAssetDisposal request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        if (document.RecoveryStockDocumentId is { } intake)
        {
            // Intrarea NIR-REC se storneaza intai: daca materialele au iesit din gestiune, stornarea casarii e refuzata (INV_RECOVERY_ALREADY_ISSUED).
            await Intake().ReverseAsync(context.CompanyId, intake, date, cancellationToken).ConfigureAwait(false);
        }

        if (document.InUseIssueId is { } inUseId && await inUseIssues.GetAsync(context.CompanyId, inUseId, cancellationToken).ConfigureAwait(false) is { Status: 3 } issue)
        {
            // Darea OBF-MF se storneaza intai: daca obiectele s-au mutat sau au iesit din folosinta, stornarea trecerii in OB e refuzata (65780).
            await inUseService.ReverseAsync(issue, date, reason, cancellationToken).ConfigureAwait(false);
        }

        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, fromInvoice: false,
            cancellationToken).ConfigureAwait(false);
        await EnqueueAsync(document, posted, date, reversal: true, cancellationToken, document.InUseIssueId is null).ConfigureAwait(false);
        foreach (var charge in DisposalAccounting.Charges(document, document.Number ?? string.Empty, reversal: true, context.CompanyId, context.CorrelationId))
        {
            await outbox.EnqueueAsync(charge, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.AssetDisposal", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedAssetDisposal(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetDisposal> Handle(CancelAssetDisposal request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", request.Id, new { Cancelled = true });
        return saved;
    }

    /// <summary>Valoarea fiecarui material (cantitatea × pretul, rotunjita la valoare, IPrecisionService).</summary>
    private async Task<IReadOnlyList<AssetDisposalRecoveryRecord>> RecoveriesAsync(IReadOnlyList<AssetDisposalRecoveryInput>? recoveries, CancellationToken ct)
    {
        if (recoveries is null || recoveries.Count == 0)
        {
            return [];
        }

        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        return [.. recoveries.Select(r => new AssetDisposalRecoveryRecord(r.ItemVariantId, r.Qty, r.UnitPrice, precision.RoundAmount(r.Qty * r.UnitPrice, info)))];
    }

    /// <summary>
    /// Trecerea in OB (M5 3.7; pasul M6.4): fisele neamortizate complet pe ambele regimuri cer decizia motivata (65640); cu evidenta de folosinta
    /// pornita, fiecare fisa principala devine o pozitie OBF-MF (articolul ales, cantitatea 1, valoarea de intrare BOOK a fisei cu componentele ei,
    /// persoana, locul si centrul de cost de pe fisa), validata imediat cu nota 8035. Intoarce noua versiune a iesirii sau null fara evidenta.
    /// </summary>
    private async Task<byte[]?> InUseFromAssetsAsync(AssetDisposalData document, string number, PostedAssetDisposal posted, CancellationToken ct)
    {
        // Ciornele salvate inainte de motiv (migrarea 2026.12.240) il primesc la o noua salvare; nota depinde de el (603 sau 1174).
        if (document.ToInUseCause is null)
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.DetailsRequired,
                "Alegeți motivul trecerii în obiecte de inventar și salvați documentul înainte de validare.");
        }

        if (posted.Effects.Any(e => e.NetValue != 0m) && string.IsNullOrWhiteSpace(document.ContractRef))
        {
            throw new ErpException(ErpErrorKind.Conflict, DisposalErrorCodes.ToInventoryObjectNotAllowed,
                "Fișele care nu sunt amortizate complet pe ambele regimuri trec în obiecte de inventar numai cu decizia motivată: completați decizia.");
        }

        var settings = await configuration.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false);
        if (settings is not { InUseTracking: 1 })
        {
            return null;
        }

        var source = await store.InUseContextAsync(context.CompanyId, document.Id, ct).ConfigureAwait(false);
        if (source.TransactionTypeId is not { } transaction)
        {
            throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.Invalid,
                "Tranzacția de dare în folosință din mijloc fix (OBF-MF) nu este activă; fișele nu se pot trece în obiecte de inventar.");
        }

        if (source.Lines.FirstOrDefault(l => l.ItemId is null) is { } missing)
        {
            throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.Invalid,
                $"Alegeți articolul obiect de inventar pentru fișa {missing.InventoryNumber} ({missing.AssetName}).");
        }

        var book = posted.Effects.Where(e => e.BookCode == AssetBooks.Book).ToList();
        var lines = new List<InUseIssueLineRecord>(source.Lines.Count);
        short lineNumber = 0;
        foreach (var l in source.Lines)
        {
            var value = book.Where(e => e.LineId == l.LineId || e.ParentLineId == l.LineId).Sum(e => e.GrossValue);
            lines.Add(new InUseIssueLineRecord(++lineNumber, null, l.ItemId!.Value, null, 1m, value, value, l.EmployeeId, l.LocationId, l.CostCenterId,
                l.InventoryNumber));
        }

        var saved = await inUseIssues.SaveAsync(new InUseIssueRecord(null, context.CompanyId, transaction, document.DocumentDate, null, number,
            PostsOffBalance: true, null, lines, null), context.UserId, ct).ConfigureAwait(false);
        var issue = await inUseIssues.GetAsync(context.CompanyId, saved.Id, ct).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Darea în folosință nu există în firma curentă.");
        await inUseService.ValidateAsync(issue, saved.RowVersion, ct).ConfigureAwait(false);
        return await store.SetInUseIssueAsync(context.CompanyId, document.Id, saved.Id, ct).ConfigureAwait(false);
    }

    private IRecoveredMaterialIntakePort Intake() => intakes.FirstOrDefault()
        ?? throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.RecoveryNeedsStock,
            "Materialele recuperate intră în stoc prin modulul Stocuri, care nu este disponibil; scoateți-le din casare sau activați Stocurile.");

    private Task EnqueueAsync(AssetDisposalData document, PostedAssetDisposal posted, DateOnly date, bool reversal, CancellationToken ct,
        bool offBalanceInUse = false) =>
        outbox.EnqueueAsync(DisposalAccounting.Event(document, posted, date, reversal, context.CompanyId, context.CorrelationId, offBalanceInUse), ct);
}
