using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using FluentValidation;

namespace Erp.Finance.Application.Accounting;

/// <summary>Un rand al exportului modelelor de contare: varianta (cu conditiile si perioada) si o linie a ei.</summary>
public sealed record PostingModelExportRow(string EventType, string ModelName, string JournalCode, int VariantId, int Priority, string VariantName,
    string? RequiredFlags, string? ForbiddenFlags, byte? PartnerKind, string? DocumentType, DateTime ValidFrom, DateTime? ValidTo, bool IsActive,
    int? PreviousVariantId, int? LineNumber, string? Component, string? FilterVatCategory, string? FilterOperationTypeCode, byte? Side, short? Sign,
    string? AccountKey, string? DefaultAccountCode, byte? CopyDimensions, byte? GroupBy, string? DescriptionTemplate);

/// <summary>Contul unei chei pe o grupa de articole a firmei (C2 3.3, macheta c2-05).</summary>
public sealed record ItemGroupAccountDto(int Id, int ItemGroupId, string ItemGroupCode, string ItemGroupName, string AccountKey, int AccountId, string AccountCode,
    string AccountName);

/// <summary>Contul de stoc al unei gestiuni a firmei (C2 3.3, macheta c2-05); IsOverride = prioritar fata de grupa articolului.</summary>
public sealed record WarehouseAccountDto(int Id, int WarehouseId, string WarehouseCode, string WarehouseName, int AccountId, string AccountCode, string AccountName,
    bool IsOverride);

/// <summary>Conturile pe grupe de articole si pe gestiuni prin fin.usp_ItemGroupAccount_*, fin.usp_WarehouseAccount_* (NET-06).</summary>
public interface IGroupAccountStore
{
    Task<IReadOnlyList<ItemGroupAccountDto>> ItemGroupAccountsAsync(int companyId, CancellationToken ct);

    Task SaveItemGroupAccountAsync(int companyId, SaveItemGroupAccount input, int userId, CancellationToken ct);

    Task<IReadOnlyList<WarehouseAccountDto>> WarehouseAccountsAsync(int companyId, CancellationToken ct);

    Task SaveWarehouseAccountAsync(int companyId, SaveWarehouseAccount input, int userId, CancellationToken ct);
}

/// <summary>
/// Conditiile unei variante (macheta c2-03): prioritatea, numele, flagurile cerute si excluse, tipul partenerului, tipul documentului si sfarsitul
/// valabilitatii. Fara EffectiveFrom se modifica pe loc; cu EffectiveFrom (varianta folosita de note) se creeaza o versiune noua de la acea data
/// (C2 3.2 „Versiuni”). Intoarce varianta rezultata.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelManage)]
[Audited("Fin.PostingModel.UpdateVariant")]
public sealed record UpdatePostingVariant(int Id, int Priority, string Name, string? RequiredFlags, string? ForbiddenFlags, byte? PartnerKind, string? DocumentType,
    DateOnly? ValidTo, DateOnly? EffectiveFrom, byte[] RowVersion) : ICommand<CreatedVariant>;

/// <summary>Oprirea sau repornirea unei variante: cea oprita nu mai e incercata la contare; ultima varianta activa nu se opreste (51860).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelManage)]
[Audited("Fin.PostingModel.SetVariantActive")]
public sealed record SetPostingVariantActive(int Id, bool IsActive, byte[] RowVersion) : ICommand<byte[]>;

/// <summary>Stergerea unei variante care nu a produs note si nu are versiune mai noua (51861); altfel se opreste.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelManage)]
[Audited("Fin.PostingModel.DeleteVariant")]
public sealed record DeletePostingVariant(int Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>Exportul Excel al modelelor de contare: fiecare linie a fiecarei variante, cu conditiile si perioada (macheta c2-03).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelView)]
public sealed record ExportPostingModels : IQuery<DownloadedFile>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountView)]
public sealed record GetItemGroupAccounts : IQuery<IReadOnlyList<ItemGroupAccountDto>>;

/// <summary>Contul unei chei (Revenue, Expense, Stock, CostOfSales) pe grupa de articole a firmei; fara cont, atribuirea se sterge.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountManage)]
[Audited("Fin.GlAccount.ItemGroup")]
public sealed record SaveItemGroupAccount(int ItemGroupId, string AccountKey, string? AccountCode) : ICommand<IReadOnlyList<ItemGroupAccountDto>>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountView)]
public sealed record GetWarehouseAccounts : IQuery<IReadOnlyList<WarehouseAccountDto>>;

/// <summary>Contul de stoc al unei gestiuni a firmei; IsOverride = castiga inaintea grupei articolului (357, 354, 8033). Fara cont se sterge.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountManage)]
[Audited("Fin.GlAccount.Warehouse")]
public sealed record SaveWarehouseAccount(int WarehouseId, string? AccountCode, bool IsOverride) : ICommand<IReadOnlyList<WarehouseAccountDto>>;

internal sealed class UpdatePostingVariantValidator : AbstractValidator<UpdatePostingVariant>
{
    public UpdatePostingVariantValidator()
    {
        RuleFor(x => x.Priority).InclusiveBetween(1, 999);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.RequiredFlags).MaximumLength(200);
        RuleFor(x => x.ForbiddenFlags).MaximumLength(200);
        RuleFor(x => x.PartnerKind).InclusiveBetween((byte)1, (byte)4).When(x => x.PartnerKind is not null);
        RuleFor(x => x.DocumentType).MaximumLength(50);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class SaveItemGroupAccountValidator : AbstractValidator<SaveItemGroupAccount>
{
    public static readonly IReadOnlyList<string> Keys = ["Revenue", "Expense", "Stock", "CostOfSales"];

    public SaveItemGroupAccountValidator()
    {
        RuleFor(x => x.ItemGroupId).GreaterThan(0);
        RuleFor(x => x.AccountKey).Must(k => Keys.Contains(k, StringComparer.Ordinal))
            .WithMessage("Pe grupe de articole se setează numai conturile de venit, cheltuială, stoc și cost al vânzărilor.");
        RuleFor(x => x.AccountCode).MaximumLength(20);
    }
}

internal sealed class SaveWarehouseAccountValidator : AbstractValidator<SaveWarehouseAccount>
{
    public SaveWarehouseAccountValidator()
    {
        RuleFor(x => x.WarehouseId).GreaterThan(0);
        RuleFor(x => x.AccountCode).MaximumLength(20);
    }
}

internal static class PostingModelSheet
{
    public const string SheetName = "Modele de contare";

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("event", "Eveniment", true, "FacturaEmisa"), new("model", "Model", true, "Factură de vânzare"), new("journal", "Jurnal", true, "VZ"),
        new("variant", "Varianta", true, "Standard"), new("priority", "Prioritate", true, "90"), new("required", "Flaguri cerute", false, "VatOnCollection"),
        new("forbidden", "Flaguri excluse", false, "ReverseCharge"), new("partnerKind", "Tip partener", false, "1"), new("documentType", "Tip document", false, "Sales.Invoice"),
        new("validFrom", "Valabilă de la", true, "01.01.2026"), new("validTo", "Valabilă până la", false, "31.12.2026"), new("active", "Activă", true, "Da"),
        new("previous", "Înlocuiește varianta", false, "12"), new("line", "Linia", false, "1"), new("component", "Componenta", false, "Total"),
        new("filter", "Filtru", false, "S"), new("side", "Partea", false, "D"), new("sign", "Semn", false, "1"), new("key", "Cheia de cont", false, "PartnerReceivable"),
        new("default", "Cont implicit", false, "4111"), new("groupBy", "Grupare", false, "1"), new("description", "Explicația liniei", false, "{DocumentNumber}"),
    ];
}

internal sealed class PostingModelMaintenanceHandlers(IPostingModelStore store, IGroupAccountStore accounts, ISpreadsheetFiles files, ICurrentContext context,
    IAuditScope audit) :
    ICommandHandler<UpdatePostingVariant, CreatedVariant>, ICommandHandler<SetPostingVariantActive, byte[]>, ICommandHandler<DeletePostingVariant, bool>,
    IQueryHandler<ExportPostingModels, DownloadedFile>, IQueryHandler<GetItemGroupAccounts, IReadOnlyList<ItemGroupAccountDto>>,
    ICommandHandler<SaveItemGroupAccount, IReadOnlyList<ItemGroupAccountDto>>, IQueryHandler<GetWarehouseAccounts, IReadOnlyList<WarehouseAccountDto>>,
    ICommandHandler<SaveWarehouseAccount, IReadOnlyList<WarehouseAccountDto>>
{
    public async Task<CreatedVariant> Handle(UpdatePostingVariant request, CancellationToken cancellationToken)
    {
        var result = await store.UpdateVariantAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PostingModelVariant", result.Id, request);
        return result;
    }

    public async Task<byte[]> Handle(SetPostingVariantActive request, CancellationToken cancellationToken)
    {
        var version = await store.SetVariantActiveAsync(request.Id, request.IsActive, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PostingModelVariant", request.Id, new { request.IsActive });
        return version;
    }

    public async Task<bool> Handle(DeletePostingVariant request, CancellationToken cancellationToken)
    {
        await store.DeleteVariantAsync(request.Id, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PostingModelVariant", request.Id, new { Deleted = true });
        return true;
    }

    public async Task<DownloadedFile> Handle(ExportPostingModels request, CancellationToken cancellationToken)
    {
        var rows = (await store.ExportAsync(cancellationToken).ConfigureAwait(false)).Select(r => (IReadOnlyList<string?>)
        [
            r.EventType, r.ModelName, r.JournalCode, r.VariantName, Text<int>(r.Priority), r.RequiredFlags, r.ForbiddenFlags, Text(r.PartnerKind), r.DocumentType,
            Day(r.ValidFrom), r.ValidTo is { } to ? Day(to) : null, r.IsActive ? "Da" : "Nu", Text(r.PreviousVariantId), Text(r.LineNumber), r.Component,
            string.Join(" ", new[] { r.FilterVatCategory, r.FilterOperationTypeCode }.Where(x => !string.IsNullOrEmpty(x))) is { Length: > 0 } f ? f : null,
            r.Side switch { 1 => "D", 2 => "C", _ => null }, Text(r.Sign), r.AccountKey, r.DefaultAccountCode, Text(r.GroupBy), r.DescriptionTemplate,
        ]).ToList();
        return new DownloadedFile("Modele de contare.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(PostingModelSheet.SheetName, PostingModelSheet.Columns, rows, []));
    }

    public Task<IReadOnlyList<ItemGroupAccountDto>> Handle(GetItemGroupAccounts request, CancellationToken cancellationToken) =>
        accounts.ItemGroupAccountsAsync(context.CompanyId, cancellationToken);

    public async Task<IReadOnlyList<ItemGroupAccountDto>> Handle(SaveItemGroupAccount request, CancellationToken cancellationToken)
    {
        await accounts.SaveItemGroupAccountAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.ItemGroupAccount", request.ItemGroupId, request);
        return await accounts.ItemGroupAccountsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<WarehouseAccountDto>> Handle(GetWarehouseAccounts request, CancellationToken cancellationToken) =>
        accounts.WarehouseAccountsAsync(context.CompanyId, cancellationToken);

    public async Task<IReadOnlyList<WarehouseAccountDto>> Handle(SaveWarehouseAccount request, CancellationToken cancellationToken)
    {
        await accounts.SaveWarehouseAccountAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.WarehouseAccount", request.WarehouseId, request);
        return await accounts.WarehouseAccountsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }

    private static string? Text<T>(T? value) where T : struct, IFormattable => value?.ToString(null, CultureInfo.InvariantCulture);

    private static string Day(DateTime day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
