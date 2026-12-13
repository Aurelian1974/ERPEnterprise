using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Bonul de miscare (02.15 M4 3.1; ecranul m4-01; pasul M4.1): ciorna cu fisele si locul nou (selectia in masa dupa responsabil sau locatie),
// validarea care muta locul in fa.AssetPlacement (MijlocFixMutat), confirmarea primirii pe linie, stornarea numai a ultimei operatii, anularea ciornei.

/// <summary>Locul nou al unei fise; un camp gol inseamna „fara” (nu „neschimbat”): ecranul porneste de la locul curent.</summary>
public sealed record AssetTransferLineInput(long AssetId, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId,
    int? CustodyId = null);

public sealed record AssetTransferLineDto(long Id, short LineNumber, long AssetId, string? InventoryNumber, string AssetName, byte AssetStatus,
    int? FromLocationId, string? FromLocationName, int? FromResponsibleEmployeeId, string? FromResponsibleName, int? FromCostCenterId,
    string? FromCostCenterCode, int? FromDepartmentId, int? LocationId, string? LocationName, int? ResponsibleEmployeeId, string? ResponsibleName,
    int? CostCenterId, string? CostCenterCode, int? DepartmentId, DateTime? ReceivedAt, string? ReceivedByName, int? FromCustodyId, int? CustodyId);

/// <summary>Bonul de miscare (m4-01). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.</summary>
public sealed record AssetTransferDto(long Id, int TransactionTypeId, string TransactionCode, string? Number, DateOnly DocumentDate, int? ReasonId,
    string? ReasonCode, string? ReasonName, int? FromEmployeeId, string? FromEmployeeName, int? ToEmployeeId, string? ToEmployeeName, bool RequiresReceipt,
    byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate, string? ReversalReason, DateTime CreatedAt, int CreatedBy,
    IReadOnlyList<AssetTransferLineDto> Lines, byte[] RowVersion);

public sealed record AssetTransferListItemDto(long Id, string? Number, DateOnly DocumentDate, string TransactionCode, byte Status, string? ReasonName,
    string? ToEmployeeName, bool RequiresReceipt, int AssetCount, int PendingReceiptCount);

/// <summary>O fisa propusa in selectia bonului, cu locul la data lui (numele schemei difera de AssetPlacementDto al fisei din registru).</summary>
public sealed record TransferCandidateDto(long AssetId, string InventoryNumber, string Name, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId,
    int? DepartmentId, DateOnly ValidFrom, int? CustodyId);

public sealed record SavedAssetTransfer(long Id, byte[] RowVersion);

public sealed record ReceiptConfirmed(long Id, byte[] RowVersion, int PendingCount);

public sealed record AssetTransferRecord(long? Id, int CompanyId, int TransactionTypeId, DateOnly DocumentDate, int? ReasonId, int? FromEmployeeId,
    int? ToEmployeeId, string? Notes, IReadOnlyList<AssetTransferLineInput> Lines, byte[]? RowVersion);

public sealed record PostedAssetTransfer(IReadOnlyList<AssetMove> Assets, byte[] RowVersion);

/// <summary>O linie a notei bonului cu analitice pe loc si gestiune (M4.1b): analiticul vechi si nou si soldurile BOOK ale fisei.</summary>
public sealed record TransferAccountingLine(short LineNumber, long AssetId, string InventoryNumber, int AssetGroupId, int? CostCenterId, string? FromAnalytic,
    string? ToAnalytic, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment);

/// <summary>
/// Portul bonurilor de miscare si al locului la o data (fa.usp_AssetTransfer_*, fa.usp_AssetPlacement_At). Erorile SQL: 65015 inexistenta, 65016
/// versiunea, 65401 starea fisei, 65402 luna amortizata, 65404 loc identic, 65405 starea documentului, 65406 date invalide, 65490 nu e ultima operatie.
/// </summary>
public interface IAssetTransferStore
{
    Task<IReadOnlyList<AssetTransferListItemDto>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, bool unconfirmed, CancellationToken ct);

    Task<AssetTransferDto?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedAssetTransfer> SaveAsync(AssetTransferRecord record, int userId, CancellationToken ct);

    Task<PostedAssetTransfer> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, bool requiresReceipt, CancellationToken ct);

    Task<ReceiptConfirmed> ConfirmReceiptAsync(int companyId, int userId, long id, byte[] rowVersion, IReadOnlyCollection<long> assetIds, bool onlyAsReceiver,
        CancellationToken ct);

    Task<PostedAssetTransfer> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason, CancellationToken ct);

    Task<SavedAssetTransfer> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<IReadOnlyList<AssetPlacementDto>> PlacementsAsync(int companyId, DateOnly date, long? assetId, int? employeeId, int? locationId, CancellationToken ct);

    /// <summary>Liniile notei de mutare intre analitice (fa.usp_AssetTransfer_Accounting); goala fara analitice pe loc sau gestiune.</summary>
    Task<IReadOnlyList<TransferAccountingLine>> AccountingAsync(int companyId, long id, CancellationToken ct);
}

/// <summary>
/// Nota bonului de miscare cu analitice pe loc si gestiune (02.15 M4 3.1, pasul M4.1b): pe fiecare fisa, valoarea bruta, amortizarea cumulata si
/// deprecierea trec de pe analiticul vechi pe cel nou (componentele ...In cu analiticul nou, ...Out cu cel vechi); la stornare sumele au semn opus.
/// Fara linii (firma fara analitice sau acelasi analitic), fara bloc de contare.
/// </summary>
/// <summary>O linie a notei de mutare intre analitice: referinta liniei, fisa, analiticul vechi si nou, soldurile BOOK mutate.</summary>
public sealed record AnalyticMoveLine(string Reference, long AssetId, string InventoryNumber, int AssetGroupId, int? CostCenterId, string? FromAnalytic,
    string? ToAnalytic, decimal GrossValue, decimal AccumulatedDepreciation, decimal Impairment);

public static class TransferAccounting
{
    public static AccountingPayload? Build(long id, string number, DateOnly date, bool reversal, IReadOnlyList<TransferAccountingLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Build(FixedAssetDocumentTypes.AssetTransfer, id, number, date, reversal,
            lines.Select(l => new AnalyticMoveLine(l.LineNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), l.AssetId, l.InventoryNumber,
                l.AssetGroupId, l.CostCenterId, l.FromAnalytic, l.ToAnalytic, l.GrossValue, l.AccumulatedDepreciation, l.Impairment)));
    }

    /// <summary>Nota de mutare intre analitice a oricarui document (bonul de miscare, repartizarea M4.1c): {X}In pe analiticul nou, {X}Out pe cel vechi.</summary>
    public static AccountingPayload? Build(string documentType, long id, string number, DateOnly date, bool reversal, IEnumerable<AnalyticMoveLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var sign = reversal ? -1m : 1m;
        var components = new List<AccountingComponent>();
        foreach (var l in lines)
        {
            Add("PlacementGross", l.GrossValue);
            Add("PlacementDepreciation", l.AccumulatedDepreciation);
            Add("PlacementImpairment", l.Impairment);

            void Add(string component, decimal amount)
            {
                if (amount == 0m)
                {
                    return;
                }

                var value = sign * amount;
                var reference = l.Reference;
                components.Add(new AccountingComponent(component + "In", value, value)
                {
                    AssetGroupId = l.AssetGroupId, AssetId = l.AssetId, InventoryNumber = l.InventoryNumber, CostCenterId = l.CostCenterId,
                    AccountAnalytic = l.ToAnalytic ?? string.Empty, SourceLineRef = reference,
                });
                components.Add(new AccountingComponent(component + "Out", value, value)
                {
                    AssetGroupId = l.AssetGroupId, AssetId = l.AssetId, InventoryNumber = l.InventoryNumber, CostCenterId = l.CostCenterId,
                    AccountAnalytic = l.FromAnalytic ?? string.Empty, SourceLineRef = reference,
                });
            }
        }

        return components.Count == 0 ? null
            : new AccountingPayload(documentType, number, date, date, "RON", 1m, [], components)
            {
                SourceModule = FixedAssetsModule.Code, DocumentId = id, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
            };
    }
}

/// <summary>Codurile de eroare ale operatiilor M4 (02.15 M4 7; 65405 si 65406 adaugate la M4.1).</summary>
public static class OperationErrorCodes
{
    public const string AssetStateInvalid = "FA_ASSET_STATE_INVALID";
    public const string Status = "FA_OPERATION_STATUS";
    public const string Invalid = "FA_OPERATION_INVALID";
    public const string AllocationActive = "FA_ANALYTIC_ALLOCATION_ACTIVE";
}

/// <summary>Cheia din DefaultsJson a tranzactiei BMF care cere confirmarea primitorului (M4 3.1, decizia 3).</summary>
public static class TransferDefaults
{
    public const string RequireReceiverConfirmation = "requireReceiverConfirmation";

    public static bool RequiresReceipt(string? defaultsJson)
    {
        if (string.IsNullOrWhiteSpace(defaultsJson))
        {
            return false;
        }

        using var document = JsonDocument.Parse(defaultsJson);
        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty(RequireReceiverConfirmation, out var value) && value.ValueKind == JsonValueKind.True;
    }
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetTransfers(byte? Status = null, DateOnly? DateFrom = null, DateOnly? DateTo = null, bool Unconfirmed = false)
    : IQuery<IReadOnlyList<AssetTransferListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetTransfer(long Id) : IQuery<AssetTransferDto>;

/// <summary>Selectia in masa (M4 3.1): fisele unui responsabil, ale unei locatii sau o fisa anume, cu locul lor la data bonului.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferCreate)]
public sealed record GetTransferCandidates(DateOnly Date, int? EmployeeId = null, int? LocationId = null, long? AssetId = null)
    : IQuery<IReadOnlyList<TransferCandidateDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferCreate)]
[Audited("FixedAssets.AssetTransfer.Create")]
public sealed record CreateAssetTransfer(int TransactionTypeId, DateOnly DocumentDate, int? ReasonId, int? FromEmployeeId, int? ToEmployeeId, string? Notes,
    IReadOnlyList<AssetTransferLineInput> Lines) : ICommand<SavedAssetTransfer>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferCreate)]
[Audited("FixedAssets.AssetTransfer.Save")]
public sealed record SaveAssetTransfer(long Id, DateOnly DocumentDate, int? ReasonId, int? FromEmployeeId, int? ToEmployeeId, string? Notes,
    IReadOnlyList<AssetTransferLineInput> Lines, byte[] RowVersion) : ICommand<SavedAssetTransfer>;

/// <summary>Valideaza bonul: locul nou de la data bonului, primirea ceruta de tranzactie, MijlocFixMutat.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferValidate)]
[Audited("FixedAssets.AssetTransfer.Validate")]
public sealed record ValidateAssetTransfer(long Id, byte[] RowVersion) : ICommand<SavedAssetTransfer>;

/// <summary>Confirma primirea fiselor scanate (sau a tuturor, fara lista); responsabilul de loc fara dreptul de validare doar ca primitor.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferConfirmReceipt)]
[Audited("FixedAssets.AssetTransfer.ConfirmReceipt")]
public sealed record ConfirmAssetTransferReceipt(long Id, IReadOnlyList<long>? AssetIds, byte[] RowVersion) : ICommand<ReceiptConfirmed>;

/// <summary>Storneaza bonul validat, numai daca e ultima operatie pe fise (65490).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferValidate)]
[Audited("FixedAssets.AssetTransfer.Reverse")]
public sealed record ReverseAssetTransfer(long Id, DateOnly? ReversalDate, string Reason, byte[] RowVersion) : ICommand<SavedAssetTransfer>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.TransferCreate)]
[Audited("FixedAssets.AssetTransfer.Cancel")]
public sealed record CancelAssetTransfer(long Id, byte[] RowVersion) : ICommand<SavedAssetTransfer>;

internal static class TransferRules
{
    public static void Header<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<AssetTransferLineInput>>> lines)
    {
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o fișă.");
        validator.RuleFor(lines).Must(l => l is null || l.Count() <= 1000).WithName("lines").WithMessage("Un bon de mișcare are cel mult 1000 de fișe.");
        validator.RuleFor(lines).Must(l => l is null || l.Select(x => x.AssetId).Distinct().Count() == l.Count()).WithName("lines")
            .WithMessage("O fișă apare de două ori în bon.");
        validator.RuleForEach(lines).ChildRules(l => l.RuleFor(x => x.AssetId).GreaterThan(0).WithMessage("Alegeți fișa.")).OverridePropertyName("lines");
    }
}

internal sealed class CreateAssetTransferValidator : AbstractValidator<CreateAssetTransfer>
{
    public CreateAssetTransferValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        TransferRules.Header(this, x => x.Notes, x => x.Lines);
    }
}

internal sealed class SaveAssetTransferValidator : AbstractValidator<SaveAssetTransfer>
{
    public SaveAssetTransferValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        TransferRules.Header(this, x => x.Notes, x => x.Lines);
    }
}

internal sealed class ReverseAssetTransferValidator : AbstractValidator<ReverseAssetTransfer>
{
    public ReverseAssetTransferValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul stornării este obligatoriu (cel mult 500 de caractere).");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class TransferErrors
{
    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Bonul de mișcare nu există în firma curentă.");

    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Perioada deschisa pentru documentele operatiilor M4 (Finante C3), comuna documentelor M4.</summary>
public sealed class OperationPeriodGuard(IAccountingPeriodGuard periods, ICurrentContext context)
{
    public async Task EnsureOpenAsync(DateOnly date, CancellationToken ct)
    {
        if (!await periods.CanWriteAsync(context.CompanyId, date, PeriodWriteKind.SourceDocument, ct).ConfigureAwait(false))
        {
            throw ErpException.Conflict(CoreErrorCodes.PeriodClosed, $"Luna lui {date:dd.MM.yyyy} este închisă; documentul nu se mai poate înregistra în ea.");
        }
    }

    public Task<bool> IsOpenAsync(DateOnly date, CancellationToken ct) =>
        periods.CanWriteAsync(context.CompanyId, date, PeriodWriteKind.SourceDocument, ct);
}

/// <summary>IAssetPlacementQuery (M4 6) pe firma curenta; fara licenta Mijloacelor fixe nu intoarce nimic.</summary>
public sealed class AssetPlacementQuery(IAssetTransferStore store, ICurrentContext context, ILicenseInfo license) : IAssetPlacementQuery
{
    public async Task<AssetPlacementDto?> GetAtAsync(long assetId, DateOnly date, CancellationToken ct) =>
        license.IsModuleActive(FixedAssetsModule.Code)
            ? (await store.PlacementsAsync(context.CompanyId, date, assetId, null, null, ct).ConfigureAwait(false)).FirstOrDefault()
            : null;

    public async Task<IReadOnlyList<AssetPlacementDto>> GetByEmployeeAsync(int employeeId, DateOnly date, CancellationToken ct) =>
        license.IsModuleActive(FixedAssetsModule.Code)
            ? await store.PlacementsAsync(context.CompanyId, date, null, employeeId, null, ct).ConfigureAwait(false)
            : [];
}

internal sealed class AssetTransferQueryHandlers(IAssetTransferStore store, ICurrentContext context)
    : IQueryHandler<GetAssetTransfers, IReadOnlyList<AssetTransferListItemDto>>, IQueryHandler<GetAssetTransfer, AssetTransferDto>,
    IQueryHandler<GetTransferCandidates, IReadOnlyList<TransferCandidateDto>>
{
    public Task<IReadOnlyList<AssetTransferListItemDto>> Handle(GetAssetTransfers request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.DateFrom, request.DateTo, request.Unconfirmed, cancellationToken);

    public async Task<AssetTransferDto> Handle(GetAssetTransfer request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw TransferErrors.NotFound();

    public async Task<IReadOnlyList<TransferCandidateDto>> Handle(GetTransferCandidates request, CancellationToken cancellationToken)
    {
        if (request.EmployeeId is null && request.LocationId is null && request.AssetId is null)
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, "Alegeți responsabilul, locația sau fișa.");
        }

        var placements = await store.PlacementsAsync(context.CompanyId, request.Date, request.AssetId, request.EmployeeId, request.LocationId, cancellationToken)
            .ConfigureAwait(false);
        return [.. placements.Select(p => new TransferCandidateDto(p.AssetId, p.InventoryNumber, p.Name, p.LocationId, p.ResponsibleEmployeeId, p.CostCenterId,
            p.DepartmentId, p.ValidFrom, p.CustodyId))];
    }
}

internal sealed class AssetTransferCommandHandlers(IAssetTransferStore store, ITransactionTypeService transactions, INumberSeriesService numbers,
    OperationPeriodGuard periods, IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<CreateAssetTransfer, SavedAssetTransfer>, ICommandHandler<SaveAssetTransfer, SavedAssetTransfer>,
    ICommandHandler<ValidateAssetTransfer, SavedAssetTransfer>, ICommandHandler<ConfirmAssetTransferReceipt, ReceiptConfirmed>,
    ICommandHandler<ReverseAssetTransfer, SavedAssetTransfer>, ICommandHandler<CancelAssetTransfer, SavedAssetTransfer>
{
    public static DocumentRef Ref(long id) => new(FixedAssetDocumentTypes.Module, FixedAssetDocumentTypes.AssetTransfer, id);

    public async Task<SavedAssetTransfer> Handle(CreateAssetTransfer request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetTransfer)
        {
            throw new ErpException(ErpErrorKind.Validation, OperationErrorCodes.Invalid, $"Tranzacția {tx.Code} nu creează un bon de mișcare.");
        }

        var saved = await store.SaveAsync(new AssetTransferRecord(null, context.CompanyId, tx.Id, request.DocumentDate, request.ReasonId,
            request.FromEmployeeId, request.ToEmployeeId, TransferErrors.Text(request.Notes), request.Lines, null), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetTransfer", saved.Id, new { tx.Code, request.DocumentDate, Assets = request.Lines.Count });
        return saved;
    }

    public async Task<SavedAssetTransfer> Handle(SaveAssetTransfer request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw TransferErrors.NotFound();
        var saved = await store.SaveAsync(new AssetTransferRecord(document.Id, context.CompanyId, document.TransactionTypeId, request.DocumentDate,
            request.ReasonId, request.FromEmployeeId, request.ToEmployeeId, TransferErrors.Text(request.Notes), request.Lines, request.RowVersion),
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetTransfer", saved.Id, new { request.DocumentDate, Assets = request.Lines.Count });
        return saved;
    }

    public async Task<SavedAssetTransfer> Handle(ValidateAssetTransfer request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw TransferErrors.NotFound();
        await periods.EnsureOpenAsync(document.DocumentDate, cancellationToken).ConfigureAwait(false);
        var tx = await transactions.GetAsync(document.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetTransfer, document.DocumentDate, cancellationToken)
            .ConfigureAwait(false);
        var posted = await store.ValidateAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, number.Formatted,
            TransferDefaults.RequiresReceipt(tx.DefaultsJson), cancellationToken).ConfigureAwait(false);
        var accounting = TransferAccounting.Build(document.Id, number.Formatted, document.DocumentDate, reversal: false,
            await store.AccountingAsync(context.CompanyId, document.Id, cancellationToken).ConfigureAwait(false));
        await outbox.EnqueueAsync(new MijlocFixMutat(document.Id, number.Formatted, document.DocumentDate, false, posted.Assets)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId, Accounting = accounting,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetTransfer", document.Id, new { Validated = true, document.DocumentDate, Assets = posted.Assets.Count });
        return new SavedAssetTransfer(document.Id, posted.RowVersion);
    }

    public async Task<ReceiptConfirmed> Handle(ConfirmAssetTransferReceipt request, CancellationToken cancellationToken)
    {
        // Responsabilul de loc (fara dreptul de validare) confirma doar ce primeste el (M4 8).
        var onlyAsReceiver = !context.HasPermission(FixedAssetsPermissions.TransferValidate);
        var confirmed = await store.ConfirmReceiptAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, request.AssetIds ?? [],
            onlyAsReceiver, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetTransfer", request.Id, new { Received = request.AssetIds?.Count ?? 0, confirmed.PendingCount });
        return confirmed;
    }

    public async Task<SavedAssetTransfer> Handle(ReverseAssetTransfer request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw TransferErrors.NotFound();
        var date = request.ReversalDate ?? BusinessDay.Today(time);
        await periods.EnsureOpenAsync(date, cancellationToken).ConfigureAwait(false);
        var reason = request.Reason.Trim();
        var posted = await store.ReverseAsync(context.CompanyId, context.UserId, document.Id, request.RowVersion, date, reason, cancellationToken)
            .ConfigureAwait(false);
        // Nota stornarii: aceleasi linii ale bonului (locul fixat la validare), cu semn opus, la data stornarii.
        var accounting = TransferAccounting.Build(document.Id, document.Number ?? string.Empty, date, reversal: true,
            await store.AccountingAsync(context.CompanyId, document.Id, cancellationToken).ConfigureAwait(false));
        await outbox.EnqueueAsync(new MijlocFixMutat(document.Id, document.Number ?? string.Empty, document.DocumentDate, true, posted.Assets)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId, Accounting = accounting,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetTransfer", document.Id, new { Reversed = true, ReversalDate = date, Reason = reason });
        return new SavedAssetTransfer(document.Id, posted.RowVersion);
    }

    public async Task<SavedAssetTransfer> Handle(CancelAssetTransfer request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetTransfer", request.Id, new { Cancelled = true });
        return saved;
    }
}
