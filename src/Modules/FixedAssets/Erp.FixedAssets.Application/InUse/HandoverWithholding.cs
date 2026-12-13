using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Retinerea din salariu la predarea la plecare (plan 5.3, punctul 1, D1; M6, Precizare D1): acordul scris al angajatului sau titlul executoriu se
// ataseaza pe predare (core.Attachment), iar suma de retinut cu acordul e plafonata la 5 salarii minime brute pe tara de la data plecarii (Codul muncii
// art. 254 alin. (4)). Salariul minim e versionat pe data, pe firma, ca pragul de capitalizare (pana la modulul 02.11).

public sealed record HandoverAttachmentDto(int Id, string FileName, string ContentType, long Size, string Sha256, DateTime CreatedAt, string? CreatedByName);

public sealed record MinimumGrossWageDto(int Id, DateOnly ValidFrom, string Amount, string LegalReference);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
[Audited("FixedAssets.EmployeeHandover.Attach")]
public sealed record AttachHandoverDocument(long Id, string FileName, byte[] Content) : ICommand<int>;

internal sealed class AttachHandoverDocumentValidator : AbstractValidator<AttachHandoverDocument>
{
    public AttachHandoverDocumentValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithName("fileName").WithMessage("Numele fișierului are cel mult 255 de caractere.");
        RuleFor(x => x.Content).NotEmpty().WithName("content").WithMessage("Fișierul este gol.");
    }
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
public sealed record GetHandoverAttachments(long Id) : IQuery<IReadOnlyList<HandoverAttachmentDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.HandoverManage)]
public sealed record DownloadHandoverAttachment(long Id, int AttachmentId) : IQuery<ExportedFile>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetMinimumGrossWages : IQuery<IReadOnlyList<MinimumGrossWageDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.MinimumGrossWage.Add")]
public sealed record AddMinimumGrossWage(DateOnly ValidFrom, decimal Amount, string LegalReference) : ICommand<int>;

internal sealed class AddMinimumGrossWageValidator : AbstractValidator<AddMinimumGrossWage>
{
    public AddMinimumGrossWageValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithName("amount").WithMessage("Salariul minim este pozitiv.");
        RuleFor(x => x.LegalReference).NotEmpty().MaximumLength(200).WithName("legalReference")
            .WithMessage("Actul normativ este obligatoriu (cel mult 200 de caractere).");
    }
}

/// <summary>Portul salariului minim brut (fa.usp_MinimumGrossWage_*).</summary>
public interface IMinimumGrossWageStore
{
    Task<IReadOnlyList<MinimumGrossWageDto>> ListAsync(int companyId, CancellationToken ct);

    Task<int> AddAsync(int companyId, DateOnly validFrom, decimal amount, string legalReference, int userId, CancellationToken ct);
}

internal sealed class HandoverWithholdingHandlers(IEmployeeHandoverStore handovers, IMinimumGrossWageStore wages, IAttachmentStore attachments,
    ICurrentContext context, IAuditScope audit)
    : ICommandHandler<AttachHandoverDocument, int>, IQueryHandler<GetHandoverAttachments, IReadOnlyList<HandoverAttachmentDto>>,
    IQueryHandler<DownloadHandoverAttachment, ExportedFile>, IQueryHandler<GetMinimumGrossWages, IReadOnlyList<MinimumGrossWageDto>>,
    ICommandHandler<AddMinimumGrossWage, int>
{
    public async Task<int> Handle(AttachHandoverDocument request, CancellationToken cancellationToken)
    {
        var handover = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        if (handover.Status != 1)
        {
            throw ErpException.Conflict("FA_HANDOVER_STATUS", "Predarea închisă sau anulată nu se mai modifică; acordul se atașează predării deschise.");
        }

        using var content = new MemoryStream(request.Content, writable: false);
        var id = await attachments.SaveAsync(FixedAssetDocumentTypes.EmployeeHandover, request.Id, request.FileName, "application/octet-stream", content,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.EmployeeHandover", request.Id, new { Attachment = id, request.FileName, Size = request.Content.Length });
        return id;
    }

    public async Task<IReadOnlyList<HandoverAttachmentDto>> Handle(GetHandoverAttachments request, CancellationToken cancellationToken)
    {
        _ = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        return [.. (await attachments.ListAsync(FixedAssetDocumentTypes.EmployeeHandover, request.Id, cancellationToken).ConfigureAwait(false))
            .Select(a => new HandoverAttachmentDto(a.Id, a.FileName, a.ContentType, a.Size, a.Sha256, DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc),
                a.CreatedByName))];
    }

    public async Task<ExportedFile> Handle(DownloadHandoverAttachment request, CancellationToken cancellationToken)
    {
        _ = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var info = await attachments.GetInfoAsync(request.AttachmentId, cancellationToken).ConfigureAwait(false);
        if (info is null || info.EntityType != FixedAssetDocumentTypes.EmployeeHandover || info.EntityId != request.Id)
        {
            throw ErpException.NotFound("CORE_ATTACHMENT_NOT_FOUND", "Atașamentul nu există.");
        }

        await using var stream = await attachments.OpenAsync(info.Id, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new ExportedFile(info.FileName, info.ContentType, buffer.ToArray());
    }

    public Task<IReadOnlyList<MinimumGrossWageDto>> Handle(GetMinimumGrossWages request, CancellationToken cancellationToken) =>
        wages.ListAsync(context.CompanyId, cancellationToken);

    public async Task<int> Handle(AddMinimumGrossWage request, CancellationToken cancellationToken)
    {
        var id = await wages.AddAsync(context.CompanyId, request.ValidFrom, request.Amount, request.LegalReference.Trim(), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.MinimumGrossWage", id, new { request.ValidFrom, request.Amount, request.LegalReference });
        return id;
    }

    private async Task<EmployeeHandoverData> LoadAsync(long id, CancellationToken ct) =>
        await handovers.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Predarea la plecare nu există în firma curentă.");
}
