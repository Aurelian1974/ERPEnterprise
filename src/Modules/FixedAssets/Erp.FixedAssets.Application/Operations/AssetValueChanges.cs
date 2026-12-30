using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Documentul de modificare a valorii (02.15 M4 3.2, MVM; ecranul m4-02; pasul M4.2 = modernizarea): ciorna cu fisele si sumele, validarea care scrie
// jurnalul, componentele noi si estimarile in SQL, apoi planul prospectiv din luna efectului (DepreciationPlanService) si MijlocFixModificat cu nota;
// stornarea numai a ultimei operatii (65490), anularea ciornei. Deprecierea, reevaluarea, estimarile si reclasificarea folosesc acelasi document in
// pasii M4.3-M4.6.

/// <summary>Felurile documentului (fa.AssetValueChange.ChangeKind), dupa comportamentul tranzactiei (M1 3.2).</summary>
public static class ValueChangeKinds
{
    public const string Improvement = "IMPROVEMENT";
    public const string Impairment = "IMPAIRMENT";
    public const string ImpairmentReversal = "IMPAIRMENT_REVERSAL";
    public const string Revaluation = "REVALUATION";
    public const string Estimate = "ESTIMATE";
    public const string Reclass = "RECLASS";

    /// <summary>Modernizarea din factura (MVM-MOD): sursa e linia de mijloc fix a facturii, consumata in ASSET_IN.</summary>
    public const string ImprovementFromInvoice = "ValueChange.ImprovementFromInvoice";

    /// <summary>Modernizarea manuala (MVM-MODM): din productia proprie sau, cu investitia aleasa, din investitia in curs (SETTLE_CIP).</summary>
    public const string ImprovementManual = "ValueChange.Improvement";

    /// <summary>Reevaluarea in masa (MVM-REVM, M4.5): felul REVALUATION, cu ciorna din filtru si importul raportului.</summary>
    public const string MassRevaluationBehavior = "ValueChange.MassRevaluation";

    public static string? Of(string behavior) => behavior switch
    {
        ImprovementFromInvoice or ImprovementManual => Improvement,
        "ValueChange.Impairment" => Impairment,
        "ValueChange.ImpairmentReversal" => ImpairmentReversal,
        "ValueChange.Revaluation" or MassRevaluationBehavior => Revaluation,
        "ValueChange.UsefulLife" => Estimate,
        "ValueChange.Reclassification" => Reclass,
        _ => null,
    };

    /// <summary>Felurile pe care le poate crea aceasta versiune (pasii M4 le adauga pe rand).</summary>
    public static bool IsAvailable(string kind) => kind is Improvement or Impairment or ImpairmentReversal or Revaluation or Estimate or Reclass;

    /// <summary>Felurile cu linia „valoarea din raport” (recuperabila sau justa), scrise prin WriteAppraisalAsync.</summary>
    public static bool IsAppraisal(string kind) => kind is Impairment or ImpairmentReversal or Revaluation;

    /// <summary>Felurile care cer documentul justificativ atasat (M4 2 regula 6; reevaluarea si estimarile se adauga cu pasii lor).</summary>
    public static bool NeedsJustification(string kind) => kind is Impairment or ImpairmentReversal or Revaluation;
}

/// <summary>Codurile de eroare ale documentului (M4 7).</summary>
public static class ValueChangeErrorCodes
{
    public const string SourceLineConsumed = "FA_SOURCE_LINE_CONSUMED";
    public const string JustificationRequired = "FA_JUSTIFICATION_REQUIRED";
}

/// <summary>Operatiile contabile ale modernizarii (OperationTypeCode pe AssetCost; C2 alege contrapartida, modelul MijlocFixModificat).</summary>
public static class ValueChangeOperations
{
    public const string ImprovementInvoice = "IMPROVEMENT_INVOICE";
    public const string ImprovementOwn = "IMPROVEMENT_OWN";
    public const string ImprovementConstruction = "IMPROVEMENT_CIP";

    /// <summary>Componenta deprecierii si a reluarii (M4.3); operatia e felul documentului (IMPAIRMENT, IMPAIRMENT_REVERSAL).</summary>
    public const string ImpairmentComponent = "AssetImpairment";

    /// <summary>Componenta reevaluarii (M4.4); operatiile REV_* (RevaluationCalculator.Components).</summary>
    public const string RevaluationComponent = "AssetRevaluation";

    /// <summary>Miscarea din jurnal care pune soldurile fisei in grupa noua (M4.6); nota foloseste componentele Reclass*In/Out.</summary>
    public const string ReclassIn = "RECLASS_IN";
}

/// <summary>
/// O linie: fisa, suma (la modernizare: valoarea; din factura o da linia facturii), durata ramasa noua in luni de la luna efectului (obligatorie la fisa
/// amortizata complet si la componenta), varianta componenta noua cu denumirea ei, linia de factura (MVM-MOD) si observatiile.
/// </summary>
public sealed record AssetValueChangeLineInput(long AssetId, decimal? Amount = null, short? RemainingLifeMonths = null, bool AsComponent = false,
    string? ComponentName = null, long? InvoiceId = null, long? InvoiceLineId = null, string? Notes = null, decimal? RecoverableValue = null,
    string? BookCode = null, int? NewDepreciationProfileId = null, decimal? NewSalvageValue = null, decimal? NewUnitsTotal = null, int? NewAssetGroupId = null,
    int? NewClassificationId = null, byte? ReclassCause = null, decimal? ReplacementCost = null);

public sealed record AssetValueChangeLineData(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    int AssetGroupId, byte ComponentPolicy, string? BookCode, decimal? Amount, short? RemainingLifeMonths, bool AsComponent, string? ComponentName,
    long? ComponentAssetId, string? ComponentInventoryNumber, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, int? NewAssetGroupId,
    int? NewDepreciationProfileId, decimal? NewSalvageValue, decimal? NewUnitsTotal, string? Notes, decimal? RecoverableValue, int? NewClassificationId = null,
    int? OldAssetGroupId = null, byte? ReclassCause = null, decimal? TaxPriorYearsDifference = null, decimal? ReplacementCost = null);

/// <summary>
/// Un regim al unei fise din document (si al componentelor create): valorile si durata curente, lunile ramase si sumele documentului (documentul se
/// citeste numai cu dreptul de a vedea valorile).
/// </summary>
public sealed record AssetValueChangeBookData(long AssetId, string BookCode, short UsefulLifeMonths, int RemainingMonths, decimal GrossValue,
    decimal AccumulatedDepreciation, decimal Impairment, decimal NetValue, decimal RevaluationReserve, decimal DocumentGrossDelta,
    decimal DocumentImpairmentDelta, decimal DocumentDepreciationDelta, decimal DocumentReserveDelta);

/// <summary>Documentul de modificare a valorii (m4-02 - m4-05). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.</summary>
public sealed record AssetValueChangeData(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string ChangeKind, string? Number,
    DateOnly DocumentDate, DateOnly EffectiveMonth, int? ReasonId, string? ReasonName, long? ConstructionId, string? ConstructionName, byte Status,
    string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy,
    IReadOnlyList<AssetValueChangeLineData> Lines, IReadOnlyList<AssetValueChangeBookData> Books, byte[] RowVersion);

public sealed record AssetValueChangeListItemDto(long Id, string? Number, DateOnly DocumentDate, DateOnly EffectiveMonth, string TransactionCode,
    string ChangeKind, byte Status, string? ReasonName, int AssetCount, string? Amount);

public sealed record SavedAssetValueChange(long Id, byte[] RowVersion);

public sealed record ValueChangeLineRecord(short LineNumber, long AssetId, string? BookCode, decimal? Amount, short? RemainingLifeMonths, bool AsComponent,
    string? ComponentName, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, int? NewAssetGroupId, int? NewDepreciationProfileId,
    decimal? NewSalvageValue, decimal? NewUnitsTotal, string? Notes, decimal? RecoverableValue = null, int? NewClassificationId = null,
    byte? ReclassCause = null, decimal? ReplacementCost = null);

public sealed record AssetValueChangeRecord(long? Id, int CompanyId, int TransactionTypeId, string ChangeKind, DateOnly DocumentDate, DateOnly EffectiveMonth,
    int? ReasonId, long? ConstructionId, string? Notes, IReadOnlyList<ValueChangeLineRecord> Lines, byte[]? RowVersion);

/// <summary>O linie validata: fisa contata pe BOOK (componenta, daca s-a creat), grupa, centrul de cost curent, sursa si suma.</summary>
public sealed record ValueChangeEffectLine(long LineId, short LineNumber, long AssetId, long? ComponentAssetId, string InventoryNumber, int AssetGroupId,
    int? CostCenterId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, decimal? Amount, int? OldAssetGroupId = null);

/// <summary>Sumele documentului din jurnal pe linie, fisa, regim si tip de miscare.</summary>
public sealed record ValueChangeEffectBook(long LineId, long AssetId, string BookCode, string MovementType, decimal GrossDelta, decimal DepreciationDelta,
    decimal ImpairmentDelta, decimal ReserveDelta);

public sealed record PostedValueChange(IReadOnlyList<ValueChangeEffectLine> Lines, IReadOnlyList<ValueChangeEffectBook> Books, byte[] RowVersion);

/// <summary>
/// Portul documentului (fa.usp_AssetValueChange_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65401 starea fisei, 65402 luna amortizata, 65405
/// starea documentului, 65406 date invalide, 65410 suma, 65412 durata noua, 65440 durata fiscala, 65490 nu e ultima operatie.
/// </summary>
public interface IAssetValueChangeStore
{
    Task<IReadOnlyList<AssetValueChangeListItemDto>> ListAsync(int companyId, string? changeKind, byte? status, DateOnly? from, DateOnly? to,
        CancellationToken ct);

    Task<AssetValueChangeData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedAssetValueChange> SaveAsync(AssetValueChangeRecord record, int userId, CancellationToken ct);

    Task<PostedValueChange> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct,
        IReadOnlyList<RevaluationBookDelta>? deltas = null);

    /// <summary>
    /// Metoda firmei si soldurile regimurilor reevaluate (M4.4), inainte de validare (65406 daca o linie nu are valoarea justa); preview = true le sare
    /// (previzualizarea reevaluarii in masa, M4.5).
    /// </summary>
    Task<(byte Method, IReadOnlyList<RevaluationInputRow> Rows)> RevaluationInputsAsync(int companyId, long id, CancellationToken ct, bool preview = false);

    /// <summary>Fisele filtrului reevaluarii in masa (M4.5): grupa, locul si gestiunea din amplasarea curenta.</summary>
    Task<IReadOnlyList<RevaluationCandidate>> RevaluationCandidatesAsync(int companyId, int? assetGroupId, int? locationId, int? custodyId,
        string? classificationCode, CancellationToken ct);

    Task<PostedValueChange> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason, CancellationToken ct);

    Task<SavedAssetValueChange> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetValueChanges(string? ChangeKind = null, byte? Status = null, DateOnly? DateFrom = null, DateOnly? DateTo = null)
    : IQuery<IReadOnlyList<AssetValueChangeListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetValueChange(long Id) : IQuery<AssetValueChangeDto>;

/// <summary>
/// Ciorna noua; luna efectului lipsind = luna urmatoare datei documentului (M4 3.2). Reluarea deprecierii (MVM-DEPR) cere deprecierea validata din care
/// pleaca (ImpairmentId); fiecare linie se leaga de linia aceleiasi fise din ea.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ValueChangeCreate)]
[Audited("FixedAssets.AssetValueChange.Create")]
public sealed record CreateAssetValueChange(int TransactionTypeId, DateOnly DocumentDate, DateOnly? EffectiveMonth, int? ReasonId, long? ConstructionId,
    string? Notes, IReadOnlyList<AssetValueChangeLineInput> Lines, long? ImpairmentId = null) : ICommand<SavedAssetValueChange>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ValueChangeCreate)]
[Audited("FixedAssets.AssetValueChange.Save")]
public sealed record SaveAssetValueChange(long Id, DateOnly DocumentDate, DateOnly? EffectiveMonth, int? ReasonId, long? ConstructionId, string? Notes,
    IReadOnlyList<AssetValueChangeLineInput> Lines, byte[] RowVersion) : ICommand<SavedAssetValueChange>;

/// <summary>Valideaza documentul: jurnalul si estimarile (SQL), legaturile, planul din luna efectului, MijlocFixModificat cu nota.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ValueChangeValidate)]
[Audited("FixedAssets.AssetValueChange.Validate")]
public sealed record ValidateAssetValueChange(long Id, byte[] RowVersion) : ICommand<SavedAssetValueChange>;

/// <summary>Storneaza documentul validat, numai daca e ultima operatie pe fise (65490).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.OperationReverse)]
[Audited("FixedAssets.AssetValueChange.Reverse")]
public sealed record ReverseAssetValueChange(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedAssetValueChange>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ValueChangeCreate)]
[Audited("FixedAssets.AssetValueChange.Cancel")]
public sealed record CancelAssetValueChange(long Id, byte[] RowVersion) : ICommand<SavedAssetValueChange>;

/// <summary>
/// Cheia din DefaultsJson a tranzactiei care cere documentul justificativ atasat (M4 2 regula 6, 65430): lipsind, e ceruta; numai
/// „requireJustification”: false o opreste.
/// </summary>
public static class ValueChangeDefaults
{
    public const string RequireJustification = "requireJustification";

    public static bool RequiresJustification(string? defaultsJson)
    {
        if (string.IsNullOrWhiteSpace(defaultsJson))
        {
            return true;
        }

        using var document = System.Text.Json.JsonDocument.Parse(defaultsJson);
        return !(document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
            && document.RootElement.TryGetProperty(RequireJustification, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.False);
    }
}

internal static class ValueChangeRules
{
    public static void Header<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<AssetValueChangeLineInput>>> lines)
    {
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o fișă.");
        validator.RuleFor(lines).Must(l => l is null || l.Count() <= 1000).WithName("lines").WithMessage("Un document are cel mult 1000 de linii.");
        validator.RuleForEach(lines).ChildRules(l =>
        {
            l.RuleFor(x => x.AssetId).GreaterThan(0).WithMessage("Alegeți fișa.");
            l.RuleFor(x => x.RemainingLifeMonths).InclusiveBetween((short)1, (short)1200).When(x => x.RemainingLifeMonths is not null)
                .WithMessage("Durata rămasă este între 1 și 1200 de luni.");
            l.RuleFor(x => x.ComponentName).MaximumLength(200).WithMessage("Denumirea componentei are cel mult 200 de caractere.");
            l.RuleFor(x => x.Notes).MaximumLength(400).WithMessage("Observațiile liniei au cel mult 400 de caractere.");
            l.RuleFor(x => x.RecoverableValue).GreaterThanOrEqualTo(0m).When(x => x.RecoverableValue is not null)
                .WithMessage("Valoarea recuperabilă nu poate fi negativă.");
            l.RuleFor(x => x.ReplacementCost).Must((x, v) => v is null || (v > 0m && x.RecoverableValue is not null && v >= x.RecoverableValue))
                .WithMessage("Costul de înlocuire din raport este pozitiv și cel puțin egal cu valoarea justă.");
            l.RuleFor(x => x.ReclassCause).InclusiveBetween((byte)1, (byte)2).When(x => x.ReclassCause is not null)
                .WithMessage("Cauza reclasificării este reclasificarea sau corectarea încadrării.");
        }).OverridePropertyName("lines");
    }

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Documentul nu există în firma curentă.");

    public static ErpException Invalid(string message) => new(ErpErrorKind.Validation, OperationErrorCodes.Invalid, message);

    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Luna efectului implicita: luna urmatoare datei documentului (M4 3.2).</summary>
    public static DateOnly EffectiveMonth(DateOnly documentDate, DateOnly? effective) =>
        effective is { } e ? new DateOnly(e.Year, e.Month, 1) : new DateOnly(documentDate.Year, documentDate.Month, 1).AddMonths(1);

    public static DocumentRef Ref(long id) => new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.AssetValueChange, id);
}

internal sealed class CreateAssetValueChangeValidator : AbstractValidator<CreateAssetValueChange>
{
    public CreateAssetValueChangeValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        ValueChangeRules.Header(this, x => x.Notes, x => x.Lines);
    }
}

internal sealed class SaveAssetValueChangeValidator : AbstractValidator<SaveAssetValueChange>
{
    public SaveAssetValueChangeValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        ValueChangeRules.Header(this, x => x.Notes, x => x.Lines);
    }
}

internal sealed class ReverseAssetValueChangeValidator : AbstractValidator<ReverseAssetValueChange>
{
    public ReverseAssetValueChangeValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

/// <summary>
/// Blocul de contare al modernizarii (C2 3.1; modelul MijlocFixModificat): AssetCost pe fiecare linie, pe fisa contata pe BOOK (componenta sau fisa),
/// cu grupa ei („21x”) si operatia sursei: IMPROVEMENT_INVOICE („= 231.PRL”), IMPROVEMENT_OWN („= 722”) sau IMPROVEMENT_CIP, cand creditul e componenta
/// ConstructionCost cu grupa si proiectul investitiei („= 231.INV”). La stornare sumele au semn opus.
/// </summary>
public static class ValueChangeAccounting
{
    public static AccountingPayload? Build(AssetValueChangeData document, PostedValueChange posted, string behavior, SettledConstruction? construction,
        DateOnly date, bool reversal)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(posted);
        if (document.ChangeKind is ValueChangeKinds.Impairment or ValueChangeKinds.ImpairmentReversal)
        {
            return Impairment(document, posted, date, reversal);
        }

        if (document.ChangeKind == ValueChangeKinds.Revaluation)
        {
            return Revaluation(document, posted, date, reversal);
        }

        if (document.ChangeKind == ValueChangeKinds.Reclass)
        {
            return Reclassification(document, posted, date, reversal);
        }

        if (document.ChangeKind != ValueChangeKinds.Improvement)
        {
            return null;
        }

        var operation = behavior == ValueChangeKinds.ImprovementFromInvoice ? ValueChangeOperations.ImprovementInvoice
            : construction is not null ? ValueChangeOperations.ImprovementConstruction : ValueChangeOperations.ImprovementOwn;
        var sign = reversal ? -1m : 1m;
        var components = new List<AccountingComponent>();
        foreach (var line in posted.Lines)
        {
            var target = line.ComponentAssetId ?? line.AssetId;
            var amount = posted.Books.Where(b => b.LineId == line.LineId && b.AssetId == target && b.BookCode == AssetBooks.Book).Sum(b => b.GrossDelta) * sign;
            if (amount == 0m)
            {
                continue;
            }

            var reference = line.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            components.Add(new AccountingComponent("AssetCost", amount, amount)
            {
                AssetGroupId = line.AssetGroupId, AssetId = target, InventoryNumber = line.InventoryNumber, OperationTypeCode = operation,
                CostCenterId = line.CostCenterId, SourceLineRef = reference,
            });
            if (construction is not null)
            {
                components.Add(new AccountingComponent("ConstructionCost", amount, amount)
                {
                    AssetGroupId = construction.AssetGroupId, ProjectId = construction.ProjectId, OperationTypeCode = operation, AssetId = target,
                    InventoryNumber = line.InventoryNumber, SourceLineRef = reference,
                });
            }
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetValueChange, document.Number, reversal ? date : document.DocumentDate,
                reversal ? date : document.DocumentDate, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = document.Id, IsReversal = reversal, ReversedDocumentId = reversal ? document.Id : null,
            };
    }

    /// <summary>
    /// Deprecierea si reluarea (M4.3; C2, modelul MijlocFixModificat): AssetImpairment pe fiecare linie, cu suma de pe BOOK, grupa („29xx”), fisa si
    /// centrul de cost, si operatia IMPAIRMENT („6813 = 29xx”) sau IMPAIRMENT_REVERSAL („29xx = 7813”). La stornare sumele au semn opus.
    /// </summary>
    private static AccountingPayload? Impairment(AssetValueChangeData document, PostedValueChange posted, DateOnly date, bool reversal)
    {
        var sign = (reversal ? -1m : 1m) * (document.ChangeKind == ValueChangeKinds.Impairment ? 1m : -1m);
        var components = new List<AccountingComponent>();
        foreach (var line in posted.Lines)
        {
            var amount = posted.Books.Where(b => b.LineId == line.LineId && b.BookCode == AssetBooks.Book).Sum(b => b.ImpairmentDelta) * sign;
            if (amount == 0m)
            {
                continue;
            }

            components.Add(new AccountingComponent(ValueChangeOperations.ImpairmentComponent, amount, amount)
            {
                AssetGroupId = line.AssetGroupId, AssetId = line.AssetId, InventoryNumber = line.InventoryNumber, OperationTypeCode = document.ChangeKind,
                CostCenterId = line.CostCenterId, SourceLineRef = line.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetValueChange, document.Number, reversal ? date : document.DocumentDate,
                reversal ? date : document.DocumentDate, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = document.Id, IsReversal = reversal, ReversedDocumentId = reversal ? document.Id : null,
            };
    }

    /// <summary>Reevaluarea (M4.4): componentele AssetRevaluation ale fiecarei linii, din efectul pe BOOK (RevaluationCalculator.Components).</summary>
    private static AccountingPayload? Revaluation(AssetValueChangeData document, PostedValueChange posted, DateOnly date, bool reversal)
    {
        var components = new List<AccountingComponent>();
        foreach (var line in posted.Lines)
        {
            var books = posted.Books.Where(b => b.LineId == line.LineId && b.BookCode == AssetBooks.Book && b.MovementType == ValueChangeKinds.Revaluation).ToList();
            var delta = new RevaluationBookDelta(line.LineId, AssetBooks.Book, books.Sum(b => b.GrossDelta), books.Sum(b => b.DepreciationDelta),
                books.Sum(b => b.ImpairmentDelta), books.Sum(b => b.ReserveDelta));
            components.AddRange(RevaluationCalculator.Components(delta, line.AssetGroupId, line.AssetId, line.InventoryNumber, line.CostCenterId, reversal));
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetValueChange, document.Number, reversal ? date : document.DocumentDate,
                reversal ? date : document.DocumentDate, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = document.Id, IsReversal = reversal, ReversedDocumentId = reversal ? document.Id : null,
            };
    }

    /// <summary>
    /// Reclasificarea (M4.6): soldurile BOOK ale fisei (RECLASS_IN) trec din conturile grupei vechi in cele ale grupei noi: „21x nou = 21x vechi”,
    /// „28xx vechi = 28xx nou”, „29xx vechi = 29xx nou”, „105 vechi = 105 nou”; componentele ...In au grupa noua, ...Out grupa veche.
    /// </summary>
    private static AccountingPayload? Reclassification(AssetValueChangeData document, PostedValueChange posted, DateOnly date, bool reversal)
    {
        var sign = reversal ? -1m : 1m;
        var components = new List<AccountingComponent>();
        foreach (var line in posted.Lines.Where(l => l.OldAssetGroupId is not null))
        {
            var moved = posted.Books.Where(b => b.LineId == line.LineId && b.BookCode == AssetBooks.Book && b.MovementType == ValueChangeOperations.ReclassIn).ToList();
            void Pair(string kind, decimal amount)
            {
                if (amount == 0m)
                {
                    return;
                }

                foreach (var (suffix, group) in new[] { ("In", line.AssetGroupId), ("Out", line.OldAssetGroupId!.Value) })
                {
                    components.Add(new AccountingComponent("Reclass" + kind + suffix, sign * amount, sign * amount)
                    {
                        AssetGroupId = group, AssetId = line.AssetId, InventoryNumber = line.InventoryNumber, CostCenterId = line.CostCenterId,
                        SourceLineRef = line.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    });
                }
            }

            Pair("Gross", moved.Sum(b => b.GrossDelta));
            Pair("Depreciation", moved.Sum(b => b.DepreciationDelta));
            Pair("Impairment", moved.Sum(b => b.ImpairmentDelta));
            Pair("Reserve", moved.Sum(b => b.ReserveDelta));
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetValueChange, document.Number, reversal ? date : document.DocumentDate,
                reversal ? date : document.DocumentDate, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = document.Id, IsReversal = reversal, ReversedDocumentId = reversal ? document.Id : null,
            };
    }

    /// <summary>Efectele pe fisa si regim pentru eveniment (cu semn opus la stornare).</summary>
    public static List<AssetValueDelta> Deltas(PostedValueChange posted, IReadOnlyDictionary<long, string> numbers, bool reversal)
    {
        ArgumentNullException.ThrowIfNull(posted);
        ArgumentNullException.ThrowIfNull(numbers);
        var sign = reversal ? -1m : 1m;
        return [.. posted.Books
            .GroupBy(b => (b.AssetId, b.BookCode, b.MovementType))
            .Select(g => new AssetValueDelta(g.Key.AssetId, numbers.GetValueOrDefault(g.Key.AssetId, string.Empty), g.Key.BookCode, g.Key.MovementType,
                g.Sum(b => b.GrossDelta) * sign, g.Sum(b => b.DepreciationDelta) * sign, g.Sum(b => b.ImpairmentDelta) * sign, g.Sum(b => b.ReserveDelta) * sign))];
    }
}

internal sealed class AssetValueChangeQueryHandlers(IAssetValueChangeStore store, ICurrentContext context)
    : IQueryHandler<GetAssetValueChanges, IReadOnlyList<AssetValueChangeListItemDto>>, IQueryHandler<GetAssetValueChange, AssetValueChangeDto>
{
    public Task<IReadOnlyList<AssetValueChangeListItemDto>> Handle(GetAssetValueChanges request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.ChangeKind, request.Status, request.DateFrom, request.DateTo, cancellationToken);

    public async Task<AssetValueChangeDto> Handle(GetAssetValueChange request, CancellationToken cancellationToken) =>
        (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound()).ToDto();
}

internal sealed class AssetValueChangeCommandHandlers(IAssetValueChangeStore store, ITransactionTypeService transactions, INumberSeriesService numbers,
    OperationPeriodGuard periods, IDocumentLinkService links, IAssetPurchaseLineReader purchases, IConstructionStore constructions,
    DepreciationPlanService plans, IAttachmentStore attachments, IPrecisionService precision, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<CreateAssetValueChange, SavedAssetValueChange>, ICommandHandler<SaveAssetValueChange, SavedAssetValueChange>,
    ICommandHandler<ValidateAssetValueChange, SavedAssetValueChange>, ICommandHandler<ReverseAssetValueChange, SavedAssetValueChange>,
    ICommandHandler<CancelAssetValueChange, SavedAssetValueChange>
{
    public async Task<SavedAssetValueChange> Handle(CreateAssetValueChange request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        var kind = tx.DocumentType == FixedAssetDocumentTypes.AssetValueChange ? ValueChangeKinds.Of(tx.Behavior) : null;
        if (kind is null)
        {
            throw ValueChangeRules.Invalid($"Tranzacția {tx.Code} nu creează un document de modificare a valorii.");
        }

        if (!ValueChangeKinds.IsAvailable(kind))
        {
            throw ValueChangeRules.Invalid($"Tranzacția {tx.Code} nu este încă disponibilă în această versiune.");
        }

        var saved = kind is ValueChangeKinds.Estimate or ValueChangeKinds.Reclass
            ? await WriteEstimateAsync(null, tx, kind, request.DocumentDate, request.EffectiveMonth, request.ReasonId, request.Notes, request.Lines, null,
                cancellationToken).ConfigureAwait(false)
            : ValueChangeKinds.IsAppraisal(kind)
            ? await WriteAppraisalAsync(null, tx, kind, request.DocumentDate, request.EffectiveMonth, request.ReasonId, request.ConstructionId, request.Notes,
                request.Lines, request.ImpairmentId, null, cancellationToken).ConfigureAwait(false)
            : await WriteAsync(null, tx, kind, request.DocumentDate, request.EffectiveMonth, request.ReasonId, request.ConstructionId, request.Notes,
                request.Lines, null, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", saved.Id, new { tx.Code, request.DocumentDate, Assets = request.Lines.Count });
        return saved;
    }

    public async Task<SavedAssetValueChange> Handle(SaveAssetValueChange request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        var tx = await transactions.GetAsync(document.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var saved = document.ChangeKind is ValueChangeKinds.Estimate or ValueChangeKinds.Reclass
            ? await WriteEstimateAsync(document.Id, tx, document.ChangeKind, request.DocumentDate, request.EffectiveMonth, request.ReasonId, request.Notes,
                request.Lines, request.RowVersion, cancellationToken).ConfigureAwait(false)
            : ValueChangeKinds.IsAppraisal(document.ChangeKind)
            ? await WriteAppraisalAsync(document.Id, tx, document.ChangeKind, request.DocumentDate, request.EffectiveMonth, request.ReasonId,
                request.ConstructionId, request.Notes, request.Lines, document.Lines.FirstOrDefault(l => l.SourceDocumentId is not null)?.SourceDocumentId,
                request.RowVersion, cancellationToken).ConfigureAwait(false)
            : await WriteAsync(document.Id, tx, document.ChangeKind, request.DocumentDate, request.EffectiveMonth, request.ReasonId,
                request.ConstructionId, request.Notes, request.Lines, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", saved.Id, new { request.DocumentDate, Assets = request.Lines.Count });
        return saved;
    }

    /// <summary>
    /// Scrie ciorna si legaturile ei (setul complet): din factura, linia intreaga a facturii in ASSET_IN, cu valoarea ei; manual, cu investitia aleasa,
    /// suma liniilor in SETTLE_CIP. O linie deja preluata (de alta modernizare sau intrare) da 65411.
    /// </summary>
    private async Task<SavedAssetValueChange> WriteAsync(long? id, TransactionTypeDto tx, string kind, DateOnly documentDate, DateOnly? effective,
        int? reasonId, long? constructionId, string? notes, IReadOnlyList<AssetValueChangeLineInput> inputs, byte[]? rowVersion, CancellationToken ct)
    {
        var fromInvoice = tx.Behavior == ValueChangeKinds.ImprovementFromInvoice;
        if (fromInvoice && constructionId is not null)
        {
            throw ValueChangeRules.Invalid("Modernizarea din factură nu decontează o investiție în curs.");
        }

        var purchaseLines = new Dictionary<long, AssetPurchaseLineDto>();
        if (fromInvoice)
        {
            if (inputs.Any(l => l.InvoiceId is null || l.InvoiceLineId is null))
            {
                throw ValueChangeRules.Invalid("Alegeți linia facturii pentru fiecare modernizare.");
            }

            // Facturile se blocheaza inaintea citirii valorilor: o nota de credit validata intre timp pe aceeasi linie ar schimba valoarea de preluat (R214).
            await links.LockSourcesAsync(inputs.Select(l => (FixedAssetBehaviors.SupplierInvoice, l.InvoiceId!.Value)), ct).ConfigureAwait(false);
            purchaseLines = (await purchases.ListAsync(context.CompanyId, [.. inputs.Select(l => l.InvoiceLineId!.Value).Distinct()], ct).ConfigureAwait(false))
                .ToDictionary(l => l.LineId);
            if (inputs.Any(l => !purchaseLines.TryGetValue(l.InvoiceLineId!.Value, out var line) || line.InvoiceId != l.InvoiceId
                || line.NonStockAssetKind != 1))
            {
                throw ValueChangeRules.Invalid("Linia aleasă nu este o linie de mijloc fix a unei facturi validate (coada „Imobilizări de preluat”).");
            }
        }
        else if (inputs.Any(l => l.InvoiceLineId is not null))
        {
            throw ValueChangeRules.Invalid("Modernizarea manuală nu are linie de factură; folosiți modernizarea din factură.");
        }

        var lines = inputs.Select((l, i) =>
        {
            var source = fromInvoice ? purchaseLines[l.InvoiceLineId!.Value] : null;
            return new ValueChangeLineRecord((short)(i + 1), l.AssetId, null, source?.ValueRon ?? l.Amount, l.RemainingLifeMonths, l.AsComponent,
                l.AsComponent ? ValueChangeRules.Text(l.ComponentName) : null, source is null ? null : FixedAssetBehaviors.SupplierInvoice, source?.InvoiceId,
                source?.LineId, null, null, null, null, ValueChangeRules.Text(l.Notes));
        }).ToList();

        await EnsureAvailableAsync(id, lines, purchaseLines, constructionId, ct).ConfigureAwait(false);
        var saved = await store.SaveAsync(new AssetValueChangeRecord(id, context.CompanyId, tx.Id, kind, documentDate,
            ValueChangeRules.EffectiveMonth(documentDate, effective), reasonId, constructionId, ValueChangeRules.Text(notes), lines, rowVersion),
            context.UserId, ct).ConfigureAwait(false);
        var draft = await store.GetAsync(context.CompanyId, saved.Id, ct).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        var requests = new List<LinkRequest>();
        foreach (var line in draft.Lines)
        {
            if (line.SourceLineId is { } sourceLineId && purchaseLines.TryGetValue(sourceLineId, out var purchase))
            {
                requests.Add(new LinkRequest(PendingLines.Key(purchase), line.Id, purchase.QtyBase, null, null));
            }
            else if (constructionId is { } cip)
            {
                requests.Add(new LinkRequest(ConstructionWorkflow.SettleKey(cip), line.Id, null, line.Amount, null));
            }
        }

        try
        {
            await links.ConsumeAsync(context.CompanyId, ValueChangeRules.Ref(saved.Id), tx.Id, requests, LinkState.Draft, ct).ConfigureAwait(false);
        }
        catch (ErpException ex) when (ex.Code == DocumentLinkErrorCodes.LinkQtyExceeded)
        {
            if (fromInvoice)
            {
                throw ErpException.Conflict(ValueChangeErrorCodes.SourceLineConsumed, "Linia facturii a fost deja preluată (ca modernizare sau ca fișă nouă).");
            }

            var available = (await links.GetAvailableAsync([ConstructionWorkflow.SettleKey(constructionId!.Value)], ct).ConfigureAwait(false))
                .Sum(a => a.Available);
            throw ConstructionWorkflow.Oversettled(available);
        }

        return new SavedAssetValueChange(saved.Id, draft.RowVersion);
    }

    /// <summary>
    /// Ciorna deprecierii, a reluarii (M4.3) sau a reevaluarii (M4.4): pe linie valoarea din raport (recuperabila sau justa) sau suma; reluarea se
    /// leaga de linia aceleiasi fise din deprecierea validata aleasa (fara legaturi in Nucleu: limita e verificata la validare, 65421); reevaluarea
    /// poate avea durata ramasa noua.
    /// </summary>
    private async Task<SavedAssetValueChange> WriteAppraisalAsync(long? id, TransactionTypeDto tx, string kind, DateOnly documentDate, DateOnly? effective,
        int? reasonId, long? constructionId, string? notes, IReadOnlyList<AssetValueChangeLineInput> inputs, long? impairmentId, byte[]? rowVersion,
        CancellationToken ct)
    {
        if (constructionId is not null || inputs.Any(l => l.InvoiceLineId is not null || l.AsComponent))
        {
            throw ValueChangeRules.Invalid("Deprecierea și reevaluarea nu au factură, investiție sau componentă.");
        }

        var sources = new Dictionary<long, long>();
        if (kind == ValueChangeKinds.ImpairmentReversal)
        {
            var source = impairmentId is { } sourceId ? await store.GetAsync(context.CompanyId, sourceId, ct).ConfigureAwait(false) : null;
            if (source is null || source.ChangeKind != ValueChangeKinds.Impairment || source.Status != 3)
            {
                throw ValueChangeRules.Invalid("Reluarea pleacă dintr-o depreciere validată a firmei.");
            }

            foreach (var line in source.Lines)
            {
                sources.TryAdd(line.AssetId, line.Id);
            }

            if (inputs.FirstOrDefault(l => !sources.ContainsKey(l.AssetId)) is { } missing)
            {
                throw ValueChangeRules.Invalid($"Fișa aleasă (Id {missing.AssetId}) nu este în deprecierea din care pleacă reluarea.");
            }
        }

        var lines = inputs.Select((l, i) => new ValueChangeLineRecord((short)(i + 1), l.AssetId, null, l.Amount,
            kind == ValueChangeKinds.Revaluation ? l.RemainingLifeMonths : null, false, null,
            sources.Count == 0 ? null : FixedAssetDocumentTypes.AssetValueChange, sources.Count == 0 ? null : impairmentId,
            sources.TryGetValue(l.AssetId, out var sourceLine) ? sourceLine : null, null, null, null, null, ValueChangeRules.Text(l.Notes),
            l.RecoverableValue, ReplacementCost: l.ReplacementCost)).ToList();
        return await store.SaveAsync(new AssetValueChangeRecord(id, context.CompanyId, tx.Id, kind, documentDate,
            ValueChangeRules.EffectiveMonth(documentDate, effective), reasonId, null, ValueChangeRules.Text(notes), lines, rowVersion),
            context.UserId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Ciorna schimbarii estimarilor sau a reclasificarii (M4.6): pe linie regimul si estimarile noi, respectiv grupa si clasa noua; regulile sunt in
    /// fa.usp_AssetValueChange_Save (65401, 65406, 65450).
    /// </summary>
    private async Task<SavedAssetValueChange> WriteEstimateAsync(long? id, TransactionTypeDto tx, string kind, DateOnly documentDate, DateOnly? effective,
        int? reasonId, string? notes, IReadOnlyList<AssetValueChangeLineInput> inputs, byte[]? rowVersion, CancellationToken ct)
    {
        if (inputs.Any(l => l.InvoiceLineId is not null || l.AsComponent || l.Amount is not null || l.RecoverableValue is not null))
        {
            throw ValueChangeRules.Invalid("Schimbarea estimărilor și reclasificarea nu au sumă, factură sau componentă.");
        }

        var estimate = kind == ValueChangeKinds.Estimate;
        var lines = inputs.Select((l, i) => new ValueChangeLineRecord((short)(i + 1), l.AssetId, estimate ? ValueChangeRules.Text(l.BookCode) : null, null,
            l.RemainingLifeMonths, false, null, null, null, null, estimate ? null : l.NewAssetGroupId,
            estimate ? l.NewDepreciationProfileId : null, estimate ? l.NewSalvageValue : null, estimate ? l.NewUnitsTotal : null, ValueChangeRules.Text(l.Notes),
            null, estimate ? null : l.NewClassificationId, estimate ? null : l.ReclassCause)).ToList();
        return await store.SaveAsync(new AssetValueChangeRecord(id, context.CompanyId, tx.Id, kind, documentDate,
            ValueChangeRules.EffectiveMonth(documentDate, effective), reasonId, null, ValueChangeRules.Text(notes), lines, rowVersion),
            context.UserId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Disponibilul surselor inainte de scriere (ciorna proprie rezerva deja ce a luat): linia facturii intreaga, altfel 65411; ramasul investitiei,
    /// altfel FA_CONSTRUCTION_OVERSETTLED.
    /// </summary>
    private async Task EnsureAvailableAsync(long? id, IReadOnlyList<ValueChangeLineRecord> lines, IReadOnlyDictionary<long, AssetPurchaseLineDto> purchaseLines,
        long? constructionId, CancellationToken ct)
    {
        var own = id is { } existing ? await store.GetAsync(context.CompanyId, existing, ct).ConfigureAwait(false) : null;
        var ownLines = own?.Lines.Where(l => l.SourceLineId is not null).Select(l => l.SourceLineId!.Value).ToHashSet() ?? [];
        var picked = lines.Where(l => l.SourceLineId is { } s && !ownLines.Contains(s)).Select(l => purchaseLines[l.SourceLineId!.Value]).ToList();
        if (picked.Count > 0)
        {
            var available = await links.GetAvailableAsync([.. picked.Select(PendingLines.Key)], ct).ConfigureAwait(false);
            if (picked.Any(p => (available.FirstOrDefault(a => a.Line.LineId == p.LineId)?.Available ?? 0m) < p.QtyBase))
            {
                throw ErpException.Conflict(ValueChangeErrorCodes.SourceLineConsumed, "Linia facturii a fost deja preluată (ca modernizare sau ca fișă nouă).");
            }
        }

        if (constructionId is { } cip)
        {
            var reserved = own?.ConstructionId == cip ? own.Lines.Sum(l => l.Amount ?? 0m) : 0m;
            var remaining = (await links.GetAvailableAsync([ConstructionWorkflow.SettleKey(cip)], ct).ConfigureAwait(false)).Sum(a => a.Available) + reserved;
            if (lines.Sum(l => l.Amount ?? 0m) > remaining)
            {
                throw ConstructionWorkflow.Oversettled(remaining);
            }
        }
    }

    public async Task<SavedAssetValueChange> Handle(ValidateAssetValueChange request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        await EnsureJustifiedAsync(document, cancellationToken).ConfigureAwait(false);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetValueChange, document.DocumentDate, cancellationToken)
            .ConfigureAwait(false);
        var deltas = document.ChangeKind == ValueChangeKinds.Revaluation ? await RevaluationAsync(document.Id, cancellationToken).ConfigureAwait(false) : null;
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, number.Formatted, cancellationToken,
            deltas).ConfigureAwait(false);
        await links.ActivateAsync(ValueChangeRules.Ref(document.Id), cancellationToken).ConfigureAwait(false);
        var construction = await ConstructionAsync(document, cancellationToken).ConfigureAwait(false);
        await PlanAsync(document, posted, cancellationToken).ConfigureAwait(false);
        var validated = document with { Number = number.Formatted };
        await EnqueueAsync(validated, posted, construction, document.DocumentDate, reversal: false, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", document.Id, new { Validated = true, document.ChangeKind, document.EffectiveMonth, Lines = posted.Lines.Count });
        return new SavedAssetValueChange(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetValueChange> Handle(ReverseAssetValueChange request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        // Linia facturii redevine de preluat; investitia isi recapata ramasul.
        await links.DeactivateAsync(ValueChangeRules.Ref(document.Id), cancellationToken).ConfigureAwait(false);
        var construction = await ConstructionAsync(document, cancellationToken).ConfigureAwait(false);
        await PlanAsync(document, posted, cancellationToken).ConfigureAwait(false);
        await EnqueueAsync(document, posted, construction, date, reversal: true, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedAssetValueChange(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetValueChange> Handle(CancelAssetValueChange request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(ValueChangeRules.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", request.Id, new { Cancelled = true });
        return saved;
    }

    /// <summary>Efectul reevaluarii pe fiecare regim (calculatorul, cu rotunjirea firmei).</summary>
    private async Task<IReadOnlyList<RevaluationBookDelta>> RevaluationAsync(long id, CancellationToken ct)
    {
        var (method, rows) = await store.RevaluationInputsAsync(context.CompanyId, id, ct).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        return [.. rows.Select(r => RevaluationCalculator.Compute(r, method, v => precision.RoundAmount(v, info)))];
    }

    /// <summary>Documentul justificativ cerut de tranzactie (M4 2 regula 6): cel putin un atasament pe document, altfel 65430.</summary>
    private async Task EnsureJustifiedAsync(AssetValueChangeData document, CancellationToken ct)
    {
        if (!ValueChangeKinds.NeedsJustification(document.ChangeKind))
        {
            return;
        }

        var tx = await transactions.GetAsync(document.TransactionTypeId, ct).ConfigureAwait(false);
        if (ValueChangeDefaults.RequiresJustification(tx.DefaultsJson)
            && (await attachments.ListAsync(FixedAssetDocumentTypes.AssetValueChange, document.Id, ct).ConfigureAwait(false)).Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, ValueChangeErrorCodes.JustificationRequired,
                $"Tranzacția {tx.Code} cere documentul justificativ (raportul de evaluare); atașați-l înainte de validare.");
        }
    }

    /// <summary>Investitia decontata (MVM-MODM cu investitie): totalurile si starea ei se recalculeaza; grupa si proiectul merg in nota.</summary>
    private async Task<SettledConstruction?> ConstructionAsync(AssetValueChangeData document, CancellationToken ct)
    {
        if (document.ConstructionId is not { } id)
        {
            return null;
        }

        await constructions.RefreshAsync(context.CompanyId, id, ct).ConfigureAwait(false);
        var construction = await constructions.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) ?? throw ConstructionWorkflow.NotFound();
        return new SettledConstruction(construction.AssetGroupId, construction.ProjectId);
    }

    /// <summary>Planul fiselor si al componentelor, din luna efectului (decizia 3 a detalierii M4).</summary>
    private Task PlanAsync(AssetValueChangeData document, PostedValueChange posted, CancellationToken ct)
    {
        var assets = posted.Lines.Select(l => l.AssetId).Concat(posted.Lines.Where(l => l.ComponentAssetId is not null).Select(l => l.ComponentAssetId!.Value))
            .Distinct().ToList();
        return plans.RebuildAsync(assets, FixedAssetDocumentTypes.AssetValueChange, document.Id, ct, effectiveMonth: document.EffectiveMonth);
    }

    private async Task EnqueueAsync(AssetValueChangeData document, PostedValueChange posted, SettledConstruction? construction, DateOnly date, bool reversal,
        CancellationToken ct)
    {
        var tx = await transactions.GetAsync(document.TransactionTypeId, ct).ConfigureAwait(false);
        var numbersByAsset = new Dictionary<long, string>();
        foreach (var line in document.Lines)
        {
            numbersByAsset[line.AssetId] = line.InventoryNumber;
        }

        foreach (var line in posted.Lines.Where(l => l.ComponentAssetId is not null))
        {
            numbersByAsset[line.ComponentAssetId!.Value] = line.InventoryNumber;
        }

        await outbox.EnqueueAsync(new MijlocFixModificat(document.Id, document.Number ?? string.Empty, document.ChangeKind, document.DocumentDate,
            document.EffectiveMonth, reversal, ValueChangeAccounting.Deltas(posted, numbersByAsset, reversal))
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = ValueChangeAccounting.Build(document, posted, tx.Behavior, construction, date, reversal),
        }, ct).ConfigureAwait(false);
    }
}
