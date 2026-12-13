using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Conservarea (02.15 M4 3.3; ecranul m4-06; pasul M4.7): punerea in conservare (CNS-PUN) suspenda regimurile din setari de la luna urmatoare
// documentului; repunerea (CNS-REP), generata din punerea validata, le reia, iar durata se prelungeste cu lunile suspendate (art. 28 alin. (12)
// lit. k) din Codul fiscal: valoarea ramasa se recupereaza pe durata ramasa, din luna urmatoare iesirii din conservare). Fara nota contabila.

/// <summary>O fisa a conservarii: valoarea BOOK, regimurile suspendate (masca 1 BOOK, 2 TAX, 4 IFRS), luna de la care si lunile suspendate.</summary>
public sealed record AssetConservationLineData(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    decimal GrossValue, byte? SuspendedBooks, DateOnly? SuspendedFrom, short? SuspendedMonths, bool IsOpen);

/// <summary>Conservarea (m4-06). Kind: START punerea, END repunerea. Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.</summary>
public sealed record AssetConservationData(long Id, int TransactionTypeId, string TransactionCode, string ConservationKind, string? Number,
    DateOnly DocumentDate, DateOnly EffectiveMonth, int? ReasonId, string? ReasonName, DateOnly? ExpectedEndDate, long? SourceConservationId,
    string? SourceNumber, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt,
    int CreatedBy, bool SettingsSuspendBook, bool SettingsSuspendTax, IReadOnlyList<AssetConservationLineData> Lines, byte[] RowVersion);

public sealed record AssetConservationListItemDto(long Id, string? Number, DateOnly DocumentDate, DateOnly EffectiveMonth, string TransactionCode,
    string ConservationKind, byte Status, string? ReasonName, DateOnly? ExpectedEndDate, int AssetCount, int OpenCount);

public sealed record SavedAssetConservation(long Id, byte[] RowVersion);

public sealed record AssetConservationRecord(long? Id, int CompanyId, int TransactionTypeId, string ConservationKind, DateOnly DocumentDate,
    DateOnly EffectiveMonth, int? ReasonId, DateOnly? ExpectedEndDate, long? SourceConservationId, string? Notes, IReadOnlyList<long> AssetIds,
    byte[]? RowVersion);

/// <summary>O fisa dupa validare sau stornare: regimurile suspendate (masca), luna de la care, lunile suspendate.</summary>
public sealed record ConservationEffectLine(long AssetId, string InventoryNumber, byte SuspendedBooks, DateOnly? SuspendedFrom, short SuspendedMonths);

public sealed record PostedAssetConservation(IReadOnlyList<ConservationEffectLine> Lines, byte[] RowVersion);

/// <summary>
/// Portul conservarilor (fa.usp_AssetConservation_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65401 starea fisei, 65402 luna amortizata,
/// 65405 starea documentului, 65406 date invalide, 65460 conservare deschisa, 65490 nu e ultima operatie.
/// </summary>
public interface IAssetConservationStore
{
    Task<IReadOnlyList<AssetConservationListItemDto>> ListAsync(int companyId, byte? status, bool open, CancellationToken ct);

    Task<AssetConservationData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedAssetConservation> SaveAsync(AssetConservationRecord record, int userId, CancellationToken ct);

    Task<PostedAssetConservation> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct);

    Task<PostedAssetConservation> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct);

    Task<SavedAssetConservation> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

public static class ConservationKinds
{
    public const string Start = "START";
    public const string End = "END";
    public const string StartBehavior = "Conservation.Start";
    public const string EndBehavior = "Conservation.End";

    /// <summary>Regimurile din masca liniei (1 BOOK, 2 TAX, 4 IFRS).</summary>
    public static IReadOnlyList<string> Books(byte mask)
    {
        var books = new List<string>(3);
        if ((mask & 1) != 0)
        {
            books.Add(AssetBooks.Book);
        }

        if ((mask & 2) != 0)
        {
            books.Add(AssetBooks.Tax);
        }

        if ((mask & 4) != 0)
        {
            books.Add(AssetBooks.Ifrs);
        }

        return books;
    }

    /// <summary>Luna efectului implicita: luna urmatoare datei documentului (M4 3.3).</summary>
    public static DateOnly DefaultEffect(DateOnly date) => new DateOnly(date.Year, date.Month, 1).AddMonths(1);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetConservations(byte? Status = null, bool Open = false) : IQuery<IReadOnlyList<AssetConservationListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetConservation(long Id) : IQuery<AssetConservationDto>;

/// <summary>Punerea in conservare (CNS-PUN): fisele, data, luna efectului (implicit luna urmatoare), motivul si data estimata a repunerii.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConservationManage)]
[Audited("FixedAssets.AssetConservation.Create")]
public sealed record CreateAssetConservation(int TransactionTypeId, DateOnly DocumentDate, DateOnly? EffectiveMonth, int? ReasonId, DateOnly? ExpectedEndDate,
    string? Notes, IReadOnlyList<long> AssetIds) : ICommand<SavedAssetConservation>;

/// <summary>Repunerea in functiune (CNS-REP) generata din punerea validata, cu fisele ei inca in conservare.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConservationManage)]
[Audited("FixedAssets.AssetConservation.Create")]
public sealed record CreateConservationEnd(long SourceConservationId, DateOnly DocumentDate, DateOnly? EffectiveMonth) : ICommand<SavedAssetConservation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConservationManage)]
[Audited("FixedAssets.AssetConservation.Save")]
public sealed record SaveAssetConservation(long Id, DateOnly DocumentDate, DateOnly? EffectiveMonth, int? ReasonId, DateOnly? ExpectedEndDate, string? Notes,
    IReadOnlyList<long> AssetIds, byte[] RowVersion) : ICommand<SavedAssetConservation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConservationManage)]
[Audited("FixedAssets.AssetConservation.Validate")]
public sealed record ValidateAssetConservation(long Id, byte[] RowVersion) : ICommand<SavedAssetConservation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.OperationReverse)]
[Audited("FixedAssets.AssetConservation.Reverse")]
public sealed record ReverseAssetConservation(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedAssetConservation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConservationManage)]
[Audited("FixedAssets.AssetConservation.Cancel")]
public sealed record CancelAssetConservation(long Id, byte[] RowVersion) : ICommand<SavedAssetConservation>;

internal static class ConservationRules
{
    public static void Lines<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<long>>> assets)
    {
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(assets).NotEmpty().WithName("assetIds").WithMessage("Alegeți cel puțin o fișă.");
        validator.RuleFor(assets).Must(a => a is null || a.Count() <= 1000).WithName("assetIds").WithMessage("O conservare are cel mult 1000 de fișe.");
        validator.RuleFor(assets).Must(a => a is null || a.Distinct().Count() == a.Count()).WithName("assetIds")
            .WithMessage("O fișă apare de două ori în document.");
    }

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Conservarea nu există în firma curentă.");

    public static DocumentRef Ref(long id) => new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.AssetConservation, id);
}

internal sealed class CreateAssetConservationValidator : AbstractValidator<CreateAssetConservation>
{
    public CreateAssetConservationValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        ConservationRules.Lines(this, x => x.Notes, x => x.AssetIds);
    }
}

internal sealed class SaveAssetConservationValidator : AbstractValidator<SaveAssetConservation>
{
    public SaveAssetConservationValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        ConservationRules.Lines(this, x => x.Notes, x => x.AssetIds);
    }
}

internal sealed class ReverseAssetConservationValidator : AbstractValidator<ReverseAssetConservation>
{
    public ReverseAssetConservationValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class AssetConservationQueryHandlers(IAssetConservationStore store, ICurrentContext context)
    : IQueryHandler<GetAssetConservations, IReadOnlyList<AssetConservationListItemDto>>, IQueryHandler<GetAssetConservation, AssetConservationDto>
{
    public Task<IReadOnlyList<AssetConservationListItemDto>> Handle(GetAssetConservations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.Open, cancellationToken);

    public async Task<AssetConservationDto> Handle(GetAssetConservation request, CancellationToken cancellationToken) =>
        (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ConservationRules.NotFound()).ToDto();
}

internal sealed class AssetConservationCommandHandlers(IAssetConservationStore store, ITransactionTypeService transactions, INumberSeriesService numbers,
    OperationPeriodGuard periods, DepreciationPlanService plans, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<CreateAssetConservation, SavedAssetConservation>, ICommandHandler<CreateConservationEnd, SavedAssetConservation>,
    ICommandHandler<SaveAssetConservation, SavedAssetConservation>, ICommandHandler<ValidateAssetConservation, SavedAssetConservation>,
    ICommandHandler<ReverseAssetConservation, SavedAssetConservation>, ICommandHandler<CancelAssetConservation, SavedAssetConservation>
{
    public async Task<SavedAssetConservation> Handle(CreateAssetConservation request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetConservation || tx.Behavior != ConservationKinds.StartBehavior)
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, $"Tranzacția {tx.Code} nu pune fișe în conservare.");
        }

        var saved = await store.SaveAsync(new AssetConservationRecord(null, context.CompanyId, tx.Id, ConservationKinds.Start, request.DocumentDate,
            request.EffectiveMonth ?? ConservationKinds.DefaultEffect(request.DocumentDate), request.ReasonId, request.ExpectedEndDate, null,
            TransferErrors.Text(request.Notes), request.AssetIds, null), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetConservation", saved.Id, new { tx.Code, request.DocumentDate, Assets = request.AssetIds.Count });
        return saved;
    }

    public async Task<SavedAssetConservation> Handle(CreateConservationEnd request, CancellationToken cancellationToken)
    {
        var source = await store.GetAsync(context.CompanyId, request.SourceConservationId, cancellationToken).ConfigureAwait(false)
            ?? throw ConservationRules.NotFound();
        var tx = (await transactions.ListForUserAsync(context.CompanyId, FixedAssetDocumentTypes.AssetConservation, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(t => t.Behavior == ConservationKinds.EndBehavior && t.IsActive)
            ?? throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, "Tranzacția de repunere în funcțiune (CNS-REP) nu este activă.");
        var assets = source.Lines.Where(l => l.IsOpen).Select(l => l.AssetId).ToList();
        if (source.ConservationKind != ConservationKinds.Start || source.Status != 3 || assets.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, "Repunerea pleacă dintr-o punere în conservare validată, cu fișe încă în conservare.");
        }

        var saved = await store.SaveAsync(new AssetConservationRecord(null, context.CompanyId, tx.Id, ConservationKinds.End, request.DocumentDate,
            request.EffectiveMonth ?? ConservationKinds.DefaultEffect(request.DocumentDate), null, null, source.Id, null, assets, null), context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetConservation", saved.Id, new { tx.Code, request.DocumentDate, Source = source.Id, Assets = assets.Count });
        return saved;
    }

    public async Task<SavedAssetConservation> Handle(SaveAssetConservation request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ConservationRules.NotFound();
        var saved = await store.SaveAsync(new AssetConservationRecord(document.Id, context.CompanyId, document.TransactionTypeId, document.ConservationKind,
            request.DocumentDate, request.EffectiveMonth ?? ConservationKinds.DefaultEffect(request.DocumentDate), request.ReasonId, request.ExpectedEndDate,
            document.SourceConservationId, TransferErrors.Text(request.Notes), request.AssetIds, request.RowVersion), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetConservation", saved.Id, new { request.DocumentDate, Assets = request.AssetIds.Count });
        return saved;
    }

    public async Task<SavedAssetConservation> Handle(ValidateAssetConservation request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ConservationRules.NotFound();
        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetConservation, document.DocumentDate, cancellationToken)
            .ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, number.Formatted, cancellationToken)
            .ConfigureAwait(false);
        await PlanAsync(document, posted, cancellationToken).ConfigureAwait(false);
        await EnqueueAsync(document with { Number = number.Formatted }, posted, reversal: false, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetConservation", document.Id,
            new { Validated = true, document.ConservationKind, document.EffectiveMonth, Assets = posted.Lines.Count });
        return new SavedAssetConservation(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetConservation> Handle(ReverseAssetConservation request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ConservationRules.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        await PlanAsync(document, posted, cancellationToken).ConfigureAwait(false);
        await EnqueueAsync(document, posted, reversal: true, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetConservation", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedAssetConservation(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetConservation> Handle(CancelAssetConservation request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetConservation", request.Id, new { Cancelled = true });
        return saved;
    }

    /// <summary>
    /// Planul regimurilor suspendate sau reluate, din luna efectului: suspendat = fara rate; reluat = valoarea ramasa pe lunile ramase din durata
    /// (lunile suspendate nu se numara, deci durata se prelungeste cu ele).
    /// </summary>
    private Task PlanAsync(AssetConservationData document, PostedAssetConservation posted, CancellationToken ct)
    {
        var assets = posted.Lines.Where(l => l.SuspendedBooks != 0).Select(l => l.AssetId).Distinct().ToList();
        return plans.RebuildAsync(assets, FixedAssetDocumentTypes.AssetConservation, document.Id, ct, effectiveMonth: document.EffectiveMonth);
    }

    private Task EnqueueAsync(AssetConservationData document, PostedAssetConservation posted, bool reversal, CancellationToken ct)
    {
        var assets = posted.Lines.Select(l => new ConservedAsset(l.AssetId, l.InventoryNumber, ConservationKinds.Books(l.SuspendedBooks), l.SuspendedFrom,
            l.SuspendedMonths)).ToList();
        IntegrationEvent evt = document.ConservationKind == ConservationKinds.Start
            ? new MijlocFixConservat(document.Id, document.Number ?? string.Empty, document.DocumentDate, document.EffectiveMonth, reversal, assets)
            : new MijlocFixRepusInFunctiune(document.Id, document.Number ?? string.Empty, document.DocumentDate, document.EffectiveMonth, reversal, assets);
        return outbox.EnqueueAsync(evt with { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct);
    }
}
