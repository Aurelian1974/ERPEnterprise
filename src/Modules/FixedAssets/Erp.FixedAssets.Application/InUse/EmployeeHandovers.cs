using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Predarea la plecarea angajatului (02.15 M6 3.5, 4.3; decizia 7; pasul M6.6; ecranul m6-04; M6-A4): deschiderea manuala (02.11 nu exista inca),
// pozitiile persoanei (mijloacele fixe in raspunderea ei si obiectele de inventar in folosinta ei), rezolvarea fiecareia cu documentul care o face
// (BMF, IMF-LIP, IMF-CAS; OBT, OBR, OBC-LIP, OBC-MAN), creat din ecran prin rutele documentelor si legat aici; inchiderea cu toate documentele validate
// (65760), suma de retinut si PredareLaPlecareInchisa. Pasul M7.7b: bunurile tertilor in grija persoanei (predate succesorului, restituite
// proprietarului din ecranul lor sau ramase pe locatie; persoana bunului se schimba la inchidere).

public static class HandoverResolutions
{
    public const byte Successor = 1;
    public const byte Returned = 2;
    public const byte StaysOnLocation = 3;
    public const byte Shortage = 4;
    public const byte WriteOff = 5;
}

/// <summary>
/// Pozitia predarii: mijlocul fix (MF), obiectul de inventar (OB) sau bunul tertilor (BT, pasul M7.7b; fara document: DocumentStatus 3 cand bunul e
/// in starea ceruta de rezolvare, restituit sau inca activ).
/// </summary>
public sealed record EmployeeHandoverItemData(long Id, string Kind, long? AssetId, long? InUseRecordId, string? Code, string Name, string? LocationName,
    decimal Quantity, decimal Value, byte? Resolution, string? ResolutionDocumentType, long? ResolutionDocumentId, string? DocumentNumber,
    string? DocumentTransactionCode, byte? DocumentStatus, long? ThirdPartyAssetId = null);

public sealed record EmployeeHandoverData(long Id, string Number, int EmployeeId, string EmployeeName, DateOnly OpenedOn, DateOnly LeaveDate,
    int? SuccessorEmployeeId, string? SuccessorName, byte Status, decimal? ChargeTotal, string? Notes, IReadOnlyList<EmployeeHandoverItemData> Items,
    byte[] RowVersion, byte? WithholdingBasis = null, decimal? WithholdingAmount = null);

/// <summary>Temeiul retinerii din salariu la predarea cu sume imputate (plan 5.3, punctul 1, D1).</summary>
public static class HandoverWithholdingBases
{
    /// <summary>Acordul scris al angajatului, atasat; suma plafonata la 5 salarii minime brute (Codul muncii art. 254 alin. (4)).</summary>
    public const byte Agreement = 1;

    /// <summary>Titlul executoriu (hotararea), atasat; toata suma (art. 169 alin. (2)).</summary>
    public const byte EnforceableTitle = 2;

    /// <summary>Fara retinere din salariu: suma se recupereaza pe alta cale.</summary>
    public const byte None = 3;
}

public sealed record EmployeeHandoverListItemDto(long Id, string Number, int EmployeeId, string EmployeeName, DateOnly OpenedOn, DateOnly LeaveDate,
    byte Status, string? ChargeTotal, int Items, int Resolved);

public sealed record SavedEmployeeHandover(long Id, byte[] RowVersion);

public sealed record ClosedEmployeeHandover(long Id, byte[] RowVersion, decimal ChargeTotal, decimal? WithholdingAmount = null);

/// <summary>Added: pozitiile adaugate (bunurile primite dupa deschidere).</summary>
public sealed record RefreshedEmployeeHandover(long Id, byte[] RowVersion, int Added);

/// <summary>Portul predarii (fa.usp_EmployeeHandover_*).</summary>
public interface IEmployeeHandoverStore
{
    Task<IReadOnlyList<EmployeeHandoverListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct);

    Task<EmployeeHandoverData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedEmployeeHandover> OpenAsync(int companyId, int userId, int employeeId, string number, DateOnly openedOn, DateOnly leaveDate,
        int? successorEmployeeId, string? notes, CancellationToken ct);

    Task<byte[]> ResolveAsync(int companyId, int userId, long id, long itemId, byte? resolution, string? documentType, long? documentId, byte[] rowVersion,
        CancellationToken ct);

    Task<ClosedEmployeeHandover> CloseAsync(int companyId, int userId, long id, byte[] rowVersion, byte? withholdingBasis, CancellationToken ct);

    Task<RefreshedEmployeeHandover> RefreshAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<byte[]> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
public sealed record GetEmployeeHandovers(byte? Status = null) : IQuery<IReadOnlyList<EmployeeHandoverListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
public sealed record GetEmployeeHandover(long Id) : IQuery<EmployeeHandoverDto>;

/// <summary>Deschiderea manuala a predarii pentru persoana care pleaca (data plecarii), cu succesorul propus.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
[Audited("FixedAssets.EmployeeHandover.Open")]
public sealed record OpenEmployeeHandover(int EmployeeId, DateOnly LeaveDate, int? SuccessorEmployeeId, string? Notes) : ICommand<SavedEmployeeHandover>;

/// <summary>Rezolvarea pozitiei: felul si documentul (DocumentType + DocumentId) care o face; Resolution null o sterge.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
[Audited("FixedAssets.EmployeeHandover.Resolve")]
public sealed record ResolveEmployeeHandoverItem(long Id, long ItemId, byte? Resolution, string? DocumentType, long? DocumentId, byte[] RowVersion)
    : ICommand<SavedEmployeeHandover>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
[Audited("FixedAssets.EmployeeHandover.Close")]
public sealed record CloseEmployeeHandover(long Id, byte[] RowVersion, byte? WithholdingBasis = null) : ICommand<ClosedEmployeeHandover>;

internal sealed class CloseEmployeeHandoverValidator : AbstractValidator<CloseEmployeeHandover>
{
    public CloseEmployeeHandoverValidator()
    {
        RuleFor(x => x.WithholdingBasis).Must(b => b is null or (>= 1 and <= 3)).WithName("withholdingBasis")
            .WithMessage("Temeiul reținerii este acordul scris, titlul executoriu sau fără reținere.");
    }
}

/// <summary>Adauga bunurile primite de persoana dupa deschidere (o dare ulterioara), fara anularea si redeschiderea predarii (pasul 5.1).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
[Audited("FixedAssets.EmployeeHandover.Refresh")]
public sealed record RefreshEmployeeHandover(long Id, byte[] RowVersion) : ICommand<RefreshedEmployeeHandover>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
[Audited("FixedAssets.EmployeeHandover.Cancel")]
public sealed record CancelEmployeeHandover(long Id, byte[] RowVersion) : ICommand<SavedEmployeeHandover>;

/// <summary>Fisa de predare tiparita (PDF): pozitiile, rezolvarea, documentele, suma de retinut si semnaturile.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
public sealed record PrintEmployeeHandover(long Id) : IQuery<ExportedFile>;

public sealed class OpenEmployeeHandoverValidator : AbstractValidator<OpenEmployeeHandover>
{
    public OpenEmployeeHandoverValidator()
    {
        RuleFor(x => x.EmployeeId).GreaterThan(0).WithMessage("Alegeți persoana care pleacă.");
        RuleFor(x => x.SuccessorEmployeeId).Must((x, s) => s is null || (s > 0 && s != x.EmployeeId)).WithMessage("Succesorul este altă persoană.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class ResolveEmployeeHandoverItemValidator : AbstractValidator<ResolveEmployeeHandoverItem>
{
    private static readonly string[] Documents =
    [
        FixedAssetDocumentTypes.AssetTransfer, FixedAssetDocumentTypes.AssetDisposal, FixedAssetDocumentTypes.InUseTransfer,
        FixedAssetDocumentTypes.InUseReturn, FixedAssetDocumentTypes.InUseWriteOff,
    ];

    public ResolveEmployeeHandoverItemValidator()
    {
        RuleFor(x => x.Resolution).InclusiveBetween((byte)1, (byte)5).When(x => x.Resolution is not null).WithMessage("Rezolvarea nu este cunoscută.");
        RuleFor(x => x.DocumentType).Must(d => d is null || Documents.Contains(d, StringComparer.Ordinal)).WithMessage("Documentul nu este cunoscut.");
        RuleFor(x => x).Must(x => (x.DocumentType is null) == (x.DocumentId is null) && (x.DocumentId is null || x.Resolution is not null))
            .WithName("documentId").WithMessage("Documentul cere felul rezolvării.");
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

/// <summary>Formularul tiparit al predarii (QuestPDF, in Infrastructure).</summary>
public interface IEmployeeHandoverPrinter
{
    byte[] Print(EmployeeHandoverData handover, CompanySnapshotDto company);
}

internal sealed class EmployeeHandoverHandlers(IEmployeeHandoverStore store, INumberSeriesService numbers, IOutbox outbox, IEmployeeHandoverPrinter printer,
    ICompanyDirectory companies, IAttachmentStore attachments, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : IQueryHandler<GetEmployeeHandovers, IReadOnlyList<EmployeeHandoverListItemDto>>, IQueryHandler<GetEmployeeHandover, EmployeeHandoverDto>,
    ICommandHandler<OpenEmployeeHandover, SavedEmployeeHandover>, ICommandHandler<ResolveEmployeeHandoverItem, SavedEmployeeHandover>,
    ICommandHandler<CloseEmployeeHandover, ClosedEmployeeHandover>, ICommandHandler<CancelEmployeeHandover, SavedEmployeeHandover>,
    ICommandHandler<RefreshEmployeeHandover, RefreshedEmployeeHandover>,
    IQueryHandler<PrintEmployeeHandover, ExportedFile>
{
    public Task<IReadOnlyList<EmployeeHandoverListItemDto>> Handle(GetEmployeeHandovers request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, cancellationToken);

    public async Task<EmployeeHandoverDto> Handle(GetEmployeeHandover request, CancellationToken cancellationToken) =>
        (await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false)).ToDto();

    public async Task<SavedEmployeeHandover> Handle(OpenEmployeeHandover request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var number = await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.EmployeeHandover, today, cancellationToken).ConfigureAwait(false);
        var saved = await store.OpenAsync(context.CompanyId, context.UserId, request.EmployeeId, number.Formatted, today, request.LeaveDate,
            request.SuccessorEmployeeId, request.Notes, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.EmployeeHandover", saved.Id, new { request.EmployeeId, request.LeaveDate, Number = number.Formatted });
        return saved;
    }

    public async Task<SavedEmployeeHandover> Handle(ResolveEmployeeHandoverItem request, CancellationToken cancellationToken)
    {
        var version = await store.ResolveAsync(context.CompanyId, context.UserId, request.Id, request.ItemId, request.Resolution, request.DocumentType,
            request.DocumentId, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.EmployeeHandover", request.Id, new { request.ItemId, request.Resolution, request.DocumentType, request.DocumentId });
        return new SavedEmployeeHandover(request.Id, version);
    }

    public async Task<ClosedEmployeeHandover> Handle(CloseEmployeeHandover request, CancellationToken cancellationToken)
    {
        // Acordul scris sau titlul executoriu se ataseaza pe predare inainte de inchidere (plan 5.3, punctul 1, D1).
        if (request.WithholdingBasis is HandoverWithholdingBases.Agreement or HandoverWithholdingBases.EnforceableTitle
            && (await attachments.ListAsync(FixedAssetDocumentTypes.EmployeeHandover, request.Id, cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            throw ErpException.Conflict("FA_HANDOVER_AGREEMENT_MISSING",
                "Atașați pe predare acordul scris al angajatului sau titlul executoriu înainte de închidere.");
        }

        var closed = await store.CloseAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, request.WithholdingBasis, cancellationToken)
            .ConfigureAwait(false);
        var handover = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new PredareLaPlecareInchisa(handover.Id, handover.Number, handover.EmployeeId, handover.LeaveDate, closed.ChargeTotal,
            [.. handover.Items.Select(i => new PredareLaPlecarePozitie(i.Kind, i.AssetId, i.InUseRecordId, i.Name, i.Quantity, i.Value, i.Resolution ?? 0,
                i.ResolutionDocumentType ?? string.Empty, i.ResolutionDocumentId ?? 0))], closed.WithholdingAmount, closed.WithholdingAmount is null ? null : request.WithholdingBasis),
            cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.EmployeeHandover", request.Id, new { closed.ChargeTotal, request.WithholdingBasis, closed.WithholdingAmount });
        return closed;
    }

    public async Task<RefreshedEmployeeHandover> Handle(RefreshEmployeeHandover request, CancellationToken cancellationToken)
    {
        var refreshed = await store.RefreshAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.EmployeeHandover", request.Id, new { refreshed.Added });
        return refreshed;
    }

    public async Task<SavedEmployeeHandover> Handle(CancelEmployeeHandover request, CancellationToken cancellationToken)
    {
        var version = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        return new SavedEmployeeHandover(request.Id, version);
    }

    public async Task<ExportedFile> Handle(PrintEmployeeHandover request, CancellationToken cancellationToken)
    {
        var handover = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var company = await companies.GetAtAsync(context.CompanyId, handover.OpenedOn, cancellationToken).ConfigureAwait(false);
        var name = string.Concat(handover.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"predare-la-plecare-{name}.pdf", "application/pdf", printer.Print(handover, company));
    }

    private async Task<EmployeeHandoverData> LoadAsync(long id, CancellationToken ct) =>
        await store.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false)
        ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Predarea la plecare nu există în firma curentă.");
}
