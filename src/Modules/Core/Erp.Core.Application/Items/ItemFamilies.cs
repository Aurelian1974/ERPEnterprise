using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Items;

// Familiile de articole (02.01, 3.3.1; A3): codul NC8 implicit mostenit de articole (Achizitii A6 3.6), axele (cel mult 3, atribute de tip lista), atributele de identitate,
// modul de creare a variantelor, sabloanele de denumire / SKU, nivelurile arborelui de stoc si valorile implicite; plus datele de comert exterior ale articolului.

/// <param name="ActiveItems">Articolele active ale familiei.</param>
/// <param name="FollowingItems">Dintre ele, cele care urmeaza codul NC8 al familiei (fara cod propriu).</param>
/// <param name="Axes">Denumirile axelor, unite cu „ / ”.</param>
/// <param name="VariantCreationMode">1 la prima utilizare, 2 imediat.</param>
/// <param name="IsLocked">Familia are variante folosite: axele si atributele existente nu se mai schimba.</param>
public sealed record ItemFamilyDto(int Id, string Code, string Name, string? CnCode, bool IsActive, int ActiveItems, int FollowingItems, byte[] RowVersion,
    string? Axes = null, byte VariantCreationMode = 1, bool IsLocked = false);

/// <summary>Atributul de identitate al familiei; TemplateCode e jetonul din sabloane ({COD}).</summary>
public sealed record FamilyAttributeInput(int AttributeId, int SortOrder, bool IsRequired, string TemplateCode);

/// <summary>Nivelul arborelui de stoc: slotul de axa si sursa (1 grupa de adancimea GroupDepth, 2 valoarea).</summary>
public sealed record FamilyStockLevelInput(byte Level, byte Slot, byte Source, byte? GroupDepth);

public sealed record SlotValueInput(byte Slot, int ValueId);

public sealed record ItemFamilyDetailDto(int Id, string Code, string Name, string? CnCode, bool IsActive, byte[] RowVersion, int? Axis1AttributeId, int? Axis2AttributeId,
    int? Axis3AttributeId, byte VariantCreationMode, bool CollapseSingleGroup, string? NameTemplate, string? SkuTemplate, DateTime? LockedAt, int ActiveItems, int FollowingItems,
    IReadOnlyList<FamilyAttributeInput> Attributes, IReadOnlyList<FamilyStockLevelInput> StockLevels, IReadOnlyList<SlotValueInput> Defaults);

/// <param name="UpdatedItems">Cate articole au preluat noul cod NC8 al familiei.</param>
public sealed record ItemFamilySaved(int Id, byte[] RowVersion, int UpdatedItems);

/// <param name="WillChange">Articolele care preiau codul nou.</param>
/// <param name="KeepOwn">Articolele cu cod propriu, neschimbate.</param>
public sealed record ItemFamilyCnPreviewDto(int WillChange, int KeepOwn);

/// <summary>Articolul dupa schimbarea familiei: ce s-a schimbat pe el, cu versiunea noua, ca ecranul sa nu tina versiunea noua langa codul NC8 vechi.</summary>
public sealed record ItemFamilyChanged(int Id, byte[] RowVersion, int? ItemFamilyId, string? ItemFamilyName, string? ItemFamilyCnCode, string? CnCode, bool CnCodeOverridden);

public sealed record ItemTradeInfoDto(string? CountryOfOriginCode, byte[]? RowVersion);

public interface IItemFamilyStore
{
    Task<IReadOnlyList<ItemFamilyDto>> ListAsync(CancellationToken ct);

    Task<ItemFamilyDetailDto> GetAsync(int id, CancellationToken ct);

    Task<ItemFamilySaved> SaveAsync(SaveItemFamily command, int userId, CancellationToken ct);

    Task<ItemFamilyCnPreviewDto> PreviewCnAsync(int id, string? cnCode, CancellationToken ct);

    Task<ItemFamilyChanged> SetItemFamilyAsync(int itemId, int? familyId, bool resetCnCode, byte[]? rowVersion, int userId, CancellationToken ct);

    Task<SavedEntity> SaveTradeInfoAsync(int itemId, string? countryOfOriginCode, byte[]? rowVersion, int userId, CancellationToken ct);
}

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record ListItemFamilies : IQuery<IReadOnlyList<ItemFamilyDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetItemFamily(int Id) : IQuery<ItemFamilyDetailDto>;

/// <summary>
/// Creeaza (Id gol) sau modifica o familie, cu axele, atributele, sabloanele, nivelurile de stoc si valorile implicite (inlocuite integral). Un cod NC8 schimbat se aplica
/// articolelor care il urmeaza; RowVersion e obligatoriu la modificare. Dupa prima utilizare a unei variante, axele si atributele existente nu se mai schimba.
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
[Audited("Core.ItemFamily.Save")]
public sealed record SaveItemFamily(int? Id, string Code, string Name, string? CnCode, bool IsActive, byte[]? RowVersion, int? Axis1AttributeId = null, int? Axis2AttributeId = null,
    int? Axis3AttributeId = null, byte VariantCreationMode = 1, bool CollapseSingleGroup = false, string? NameTemplate = null, string? SkuTemplate = null,
    IReadOnlyList<FamilyAttributeInput>? Attributes = null, IReadOnlyList<FamilyStockLevelInput>? StockLevels = null, IReadOnlyList<SlotValueInput>? Defaults = null)
    : ICommand<ItemFamilySaved>;

/// <summary>Cate articole preiau si cate pastreaza codul propriu daca familia primeste codul dat (ecranul il arata inainte de salvare).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
public sealed record PreviewItemFamilyCnCode(int Id, string? CnCode) : IQuery<ItemFamilyCnPreviewDto>;

/// <summary>Muta articolul in familia data (null = fara familie). Cu ResetCnCode preia si codul NC8 al familiei si il urmeaza din nou („Revino la codul familiei”). RowVersion e versiunea articolului.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.Item.SetFamily")]
public sealed record SetItemFamily(int ItemId, int? FamilyId, byte[]? RowVersion, bool ResetCnCode = false) : ICommand<ItemFamilyChanged>;

/// <summary>Datele de comert exterior ale articolului: tara de origine (cod ISO din core.Country), propusa pe facturile de import, DVI si Intrastat.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.ItemTradeInfo.Save")]
public sealed record SaveItemTradeInfo(int ItemId, string? CountryOfOriginCode, byte[]? RowVersion) : ICommand<SavedEntity>;

internal sealed class SetItemFamilyValidator : AbstractValidator<SetItemFamily>
{
    public SetItemFamilyValidator() => RuleFor(x => x.RowVersion).NotNull().WithMessage("Lipsește versiunea înregistrării.");
}

internal sealed class SaveItemFamilyValidator : AbstractValidator<SaveItemFamily>
{
    public SaveItemFamilyValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Codul este obligatoriu.").MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(120);
        RuleFor(x => x.CnCode).Must(c => c!.Length == 8 && c.All(char.IsAsciiDigit)).When(x => !string.IsNullOrWhiteSpace(x.CnCode))
            .WithMessage("Codul NC8 are 8 cifre.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
        RuleFor(x => x.VariantCreationMode).InclusiveBetween((byte)1, (byte)2).WithMessage("Modul de creare a variantelor este 1 (la prima utilizare) sau 2 (imediat).");
        RuleFor(x => x.NameTemplate).MaximumLength(250);
        RuleFor(x => x.SkuTemplate).MaximumLength(100);
        RuleForEach(x => x.Attributes).ChildRules(a =>
        {
            a.RuleFor(y => y.TemplateCode).NotEmpty().WithMessage("Codul de șablon este obligatoriu.").Matches("^[A-Za-z][A-Za-z0-9_]{0,29}$")
                .WithMessage("Codul de șablon are litere, cifre sau „_” și începe cu literă.");
        });
    }
}

internal sealed class SaveItemTradeInfoValidator : AbstractValidator<SaveItemTradeInfo>
{
    public SaveItemTradeInfoValidator() =>
        RuleFor(x => x.CountryOfOriginCode).Must(c => c!.Trim().Length == 2 && c.Trim().All(char.IsAsciiLetter)).When(x => !string.IsNullOrWhiteSpace(x.CountryOfOriginCode))
            .WithMessage("Țara de origine este un cod ISO de 2 litere.");
}

internal sealed class ListItemFamiliesHandler(IItemFamilyStore store) : IQueryHandler<ListItemFamilies, IReadOnlyList<ItemFamilyDto>>
{
    public Task<IReadOnlyList<ItemFamilyDto>> Handle(ListItemFamilies request, CancellationToken cancellationToken) => store.ListAsync(cancellationToken);
}

internal sealed class GetItemFamilyHandler(IItemFamilyStore store) : IQueryHandler<GetItemFamily, ItemFamilyDetailDto>
{
    public Task<ItemFamilyDetailDto> Handle(GetItemFamily request, CancellationToken cancellationToken) => store.GetAsync(request.Id, cancellationToken);
}

internal sealed class SaveItemFamilyHandler(IItemFamilyStore store, IItemStore items, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<SaveItemFamily, ItemFamilySaved>
{
    public async Task<ItemFamilySaved> Handle(SaveItemFamily request, CancellationToken cancellationToken)
    {
        var command = request with { Code = request.Code.Trim(), Name = request.Name.Trim(), CnCode = string.IsNullOrWhiteSpace(request.CnCode) ? null : request.CnCode.Trim() };
        // Familia noua nu are articole; la cea existenta, articolele care ii urmeaza codul NC8 il schimba odata cu ea (N5.2).
        var cnCodes = request.Id is { } id ? await CnCodeChanges.ForFamilyAsync(items, id, cancellationToken).ConfigureAwait(false) : null;
        var saved = await store.SaveAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        if (cnCodes is not null)
        {
            await cnCodes.PublishAsync(outbox, CnCodeChangeSources.Family, context.CompanyId, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Core.ItemFamily", saved.Id, new
        {
            command.Code, command.Name, command.CnCode, command.IsActive, command.Axis1AttributeId, command.Axis2AttributeId, command.Axis3AttributeId, command.VariantCreationMode,
            command.NameTemplate, command.SkuTemplate, saved.UpdatedItems,
        });
        return saved;
    }
}

internal sealed class PreviewItemFamilyCnCodeHandler(IItemFamilyStore store) : IQueryHandler<PreviewItemFamilyCnCode, ItemFamilyCnPreviewDto>
{
    public Task<ItemFamilyCnPreviewDto> Handle(PreviewItemFamilyCnCode request, CancellationToken cancellationToken) =>
        store.PreviewCnAsync(request.Id, string.IsNullOrWhiteSpace(request.CnCode) ? null : request.CnCode.Trim(), cancellationToken);
}

internal sealed class SetItemFamilyHandler(IItemFamilyStore store, IItemStore items, IOwnerAccess owners, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<SetItemFamily, ItemFamilyChanged>
{
    public async Task<ItemFamilyChanged> Handle(SetItemFamily request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var cnCodes = await CnCodeChanges.ForItemAsync(items, request.ItemId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SetItemFamilyAsync(request.ItemId, request.FamilyId, request.ResetCnCode, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        await cnCodes.PublishAsync(outbox, CnCodeChangeSources.Family, context.CompanyId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.Item", request.ItemId, new { request.FamilyId, request.ResetCnCode });
        await ItemEvents.PublishChangedAsync(items, outbox, request.ItemId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        return saved;
    }
}

internal sealed class SaveItemTradeInfoHandler(IItemFamilyStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveItemTradeInfo, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveItemTradeInfo request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var country = string.IsNullOrWhiteSpace(request.CountryOfOriginCode) ? null : request.CountryOfOriginCode.Trim().ToUpperInvariant();
        var saved = await store.SaveTradeInfoAsync(request.ItemId, country, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.Item", request.ItemId, new { CountryOfOrigin = country });
        return saved;
    }
}
