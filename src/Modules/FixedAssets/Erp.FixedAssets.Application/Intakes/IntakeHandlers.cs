using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Intakes;

/// <summary>
/// Comportamentele intrarii si operatia trimisa la contare (OperationTypeCode pe componenta AssetCost), din care C2 alege contrapartida (M2 3.4 pasul 4).
/// Codurile sunt fixe, in cod, ca nomenclatorul modurilor de obtinere sa poata fi redenumit fara a schimba contarea.
/// </summary>
public static class IntakeOperations
{
    public const string OwnProduction = "OWN_PRODUCTION";
    public const string Contribution = "CONTRIBUTION";
    public const string Donation = "DONATION";
    public const string FinanceLease = "FINANCE_LEASE";

    /// <summary>Intrarea din factura de furnizor (MFI-FF, M2.4): contrapartida 231.PRL, unde a pus-o factura.</summary>
    public const string SupplierInvoice = "SUPPLIER_INVOICE";

    public const string FromSupplierInvoiceBehavior = "Intake.FromSupplierInvoice";

    /// <summary>Intrarea din NIR (MFI-NIR, M2.4b): contrapartida tot 231.PRL, pusă de NIR („231.PRL = 408”).</summary>
    public const string FromReceiptBehavior = "Intake.FromReceipt";

    /// <summary>Ajustarea de preț NIR → factură (MFI-ADJ, M2.4b): diferența de pe 231.PRL trece pe fișă.</summary>
    public const string PriceAdjustmentBehavior = "Intake.PriceAdjustment";

    private static readonly Dictionary<string, string> Manual = new(StringComparer.Ordinal)
    {
        ["Intake.OwnProduction"] = OwnProduction,
        ["Intake.Contribution"] = Contribution,
        ["Intake.Donation"] = Donation,
        ["Intake.FinanceLease"] = FinanceLease,
    };

    /// <summary>Comportamentele fara sursa acceptate de M2.2.</summary>
    public static bool IsManual(string behavior) => Manual.ContainsKey(behavior);

    public static string? OperationOf(string behavior) =>
        behavior is FromSupplierInvoiceBehavior or FromReceiptBehavior or PriceAdjustmentBehavior ? SupplierInvoice
        : behavior == ConstructionWorkflow.SettleBehavior ? ConstructionWorkflow.SettleOperation
        : Manual.GetValueOrDefault(behavior);

    /// <summary>Tipul documentului sursă al intrării din achiziții: factura (MFI-FF) sau NIR-ul (MFI-NIR); null pentru celelalte comportamente.</summary>
    public static string? PurchaseSourceOf(string behavior) => behavior switch
    {
        FromSupplierInvoiceBehavior => Behaviors.FixedAssetBehaviors.SupplierInvoice,
        FromReceiptBehavior => Behaviors.FixedAssetBehaviors.GoodsReceipt,
        _ => null,
    };

    public const string FinanceLeaseBehavior = "Intake.FinanceLease";
}

/// <summary>Grupa (contul 231.INV / 235) si proiectul investitiei decontate de o intrare MFI-INC, pentru creditul notei.</summary>
public sealed record SettledConstruction(int AssetGroupId, int ProjectId);

/// <summary>
/// Blocul de contare al intrarii si al stornarii ei (C2 3.1): AssetCost pe fiecare fisa, pe regimul contabil, cu grupa ei. La decontarea investitiei (MFI-INC, M2.5)
/// fiecare fisa are si componenta ConstructionCost, cu grupa si proiectul investitiei: nota „21x = 231.INV”.
/// </summary>
public static class IntakeAccounting
{
    public static AccountingPayload? Build(AssetIntakeDto intake, IReadOnlyList<PostedIntakeAsset> assets, DateOnly date, bool reversal,
        SettledConstruction? construction = null)
    {
        ArgumentNullException.ThrowIfNull(intake);
        ArgumentNullException.ThrowIfNull(assets);
        if (IntakeOperations.OperationOf(intake.Behavior) is not { } operation)
        {
            return null;
        }

        var components = assets
            .Select(a => (Asset: a, Book: a.Books.FirstOrDefault(b => b.BookCode == AssetBooks.Book)))
            .Where(x => x.Book is not null && x.Book.GrossValue != 0m)
            .Select(x => new AccountingComponent("AssetCost", x.Book!.GrossValue, x.Book.GrossValue)
            {
                AssetGroupId = x.Asset.AssetGroupId, AssetId = x.Asset.AssetId, InventoryNumber = x.Asset.InventoryNumber, OperationTypeCode = operation,
                CostCenterId = x.Asset.CostCenterId, PartnerId = intake.PartnerId,
                SourceLineRef = x.Asset.AssetId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            })
            .ToList();
        if (construction is not null)
        {
            components.AddRange([.. components.Select(c => new AccountingComponent("ConstructionCost", c.Amount, c.AmountRon)
            {
                AssetGroupId = construction.AssetGroupId, ProjectId = construction.ProjectId, OperationTypeCode = operation, AssetId = c.AssetId,
                InventoryNumber = c.InventoryNumber, SourceLineRef = c.SourceLineRef,
            })]);
        }

        return new AccountingPayload(FixedAssetDocumentTypes.AssetIntake, intake.Number, reversal ? date : intake.DocumentDate,
            reversal ? date : intake.AccountingDate, "RON", 1m, [], components)
        {
            SourceModule = FixedAssetsModule.Code, DocumentId = intake.Id, PartnerId = intake.PartnerId, IsReversal = reversal,
            ReversedDocumentId = reversal ? intake.Id : null,
        };
    }
}

internal sealed class GetAssetIntakesHandler(IAssetIntakeStore store, ICurrentContext context) : IQueryHandler<GetAssetIntakes, IReadOnlyList<AssetIntakeListItemDto>>
{
    public Task<IReadOnlyList<AssetIntakeListItemDto>> Handle(GetAssetIntakes request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.DateFrom, request.DateTo, cancellationToken);
}

internal sealed class GetAssetIntakeHandler(IAssetIntakeStore store, ICurrentContext context) : IQueryHandler<GetAssetIntake, AssetIntakeDto>
{
    public async Task<AssetIntakeDto> Handle(GetAssetIntake request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
}

/// <summary>Regulile comune ale handler-elor intrarii.</summary>
internal static class IntakeRules
{
    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Intrarea nu există în firma curentă.");

    public static ErpException Invalid(string code, string message) => new(ErpErrorKind.Validation, code, message);

    public static DocumentRef Ref(long id) => new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.AssetIntake, id);

    /// <summary>Intrarea are linii preluate din documente sursă (factura, NIR-ul), cu legături ASSET_IN.</summary>
    public static bool IsSourced(AssetIntakeDto intake) => intake.Lines.Any(l => l.SourceDocumentType is not null);

    public static bool IsDepreciable(AssetNature nature) => nature is AssetNature.Tangible or AssetNature.Intangible;

    /// <summary>
    /// Modul de obtinere activ al comportamentului tranzactiei (nomenclatorul M1 3.11). Intrarea din NIR (MFI-NIR) e tot o achizitie: are modul intrarii din factura
    /// (ACHIZ), fiindca un mod are un singur comportament.
    /// </summary>
    public static async Task<int> ModeAsync(IFixedAssetConfigurationStore config, int companyId, TransactionTypeDto tx, CancellationToken ct)
    {
        var behavior = tx.Behavior == IntakeOperations.FromReceiptBehavior ? IntakeOperations.FromSupplierInvoiceBehavior : tx.Behavior;
        var nomenclatures = await config.ListNomenclaturesAsync(companyId, ct).ConfigureAwait(false);
        var mode = nomenclatures.Items.FirstOrDefault(i => i.Kind == NomenclatureKinds.Mode && i.IsActive && i.IntakeBehavior == behavior)
            ?? throw Invalid(IntakeErrorCodes.IntakeInvalid, $"Nu există un mod de obținere activ pentru tranzacția {tx.Code}.");
        return mode.Id!.Value;
    }
}

internal sealed class SaveAssetIntakeHandler(IAssetIntakeStore store, IFixedAssetConfigurationStore config, IntakeLineBuilder lineBuilder,
    ITransactionTypeService transactions, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveAssetIntake, SavedIntake>
{
    public async Task<SavedIntake> Handle(SaveAssetIntake request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetIntake || !tx.IsActive || (tx.CompanyId is { } owner && owner != context.CompanyId))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.TransactionNotSupported, "Tranzacția aleasă nu este o intrare activă a firmei.");
        }

        if (!IntakeOperations.IsManual(tx.Behavior))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.TransactionNotSupported,
                $"Tranzacția {tx.Code} se creează din documentul sursă (coada „Imobilizări de preluat”, investiția sau preluarea inițială).");
        }

        var mode = await IntakeRules.ModeAsync(config, context.CompanyId, tx, cancellationToken).ConfigureAwait(false);
        var lines = await lineBuilder.BuildAsync(request.Lines, null, cancellationToken).ConfigureAwait(false);
        var record = new AssetIntakeRecord(request.Id, context.CompanyId, tx.Id, request.DocumentDate, request.AccountingDate ?? request.DocumentDate,
            mode, request.PartnerId, string.IsNullOrWhiteSpace(request.SourceDocumentRef) ? null : request.SourceDocumentRef.Trim(),
            request.CurrencyCode, request.ExchangeRate, request.CommissionImmediately, tx.Behavior == IntakeOperations.FinanceLeaseBehavior,
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), lines, request.RowVersion);
        var saved = await store.SaveAsync(record, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetIntake", saved.Id, new { tx.Code, record.DocumentDate, Lines = lines.Count, Total = lines.Sum(l => l.IntakeValue) });
        return saved;
    }
}

/// <summary>Linia documentului sursă a unei linii de intrare (factura, NIR-ul), purtată pe fișă și pe legătura ei; fără linie pentru sursa pe antet (investiția, MFI-INC).</summary>
public sealed record IntakeLineSource(string DocumentType, long DocumentId, long? LineId);

/// <summary>
/// Liniile ciornei de intrare (M2 3.4): desfacerea pe bucăți (valoarea, TVA-ul nedeductibil, costul și amortizarea anterioară, cu diferența pe prima), clasa implicită
/// a grupei și regimurile propuse de grupă când linia nu le dă. Sursa (opțională, aceeași poziție ca linia cerută) trece pe toate bucățile liniei.
/// </summary>
public sealed class IntakeLineBuilder(IFixedAssetConfigurationStore config, IAssetCatalogQueries catalog, IPrecisionService precision, ICurrentContext context)
{
    public async Task<List<AssetIntakeLineRecord>> BuildAsync(IReadOnlyList<AssetIntakeLineInput> inputs, IReadOnlyList<IntakeLineSource?>? sources, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var settings = await config.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        decimal Round(decimal v) => precision.RoundAmount(v, info);

        var groups = new Dictionary<int, AssetGroupEditDto>();
        var lines = new List<AssetIntakeLineRecord>();
        // Prima linie (dupa desfacerea pe bucati) a fiecarei linii din cerere, pentru legarea componentelor de linia lor principala.
        var firstLineOf = new Dictionary<int, short>();
        var next = 1;
        for (var index = 0; index < inputs.Count; index++)
        {
            firstLineOf[index + 1] = (short)next;
            next += Math.Max(inputs[index].Pieces, 1);
        }

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var source = sources is not null && index < sources.Count ? sources[index] : null;
            if (!groups.TryGetValue(input.AssetGroupId, out var group))
            {
                group = await config.GetGroupAsync(context.CompanyId, input.AssetGroupId, ct).ConfigureAwait(false)
                    ?? throw IntakeRules.Invalid(FixedAssetErrorCodes.NotFound, "Grupa aleasă nu există în firmă.");
                groups[group.Id!.Value] = group;
            }

            var classificationId = input.ClassificationId ?? group.DefaultClassificationId;
            var classification = classificationId is { } cid ? await catalog.GetClassificationAsync(cid, ct).ConfigureAwait(false) : null;
            var books = input.Books ?? DefaultBooks(group, classification, settings?.IfrsBookEnabled ?? false);
            var pieces = Math.Max(input.Pieces, 1);
            var values = RegisterRules.SplitValue(input.IntakeValue, pieces, Round);
            var vat = RegisterRules.SplitValue(input.NonDeductibleVat, pieces, Round);
            var cost = RegisterRules.SplitValue(input.AdditionalCost, pieces, Round);
            var prior = books.ToDictionary(b => b.BookCode, b => RegisterRules.SplitValue(b.PriorAccumulatedDepreciation, pieces, Round), StringComparer.Ordinal);
            for (var piece = 0; piece < pieces; piece++)
            {
                var number = (short)(lines.Count + 1);
                var parent = input.ParentLineNumber is { } p ? firstLineOf[p] : (short?)null;
                lines.Add(new AssetIntakeLineRecord(number, input.Name.Trim(), input.ItemId, input.ItemVariantId, group.Id!.Value, classificationId, values[piece],
                    vat[piece], cost[piece], input.LocationId, input.ResponsibleEmployeeId, input.CostCenterId, input.DepartmentId,
                    string.IsNullOrWhiteSpace(input.SerialNumber) ? null : input.SerialNumber.Trim(), input.ManufactureYear, input.WarrantyUntil,
                    parent, input.SupplierPartnerId, source?.DocumentType, source?.DocumentId, source?.LineId,
                    string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                    [.. books.Select(b => b with { PriorAccumulatedDepreciation = prior[b.BookCode][piece] })]));
            }
        }

        return lines;
    }

    /// <summary>Regimurile propuse de grupa (M2 3.2): profilul si durata grupei sau, fara durata, cea propusa din clasa; IFRS numai daca e activ.</summary>
    private static IReadOnlyList<AssetIntakeBookInput> DefaultBooks(AssetGroupEditDto group, ClassificationDto? classification, bool ifrs) =>
        [.. group.Books.Where(b => b.BookCode != AssetBooks.Ifrs || ifrs).Select(b =>
        {
            var life = b.DefaultLifeMonths ?? FiscalRules.ProposedLifeMonths(b.BookCode == AssetBooks.Tax, classification?.MinLifeYears, classification?.MaxLifeYears)
                ?? throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid,
                    $"Grupa {group.Code} nu are durată propusă pe regimul {b.BookCode}; completați durata pe linie.");
            return new AssetIntakeBookInput(b.BookCode, b.DepreciationProfileId, (short)life);
        })];
}

internal sealed class ValidateAssetIntakeHandler(IAssetIntakeStore store, IFixedAssetConfigurationStore config, IAssetCatalogQueries catalog,
    IAssetThresholdPolicy thresholds, IAccountingPeriodGuard periods, INumberSeriesService numbers, IOutbox outbox, ICurrentContext context,
    TimeProvider time, IAuditScope audit, CommissioningWorkflow commissioningWorkflow, IDocumentLinkService links, IConstructionStore constructions)
    : ICommandHandler<ValidateAssetIntake, SavedIntake>, ICommandHandler<ReverseAssetIntake, SavedIntake>,
    ICommandHandler<CancelAssetIntake, SavedIntake>
{
    public async Task<SavedIntake> Handle(ValidateAssetIntake request, CancellationToken cancellationToken)
    {
        var intake = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
        if (intake.Status != 1)
        {
            throw ErpException.Conflict("FA_INTAKE_STATUS", "Intrarea nu mai este ciornă.");
        }

        await EnsureOpenAsync(intake.AccountingDate, cancellationToken).ConfigureAwait(false);
        var settings = await config.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var below = await CheckLinesAsync(intake, settings, cancellationToken).ConfigureAwait(false);

        var commissioning = intake.CommissionImmediately || settings?.AutoCommissionOnIntake == true ? intake.DocumentDate : (DateOnly?)null;
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetIntake, intake.DocumentDate, cancellationToken).ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, intake.Id, request.RowVersion, number.Formatted, below, cancellationToken)
            .ConfigureAwait(false);
        if (IntakeRules.IsSourced(intake))
        {
            // Liniile preluate din factura sau NIR (M2.4): legaturile ASSET_IN ale ciornei devin active (consumul definitiv al liniei sursa).
            await links.ActivateAsync(IntakeRules.Ref(intake.Id), cancellationToken).ConfigureAwait(false);
        }

        // Decontarea investitiei (MFI-INC, M2.5): investitia isi recalculeaza decontatul si starea (65106 peste acumulat).
        var construction = await SettledConstructionAsync(intake, cancellationToken).ConfigureAwait(false);
        var validated = intake with { Number = number.Formatted };
        await outbox.EnqueueAsync(new MijlocFixIntrat(intake.Id, number.Formatted, intake.DocumentDate, intake.AccountingDate, intake.TransactionCode,
            intake.AcquisitionModeCode, intake.PartnerId, intake.SourceDocumentRef, commissioning is not null, Events(posted))
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = IntakeAccounting.Build(validated, posted.Assets, intake.AccountingDate, reversal: false, construction),
        }, cancellationToken).ConfigureAwait(false);
        // PIF-ul la intrare (M2 3.7): document PIF-MFI validat, cu data intrarii, fara comisie, in aceeasi tranzactie.
        var commissioningNumber = commissioning is { } pif
            ? await commissioningWorkflow.CommissionIntakeAsync(intake.Id, pif, [.. intake.Lines.Select(l => (l.LineNumber, l.Id))], cancellationToken)
                .ConfigureAwait(false)
            : null;
        audit.Describe("FixedAssets.AssetIntake", intake.Id, new
        {
            Number = number.Formatted, Validated = true, Commissioning = commissioning, CommissioningNumber = commissioningNumber, InventoryNumbers = posted.Assets.Select(a => a.InventoryNumber).ToList(),
        });
        return new SavedIntake(intake.Id, posted.RowVersion);
    }

    public async Task<SavedIntake> Handle(ReverseAssetIntake request, CancellationToken cancellationToken)
    {
        var intake = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
        PriceAdjustments.EnsureNotAdjustment(intake);
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, intake.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        foreach (var commissioningId in posted.Commissionings ?? [])
        {
            // Fisele stornate nu mai sunt de pus in functiune: legaturile COMMISSION ale PIF-urilor lor se dezactiveaza.
            await links.DeactivateAsync(CommissioningWorkflow.Ref(commissioningId), cancellationToken).ConfigureAwait(false);
        }

        if (IntakeRules.IsSourced(intake))
        {
            // Linia facturii sau a NIR-ului redevine „de preluat” (M2 5.1, MijlocFixAnulat).
            await links.DeactivateAsync(IntakeRules.Ref(intake.Id), cancellationToken).ConfigureAwait(false);
        }

        var construction = await SettledConstructionAsync(intake, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new MijlocFixAnulat(intake.Id, intake.Number ?? string.Empty, date, intake.AcquisitionModeCode, reason, Events(posted))
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
            Accounting = IntakeAccounting.Build(intake, posted.Assets, date, reversal: true, construction),
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetIntake", intake.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedIntake(intake.Id, posted.RowVersion);
    }

    public async Task<SavedIntake> Handle(CancelAssetIntake request, CancellationToken cancellationToken)
    {
        var intake = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
        PriceAdjustments.EnsureNotAdjustment(intake);
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        if (IntakeRules.IsSourced(intake))
        {
            // Ciorna anulata elibereaza rezervarea liniilor sursa.
            await links.DeactivateAsync(IntakeRules.Ref(intake.Id), cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("FixedAssets.AssetIntake", request.Id, new { Cancelled = true });
        return saved;
    }

    /// <summary>Investitia decontata de intrare (MFI-INC): totalurile si starea ei se recalculeaza dupa validare sau stornare; grupa si proiectul merg in nota.</summary>
    private async Task<SettledConstruction?> SettledConstructionAsync(AssetIntakeDto intake, CancellationToken ct)
    {
        SettledConstruction? result = null;
        foreach (var id in ConstructionWorkflow.SettledBy(intake))
        {
            await constructions.RefreshAsync(context.CompanyId, id, ct).ConfigureAwait(false);
            var construction = await constructions.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) ?? throw ConstructionWorkflow.NotFound();
            result = new SettledConstruction(construction.AssetGroupId, construction.ProjectId);
        }

        return result;
    }

    private static List<AssetIntakeEventLine> Events(PostedIntake posted) =>
        [.. posted.Assets.Select(a => new AssetIntakeEventLine(a.AssetId, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId, a.CostCenterId,
            a.Books))];

    private async Task EnsureOpenAsync(DateOnly date, CancellationToken ct)
    {
        if (!await periods.CanWriteAsync(context.CompanyId, date, PeriodWriteKind.SourceDocument, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna lui {date:dd.MM.yyyy} este închisă; documentul nu se mai poate înregistra în ea.");
        }
    }

    /// <summary>
    /// Regulile cu date ale fiecarei linii (M2 3.4 pasul 1): grupa, clasa (65101), regimurile (profilul pe regim, restrictiile fiscale 65004, durata in
    /// intervalul clasei 65001 sau motivul si dreptul 65012), amortizarea preluata (65111), pragul (65007), locul (65102) si seria (65103).
    /// Intoarce fisele intrate sub prag cu politica grupei (marcate BelowThreshold).
    /// </summary>
    private async Task<List<long>> CheckLinesAsync(AssetIntakeDto intake, FixedAssetSettingsDto? settings, CancellationToken ct)
    {
        var profiles = (await config.ListProfilesAsync(ct).ConfigureAwait(false)).Where(p => p.Id is not null).ToDictionary(p => p.Id!.Value);
        var threshold = await thresholds.GetThresholdAsync(context.CompanyId, intake.DocumentDate, ct).ConfigureAwait(false);
        var policy = settings is null ? BelowThresholdPolicy.InventoryObject : (BelowThresholdPolicy)settings.BelowThresholdPolicy;
        var groups = new Dictionary<int, AssetGroupEditDto>();
        var below = new List<long>();
        foreach (var line in intake.Lines)
        {
            var where = $"Linia {line.LineNumber} ({line.Name})";
            if (!groups.TryGetValue(line.AssetGroupId, out var group))
            {
                group = await config.GetGroupAsync(context.CompanyId, line.AssetGroupId, ct).ConfigureAwait(false)
                    ?? throw IntakeRules.Invalid(FixedAssetErrorCodes.NotFound, $"{where}: grupa nu există.");
                groups[line.AssetGroupId] = group;
            }

            var nature = (AssetNature)group.Nature;
            if (!group.IsActive || nature is AssetNature.Construction or AssetNature.InventoryObject)
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid,
                    $"{where}: grupa {group.Code} nu primește mijloace fixe (este inactivă, de investiții în curs sau de obiecte de inventar).");
            }

            ClassificationDto? classification = null;
            if (line.ClassificationId is { } classId)
            {
                classification = await catalog.GetClassificationAsync(classId, ct).ConfigureAwait(false);
                if (classification is null || !classification.IsSelectable || classification.ValidTo < intake.DocumentDate)
                {
                    throw IntakeRules.Invalid(FixedAssetErrorCodes.ClassificationNotSelectable,
                        $"{where}: clasa aleasă nu are durată de amortizare sau este abrogată.");
                }
            }
            else if (nature == AssetNature.Tangible)
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.ClassificationRequired, $"{where}: alegeți clasa din catalogul HG 2139/2004.");
            }

            var gross = line.IntakeValue + line.NonDeductibleVat + line.AdditionalCost;
            CheckBooks(line, where, group, nature, classification, profiles, gross, settings?.IfrsBookEnabled ?? false);

            if (line.ParentLineNumber is not null)
            {
                continue;
            }

            if (nature == AssetNature.Tangible && threshold is { } t && gross < t)
            {
                if (!ThresholdRules.MayEnterBelowThreshold(policy, group.AllowBelowThreshold))
                {
                    throw IntakeRules.Invalid("FA_BELOW_THRESHOLD",
                        $"{where}: valoarea de {gross:N2} lei este sub pragul de {t:N2} lei; bunul se înregistrează ca obiect de inventar.");
                }

                below.Add(line.AssetId);
            }

            if ((group.RequireLocation && line.LocationId is null) || (group.RequireResponsible && line.ResponsibleEmployeeId is null))
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.PlacementRequired, $"{where}: grupa {group.Code} cere locația și responsabilul.");
            }

            if (group.TrackSerialNumber && string.IsNullOrWhiteSpace(line.SerialNumber))
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.SerialRequired, $"{where}: grupa {group.Code} cere seria de fabricație.");
            }
        }

        return below;
    }

    private void CheckBooks(AssetIntakeLineDto line, string where, AssetGroupEditDto group, AssetNature nature, ClassificationDto? classification,
        Dictionary<int, DepreciationProfileDto> profiles, decimal gross, bool ifrs)
    {
        var codes = line.Books.Select(b => b.BookCode).ToHashSet(StringComparer.Ordinal);
        if ((IntakeRules.IsDepreciable(nature) || nature == AssetNature.Land) && (!codes.Contains(AssetBooks.Book) || !codes.Contains(AssetBooks.Tax)))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, $"{where}: fișa cere regimul contabil și regimul fiscal.");
        }

        if (codes.Contains(AssetBooks.Ifrs) && !ifrs)
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, $"{where}: regimul IFRS nu este activ în firmă.");
        }

        var category = classification is null ? (FiscalCategory?)null : (FiscalCategory)classification.FiscalCategory;
        foreach (var book in line.Books)
        {
            var isTax = book.BookCode == AssetBooks.Tax;
            var mask = book.BookCode switch { AssetBooks.Book => 1, AssetBooks.Tax => 2, _ => 4 };
            if (!profiles.TryGetValue(book.DepreciationProfileId, out var profile) || !profile.IsActive)
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.NotFound, $"{where}: profilul de amortizare ales nu există sau este inactiv.");
            }

            var allowed = group.Books.FirstOrDefault(b => b.BookCode == book.BookCode)?.AllowedProfileIds ?? [];
            if ((profile.AllowedBooks & mask) == 0 || (allowed.Count > 0 && !allowed.Contains(profile.Id!.Value)
                && group.Books.FirstOrDefault(b => b.BookCode == book.BookCode)?.DepreciationProfileId != profile.Id))
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.ProfileBookNotAllowed, $"{where}: profilul {profile.Code} nu se folosește pe regimul {book.BookCode}.");
            }

            if (isTax && !FiscalRules.IsTaxMethodAllowed((DepreciationMethod)profile.Method, nature, category))
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.TaxMethodNotAllowed, $"{where}: metoda profilului {profile.Code} nu este permisă fiscal.");
            }

            if (profile.Method == (byte)DepreciationMethod.Degressive
                && DepreciationPlanCalculator.DegressiveCoefficient(profile.DegressiveCoefficients ?? string.Empty, book.UsefulLifeMonths / 12m) is null)
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.DegressiveLifeUnsupported,
                    $"{where}: profilul {profile.Code} nu are coeficient pentru o durată de {book.UsefulLifeMonths} luni.");
            }

            switch (FiscalRules.CheckLife(isTax, book.UsefulLifeMonths, classification?.MinLifeYears, classification?.MaxLifeYears,
                secondHand: book.PriorDepreciationMonths > 0))
            {
                case LifeCheck.TaxOutOfRange:
                    throw IntakeRules.Invalid(FixedAssetErrorCodes.TaxLifeOutOfRange,
                        $"{where}: pe regimul fiscal durata este între {classification!.MinLifeYears:0.##} și {classification.MaxLifeYears:0.##} ani (clasa {classification.Code}).");
                case LifeCheck.ReasonRequired when book.LifeReasonId is null || !context.HasPermission(FixedAssetsPermissions.UsefulLifeOutOfRange):
                    throw IntakeRules.Invalid(FixedAssetErrorCodes.UsefulLifeReasonRequired,
                        $"{where}: durata de {book.UsefulLifeMonths} luni pe regimul {book.BookCode} este în afara intervalului clasei; cere motivul și dreptul de durată în afara intervalului.");
            }

            if (!RegisterRules.IsPriorDepreciationValid(gross, book.PriorAccumulatedDepreciation, book.UsefulLifeMonths, book.PriorDepreciationMonths))
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.PriorDepreciationInvalid,
                    $"{where}: amortizarea anterioară pe regimul {book.BookCode} depășește valoarea sau lunile anterioare depășesc durata.");
            }
        }
    }
}
