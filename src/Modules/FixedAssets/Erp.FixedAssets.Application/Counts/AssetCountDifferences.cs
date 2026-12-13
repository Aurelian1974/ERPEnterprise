using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;
using MediatR;

namespace Erp.FixedAssets.Application.Counts;

// Diferentele, validarea si inchiderea inventarului (02.15 M7 2 regulile 4, 5; 3.3, 3.4; pasul M7.3; ecranul m7-03). Diferentele vin din constatare
// (fa.tvf_AssetCountDifferences); fiecare primeste o rezolvare cat inventarul e in desfasurare. Validarea cere toate rezolvarile (65860) si genereaza,
// in aceeasi tranzactie, ciornele legate: lipsa (IMF-LIP, OBC-LIP), mutarea (BMF-MAN, OBT-MAN), deprecierea (MVM-DEP), casarea (IMF-CAS, OBC-MAN),
// conservarea (CNS-PUN) si plusul de mijloc fix (MFI-PLS); plusul de obiecte de inventar se face prin Stocuri (S2), fara document aici. Inchiderea cere
// documentele validate (65861). Procesul-verbal tipareste perimetrul, comisiile, rezultatele pe locatii si diferentele cu documentele lor.

public static class AssetCountDifferenceKinds
{
    public const byte Missing = 1;
    public const byte Surplus = 2;
    public const byte OtherLocation = 3;
    public const byte Condition = 4;
    public const byte Extra = 5;
    public const byte Documentary = 6;
}

public static class AssetCountResolutionKinds
{
    public const byte Charged = 1;
    public const byte NonImputable = 2;
    public const byte Surplus = 3;
    public const byte Move = 4;
    public const byte Impairment = 5;
    public const byte Scrap = 6;
    public const byte Conservation = 7;
    public const byte NoAction = 8;
    public const byte ScanError = 9;
    public const byte DisposedLater = 10;
    public const byte Confirmed = 11;
}

public sealed record AssetCountDifferenceData(long? AssetCountLineId, long? AssetCountScanId, byte DifferenceKind, byte? LineKind, long? AssetId,
    long? InUseRecordId, long? ThirdPartyAssetId, string? LabelCode, string? Name, int? ExpectedLocationId, string? ExpectedLocationName,
    int? FoundLocationId, string? FoundLocationName, int? ExpectedEmployeeId, string? ExpectedEmployeeName, decimal? ExpectedQuantity,
    decimal? FoundQuantity, decimal Quantity, decimal? BookValue, byte? Condition, long? ResolutionId, byte? ResolutionKind, int? ChargeEmployeeId,
    string? ChargeEmployeeName, decimal? ChargeAmount, decimal? FairValue, int? AssetGroupId, string? Reason, string? DocumentType, long? DocumentId,
    string? DocumentNumber, bool? DocumentValidated);

public sealed record AssetCountResolutionInput(long? AssetCountLineId, long? AssetCountScanId, byte DifferenceKind, byte ResolutionKind,
    int? ChargeEmployeeId = null, decimal? ChargeAmount = null, decimal? FairValue = null, int? AssetGroupId = null, string? Reason = null);

/// <summary>O rezolvare care genereaza document la validare, cu datele bunului si locul curent al fisei.</summary>
public sealed record AssetCountResolutionToGenerate(long ResolutionId, byte DifferenceKind, byte ResolutionKind, byte? LineKind, long? AssetId,
    long? InUseRecordId, decimal Quantity, int? FoundLocationId, int? ChargeEmployeeId, decimal? ChargeAmount, decimal? FairValue, int? AssetGroupId,
    string? Name, string? LabelCode, string? Reason, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId, int? CustodyId);

public sealed record AssetCountDocumentLink(long ResolutionId, string DocumentType, long DocumentId);

public sealed record AssetCountYearStatus(int Closed, int Open, bool HasAssets, string? LastClosedNumber);

public sealed record ResolvedAssetCount(byte[] RowVersion);

public sealed record ValidatedAssetCount(byte[] RowVersion, IReadOnlyList<AssetCountGeneratedDocument> Documents);

public interface IAssetCountResolutionStore
{
    Task<IReadOnlyList<AssetCountDifferenceData>> DifferencesAsync(int companyId, long id, CancellationToken ct);

    Task<byte[]> ResolveAsync(int companyId, int userId, long id, IReadOnlyList<AssetCountResolutionInput> resolutions, CancellationToken ct);

    Task<(IReadOnlyList<AssetCountResolutionToGenerate> ToGenerate, byte[] RowVersion)> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion,
        string? unfinishedReason, CancellationToken ct);

    Task LinkAsync(int companyId, long id, IReadOnlyList<AssetCountDocumentLink> links, CancellationToken ct);

    Task<byte[]> CloseAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<IReadOnlyList<AssetCountAccountRowDto>> ResultAsync(int companyId, long id, CancellationToken ct);

    Task<AssetCountYearStatus> YearStatusAsync(int companyId, int year, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record GetAssetCountDifferences(long Id) : IQuery<IReadOnlyList<AssetCountDifferenceDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record PrintAssetCountReport(long Id) : IQuery<ExportedFile>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record GetAssetCountResult(long Id) : IQuery<IReadOnlyList<AssetCountResultRowDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountResolve)]
[Audited("FixedAssets.AssetCount.Resolve")]
public sealed record SaveAssetCountResolutions(long Id, IReadOnlyList<AssetCountResolutionInput> Resolutions) : ICommand<ResolvedAssetCount>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountValidate)]
[Audited("FixedAssets.AssetCount.Validate")]
/// UnfinishedReason: validarea cu locatii neincheiate (plan 5.3, punctul 6), numai cu dreptul FixedAssets.Count.ForceUnfinished; motivul ramane pe inventar.
public sealed record ValidateAssetCount(long Id, byte[] RowVersion, string? UnfinishedReason = null) : ICommand<ValidatedAssetCount>;

internal sealed class ValidateAssetCountValidator : AbstractValidator<ValidateAssetCount>
{
    public ValidateAssetCountValidator() =>
        RuleFor(x => x.UnfinishedReason).MaximumLength(500).WithName("unfinishedReason").WithMessage("Motivul are cel mult 500 de caractere.");
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountValidate)]
[Audited("FixedAssets.AssetCount.Close")]
public sealed record CloseAssetCount(long Id, byte[] RowVersion) : ICommand<ResolvedAssetCount>;

public sealed class SaveAssetCountResolutionsValidator : AbstractValidator<SaveAssetCountResolutions>
{
    public SaveAssetCountResolutionsValidator()
    {
        RuleFor(x => x.Resolutions).NotEmpty().WithName("resolutions").WithMessage("Trimiteți cel puțin o rezolvare.");
        RuleForEach(x => x.Resolutions).ChildRules(r =>
        {
            r.RuleFor(x => x).Must(x => (x.AssetCountLineId is null) != (x.AssetCountScanId is null)).OverridePropertyName("assetCountLineId")
                .WithMessage("Rezolvarea este a unei linii sau a unei scanări extra.");
            r.RuleFor(x => x.DifferenceKind).InclusiveBetween((byte)1, (byte)6).WithName("differenceKind").WithMessage("Felul diferenței nu este valid.");
            r.RuleFor(x => x.ResolutionKind).InclusiveBetween((byte)1, (byte)11).WithName("resolutionKind").WithMessage("Alegeți rezolvarea.");
            r.RuleFor(x => x.ChargeEmployeeId).NotNull().When(x => x.ResolutionKind == AssetCountResolutionKinds.Charged).WithName("chargeEmployeeId")
                .WithMessage("Alegeți persoana căreia i se impută lipsa.");
            r.RuleFor(x => x.ChargeAmount).NotNull().GreaterThan(0m).When(x => x.ResolutionKind == AssetCountResolutionKinds.Charged)
                .WithName("chargeAmount").WithMessage("Suma imputată este mai mare decât zero.");
            r.RuleFor(x => x.FairValue).GreaterThan(0m).When(x => x.FairValue is not null).WithName("fairValue")
                .WithMessage("Valoarea justă este mai mare decât zero.");
            r.RuleFor(x => x.Reason).NotEmpty().When(x => x.ResolutionKind is AssetCountResolutionKinds.NoAction or AssetCountResolutionKinds.ScanError)
                .WithName("reason").WithMessage("Scrieți motivul.");
            r.RuleFor(x => x.Reason).MaximumLength(500).WithName("reason").WithMessage("Motivul are cel mult 500 de caractere.");
        });
    }
}

internal sealed class AssetCountDifferenceHandlers(IAssetCountStore counts, IAssetCountResolutionStore store, IAssetCountPrinter printer,
    ICompanyDirectory companies, ITransactionTypeService transactions, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time,
    IRequestHandler<CreateAssetDisposal, SavedAssetDisposal> disposals, IRequestHandler<CreateInUseOperation, SavedInUseOperation> operations,
    IRequestHandler<CreateAssetTransfer, SavedAssetTransfer> transfers, IRequestHandler<CreateAssetValueChange, SavedAssetValueChange> valueChanges,
    IRequestHandler<CreateAssetConservation, SavedAssetConservation> conservations, IAssetIntakeStore intakes, IFixedAssetConfigurationStore faConfig,
    IntakeLineBuilder intakeLines, IAssetThresholdPolicy thresholds)
    : IQueryHandler<GetAssetCountDifferences, IReadOnlyList<AssetCountDifferenceDto>>, IQueryHandler<PrintAssetCountReport, ExportedFile>,
    IQueryHandler<GetAssetCountResult, IReadOnlyList<AssetCountResultRowDto>>, ICommandHandler<SaveAssetCountResolutions, ResolvedAssetCount>,
    ICommandHandler<ValidateAssetCount, ValidatedAssetCount>, ICommandHandler<CloseAssetCount, ResolvedAssetCount>
{
    public async Task<IReadOnlyList<AssetCountDifferenceDto>> Handle(GetAssetCountDifferences request, CancellationToken cancellationToken) =>
        [.. (await store.DifferencesAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)).Select(d => d.ToDto())];

    public async Task<IReadOnlyList<AssetCountResultRowDto>> Handle(GetAssetCountResult request, CancellationToken cancellationToken) =>
        [.. (await store.ResultAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false))
            .Select(r => new AssetCountResultRowDto(r.AccountCode, FaAmounts.Money(r.BookValue), FaAmounts.Money(r.InventoryValue)))];

    public async Task<ExportedFile> Handle(PrintAssetCountReport request, CancellationToken cancellationToken)
    {
        var count = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var differences = await store.DifferencesAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        var company = await companies.GetAtAsync(context.CompanyId, count.CountDate, cancellationToken).ConfigureAwait(false);
        var name = string.Concat(count.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"proces-verbal-inventariere-{name}.pdf", "application/pdf", printer.PrintReport(count, differences, company));
    }

    public async Task<ResolvedAssetCount> Handle(SaveAssetCountResolutions request, CancellationToken cancellationToken)
    {
        await CheckSurplusThresholdAsync(request.Resolutions, cancellationToken).ConfigureAwait(false);
        var rowVersion = await store.ResolveAsync(context.CompanyId, context.UserId, request.Id, request.Resolutions, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new
        {
            Resolutions = request.Resolutions.Count,
            Kinds = request.Resolutions.GroupBy(r => r.ResolutionKind).ToDictionary(g => g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), g => g.Count()),
        });
        return new ResolvedAssetCount(rowVersion);
    }

    /// <summary>
    /// Plusul de mijloc fix (MFI-PLS) intra cu valoarea justa la data zilei: sub pragul de valoare, pe o grupa corporala care nu primeste bunuri sub prag
    /// (politica firmei si a grupei, ca la intrare, 65007), intrarea generata nu s-ar putea valida, deci rezolvarea e refuzata si bunul se trece ca plus de
    /// obiecte de inventar (pasul M7.8, rămase).
    /// </summary>
    private async Task CheckSurplusThresholdAsync(IReadOnlyList<AssetCountResolutionInput> resolutions, CancellationToken ct)
    {
        var surpluses = resolutions.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Surplus && r.AssetGroupId is not null && r.FairValue is not null)
            .ToList();
        if (surpluses.Count == 0)
        {
            return;
        }

        var today = BusinessDay.Today(time);
        if (await thresholds.GetThresholdAsync(context.CompanyId, today, ct).ConfigureAwait(false) is not { } threshold)
        {
            return;
        }

        var settings = await faConfig.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false);
        var policy = settings is null ? BelowThresholdPolicy.InventoryObject : (BelowThresholdPolicy)settings.BelowThresholdPolicy;
        foreach (var r in surpluses.Where(r => r.FairValue < threshold))
        {
            var group = await faConfig.GetGroupAsync(context.CompanyId, r.AssetGroupId!.Value, ct).ConfigureAwait(false);
            if (group is not null && (AssetNature)group.Nature == AssetNature.Tangible && !ThresholdRules.MayEnterBelowThreshold(policy, group.AllowBelowThreshold))
            {
                throw IntakeRules.Invalid("FA_COUNT_INVALID", string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"),
                    $"Plusul cu valoarea justă de {r.FairValue:N2} lei este sub pragul de {threshold:N2} lei al mijloacelor fixe; alegeți o grupă de obiecte de inventar (plus de obiecte de inventar, intrare prin Stocuri)."));
            }
        }
    }

    public async Task<ValidatedAssetCount> Handle(ValidateAssetCount request, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request.UnfinishedReason) ? null : request.UnfinishedReason.Trim();
        if (reason is not null && !context.HasPermission(FixedAssetsPermissions.CountForceUnfinished))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "FA_COUNT_FORCE_FORBIDDEN",
                $"Validarea cu locații neîncheiate cere dreptul {FixedAssetsPermissions.CountForceUnfinished}.");
        }

        var count = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var (toGenerate, _) = await store.ValidateAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, reason, cancellationToken)
            .ConfigureAwait(false);
        var links = await GenerateAsync(count, toGenerate, cancellationToken).ConfigureAwait(false);
        await store.LinkAsync(context.CompanyId, request.Id, links, cancellationToken).ConfigureAwait(false);

        var documents = links.Select(l => new AssetCountGeneratedDocument(l.DocumentType, l.DocumentId)).Distinct().ToList();
        var differences = (await store.DifferencesAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)).Count;
        await outbox.EnqueueAsync(new InventariereMfValidata(count.Id, count.Number, count.CountDate, differences, documents), cancellationToken)
            .ConfigureAwait(false);
        var reloaded = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { count.Number, Differences = differences, Documents = documents.Count, UnfinishedReason = reason });
        return new ValidatedAssetCount(reloaded.RowVersion, documents);
    }

    public async Task<ResolvedAssetCount> Handle(CloseAssetCount request, CancellationToken cancellationToken)
    {
        var count = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var rowVersion = await store.CloseAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new InventariereMfInchisa(count.Id, count.Number, count.CountDate), cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { count.Number, Status = AssetCountStatuses.Closed });
        return new ResolvedAssetCount(rowVersion);
    }

    /// <summary>
    /// Ciornele rezolvarilor, cate una pe fel (toate lipsurile de mijloace fixe intr-un IMF-LIP etc.), create prin handler-ele documentelor in tranzactia
    /// validarii; documentul are data zilei si referinta inventarului in observatii. Intoarce legaturile rezolvare - document.
    /// </summary>
    private async Task<List<AssetCountDocumentLink>> GenerateAsync(AssetCountData count, IReadOnlyList<AssetCountResolutionToGenerate> rows,
        CancellationToken ct)
    {
        var links = new List<AssetCountDocumentLink>();
        var today = BusinessDay.Today(time);
        var notes = $"Generat din inventarul {count.Number} din {count.CountDate:dd.MM.yyyy}.";

        async Task Link(IReadOnlyList<AssetCountResolutionToGenerate> group, string documentType, Func<Task<long>> create)
        {
            if (group.Count == 0)
            {
                return;
            }

            var id = await create().ConfigureAwait(false);
            links.AddRange(group.Select(r => new AssetCountDocumentLink(r.ResolutionId, documentType, id)));
        }

        bool Shortage(AssetCountResolutionToGenerate r) => r.ResolutionKind is AssetCountResolutionKinds.Charged or AssetCountResolutionKinds.NonImputable;
        var assetShortages = rows.Where(r => Shortage(r) && r.LineKind == AssetCountLineKinds.Asset).ToList();
        var inUseShortages = rows.Where(r => Shortage(r) && r.LineKind == AssetCountLineKinds.InUse).ToList();
        var assetMoves = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Move && r.LineKind == AssetCountLineKinds.Asset).ToList();
        var inUseMoves = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Move && r.LineKind == AssetCountLineKinds.InUse).ToList();
        var impairments = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Impairment).ToList();
        var assetScraps = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Scrap && r.LineKind == AssetCountLineKinds.Asset).ToList();
        var inUseScraps = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Scrap && r.LineKind == AssetCountLineKinds.InUse).ToList();
        var conserved = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Conservation).ToList();
        var surpluses = rows.Where(r => r.ResolutionKind == AssetCountResolutionKinds.Surplus).ToList();

        // Handler-ele documentelor sunt apelate direct, fara pipeline: dreptul de creare al fiecarui fel de document se verifica aici, inainte de orice ciorna
        // (operatiile OB isi verifica singure dreptul pe fel, InUseOperationKinds.Permission) (M7.3, plan 5.1).
        Require(assetShortages.Count + assetScraps.Count > 0, FixedAssetsPermissions.DisposalCreate);
        Require(assetMoves.Count > 0, FixedAssetsPermissions.TransferCreate);
        Require(impairments.Count > 0, FixedAssetsPermissions.ValueChangeCreate);
        Require(conserved.Count > 0, FixedAssetsPermissions.ConservationManage);
        Require(surpluses.Count > 0, FixedAssetsPermissions.IntakeCreate);

        await Link(assetShortages, FixedAssetDocumentTypes.AssetDisposal, async () => (await disposals.Handle(new CreateAssetDisposal(
            await TransactionAsync(FixedAssetDocumentTypes.AssetDisposal, "IMF-LIP", ct).ConfigureAwait(false), today, null, null, notes,
            [.. assetShortages.Select(r => new AssetDisposalLineInput(r.AssetId!.Value))], null,
            Charges: [.. assetShortages.Select(r => new AssetDisposalChargeInput(r.AssetId!.Value, r.ResolutionKind, r.ChargeEmployeeId, null, r.ChargeAmount))]),
            ct).ConfigureAwait(false)).Id).ConfigureAwait(false);

        await Link(inUseShortages, FixedAssetDocumentTypes.InUseWriteOff, async () => (await operations.Handle(new CreateInUseOperation(
            await TransactionAsync(FixedAssetDocumentTypes.InUseWriteOff, "OBC-LIP", ct).ConfigureAwait(false), today, $"Lipsă la inventarul {count.Number}",
            notes, [.. inUseShortages.Select((r, i) => new InUseOperationLineInput((short)(i + 1), r.InUseRecordId!.Value, r.Quantity,
                Treatment: r.ResolutionKind, ChargeEmployeeId: r.ChargeEmployeeId, ChargeAmount: r.ChargeAmount))]), ct).ConfigureAwait(false)).Id)
            .ConfigureAwait(false);

        await Link(assetMoves, FixedAssetDocumentTypes.AssetTransfer, async () => (await transfers.Handle(new CreateAssetTransfer(
            await TransactionAsync(FixedAssetDocumentTypes.AssetTransfer, "BMF-MAN", ct).ConfigureAwait(false), today, null, null, null, notes,
            [.. assetMoves.Select(r => new AssetTransferLineInput(r.AssetId!.Value, r.FoundLocationId, r.ResponsibleEmployeeId, r.CostCenterId,
                r.DepartmentId, r.CustodyId))]), ct).ConfigureAwait(false)).Id).ConfigureAwait(false);

        await Link(inUseMoves, FixedAssetDocumentTypes.InUseTransfer, async () => (await operations.Handle(new CreateInUseOperation(
            await TransactionAsync(FixedAssetDocumentTypes.InUseTransfer, "OBT-MAN", ct).ConfigureAwait(false), today,
            $"Găsit în alt loc la inventarul {count.Number}", notes,
            [.. inUseMoves.Select((r, i) => new InUseOperationLineInput((short)(i + 1), r.InUseRecordId!.Value, r.Quantity, ToLocationId: r.FoundLocationId))]),
            ct).ConfigureAwait(false)).Id).ConfigureAwait(false);

        await Link(impairments, FixedAssetDocumentTypes.AssetValueChange, async () => (await valueChanges.Handle(new CreateAssetValueChange(
            await TransactionAsync(FixedAssetDocumentTypes.AssetValueChange, "MVM-DEP", ct).ConfigureAwait(false), today, null, null, null, notes,
            [.. impairments.Select(r => new AssetValueChangeLineInput(r.AssetId!.Value, RecoverableValue: r.FairValue))]), ct).ConfigureAwait(false)).Id).ConfigureAwait(false);

        await Link(assetScraps, FixedAssetDocumentTypes.AssetDisposal, async () => (await disposals.Handle(new CreateAssetDisposal(
            await TransactionAsync(FixedAssetDocumentTypes.AssetDisposal, "IMF-CAS", ct).ConfigureAwait(false), today, null, null, notes,
            [.. assetScraps.Select(r => new AssetDisposalLineInput(r.AssetId!.Value))], null), ct).ConfigureAwait(false)).Id).ConfigureAwait(false);

        await Link(inUseScraps, FixedAssetDocumentTypes.InUseWriteOff, async () => (await operations.Handle(new CreateInUseOperation(
            await TransactionAsync(FixedAssetDocumentTypes.InUseWriteOff, "OBC-MAN", ct).ConfigureAwait(false), today,
            $"Casare propusă la inventarul {count.Number}", notes,
            [.. inUseScraps.Select((r, i) => new InUseOperationLineInput((short)(i + 1), r.InUseRecordId!.Value, r.Quantity, Condition: 3))]), ct)
            .ConfigureAwait(false)).Id).ConfigureAwait(false);

        await Link(conserved, FixedAssetDocumentTypes.AssetConservation, async () => (await conservations.Handle(new CreateAssetConservation(
            await TransactionAsync(FixedAssetDocumentTypes.AssetConservation, "CNS-PUN", ct).ConfigureAwait(false), today, null, null, null, notes,
            [.. conserved.Select(r => r.AssetId!.Value)]), ct).ConfigureAwait(false)).Id).ConfigureAwait(false);

        // Plusul de mijloc fix (MFI-PLS): intrare sursata din inventar (Intake.CountSurplus, linia sursa = rezolvarea), cu valoarea justa si locul gasit;
        // nu trece prin salvarea manuala, care refuza tranzactiile generate.
        await Link(surpluses, FixedAssetDocumentTypes.AssetIntake, async () =>
        {
            var tx = await transactions.GetAsync(await TransactionAsync(FixedAssetDocumentTypes.AssetIntake, "MFI-PLS", ct).ConfigureAwait(false), ct)
                .ConfigureAwait(false);
            var mode = await IntakeRules.ModeAsync(faConfig, context.CompanyId, tx, ct).ConfigureAwait(false);
            var lines = await intakeLines.BuildAsync(
                [.. surpluses.Select(r => new AssetIntakeLineInput(r.Name ?? r.LabelCode ?? count.Number ?? string.Empty, r.AssetGroupId!.Value, null,
                    r.FairValue!.Value, LocationId: r.FoundLocationId, Notes: r.Reason))],
                [.. surpluses.Select(r => (IntakeLineSource?)new IntakeLineSource(FixedAssetDocumentTypes.AssetCount, count.Id, r.ResolutionId))], ct)
                .ConfigureAwait(false);
            return (await intakes.SaveAsync(new AssetIntakeRecord(null, context.CompanyId, tx.Id, today, today, mode, null, count.Number, null, null, false,
                false, notes, lines, null), context.UserId, ct).ConfigureAwait(false)).Id;
        }).ConfigureAwait(false);

        return links;
    }

    private void Require(bool needed, string permission)
    {
        if (needed && !context.HasPermission(permission))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden,
                $"Lipsește dreptul {permission}: documentul generat din inventar nu poate fi creat.");
        }
    }

    private async Task<int> TransactionAsync(string documentType, string code, CancellationToken ct) =>
        (await transactions.ListForUserAsync(context.CompanyId, documentType, ct).ConfigureAwait(false))
            .FirstOrDefault(t => t.IsActive && string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase))?.Id
        ?? throw ErpException.Conflict(FixedAssetErrorCodes.NotFound, $"Tranzacția {code} lipsește sau este inactivă: documentul nu poate fi generat.");

    private async Task<AssetCountData> LoadAsync(long id, CancellationToken ct) =>
        await counts.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false)
        ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Inventarul nu există în firma curentă.");
}
