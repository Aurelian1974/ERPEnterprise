using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Counts;

// Decizia de inventariere semnata intr-un camp propriu al inventarului (02.15 M7 3.1; pasul 5.1), langa referinta text: fisierul in core.Attachment
// (cu hash SHA-256), legat prin fa.AssetCount.DecisionAttachmentId. O decizie noua o inlocuieste; cea veche ramane in atasamente (istoric).

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountCreate)]
[Audited("FixedAssets.AssetCount.Decision")]
public sealed record AttachAssetCountDecision(long Id, string FileName, byte[] Content) : ICommand<SavedAssetCount>;

internal sealed class AttachAssetCountDecisionValidator : AbstractValidator<AttachAssetCountDecision>
{
    public AttachAssetCountDecisionValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithName("fileName").WithMessage("Numele fișierului are cel mult 255 de caractere.");
        RuleFor(x => x.Content).NotEmpty().WithName("content").WithMessage("Fișierul este gol.");
    }
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record DownloadAssetCountDecision(long Id) : IQuery<ExportedFile>;

internal sealed class AssetCountDecisionHandlers(IAssetCountStore store, IAttachmentStore attachments, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<AttachAssetCountDecision, SavedAssetCount>, IQueryHandler<DownloadAssetCountDecision, ExportedFile>
{
    public async Task<SavedAssetCount> Handle(AttachAssetCountDecision request, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream(request.Content, writable: false);
        var id = await attachments.SaveAsync(FixedAssetDocumentTypes.AssetCount, request.Id, request.FileName, "application/octet-stream", content,
            cancellationToken).ConfigureAwait(false);
        var version = await store.SetDecisionAsync(context.CompanyId, context.UserId, request.Id, id, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { Decision = id, request.FileName, Size = request.Content.Length });
        return new SavedAssetCount(request.Id, version);
    }

    public async Task<ExportedFile> Handle(DownloadAssetCountDecision request, CancellationToken cancellationToken)
    {
        var count = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        if (count?.DecisionAttachmentId is not { } attachmentId)
        {
            throw ErpException.NotFound("CORE_ATTACHMENT_NOT_FOUND", "Inventarul nu are decizia atașată.");
        }

        var info = await attachments.GetInfoAsync(attachmentId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ATTACHMENT_NOT_FOUND", "Atașamentul nu există.");
        await using var stream = await attachments.OpenAsync(info.Id, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new ExportedFile(info.FileName, info.ContentType, buffer.ToArray());
    }
}
