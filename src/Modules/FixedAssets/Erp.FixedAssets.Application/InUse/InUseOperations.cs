using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Inventory.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Miscarile si iesirile din folosinta (02.15 M6 3.2, 3.3, 4.4; pasul M6.3): un singur document fa.InUseOperation pe patru feluri - transferul OBT-MAN
// (pozitia, si partial, la alta persoana sau locatie), restituirea OBR-MAN (la o locatie de depozitare a obiectelor folosite, cu starea), casarea OBC-MAN
// (comisia, materialele recuperate prin portul Stocurilor, procesul-verbal) si lipsa OBC-LIP (imputata, neimputabila, asigurata). Transferul si
// restituirea nu schimba soldul 8035 (ObiectInventarMutat, fara nota); casarea si lipsa il scad (ObiectInventarScosDinFolosinta, „8035” credit), iar
// lipsa imputata are „4282/461 = 7581” fara TVA, ca la mijloacele fixe (M5.6). Stornarea anuleaza miscarile (65780 dupa o miscare ulterioara).

public static class InUseOperationKinds
{
    public const byte Transfer = 1;
    public const byte Return = 2;
    public const byte WriteOff = 3;
    public const byte Shortage = 4;

    public static string Code(byte kind) => kind switch
    {
        Transfer => "TRANSFER",
        Return => "RETURN",
        WriteOff => "WRITE_OFF",
        _ => "SHORTAGE",
    };

    public static string DocumentType(byte kind) => kind switch
    {
        Transfer => FixedAssetDocumentTypes.InUseTransfer,
        Return => FixedAssetDocumentTypes.InUseReturn,
        _ => FixedAssetDocumentTypes.InUseWriteOff,
    };

    /// <summary>Dreptul cerut de fel (M6 8): transferul, restituirea, casarea si lipsa.</summary>
    public static string Permission(byte kind) => kind switch
    {
        Transfer => FixedAssetsPermissions.InUseTransfer,
        Return => FixedAssetsPermissions.InUseReturn,
        _ => FixedAssetsPermissions.InUseWriteOff,
    };

    public static byte? FromBehavior(string? behavior) => behavior switch
    {
        InUseBehaviors.Transfer => Transfer,
        InUseBehaviors.Return => Return,
        InUseBehaviors.WriteOff => WriteOff,
        InUseBehaviors.Shortage => Shortage,
        _ => null,
    };
}

public sealed record InUseOperationLineData(long Id, short LineNumber, long InUseRecordId, int ItemId, string ItemCode, string ItemName, string UomCode,
    string? IndividualNumber, int? FromEmployeeId, string? FromEmployeeName, int? FromLocationId, string? FromLocationName, int? FromCostCenterId,
    decimal RecordQuantity, decimal RecordValue, decimal Quantity, decimal? Value, int? ToEmployeeId, string? ToEmployeeName, int? ToLocationId,
    string? ToLocationName, int? ToCostCenterId, string? ToCostCenterName, byte? Condition, long? NewRecordId, byte? Treatment, int? ChargeEmployeeId,
    string? ChargeEmployeeName, int? ChargePartnerId, string? ChargePartnerName, decimal? ChargeAmount, DateOnly? DueDate, string? DecisionRef,
    string? Notes);

public sealed record InUseOperationMemberDto(int EmployeeId, string EmployeeName, bool IsChairman, string? Role);

public sealed record InUseOperationRecoveryData(short LineNumber, int ItemVariantId, string VariantCode, string ItemName, decimal Qty, decimal UnitPrice,
    decimal Amount);

/// <summary>Kind: 1 transfer · 2 restituire · 3 casare · 4 lipsa. Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.</summary>
public sealed record InUseOperationData(long Id, int TransactionTypeId, string TransactionCode, string Behavior, byte Kind, string? Number,
    DateOnly DocumentDate, byte Status, string? Reason, string? Notes, int? RecoveryWarehouseId, int? RecoveryStockDocumentId, string? RecoveryStockNumber,
    DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy, IReadOnlyList<InUseOperationLineData> Lines,
    IReadOnlyList<InUseOperationMemberDto> Members, IReadOnlyList<InUseOperationRecoveryData> Recoveries, byte[] RowVersion)
{
    public decimal Value => Lines.Sum(l => l.Value ?? 0m);
}

public sealed record InUseOperationListItemDto(long Id, string? Number, DateOnly DocumentDate, string TransactionCode, byte Kind, byte Status,
    string? Reason, int LineCount, string Quantity, string Value);

public sealed record SavedInUseOperation(long Id, byte[] RowVersion);

/// <summary>
/// O linie: pozitia si cantitatea; la transfer primitorul (si centrul de cost nou), la restituire locatia de depozitare si starea (1 bun, 2 uzat,
/// 3 defect), la lipsa tratamentul (1 imputata, cu angajatul sau tertul, suma fara TVA, scadenta si actul; 2 neimputabila; 3 asigurata).
/// </summary>
public sealed record InUseOperationLineInput(short LineNumber, long InUseRecordId, decimal Quantity, int? ToEmployeeId = null, int? ToLocationId = null,
    int? ToCostCenterId = null, byte? Condition = null, byte? Treatment = null, int? ChargeEmployeeId = null, int? ChargePartnerId = null,
    decimal? ChargeAmount = null, DateOnly? DueDate = null, string? DecisionRef = null, string? Notes = null);

public sealed record InUseOperationRecord(long? Id, int CompanyId, int TransactionTypeId, DateOnly DocumentDate, string? Reason, string? Notes,
    int? RecoveryWarehouseId, IReadOnlyList<InUseOperationLineInput> Lines, IReadOnlyList<DisposalMemberInput> Members,
    IReadOnlyList<AssetDisposalRecoveryRecord> Recoveries, byte[]? RowVersion);

/// <summary>O linie validata sau stornata, pentru evenimente: pozitia sursa si cea noua, cantitatea, valoarea si tratamentul.</summary>
public sealed record InUseOperationPosition(long LineId, long InUseRecordId, long? NewRecordId, int ItemId, string ItemName, string? IndividualNumber,
    int? FromEmployeeId, int? FromLocationId, int? FromCostCenterId, int? ToEmployeeId, int? ToLocationId, int? ToCostCenterId, decimal Quantity,
    decimal Value, byte? Condition, byte? Treatment, int? ChargeEmployeeId, int? ChargePartnerId, decimal? ChargeAmount, DateOnly? DueDate,
    string? DecisionRef);

public sealed record PostedInUseOperation(IReadOnlyList<InUseOperationPosition> Positions, byte[] RowVersion);

/// <summary>
/// Portul miscarilor si iesirilor din folosinta (fa.usp_InUseOperation_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65750 starea, 65751 transfer
/// fara primitor, 65752 angajat inactiv, 65754 cantitatea peste pozitie, 65756 date invalide, 65770 casare fara comisie, 65780 pozitie mutata dupa
/// document (la stornare).
/// </summary>
public interface IInUseOperationStore
{
    Task<IReadOnlyList<InUseOperationListItemDto>> ListAsync(int companyId, byte? kind, byte? status, CancellationToken ct);

    Task<InUseOperationData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedInUseOperation> SaveAsync(InUseOperationRecord record, int userId, CancellationToken ct);

    Task<PostedInUseOperation> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyDictionary<long, decimal> values,
        CancellationToken ct);

    Task<SavedInUseOperation> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<PostedInUseOperation> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason, CancellationToken ct);

    /// <summary>Intrarea NIR-REC a materialelor recuperate la casare (sau null la stornare); intoarce noua versiune.</summary>
    Task<byte[]> SetRecoveryAsync(int companyId, long id, int? stockDocumentId, string? stockNumber, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseOperations(byte? Kind = null, byte? Status = null) : IQuery<IReadOnlyList<InUseOperationListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseOperation(long Id) : IQuery<InUseOperationDto>;

/// <summary>Ciorna noua: felul vine din tranzactie (OBT-MAN, OBR-MAN, OBC-MAN, OBC-LIP); dreptul se verifica pe fel.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
[Audited("FixedAssets.InUseOperation.Create")]
public sealed record CreateInUseOperation(int TransactionTypeId, DateOnly DocumentDate, string? Reason, string? Notes,
    IReadOnlyList<InUseOperationLineInput> Lines, IReadOnlyList<DisposalMemberInput>? Members = null, int? RecoveryWarehouseId = null,
    IReadOnlyList<AssetDisposalRecoveryInput>? Recoveries = null) : ICommand<SavedInUseOperation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
[Audited("FixedAssets.InUseOperation.Save")]
public sealed record SaveInUseOperation(long Id, DateOnly DocumentDate, string? Reason, string? Notes, IReadOnlyList<InUseOperationLineInput> Lines,
    IReadOnlyList<DisposalMemberInput>? Members, byte[] RowVersion, int? RecoveryWarehouseId = null,
    IReadOnlyList<AssetDisposalRecoveryInput>? Recoveries = null) : ICommand<SavedInUseOperation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
[Audited("FixedAssets.InUseOperation.Validate")]
public sealed record ValidateInUseOperation(long Id, byte[] RowVersion) : ICommand<SavedInUseOperation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
[Audited("FixedAssets.InUseOperation.Cancel")]
public sealed record CancelInUseOperation(long Id, byte[] RowVersion) : ICommand<SavedInUseOperation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
[Audited("FixedAssets.InUseOperation.Reverse")]
public sealed record ReverseInUseOperation(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedInUseOperation>;

internal static class InUseOperationRules
{
    public static void Lines<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> reason,
        System.Linq.Expressions.Expression<Func<T, string?>> notes, System.Linq.Expressions.Expression<Func<T, IEnumerable<InUseOperationLineInput>>> lines,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<AssetDisposalRecoveryInput>?>> recoveries)
    {
        validator.RuleFor(reason).MaximumLength(500).WithName("reason").WithMessage("Motivul are cel mult 500 de caractere.");
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(lines).NotEmpty().WithName("lines").WithMessage("Adăugați cel puțin o poziție.");
        validator.RuleFor(lines).Must(l => l is null || l.Count() <= 1000).WithName("lines").WithMessage("Un document are cel mult 1000 de linii.");
        validator.RuleFor(lines).Must(l => l is null || l.Select(x => x.LineNumber).Distinct().Count() == l.Count()).WithName("lines")
            .WithMessage("Numerele liniilor se repetă.");
        validator.RuleFor(lines).Must(l => l is null || l.Select(x => x.InUseRecordId).Distinct().Count() == l.Count()).WithName("lines")
            .WithMessage("O poziție apare de două ori.");
        validator.RuleForEach(lines).ChildRules(line =>
        {
            line.RuleFor(x => x.InUseRecordId).GreaterThan(0).WithName("inUseRecordId").WithMessage("Alegeți poziția.");
            line.RuleFor(x => x.Quantity).GreaterThan(0).WithName("quantity").WithMessage("Cantitatea este mai mare decât zero.");
            line.RuleFor(x => x.Condition).Must(c => c is null or >= 1 and <= 3).WithName("condition").WithMessage("Starea este bun, uzat sau defect.");
            line.RuleFor(x => x.Treatment).Must(t => t is null or >= 1 and <= 3).WithName("treatment")
                .WithMessage("Tratamentul este imputată, neimputabilă sau asigurată.");
            line.RuleFor(x => x.ChargeAmount).GreaterThanOrEqualTo(0).When(x => x.ChargeAmount is not null).WithName("chargeAmount")
                .WithMessage("Suma imputată nu poate fi negativă.");
            line.RuleFor(x => x.DecisionRef).MaximumLength(100).WithName("decisionRef").WithMessage("Actul de imputare are cel mult 100 de caractere.");
            line.RuleFor(x => x.Notes).MaximumLength(500).WithName("notes").WithMessage("Observațiile liniei au cel mult 500 de caractere.");
        });
        validator.RuleForEach(recoveries).ChildRules(r =>
        {
            r.RuleFor(x => x.ItemVariantId).GreaterThan(0).WithName("itemVariantId").WithMessage("Alegeți materialul.");
            r.RuleFor(x => x.Qty).GreaterThan(0).WithName("qty").WithMessage("Cantitatea materialului este mai mare decât zero.");
            r.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0).WithName("unitPrice").WithMessage("Prețul de valorificare nu poate fi negativ.");
        });
    }

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Documentul nu există în firma curentă.");
}

internal sealed class CreateInUseOperationValidator : AbstractValidator<CreateInUseOperation>
{
    public CreateInUseOperationValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        InUseOperationRules.Lines(this, x => x.Reason, x => x.Notes, x => x.Lines, x => x.Recoveries);
    }
}

internal sealed class SaveInUseOperationValidator : AbstractValidator<SaveInUseOperation>
{
    public SaveInUseOperationValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        InUseOperationRules.Lines(this, x => x.Reason, x => x.Notes, x => x.Lines, x => x.Recoveries);
    }
}

internal sealed class ReverseInUseOperationValidator : AbstractValidator<ReverseInUseOperation>
{
    public ReverseInUseOperationValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării are cel mult 500 de caractere și e obligatoriu.");
    }
}

/// <summary>Regulile pure ale miscarilor si iesirilor din folosinta: valoarea liniei si nota iesirii.</summary>
public static class InUseOperationCalculations
{
    public const string ValueComponent = "InUseValue";
    public const string ChargeComponent = "InUseCharge";
    public const string TransferOut = "TRANSFER_OUT";
    public const string TransferIn = "TRANSFER_IN";

    /// <summary>
    /// Nota mutarii (modelul ObiectInventarMutat), numai cu analiticul pe persoana: pentru fiecare pozitie care schimba detinatorul, InUseValue TRANSFER_OUT
    /// pe vechiul detinator („8035” credit) si TRANSFER_IN pe cel nou (debit; restituirea la depozit ramane fara persoana). Soldul total nu se schimba.
    /// </summary>
    public static AccountingPayload? TransferAccounting(long id, string number, DateOnly date, string documentType, IReadOnlyList<InUseOperationPosition> positions,
        bool reversal, bool personAnalytics)
    {
        ArgumentNullException.ThrowIfNull(positions);
        if (!personAnalytics)
        {
            return null;
        }

        var sign = reversal ? -1m : 1m;
        var components = new List<AccountingComponent>();
        foreach (var p in positions.Where(p => p.Value != 0m && p.FromEmployeeId != p.ToEmployeeId))
        {
            var line = p.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            components.Add(new AccountingComponent(ValueComponent, sign * p.Value, sign * p.Value)
            {
                ItemId = p.ItemId, CostCenterId = p.FromCostCenterId, SourceLineRef = line, EmployeeId = p.FromEmployeeId, OperationTypeCode = TransferOut,
            });
            components.Add(new AccountingComponent(ValueComponent, sign * p.Value, sign * p.Value)
            {
                ItemId = p.ItemId, CostCenterId = p.ToCostCenterId, SourceLineRef = line, EmployeeId = p.ToEmployeeId, OperationTypeCode = TransferIn,
            });
        }

        return components.Count == 0
            ? null
            : new AccountingPayload(documentType, number, date, date, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = id, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
            };
    }

    /// <summary>
    /// Valoarea partii mutate sau scoase dintr-o pozitie: toata valoarea pozitiei cand pleaca toata cantitatea, altfel valoarea proportionala, rotunjita
    /// (restul ramane pe pozitie).
    /// </summary>
    public static decimal LineValue(decimal recordQuantity, decimal recordValue, decimal quantity, Func<decimal, decimal> roundAmount)
    {
        ArgumentNullException.ThrowIfNull(roundAmount);
        if (recordQuantity <= 0 || quantity >= recordQuantity)
        {
            return recordValue;
        }

        return Math.Min(recordValue, roundAmount(recordValue * quantity / recordQuantity));
    }

    /// <summary>Lipsa imputata sau neimputabila poate cere ajustarea TVA dedus (C4), ca la mijloacele fixe (M5.6); asigurata nu.</summary>
    public static bool RequiresVatAdjustment(byte? treatment) => treatment is ShortageTreatments.Imputed or ShortageTreatments.NonImputable;

    /// <summary>
    /// Nota iesirii (modelul ObiectInventarScosDinFolosinta): InUseValue pe pozitie („8035” credit, partida simpla, cu centrul de cost si articolul) si, la
    /// lipsa imputata, InUseCharge (CHARGE_EMPLOYEE „4282 = 7581”, CHARGE_THIRD_PARTY „461 = 7581” cu partenerul), fara TVA. Angajatul e pe fiecare
    /// componenta: cel imputat pe InUseCharge, detinatorul pozitiei pe InUseValue (cu analiticul pe persoana), si cand documentul are mai multi angajati.
    /// </summary>
    public static AccountingPayload? Accounting(long id, string number, DateOnly date, IReadOnlyList<InUseOperationPosition> positions, bool reversal,
        bool personAnalytics)
    {
        ArgumentNullException.ThrowIfNull(positions);
        var sign = reversal ? -1m : 1m;
        var components = new List<AccountingComponent>();
        foreach (var p in positions)
        {
            var line = p.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (p.Value != 0)
            {
                components.Add(new AccountingComponent(ValueComponent, sign * p.Value, sign * p.Value)
                {
                    ItemId = p.ItemId, CostCenterId = p.FromCostCenterId, SourceLineRef = line, EmployeeId = personAnalytics ? p.FromEmployeeId : null,
                });
            }

            if (p.Treatment == ShortageTreatments.Imputed && p.ChargeAmount is > 0m and var amount)
            {
                components.Add(new AccountingComponent(ChargeComponent, sign * amount, sign * amount)
                {
                    // 7581 cere de obicei centrul de cost: cel ales pe linie, altfel al pozitiei (plan 5.1).
                    ItemId = p.ItemId, CostCenterId = p.ToCostCenterId ?? p.FromCostCenterId, PartnerId = p.ChargePartnerId, SourceLineRef = line,
                    EmployeeId = p.ChargeEmployeeId,
                    OperationTypeCode = p.ChargeEmployeeId is null ? DisposalAccounting.ChargeThirdParty : DisposalAccounting.ChargeEmployee,
                });
            }
        }

        if (components.Count == 0)
        {
            return null;
        }

        // Antetul nu mai poarta angajatul: componentele il au fiecare (fara analiticul pe persoana, 8035 ramane fara angajat).
        return new AccountingPayload(FixedAssetDocumentTypes.InUseWriteOff, number, date, date, "RON", 1m, [], components)
        {
            SourceModule = FixedAssetsModule.Code, DocumentId = id, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
        };
    }
}

internal sealed class InUseOperationQueryHandlers(IInUseOperationStore store, ICurrentContext context)
    : IQueryHandler<GetInUseOperations, IReadOnlyList<InUseOperationListItemDto>>, IQueryHandler<GetInUseOperation, InUseOperationDto>
{
    public Task<IReadOnlyList<InUseOperationListItemDto>> Handle(GetInUseOperations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Kind, request.Status, cancellationToken);

    public async Task<InUseOperationDto> Handle(GetInUseOperation request, CancellationToken cancellationToken) =>
        (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InUseOperationRules.NotFound()).ToDto();
}

internal sealed class InUseOperationCommandHandlers(IInUseOperationStore store, IFixedAssetConfigurationStore configuration,
    ITransactionTypeService transactions, INumberSeriesService numbers, OperationPeriodGuard periods, IPrecisionService precision, IOutbox outbox,
    ICurrentContext context, IAuditScope audit, TimeProvider time, IEnumerable<IRecoveredMaterialIntakePort> intakes)
    : ICommandHandler<CreateInUseOperation, SavedInUseOperation>, ICommandHandler<SaveInUseOperation, SavedInUseOperation>,
    ICommandHandler<ValidateInUseOperation, SavedInUseOperation>, ICommandHandler<CancelInUseOperation, SavedInUseOperation>,
    ICommandHandler<ReverseInUseOperation, SavedInUseOperation>
{
    public async Task<SavedInUseOperation> Handle(CreateInUseOperation request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var kind = InUseOperationKinds.FromBehavior(tx.Behavior)
            ?? throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.Invalid,
                $"Tranzacția {tx.Code} nu este un transfer, o restituire, o casare sau o lipsă de obiecte de inventar.");
        Allow(kind);
        var recoveries = await RecoveriesAsync(request.Recoveries, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(new InUseOperationRecord(null, context.CompanyId, tx.Id, request.DocumentDate, TransferErrors.Text(request.Reason),
            TransferErrors.Text(request.Notes), request.RecoveryWarehouseId, Clean(request.Lines), request.Members ?? [], recoveries, null), context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseOperation", saved.Id, new { tx.Code, request.DocumentDate, Lines = request.Lines.Count });
        return saved;
    }

    public async Task<SavedInUseOperation> Handle(SaveInUseOperation request, CancellationToken cancellationToken)
    {
        var document = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var recoveries = await RecoveriesAsync(request.Recoveries, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(new InUseOperationRecord(document.Id, context.CompanyId, document.TransactionTypeId, request.DocumentDate,
            TransferErrors.Text(request.Reason), TransferErrors.Text(request.Notes), request.RecoveryWarehouseId, Clean(request.Lines), request.Members ?? [],
            recoveries, request.RowVersion), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseOperation", saved.Id, new { request.DocumentDate, Lines = request.Lines.Count });
        return saved;
    }

    public async Task<SavedInUseOperation> Handle(ValidateInUseOperation request, CancellationToken cancellationToken)
    {
        var document = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        if (document.Status != 1)
        {
            throw ErpException.Conflict(InUseErrorCodes.Status, "Numai ciorna se validează.");
        }

        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var values = document.Lines.ToDictionary(l => l.Id,
            l => InUseOperationCalculations.LineValue(l.RecordQuantity, l.RecordValue, l.Quantity, v => precision.RoundAmount(v, info)));
        var number = await numbers.NextAsync(context.CompanyId, InUseOperationKinds.DocumentType(document.Kind), document.DocumentDate, cancellationToken)
            .ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, number.Formatted, values, cancellationToken)
            .ConfigureAwait(false);
        var version = posted.RowVersion;
        if (document.Kind == InUseOperationKinds.WriteOff && document.Recoveries.Count > 0)
        {
            var intake = await Intake().CreateAsync(new RecoveredMaterialIntakeRequest(context.CompanyId, document.RecoveryWarehouseId!.Value,
                document.DocumentDate, number.Formatted, [.. document.Recoveries.Select(r => new RecoveredMaterialLine(r.ItemVariantId, r.Qty, r.UnitPrice))],
                posted.Positions.Select(p => p.FromCostCenterId).FirstOrDefault(c => c is not null)), cancellationToken).ConfigureAwait(false);
            version = await store.SetRecoveryAsync(context.CompanyId, document.Id, intake.StockDocumentId, intake.Number, cancellationToken).ConfigureAwait(false);
        }

        await EnqueueAsync(document, number.Formatted, document.DocumentDate, posted.Positions, reversal: false, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseOperation", document.Id,
            new { Validated = true, Number = number.Formatted, Lines = posted.Positions.Count, Value = posted.Positions.Sum(p => p.Value) });
        return new SavedInUseOperation(document.Id, version);
    }

    public async Task<SavedInUseOperation> Handle(CancelInUseOperation request, CancellationToken cancellationToken)
    {
        await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseOperation", request.Id, new { Cancelled = true });
        return saved;
    }

    public async Task<SavedInUseOperation> Handle(ReverseInUseOperation request, CancellationToken cancellationToken)
    {
        var document = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = TransferErrors.Text(request.Reason) ?? string.Empty;
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        var version = posted.RowVersion;
        if (document.RecoveryStockDocumentId is { } stock)
        {
            await Intake().ReverseAsync(context.CompanyId, stock, date, cancellationToken).ConfigureAwait(false);
        }

        await EnqueueAsync(document, document.Number ?? string.Empty, date, posted.Positions, reversal: true, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseOperation", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedInUseOperation(document.Id, version);
    }

    private async Task<InUseOperationData> LoadAsync(long id, CancellationToken ct)
    {
        var document = await store.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) ?? throw InUseOperationRules.NotFound();
        Allow(document.Kind);
        return document;
    }

    private void Allow(byte kind)
    {
        var permission = InUseOperationKinds.Permission(kind);
        if (!context.HasPermission(permission))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, $"Lipsește dreptul {permission}.");
        }
    }

    private static IReadOnlyList<InUseOperationLineInput> Clean(IReadOnlyList<InUseOperationLineInput> lines) =>
        [.. lines.OrderBy(l => l.LineNumber).Select(l => l with { DecisionRef = TransferErrors.Text(l.DecisionRef), Notes = TransferErrors.Text(l.Notes) })];

    private async Task<IReadOnlyList<AssetDisposalRecoveryRecord>> RecoveriesAsync(IReadOnlyList<AssetDisposalRecoveryInput>? recoveries, CancellationToken ct)
    {
        if (recoveries is null || recoveries.Count == 0)
        {
            return [];
        }

        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        return [.. recoveries.Select(r => new AssetDisposalRecoveryRecord(r.ItemVariantId, r.Qty, r.UnitPrice, precision.RoundAmount(r.Qty * r.UnitPrice, info)))];
    }

    private IRecoveredMaterialIntakePort Intake() => intakes.FirstOrDefault()
        ?? throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.RecoveryNeedsStock,
            "Materialele recuperate intră în stoc prin modulul Stocuri, care nu este disponibil; scoateți-le din casare sau activați Stocurile.");

    /// <summary>Evenimentele: ObiectInventarMutat (transfer, restituire) sau ObiectInventarScosDinFolosinta cu nota si imputarile (casare, lipsa).</summary>
    private async Task EnqueueAsync(InUseOperationData document, string number, DateOnly date, IReadOnlyList<InUseOperationPosition> positions,
        bool reversal, CancellationToken ct)
    {
        var kind = InUseOperationKinds.Code(document.Kind);
        var settings = await configuration.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false);
        if (document.Kind is InUseOperationKinds.Transfer or InUseOperationKinds.Return)
        {
            await outbox.EnqueueAsync(new ObiectInventarMutat(document.Id, number, document.TransactionCode, kind, date, reversal,
                [.. positions.Select(p => new InUseMovedPosition(p.InUseRecordId, p.NewRecordId, p.ItemId, p.ItemName, p.IndividualNumber, p.FromEmployeeId,
                    p.FromLocationId, p.FromCostCenterId, p.ToEmployeeId, p.ToLocationId, p.ToCostCenterId, p.Quantity, p.Value, p.Condition))])
            {
                CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
                Accounting = InUseOperationCalculations.TransferAccounting(document.Id, number, date, InUseOperationKinds.DocumentType(document.Kind), positions,
                    reversal, settings?.InUsePersonAnalytics ?? false),
            }, ct).ConfigureAwait(false);
            return;
        }

        await outbox.EnqueueAsync(new ObiectInventarScosDinFolosinta(document.Id, number, document.TransactionCode, kind, date, reversal,
            [.. positions.Select(p => new InUseRemovedPosition(p.InUseRecordId, p.ItemId, p.ItemName, p.IndividualNumber, p.FromEmployeeId, p.FromLocationId,
                p.FromCostCenterId, p.Quantity, p.Value, p.Treatment, p.ChargeEmployeeId, p.ChargePartnerId, p.ChargeAmount,
                InUseOperationCalculations.RequiresVatAdjustment(p.Treatment)))])
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = InUseOperationCalculations.Accounting(document.Id, number, date, positions, reversal, settings?.InUsePersonAnalytics ?? false),
        }, ct).ConfigureAwait(false);

        foreach (var p in positions.Where(p => p.Treatment == ShortageTreatments.Imputed && p.ChargeAmount is > 0m))
        {
            await outbox.EnqueueAsync(new ImputareObiectInventarInregistrata(document.Id, number, date, p.InUseRecordId, p.ItemId, p.ItemName,
                p.IndividualNumber, p.ChargeEmployeeId, p.ChargePartnerId, p.ChargeAmount!.Value, p.DueDate, p.DecisionRef, reversal)
            {
                CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            }, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Procesul-verbal de scoatere din folosinta (OMFP 2634/2015) al casarii sau lipsei obiectelor de inventar; ciorna se tipareste marcata.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record PrintInUseOperation(long Id) : IQuery<ExportedFile>;

internal sealed class PrintInUseOperationHandler(IInUseOperationStore store, IOperationFormPrinter printer, ICompanyDirectory companies,
    IEnumerable<IWarehouseLookup> warehouses, ICurrentContext context) : IQueryHandler<PrintInUseOperation, ExportedFile>
{
    public async Task<ExportedFile> Handle(PrintInUseOperation request, CancellationToken cancellationToken)
    {
        var operation = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InUseOperationRules.NotFound();
        if (operation.Kind is not (InUseOperationKinds.WriteOff or InUseOperationKinds.Shortage))
        {
            throw new ErpException(ErpErrorKind.Validation, InUseErrorCodes.Invalid, "Procesul-verbal de scoatere din folosință e al casării sau al lipsei.");
        }

        string? warehouse = null;
        if (operation.RecoveryWarehouseId is { } id && warehouses.FirstOrDefault() is { } lookup
            && await lookup.GetAsync(id, cancellationToken).ConfigureAwait(false) is { } w)
        {
            warehouse = $"{w.Code} · {w.Name}";
        }

        var company = await companies.GetAtAsync(context.CompanyId, operation.DocumentDate, cancellationToken).ConfigureAwait(false);
        var name = operation.Number is null ? $"ciorna-{operation.Id}" : string.Concat(operation.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"pv-scoatere-din-folosinta-{name}.pdf", "application/pdf", printer.InUseWriteOff(operation, warehouse, company));
    }
}
