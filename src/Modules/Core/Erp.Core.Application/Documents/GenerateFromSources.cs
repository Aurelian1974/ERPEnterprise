using System.Globalization;
using Erp.Core.Contracts;
using FluentValidation;
using MediatR;

namespace Erp.Core.Application.Documents;

// Asistentul de generare si validarea comuna a comenzilor de generare (02.01, 3.6.4 si 3.6.5; pasul A0.2).

// GenerationPick, IGenerateFromSources si GenerateFromSourcesCommand<TDest> sunt in Erp.Core.Contracts (DocumentLinks.cs): modulele destinatie, care nu pot
// depinde de Erp.Core.Application (NET-01), le deriva de acolo, iar validarea comuna de mai jos se aplica oricarei cereri care implementeaza IGenerateFromSources.

/// <summary>Verificarile comune ale unei generari (3.6.5): erorile 50041–50045, inainte ca modulul destinatie sa scrie ceva.</summary>
public sealed class GenerationValidator(
    ITransactionTypeService transactions,
    ITransactionBehaviorCatalog behaviors,
    IDocumentLinkService links,
    IEnumerable<ILinkableDocumentSource> sources)
{
    /// <summary>Tranzactia activa a firmei, permisa utilizatorului curent (50041, 50042); cu sursele ei.</summary>
    public async Task<TransactionTypeDto> RequireUsableAsync(int companyId, int transactionTypeId, CancellationToken ct)
    {
        var transaction = await transactions.GetAsync(transactionTypeId, ct).ConfigureAwait(false);
        if (!transaction.IsActive || (transaction.CompanyId is { } owner && owner != companyId))
        {
            throw ErpException.Conflict(DocumentLinkErrorCodes.TransactionTypeInactive,
                $"Tranzacția {transaction.Code} este inactivă sau nu aparține firmei curente.");
        }

        var visible = await transactions.ListForUserAsync(companyId, transaction.DocumentType, ct).ConfigureAwait(false);
        if (visible.All(t => t.Id != transaction.Id))
        {
            throw new ErpException(ErpErrorKind.Forbidden, DocumentLinkErrorCodes.TransactionNotAllowed,
                $"Nu aveți dreptul să folosiți tranzacția {transaction.Code}.");
        }

        return transaction;
    }

    public ILinkableDocumentSource RequireSource(string documentType) =>
        sources.FirstOrDefault(s => string.Equals(s.DocumentType, documentType, StringComparison.Ordinal))
        ?? throw ErpException.Conflict(DocumentLinkErrorCodes.SourceTypeNotAllowed,
            $"Documentele de tipul {documentType} nu pot fi preluate: modulul lor nu le expune ca surse.");

    /// <summary>Maximul preluabil dintr-o linie: disponibilul plus toleranta tranzactiei pe cantitatea liniei (3.6.2); gol cand consumul nu e limitat.</summary>
    public decimal? MaxTakeable(TransactionTypeDto transaction, AvailableLine line) =>
        transaction.LimitsConsumption ? line.Available + (line.Total * ToleranceFor(transaction) / 100m) : null;

    public decimal ToleranceFor(TransactionTypeDto transaction) =>
        behaviors.Find(transaction.Behavior) is { ForbidsTolerance: true } ? 0m : transaction.OverTolerancePct;

    public async Task ValidateAsync(int companyId, int transactionTypeId, IReadOnlyList<GenerationPick> picks, CancellationToken ct,
        bool picksInSourceUom = false)
    {
        EnsureSizes(picks);
        var transaction = await RequireUsableAsync(companyId, transactionTypeId, ct).ConfigureAwait(false);
        if (transaction.Mode == TransactionMode.Manual)
        {
            if (picks.Count > 0)
            {
                throw ErpException.Conflict(DocumentLinkErrorCodes.SourceTypeNotAllowed, $"Tranzacția {transaction.Code} este manuală: nu preia surse.");
            }

            return;
        }

        var byType = transaction.Sources.ToDictionary(s => s.SourceDocumentType, StringComparer.Ordinal);
        foreach (var type in picks.Select(p => p.SourceDocumentType).Distinct(StringComparer.Ordinal))
        {
            if (!byType.ContainsKey(type))
            {
                throw ErpException.Conflict(DocumentLinkErrorCodes.SourceTypeNotAllowed,
                    $"Tranzacția {transaction.Code} nu preia documente de tipul {type}.");
            }
        }

        foreach (var required in transaction.Sources.Where(s => s.IsRequired))
        {
            if (picks.All(p => p.SourceDocumentType != required.SourceDocumentType))
            {
                throw new ErpException(ErpErrorKind.Validation, "CORE_INVALID_REFERENCE",
                    $"Tranzacția {transaction.Code} cere cel puțin un document de tipul {required.SourceDocumentType}.");
            }
        }

        var keys = new List<SourceLineKey>();
        foreach (var group in picks.GroupBy(p => p.SourceDocumentType, StringComparer.Ordinal))
        {
            var spec = byType[group.Key];
            var source = RequireSource(group.Key);
            var rows = await source.GetLinesAsync(companyId, group.Select(p => p.SourceDocumentId).Distinct().ToList(), ct).ConfigureAwait(false);
            foreach (var pick in group)
            {
                var row = rows.FirstOrDefault(r => r.DocumentId == pick.SourceDocumentId && r.LineId == pick.SourceLineId)
                    ?? throw new ErpException(ErpErrorKind.Validation, "CORE_INVALID_REFERENCE",
                        $"Linia {Describe(pick)} a documentului {pick.SourceDocumentType} nu există în firma curentă.");
                if (spec.AllowedStatuses.Count > 0 && !spec.AllowedStatuses.Contains(row.DocumentStatus))
                {
                    throw ErpException.Conflict(DocumentLinkErrorCodes.SourceStatusInvalid,
                        $"Documentul sursă {pick.SourceDocumentType} {pick.SourceDocumentId.ToString(CultureInfo.InvariantCulture)} nu e într-o stare în care poate fi preluat.");
                }

                if (Taken(pick, spec.Measure) is not > 0m)
                {
                    throw new ErpException(ErpErrorKind.Validation, "CORE_INVALID_REFERENCE",
                        $"Cantitatea de preluat din linia {Describe(pick)} trebuie să fie pozitivă.");
                }

                keys.Add(new SourceLineKey(source.Module, pick.SourceDocumentType, pick.SourceDocumentId, pick.SourceLineId,
                    transaction.ConsumptionGroup ?? string.Empty));
            }
        }

        // Cantitatile in UM-ul sursei nu se pot compara aici cu disponibilul; le verifica ConsumeAsync, dupa ce handler-ul le-a transformat.
        if (!transaction.LimitsConsumption || keys.Count == 0 || picksInSourceUom)
        {
            return;
        }

        var available = (await links.GetAvailableAsync(keys, ct).ConfigureAwait(false))
            .ToDictionary(a => (a.Line.DocumentType, a.Line.DocumentId, a.Line.LineId));
        foreach (var line in picks.GroupBy(p => (p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId)))
        {
            var spec = byType[line.Key.SourceDocumentType];
            var total = line.Sum(p => Taken(p, spec.Measure) ?? 0m);
            var row = available[(line.Key.SourceDocumentType, line.Key.SourceDocumentId, line.Key.SourceLineId)];
            var max = MaxTakeable(transaction, row)!.Value;
            if (total > max)
            {
                throw ErpException.Conflict(DocumentLinkErrorCodes.LinkQtyExceeded,
                    $"Din linia {Describe(line.First())} se pot prelua cel mult {max.ToString("0.######", CultureInfo.InvariantCulture)}; s-au cerut " +
                    $"{total.ToString("0.######", CultureInfo.InvariantCulture)}.");
            }
        }
    }

    /// <summary>
    /// Alegerile se aduna aici si se inmultesc in handler-ele modulelor: una uriasa ar depasi tipul decimal (500 in loc de 400, NET-10). Numarul de
    /// zecimale nu se limiteaza: maximul preluabil, cu toleranta, poate avea mai multe decat coloana.
    /// </summary>
    private static void EnsureSizes(IReadOnlyList<GenerationPick> picks)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var i = 0; i < picks.Count; i++)
        {
            foreach (var (field, value) in new[] { ("qty", picks[i].Qty), ("amount", picks[i].Amount), ("amountRon", picks[i].AmountRon) })
            {
                if (value is { } number && !PreviewLimits.Fits(number))
                {
                    errors[$"picks[{i.ToString(CultureInfo.InvariantCulture)}].{field}"] = ["Valoarea de preluat este prea mare."];
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new ErpValidationException(errors);
        }
    }

    private static decimal? Taken(GenerationPick pick, LinkMeasure measure) => measure switch
    {
        LinkMeasure.Quantity => pick.Qty,
        LinkMeasure.Amount => pick.Amount,
        _ => pick.AmountRon,
    };

    private static string Describe(GenerationPick pick) =>
        $"{pick.SourceDocumentId.ToString(CultureInfo.InvariantCulture)}" +
        (pick.SourceLineId is { } line ? $"/{line.ToString(CultureInfo.InvariantCulture)}" : string.Empty);
}

/// <summary>
/// Validarea comuna a comenzilor de generare (3.6.5): in tranzactia comenzii, inaintea handler-ului modulului destinatie. Se aplica doar
/// cererilor care implementeaza <see cref="IGenerateFromSources"/>.
/// </summary>
internal sealed class GenerateFromSourcesBehavior<TRequest, TResponse>(GenerationValidator validator, ICurrentContext context)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull, IGenerateFromSources
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        await validator.ValidateAsync(context.CompanyId, request.TransactionTypeId, request.Picks, cancellationToken, request.PicksInSourceUom).ConfigureAwait(false);
        return await next(cancellationToken).ConfigureAwait(false);
    }
}

// ---- Interogarile asistentului (pasii 1–3) ----

/// <summary>Pasul 1: tranzactiile active ale utilizatorului pe tipul de document, cu implicita lui.</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record ListTransactionsForDocument(string DocumentType) : IQuery<IReadOnlyList<TransactionTypeDto>>;

/// <summary>O tranzactie cu sursele ei, daca utilizatorul o poate folosi (50041, 50042).</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record GetTransactionForGeneration(int TransactionTypeId) : IQuery<TransactionTypeDto>;

/// <summary>Pasul 2: documentele sursa cu disponibil, filtrate de tranzactie si de antetul deja completat.</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record FindGenerationSources(int TransactionTypeId, string SourceDocumentType, int? PartnerId = null, int? WarehouseId = null,
    string? CurrencyCode = null) : IQuery<IReadOnlyList<SourceDocumentRow>>;

/// <summary>O linie propusa la pasul 3: totalul, ce s-a preluat deja, ce e in ciorne, restul si maximul preluabil (cu toleranta).</summary>
public sealed record GenerationLineDto(long DocumentId, long? LineId, string? Label, string? Unit, decimal Total, decimal Consumed, decimal InDraft,
    decimal Closed, decimal Available, decimal? MaxTakeable, decimal OverTolerancePct);

/// <summary>Pasul 3: liniile documentelor sursa bifate.</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record GetGenerationLines(int TransactionTypeId, string SourceDocumentType, IReadOnlyList<long> DocumentIds)
    : IQuery<IReadOnlyList<GenerationLineDto>>;

internal sealed class GetGenerationLinesValidator : AbstractValidator<GetGenerationLines>
{
    public GetGenerationLinesValidator()
    {
        RuleFor(x => x.DocumentIds).NotEmpty().WithMessage("Alegeți cel puțin un document sursă.");
        RuleFor(x => x.DocumentIds.Count).LessThanOrEqualTo(200).WithMessage("Se pot alege cel mult 200 de documente.");
    }
}

/// <summary>Pasul 3: cat din linie reprezinta depasirea disponibilului, in procente (3.6.4), pentru cantitatile scrise; numai de afisat, fara date citite.</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record PreviewGenerationExcess(IReadOnlyList<GenerationExcessLine> Lines) : IQuery<IReadOnlyList<GenerationExcessPercent>>;

public sealed record GenerationExcessLine(decimal Total, decimal Excess);

/// <summary>Procentul unei linii, in ordinea ceruta; obiect, nu zecimala goala, ca sa circule ca text (NET-25).</summary>
public sealed record GenerationExcessPercent(decimal Percent);

public sealed class PreviewGenerationExcessValidator : AbstractValidator<PreviewGenerationExcess>
{
    public PreviewGenerationExcessValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Lipsesc liniile.");
        RuleForEach(x => x.Lines).Must(l => l is not null && l.Total > 0m && PreviewLimits.Accepts(l.Total) && PreviewLimits.Accepts(l.Excess))
            .WithMessage("Cantitatea liniei sau depășirea nu este validă.");
    }
}

internal sealed class PreviewGenerationExcessHandler : IQueryHandler<PreviewGenerationExcess, IReadOnlyList<GenerationExcessPercent>>
{
    public Task<IReadOnlyList<GenerationExcessPercent>> Handle(PreviewGenerationExcess request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GenerationExcessPercent>>(
            [.. request.Lines.Select(l => new GenerationExcessPercent(decimal.Round(l.Excess / l.Total * 100m, 2, MidpointRounding.AwayFromZero)))]);
}

internal sealed class ListTransactionsForDocumentHandler(ITransactionTypeService transactions, ICurrentContext context)
    : IQueryHandler<ListTransactionsForDocument, IReadOnlyList<TransactionTypeDto>>
{
    public Task<IReadOnlyList<TransactionTypeDto>> Handle(ListTransactionsForDocument request, CancellationToken cancellationToken) =>
        transactions.ListForUserAsync(context.CompanyId, request.DocumentType, cancellationToken);
}

internal sealed class GetTransactionForGenerationHandler(GenerationValidator validator, ICurrentContext context)
    : IQueryHandler<GetTransactionForGeneration, TransactionTypeDto>
{
    public Task<TransactionTypeDto> Handle(GetTransactionForGeneration request, CancellationToken cancellationToken) =>
        validator.RequireUsableAsync(context.CompanyId, request.TransactionTypeId, cancellationToken);
}

internal sealed class FindGenerationSourcesHandler(GenerationValidator validator, ICurrentContext context)
    : IQueryHandler<FindGenerationSources, IReadOnlyList<SourceDocumentRow>>
{
    public async Task<IReadOnlyList<SourceDocumentRow>> Handle(FindGenerationSources request, CancellationToken cancellationToken)
    {
        var transaction = await validator.RequireUsableAsync(context.CompanyId, request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var spec = SourceOf(transaction, request.SourceDocumentType);
        var source = validator.RequireSource(request.SourceDocumentType);
        return await source.FindAvailableAsync(new SourceQuery(context.CompanyId, transaction.ConsumptionGroup ?? string.Empty, spec.AllowedStatuses,
            spec.FilterCode, request.PartnerId, request.WarehouseId, request.CurrencyCode), cancellationToken).ConfigureAwait(false);
    }

    internal static TransactionSourceDto SourceOf(TransactionTypeDto transaction, string sourceDocumentType) =>
        transaction.Sources.FirstOrDefault(s => s.SourceDocumentType == sourceDocumentType)
        ?? throw ErpException.Conflict(DocumentLinkErrorCodes.SourceTypeNotAllowed,
            $"Tranzacția {transaction.Code} nu preia documente de tipul {sourceDocumentType}.");
}

internal sealed class GetGenerationLinesHandler(GenerationValidator validator, IDocumentLinkService links, ICurrentContext context)
    : IQueryHandler<GetGenerationLines, IReadOnlyList<GenerationLineDto>>
{
    public async Task<IReadOnlyList<GenerationLineDto>> Handle(GetGenerationLines request, CancellationToken cancellationToken)
    {
        var transaction = await validator.RequireUsableAsync(context.CompanyId, request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var spec = FindGenerationSourcesHandler.SourceOf(transaction, request.SourceDocumentType);
        var source = validator.RequireSource(request.SourceDocumentType);
        var rows = await source.GetLinesAsync(context.CompanyId, request.DocumentIds, cancellationToken).ConfigureAwait(false);
        rows = rows.Where(r => spec.AllowedStatuses.Count == 0 || spec.AllowedStatuses.Contains(r.DocumentStatus)).ToList();
        if (rows.Count == 0)
        {
            return [];
        }

        var group = transaction.ConsumptionGroup ?? string.Empty;
        var available = (await links.GetAvailableAsync(
                rows.Select(r => new SourceLineKey(source.Module, request.SourceDocumentType, r.DocumentId, r.LineId, group)).ToList(),
                cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => (a.Line.DocumentId, a.Line.LineId));
        var tolerance = validator.ToleranceFor(transaction);
        return rows.Select(r =>
        {
            var line = available[(r.DocumentId, r.LineId)];
            return new GenerationLineDto(r.DocumentId, r.LineId, r.Label, r.Unit, line.Total, line.Consumed, line.InDraft, line.Closed, line.Available,
                validator.MaxTakeable(transaction, line), tolerance);
        }).ToList();
    }
}
