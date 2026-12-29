using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Declarations;

/// <summary>Un termen al calendarului pe firmele grupului (macheta c4-01, C4.7b).</summary>
public sealed record GroupTaxCalendarItemDto(int CompanyId, string CompanyCode, string CompanyName, string FormCode, string FormName, DateOnly PeriodFrom,
    DateOnly PeriodTo, DateOnly DueDate, int? ReturnId, byte? Status, bool NeedsReview, string? AmountDue);

/// <summary>
/// Un document al unui rand din decontul de TVA (C4.7b), cu nota lui, pentru detaliere si pentru explicarea diferentelor P300. EntryId si EntryNumber lipsesc la
/// declaratia vamala scutita si fara taxe, care nu are nota (R211).
/// </summary>
public sealed record TaxRowDocumentDto(long? EntryId, string? EntryNumber, string SourceDocumentType, string DocumentNumber, DateOnly DocumentDate, string? PartnerName,
    string? PartnerFiscalCode, string OperationTypeCode, string BaseRon, string VatRon);

/// <summary>Un document care asteapta in „De contat” redeschiderea lunii (macheta c4-03, C4.7b).</summary>
public sealed record WaitingDocumentDto(long QueueId, string EventType, string? SourceDocumentType, long? SourceDocumentId, string? SourceDocumentNumber,
    DateOnly AccountingDate);

/// <summary>Un cont cu tratament fiscal special (macheta c4-05, C4.7b).</summary>
public sealed record TaxTreatmentAccountDto(int Id, string Code, string Name, byte TaxTreatment, byte[] RowVersion);

/// <summary>Detaliile ecranelor de declaratii (C4.7b) prin fin.usp_TaxCalendar_Group, fin.usp_TaxReturn_RowDocuments, fin.usp_PostingQueue_Waiting, fin.usp_GlAccount_TaxTreatments, _SetTaxTreatment.</summary>
public interface ITaxWorkbenchStore
{
    Task<IReadOnlyList<GroupTaxCalendarItemDto>> GroupCalendarAsync(int userId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<TaxRowDocumentDto>> RowDocumentsAsync(int companyId, int returnId, string rowCode, CancellationToken ct);

    Task<IReadOnlyList<WaitingDocumentDto>> WaitingDocumentsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<TaxTreatmentAccountDto>> TreatmentAccountsAsync(int companyId, CancellationToken ct);

    Task<byte[]> SetTreatmentAsync(int companyId, int accountId, byte treatment, byte[] rowVersion, int userId, CancellationToken ct);
}

/// <summary>Calendarul pe firmele grupului la care utilizatorul are dreptul de consultare a declaratiilor.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetGroupTaxCalendar(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<GroupTaxCalendarItemDto>>;

/// <summary>Calendarul in Excel: al firmei curente sau al firmelor grupului.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record ExportTaxCalendar(DateOnly From, DateOnly To, bool Group) : IQuery<DownloadedFile>;

internal sealed class TaxCalendarRangeValidator : AbstractValidator<GetGroupTaxCalendar>
{
    public TaxCalendarRangeValidator() => RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).Must((x, to) => to.DayNumber - x.From.DayNumber <= 366)
        .WithMessage("Calendarul cuprinde cel mult un an.");
}

internal sealed class ExportTaxCalendarValidator : AbstractValidator<ExportTaxCalendar>
{
    public ExportTaxCalendarValidator() => RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).Must((x, to) => to.DayNumber - x.From.DayNumber <= 366)
        .WithMessage("Calendarul cuprinde cel mult un an.");
}

/// <summary>Documentele unui rand al decontului de TVA (randul intern sau al formularului), cu notele lor.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetTaxReturnRowDocuments(int ReturnId, string RowCode) : IQuery<IReadOnlyList<TaxRowDocumentDto>>;

/// <summary>Documentele perioadei care asteapta redeschiderea lunii in coada „De contat”.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetWaitingTaxDocuments(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<WaitingDocumentDto>>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetTaxTreatmentAccounts : IQuery<IReadOnlyList<TaxTreatmentAccountDto>>;

/// <summary>Schimba tratamentul fiscal al unui cont (1 deductibil, 2 nedeductibil, 3 protocol, 4 neimpozabil, 5 social, 6 sponsorizare).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AccountManage)]
[Audited("Fin.Account.TaxTreatment")]
public sealed record SetAccountTaxTreatment(int AccountId, byte TaxTreatment, byte[] RowVersion) : ICommand<byte[]>;

internal sealed class SetAccountTaxTreatmentValidator : AbstractValidator<SetAccountTaxTreatment>
{
    public SetAccountTaxTreatmentValidator()
    {
        RuleFor(x => x.TaxTreatment).InclusiveBetween((byte)1, (byte)6);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class TaxWorkbenchHandlers(ITaxWorkbenchStore store, ITaxReturnStore returns, ISpreadsheetFiles files, ICurrentContext context, IAuditScope audit) :
    IQueryHandler<GetGroupTaxCalendar, IReadOnlyList<GroupTaxCalendarItemDto>>, IQueryHandler<ExportTaxCalendar, DownloadedFile>,
    IQueryHandler<GetTaxReturnRowDocuments, IReadOnlyList<TaxRowDocumentDto>>, IQueryHandler<GetWaitingTaxDocuments, IReadOnlyList<WaitingDocumentDto>>,
    IQueryHandler<GetTaxTreatmentAccounts, IReadOnlyList<TaxTreatmentAccountDto>>, ICommandHandler<SetAccountTaxTreatment, byte[]>
{
    internal static readonly IReadOnlyList<SpreadsheetColumn> CalendarColumns =
    [
        new("company", "Firma", true, "Firma SRL"), new("form", "Declarația", true, "D300"), new("name", "Denumirea", true, "Decont de TVA"),
        new("from", "Perioada de la", true, "01.11.2026"), new("to", "Perioada până la", true, "30.11.2026"), new("due", "Termen", true, "25.12.2026"),
        new("status", "Starea", true, "Depusă"), new("review", "De verificat", false, "Da"), new("amount", "Suma de plată", false, "1190.00"),
    ];

    public Task<IReadOnlyList<GroupTaxCalendarItemDto>> Handle(GetGroupTaxCalendar request, CancellationToken cancellationToken) =>
        store.GroupCalendarAsync(context.UserId, request.From, request.To, cancellationToken);

    public async Task<DownloadedFile> Handle(ExportTaxCalendar request, CancellationToken cancellationToken)
    {
        IReadOnlyList<GroupTaxCalendarItemDto> items = request.Group
            ? await store.GroupCalendarAsync(context.UserId, request.From, request.To, cancellationToken).ConfigureAwait(false)
            : (await returns.CalendarAsync(context.CompanyId, request.From, request.To, cancellationToken).ConfigureAwait(false))
                .Select(i => new GroupTaxCalendarItemDto(context.CompanyId, string.Empty, string.Empty, i.FormCode, i.FormName, i.PeriodFrom, i.PeriodTo, i.DueDate,
                    i.ReturnId, i.Status, i.NeedsReview, i.AmountDue)).ToList();
        static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        var rows = items.Select(i => (IReadOnlyList<string?>)
        [
            i.CompanyName, i.FormCode, i.FormName, Day(i.PeriodFrom), Day(i.PeriodTo), Day(i.DueDate), StatusText(i.Status), i.NeedsReview ? "Da" : null, i.AmountDue,
        ]).ToList();
        return new DownloadedFile($"Calendar declaratii {request.From:yyyy-MM-dd} - {request.To:yyyy-MM-dd}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", files.Write("Calendar", CalendarColumns, rows, []));
    }

    public Task<IReadOnlyList<TaxRowDocumentDto>> Handle(GetTaxReturnRowDocuments request, CancellationToken cancellationToken) =>
        store.RowDocumentsAsync(context.CompanyId, request.ReturnId, request.RowCode, cancellationToken);

    public Task<IReadOnlyList<WaitingDocumentDto>> Handle(GetWaitingTaxDocuments request, CancellationToken cancellationToken) =>
        store.WaitingDocumentsAsync(context.CompanyId, request.From, request.To, cancellationToken);

    public Task<IReadOnlyList<TaxTreatmentAccountDto>> Handle(GetTaxTreatmentAccounts request, CancellationToken cancellationToken) =>
        store.TreatmentAccountsAsync(context.CompanyId, cancellationToken);

    public async Task<byte[]> Handle(SetAccountTaxTreatment request, CancellationToken cancellationToken)
    {
        var version = await store.SetTreatmentAsync(context.CompanyId, request.AccountId, request.TaxTreatment, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.GlAccount", request.AccountId, new { request.TaxTreatment });
        return version;
    }

    /// <summary>Starea declaratiei in foaia Excel (aceleasi stari ca ecranul).</summary>
    internal static string StatusText(byte? status) => status switch
    {
        null => "Necalculată",
        1 => "Ciornă",
        2 => "Verificată",
        3 => "Generată",
        4 => "Depusă",
        _ => "Înlocuită",
    };
}
