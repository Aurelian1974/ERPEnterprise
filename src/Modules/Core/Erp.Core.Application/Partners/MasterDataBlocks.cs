using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Partners;

/// <summary>Masca blocarii partenerului: 1 vanzare, 2 achizitie, 4 plati (7 = tot); a articolului: 1 vanzare, 2 achizitie.</summary>
public static class BlockFlags
{
    public const byte Sales = 1;
    public const byte Purchases = 2;
    public const byte Payments = 4;
    public const byte PartnerAll = 7;
    public const byte ItemAll = 3;
}

/// <summary>
/// Blocarea partenerului din tab-ul „Blocare și credit”, comuna firmelor; RowVersion null pana la prima salvare. Limita de credit e cea din
/// conditiile clientului (Vanzari).
/// </summary>
public sealed record PartnerBlockDto(byte BlockedFor, string? Reason, DateTime? BlockedAt, string? BlockedByName, byte[]? BlockRowVersion);

public sealed record ItemBlockDto(byte BlockedFor, string? Reason, DateTime? BlockedAt, string? BlockedByName, byte[]? RowVersion);

/// <summary>Un partener blocat pentru scopul cerut (core.usp_PartnerBlock_ListBlocked).</summary>
public sealed record BlockedPartner(int PartnerId, string Name, string Reason);

/// <summary>Articolul, pentru verificarea de pe documente (core.usp_MasterDataBlock_Check).</summary>
public sealed record BlockState(string Name, bool IsActive, byte BlockedFor, string? Reason);

/// <summary>Accesul la date pentru blocari (NET-06).</summary>
public interface IMasterDataBlockStore
{
    Task<PartnerBlockDto?> GetPartnerAsync(int partnerId, CancellationToken ct);

    Task<ItemBlockDto?> GetItemAsync(int itemId, CancellationToken ct);

    Task<SavedEntity> SavePartnerBlockAsync(int partnerId, byte blockedFor, string? reason, byte[]? rowVersion, int userId, CancellationToken ct);

    Task<SavedEntity> SaveItemBlockAsync(int itemId, byte blockedFor, string? reason, byte[]? rowVersion, int userId, CancellationToken ct);

    Task<BlockState?> GetItemStateAsync(int itemId, CancellationToken ct);

    /// <summary>Partenerii blocati pentru scopul dat (bitul din BlockFlags), dintre cei ceruti, in ordinea numelui; cel unit are blocarea celui pastrat.</summary>
    Task<IReadOnlyList<BlockedPartner>> ListBlockedPartnersAsync(IReadOnlyCollection<int> partnerIds, byte purpose, CancellationToken ct);
}

[Module("Core")]
[RequiresPermission(CorePermissions.PartnerView)]
public sealed record GetPartnerBlock(int PartnerId) : IQuery<PartnerBlockDto>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetItemBlock(int ItemId) : IQuery<ItemBlockDto>;

/// <summary>Blocarea partiala a partenerului, cu motiv obligatoriu; 0 = deblocare.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.PartnerManage)]
[Audited("Core.Partner.Block")]
public sealed record SetPartnerBlock(int PartnerId, byte BlockedFor, string? Reason, byte[]? RowVersion) : ICommand<SavedEntity>;

/// <summary>Blocarea partiala a articolului (vanzare, achizitie), cu motiv obligatoriu; 0 = deblocare.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.Item.Block")]
public sealed record SetItemBlock(int ItemId, byte BlockedFor, string? Reason, byte[]? RowVersion) : ICommand<SavedEntity>;

internal sealed class SetPartnerBlockValidator : AbstractValidator<SetPartnerBlock>
{
    public SetPartnerBlockValidator()
    {
        RuleFor(x => x.BlockedFor).LessThanOrEqualTo(BlockFlags.PartnerAll).WithMessage("Alegeți pentru ce se blochează partenerul.");
        RuleFor(x => x.Reason).NotEmpty().When(x => x.BlockedFor > 0).WithMessage("Motivul blocării este obligatoriu.")
            .MaximumLength(300).WithMessage("Motivul are cel mult 300 de caractere.");
    }
}

internal sealed class SetItemBlockValidator : AbstractValidator<SetItemBlock>
{
    public SetItemBlockValidator()
    {
        RuleFor(x => x.BlockedFor).LessThanOrEqualTo(BlockFlags.ItemAll).WithMessage("Alegeți pentru ce se blochează articolul.");
        RuleFor(x => x.Reason).NotEmpty().When(x => x.BlockedFor > 0).WithMessage("Motivul blocării este obligatoriu.")
            .MaximumLength(300).WithMessage("Motivul are cel mult 300 de caractere.");
    }
}

internal sealed class GetPartnerBlockHandler(IMasterDataBlockStore store, IOwnerAccess owners)
    : IQueryHandler<GetPartnerBlock, PartnerBlockDto>
{
    public async Task<PartnerBlockDto> Handle(GetPartnerBlock request, CancellationToken cancellationToken)
    {
        await owners.EnsureVisibleAsync(OwnedEntities.Partner, request.PartnerId, CorePermissions.PartnerView, cancellationToken).ConfigureAwait(false);
        return await store.GetPartnerAsync(request.PartnerId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ENTITY_NOT_FOUND", "Partenerul nu există.");
    }
}

internal sealed class GetItemBlockHandler(IMasterDataBlockStore store, IOwnerAccess owners) : IQueryHandler<GetItemBlock, ItemBlockDto>
{
    public async Task<ItemBlockDto> Handle(GetItemBlock request, CancellationToken cancellationToken)
    {
        await owners.EnsureVisibleAsync(OwnedEntities.Item, request.ItemId, CorePermissions.ItemView, cancellationToken).ConfigureAwait(false);
        return await store.GetItemAsync(request.ItemId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ENTITY_NOT_FOUND", "Articolul nu există.");
    }
}

internal sealed class SetPartnerBlockHandler(IMasterDataBlockStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetPartnerBlock, SavedEntity>
{
    public async Task<SavedEntity> Handle(SetPartnerBlock request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Partner, request.PartnerId, null, CorePermissions.PartnerManage, cancellationToken).ConfigureAwait(false);
        var reason = request.BlockedFor == 0 ? null : request.Reason?.Trim();
        var saved = await store.SavePartnerBlockAsync(request.PartnerId, request.BlockedFor, reason, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Core.Partner", request.PartnerId, new { request.BlockedFor, BlockReason = reason });
        return saved;
    }
}

internal sealed class SetItemBlockHandler(IMasterDataBlockStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetItemBlock, SavedEntity>
{
    public async Task<SavedEntity> Handle(SetItemBlock request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var reason = request.BlockedFor == 0 ? null : request.Reason?.Trim();
        var saved = await store.SaveItemBlockAsync(request.ItemId, request.BlockedFor, reason, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Core.Item", request.ItemId, new { request.BlockedFor, BlockReason = reason });
        return saved;
    }
}

/// <summary>IMasterDataBlockCheck (02.01, 6): partenerii blocati pentru scopul cerut; articolul inactiv sau blocat.</summary>
public sealed class MasterDataBlockCheck(IMasterDataBlockStore store) : IMasterDataBlockCheck
{
    public async Task<IReadOnlyDictionary<int, string>> GetBlockedPartnersAsync(IReadOnlyCollection<int> partnerIds, BlockPurpose purpose, CancellationToken ct) =>
        (await ListBlockedPartnersAsync(partnerIds, purpose, ct).ConfigureAwait(false)).ToDictionary(b => b.PartnerId, b => b.Reason);

    public async Task<IReadOnlyList<BlockedPartnerInfo>> ListBlockedPartnersAsync(IReadOnlyCollection<int> partnerIds, BlockPurpose purpose, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(partnerIds);
        if (partnerIds.Count == 0)
        {
            return [];
        }

        return [.. (await store.ListBlockedPartnersAsync([.. partnerIds.Distinct()], (byte)purpose, ct).ConfigureAwait(false))
            .Select(b => new BlockedPartnerInfo(b.PartnerId, b.Name, $"{b.Reason} (blocat pentru {PurposeText(purpose)} pe fișa partenerului)"))];
    }

    public async Task<BlockCheckResult> CheckItemAsync(int itemId, BlockPurpose purpose, CancellationToken ct)
    {
        var state = await store.GetItemStateAsync(itemId, ct).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ENTITY_NOT_FOUND", "Articolul nu există.");
        if (!state.IsActive)
        {
            return new BlockCheckResult(BlockLevel.Blocked, "CORE_ITEM_INACTIVE", $"Articolul {state.Name} este inactiv.");
        }

        return (state.BlockedFor & (byte)purpose) != 0
            ? new BlockCheckResult(BlockLevel.Blocked, "CORE_ITEM_BLOCKED", $"Articolul {state.Name} este blocat pentru {PurposeText(purpose)}: {state.Reason}")
            : BlockCheckResult.Ok;
    }

    private static string PurposeText(BlockPurpose purpose) => purpose switch
    {
        BlockPurpose.Sales => "vânzare",
        BlockPurpose.Purchases => "achiziție",
        _ => "plăți",
    };
}
