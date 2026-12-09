using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Configuration;

// Profilul de imobilizare al articolului (02.15 M2.4b; M1 3.11, 6): grupa si, optional, clasa propuse liniilor de achizitie ale articolului. Il folosesc propunerea
// NonStockAssetKind din Achizitii (IAssetLineKindProposer), propunerea din coada „Imobilizari de preluat” si generarea automata (IntakeFromInvoiceMode 2 si 3).

public sealed record ItemAssetProfileDto(int ItemId, string ItemCode, string ItemName, int AssetGroupId, string AssetGroupCode, int? ClassificationId,
    string? ClassificationCode, byte[] RowVersion);

/// <summary>Portul profilurilor (fa.usp_ItemAssetProfile_*). Erori SQL: 65015 articol inexistent, 65119 grupa nepotrivita, 65002 clasa neselectabila.</summary>
public interface IItemAssetProfileStore
{
    Task<IReadOnlyList<ItemAssetProfileDto>> ListAsync(int companyId, IReadOnlyCollection<int>? itemIds, CancellationToken ct);

    Task SaveAsync(int companyId, int userId, int itemId, int? assetGroupId, int? classificationId, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetItemAssetProfiles(int? ItemId = null) : IQuery<IReadOnlyList<ItemAssetProfileDto>>;

/// <summary>Pune (sau, cu grupa goala, sterge) profilul de imobilizare al articolului.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.ItemAssetProfile.Save")]
public sealed record SaveItemAssetProfile(int ItemId, int? AssetGroupId, int? ClassificationId) : ICommand<bool>;

internal sealed class SaveItemAssetProfileValidator : AbstractValidator<SaveItemAssetProfile>
{
    public SaveItemAssetProfileValidator()
    {
        RuleFor(x => x.ItemId).GreaterThan(0).WithName("itemId").WithMessage("Alegeți articolul.");
        RuleFor(x => x.ClassificationId).Null().When(x => x.AssetGroupId is null).WithName("classificationId")
            .WithMessage("Clasa se alege numai împreună cu grupa.");
    }
}

internal sealed class GetItemAssetProfilesHandler(IItemAssetProfileStore store, ICurrentContext context)
    : IQueryHandler<GetItemAssetProfiles, IReadOnlyList<ItemAssetProfileDto>>
{
    public Task<IReadOnlyList<ItemAssetProfileDto>> Handle(GetItemAssetProfiles request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.ItemId is { } id ? [id] : null, cancellationToken);
}

internal sealed class SaveItemAssetProfileHandler(IItemAssetProfileStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveItemAssetProfile, bool>
{
    public async Task<bool> Handle(SaveItemAssetProfile request, CancellationToken cancellationToken)
    {
        await store.SaveAsync(context.CompanyId, context.UserId, request.ItemId, request.AssetGroupId, request.ClassificationId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.ItemAssetProfile", request.ItemId, new { request.AssetGroupId, request.ClassificationId, Removed = request.AssetGroupId is null });
        return true;
    }
}
