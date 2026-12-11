using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Disposals;

// Iesirile (02.15 M5; pasul M5.1): documentul IMF cu fisele (componentele active adaugate automat), comisia si aprobarea Sefului administrativ la
// casare; validarea scrie cota lunii iesirii, valorile la iesire pe regim si randul DISPOSAL, trece fisele in starea 8 si publica MijlocFixIesit cu
// nota (numai BOOK). Stornarea numai in luna deschisa si fara amortizare validata dupa iesire (65690); vanzarea doar prin stornarea facturii (M5.3).

/// <summary>O fisa a iesirii: componenta are linia parintelui; venitul (pretul facturii, valoarea de aport) cand exista.</summary>
public sealed record AssetDisposalLineDto(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    int AssetGroupId, string AssetGroupCode, long? ParentLineId, string? ParentInventoryNumber, long? SourceLineId, decimal? IncomeAmount,
    byte? PriorAssetStatus, bool IsPosted);

/// <summary>Valorile la iesire ale unei linii pe un regim: la ciorna estimate la data documentului, dupa validare cele fixate.</summary>
public sealed record AssetDisposalBookDto(long LineId, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation, decimal ExitDepreciation,
    short ExitMonths, decimal Impairment, decimal RevaluationReserve, decimal NetValue);

public sealed record AssetDisposalMemberDto(int EmployeeId, string EmployeeName, bool IsChairman, string? Role);

/// <summary>Iesirea (m5-03). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat. Books e gol fara dreptul de valori.</summary>
public sealed record AssetDisposalDto(long Id, int TransactionTypeId, string TransactionCode, string TransactionName, string DisposalKind, string? Number,
    DateOnly DocumentDate, int? ReasonId, string? ReasonName, int? PartnerId, string? PartnerName, string? SourceDocumentType, long? SourceDocumentId,
    DateTime? ApprovedAt, string? ApprovedByName, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason,
    DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetDisposalLineDto> Lines, IReadOnlyList<AssetDisposalBookDto> Books,
    IReadOnlyList<AssetDisposalMemberDto> Members, byte[] RowVersion);

public sealed record AssetDisposalListItemDto(long Id, string? Number, DateOnly DocumentDate, string TransactionCode, string DisposalKind, byte Status,
    string? ReasonName, string? PartnerName, DateTime? ApprovedAt, int AssetCount, decimal? GrossValue, decimal? NetValue);

public sealed record SavedAssetDisposal(long Id, byte[] RowVersion);

public sealed record AssetDisposalLineInput(long AssetId, decimal? IncomeAmount = null, long? SourceLineId = null);

public sealed record DisposalMemberInput(int EmployeeId, bool IsChairman, string? Role);

public sealed record AssetDisposalRecord(long? Id, int CompanyId, int TransactionTypeId, string DisposalKind, DateOnly DocumentDate, int? ReasonId,
    int? PartnerId, string? SourceDocumentType, long? SourceDocumentId, string? Notes, IReadOnlyList<AssetDisposalLineInput> Lines,
    IReadOnlyList<DisposalMemberInput> Members, byte[]? RowVersion);

/// <summary>Valorile unei linii pe un regim dupa validare sau stornare (fa.usp_AssetDisposal_Effects).</summary>
public sealed record DisposalEffect(long LineId, long AssetId, string InventoryNumber, int? AssetGroupId, int? CostCenterId, long? ParentLineId,
    decimal? IncomeAmount, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation, decimal ExitDepreciation, short ExitMonths,
    decimal Impairment, decimal RevaluationReserve, decimal NetValue);

public sealed record PostedAssetDisposal(IReadOnlyList<DisposalEffect> Effects, byte[] RowVersion);

/// <summary>
/// Portul iesirilor (fa.usp_AssetDisposal_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65110 componente lipsa, 65405 starea documentului,
/// 65406 date invalide, 65601 fisa nu poate iesi, 65602 iesire inaintea ultimei operatii, 65604 fisa pe alta iesire, 65610 vanzarea numai din factura,
/// 65620 comisia si aprobarea, 65690 stornarea blocata.
/// </summary>
public interface IAssetDisposalStore
{
    Task<IReadOnlyList<AssetDisposalListItemDto>> ListAsync(int companyId, byte? status, string? kind, CancellationToken ct);

    Task<AssetDisposalDto?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedAssetDisposal> SaveAsync(AssetDisposalRecord record, int userId, CancellationToken ct);

    Task<SavedAssetDisposal> ApproveAsync(int companyId, int userId, long id, byte[] rowVersion, bool approve, CancellationToken ct);

    Task<PostedAssetDisposal> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct);

    Task<PostedAssetDisposal> ReverseAsync(int companyId, int userId, long id, byte[]? rowVersion, DateOnly reversalDate, string reason, bool fromInvoice,
        CancellationToken ct);

    Task<SavedAssetDisposal> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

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

    /// <summary>Felurile create manual in pasul curent (M5.1 casarea; celelalte vin cu pasii lor).</summary>
    public static bool IsManual(string kind) => kind == Scrap;

    /// <summary>Vanzarea si transferul in grup pornesc numai din factura FV-MF (65610).</summary>
    public static bool FromInvoiceOnly(string kind) => kind is Sale or Group;
}

public static class DisposalErrorCodes
{
    public const string CannotExit = "FA_ASSET_CANNOT_EXIT";
    public const string ExitBeforeLastOperation = "FA_EXIT_BEFORE_LAST_OPERATION";
    public const string AssetOnOtherDisposal = "FA_ASSET_ON_OTHER_DISPOSAL";
    public const string SaleOnlyFromSales = "FA_SALE_ONLY_FROM_SALES";
    public const string CommitteeRequired = "FA_COMMITTEE_REQUIRED";
    public const string ReverseBlocked = "FA_EXIT_REVERSE_BLOCKED";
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

    public static IReadOnlyList<AccountingComponent> Components(IEnumerable<DisposalEffect> effects, bool reversal)
    {
        var sign = reversal ? -1m : 1m;
        var components = new List<AccountingComponent>();
        foreach (var e in effects.Where(e => e.BookCode == AssetBooks.Book))
        {
            Add(ExitDepreciation, e.ExitDepreciation, e.CostCenterId);
            Add(Depreciation, e.AccumulatedDepreciation, null);
            Add(Impairment, e.Impairment, null);
            Add(Net, e.NetValue, e.CostCenterId);
            Add(Reserve, e.RevaluationReserve, null);

            void Add(string operation, decimal amount, int? costCenter)
            {
                if (amount == 0m)
                {
                    return;
                }

                components.Add(new AccountingComponent(Component, sign * amount, sign * amount)
                {
                    AssetGroupId = e.AssetGroupId, AssetId = e.AssetId, InventoryNumber = e.InventoryNumber, OperationTypeCode = operation,
                    CostCenterId = costCenter, SourceLineRef = e.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                });
            }
        }

        return components;
    }

    public static AccountingPayload? Build(long id, string? number, int? partnerId, DateOnly date, IEnumerable<DisposalEffect> effects, bool reversal)
    {
        var components = Components(effects, reversal);
        return components.Count == 0
            ? null
            : new AccountingPayload(FixedAssetDocumentTypes.AssetDisposal, number, date, date, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = id, PartnerId = partnerId, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
            };
    }

    public static IReadOnlyList<DisposedAssetValue> Values(IEnumerable<DisposalEffect> effects, bool reversal)
    {
        var sign = reversal ? -1m : 1m;
        return [.. effects.Select(e => new DisposedAssetValue(e.AssetId, e.InventoryNumber, e.BookCode, sign * e.GrossValue, sign * e.AccumulatedDepreciation,
            sign * e.ExitDepreciation, sign * e.Impairment, sign * e.RevaluationReserve, sign * e.NetValue, e.IncomeAmount))];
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
    IReadOnlyList<AssetDisposalLineInput> Lines, IReadOnlyList<DisposalMemberInput>? Members) : ICommand<SavedAssetDisposal>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DisposalCreate)]
[Audited("FixedAssets.AssetDisposal.Save")]
public sealed record SaveAssetDisposal(long Id, DateOnly DocumentDate, int? ReasonId, int? PartnerId, string? Notes, IReadOnlyList<AssetDisposalLineInput> Lines,
    IReadOnlyList<DisposalMemberInput>? Members, byte[] RowVersion) : ICommand<SavedAssetDisposal>;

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

internal static class DisposalRules
{
    public static void Lines<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<AssetDisposalLineInput>>> lines,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<DisposalMemberInput>?>> members)
    {
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o fișă.");
        validator.RuleFor(lines).Must(l => l is null || l.Count <= 1000).WithName("lines").WithMessage("O ieșire are cel mult 1000 de fișe.");
        validator.RuleFor(lines).Must(l => l is null || l.Select(x => x.AssetId).Distinct().Count() == l.Count).WithName("lines")
            .WithMessage("O fișă apare de două ori în document.");
        validator.RuleFor(lines).Must(l => l is null || l.All(x => x.IncomeAmount is null or >= 0m)).WithName("lines")
            .WithMessage("Venitul liniei nu poate fi negativ.");
        validator.RuleFor(members).Must(m => m is null || m.Count(x => x.IsChairman) <= 1).WithName("members")
            .WithMessage("Comisia are un singur președinte.");
        validator.RuleFor(members).Must(m => m is null || m.Select(x => x.EmployeeId).Distinct().Count() == m.Count).WithName("members")
            .WithMessage("Un membru apare de două ori în comisie.");
        validator.RuleFor(members).Must(m => m is null || m.All(x => x.Role is null || x.Role.Length <= 100)).WithName("members")
            .WithMessage("Rolul în comisie are cel mult 100 de caractere.");
    }

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Ieșirea nu există în firma curentă.");
}

internal sealed class CreateAssetDisposalValidator : AbstractValidator<CreateAssetDisposal>
{
    public CreateAssetDisposalValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        DisposalRules.Lines(this, x => x.Notes, x => x.Lines, x => x.Members);
    }
}

internal sealed class SaveAssetDisposalValidator : AbstractValidator<SaveAssetDisposal>
{
    public SaveAssetDisposalValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        DisposalRules.Lines(this, x => x.Notes, x => x.Lines, x => x.Members);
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

internal sealed class AssetDisposalQueryHandlers(IAssetDisposalStore store, ICurrentContext context)
    : IQueryHandler<GetAssetDisposals, IReadOnlyList<AssetDisposalListItemDto>>, IQueryHandler<GetAssetDisposal, AssetDisposalDto>
{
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
        return context.HasPermission(FixedAssetsPermissions.AssetViewValues)
            ? document
            : document with { Books = [], Lines = [.. document.Lines.Select(l => l with { IncomeAmount = null })] };
    }
}

internal sealed class AssetDisposalCommandHandlers(IAssetDisposalStore store, ITransactionTypeService transactions, INumberSeriesService numbers,
    OperationPeriodGuard periods, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<CreateAssetDisposal, SavedAssetDisposal>, ICommandHandler<SaveAssetDisposal, SavedAssetDisposal>,
    ICommandHandler<ApproveAssetDisposal, SavedAssetDisposal>, ICommandHandler<ValidateAssetDisposal, SavedAssetDisposal>,
    ICommandHandler<ReverseAssetDisposal, SavedAssetDisposal>, ICommandHandler<CancelAssetDisposal, SavedAssetDisposal>
{
    public async Task<SavedAssetDisposal> Handle(CreateAssetDisposal request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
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

        var saved = await store.SaveAsync(new AssetDisposalRecord(null, context.CompanyId, tx.Id, kind, request.DocumentDate, request.ReasonId,
            request.PartnerId, null, null, TransferErrors.Text(request.Notes), request.Lines, request.Members ?? [], null), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", saved.Id, new { tx.Code, request.DocumentDate, Assets = request.Lines.Count });
        return saved;
    }

    public async Task<SavedAssetDisposal> Handle(SaveAssetDisposal request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        if (DisposalKinds.FromInvoiceOnly(document.DisposalKind))
        {
            throw new ErpException(ErpErrorKind.Validation, DisposalErrorCodes.SaleOnlyFromSales, "Ieșirea prin vânzare se modifică din factură, în Vânzări.");
        }

        var saved = await store.SaveAsync(new AssetDisposalRecord(document.Id, context.CompanyId, document.TransactionTypeId, document.DisposalKind,
            request.DocumentDate, request.ReasonId, request.PartnerId, document.SourceDocumentType, document.SourceDocumentId, TransferErrors.Text(request.Notes),
            request.Lines, request.Members ?? [], request.RowVersion), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", saved.Id, new { request.DocumentDate, Assets = request.Lines.Count });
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
        await EnqueueAsync(document with { Number = number.Formatted }, posted, document.DocumentDate, reversal: false, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", document.Id, new { Validated = true, Number = number.Formatted, Assets = document.Lines.Count });
        return new SavedAssetDisposal(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetDisposal> Handle(ReverseAssetDisposal request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, fromInvoice: false,
            cancellationToken).ConfigureAwait(false);
        await EnqueueAsync(document, posted, date, reversal: true, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedAssetDisposal(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetDisposal> Handle(CancelAssetDisposal request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetDisposal", request.Id, new { Cancelled = true });
        return saved;
    }

    private Task EnqueueAsync(AssetDisposalDto document, PostedAssetDisposal posted, DateOnly date, bool reversal, CancellationToken ct) =>
        outbox.EnqueueAsync(new MijlocFixIesit(document.Id, document.Number ?? string.Empty, document.TransactionCode, document.DisposalKind,
            document.DocumentDate, document.PartnerId, reversal, DisposalAccounting.Values(posted.Effects, reversal))
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = DisposalAccounting.Build(document.Id, document.Number, document.PartnerId, reversal ? date : document.DocumentDate, posted.Effects, reversal),
        }, ct);
}
