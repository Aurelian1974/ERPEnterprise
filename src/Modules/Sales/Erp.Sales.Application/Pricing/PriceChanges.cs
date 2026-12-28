using Erp.Core.Contracts;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Pricing;

/// <summary>Metoda modificarii (V2 3.3): 1 procent · 2 suma · 3 pret nou scris pe rand · 4 copiere din alta lista, cu procent.</summary>
public enum PriceChangeMethod : byte
{
    Percent = 1,
    Amount = 2,
    NewPrice = 3,
    CopyFromList = 4,
}

/// <summary>Starea modificarii: 1 ciorna · 2 de aprobat · 3 aprobata (programata) · 4 aplicata (in vigoare) · 9 anulata.</summary>
public enum PriceChangeStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Applied = 4,
    Cancelled = 9,
}

public sealed record PriceChangeDto(int Id, string Number, int PriceListId, string PriceListCode, string PriceListName, PriceListKind PriceListKind,
    string CurrencyCode, string Name, DateOnly EffectiveFrom, DateOnly? EffectiveTo, PriceChangeMethod Method, decimal? Value, int? SourcePriceListId,
    string? SourcePriceListCode, int? RoundingRuleId, int? FilterItemGroupId, int? FilterItemId, PriceChangeStatus Status, int PreparedBy, string PreparedByName,
    DateTime? SubmittedAt, int? ApprovedBy, string? ApprovedByName, DateTime? ApprovedAt, DateTime? AppliedAt, DateTime? CancelledAt, string? Notes,
    DateTime CreatedAt, int LineCount, byte[] RowVersion);

/// <summary>Un rand al modificarii: tinta, pragul, pretul vechi (in vigoare la EffectiveFrom), cel calculat si cel final (corectabil), costul (V2.2).</summary>
public sealed record PriceChangeLineDto(long? Id, int? ItemVariantId, int? ItemId, string? VariantCode, string? VariantName, string ItemCode, string ItemName,
    decimal MinQty, decimal? OldPrice, decimal? CalculatedPrice, decimal NewPrice, decimal? MinPrice, decimal? UnitCostRon, bool IsExcluded)
{
    /// <summary>Variatia fata de pretul vechi, in procente cu o zecimala; null fara pret vechi.</summary>
    public decimal? ChangePct => OldPrice is { } old ? AnalysisMath.ChangePct(NewPrice, old) : null;
}

public sealed record PriceChangeDetail(PriceChangeDto Header, IReadOnlyList<PriceChangeLineDto> Lines);

/// <summary>Un rand propus (sales.usp_PriceChange_Candidates): BasePrice e pretul la care se aplica metoda.</summary>
public sealed record PriceChangeCandidate(int? ItemVariantId, int? ItemId, string? VariantCode, string? VariantName, string ItemCode, string ItemName,
    decimal MinQty, decimal? OldPrice, decimal BasePrice, decimal? MinPrice);

/// <summary>Randul trimis la salvare.</summary>
public sealed record PriceChangeLineInput(int? ItemVariantId, int? ItemId, decimal MinQty, decimal? OldPrice, decimal? CalculatedPrice, decimal NewPrice,
    decimal? MinPrice, bool IsExcluded);

/// <summary>O modificare aplicata acum de jobul zilnic, cu preturile ei.</summary>
public sealed record AppliedPriceChange(int PriceListId, PriceListKind Kind, DateOnly EffectiveFrom, IReadOnlyList<PriceChangedItem> Prices);

/// <summary>Accesul la date pentru modificarile de pret (sales.usp_PriceChange_*).</summary>
public interface IPriceChangeStore
{
    Task<IReadOnlyList<PriceChangeCandidate>> CandidatesAsync(int companyId, int priceListId, DateOnly onDate, int? sourcePriceListId, int? filterItemGroupId,
        int? filterItemId, CancellationToken ct);

    Task<IReadOnlyList<PriceChangeDto>> ListAsync(int companyId, int? priceListId, PriceChangeStatus? status, CancellationToken ct);

    Task<PriceChangeDetail?> GetAsync(int companyId, int id, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SavePriceChange change, string? number, DateOnly today, int userId, CancellationToken ct);

    /// <summary>1 trimitere · 2 intoarcere in ciorna · 3 anulare.</summary>
    Task<SalesSaved> SetStatusAsync(int companyId, int id, byte action, byte[] rowVersion, DateOnly today, int userId, CancellationToken ct);

    Task<(SalesSaved Saved, PriceChangeStatus Status)> ApproveAsync(int companyId, int id, byte[] rowVersion, DateOnly today, int userId, CancellationToken ct);

    Task<IReadOnlyList<int>> ApplyDueAsync(int companyId, DateOnly today, int userId, CancellationToken ct);

    Task<AppliedPriceChange?> PricesAsync(int companyId, int priceChangeId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceChanges(int? PriceListId = null, PriceChangeStatus? Status = null) : IQuery<IReadOnlyList<PriceChangeDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceListView)]
public sealed record GetPriceChange(int Id) : IQuery<PriceChangeDetail>;

/// <summary>
/// Randurile calculate ale unei modificari (V2 3.3), fara a o salva: liniile permanente ale listei (sau ale listei sursa) din filtru, cu pretul nou
/// calculat dupa metoda si rotunjit cu regula aleasa (implicit a listei; fara regula, la precizia listei). La metoda 3 pretul nou porneste de la cel vechi.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangePrepare)]
public sealed record PreviewPriceChange(int PriceListId, DateOnly EffectiveFrom, PriceChangeMethod Method, decimal? Value, int? SourcePriceListId,
    int? RoundingRuleId, int? FilterItemGroupId, int? FilterItemId) : IQuery<IReadOnlyList<PriceChangeLineDto>>;

/// <summary>Pretul vechi si cel nou al unui rand corectat in formular.</summary>
public sealed record PriceVariationInput(decimal OldPrice, decimal NewPrice);

/// <summary>Variatiile procentuale ale preturilor corectate in formular, inainte de salvare (UI-05), in ordinea randurilor trimise.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangePrepare)]
public sealed record PreviewPriceVariations(IReadOnlyList<PriceVariationInput> Lines) : IQuery<IReadOnlyList<PriceVariation>>;

public sealed record PriceVariation(decimal? ChangePct);

/// <summary>Salveaza o modificare in ciorna (numarul MPV se aloca la prima salvare); cine o creeaza o pregateste.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangePrepare)]
[Audited("Sales.PriceChange.Save")]
public sealed record SavePriceChange(int? Id, int PriceListId, string Name, DateOnly EffectiveFrom, DateOnly? EffectiveTo, PriceChangeMethod Method,
    decimal? Value, int? SourcePriceListId, int? RoundingRuleId, int? FilterItemGroupId, int? FilterItemId, string? Notes,
    IReadOnlyList<PriceChangeLineInput> Lines, byte[]? RowVersion = null) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangePrepare)]
[Audited("Sales.PriceChange.Submit")]
public sealed record SubmitPriceChange(int Id, byte[] RowVersion) : ICommand<SalesSaved>;

/// <summary>Aprobatorul intoarce modificarea in ciorna, pentru corecturi.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangeApprove)]
[Audited("Sales.PriceChange.Return")]
public sealed record ReturnPriceChange(int Id, byte[] RowVersion) : ICommand<SalesSaved>;

/// <summary>Aproba modificarea: liniile noi se scriu in lista de la EffectiveFrom (52116 pentru cine a pregatit-o).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangeApprove)]
[Audited("Sales.PriceChange.Approve")]
public sealed record ApprovePriceChange(int Id, byte[] RowVersion) : ICommand<SalesSaved>;

/// <summary>Anuleaza o modificare neintrata in vigoare (cea aprobata isi sterge liniile scrise si redeschide preturile vechi).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangePrepare)]
[Audited("Sales.PriceChange.Cancel")]
public sealed record CancelPriceChange(int Id, byte[] RowVersion) : ICommand<SalesSaved>;

/// <summary>Jobul zilnic al unei firme (00:05), in contextul de sistem: modificarile aprobate cu data azi intra in vigoare si se publica preturile noi.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.PriceChangeApprove)]
public sealed record ApplyDuePriceChanges(DateOnly Today) : ICommand<int>;

internal sealed class PreviewPriceVariationsValidator : AbstractValidator<PreviewPriceVariations>
{
    public PreviewPriceVariationsValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => PreviewLimits.Accepts(l.OldPrice) && PreviewLimits.Accepts(l.NewPrice))
            .WithMessage("Prețurile nu sunt negative și au cel mult 13 cifre întregi și 6 zecimale.");
    }
}

internal sealed class PreviewPriceChangeValidator : AbstractValidator<PreviewPriceChange>
{
    public PreviewPriceChangeValidator()
    {
        RuleFor(x => x.Method).IsInEnum().WithMessage("Alegeți metoda modificării.");
        RuleFor(x => x.Value).NotNull().When(x => x.Method != PriceChangeMethod.NewPrice).WithMessage("Completați procentul sau suma.");
        RuleFor(x => x.SourcePriceListId).NotNull().When(x => x.Method == PriceChangeMethod.CopyFromList).WithMessage("Alegeți lista sursă.");
        RuleFor(x => x.Value).GreaterThan(-100m).When(x => x.Method is PriceChangeMethod.Percent or PriceChangeMethod.CopyFromList)
            .WithMessage("Procentul e mai mare de −100 %.");
    }
}

internal sealed class SavePriceChangeValidator : AbstractValidator<SavePriceChange>
{
    public SavePriceChangeValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).WithMessage("Denumirea are între 1 și 150 de caractere.");
        RuleFor(x => x.Method).IsInEnum().WithMessage("Alegeți metoda modificării.");
        RuleFor(x => x.Value).NotNull().When(x => x.Method != PriceChangeMethod.NewPrice).WithMessage("Completați procentul sau suma.");
        RuleFor(x => x.SourcePriceListId).NotNull().When(x => x.Method == PriceChangeMethod.CopyFromList).WithMessage("Alegeți lista sursă.");
        RuleFor(x => x.SourcePriceListId).Null().When(x => x.Method != PriceChangeMethod.CopyFromList).WithMessage("Lista sursă e doar pentru copiere.");
        RuleFor(x => x.EffectiveTo).Must((c, to) => to is null || to >= c.EffectiveFrom).WithMessage("Sfârșitul e după început.");
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => (l.ItemVariantId is null) != (l.ItemId is null)).WithMessage("Fiecare rând are exact o țintă: o variantă sau un model.");
        RuleForEach(x => x.Lines).Must(l => l.NewPrice >= 0m && l.MinQty >= 0m).WithMessage("Prețurile și pragurile nu sunt negative.");
    }
}

internal sealed class GetPriceChangesHandler(IPriceChangeStore store, ICurrentContext context) : IQueryHandler<GetPriceChanges, IReadOnlyList<PriceChangeDto>>
{
    public Task<IReadOnlyList<PriceChangeDto>> Handle(GetPriceChanges request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PriceListId, request.Status, cancellationToken);
}

internal sealed class GetPriceChangeHandler(IPriceChangeStore store, ICurrentContext context) : IQueryHandler<GetPriceChange, PriceChangeDetail>
{
    public async Task<PriceChangeDetail> Handle(GetPriceChange request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Modificarea de preț nu există în firmă.");
}

internal sealed class PreviewPriceChangeHandler(IPriceChangeStore store, IPriceListStore lists, IPrecisionService precision, ICurrentContext context,
    TimeProvider time) : IQueryHandler<PreviewPriceChange, IReadOnlyList<PriceChangeLineDto>>
{
    public async Task<IReadOnlyList<PriceChangeLineDto>> Handle(PreviewPriceChange request, CancellationToken cancellationToken)
    {
        var list = (await lists.ListAsync(context.CompanyId, request.PriceListId, null, SalesDays.Today(time), cancellationToken).ConfigureAwait(false))
            .SingleOrDefault() ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Lista de prețuri nu există în firmă.");
        var ruleId = request.RoundingRuleId ?? list.RoundingRuleId;
        var rule = ruleId is { } id
            ? (await lists.ListRoundingRulesAsync(cancellationToken).ConfigureAwait(false)).SingleOrDefault(r => r.Id == id)
            : null;
        var prec = await precision.ResolveAsync(context.CompanyId, null, list.Id, cancellationToken).ConfigureAwait(false);
        var candidates = await store.CandidatesAsync(context.CompanyId, request.PriceListId, request.EffectiveFrom,
            request.Method == PriceChangeMethod.CopyFromList ? request.SourcePriceListId : null, request.FilterItemGroupId, request.FilterItemId,
            cancellationToken).ConfigureAwait(false);

        return candidates.Select(c =>
        {
            decimal? calculated = request.Method switch
            {
                PriceChangeMethod.Percent or PriceChangeMethod.CopyFromList => c.BasePrice * (1m + ((request.Value ?? 0m) / 100m)),
                PriceChangeMethod.Amount => c.BasePrice + (request.Value ?? 0m),
                _ => null,
            };
            if (calculated is { } value)
            {
                value = Math.Max(0m, value);
                calculated = rule is not null ? PriceRounding.Apply(value, rule.Step, rule.Ending, rule.Direction) : precision.RoundPrice(value, prec);
            }

            return new PriceChangeLineDto(null, c.ItemVariantId, c.ItemId, c.VariantCode, c.VariantName, c.ItemCode, c.ItemName, c.MinQty, c.OldPrice, calculated,
                calculated ?? c.OldPrice ?? c.BasePrice, c.MinPrice, null, false);
        }).ToList();
    }
}

internal sealed class PreviewPriceVariationsHandler : IQueryHandler<PreviewPriceVariations, IReadOnlyList<PriceVariation>>
{
    public Task<IReadOnlyList<PriceVariation>> Handle(PreviewPriceVariations request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PriceVariation>>([.. request.Lines.Select(l => new PriceVariation(AnalysisMath.ChangePct(l.NewPrice, l.OldPrice)))]);
}

internal sealed class SavePriceChangeHandler(IPriceChangeStore store, INumberSeriesService series, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<SavePriceChange, SalesSaved>
{
    public async Task<SalesSaved> Handle(SavePriceChange request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        string? number = null;
        if (request.Id is null)
        {
            if (request.EffectiveFrom < today)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_PRICE_CHANGE_INVALID", "Modificarea intră în vigoare azi sau mai târziu, niciodată în trecut.");
            }

            number = (await series.NextAsync(context.CompanyId, SalesDocumentTypes.PriceChange, today, cancellationToken).ConfigureAwait(false)).Formatted;
        }

        var saved = await store.SaveAsync(context.CompanyId, request, number, today, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.PriceChange", saved.Id, new { request.PriceListId, request.Name, request.EffectiveFrom, request.EffectiveTo, request.Method,
            request.Value, request.SourcePriceListId, Number = number, Lines = request.Lines.Count });
        return saved;
    }
}

internal sealed class SubmitPriceChangeHandler(IPriceChangeStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<SubmitPriceChange, SalesSaved>
{
    public async Task<SalesSaved> Handle(SubmitPriceChange request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatusAsync(context.CompanyId, request.Id, 1, request.RowVersion, SalesDays.Today(time), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.PriceChange", request.Id, new { Action = "Submit" });
        return saved;
    }
}

internal sealed class ReturnPriceChangeHandler(IPriceChangeStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ReturnPriceChange, SalesSaved>
{
    public async Task<SalesSaved> Handle(ReturnPriceChange request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatusAsync(context.CompanyId, request.Id, 2, request.RowVersion, SalesDays.Today(time), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.PriceChange", request.Id, new { Action = "Return" });
        return saved;
    }
}

internal sealed class CancelPriceChangeHandler(IPriceChangeStore store, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<CancelPriceChange, SalesSaved>
{
    public async Task<SalesSaved> Handle(CancelPriceChange request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatusAsync(context.CompanyId, request.Id, 3, request.RowVersion, SalesDays.Today(time), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.PriceChange", request.Id, new { Action = "Cancel" });
        return saved;
    }
}

internal sealed class ApprovePriceChangeHandler(IPriceChangeStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox, TimeProvider time)
    : ICommandHandler<ApprovePriceChange, SalesSaved>
{
    public async Task<SalesSaved> Handle(ApprovePriceChange request, CancellationToken cancellationToken)
    {
        var (saved, status) = await store.ApproveAsync(context.CompanyId, request.Id, request.RowVersion, SalesDays.Today(time), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.PriceChange", request.Id, new { Action = "Approve", Status = status });
        if (status == PriceChangeStatus.Applied)
        {
            await PriceChangeEvents.PublishAsync(store, outbox, context, request.Id, cancellationToken).ConfigureAwait(false);
        }

        return saved;
    }
}

internal sealed class ApplyDuePriceChangesHandler(IPriceChangeStore store, ICurrentContext context, IOutbox outbox) : ICommandHandler<ApplyDuePriceChanges, int>
{
    public async Task<int> Handle(ApplyDuePriceChanges request, CancellationToken cancellationToken)
    {
        var applied = await store.ApplyDueAsync(context.CompanyId, request.Today, context.UserId, cancellationToken).ConfigureAwait(false);
        foreach (var id in applied)
        {
            await PriceChangeEvents.PublishAsync(store, outbox, context, id, cancellationToken).ConfigureAwait(false);
        }

        return applied.Count;
    }
}

/// <summary>PreturiVanzareModificate pentru o modificare intrata in vigoare, in loturi de cel mult 1.000 de preturi (V2 5.1).</summary>
internal static class PriceChangeEvents
{
    public const int BatchSize = 1000;

    public static async Task PublishAsync(IPriceChangeStore store, IOutbox outbox, ICurrentContext context, int priceChangeId, CancellationToken ct)
    {
        if (await store.PricesAsync(context.CompanyId, priceChangeId, ct).ConfigureAwait(false) is not { } change)
        {
            return;
        }

        foreach (var batch in change.Prices.Chunk(BatchSize))
        {
            await outbox.EnqueueAsync(new PreturiVanzareModificate(change.PriceListId, change.Kind, change.EffectiveFrom, batch)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct).ConfigureAwait(false);
        }
    }
}
