using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Constructions;

// Investitia in curs (02.15 M2 3.5, pasul M2.5a; ecranul m2-05): fisa INC cu bugetul, costurile (factura INC-FF din coada, manopera proprie „231.INV = 722”),
// stornarea costurilor si decontarea MFI-INC pe una sau mai multe fise noi, cu repartizare. Bonul de consum (INC-BC, M2.5b): liniile bonurilor validate pe proiectul
// investitiei, contate de Stocuri „231.INV = 3xx”; adaugarea nu are nota.

/// <summary>Un cost al investitiei. CostKind: 1 factura · 2 bon de consum · 3 manopera proprie · 4 dobanda. Status: 2 Activ · 3 Stornat.</summary>
public sealed record ConstructionCostData(long Id, int TransactionTypeId, string TransactionCode, byte CostKind, DateOnly CostDate, decimal Amount, decimal? Qty,
    string? Description, int? PartnerId, string? PartnerName, int? CostCenterId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
    string? SourceDocumentRef, byte Status, DateOnly? ReversalDate, string? ReversalReason, bool IfrsOnly = false);

/// <summary>Investitia in curs (m2-05). Status: 1 Activa · 2 Decontata partial · 3 Decontata · 9 Anulata. Ramasul = acumulat − decontat.</summary>
public sealed record ConstructionData(long Id, int TransactionTypeId, string TransactionCode, string Number, string Name, DateOnly StartDate, int AssetGroupId,
    string AssetGroupCode, int ProjectId, string ProjectCode, string ProjectName, int? TargetAssetGroupId, string? TargetAssetGroupCode, int? TargetClassificationId,
    string? TargetClassificationCode, decimal? Budget, decimal AccumulatedAmount, decimal SettledAmount, byte Status, string? Notes, DateTime CreatedAt, int CreatedBy,
    IReadOnlyList<ConstructionCostData> Costs, byte[] RowVersion, decimal IfrsOnlyAmount = 0m, decimal IfrsOnlySettled = 0m)
{
    public decimal RemainingAmount => AccumulatedAmount - SettledAmount;

    /// <summary>Dobanda doar IFRS (M2.5b) inca nedecontata: intra in valoarea IFRS a fiselor decontarii, nu in acumulatul BOOK.</summary>
    public decimal IfrsOnlyRemaining => IfrsOnlyAmount - IfrsOnlySettled;

    /// <summary>Alerta la depasirea bugetului (M2 3.5).</summary>
    public bool BudgetExceeded => ConstructionRules.IsOverBudget(Budget, AccumulatedAmount);
}

/// <summary>O investitie in lista (raportul „Investitii in curs”, M2 10): bugetul, acumulatul, decontatul, ramasul.</summary>
public sealed record ConstructionListItemDto(long Id, string Number, string Name, DateOnly StartDate, string AssetGroupCode, string ProjectCode, string? Budget,
    string AccumulatedAmount, string SettledAmount, string RemainingAmount, byte Status);

public sealed record SavedConstruction(long Id, byte[] RowVersion);

/// <summary>Costurile adaugate: identificatorii, alerta de buget si versiunea investitiei.</summary>
public sealed record ConstructionCostsAdded(IReadOnlyList<long> CostIds, bool BudgetExceeded, byte[] RowVersion);

/// <summary>Antetul de scris; Number doar la creare (din seria INC).</summary>
public sealed record ConstructionRecord(long? Id, int CompanyId, int TransactionTypeId, string? Number, string Name, DateOnly StartDate, int AssetGroupId,
    int ProjectId, int? TargetAssetGroupId, int? TargetClassificationId, decimal? Budget, string? Notes, byte[]? RowVersion);

/// <summary>Un cost de scris.</summary>
public sealed record ConstructionCostRecord(int CompanyId, long ConstructionId, int TransactionTypeId, ConstructionCostKind Kind, DateOnly CostDate, decimal Amount,
    decimal? Qty, string? Description, int? PartnerId, int? CostCenterId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
    string? SourceDocumentRef, bool IfrsOnly = false);

public sealed record AddedConstructionCost(long CostId, decimal AccumulatedAmount, decimal? Budget, byte[] RowVersion);

/// <summary>
/// Portul investitiilor (fa.usp_Construction_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65106 decontare peste acumulat, 65120 starea nu permite operatia,
/// 65121 date invalide (grupa, proiectul, centrul de cost al manoperei).
/// </summary>
public interface IConstructionStore
{
    Task<IReadOnlyList<ConstructionListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct);

    Task<ConstructionData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedConstruction> SaveAsync(ConstructionRecord construction, int userId, CancellationToken ct);

    Task<SavedConstruction> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<AddedConstructionCost> AddCostAsync(ConstructionCostRecord cost, int userId, CancellationToken ct);

    /// <summary>Storneaza costul; intoarce investitia lui si versiunea ei.</summary>
    Task<SavedConstruction> ReverseCostAsync(int companyId, int userId, long costId, DateOnly reversalDate, string reason, CancellationToken ct);

    /// <summary>Recalculeaza acumulatul, decontatul si starea (dupa validarea sau stornarea unei decontari MFI-INC).</summary>
    Task RefreshAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Investitia unui cost al firmei; null daca nu exista.</summary>
    Task<long?> ConstructionOfCostAsync(int companyId, long costId, CancellationToken ct);

    /// <summary>Suma costurilor active luate dintr-o linie sursa (factura), pe toate investitiile firmei: ultima parte a liniei ia restul exact.</summary>
    Task<decimal> SourceLineTotalAsync(int companyId, string sourceDocumentType, long sourceLineId, CancellationToken ct);

    /// <summary>Partea din dobanda doar IFRS pe liniile decontarii MFI-INC in ciorna (M2.5b), chiar inaintea validarii; liniile lipsa primesc 0.</summary>
    Task SetIfrsExtraAsync(int companyId, long intakeId, IReadOnlyDictionary<long, decimal> lines, CancellationToken ct);
}

/// <summary>Codurile de eroare ale investitiilor ridicate din handler-e (M2 7; 65120 si 65121 sunt precizari M2.5).</summary>
public static class ConstructionErrorCodes
{
    public const string Oversettled = "FA_CONSTRUCTION_OVERSETTLED";
    public const string Status = "FA_CONSTRUCTION_STATUS";
    public const string Invalid = "FA_CONSTRUCTION_INVALID";
}

/// <summary>O linie de factura de investitie (NonStockAssetKind 2) adaugata la investitie: cantitatea luata (de regula tot ramasul).</summary>
public sealed record ConstructionInvoicePick(long InvoiceId, long InvoiceLineId, decimal Qty);

/// <summary>O linie de bon de consum de adaugat (INC-BC): bonul, linia si cantitatea de baza luata.</summary>
public sealed record ConstructionStockIssuePick(int DocumentId, long LineId, decimal Qty);

/// <summary>
/// O linie de bon de consum pe proiectul investitiei, de adaugat (M2.5b): cantitatea si costul liniei, ramasul (cantitatea nelegata pe CIP_IN si valoarea ei).
/// </summary>
public sealed record ConstructionStockIssueDto(int DocumentId, string Number, DateOnly DocumentDate, long LineId, int LineNumber, string VariantCode, string ItemName,
    string? WarehouseCode, string QtyBase, string CostAmount, string RemainingQty, string RemainingAmount);

/// <summary>
/// O fisa noua din decontare: denumirea, grupa (lipsind, grupa propusa a investitiei), clasa (lipsind, cea propusa), partea (procent, valoare sau ponderea cheii, dupa
/// metoda), locul, gestiunea (M4.1c), responsabilul, seria si regimurile (lipsind, ale grupei).
/// </summary>
public sealed record ConstructionSettlementLineInput(string Name, decimal Share, int? AssetGroupId = null, int? ClassificationId = null, int? LocationId = null,
    int? ResponsibleEmployeeId = null, int? CostCenterId = null, int? DepartmentId = null, string? SerialNumber = null, short? ManufactureYear = null,
    DateOnly? WarrantyUntil = null, string? Notes = null, IReadOnlyList<AssetIntakeBookInput>? Books = null, int? CustodyId = null);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetConstructions(byte? Status = null) : IQuery<IReadOnlyList<ConstructionListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetConstruction(long Id) : IQuery<ConstructionDto>;

/// <summary>Bonurile de consum de adaugat la investitie (M2.5b): liniile de investitie pe proiectul ei, cu ramas.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetConstructionStockIssues(long ConstructionId) : IQuery<IReadOnlyList<ConstructionStockIssueDto>>;

/// <summary>Investitia noua (Id null; numarul din seria INC, tranzactia INC-MAN) sau modificata.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.Save")]
public sealed record SaveConstruction(long? Id, string Name, DateOnly StartDate, int AssetGroupId, int ProjectId, int? TargetAssetGroupId = null,
    int? TargetClassificationId = null, decimal? Budget = null, string? Notes = null, byte[]? RowVersion = null) : ICommand<SavedConstruction>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.Cancel")]
public sealed record CancelConstruction(long Id, byte[] RowVersion) : ICommand<SavedConstruction>;

/// <summary>Manopera si regia proprie a lunii (M2 3.5): nota „231.INV = 722”, cu proiectul investitiei si centrul de cost.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.AddLabor")]
public sealed record AddConstructionLabor(long ConstructionId, DateOnly CostDate, decimal Amount, int CostCenterId, string? Description = null)
    : ICommand<ConstructionCostsAdded>;

/// <summary>
/// Dobanda capitalizabila a perioadei (M2 3.5, pasul M2.5b): cu politica firmei (CapitalizeBorrowingCostsInBook) intra si in BOOK, cu nota „231.INV = 722” pe
/// centrul de cost (dobanda a fost contata pe 666); fara politica intra doar in IFRS (regimul activ), fara nota, si mareste valoarea IFRS a fiselor decontarii.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.AddInterest")]
public sealed record AddConstructionInterest(long ConstructionId, DateOnly CostDate, decimal Amount, int? CostCenterId = null, string? Description = null)
    : ICommand<ConstructionCostsAdded>;

/// <summary>
/// „Adauga la investitie” (INC-FF, M2 3.3): liniile de investitie ale facturilor validate (coada, Kind 2), pe grupul CIP_IN. Proiectul liniei e al investitiei (65121);
/// costul = partea cantitatii luate din valoarea liniei (netul plus TVA-ul nedeductibil), deja contata de factura pe 231.INV.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.AddInvoices")]
public sealed record AddInvoicesToConstruction(long ConstructionId, int TransactionTypeId, IReadOnlyList<ConstructionInvoicePick> Lines)
    : ICommand<ConstructionCostsAdded>, IGenerateFromSources
{
    /// <summary>Calculate din linii, ca validarea comuna sa verifice exact ce foloseste handler-ul; explicite, deci clientul nu le poate trimite (R111).</summary>
    IReadOnlyList<GenerationPick> IGenerateFromSources.Picks =>
        [.. Lines.Select(l => new GenerationPick(FixedAssetBehaviors.SupplierInvoice, l.InvoiceId, l.InvoiceLineId, l.Qty, null, null))];
}

/// <summary>
/// „Adauga la investitie” (INC-BC, M2 3.5, pasul M2.5b): liniile de investitie ale bonurilor de consum validate, pe grupul CIP_IN. Proiectul liniei e al investitiei
/// (65121); costul = partea cantitatii luate din costul inregistrat al liniei, deja contat de bon pe 231.INV (fara nota la adaugare).
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.AddStockIssues")]
public sealed record AddStockIssuesToConstruction(long ConstructionId, int TransactionTypeId, IReadOnlyList<ConstructionStockIssuePick> Lines)
    : ICommand<ConstructionCostsAdded>, IGenerateFromSources
{
    /// <summary>Calculate din linii, ca validarea comuna sa verifice exact ce foloseste handler-ul; explicite, deci clientul nu le poate trimite (R111).</summary>
    IReadOnlyList<GenerationPick> IGenerateFromSources.Picks =>
        [.. Lines.Select(l => new GenerationPick(FixedAssetBehaviors.StockIssue, l.DocumentId, l.LineId, l.Qty, null, null))];
}

/// <summary>Storneaza un cost: factura redevine de adaugat, manopera primeste nota de storno; refuzat daca valoarea e deja decontata (65106).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.ReverseCost")]
public sealed record ReverseConstructionCost(long CostId, DateOnly? ReversalDate, string Reason) : ICommand<SavedConstruction>;

/// <summary>
/// Decontarea (MFI-INC, M2 3.5): ciorna de intrare cu cate o fisa pe linie, valorile repartizate dupa metoda din suma de decontat (lipsind, tot ramasul; la metoda
/// valorica, suma partilor), legata pe antetul investitiei (SETTLE_CIP). Peste ramas: 65106. Ciorna se valideaza ca orice intrare (nota „21x = 231.INV”).
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConstructionManage)]
[Audited("FixedAssets.Construction.Settle")]
public sealed record SettleConstruction(long ConstructionId, DateOnly DocumentDate, SettlementMethod Method, IReadOnlyList<ConstructionSettlementLineInput> Lines,
    decimal? Amount = null, bool CommissionImmediately = false, string? Notes = null, int? TransactionTypeId = null) : ICommand<SavedIntake>;

internal sealed class SaveConstructionValidator : AbstractValidator<SaveConstruction>
{
    public SaveConstructionValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithName("name").WithMessage("Denumirea investiției este obligatorie (cel mult 200 de caractere).");
        RuleFor(x => x.AssetGroupId).GreaterThan(0).WithName("assetGroupId").WithMessage("Alegeți grupa de investiții în curs.");
        RuleFor(x => x.ProjectId).GreaterThan(0).WithName("projectId").WithMessage("Alegeți proiectul investiției.");
        RuleFor(x => x.Budget).GreaterThanOrEqualTo(0m).When(x => x.Budget is not null).WithName("budget").WithMessage("Bugetul nu poate fi negativ.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class AddConstructionInterestValidator : AbstractValidator<AddConstructionInterest>
{
    public AddConstructionInterestValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithName("amount").WithMessage("Dobânda capitalizată este pozitivă.");
        RuleFor(x => x.CostCenterId).GreaterThan(0).When(x => x.CostCenterId is not null).WithName("costCenterId").WithMessage("Alegeți centrul de cost.");
        RuleFor(x => x.Description).MaximumLength(300).WithName("description").WithMessage("Descrierea are cel mult 300 de caractere.");
    }
}

internal sealed class AddConstructionLaborValidator : AbstractValidator<AddConstructionLabor>
{
    public AddConstructionLaborValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithName("amount").WithMessage("Valoarea manoperei este pozitivă.");
        RuleFor(x => x.CostCenterId).GreaterThan(0).WithName("costCenterId").WithMessage("Alegeți centrul de cost (contul 722).");
        RuleFor(x => x.Description).MaximumLength(300).WithName("description").WithMessage("Descrierea are cel mult 300 de caractere.");
    }
}

internal sealed class AddInvoicesToConstructionValidator : AbstractValidator<AddInvoicesToConstruction>
{
    public AddInvoicesToConstructionValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o linie de investiție din coadă.");
        RuleFor(x => x.Lines).Must(l => l is null || l.Select(x => x.InvoiceLineId).Distinct().Count() == l.Count).WithName("lines")
            .WithMessage("O linie a facturii apare de două ori.");
        RuleForEach(x => x.Lines).ChildRules(l => l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea de adăugat este pozitivă."))
            .OverridePropertyName("lines");
    }
}

internal sealed class AddStockIssuesToConstructionValidator : AbstractValidator<AddStockIssuesToConstruction>
{
    public AddStockIssuesToConstructionValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o linie de bon de consum.");
        RuleFor(x => x.Lines).Must(l => l is null || l.Select(x => x.LineId).Distinct().Count() == l.Count).WithName("lines")
            .WithMessage("O linie a bonului apare de două ori.");
        RuleForEach(x => x.Lines).ChildRules(l => l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea de adăugat este pozitivă."))
            .OverridePropertyName("lines");
    }
}

internal sealed class ReverseConstructionCostValidator : AbstractValidator<ReverseConstructionCost>
{
    public ReverseConstructionCostValidator() =>
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
}

internal sealed class SettleConstructionValidator : AbstractValidator<SettleConstruction>
{
    public SettleConstructionValidator()
    {
        RuleFor(x => x.Method).IsInEnum().WithName("method").WithMessage("Alegeți metoda de repartizare.");
        RuleFor(x => x.Lines).NotEmpty().WithName("lines").WithMessage("Decontarea are cel puțin o fișă.");
        RuleFor(x => x.Lines).Must(l => l is null || l.Count <= 500).WithName("lines").WithMessage("O decontare are cel mult 500 de fișe.");
        RuleFor(x => x.Lines).Must(l => l is null || l.Sum(x => x.Share) == 100m).When(x => x.Method == SettlementMethod.Percent).WithName("lines")
            .WithMessage("Procentele fișelor însumează 100.");
        RuleFor(x => x.Amount).GreaterThan(0m).When(x => x.Amount is not null).WithName("amount").WithMessage("Suma de decontat este pozitivă.");
        RuleFor(x => x.Amount).Null().When(x => x.Method == SettlementMethod.Value).WithName("amount")
            .WithMessage("La repartizarea valorică suma decontată este totalul valorilor fișelor.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithMessage("Denumirea bunului este obligatorie (cel mult 200 de caractere).");
            l.RuleFor(x => x.Share).GreaterThan(0m).WithMessage("Partea fișei este pozitivă.");
            l.RuleFor(x => x.SerialNumber).MaximumLength(100).WithMessage("Seria are cel mult 100 de caractere.");
            l.RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("Observațiile au cel mult 1000 de caractere.");
        }).OverridePropertyName("lines");
    }
}
