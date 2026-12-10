using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Documentele justificative ale documentului de modificare a valorii (02.15 M4 2 regula 6, pasul M4.3): raportul de evaluare, decizia, nota de
// fundamentare, in core.Attachment (cu hash SHA-256). Se ataseaza cat timp documentul e ciorna; dupa validare documentul si atasamentele lui raman
// neschimbate. Atasamentele nu se sterg (istoric).

public sealed record ValueChangeAttachmentDto(int Id, string FileName, string ContentType, long Size, string Sha256, DateTime CreatedAt, string? CreatedByName);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ValueChangeCreate)]
[Audited("FixedAssets.AssetValueChange.Attach")]
public sealed record AttachValueChangeDocument(long Id, string FileName, byte[] Content) : ICommand<int>;

internal sealed class AttachValueChangeDocumentValidator : AbstractValidator<AttachValueChangeDocument>
{
    public AttachValueChangeDocumentValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithName("fileName").WithMessage("Numele fișierului are cel mult 255 de caractere.");
        RuleFor(x => x.Content).NotEmpty().WithName("content").WithMessage("Fișierul este gol.");
    }
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetValueChangeAttachments(long Id) : IQuery<IReadOnlyList<ValueChangeAttachmentDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record DownloadValueChangeAttachment(long Id, int AttachmentId) : IQuery<ExportedFile>;

internal sealed class ValueChangeAttachmentHandlers(IAssetValueChangeStore store, IAttachmentStore attachments, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<AttachValueChangeDocument, int>, IQueryHandler<GetValueChangeAttachments, IReadOnlyList<ValueChangeAttachmentDto>>,
    IQueryHandler<DownloadValueChangeAttachment, ExportedFile>
{
    public async Task<int> Handle(AttachValueChangeDocument request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        if (document.Status != 1)
        {
            throw ErpException.Conflict(OperationErrorCodes.Status, "Documentul validat nu se mai modifică; justificativele se atașează ciornei.");
        }

        using var content = new MemoryStream(request.Content, writable: false);
        var id = await attachments.SaveAsync(FixedAssetDocumentTypes.AssetValueChange, request.Id, request.FileName, "application/octet-stream", content,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", request.Id, new { Attachment = id, request.FileName, Size = request.Content.Length });
        return id;
    }

    public async Task<IReadOnlyList<ValueChangeAttachmentDto>> Handle(GetValueChangeAttachments request, CancellationToken cancellationToken)
    {
        _ = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        return [.. (await attachments.ListAsync(FixedAssetDocumentTypes.AssetValueChange, request.Id, cancellationToken).ConfigureAwait(false))
            .Select(a => new ValueChangeAttachmentDto(a.Id, a.FileName, a.ContentType, a.Size, a.Sha256, DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc),
                a.CreatedByName))];
    }

    public async Task<ExportedFile> Handle(DownloadValueChangeAttachment request, CancellationToken cancellationToken)
    {
        _ = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        var info = await attachments.GetInfoAsync(request.AttachmentId, cancellationToken).ConfigureAwait(false);
        if (info is null || info.EntityType != FixedAssetDocumentTypes.AssetValueChange || info.EntityId != request.Id)
        {
            throw ErpException.NotFound("CORE_ATTACHMENT_NOT_FOUND", "Atașamentul nu există.");
        }

        await using var stream = await attachments.OpenAsync(info.Id, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new ExportedFile(info.FileName, info.ContentType, buffer.ToArray());
    }
}
