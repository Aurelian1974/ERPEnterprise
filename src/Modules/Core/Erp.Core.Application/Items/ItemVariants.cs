using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Items;

// Modelul articolului, paleta grupei si variantele pe sloturi de axa (02.01, 3.3.1; A3).

/// <summary>Un slot de axa al familiei articolului: atributul de tip lista si lista lui de valori.</summary>
public sealed record ItemSlotDto(byte Slot, int AttributeId, string AttributeName, int ValueListId);

/// <summary>Atributul de identitate al familiei cu valoarea articolului (numar, text sau valoare de lista).</summary>
public sealed record ItemModelAttributeDto(int AttributeId, string Code, string Name, byte DataType, int? ValueListId, int? MeasureSystemListId, int? UomId, bool IsRequired,
    string TemplateCode, int SortOrder, decimal? NumberValue, string? TextValue, int? ValueId, int? MeasureSystemValueId);

public sealed record ItemModelHeaderDto(int ItemId, int? ItemFamilyId, DateTime? FirstUsedAt, byte? VariantCreationMode, bool? CollapseSingleGroup, DateTime? LockedAt);

/// <param name="Allowed">Valorile permise pe slot.</param>
/// <param name="Palette">Valorile implicite propuse (grupa de articole, altfel familia) pentru sloturile fara valori permise.</param>
public sealed record ItemModelDto(ItemModelHeaderDto Header, IReadOnlyList<ItemSlotDto> Slots, IReadOnlyList<ItemModelAttributeDto> Attributes, IReadOnlyList<SlotValueInput> Allowed,
    IReadOnlyList<SlotValueInput> Palette);

public sealed record ItemAttributeValueInput(int AttributeId, decimal? NumberValue, string? TextValue, int? ValueId, int? MeasureSystemValueId);

public sealed record ItemGroupPaletteValueDto(int ValueId, int ValueListId, string ValueListName, string Code, string Name, string? ColorHex);

/// <summary>O varianta a articolului cu valorile axelor; AxisText = denumirile valorilor („Rosu / M”).</summary>
public sealed record ItemVariantItemDto(int Id, int ItemId, Guid Uid, string Code, string Name, bool IsActive, int? Axis1ValueId, int? Axis2ValueId, int? Axis3ValueId,
    string? AxisText, DateTime? FirstUsedAt, int BarcodeCount, byte[] RowVersion);

public sealed record ItemVariantSlotDto(byte Slot, int AttributeId, string AttributeName, int ValueListId, byte VariantCreationMode);

public sealed record ItemAllowedValueDto(byte Slot, int ValueId, string Code, string Name, string? ColorHex, int? GroupId, int SortOrder);

/// <summary>O varianta activa gasita dupa text, stocabila sau nu (selectorul comun al articolelor).</summary>
public sealed record ItemVariantOptionDto(int Id, string Code, string Name, int ItemId, string BaseUomCode, bool IsStockable);

public sealed record ItemVariantPageDto(IReadOnlyList<ItemVariantItemDto> Variants, IReadOnlyList<ItemVariantSlotDto> Slots, IReadOnlyList<ItemAllowedValueDto> Allowed);

public interface IItemVariantStore
{
    Task<ItemModelDto> GetModelAsync(int itemId, CancellationToken ct);

    Task<SavedEntity> SaveModelAsync(SaveItemModel command, int userId, CancellationToken ct);

    Task<IReadOnlyList<ItemGroupPaletteValueDto>> GetPaletteAsync(int itemGroupId, CancellationToken ct);

    Task<int> SavePaletteAsync(int itemGroupId, IReadOnlyList<int> valueIds, int userId, CancellationToken ct);

    Task<ItemVariantPageDto> ListVariantsAsync(int itemId, CancellationToken ct);

    Task<IReadOnlyList<ItemVariantOptionDto>> SearchVariantsAsync(string? search, bool? isStockable, int userId, int companyId, CancellationToken ct);

    Task<int> GenerateAsync(int itemId, int userId, CancellationToken ct);

    Task<EnsuredVariant> EnsureAsync(int itemId, int? value1, int? value2, int? value3, int userId, CancellationToken ct);

    Task<SavedEntity> SaveVariantAsync(SaveItemVariant command, int userId, CancellationToken ct);

    Task MarkUsedAsync(int variantId, CancellationToken ct);
}

/// <summary>
/// Cautarea variantelor dupa cuvinte (cod sau denumire) in firma curenta: toate articolele vizibile, numai cele stocabile sau numai cele nestocabile.
/// Pe documentele de stoc se foloseste cautarea din Stocuri, care arata si stocul gestiunii.
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record SearchItemVariants(string? Search = null, bool? IsStockable = null) : IQuery<IReadOnlyList<ItemVariantOptionDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetItemModel(int ItemId) : IQuery<ItemModelDto>;

/// <summary>
/// Salveaza valorile atributelor de identitate si valorile permise pe slot (inlocuite integral). Cu ApplyDefaults, un slot fara valori primeste paleta grupei de articole
/// (sau a familiei). In modul „imediat” al familiei, variantele se creeaza pe loc din valorile permise.
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.ItemModel.Save")]
public sealed record SaveItemModel(int ItemId, IReadOnlyList<ItemAttributeValueInput> Attributes, IReadOnlyList<SlotValueInput> Allowed, bool ApplyDefaults = false) : ICommand<SavedEntity>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetItemGroupPalette(int ItemGroupId) : IQuery<IReadOnlyList<ItemGroupPaletteValueDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
[Audited("Core.ItemGroupPalette.Save")]
public sealed record SaveItemGroupPalette(int ItemGroupId, IReadOnlyList<int> ValueIds) : ICommand<int>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetItemVariants(int ItemId) : IQuery<ItemVariantPageDto>;

/// <summary>Creeaza combinatiile lipsa din valorile permise; intoarce numarul variantelor noi.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.ItemVariant.Generate")]
public sealed record GenerateItemVariants(int ItemId) : ICommand<int>;

/// <summary>
/// Varianta articolului pentru combinatia de valori alese intr-un document (grila de variante): o intoarce pe cea existenta sau o creeaza pe loc. Valorile trebuie sa fie permise pe model.
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
[Audited("Core.ItemVariant.Ensure")]
public sealed record EnsureItemVariant(int ItemId, int? Value1, int? Value2, int? Value3) : ICommand<EnsuredVariant>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.ItemVariant.Save")]
public sealed record SaveItemVariant(int Id, int ItemId, string Code, string Name, bool IsActive, byte[] RowVersion) : ICommand<SavedEntity>;

internal sealed class SaveItemModelValidator : AbstractValidator<SaveItemModel>
{
    public SaveItemModelValidator()
    {
        RuleFor(x => x.Attributes).Must(a => a.Select(x => x.AttributeId).Distinct().Count() == a.Count).WithMessage("Un atribut apare o singură dată.");
        RuleForEach(x => x.Attributes).ChildRules(a =>
        {
            a.RuleFor(y => y.TextValue).MaximumLength(250);
            a.RuleFor(y => y).Must(y => (y.NumberValue is null ? 0 : 1) + (y.TextValue is null ? 0 : 1) + (y.ValueId is null ? 0 : 1) == 1)
                .WithMessage("Fiecare atribut are exact o valoare (număr, text sau valoare din listă).");
        });
        RuleForEach(x => x.Allowed).ChildRules(a => a.RuleFor(y => y.Slot).InclusiveBetween((byte)1, (byte)3).WithMessage("Slotul este 1, 2 sau 3."));
    }
}

internal sealed class SaveItemVariantValidator : AbstractValidator<SaveItemVariant>
{
    public SaveItemVariantValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("SKU-ul este obligatoriu.").MaximumLength(50).WithMessage("SKU-ul are cel mult 50 de caractere.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(250).WithMessage("Denumirea are cel mult 250 de caractere.");
    }
}

internal sealed class GetItemModelHandler(IItemVariantStore store, IOwnerAccess owners) : IQueryHandler<GetItemModel, ItemModelDto>
{
    public async Task<ItemModelDto> Handle(GetItemModel request, CancellationToken cancellationToken)
    {
        await owners.EnsureVisibleAsync(OwnedEntities.Item, request.ItemId, CorePermissions.ItemView, cancellationToken).ConfigureAwait(false);
        return await store.GetModelAsync(request.ItemId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveItemModelHandler(IItemVariantStore store, IItemStore items, IOwnerAccess owners, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<SaveItemModel, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveItemModel request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveModelAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        var model = await store.GetModelAsync(request.ItemId, cancellationToken).ConfigureAwait(false);
        var created = model.Header.VariantCreationMode == 2 ? await store.GenerateAsync(request.ItemId, context.UserId, cancellationToken).ConfigureAwait(false) : 0;
        audit.Describe("Core.Item", request.ItemId, new { Attributes = request.Attributes.Count, Allowed = model.Allowed.Count, VariantsCreated = created });
        await ItemEvents.PublishChangedAsync(items, outbox, request.ItemId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        return saved;
    }
}

internal sealed class GetItemGroupPaletteHandler(IItemVariantStore store) : IQueryHandler<GetItemGroupPalette, IReadOnlyList<ItemGroupPaletteValueDto>>
{
    public Task<IReadOnlyList<ItemGroupPaletteValueDto>> Handle(GetItemGroupPalette request, CancellationToken cancellationToken) => store.GetPaletteAsync(request.ItemGroupId, cancellationToken);
}

internal sealed class SaveItemGroupPaletteHandler(IItemVariantStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveItemGroupPalette, int>
{
    public async Task<int> Handle(SaveItemGroupPalette request, CancellationToken cancellationToken)
    {
        var total = await store.SavePaletteAsync(request.ItemGroupId, [.. request.ValueIds.Distinct()], context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ItemGroup", request.ItemGroupId, new { Palette = total });
        return total;
    }
}

internal sealed class GetItemVariantsHandler(IItemVariantStore store, IOwnerAccess owners) : IQueryHandler<GetItemVariants, ItemVariantPageDto>
{
    public async Task<ItemVariantPageDto> Handle(GetItemVariants request, CancellationToken cancellationToken)
    {
        await owners.EnsureVisibleAsync(OwnedEntities.Item, request.ItemId, CorePermissions.ItemView, cancellationToken).ConfigureAwait(false);
        return await store.ListVariantsAsync(request.ItemId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SearchItemVariantsHandler(IItemVariantStore store, ICurrentContext context) : IQueryHandler<SearchItemVariants, IReadOnlyList<ItemVariantOptionDto>>
{
    public Task<IReadOnlyList<ItemVariantOptionDto>> Handle(SearchItemVariants request, CancellationToken cancellationToken) =>
        store.SearchVariantsAsync(ItemRules.LikeText(request.Search), request.IsStockable, context.UserId, context.CompanyId, cancellationToken);
}

internal sealed class GenerateItemVariantsHandler(IItemVariantStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit) : ICommandHandler<GenerateItemVariants, int>
{
    public async Task<int> Handle(GenerateItemVariants request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var created = await store.GenerateAsync(request.ItemId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.Item", request.ItemId, new { VariantsCreated = created });
        return created;
    }
}

internal sealed class EnsureItemVariantHandler(IItemVariantStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit) : ICommandHandler<EnsureItemVariant, EnsuredVariant>
{
    public async Task<EnsuredVariant> Handle(EnsureItemVariant request, CancellationToken cancellationToken)
    {
        await owners.EnsureVisibleAsync(OwnedEntities.Item, request.ItemId, CorePermissions.ItemView, cancellationToken).ConfigureAwait(false);
        var ensured = await store.EnsureAsync(request.ItemId, request.Value1, request.Value2, request.Value3, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ItemVariant", ensured.VariantId, new { request.ItemId, request.Value1, request.Value2, request.Value3, ensured.Created });
        return ensured;
    }
}

internal sealed class SaveItemVariantHandler(IItemVariantStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveItemVariant, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveItemVariant request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var command = request with { Code = request.Code.Trim(), Name = request.Name.Trim() };
        var saved = await store.SaveVariantAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ItemVariant", saved.Id, new { command.ItemId, command.Code, command.Name, command.IsActive });
        return saved;
    }
}
