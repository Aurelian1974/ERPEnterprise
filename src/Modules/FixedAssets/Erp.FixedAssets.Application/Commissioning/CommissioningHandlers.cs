using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Commissioning;

/// <summary>
/// Pasii comuni ai PIF-ului, folositi si de validarea intrarii (PIF-ul automat): scrierea ciornei cu legaturile COMMISSION (core.DocumentLink) si
/// validarea cu numarul din seria PIF, activarea legaturilor si evenimentul MijlocFixPusInFunctiune, in tranzactia comenzii.
/// </summary>
public sealed class CommissioningWorkflow(IAssetCommissioningStore store, IDocumentLinkService links, INumberSeriesService numbers,
    IAccountingPeriodGuard periods, IOutbox outbox, ICurrentContext context, DepreciationPlanService plans)
{
    public static DocumentRef Ref(long id) => new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.AssetCommissioning, id);

    /// <summary>Scrie ciorna si legaturile ei (setul complet; legaturile ciornei anterioare se inlocuiesc).</summary>
    public async Task<SavedCommissioning> SaveAsync(CommissioningRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var written = await store.SaveAsync(record, context.UserId, ct).ConfigureAwait(false);
        var requests = record.Lines.Select(l => new LinkRequest(
            new SourceLineKey(FixedAssetDocumentTypes.Module, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, FixedAssetConsumptionGroups.Commission),
            written.LineIds[l.LineNumber], 1m, null, null)).ToList();
        await links.ConsumeAsync(context.CompanyId, Ref(written.Id), record.TransactionTypeId, requests, LinkState.Draft, ct).ConfigureAwait(false);
        return new SavedCommissioning(written.Id, written.RowVersion);
    }

    /// <summary>Valideaza ciorna: perioada, numarul, fisele si regimurile (SQL), legaturile active si evenimentul.</summary>
    public async Task<SavedCommissioning> ValidateAsync(long id, byte[] rowVersion, DateOnly date, bool automatic, CancellationToken ct)
    {
        await EnsureOpenAsync(date, ct).ConfigureAwait(false);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetCommissioning, date, ct).ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, id, rowVersion, number.Formatted, ct).ConfigureAwait(false);
        await links.ActivateAsync(Ref(id), ct).ConfigureAwait(false);
        // Planul de amortizare al fiselor, in tranzactia PIF-ului (M3 5).
        await plans.RebuildAsync([.. posted.Assets.Select(a => a.AssetId)], FixedAssetDocumentTypes.AssetCommissioning, id, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(new MijlocFixPusInFunctiune(id, number.Formatted, date, automatic, posted.Assets)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct).ConfigureAwait(false);
        return new SavedCommissioning(id, posted.RowVersion);
    }

    /// <summary>
    /// PIF-ul generat la validarea intrarii (M2 3.7, „PIF automat”): toate fisele intrarii, cu data intrarii, fara comisie, pe tranzactia livrata PIF-MFI.
    /// </summary>
    public async Task<string> CommissionIntakeAsync(long intakeId, DateOnly date, IReadOnlyList<(short LineNumber, long LineId)> intakeLines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(intakeLines);
        var transactionId = await store.AutomaticTransactionIdAsync(ct).ConfigureAwait(false);
        var lines = intakeLines.Select((l, i) => new CommissioningLineRecord((short)(i + 1), FixedAssetDocumentTypes.AssetIntake, intakeId, l.LineId, 1, null)).ToList();
        var saved = await SaveAsync(new CommissioningRecord(null, context.CompanyId, transactionId, date, true, null, lines, [], null), ct).ConfigureAwait(false);
        await ValidateAsync(saved.Id, saved.RowVersion, date, automatic: true, ct).ConfigureAwait(false);
        var commissioning = await store.GetAsync(context.CompanyId, saved.Id, ct).ConfigureAwait(false);
        return commissioning?.Number ?? string.Empty;
    }

    public async Task EnsureOpenAsync(DateOnly date, CancellationToken ct)
    {
        if (!await periods.CanWriteAsync(context.CompanyId, date, PeriodWriteKind.SourceDocument, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna lui {date:dd.MM.yyyy} este închisă; documentul nu se mai poate înregistra în ea.");
        }
    }
}

internal static class CommissioningErrors
{
    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "PIF-ul nu există în firma curentă.");

    public static ErpException Invalid(string message) => new(ErpErrorKind.Validation, CommissioningErrorCodes.Invalid, message);

    /// <summary>Liniile documentului cu constatarile cerute pe fise; fisele fara constatare noua o pastreaza pe cea existenta.</summary>
    public static List<CommissioningLineRecord> Lines(AssetCommissioningDto document, IReadOnlyList<CommissioningFindingInput>? findings)
    {
        var byAsset = new Dictionary<long, CommissioningFindingInput>();
        foreach (var f in findings ?? [])
        {
            if (!byAsset.TryAdd(f.AssetId, f))
            {
                throw Invalid("O fișă are două constatări.");
            }
        }

        if (byAsset.Keys.Any(a => document.Lines.All(l => l.AssetId != a)))
        {
            throw Invalid("O constatare privește o fișă care nu este în PIF.");
        }

        return [.. document.Lines.Select(l => byAsset.TryGetValue(l.AssetId, out var f)
            ? new CommissioningLineRecord(l.LineNumber, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, f.Finding,
                string.IsNullOrWhiteSpace(f.Observations) ? null : f.Observations.Trim(), f.CustodyId)
            : new CommissioningLineRecord(l.LineNumber, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.Finding, l.Observations,
                l.CustodyId))];
    }

    public static List<CommissioningMemberInput> Members(IReadOnlyList<CommissioningMemberInput> members) =>
        [.. members.Select(m => m with { Role = string.IsNullOrWhiteSpace(m.Role) ? null : m.Role.Trim() })];

    public static List<CommissioningMemberInput> Members(IReadOnlyList<AssetCommissioningMemberDto> members) =>
        [.. members.Select(m => new CommissioningMemberInput(m.EmployeeId, m.IsChairman, m.Role))];
}

internal sealed class GetAssetCommissioningsHandler(IAssetCommissioningStore store, ICurrentContext context)
    : IQueryHandler<GetAssetCommissionings, IReadOnlyList<AssetCommissioningListItemDto>>
{
    public Task<IReadOnlyList<AssetCommissioningListItemDto>> Handle(GetAssetCommissionings request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.DateFrom, request.DateTo, cancellationToken);
}

internal sealed class GetAssetCommissioningHandler(IAssetCommissioningStore store, ICurrentContext context) : IQueryHandler<GetAssetCommissioning, AssetCommissioningDto>
{
    public async Task<AssetCommissioningDto> Handle(GetAssetCommissioning request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CommissioningErrors.NotFound();
}

internal sealed class GenerateAssetCommissioningHandler(CommissioningWorkflow workflow, IAssetCommissioningStore store, ITransactionTypeService transactions,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<GenerateAssetCommissioning, SavedCommissioning>
{
    public async Task<SavedCommissioning> Handle(GenerateAssetCommissioning request, CancellationToken cancellationToken)
    {
        // Sursele, starile si disponibilul (o fisa intr-un singur PIF activ) le-a verificat pipeline-ul (GenerateFromSourcesBehavior).
        var tx = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetCommissioning)
        {
            throw CommissioningErrors.Invalid($"Tranzacția {tx.Code} nu creează un PIF.");
        }

        if (request.Picks.GroupBy(p => p.SourceLineId).Any(g => g.Count() > 1))
        {
            throw CommissioningErrors.Invalid("O fișă apare de două ori în PIF.");
        }

        var lines = request.Picks
            .Select((p, i) => new CommissioningLineRecord((short)(i + 1), p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId!.Value, 1, null))
            .ToList();
        var record = new CommissioningRecord(null, context.CompanyId, tx.Id, request.CommissioningDate, false,
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), lines, CommissioningErrors.Members(request.Members), null);
        var saved = await workflow.SaveAsync(record, cancellationToken).ConfigureAwait(false);
        if (request.Findings is { Count: > 0 })
        {
            // Fisele se cunosc dupa scriere (din liniile intrarilor): constatarile se aplica pe ciorna abia creata.
            var draft = await store.GetAsync(context.CompanyId, saved.Id, cancellationToken).ConfigureAwait(false) ?? throw CommissioningErrors.NotFound();
            saved = await workflow.SaveAsync(record with { Id = saved.Id, Lines = CommissioningErrors.Lines(draft, request.Findings), RowVersion = saved.RowVersion },
                cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.AssetCommissioning", saved.Id, new { tx.Code, request.CommissioningDate, Assets = lines.Count });
        return saved;
    }
}

internal sealed class SaveAssetCommissioningHandler(CommissioningWorkflow workflow, IAssetCommissioningStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveAssetCommissioning, SavedCommissioning>
{
    public async Task<SavedCommissioning> Handle(SaveAssetCommissioning request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CommissioningErrors.NotFound();
        var record = new CommissioningRecord(document.Id, context.CompanyId, document.TransactionTypeId, request.CommissioningDate, document.IsAutomatic,
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), CommissioningErrors.Lines(document, request.Findings),
            CommissioningErrors.Members(request.Members), request.RowVersion);
        var saved = await workflow.SaveAsync(record, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCommissioning", saved.Id, new { request.CommissioningDate, Members = request.Members.Count });
        return saved;
    }
}

internal sealed class ValidateAssetCommissioningHandler(CommissioningWorkflow workflow, IAssetCommissioningStore store, IDocumentLinkService links,
    IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit, DepreciationPlanService plans)
    : ICommandHandler<ValidateAssetCommissioning, SavedCommissioning>, ICommandHandler<ReverseAssetCommissioning, SavedCommissioning>,
    ICommandHandler<CancelAssetCommissioning, SavedCommissioning>
{
    public async Task<SavedCommissioning> Handle(ValidateAssetCommissioning request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CommissioningErrors.NotFound();
        if (document.Status != 1)
        {
            throw ErpException.Conflict(CommissioningErrorCodes.Status, "PIF-ul nu mai este ciornă.");
        }

        // Procesul-verbal cere comisia de receptie, cu presedinte (M2 3.7); PIF-ul automat al intrarii nu are comisie.
        if (!document.IsAutomatic && (document.Members.Count == 0 || document.Members.Count(m => m.IsChairman) != 1))
        {
            throw CommissioningErrors.Invalid("Completați comisia de recepție, cu un președinte.");
        }

        var saved = await workflow.ValidateAsync(document.Id, request.RowVersion, document.CommissioningDate, document.IsAutomatic, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCommissioning", document.Id, new { Validated = true, document.CommissioningDate, Assets = document.Lines.Count });
        return saved;
    }

    public async Task<SavedCommissioning> Handle(ReverseAssetCommissioning request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CommissioningErrors.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await workflow.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        // Fisele redevin disponibile pentru un PIF nou (grupul COMMISSION).
        await links.DeactivateAsync(CommissioningWorkflow.Ref(document.Id), cancellationToken).ConfigureAwait(false);
        // Fisele nu se mai amortizeaza: planul lor se goleste (versiune noua, fara luni).
        await plans.RebuildAsync([.. posted.Assets.Select(a => a.AssetId)], FixedAssetDocumentTypes.AssetCommissioning, document.Id, cancellationToken)
            .ConfigureAwait(false);
        await outbox.EnqueueAsync(new PunereInFunctiuneStornata(document.Id, document.Number ?? string.Empty, date, reason,
            [.. posted.Assets.Select(a => a.AssetId)])
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCommissioning", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedCommissioning(document.Id, posted.RowVersion);
    }

    public async Task<SavedCommissioning> Handle(CancelAssetCommissioning request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(CommissioningWorkflow.Ref(request.Id), cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCommissioning", request.Id, new { Cancelled = true });
        return saved;
    }
}
