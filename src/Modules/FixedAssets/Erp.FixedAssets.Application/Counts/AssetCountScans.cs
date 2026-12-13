using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Counts;

// Scanarea inventarului (02.15 M7 3.2, decizia 3; pasul M7.2): pagina de telefon a comisiei vede locatiile ei (comisia pe locatie sau centrala),
// descarca lista locatiei (si pentru lucrul offline) si trimite scanarile in loturi, fiecare cu ScanId-ul generat pe telefon: o scanare primita deja
// nu se mai aplica (M7-A2). Codul citit de camera (ZXing) sau de terminalul-tastatura se potriveste cu eticheta liniei: gasit, gasit in alt loc,
// extra; bunul fara eticheta se adauga cu descriere. Pozitiile OB pe cantitate primesc cantitatea numarata. Poza se ataseaza scanarii. Pasul M7.7a:
// eticheta deteriorata (bunul cautat dupa cod, denumire sau serie si marcat „gasit, eticheta de reinnoit”) si „Incheie locatia”.

public static class AssetCountScanResults
{
    public const byte Found = 1;
    public const byte OtherLocation = 2;
    public const byte Extra = 3;
    public const byte Unlabeled = 4;

    /// <summary>Eticheta unei componente a unui bun de pe lista (sesiunea 5, T4): nu e bun extra si nu marcheaza principalul gasit.</summary>
    public const byte Component = 5;
}

public sealed record AssetCountScopeDto(long AssetCountId, string Number, DateOnly CountDate, int LocationId, string LocationCode, string LocationName,
    short CommitteeNo, string CommitteeName, int Expected, int Found, DateTime? FinishedAt = null);

public sealed record AssetCountScanHeaderDto(long AssetCountId, string Number, DateOnly CountDate, int LocationId, string LocationCode, string LocationName,
    short CommitteeNo, string CommitteeName);

public sealed record AssetCountScanLineDto(long Id, byte LineKind, string LabelCode, string Name, int? ExpectedLocationId, string? ExpectedLocationName,
    decimal ExpectedQuantity, byte CheckMode, bool IsConserved, decimal? FoundQuantity, int? FoundLocationId, byte? Condition, DateTime? ScannedAt,
    string? SerialNumber = null, bool LabelRenewal = false);

public sealed record AssetCountExtraScanDto(Guid ScanId, byte ResultKind, string? Code, string? Description, decimal? Quantity, byte? Condition,
    DateTime ScannedAt, int? PhotoAttachmentId);

public sealed record AssetCountScanListDto(AssetCountScanHeaderDto Header, IReadOnlyList<AssetCountScanLineDto> Lines, IReadOnlyList<AssetCountExtraScanDto> Extras);

/// <summary>O scanare; <c>LabelRenewal</c> = bunul gasit are eticheta deteriorata (M7 4.3): linia intra in coada etichetelor de reinnoit.</summary>
public sealed record AssetCountScanInput(Guid ScanId, int LocationId, string? Code, decimal? Quantity, byte? Condition, string? Description, DateTime ScannedAt,
    bool LabelRenewal = false);

/// <summary>Locatia incheiata de comisie (pasul M7.7a): liniile asteptate, gasite si ramase lipsa la incheiere.</summary>
/// <summary>
/// Un bun din coada etichetelor de reinnoit (M7 4.3; pasul M7.7a): marcat la inventar si netiparit dupa scanare. Mijlocul fix are AssetId; obiectul de
/// inventar (plan 5.1, E9b) are InUseRecordId, iar InventoryNumber e codul pozitiei din lista.
/// </summary>
public sealed record AssetLabelRenewalDto(long AssetCountId, string CountNumber, long LineId, long? AssetId, string InventoryNumber, string Name,
    string? LocationName, DateTime ScannedAt)
{
    public long? InUseRecordId { get; init; }
}

public sealed record AssetCountLocationFinishDto(long AssetCountId, int LocationId, int Expected, int Found, int Missing, DateTime FinishedAt);

public sealed record AssetCountScanResultDto(Guid ScanId, byte ResultKind, long? LineId, string? Code, string? LabelCode, string? Name, byte? LineKind,
    int? ExpectedLocationId, string? ExpectedLocationName, decimal? ExpectedQuantity, decimal? FoundQuantity, byte? Condition, bool Duplicate,
    short? AlreadyFoundCommitteeNo);

public interface IAssetCountScanStore
{
    Task<IReadOnlyList<AssetCountScopeDto>> ScopeAsync(int companyId, int userId, CancellationToken ct);

    Task<AssetCountScanListDto> ListAsync(int companyId, long id, int userId, int locationId, CancellationToken ct);

    Task<IReadOnlyList<AssetCountScanResultDto>> ScanAsync(int companyId, long id, int userId, IReadOnlyList<AssetCountScanInput> scans, CancellationToken ct);

    Task SetPhotoAsync(int companyId, long id, int userId, Guid scanId, int attachmentId, CancellationToken ct);

    Task<IReadOnlyList<AssetLabelRenewalDto>> LabelRenewalsAsync(int companyId, long? id, CancellationToken ct);

    Task<IReadOnlyList<AssetCountScanSearchDto>> SearchAsync(int companyId, long id, int userId, string text, CancellationToken ct);

    Task<AssetCountLocationFinishDto> FinishLocationAsync(int companyId, long id, int userId, int locationId, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
public sealed record GetAssetCountScanScope : IQuery<IReadOnlyList<AssetCountScopeDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
public sealed record GetAssetCountScanList(long Id, int LocationId) : IQuery<AssetCountScanListDto>;

/// <summary>O linie gasita de cautarea in tot inventarul (eticheta deteriorata, plan 5.1 E9): felul, eticheta, denumirea, seria, locatia asteptata.</summary>
public sealed record AssetCountScanSearchDto(long LineId, byte LineKind, string LabelCode, string Name, string? SerialNumber, int? ExpectedLocationId,
    string? ExpectedLocationName, bool Scanned);

/// <summary>Cautarea bunului cu eticheta deteriorata in tot inventarul, nu numai in locatia deschisa (prefixul etichetei, denumirii sau seriei).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
public sealed record SearchAssetCountLines(long Id, string Text) : IQuery<IReadOnlyList<AssetCountScanSearchDto>>;

public sealed class SearchAssetCountLinesValidator : AbstractValidator<SearchAssetCountLines>
{
    public SearchAssetCountLinesValidator() =>
        RuleFor(x => x.Text).NotEmpty().Must(t => t.Trim().Length is >= 2 and <= 100).WithMessage("Scrieți între 2 și 100 de caractere.");
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
[Audited("FixedAssets.AssetCount.Scan")]
public sealed record RecordAssetCountScans(long Id, IReadOnlyList<AssetCountScanInput> Scans) : ICommand<IReadOnlyList<AssetCountScanResultDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
[Audited("FixedAssets.AssetCount.ScanPhoto")]
public sealed record AttachAssetCountScanPhoto(long Id, Guid ScanId, string FileName, byte[] Content) : ICommand<int>;

/// <summary>Coada etichetelor de reinnoit: mijloacele fixe marcate „eticheta de reinnoit” la un inventar neanulat, fara eticheta tiparita dupa scanare.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record GetAssetLabelRenewals(long? AssetCountId = null) : IQuery<IReadOnlyList<AssetLabelRenewalDto>>;

/// <summary>„Incheie locatia” (m7-02; pasul M7.7a): informativ, scanarile se primesc in continuare, iar o scanare noua in locatie o redeschide.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
[Audited("FixedAssets.AssetCount.FinishLocation")]
public sealed record FinishAssetCountLocation(long Id, int LocationId) : ICommand<AssetCountLocationFinishDto>;

public sealed class RecordAssetCountScansValidator : AbstractValidator<RecordAssetCountScans>
{
    /// <summary>Cel mult 500 de scanari intr-un lot (coada offline se trimite in loturi).</summary>
    public const int MaxBatch = 500;

    public RecordAssetCountScansValidator()
    {
        RuleFor(x => x.Scans).NotEmpty().WithName("scans").WithMessage("Trimiteți cel puțin o scanare.")
            .Must(s => s.Count <= MaxBatch).WithMessage($"Cel mult {MaxBatch} de scanări într-un lot.")
            .Must(s => s.Select(x => x.ScanId).Distinct().Count() == s.Count).WithMessage("Fiecare scanare are alt identificator.");
        RuleForEach(x => x.Scans).ChildRules(s =>
        {
            s.RuleFor(x => x.ScanId).NotEmpty().WithName("scanId").WithMessage("Scanarea nu are identificator.");
            s.RuleFor(x => x.LocationId).GreaterThan(0).WithName("locationId").WithMessage("Alegeți locația.");
            // Codul DataMatrix poate avea si denumirea dupa separator (plan 5.1, E10): limita e pe numarul de inventar citit.
            s.RuleFor(x => x.Code).Must(c => c is null || LabelPayload.ScannedCode(c).Length <= 40).WithName("code")
                .WithMessage("Codul are cel mult 40 de caractere.");
            s.RuleFor(x => x.Description).MaximumLength(400).WithName("description").WithMessage("Descrierea are cel mult 400 de caractere.");
            s.RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Code) || !string.IsNullOrWhiteSpace(x.Description)).OverridePropertyName("description")
                .WithMessage("Bunul fără etichetă are nevoie de o descriere.");
            s.RuleFor(x => x.Quantity).GreaterThanOrEqualTo(0).When(x => x.Quantity is not null).WithName("quantity")
                .WithMessage("Cantitatea numărată nu poate fi negativă.");
            s.RuleFor(x => x).Must(x => !x.LabelRenewal || !string.IsNullOrWhiteSpace(x.Code)).OverridePropertyName("labelRenewal")
                .WithMessage("Eticheta de reînnoit se cere pentru un bun de pe listă.");
            s.RuleFor(x => x.Condition).InclusiveBetween((byte)1, (byte)4).When(x => x.Condition is not null).WithName("condition")
                .WithMessage("Starea tehnică este bun, uzat, defect sau nefolosit.");
        });
    }
}

public sealed class AttachAssetCountScanPhotoValidator : AbstractValidator<AttachAssetCountScanPhoto>
{
    public AttachAssetCountScanPhotoValidator()
    {
        RuleFor(x => x.ScanId).NotEmpty().WithName("scanId").WithMessage("Scanarea nu are identificator.");
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithName("fileName").WithMessage("Numele fișierului are cel mult 255 de caractere.");
        RuleFor(x => x.Content).NotEmpty().WithName("content").WithMessage("Fișierul este gol.");
    }
}

internal sealed class AssetCountScanHandlers(IAssetCountScanStore store, IAttachmentStore attachments, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetAssetCountScanScope, IReadOnlyList<AssetCountScopeDto>>, IQueryHandler<GetAssetCountScanList, AssetCountScanListDto>,
    ICommandHandler<RecordAssetCountScans, IReadOnlyList<AssetCountScanResultDto>>, ICommandHandler<AttachAssetCountScanPhoto, int>,
    ICommandHandler<FinishAssetCountLocation, AssetCountLocationFinishDto>, IQueryHandler<GetAssetLabelRenewals, IReadOnlyList<AssetLabelRenewalDto>>,
    IQueryHandler<SearchAssetCountLines, IReadOnlyList<AssetCountScanSearchDto>>
{
    public Task<IReadOnlyList<AssetCountScanSearchDto>> Handle(SearchAssetCountLines request, CancellationToken cancellationToken) =>
        store.SearchAsync(context.CompanyId, request.Id, context.UserId, LabelPayload.ScannedCode(request.Text), cancellationToken);

    public Task<IReadOnlyList<AssetLabelRenewalDto>> Handle(GetAssetLabelRenewals request, CancellationToken cancellationToken) =>
        store.LabelRenewalsAsync(context.CompanyId, request.AssetCountId, cancellationToken);

    public async Task<AssetCountLocationFinishDto> Handle(FinishAssetCountLocation request, CancellationToken cancellationToken)
    {
        var result = await store.FinishLocationAsync(context.CompanyId, request.Id, context.UserId, request.LocationId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { request.LocationId, result.Expected, result.Found, result.Missing });
        return result;
    }

    public Task<IReadOnlyList<AssetCountScopeDto>> Handle(GetAssetCountScanScope request, CancellationToken cancellationToken) =>
        store.ScopeAsync(context.CompanyId, context.UserId, cancellationToken);

    public Task<AssetCountScanListDto> Handle(GetAssetCountScanList request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Id, context.UserId, request.LocationId, cancellationToken);

    public async Task<IReadOnlyList<AssetCountScanResultDto>> Handle(RecordAssetCountScans request, CancellationToken cancellationToken)
    {
        var scans = request.Scans.Select(s => s.Code is null ? s : s with { Code = LabelPayload.ScannedCode(s.Code) }).OrderBy(s => s.ScannedAt).ToList();
        var results = await store.ScanAsync(context.CompanyId, request.Id, context.UserId, scans, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new
        {
            Scans = results.Count,
            New = results.Count(r => !r.Duplicate),
            Found = results.Count(r => !r.Duplicate && r.ResultKind == AssetCountScanResults.Found),
            OtherLocation = results.Count(r => !r.Duplicate && r.ResultKind == AssetCountScanResults.OtherLocation),
            Extra = results.Count(r => !r.Duplicate && r.ResultKind is AssetCountScanResults.Extra or AssetCountScanResults.Unlabeled),
            Component = results.Count(r => !r.Duplicate && r.ResultKind == AssetCountScanResults.Component),
            LabelRenewal = scans.Count(s => s.LabelRenewal),
        });
        return results;
    }

    public async Task<int> Handle(AttachAssetCountScanPhoto request, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream(request.Content, writable: false);
        var id = await attachments.SaveAsync(FixedAssetDocumentTypes.AssetCount, request.Id, request.FileName, "application/octet-stream", content,
            cancellationToken).ConfigureAwait(false);
        await store.SetPhotoAsync(context.CompanyId, request.Id, context.UserId, request.ScanId, id, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { request.ScanId, Attachment = id, request.FileName, Size = request.Content.Length });
        return id;
    }
}
