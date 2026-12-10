using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Nota de repartizare pe analitice (02.15 M4 3.1, pasul M4.1c; decizia din 10.12.2026): la activarea analiticelor de loc si gestiune pe o firma cu
// solduri, soldurile BOOK de pe contul sintetic al grupei trec pe analiticul fiecarei fise (MijloaceFixeRepartizate). Previzualizarea, crearea
// (document validat direct, unul singur nestornat), lista si stornarea.

/// <summary>O fisa a previzualizarii; AccountAnalytic null = lipseste un segment cerut (locul sau gestiunea), fisa nu intra in nota.</summary>
public sealed record AnalyticAllocationPreviewLineDto(long AssetId, string? InventoryNumber, string Name, int AssetGroupId, int? CostCenterId,
    string? AccountAnalytic, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment);

/// <summary>O repartizare. Status: 3 Validata · 8 Stornata.</summary>
public sealed record AnalyticAllocationDto(long Id, string Number, DateOnly AllocationDate, byte Status, string? Notes, DateOnly? ReversalDate,
    string? ReversalReason, DateTime CreatedAt, int AssetCount, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment, byte[] RowVersion);

public sealed record SavedAnalyticAllocation(long Id, byte[] RowVersion);

/// <summary>O linie a notei, din fa.usp_AnalyticAllocation_Accounting.</summary>
public sealed record AnalyticAllocationAccountingLine(int LineNumber, long AssetId, string InventoryNumber, int AssetGroupId, int? CostCenterId,
    string AccountAnalytic, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment);

public interface IAnalyticAllocationStore
{
    Task<IReadOnlyList<AnalyticAllocationPreviewLineDto>> PreviewAsync(int companyId, DateOnly date, CancellationToken ct);

    Task<IReadOnlyList<AnalyticAllocationDto>> ListAsync(int companyId, CancellationToken ct);

    Task<SavedAnalyticAllocation> CreateAsync(int companyId, int userId, DateOnly date, string? notes, CancellationToken ct);

    Task<SavedAnalyticAllocation> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason,
        CancellationToken ct);

    Task<IReadOnlyList<AnalyticAllocationAccountingLine>> AccountingAsync(int companyId, long id, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetAnalyticAllocationPreview(DateOnly Date) : IQuery<IReadOnlyList<AnalyticAllocationPreviewLineDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetAnalyticAllocations : IQuery<IReadOnlyList<AnalyticAllocationDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.AnalyticAllocation.Create")]
public sealed record CreateAnalyticAllocation(DateOnly Date, string? Notes) : ICommand<SavedAnalyticAllocation>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.AnalyticAllocation.Reverse")]
public sealed record ReverseAnalyticAllocation(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedAnalyticAllocation>;

internal sealed class CreateAnalyticAllocationValidator : AbstractValidator<CreateAnalyticAllocation>
{
    public CreateAnalyticAllocationValidator()
    {
        RuleFor(x => x.Notes).MaximumLength(500).WithName("notes").WithMessage("Observațiile au cel mult 500 de caractere.");
    }
}

internal sealed class ReverseAnalyticAllocationValidator : AbstractValidator<ReverseAnalyticAllocation>
{
    public ReverseAnalyticAllocationValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

/// <summary>Nota repartizarii: de pe contul sintetic (analiticul gol) pe analiticul fisei; referinta e REP-&lt;Id&gt;.</summary>
public static class AllocationAccounting
{
    public static string Number(long id) => "REP-" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static Finance.Contracts.Accounting.AccountingPayload? Build(long id, DateOnly date, bool reversal,
        IReadOnlyList<AnalyticAllocationAccountingLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        // Reclasificare (SourceKind 3): creditul cade pe contul sintetic, care are deja analitice in vigoare la data repartizarii.
        return TransferAccounting.Build(FixedAssetDocumentTypes.AnalyticAllocation, id, Number(id), date, reversal,
            lines.Select(l => new AnalyticMoveLine(l.LineNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), l.AssetId, l.InventoryNumber,
                l.AssetGroupId, l.CostCenterId, string.Empty, l.AccountAnalytic, l.GrossValue, l.AccumulatedDepreciation, l.Impairment)))
            is { } payload ? payload with { IsReclassification = true } : null;
    }
}

internal sealed class AnalyticAllocationQueryHandlers(IAnalyticAllocationStore store, ICurrentContext context)
    : IQueryHandler<GetAnalyticAllocationPreview, IReadOnlyList<AnalyticAllocationPreviewLineDto>>,
    IQueryHandler<GetAnalyticAllocations, IReadOnlyList<AnalyticAllocationDto>>
{
    public Task<IReadOnlyList<AnalyticAllocationPreviewLineDto>> Handle(GetAnalyticAllocationPreview request, CancellationToken cancellationToken) =>
        store.PreviewAsync(context.CompanyId, request.Date, cancellationToken);

    public Task<IReadOnlyList<AnalyticAllocationDto>> Handle(GetAnalyticAllocations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, cancellationToken);
}

internal sealed class AnalyticAllocationCommandHandlers(IAnalyticAllocationStore store, OperationPeriodGuard periods, IOutbox outbox, ICurrentContext context,
    TimeProvider time, IAuditScope audit)
    : ICommandHandler<CreateAnalyticAllocation, SavedAnalyticAllocation>, ICommandHandler<ReverseAnalyticAllocation, SavedAnalyticAllocation>
{
    public async Task<SavedAnalyticAllocation> Handle(CreateAnalyticAllocation request, CancellationToken cancellationToken)
    {
        await periods.EnsureOpenAsync(request.Date, cancellationToken).ConfigureAwait(false);
        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        var saved = await store.CreateAsync(context.CompanyId, context.UserId, request.Date, notes, cancellationToken).ConfigureAwait(false);
        var lines = await store.AccountingAsync(context.CompanyId, saved.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new MijloaceFixeRepartizate(saved.Id, AllocationAccounting.Number(saved.Id), request.Date, false, lines.Count)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = AllocationAccounting.Build(saved.Id, request.Date, reversal: false, lines),
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AnalyticAllocation", saved.Id, new { request.Date, Assets = lines.Count });
        return saved;
    }

    public async Task<SavedAnalyticAllocation> Handle(ReverseAnalyticAllocation request, CancellationToken cancellationToken)
    {
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var saved = await store.ReverseAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        var lines = await store.AccountingAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new MijloaceFixeRepartizate(request.Id, AllocationAccounting.Number(request.Id), date, true, lines.Count)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = AllocationAccounting.Build(request.Id, date, reversal: true, lines),
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AnalyticAllocation", request.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return saved;
    }
}
