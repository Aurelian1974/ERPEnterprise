using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Compunerea si descompunerea (02.15 M4 3.4; ecranele m4-07, m4-08; pasul M4.8): ciorna cu sursele si tintele, validarea cu sumele mutate pe regim
// calculate aici (rotunjirea firmei, diferenta pe ultima tinta), jurnalul MERGE_/SPLIT_OUT pe surse si _IN pe fisele noi, planul refacut din luna
// efectului si evenimentul MijlocFixRestructurat. Sursele si tintele sunt din aceeasi grupa, deci fara nota contabila.

/// <summary>O fisa sursa: soldurile BOOK curente.</summary>
public sealed record AssetRestructureSourceData(long Id, short LineNumber, long AssetId, string InventoryNumber, string AssetName, byte AssetStatus,
    string AssetGroupCode, decimal GrossValue, decimal AccumulatedDepreciation);

/// <summary>O fisa rezultata: noua (AssetId dupa validare) sau sursa care pastreaza o parte (KeepsSource), cu procentul sau valoarea bruta.</summary>
public sealed record AssetRestructureTargetData(long Id, short LineNumber, bool KeepsSource, long? AssetId, string? InventoryNumber, string? Name,
    decimal? SharePercent, decimal? GrossAmount, int? LocationId, string? LocationName, int? ResponsibleEmployeeId, int? CostCenterId,
    short? RemainingLifeMonths);

/// <summary>Compunerea sau descompunerea. Kind: MERGE, SPLIT. Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.</summary>
public sealed record AssetRestructureData(long Id, int TransactionTypeId, string TransactionCode, string RestructureKind, string? Number,
    DateOnly DocumentDate, DateOnly EffectiveMonth, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason,
    DateTime CreatedAt, int CreatedBy, IReadOnlyList<AssetRestructureSourceData> Sources, IReadOnlyList<AssetRestructureTargetData> Targets,
    IReadOnlyList<AssetValueDelta> Effects, byte[] RowVersion, long? TargetAssetId = null, string? TargetInventoryNumber = null, string? TargetName = null);

public sealed record AssetRestructureListItemDto(long Id, string? Number, DateOnly DocumentDate, DateOnly EffectiveMonth, string TransactionCode,
    string RestructureKind, byte Status, int SourceCount, int TargetCount);

public sealed record SavedAssetRestructure(long Id, byte[] RowVersion);

/// <summary>O tinta din cerere: sursa pastrata sau fisa noua, cu procentul sau valoarea bruta (numai la descompunere) si locul.</summary>
public sealed record RestructureTargetInput(bool KeepsSource, string? Name, decimal? SharePercent, decimal? GrossAmount, int? LocationId,
    int? ResponsibleEmployeeId, int? CostCenterId, short? RemainingLifeMonths);

public sealed record AssetRestructureRecord(long? Id, int CompanyId, int TransactionTypeId, string RestructureKind, DateOnly DocumentDate,
    DateOnly EffectiveMonth, string? Notes, IReadOnlyList<long> SourceAssetIds, IReadOnlyList<RestructureTargetInput> Targets, byte[]? RowVersion,
    long? TargetAssetId = null);

/// <summary>Soldul unei surse pe un regim.</summary>
public sealed record RestructureBalance(long AssetId, string BookCode, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment,
    decimal RevaluationReserve);

/// <summary>Repartizarea unei tinte (linia, sursa pastrata, procentul sau valoarea bruta).</summary>
public sealed record RestructureShare(short LineNumber, bool KeepsSource, decimal? SharePercent, decimal? GrossAmount);

/// <summary>Suma mutata de pe o sursa pe o tinta (linia ei), pe un regim; la tinta KeepsSource suma ramane pe sursa.</summary>
public sealed record RestructureMove(short TargetLineNumber, long SourceAssetId, string BookCode, decimal GrossDelta, decimal DepreciationDelta,
    decimal ImpairmentDelta, decimal ReserveDelta);

public sealed record RestructureInputs(IReadOnlyList<RestructureBalance> Balances, IReadOnlyList<RestructureShare> Targets);

public sealed record PostedAssetRestructure(IReadOnlyList<AssetValueDelta> Effects, byte[] RowVersion);

/// <summary>
/// Portul compunerilor (fa.usp_AssetRestructure_*). Erorile SQL: 65015 inexistenta, 65016 versiunea, 65401 starea fisei, 65402 luna amortizata,
/// 65405 starea documentului, 65406 date invalide, 65470/65471/65472/65473 compunerea, 65480/65481/65482 descompunerea, 65490 nu e ultima operatie.
/// </summary>
public interface IAssetRestructureStore
{
    Task<IReadOnlyList<AssetRestructureListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct);

    Task<AssetRestructureData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedAssetRestructure> SaveAsync(AssetRestructureRecord record, int userId, CancellationToken ct);

    Task<RestructureInputs> InputsAsync(int companyId, long id, CancellationToken ct);

    Task<PostedAssetRestructure> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyList<RestructureMove> moves,
        CancellationToken ct);

    Task<PostedAssetRestructure> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct);

    Task<SavedAssetRestructure> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

public static class RestructureKinds
{
    public const string Merge = "MERGE";
    public const string Split = "SPLIT";
    public const string MergeBehavior = "Restructure.Merge";
    public const string SplitBehavior = "Restructure.Split";

    public static string Behavior(string kind) => kind == Merge ? MergeBehavior : SplitBehavior;
}

/// <summary>
/// Sumele mutate (M4 3.4). Compunerea: toate soldurile fiecarei surse trec pe tinta unica. Descompunerea: fiecare tinta primeste, pe fiecare regim,
/// partea ei din brut, amortizare, depreciere si rezerva (procentul sau valoarea bruta raportata la brutul BOOK al sursei), rotunjita; ultima tinta
/// primeste diferenta, ca totalurile sa ramana exact cele ale sursei.
/// </summary>
public static class RestructureCalculator
{
    public static IReadOnlyList<RestructureMove> Compute(string kind, IReadOnlyList<RestructureBalance> balances, IReadOnlyList<RestructureShare> targets,
        Func<decimal, decimal> round)
    {
        ArgumentNullException.ThrowIfNull(balances);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(round);
        if (targets.Count == 0)
        {
            throw Invalid("Documentul nu are fișe rezultate.");
        }

        if (kind == RestructureKinds.Merge)
        {
            var line = targets[0].LineNumber;
            return [.. balances.Select(b => new RestructureMove(line, b.AssetId, b.BookCode, b.GrossValue, b.AccumulatedDepreciation, b.Impairment,
                b.RevaluationReserve))];
        }

        var ordered = targets.OrderBy(t => t.LineNumber).ToList();
        var sources = balances.Select(b => b.AssetId).Distinct().ToList();
        if (sources.Count != 1)
        {
            throw Invalid("Descompunerea are o singură fișă sursă.");
        }

        var ratios = Ratios(ordered, balances);
        var moves = new List<RestructureMove>(ordered.Count * balances.Count);
        foreach (var b in balances)
        {
            decimal gross = 0m, depreciation = 0m, impairment = 0m, reserve = 0m;
            for (var i = 0; i < ordered.Count; i++)
            {
                RestructureMove move;
                if (i == ordered.Count - 1)
                {
                    move = new RestructureMove(ordered[i].LineNumber, b.AssetId, b.BookCode, b.GrossValue - gross, b.AccumulatedDepreciation - depreciation,
                        b.Impairment - impairment, b.RevaluationReserve - reserve);
                }
                else
                {
                    var r = ratios[i];
                    move = new RestructureMove(ordered[i].LineNumber, b.AssetId, b.BookCode, round(b.GrossValue * r), round(b.AccumulatedDepreciation * r),
                        round(b.Impairment * r), round(b.RevaluationReserve * r));
                    gross += move.GrossDelta;
                    depreciation += move.DepreciationDelta;
                    impairment += move.ImpairmentDelta;
                    reserve += move.ReserveDelta;
                }

                moves.Add(move);
            }
        }

        return moves;
    }

    private static decimal[] Ratios(List<RestructureShare> targets, IReadOnlyList<RestructureBalance> balances)
    {
        if (targets.All(t => t.SharePercent is not null))
        {
            if (targets.Sum(t => t.SharePercent!.Value) != 100m)
            {
                throw Shares();
            }

            return [.. targets.Select(t => t.SharePercent!.Value / 100m)];
        }

        if (targets.All(t => t.GrossAmount is not null))
        {
            var gross = balances.FirstOrDefault(b => b.BookCode == AssetBooks.Book)?.GrossValue ?? 0m;
            if (gross <= 0m || targets.Sum(t => t.GrossAmount!.Value) != gross)
            {
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.SplitSharesInvalid,
                    $"Valorile brute ale fișelor rezultate fac împreună valoarea brută a sursei ({gross:N2}).");
            }

            return [.. targets.Select(t => t.GrossAmount!.Value / gross)];
        }

        throw Shares();
    }

    private static ErpException Shares() => new(ErpErrorKind.Validation, FixedAssetErrorCodes.SplitSharesInvalid,
        "Repartizarea folosește pe toate fișele rezultate fie procente care fac 100 %, fie valori brute.");

    private static ErpException Invalid(string message) => new(ErpErrorKind.Validation, OperationErrorCodes.Invalid, message);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetRestructures(byte? Status = null) : IQuery<IReadOnlyList<AssetRestructureListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetRestructure(long Id) : IQuery<AssetRestructureDto>;

/// <summary>Compunerea (CDM-CMP) sau descompunerea (CDM-DSC): sursele, tintele, data si luna efectului (implicit luna urmatoare). TargetAssetId: la
/// compunere, fisa existenta care primeste sursele (raspunsul 10); RemainingLifeMonths pe tinta = durata ramasa prelungita, gol = durata ei ramasa.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.RestructureCreate)]
[Audited("FixedAssets.AssetRestructure.Create")]
public sealed record CreateAssetRestructure(int TransactionTypeId, DateOnly DocumentDate, DateOnly? EffectiveMonth, string? Notes,
    IReadOnlyList<long> SourceAssetIds, IReadOnlyList<RestructureTargetInput> Targets, long? TargetAssetId = null) : ICommand<SavedAssetRestructure>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.RestructureCreate)]
[Audited("FixedAssets.AssetRestructure.Save")]
public sealed record SaveAssetRestructure(long Id, DateOnly DocumentDate, DateOnly? EffectiveMonth, string? Notes, IReadOnlyList<long> SourceAssetIds,
    IReadOnlyList<RestructureTargetInput> Targets, byte[] RowVersion, long? TargetAssetId = null) : ICommand<SavedAssetRestructure>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.RestructureValidate)]
[Audited("FixedAssets.AssetRestructure.Validate")]
public sealed record ValidateAssetRestructure(long Id, byte[] RowVersion) : ICommand<SavedAssetRestructure>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.OperationReverse)]
[Audited("FixedAssets.AssetRestructure.Reverse")]
public sealed record ReverseAssetRestructure(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedAssetRestructure>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.RestructureCreate)]
[Audited("FixedAssets.AssetRestructure.Cancel")]
public sealed record CancelAssetRestructure(long Id, byte[] RowVersion) : ICommand<SavedAssetRestructure>;

internal static class RestructureRules
{
    public static void Lines<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<long>>> sources,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<RestructureTargetInput>>> targets, Func<T, long?> existingTarget)
    {
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(sources).NotEmpty().WithName("sourceAssetIds").WithMessage("Alegeți fișele sursă.");
        validator.RuleFor(sources).Must(a => a is null || a.Count() <= 100).WithName("sourceAssetIds").WithMessage("Un document are cel mult 100 de surse.");
        validator.RuleFor(sources).Must(a => a is null || a.Distinct().Count() == a.Count()).WithName("sourceAssetIds")
            .WithMessage("O fișă apare de două ori între surse.");
        validator.RuleFor(targets).NotEmpty().WithName("targets").WithMessage("Adăugați fișele rezultate.");
        validator.RuleFor(targets).Must(t => t is null || t.Count() <= 100).WithName("targets").WithMessage("Un document are cel mult 100 de fișe rezultate.");
        validator.RuleForEach(targets).Must((root, t) => t.KeepsSource || existingTarget(root) is not null || !string.IsNullOrWhiteSpace(t.Name))
            .WithName("name").WithMessage("Fișa nouă cere denumirea.");
        validator.RuleForEach(targets).ChildRules(t =>
        {
            t.RuleFor(x => x.Name).MaximumLength(200).WithName("name").WithMessage("Denumirea are cel mult 200 de caractere.");
            t.RuleFor(x => x.SharePercent).GreaterThan(0m).LessThan(100m).When(x => x.SharePercent is not null).WithName("sharePercent")
                .WithMessage("Procentul este între 0 și 100.");
            t.RuleFor(x => x.GrossAmount).GreaterThan(0m).When(x => x.GrossAmount is not null).WithName("grossAmount")
                .WithMessage("Valoarea brută este pozitivă.");
            t.RuleFor(x => x.RemainingLifeMonths).InclusiveBetween((short)1, (short)1200).When(x => x.RemainingLifeMonths is not null)
                .WithName("remainingLifeMonths").WithMessage("Durata rămasă este între 1 și 1200 de luni.");
        });
    }

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Compunerea sau descompunerea nu există în firma curentă.");

    public static DateOnly DefaultEffect(DateOnly date) => new DateOnly(date.Year, date.Month, 1).AddMonths(1);

    public static IReadOnlyList<RestructureTargetInput> Clean(IReadOnlyList<RestructureTargetInput> targets) =>
        [.. targets.Select(t => t with { Name = TransferErrors.Text(t.Name) })];
}

internal sealed class CreateAssetRestructureValidator : AbstractValidator<CreateAssetRestructure>
{
    public CreateAssetRestructureValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        RestructureRules.Lines(this, x => x.Notes, x => x.SourceAssetIds, x => x.Targets, x => x.TargetAssetId);
    }
}

internal sealed class SaveAssetRestructureValidator : AbstractValidator<SaveAssetRestructure>
{
    public SaveAssetRestructureValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        RestructureRules.Lines(this, x => x.Notes, x => x.SourceAssetIds, x => x.Targets, x => x.TargetAssetId);
    }
}

internal sealed class ReverseAssetRestructureValidator : AbstractValidator<ReverseAssetRestructure>
{
    public ReverseAssetRestructureValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class AssetRestructureQueryHandlers(IAssetRestructureStore store, ICurrentContext context)
    : IQueryHandler<GetAssetRestructures, IReadOnlyList<AssetRestructureListItemDto>>, IQueryHandler<GetAssetRestructure, AssetRestructureDto>
{
    public Task<IReadOnlyList<AssetRestructureListItemDto>> Handle(GetAssetRestructures request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, cancellationToken);

    public async Task<AssetRestructureDto> Handle(GetAssetRestructure request, CancellationToken cancellationToken) =>
        (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RestructureRules.NotFound()).ToDto();
}

internal sealed class AssetRestructureCommandHandlers(IAssetRestructureStore store, ITransactionTypeService transactions, INumberSeriesService numbers,
    OperationPeriodGuard periods, DepreciationPlanService plans, IPrecisionService precision, IOutbox outbox, ICurrentContext context, TimeProvider time,
    IAuditScope audit)
    : ICommandHandler<CreateAssetRestructure, SavedAssetRestructure>, ICommandHandler<SaveAssetRestructure, SavedAssetRestructure>,
    ICommandHandler<ValidateAssetRestructure, SavedAssetRestructure>, ICommandHandler<ReverseAssetRestructure, SavedAssetRestructure>,
    ICommandHandler<CancelAssetRestructure, SavedAssetRestructure>
{
    public async Task<SavedAssetRestructure> Handle(CreateAssetRestructure request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        var kind = tx.Behavior switch
        {
            RestructureKinds.MergeBehavior => RestructureKinds.Merge,
            RestructureKinds.SplitBehavior => RestructureKinds.Split,
            _ => null,
        };
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetRestructure || kind is null)
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, $"Tranzacția {tx.Code} nu compune și nu descompune fișe.");
        }

        var saved = await store.SaveAsync(new AssetRestructureRecord(null, context.CompanyId, tx.Id, kind, request.DocumentDate,
            request.EffectiveMonth ?? RestructureRules.DefaultEffect(request.DocumentDate), TransferErrors.Text(request.Notes), request.SourceAssetIds,
            RestructureRules.Clean(request.Targets), null, request.TargetAssetId), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetRestructure", saved.Id,
            new { tx.Code, request.DocumentDate, Sources = request.SourceAssetIds.Count, Targets = request.Targets.Count });
        return saved;
    }

    public async Task<SavedAssetRestructure> Handle(SaveAssetRestructure request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RestructureRules.NotFound();
        var saved = await store.SaveAsync(new AssetRestructureRecord(document.Id, context.CompanyId, document.TransactionTypeId, document.RestructureKind,
            request.DocumentDate, request.EffectiveMonth ?? RestructureRules.DefaultEffect(request.DocumentDate), TransferErrors.Text(request.Notes),
            request.SourceAssetIds, RestructureRules.Clean(request.Targets), request.RowVersion, request.TargetAssetId), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetRestructure", saved.Id,
            new { request.DocumentDate, Sources = request.SourceAssetIds.Count, Targets = request.Targets.Count });
        return saved;
    }

    public async Task<SavedAssetRestructure> Handle(ValidateAssetRestructure request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RestructureRules.NotFound();
        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        var inputs = await store.InputsAsync(context.CompanyId, document.Id, cancellationToken).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var moves = RestructureCalculator.Compute(document.RestructureKind, inputs.Balances, inputs.Targets, v => precision.RoundAmount(v, info));
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetRestructure, document.DocumentDate, cancellationToken)
            .ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, number.Formatted, moves, cancellationToken)
            .ConfigureAwait(false);
        await PlanAsync(document, posted, cancellationToken).ConfigureAwait(false);
        await EnqueueAsync(document with { Number = number.Formatted }, posted.Effects, reversal: false, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetRestructure", document.Id,
            new { Validated = true, document.RestructureKind, document.EffectiveMonth, Assets = posted.Effects.Select(e => e.AssetId).Distinct().Count() });
        return new SavedAssetRestructure(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetRestructure> Handle(ReverseAssetRestructure request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw RestructureRules.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        await PlanAsync(document, posted, cancellationToken).ConfigureAwait(false);
        var negated = posted.Effects.Select(e => e with
        {
            GrossDelta = -e.GrossDelta, DepreciationDelta = -e.DepreciationDelta, ImpairmentDelta = -e.ImpairmentDelta, ReserveDelta = -e.ReserveDelta,
        }).ToList();
        await EnqueueAsync(document, negated, reversal: true, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetRestructure", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedAssetRestructure(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetRestructure> Handle(CancelAssetRestructure request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetRestructure", request.Id, new { Cancelled = true });
        return saved;
    }

    /// <summary>
    /// Planul fiselor ramase active din luna efectului: sursa micsorata si fisele noi (valoarea ramasa pe durata ramasa). Sursele compuse (starea 7)
    /// si fisele stornate (starea 9) nu mai au plan; dupa stornare sursele isi refac planul.
    /// </summary>
    private Task PlanAsync(AssetRestructureData document, PostedAssetRestructure posted, CancellationToken ct)
    {
        var assets = posted.Effects.Select(e => e.AssetId).Distinct().ToList();
        return plans.RebuildAsync(assets, FixedAssetDocumentTypes.AssetRestructure, document.Id, ct, effectiveMonth: document.EffectiveMonth);
    }

    private Task EnqueueAsync(AssetRestructureData document, IReadOnlyList<AssetValueDelta> effects, bool reversal, CancellationToken ct) =>
        outbox.EnqueueAsync(new MijlocFixRestructurat(document.Id, document.Number ?? string.Empty, document.RestructureKind, document.DocumentDate,
            document.EffectiveMonth, reversal, effects) with { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct);
}
