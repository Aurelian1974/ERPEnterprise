using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Items;

// Listele de valori cu grupe si definitiile atributelor de identitate / de axa (02.01, 3.3.1; A3).

public sealed record ValueListDto(int Id, string Code, string Name, int? ProducerPartnerId, string? ProducerName, bool IsActive, byte[] RowVersion, int Groups, int Vals);

public sealed record ValueListGroupDto(int Id, int ValueListId, int? ParentId, string Code, string Name, byte Depth, int SortOrder, bool IsActive, byte[] RowVersion);

public sealed record ValueListValueDto(int Id, int ValueListId, int? GroupId, string Code, string Name, string? ColorHex, int SortOrder, bool IsActive, byte[] RowVersion);

public sealed record ValueListDetailDto(ValueListDto List, IReadOnlyList<ValueListGroupDto> Groups, IReadOnlyList<ValueListValueDto> Values);

/// <param name="DataType">1 numar, 2 text, 3 lista.</param>
public sealed record ItemAttributeDefinitionDto(int Id, string Code, string Name, byte DataType, int? ValueListId, string? ValueListName, int? MeasureSystemListId,
    string? MeasureSystemListName, int? UomId, string? UomCode, int SortOrder, bool IsActive, byte[] RowVersion, int AxisFamilies);

public interface IValueListStore
{
    Task<IReadOnlyList<ValueListDto>> ListAsync(CancellationToken ct);

    Task<ValueListDetailDto> GetAsync(int id, CancellationToken ct);

    Task<SavedEntity> SaveListAsync(SaveValueList command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveGroupAsync(SaveValueListGroup command, int userId, CancellationToken ct);

    Task<SavedEntity> SaveValueAsync(SaveValueListValue command, int userId, CancellationToken ct);

    Task<IReadOnlyList<ItemAttributeDefinitionDto>> ListAttributesAsync(CancellationToken ct);

    Task<SavedEntity> SaveAttributeAsync(SaveItemAttributeDefinition command, int userId, CancellationToken ct);
}

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record ListValueLists : IQuery<IReadOnlyList<ValueListDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetValueList(int Id) : IQuery<ValueListDetailDto>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
[Audited("Core.ValueList.Save")]
public sealed record SaveValueList(int? Id, string Code, string Name, int? ProducerPartnerId, bool IsActive, byte[]? RowVersion) : ICommand<SavedEntity>;

/// <summary>Grupa unei liste: arbore de cel mult 3 niveluri; ParentId din aceeasi lista.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
[Audited("Core.ValueListGroup.Save")]
public sealed record SaveValueListGroup(int? Id, int ValueListId, int? ParentId, string Code, string Name, int SortOrder, bool IsActive, byte[]? RowVersion) : ICommand<SavedEntity>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
[Audited("Core.ValueListValue.Save")]
public sealed record SaveValueListValue(int? Id, int ValueListId, int? GroupId, string Code, string Name, string? ColorHex, int SortOrder, bool IsActive, byte[]? RowVersion) : ICommand<SavedEntity>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record ListItemAttributeDefinitions : IQuery<IReadOnlyList<ItemAttributeDefinitionDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemFamilyManage)]
[Audited("Core.ItemAttributeDefinition.Save")]
public sealed record SaveItemAttributeDefinition(int? Id, string Code, string Name, byte DataType, int? ValueListId, int? MeasureSystemListId, int? UomId, int SortOrder,
    bool IsActive, byte[]? RowVersion) : ICommand<SavedEntity>;

internal static class ValueListRules
{
    public const string CodePattern = "^[A-Za-z0-9_.]{1,30}$";

    public static IRuleBuilderOptions<T, string> Code<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Codul este obligatoriu.").Matches(CodePattern).WithMessage("Codul are 1–30 litere, cifre, „_” sau „.”.");

    public static IRuleBuilderOptions<T, string> Name<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(120).WithMessage("Denumirea are cel mult 120 de caractere.");
}

internal sealed class SaveValueListValidator : AbstractValidator<SaveValueList>
{
    public SaveValueListValidator()
    {
        RuleFor(x => x.Code).Code();
        RuleFor(x => x.Name).Name();
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveValueListGroupValidator : AbstractValidator<SaveValueListGroup>
{
    public SaveValueListGroupValidator()
    {
        RuleFor(x => x.Code).Code();
        RuleFor(x => x.Name).Name();
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveValueListValueValidator : AbstractValidator<SaveValueListValue>
{
    public SaveValueListValueValidator()
    {
        RuleFor(x => x.Code).Code();
        RuleFor(x => x.Name).Name();
        RuleFor(x => x.ColorHex).Matches("^#[0-9A-Fa-f]{6}$").When(x => !string.IsNullOrWhiteSpace(x.ColorHex)).WithMessage("Culoarea e de forma #RRGGBB.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveItemAttributeDefinitionValidator : AbstractValidator<SaveItemAttributeDefinition>
{
    public SaveItemAttributeDefinitionValidator()
    {
        RuleFor(x => x.Code).Code();
        RuleFor(x => x.Name).Name();
        RuleFor(x => x.DataType).InclusiveBetween((byte)1, (byte)3).WithMessage("Tipul este 1 (număr), 2 (text) sau 3 (listă).");
        RuleFor(x => x.ValueListId).NotNull().When(x => x.DataType == 3).WithMessage("Alegeți lista de valori.");
        RuleFor(x => x.ValueListId).Null().When(x => x.DataType != 3).WithMessage("Numai atributele de tip listă au listă de valori.");
        RuleFor(x => x).Must(x => x.DataType == 1 || (x.UomId is null && x.MeasureSystemListId is null)).WithMessage("UM și sistemul de măsură merg numai cu atributele numerice.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class ListValueListsHandler(IValueListStore store) : IQueryHandler<ListValueLists, IReadOnlyList<ValueListDto>>
{
    public Task<IReadOnlyList<ValueListDto>> Handle(ListValueLists request, CancellationToken cancellationToken) => store.ListAsync(cancellationToken);
}

internal sealed class GetValueListHandler(IValueListStore store) : IQueryHandler<GetValueList, ValueListDetailDto>
{
    public Task<ValueListDetailDto> Handle(GetValueList request, CancellationToken cancellationToken) => store.GetAsync(request.Id, cancellationToken);
}

internal sealed class SaveValueListHandler(IValueListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveValueList, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveValueList request, CancellationToken cancellationToken)
    {
        var command = request with { Code = request.Code.Trim(), Name = request.Name.Trim() };
        var saved = await store.SaveListAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ValueList", saved.Id, new { command.Code, command.Name, command.ProducerPartnerId, command.IsActive });
        return saved;
    }
}

internal sealed class SaveValueListGroupHandler(IValueListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveValueListGroup, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveValueListGroup request, CancellationToken cancellationToken)
    {
        var command = request with { Code = request.Code.Trim(), Name = request.Name.Trim() };
        var saved = await store.SaveGroupAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ValueListGroup", saved.Id, new { command.ValueListId, command.ParentId, command.Code, command.Name, command.IsActive });
        return saved;
    }
}

internal sealed class SaveValueListValueHandler(IValueListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveValueListValue, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveValueListValue request, CancellationToken cancellationToken)
    {
        var command = request with { Code = request.Code.Trim(), Name = request.Name.Trim(), ColorHex = string.IsNullOrWhiteSpace(request.ColorHex) ? null : request.ColorHex.Trim().ToUpperInvariant() };
        var saved = await store.SaveValueAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ValueListValue", saved.Id, new { command.ValueListId, command.GroupId, command.Code, command.Name, command.IsActive });
        return saved;
    }
}

internal sealed class ListItemAttributeDefinitionsHandler(IValueListStore store) : IQueryHandler<ListItemAttributeDefinitions, IReadOnlyList<ItemAttributeDefinitionDto>>
{
    public Task<IReadOnlyList<ItemAttributeDefinitionDto>> Handle(ListItemAttributeDefinitions request, CancellationToken cancellationToken) => store.ListAttributesAsync(cancellationToken);
}

internal sealed class SaveItemAttributeDefinitionHandler(IValueListStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveItemAttributeDefinition, SavedEntity>
{
    public async Task<SavedEntity> Handle(SaveItemAttributeDefinition request, CancellationToken cancellationToken)
    {
        var command = request with { Code = request.Code.Trim(), Name = request.Name.Trim() };
        var saved = await store.SaveAttributeAsync(command, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ItemAttributeDefinition", saved.Id, new { command.Code, command.Name, command.DataType, command.ValueListId, command.IsActive });
        return saved;
    }
}
