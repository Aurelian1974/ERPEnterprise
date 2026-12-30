using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Purchasing.Contracts;

namespace Erp.FixedAssets.Application.Constructions;

/// <summary>Regulile comune ale handler-elor investitiei.</summary>
public static class ConstructionWorkflow
{
    public const string ManualBehavior = "Construction.Manual";
    public const string AddInvoiceBehavior = "Construction.AddInvoice";
    public const string AddStockIssueBehavior = "Construction.AddStockIssue";

    /// <summary>Linia bonului de consum pe grupul CIP_IN (INC-BC, M2.5b).</summary>
    public static SourceLineKey StockIssueKey(Erp.Inventory.Contracts.ConstructionStockIssueLineDto line) => new(Erp.Inventory.Contracts.ConstructionSource.Module,
        Erp.Inventory.Contracts.ConstructionSource.DocumentType, line.DocumentId, line.LineId, FixedAssetConsumptionGroups.CipIn);
    public const string SettleBehavior = "Intake.FromConstruction";

    /// <summary>Operatia decontarii pe componenta AssetCost: doar debitul 21x; creditul 231.INV vine din componenta ConstructionCost.</summary>
    public const string SettleOperation = "CONSTRUCTION";

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Investiția nu există în firma curentă.");

    public static ErpException Invalid(string message) => new(ErpErrorKind.Validation, ConstructionErrorCodes.Invalid, message);

    public static ErpException Oversettled(decimal remaining) => ErpException.Conflict(ConstructionErrorCodes.Oversettled,
        $"Decontarea depășește valoarea acumulată și nedecontată a investiției ({remaining.ToString("N2", CultureInfo.GetCultureInfo("ro-RO"))} lei).");

    /// <summary>Antetul investitiei ca sursa a decontarii (SETTLE_CIP, pe valoare).</summary>
    public static SourceLineKey SettleKey(long constructionId) =>
        new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.ConstructionInProgress, constructionId, null, FixedAssetConsumptionGroups.SettleCip);

    public static DocumentRef CostRef(long costId) => new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.ConstructionCost, costId);

    public static bool IsOpen(ConstructionData construction) =>
        construction.Status is (byte)ConstructionStatus.Active or (byte)ConstructionStatus.PartiallySettled;

    /// <summary>Investitiile decontate de o intrare MFI-INC (sursa liniilor ei).</summary>
    public static IReadOnlyList<long> SettledBy(AssetIntakeData intake) =>
        [.. intake.Lines.Where(l => l.SourceDocumentType == FixedAssetDocumentTypes.ConstructionInProgress && l.SourceDocumentId is not null)
            .Select(l => l.SourceDocumentId!.Value).Distinct()];

    /// <summary>Tranzactia activa a utilizatorului cu comportamentul dat, pe tipul de document (cea aleasa, daca e data).</summary>
    public static async Task<TransactionTypeDto> TransactionAsync(ITransactionTypeService transactions, int companyId, string documentType, string behavior,
        int? chosen, CancellationToken ct)
    {
        var visible = await transactions.ListForUserAsync(companyId, documentType, ct).ConfigureAwait(false);
        return visible.Where(t => t.Behavior == behavior && (chosen is null || t.Id == chosen)).OrderByDescending(t => t.IsDefault).FirstOrDefault()
            ?? throw ErpException.Conflict(DocumentLinkErrorCodes.TransactionNotAllowed,
                $"Nu aveți o tranzacție activă de tipul {behavior} pe care să o puteți folosi.");
    }

    /// <summary>Nota manoperei proprii (InvestitieCostAdaugat / InvestitieCostStornat): ConstructionCost cu grupa investitiei, proiectul si centrul de cost.</summary>
    public static AccountingPayload LaborAccounting(ConstructionData construction, long costId, decimal amount, int? costCenterId, DateOnly date, bool reversal)
    {
        ArgumentNullException.ThrowIfNull(construction);
        var signed = reversal ? -amount : amount;
        var component = new AccountingComponent("ConstructionCost", signed, signed)
        {
            AssetGroupId = construction.AssetGroupId, ProjectId = construction.ProjectId, CostCenterId = costCenterId,
            SourceLineRef = costId.ToString(CultureInfo.InvariantCulture),
        };
        return new AccountingPayload(FixedAssetDocumentTypes.ConstructionCost, construction.Number, date, date, "RON", 1m, [], [component])
        {
            SourceModule = FixedAssetsModule.Code, DocumentId = costId, IsReversal = reversal, ReversedDocumentId = reversal ? costId : null,
        };
    }
}

internal sealed class GetConstructionsHandler(IConstructionStore store, Erp.Inventory.Contracts.IConstructionStockIssueReader stockIssues, IDocumentLinkService links,
    IPrecisionService precision, ICurrentContext context)
    : IQueryHandler<GetConstructions, IReadOnlyList<ConstructionListItemDto>>, IQueryHandler<GetConstruction, ConstructionDto>,
    IQueryHandler<GetConstructionStockIssues, IReadOnlyList<ConstructionStockIssueDto>>
{
    public async Task<IReadOnlyList<ConstructionStockIssueDto>> Handle(GetConstructionStockIssues request, CancellationToken cancellationToken)
    {
        var construction = await store.GetAsync(context.CompanyId, request.ConstructionId, cancellationToken).ConfigureAwait(false)
            ?? throw ConstructionWorkflow.NotFound();
        var lines = await stockIssues.ListAsync(context.CompanyId, null, construction.ProjectId, cancellationToken).ConfigureAwait(false);
        if (lines.Count == 0)
        {
            return [];
        }

        var available = await links.GetAvailableAsync([.. lines.Select(ConstructionWorkflow.StockIssueKey)], cancellationToken).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        return [.. lines.Select(l => (Line: l, Remaining: available.FirstOrDefault(a => a.Line.LineId == l.LineId)?.Available ?? 0m))
            .Where(x => x.Remaining > 0m)
            .Select(x =>
            {
                var (l, remaining) = x;
                var amount = remaining >= l.QtyBase || l.QtyBase == 0m ? l.CostAmount : precision.RoundAmount(l.CostAmount * remaining / l.QtyBase, info);
                return new ConstructionStockIssueDto(l.DocumentId, l.Number, l.DocumentDate, l.LineId, l.LineNumber, l.VariantCode, l.ItemName, l.WarehouseCode,
                    FaAmounts.Qty(l.QtyBase), FaAmounts.Money(l.CostAmount), FaAmounts.Qty(remaining), FaAmounts.Money(amount));
            })];
    }

    public Task<IReadOnlyList<ConstructionListItemDto>> Handle(GetConstructions request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, cancellationToken);

    public async Task<ConstructionDto> Handle(GetConstruction request, CancellationToken cancellationToken) =>
        (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ConstructionWorkflow.NotFound()).ToDto();
}

internal sealed class SaveConstructionHandler(IConstructionStore store, ITransactionTypeService transactions, INumberSeriesService numbers, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SaveConstruction, SavedConstruction>, ICommandHandler<CancelConstruction, SavedConstruction>
{
    public async Task<SavedConstruction> Handle(SaveConstruction request, CancellationToken cancellationToken)
    {
        int transactionTypeId;
        string? number = null;
        if (request.Id is { } id)
        {
            transactionTypeId = (await store.GetAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false) ?? throw ConstructionWorkflow.NotFound())
                .TransactionTypeId;
        }
        else
        {
            transactionTypeId = (await ConstructionWorkflow.TransactionAsync(transactions, context.CompanyId, FixedAssetDocumentTypes.ConstructionInProgress,
                ConstructionWorkflow.ManualBehavior, null, cancellationToken).ConfigureAwait(false)).Id;
            number = (await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.ConstructionInProgress, request.StartDate, cancellationToken)
                .ConfigureAwait(false)).Formatted;
        }

        var saved = await store.SaveAsync(new ConstructionRecord(request.Id, context.CompanyId, transactionTypeId, number, request.Name.Trim(), request.StartDate,
            request.AssetGroupId, request.ProjectId, request.TargetAssetGroupId, request.TargetClassificationId, request.Budget,
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), request.RowVersion), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Construction", saved.Id, new { Number = number, request.Name, request.Budget, request.ProjectId });
        return saved;
    }

    public async Task<SavedConstruction> Handle(CancelConstruction request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Construction", request.Id, new { Cancelled = true });
        return saved;
    }
}

internal sealed class AddConstructionCostHandler(IConstructionStore store, IAssetPurchaseLineReader purchases, IDocumentLinkService links,
    ITransactionTypeService transactions, IAccountingPeriodGuard periods, IPrecisionService precision, IOutbox outbox, ICurrentContext context, IAuditScope audit,
    Erp.Inventory.Contracts.IConstructionStockIssueReader stockIssues, Configuration.IFixedAssetConfigurationStore config)
    : ICommandHandler<AddConstructionLabor, ConstructionCostsAdded>, ICommandHandler<AddInvoicesToConstruction, ConstructionCostsAdded>,
    ICommandHandler<AddStockIssuesToConstruction, ConstructionCostsAdded>, ICommandHandler<AddConstructionInterest, ConstructionCostsAdded>
{
    public async Task<ConstructionCostsAdded> Handle(AddConstructionInterest request, CancellationToken cancellationToken)
    {
        var construction = await OpenAsync(request.ConstructionId, cancellationToken).ConfigureAwait(false);
        await ConstructionPeriods.EnsureOpenAsync(periods, context.CompanyId, request.CostDate, cancellationToken).ConfigureAwait(false);
        // Politica firmei: dobanda si in BOOK („231.INV = 722”, ca manopera) sau doar in IFRS (fara nota; cere regimul IFRS activ).
        var settings = await config.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var inBook = settings?.CapitalizeBorrowingCostsInBook == true;
        if (!inBook && settings?.IfrsBookEnabled != true)
        {
            throw ConstructionWorkflow.Invalid(
                "Fără politica firmei de capitalizare în BOOK, dobânda se capitalizează doar în regimul IFRS: activați regimul IFRS sau politica în setări.");
        }

        if (inBook && request.CostCenterId is null)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["costCenterId"] = ["Dobânda capitalizată în BOOK cere centrul de cost (contul 722)."],
            });
        }

        var added = await store.AddCostAsync(new ConstructionCostRecord(context.CompanyId, construction.Id, construction.TransactionTypeId,
            ConstructionCostKind.CapitalizedInterest, request.CostDate, request.Amount, null,
            string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(), null, request.CostCenterId, null, null, null, null, IfrsOnly: !inBook),
            context.UserId, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new InvestitieCostAdaugat(construction.Id, construction.Number, added.CostId, (byte)ConstructionCostKind.CapitalizedInterest,
            request.CostDate, request.Amount, null, null, null)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = inBook
                ? ConstructionWorkflow.LaborAccounting(construction, added.CostId, request.Amount, request.CostCenterId, request.CostDate, reversal: false)
                : null,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Construction", construction.Id, new { Interest = request.Amount, request.CostDate, IfrsOnly = !inBook, added.CostId });
        return new ConstructionCostsAdded([added.CostId], ConstructionRules.IsOverBudget(added.Budget, added.AccumulatedAmount), added.RowVersion);
    }

    public async Task<ConstructionCostsAdded> Handle(AddStockIssuesToConstruction request, CancellationToken cancellationToken)
    {
        // Tranzactia, sursele, starea bonului si disponibilul pe CIP_IN (50045) le-a verificat pipeline-ul; aici: linia e de investitie, pe proiectul investitiei.
        var construction = await OpenAsync(request.ConstructionId, cancellationToken).ConfigureAwait(false);
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.Behavior != ConstructionWorkflow.AddStockIssueBehavior)
        {
            throw new ErpException(ErpErrorKind.Validation, IntakeErrorCodes.TransactionNotSupported, $"Tranzacția {tx.Code} nu adaugă bonuri de consum la investiție.");
        }

        var lines = (await stockIssues.ListAsync(context.CompanyId, [.. request.Lines.Select(l => l.LineId)], null, cancellationToken).ConfigureAwait(false))
            .ToDictionary(l => l.LineId);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var ids = new List<long>();
        AddedConstructionCost? last = null;
        foreach (var pick in request.Lines)
        {
            if (!lines.TryGetValue(pick.LineId, out var line) || line.DocumentId != pick.DocumentId)
            {
                throw ConstructionWorkflow.Invalid("Linia aleasă nu este o linie de investiție a unui bon de consum validat (bonul pe proiectul unei investiții în curs).");
            }

            if (line.ProjectId != construction.ProjectId)
            {
                throw ConstructionWorkflow.Invalid($"Linia {line.LineNumber} a bonului {line.Number} este pe alt proiect decât investiția {construction.Number}.");
            }

            // Valoarea luata: partea cantitatii din costul liniei; ultima parte ia restul exact (ce n-au luat costurile active anterioare ale liniei).
            var key = ConstructionWorkflow.StockIssueKey(line);
            var remaining = (await links.GetAvailableAsync([key], cancellationToken).ConfigureAwait(false)).Single().Available;
            var amount = pick.Qty >= remaining
                ? line.CostAmount - await store.SourceLineTotalAsync(context.CompanyId, FixedAssetBehaviors.StockIssue, line.LineId, cancellationToken)
                    .ConfigureAwait(false)
                : precision.RoundAmount(line.CostAmount * pick.Qty / line.QtyBase, info);
            if (amount <= 0m)
            {
                throw ConstructionWorkflow.Invalid($"Linia {line.LineNumber} a bonului {line.Number} nu are cost de adăugat.");
            }

            last = await store.AddCostAsync(new ConstructionCostRecord(context.CompanyId, construction.Id, tx.Id, ConstructionCostKind.StockIssue,
                line.DocumentDate, amount, pick.Qty, line.ItemName, null, line.CostCenterId, FixedAssetBehaviors.StockIssue, line.DocumentId, line.LineId, line.Number),
                context.UserId, cancellationToken).ConfigureAwait(false);
            await links.ConsumeAsync(context.CompanyId, ConstructionWorkflow.CostRef(last.CostId), tx.Id, [new LinkRequest(key, null, pick.Qty, null, null)],
                LinkState.Active, cancellationToken).ConfigureAwait(false);
            await outbox.EnqueueAsync(new InvestitieCostAdaugat(construction.Id, construction.Number, last.CostId, (byte)ConstructionCostKind.StockIssue,
                line.DocumentDate, amount, FixedAssetBehaviors.StockIssue, line.DocumentId, line.LineId)
            {
                CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            }, cancellationToken).ConfigureAwait(false);
            ids.Add(last.CostId);
        }

        audit.Describe("FixedAssets.Construction", construction.Id, new { StockIssues = request.Lines.Count, Costs = ids });
        return new ConstructionCostsAdded(ids, ConstructionRules.IsOverBudget(last!.Budget, last.AccumulatedAmount), last.RowVersion);
    }

    public async Task<ConstructionCostsAdded> Handle(AddConstructionLabor request, CancellationToken cancellationToken)
    {
        var construction = await OpenAsync(request.ConstructionId, cancellationToken).ConfigureAwait(false);
        await ConstructionPeriods.EnsureOpenAsync(periods, context.CompanyId, request.CostDate, cancellationToken).ConfigureAwait(false);
        // Manopera e o linie manuala a investitiei: tranzactia ei e INC-MAN (a investitiei), nu una de adaugare din sursa.
        var added = await store.AddCostAsync(new ConstructionCostRecord(context.CompanyId, construction.Id, construction.TransactionTypeId, ConstructionCostKind.OwnLabor,
            request.CostDate, request.Amount, null, string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(), null, request.CostCenterId,
            null, null, null, null), context.UserId, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new InvestitieCostAdaugat(construction.Id, construction.Number, added.CostId, (byte)ConstructionCostKind.OwnLabor, request.CostDate,
            request.Amount, null, null, null)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = ConstructionWorkflow.LaborAccounting(construction, added.CostId, request.Amount, request.CostCenterId, request.CostDate, reversal: false),
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Construction", construction.Id, new { Labor = request.Amount, request.CostDate, added.CostId });
        return new ConstructionCostsAdded([added.CostId], ConstructionRules.IsOverBudget(added.Budget, added.AccumulatedAmount), added.RowVersion);
    }

    public async Task<ConstructionCostsAdded> Handle(AddInvoicesToConstruction request, CancellationToken cancellationToken)
    {
        // Tranzactia, sursele, starea facturii si disponibilul pe CIP_IN (50045) le-a verificat pipeline-ul; aici: linia e de investitie, pe proiectul investitiei.
        var construction = await OpenAsync(request.ConstructionId, cancellationToken).ConfigureAwait(false);
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.Behavior != ConstructionWorkflow.AddInvoiceBehavior)
        {
            throw new ErpException(ErpErrorKind.Validation, IntakeErrorCodes.TransactionNotSupported, $"Tranzacția {tx.Code} nu adaugă facturi la investiție.");
        }

        // Facturile se blocheaza inaintea citirii valorilor: o nota de credit validata intre timp pe aceeasi linie ar schimba valoarea de preluat (R214).
        await links.LockSourcesAsync(request.Lines.Select(l => (FixedAssetBehaviors.SupplierInvoice, l.InvoiceId)), cancellationToken).ConfigureAwait(false);
        var lines = (await purchases.ListAsync(context.CompanyId, [.. request.Lines.Select(l => l.InvoiceLineId)], cancellationToken).ConfigureAwait(false))
            .ToDictionary(l => l.LineId);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var ids = new List<long>();
        AddedConstructionCost? last = null;
        foreach (var pick in request.Lines)
        {
            if (!lines.TryGetValue(pick.InvoiceLineId, out var line) || line.InvoiceId != pick.InvoiceId || line.NonStockAssetKind != 2)
            {
                throw ConstructionWorkflow.Invalid("Linia aleasă nu este o linie de investiție în curs a unei facturi validate (coada „Imobilizări de preluat”).");
            }

            if (line.ProjectId != construction.ProjectId)
            {
                throw ConstructionWorkflow.Invalid($"Linia {line.LineNumber} a facturii {line.Number} este pe alt proiect decât investiția {construction.Number}.");
            }

            // Valoarea luata: partea cantitatii din valoarea liniei; ultima parte ia restul exact (ce n-au luat costurile active anterioare ale liniei).
            var remaining = (await PendingLines.RemainingAsync(links, [line], cancellationToken).ConfigureAwait(false))[PendingLines.Id(line)];
            var amount = pick.Qty >= remaining
                ? line.ValueRon - await store.SourceLineTotalAsync(context.CompanyId, FixedAssetBehaviors.SupplierInvoice, line.LineId, cancellationToken)
                    .ConfigureAwait(false)
                : precision.RoundAmount(line.ValueRon * pick.Qty / line.QtyBase, info);
            last = await store.AddCostAsync(new ConstructionCostRecord(context.CompanyId, construction.Id, tx.Id, ConstructionCostKind.SupplierInvoice,
                line.DocumentDate, amount, pick.Qty, line.VariantName, line.PartnerId, line.CostCenterId, FixedAssetBehaviors.SupplierInvoice, line.InvoiceId,
                line.LineId, line.Number), context.UserId, cancellationToken).ConfigureAwait(false);
            await links.ConsumeAsync(context.CompanyId, ConstructionWorkflow.CostRef(last.CostId), tx.Id,
                [new LinkRequest(PendingLines.Key(line), null, pick.Qty, null, null)], LinkState.Active, cancellationToken).ConfigureAwait(false);
            await outbox.EnqueueAsync(new InvestitieCostAdaugat(construction.Id, construction.Number, last.CostId, (byte)ConstructionCostKind.SupplierInvoice,
                line.DocumentDate, amount, FixedAssetBehaviors.SupplierInvoice, line.InvoiceId, line.LineId)
            {
                CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            }, cancellationToken).ConfigureAwait(false);
            ids.Add(last.CostId);
        }

        audit.Describe("FixedAssets.Construction", construction.Id, new { Invoices = request.Lines.Count, Costs = ids });
        return new ConstructionCostsAdded(ids, ConstructionRules.IsOverBudget(last!.Budget, last.AccumulatedAmount), last.RowVersion);
    }

    private async Task<ConstructionData> OpenAsync(long id, CancellationToken ct)
    {
        var construction = await store.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) ?? throw ConstructionWorkflow.NotFound();
        return ConstructionWorkflow.IsOpen(construction)
            ? construction
            : throw ErpException.Conflict(ConstructionErrorCodes.Status,
                "Investiția decontată sau anulată nu mai primește costuri; costul ulterior se adaugă ca modernizare a fișei.");
    }
}

internal static class ConstructionPeriods
{
    public static async Task EnsureOpenAsync(IAccountingPeriodGuard periods, int companyId, DateOnly date, CancellationToken ct)
    {
        if (!await periods.CanWriteAsync(companyId, date, PeriodWriteKind.SourceDocument, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna lui {date:dd.MM.yyyy} este închisă; documentul nu se mai poate înregistra în ea.");
        }
    }
}

internal sealed class ReverseConstructionCostHandler(IConstructionStore store, IDocumentLinkService links, IAccountingPeriodGuard periods, IOutbox outbox,
    ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<ReverseConstructionCost, SavedConstruction>
{
    public async Task<SavedConstruction> Handle(ReverseConstructionCost request, CancellationToken cancellationToken)
    {
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await ConstructionPeriods.EnsureOpenAsync(periods, context.CompanyId, date, cancellationToken).ConfigureAwait(false);
        var constructionId = await store.ConstructionOfCostAsync(context.CompanyId, request.CostId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Costul nu există în firma curentă.");
        var construction = await store.GetAsync(context.CompanyId, constructionId, cancellationToken).ConfigureAwait(false) ?? throw ConstructionWorkflow.NotFound();
        var cost = construction.Costs.Single(c => c.Id == request.CostId);

        // Si decontarile in ciorna rezerva acumulatul (SETTLE_CIP): costul stornat nu poate lasa investitia sub ce s-a decontat sau rezervat.
        var available = (await links.GetAvailableAsync([ConstructionWorkflow.SettleKey(construction.Id)], cancellationToken).ConfigureAwait(false))
            .Single().Available;
        if (cost.Status == 2 && (cost.IfrsOnly ? construction.IfrsOnlyRemaining : available) < cost.Amount)
        {
            throw ErpException.Conflict(ConstructionErrorCodes.Oversettled,
                "Costul a fost deja decontat (sau e rezervat de o decontare în ciornă) pe mijloace fixe: stornați sau anulați întâi decontarea.");
        }

        var reason = request.Reason.Trim();
        var saved = await store.ReverseCostAsync(context.CompanyId, context.UserId, request.CostId, date, reason, cancellationToken).ConfigureAwait(false);
        if (cost.SourceDocumentType is not null)
        {
            // Linia facturii sau a bonului de consum redevine de adaugat (CIP_IN).
            await links.DeactivateAsync(ConstructionWorkflow.CostRef(cost.Id), cancellationToken).ConfigureAwait(false);
        }

        await outbox.EnqueueAsync(new InvestitieCostStornat(construction.Id, construction.Number, cost.Id, cost.CostKind, date, cost.Amount, reason)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = cost.CostKind == (byte)ConstructionCostKind.OwnLabor || (cost.CostKind == (byte)ConstructionCostKind.CapitalizedInterest && !cost.IfrsOnly)
                ? ConstructionWorkflow.LaborAccounting(construction, cost.Id, cost.Amount, cost.CostCenterId, date, reversal: true)
                : null,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.Construction", construction.Id, new { ReversedCost = cost.Id, cost.Amount, ReversalDate = date, Reason = reason });
        return saved;
    }
}

internal sealed class SettleConstructionHandler(IConstructionStore constructions, IAssetIntakeStore intakes, IFixedAssetConfigurationStore config,
    IntakeLineBuilder lineBuilder, IDocumentLinkService links, ITransactionTypeService transactions, IPrecisionService precision, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SettleConstruction, SavedIntake>
{
    public async Task<SavedIntake> Handle(SettleConstruction request, CancellationToken cancellationToken)
    {
        var construction = await constructions.GetAsync(context.CompanyId, request.ConstructionId, cancellationToken).ConfigureAwait(false)
            ?? throw ConstructionWorkflow.NotFound();
        if (construction.Status == (byte)ConstructionStatus.Cancelled)
        {
            throw ErpException.Conflict(ConstructionErrorCodes.Status, "Investiția anulată nu se decontează.");
        }

        var key = ConstructionWorkflow.SettleKey(construction.Id);
        var available = (await links.GetAvailableAsync([key], cancellationToken).ConfigureAwait(false)).Single().Available;
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        decimal Round(decimal v) => precision.RoundAmount(v, info);

        var shares = request.Lines.Select(l => l.Share).ToList();
        var amount = ConstructionRules.SettledAmount(request.Method, shares, request.Amount, available, Round);
        if (amount <= 0m || amount > available)
        {
            // Investitia decontata integral are ramasul 0: orice decontare suplimentara e refuzata (M2-A6).
            throw ConstructionWorkflow.Oversettled(available);
        }

        var tx = await ConstructionWorkflow.TransactionAsync(transactions, context.CompanyId, FixedAssetDocumentTypes.AssetIntake, ConstructionWorkflow.SettleBehavior,
            request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var values = ConstructionRules.Allocate(amount, request.Method, shares, Round);
        var inputs = request.Lines.Select((l, i) => new AssetIntakeLineInput(l.Name.Trim(),
            l.AssetGroupId ?? construction.TargetAssetGroupId ?? throw ConstructionWorkflow.Invalid($"Linia {i + 1}: alegeți grupa fișei."),
            l.ClassificationId ?? construction.TargetClassificationId, values[i], 1, 0m, 0m, null, null, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId,
            l.DepartmentId, l.SerialNumber, l.ManufactureYear, l.WarrantyUntil, null, null, l.Notes, l.Books, l.CustodyId)).ToList();
        var source = new IntakeLineSource(FixedAssetDocumentTypes.ConstructionInProgress, construction.Id, null);
        var lines = await lineBuilder.BuildAsync(inputs, [.. inputs.Select(_ => source)], cancellationToken).ConfigureAwait(false);
        var mode = await IntakeRules.ModeAsync(config, context.CompanyId, tx, cancellationToken).ConfigureAwait(false);
        var record = new AssetIntakeRecord(null, context.CompanyId, tx.Id, request.DocumentDate, request.DocumentDate, mode, null, construction.Number, null, null,
            request.CommissionImmediately, false, string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), lines, null);
        var saved = await intakes.SaveAsync(record, context.UserId, cancellationToken).ConfigureAwait(false);
        var draft = await intakes.GetAsync(context.CompanyId, saved.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
        try
        {
            await links.ConsumeAsync(context.CompanyId, IntakeRules.Ref(saved.Id), tx.Id,
                [.. draft.Lines.Select(l => new LinkRequest(key, l.Id, null, l.IntakeValue + l.NonDeductibleVat + l.AdditionalCost, null))], LinkState.Draft,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ErpException ex) when (ex.Code == DocumentLinkErrorCodes.LinkQtyExceeded)
        {
            // O decontare simultana a luat ramasul intre citire si blocarea sursei.
            throw ConstructionWorkflow.Oversettled(available);
        }

        audit.Describe("FixedAssets.AssetIntake", saved.Id, new { tx.Code, Construction = construction.Number, Method = request.Method, Amount = amount, Assets = lines.Count });
        return new SavedIntake(saved.Id, draft.RowVersion);
    }
}
