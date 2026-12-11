using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Counts;

// Scanarea inventarului (02.15 M7 3.2, decizia 3; pasul M7.2): pagina de telefon a comisiei vede locatiile ei (comisia pe locatie sau centrala),
// descarca lista locatiei (si pentru lucrul offline) si trimite scanarile in loturi, fiecare cu ScanId-ul generat pe telefon: o scanare primita deja
// nu se mai aplica (M7-A2). Codul citit de camera (ZXing) sau de terminalul-tastatura se potriveste cu eticheta liniei: gasit, gasit in alt loc,
// extra; bunul fara eticheta se adauga cu descriere. Pozitiile OB pe cantitate primesc cantitatea numarata. Poza se ataseaza scanarii.

public static class AssetCountScanResults
{
    public const byte Found = 1;
    public const byte OtherLocation = 2;
    public const byte Extra = 3;
    public const byte Unlabeled = 4;
}

public sealed record AssetCountScopeDto(long AssetCountId, string Number, DateOnly CountDate, int LocationId, string LocationCode, string LocationName,
    short CommitteeNo, string CommitteeName, int Expected, int Found);

public sealed record AssetCountScanHeaderDto(long AssetCountId, string Number, DateOnly CountDate, int LocationId, string LocationCode, string LocationName,
    short CommitteeNo, string CommitteeName);

public sealed record AssetCountScanLineDto(long Id, byte LineKind, string LabelCode, string Name, int? ExpectedLocationId, string? ExpectedLocationName,
    decimal ExpectedQuantity, byte CheckMode, bool IsConserved, decimal? FoundQuantity, int? FoundLocationId, byte? Condition, DateTime? ScannedAt);

public sealed record AssetCountExtraScanDto(Guid ScanId, byte ResultKind, string? Code, string? Description, decimal? Quantity, byte? Condition,
    DateTime ScannedAt, int? PhotoAttachmentId);

public sealed record AssetCountScanListDto(AssetCountScanHeaderDto Header, IReadOnlyList<AssetCountScanLineDto> Lines, IReadOnlyList<AssetCountExtraScanDto> Extras);

public sealed record AssetCountScanInput(Guid ScanId, int LocationId, string? Code, decimal? Quantity, byte? Condition, string? Description, DateTime ScannedAt);

public sealed record AssetCountScanResultDto(Guid ScanId, byte ResultKind, long? LineId, string? Code, string? LabelCode, string? Name, byte? LineKind,
    int? ExpectedLocationId, string? ExpectedLocationName, decimal? ExpectedQuantity, decimal? FoundQuantity, byte? Condition, bool Duplicate,
    short? AlreadyFoundCommitteeNo);

public interface IAssetCountScanStore
{
    Task<IReadOnlyList<AssetCountScopeDto>> ScopeAsync(int companyId, int userId, CancellationToken ct);

    Task<AssetCountScanListDto> ListAsync(int companyId, long id, int userId, int locationId, CancellationToken ct);

    Task<IReadOnlyList<AssetCountScanResultDto>> ScanAsync(int companyId, long id, int userId, IReadOnlyList<AssetCountScanInput> scans, CancellationToken ct);

    Task SetPhotoAsync(int companyId, long id, int userId, Guid scanId, int attachmentId, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
public sealed record GetAssetCountScanScope : IQuery<IReadOnlyList<AssetCountScopeDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
public sealed record GetAssetCountScanList(long Id, int LocationId) : IQuery<AssetCountScanListDto>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
[Audited("FixedAssets.AssetCount.Scan")]
public sealed record RecordAssetCountScans(long Id, IReadOnlyList<AssetCountScanInput> Scans) : ICommand<IReadOnlyList<AssetCountScanResultDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountScan)]
[Audited("FixedAssets.AssetCount.ScanPhoto")]
public sealed record AttachAssetCountScanPhoto(long Id, Guid ScanId, string FileName, byte[] Content) : ICommand<int>;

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
            s.RuleFor(x => x.Code).MaximumLength(40).WithName("code").WithMessage("Codul are cel mult 40 de caractere.");
            s.RuleFor(x => x.Description).MaximumLength(400).WithName("description").WithMessage("Descrierea are cel mult 400 de caractere.");
            s.RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Code) || !string.IsNullOrWhiteSpace(x.Description)).OverridePropertyName("description")
                .WithMessage("Bunul fără etichetă are nevoie de o descriere.");
            s.RuleFor(x => x.Quantity).GreaterThanOrEqualTo(0).When(x => x.Quantity is not null).WithName("quantity")
                .WithMessage("Cantitatea numărată nu poate fi negativă.");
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
    ICommandHandler<RecordAssetCountScans, IReadOnlyList<AssetCountScanResultDto>>, ICommandHandler<AttachAssetCountScanPhoto, int>
{
    public Task<IReadOnlyList<AssetCountScopeDto>> Handle(GetAssetCountScanScope request, CancellationToken cancellationToken) =>
        store.ScopeAsync(context.CompanyId, context.UserId, cancellationToken);

    public Task<AssetCountScanListDto> Handle(GetAssetCountScanList request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Id, context.UserId, request.LocationId, cancellationToken);

    public async Task<IReadOnlyList<AssetCountScanResultDto>> Handle(RecordAssetCountScans request, CancellationToken cancellationToken)
    {
        var scans = request.Scans.OrderBy(s => s.ScannedAt).ToList();
        var results = await store.ScanAsync(context.CompanyId, request.Id, context.UserId, scans, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new
        {
            Scans = results.Count,
            New = results.Count(r => !r.Duplicate),
            Found = results.Count(r => !r.Duplicate && r.ResultKind == AssetCountScanResults.Found),
            OtherLocation = results.Count(r => !r.Duplicate && r.ResultKind == AssetCountScanResults.OtherLocation),
            Extra = results.Count(r => !r.Duplicate && r.ResultKind >= AssetCountScanResults.Extra),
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
