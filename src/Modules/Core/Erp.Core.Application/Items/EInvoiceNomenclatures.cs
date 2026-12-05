using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Items;

// Nomenclatoarele e-Factura ale Nucleului (02.03 Vanzari V5 3.7, 3.8; pasul V5.5): calendarul sarbatorilor legale, codurile de unitate UN/ECE
// acceptate de EN 16931 si vocabularul CPV, cu codul CPV pe articol.

public sealed record PublicHolidayDto(DateOnly HolidayDate, string Name);

public sealed record UneceUnitDto(string Code, string? Name, bool IsCommon);

public sealed record CpvCodeDto(string Code, byte Level, string NameRo, string NameEn);

public static class EInvoiceNomenclatureCodes
{
    public const string UneceUnitInvalid = "CORE_UNECE_UNIT_INVALID";
    public const string CpvInvalid = "CORE_CPV_CODE_INVALID";
}

public interface IEInvoiceNomenclatureStore
{
    Task<IReadOnlyList<PublicHolidayDto>> ListHolidaysAsync(DateOnly from, DateOnly to, CancellationToken ct);

    Task SaveHolidayAsync(DateOnly date, string name, int userId, CancellationToken ct);

    Task DeleteHolidayAsync(DateOnly date, CancellationToken ct);

    Task<IReadOnlyList<UneceUnitDto>> SearchUnitsAsync(string? query, bool onlyCommon, int top, CancellationToken ct);

    Task<IReadOnlyList<CpvCodeDto>> SearchCpvAsync(string? query, int top, CancellationToken ct);

    Task SetItemCpvAsync(int itemId, string? cpvCode, int userId, CancellationToken ct);
}

/// <summary>Sarbatorile legale ale unui an (Configurare › Sărbători legale).</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record ListPublicHolidays(short Year) : IQuery<IReadOnlyList<PublicHolidayDto>>;

/// <summary>Adauga sau redenumeste o sarbatoare legala (de exemplu o zi libera declarata prin hotarare de guvern).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.NomenclatureManage)]
[Audited("Core.PublicHoliday.Save")]
public sealed record SavePublicHoliday(DateOnly HolidayDate, string Name) : ICommand<int>;

[Module("Core")]
[RequiresPermission(CorePermissions.NomenclatureManage)]
[Audited("Core.PublicHoliday.Delete")]
public sealed record DeletePublicHoliday(DateOnly HolidayDate) : ICommand<int>;

/// <summary>Codurile UN/ECE dupa cod sau denumire (lista de alegere a UM-urilor).</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record SearchUneceUnits(string? Query, bool OnlyCommon = false, int Top = 50) : IQuery<IReadOnlyList<UneceUnitDto>>;

/// <summary>Codurile CPV dupa cod sau denumire.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record SearchCpvCodes(string? Query, int Top = 50) : IQuery<IReadOnlyList<CpvCodeDto>>;

/// <summary>Codul CPV al articolului (gol = fara); doar coduri active (50060).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.Item.SetCpvCode")]
public sealed record SetItemCpvCode(int ItemId, string? CpvCode) : ICommand<int>;

internal sealed class ListPublicHolidaysHandler(IEInvoiceNomenclatureStore store) : IQueryHandler<ListPublicHolidays, IReadOnlyList<PublicHolidayDto>>
{
    public Task<IReadOnlyList<PublicHolidayDto>> Handle(ListPublicHolidays request, CancellationToken cancellationToken) =>
        store.ListHolidaysAsync(new DateOnly(request.Year, 1, 1), new DateOnly(request.Year, 12, 31), cancellationToken);
}

internal sealed class ListPublicHolidaysValidator : AbstractValidator<ListPublicHolidays>
{
    public ListPublicHolidaysValidator() =>
        RuleFor(x => x.Year).InclusiveBetween((short)2000, (short)2100).WithMessage("Anul este între 2000 și 2100.");
}

internal sealed class SavePublicHolidayValidator : AbstractValidator<SavePublicHoliday>
{
    public SavePublicHolidayValidator()
    {
        RuleFor(x => x.HolidayDate).InclusiveBetween(new DateOnly(2000, 1, 1), new DateOnly(2100, 12, 31)).WithMessage("Data este între 2000 și 2100.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).WithMessage("Denumirea sărbătorii este obligatorie (cel mult 150 de caractere).");
    }
}

internal sealed class SavePublicHolidayHandler(IEInvoiceNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SavePublicHoliday, int>
{
    public async Task<int> Handle(SavePublicHoliday request, CancellationToken cancellationToken)
    {
        await store.SaveHolidayAsync(request.HolidayDate, request.Name.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.PublicHoliday", null, new { request.HolidayDate, Name = request.Name.Trim() });
        return 1;
    }
}

internal sealed class DeletePublicHolidayHandler(IEInvoiceNomenclatureStore store, IAuditScope audit) : ICommandHandler<DeletePublicHoliday, int>
{
    public async Task<int> Handle(DeletePublicHoliday request, CancellationToken cancellationToken)
    {
        await store.DeleteHolidayAsync(request.HolidayDate, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.PublicHoliday", null, new { request.HolidayDate, Deleted = true });
        return 1;
    }
}

internal sealed class SearchUneceUnitsHandler(IEInvoiceNomenclatureStore store) : IQueryHandler<SearchUneceUnits, IReadOnlyList<UneceUnitDto>>
{
    public Task<IReadOnlyList<UneceUnitDto>> Handle(SearchUneceUnits request, CancellationToken cancellationToken) =>
        store.SearchUnitsAsync(string.IsNullOrWhiteSpace(request.Query) ? null : request.Query.Trim(), request.OnlyCommon, Math.Clamp(request.Top, 1, 500),
            cancellationToken);
}

internal sealed class SearchCpvCodesHandler(IEInvoiceNomenclatureStore store) : IQueryHandler<SearchCpvCodes, IReadOnlyList<CpvCodeDto>>
{
    public Task<IReadOnlyList<CpvCodeDto>> Handle(SearchCpvCodes request, CancellationToken cancellationToken) =>
        store.SearchCpvAsync(string.IsNullOrWhiteSpace(request.Query) ? null : request.Query.Trim(), Math.Clamp(request.Top, 1, 500), cancellationToken);
}

internal sealed class SetItemCpvCodeValidator : AbstractValidator<SetItemCpvCode>
{
    public SetItemCpvCodeValidator() =>
        RuleFor(x => x.CpvCode).Matches(@"^\d{8}-\d$").When(x => !string.IsNullOrWhiteSpace(x.CpvCode))
            .WithMessage("Codul CPV are forma 12345678-9.");
}

internal sealed class SetItemCpvCodeHandler(IEInvoiceNomenclatureStore store, IOwnerAccess owners, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetItemCpvCode, int>
{
    public async Task<int> Handle(SetItemCpvCode request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Item, request.ItemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        var code = string.IsNullOrWhiteSpace(request.CpvCode) ? null : request.CpvCode.Trim();
        await store.SetItemCpvAsync(request.ItemId, code, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.Item", request.ItemId, new { CpvCode = code });
        return 1;
    }
}
