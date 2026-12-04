using System.Globalization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using FluentValidation;
using MediatR;

namespace Erp.Sales.Application.BillingPlans;

// Vanzari V5.2 (02.03, V5 3.6, 4.1): planurile de facturare recurenta (seria PR) cu liniile nestocabile, frecventa, ziua si modul facturarii (in avans sau la
// sfarsitul perioadei), indexarea si validarea automata; facturile FV-REC create zilnic (BillingPlansDue, 06:00), o singura factura pe perioada (52540).

public enum BillingPlanStatus : byte
{
    Draft = 1,
    Active = 3,
    Closed = 4,
    Suspended = 5,
}

public enum BillingFrequency : byte
{
    Monthly = 1,
    Quarterly = 2,
    Yearly = 3,
    EveryNMonths = 4,
}

public sealed record BillingPlanRow(long Id, string? Number, int PartnerId, string PartnerName, string? ContractRef, string CurrencyCode, BillingFrequency Frequency,
    byte IntervalCount, DateOnly StartDate, DateOnly? EndDate, DateOnly? NextBillingDate, BillingPlanStatus Status, decimal PeriodAmount, bool AutoValidate);

public sealed record BillingPlanHeaderDto(long Id, string? Number, int PartnerId, string PartnerName, string? ContractRef, string CurrencyCode,
    BillingFrequency Frequency, byte IntervalCount, byte BillingDay, byte BillingMode, DateOnly StartDate, DateOnly? EndDate, DateOnly? NextPeriodStart,
    DateOnly? NextBillingDate, DateOnly? LastBilledPeriodEnd, byte Indexation, decimal? IndexationPct, DateOnly? NextIndexationDate, bool AutoValidate,
    short? PaymentTermDays, int? PaymentMethodId, int? CostCenterId, int? ProjectId, string? Notes, string? SuspendReason, BillingPlanStatus Status,
    DateTime CreatedAt, byte[] RowVersion);

public sealed record BillingPlanLineDto(long Id, short LineNo, int? ItemVariantId, string? VariantCode, string? VariantName, string? LineText, int UomId,
    string UomCode, decimal Qty, decimal UnitPrice, int VatRateId, DateOnly? ValidFrom, DateOnly? ValidTo, int? CostCenterId, int? ProjectId);

public sealed record BillingPlanIndexationDto(DateOnly EffectiveFrom, decimal Pct, byte Source, decimal AmountBefore, decimal AmountAfter, DateTime CreatedAt);

public sealed record BillingPlanInvoiceDto(long InvoiceId, string? Number, DateOnly DocDate, DateOnly PeriodFrom, DateOnly PeriodTo, decimal TotalAmount,
    SalesInvoiceStatus Status);

public sealed record BillingPlanDetail(BillingPlanHeaderDto Header, IReadOnlyList<BillingPlanLineDto> Lines, IReadOnlyList<BillingPlanIndexationDto> Indexations,
    IReadOnlyList<BillingPlanInvoiceDto> Invoices);

/// <summary>Linia planului: articol nestocabil sau text de serviciu ({perioada} se inlocuieste cu perioada facturata), UM (implicit a articolului), pret si cota.</summary>
public sealed record BillingPlanLineInput(long? Id, int? ItemVariantId, string? LineText, int? UomId, decimal Qty, decimal UnitPrice, int VatRateId,
    DateOnly? ValidFrom, DateOnly? ValidTo, int? CostCenterId, int? ProjectId);

/// <summary>Programarea planului dupa o factura sau o schimbare de stare (ce scrie aplicatia).</summary>
public sealed record BillingPlanSchedule(BillingPlanStatus Status, DateOnly? NextPeriodStart, DateOnly? NextBillingDate, DateOnly? LastBilledPeriodEnd,
    DateOnly? NextIndexationDate, string? SuspendReason, DocumentNumber? Number);

/// <summary>Accesul la date al planurilor (sales.usp_BillingPlan_*).</summary>
public interface IBillingPlanStore
{
    Task<IReadOnlyList<BillingPlanRow>> ListAsync(int companyId, BillingPlanStatus? status, int? partnerId, string? search, CancellationToken ct);

    Task<BillingPlanDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Ciorna sau planul activ: antetul si liniile (cele scoase, deja facturate, se incheie la ultima perioada facturata). Articol stocabil: 52541.</summary>
    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, SaveBillingPlan plan, int userId, CancellationToken ct);

    Task<byte[]> SetScheduleAsync(int companyId, long id, BillingPlanSchedule schedule, byte[]? rowVersion, int userId, CancellationToken ct);

    /// <summary>Indexarea: preturile liniilor × (1 + procent), rotunjite la 4 zecimale, cu randul de istoric.</summary>
    Task<byte[]> IndexAsync(int companyId, long id, DateOnly effectiveFrom, decimal pct, byte source, int userId, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Planurile active cu data urmatoare pana la ziua data.</summary>
    Task<IReadOnlyList<long>> DueAsync(int companyId, DateOnly onDate, CancellationToken ct);
}

/// <summary>Calendarul planului (V5 3.6): perioadele consecutive de la data de start, data facturarii fiecareia si textul perioadei.</summary>
public static class BillingCalendar
{
    public static int Months(BillingFrequency frequency, byte intervalCount) => frequency switch
    {
        BillingFrequency.Monthly => 1,
        BillingFrequency.Quarterly => 3,
        BillingFrequency.Yearly => 12,
        _ => Math.Max((int)intervalCount, 1),
    };

    /// <summary>Sfarsitul perioadei care incepe la data data, taiat la sfarsitul planului.</summary>
    public static DateOnly PeriodEnd(DateOnly start, int months, DateOnly? planEnd)
    {
        var end = start.AddMonths(months).AddDays(-1);
        return planEnd is { } e && e < end ? e : end;
    }

    /// <summary>
    /// Data facturarii perioadei: in avans (1), in luna inceputului perioadei; la sfarsit (2), in luna de dupa sfarsitul ei; ziua planului (0 = ultima zi a
    /// lunii) taiata la lungimea lunii. La sfarsit, factura nu se emite inainte de sfarsitul perioadei.
    /// </summary>
    public static DateOnly BillingDate(DateOnly periodStart, DateOnly periodEnd, byte mode, byte day)
    {
        var anchor = mode == 1 ? periodStart : periodEnd.AddDays(1);
        var last = DateTime.DaysInMonth(anchor.Year, anchor.Month);
        var date = new DateOnly(anchor.Year, anchor.Month, day == 0 ? last : Math.Min((int)day, last));
        return mode == 2 && date <= periodEnd ? periodEnd.AddDays(1) : date;
    }

    public static string PeriodText(DateOnly from, DateOnly to) =>
        string.Create(CultureInfo.InvariantCulture, $"{from:dd.MM.yyyy} – {to:dd.MM.yyyy}");

    /// <summary>Textul liniei cu {perioada} inlocuit; fara text, gol (linia arata denumirea articolului).</summary>
    public static string? LineText(string? template, DateOnly from, DateOnly to) =>
        string.IsNullOrWhiteSpace(template) ? null : template.Replace("{perioada}", PeriodText(from, to), StringComparison.OrdinalIgnoreCase).Trim();

    /// <summary>Data facturarii perioadei care incepe la data data, sau null daca perioada incepe dupa sfarsitul planului.</summary>
    public static DateOnly? NextBilling(BillingPlanHeaderDto plan, DateOnly periodStart)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.EndDate is { } end && periodStart > end)
        {
            return null;
        }

        var periodEnd = PeriodEnd(periodStart, Months(plan.Frequency, plan.IntervalCount), plan.EndDate);
        return BillingDate(periodStart, periodEnd, plan.BillingMode, plan.BillingDay);
    }
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetBillingPlans(BillingPlanStatus? Status = null, int? PartnerId = null, string? Search = null) : IQuery<IReadOnlyList<BillingPlanRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetBillingPlan(long Id) : IQuery<BillingPlanDetail>;

/// <summary>Salveaza planul (ciorna, activ sau suspendat): clientul, contractul, moneda, frecventa, ziua, modul, perioada, indexarea, validarea automata, liniile.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Save")]
public sealed record SaveBillingPlan(long? Id, int PartnerId, string? ContractRef, string CurrencyCode, BillingFrequency Frequency, byte IntervalCount,
    byte BillingDay, byte BillingMode, DateOnly StartDate, DateOnly? EndDate, byte Indexation, decimal? IndexationPct, bool AutoValidate, short? PaymentTermDays,
    int? PaymentMethodId, int? CostCenterId, int? ProjectId, string? Notes, IReadOnlyList<BillingPlanLineInput> Lines, byte[]? RowVersion)
    : ICommand<SalesDocumentSaved>;

/// <summary>Activeaza ciorna (numarul PR si prima perioada) sau reia planul suspendat (de la prima perioada cu data facturarii de azi incolo).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Activate")]
public sealed record ActivateBillingPlan(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Suspend")]
public sealed record SuspendBillingPlan(long Id, string Reason, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Close")]
public sealed record CloseBillingPlan(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Indexarea manuala sau dupa IPC (introdus anual): procentul aplicat preturilor liniilor de la data data.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Index")]
public sealed record IndexBillingPlan(long Id, decimal Pct, DateOnly EffectiveFrom, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Delete")]
public sealed record DeleteBillingPlan(long Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>Planurile active cu factura de emis pana la data data (BillingPlansDue).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
public sealed record GetDueBillingPlans(DateOnly OnDate) : IQuery<IReadOnlyList<long>>;

/// <summary>O factura creata de plan, in ciorna, de validat daca planul cere validarea automata.</summary>
public sealed record BillingPlanInvoiceCreated(long InvoiceId, byte[] RowVersion, DateOnly PeriodFrom, DateOnly PeriodTo, bool AutoValidate);

/// <summary>
/// Facturile planului pentru perioadele cu data facturarii pana la ziua data (V5 3.6): cate o ciorna FV-REC pe perioada (52540 la a doua), cu liniile valabile
/// in perioada si {perioada} inlocuit, datata cu ziua rularii; indexarea cu procent fix la aniversare; planul trece la perioada urmatoare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Run")]
public sealed record RunBillingPlan(long Id, DateOnly OnDate) : ICommand<IReadOnlyList<BillingPlanInvoiceCreated>>;

public sealed class SaveBillingPlanValidator : AbstractValidator<SaveBillingPlan>
{
    public SaveBillingPlanValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Frequency).IsInEnum();
        RuleFor(x => x.IntervalCount).InclusiveBetween((byte)1, (byte)60);
        RuleFor(x => x.BillingDay).InclusiveBetween((byte)0, (byte)28).WithMessage("Ziua facturării este între 1 și 28, sau 0 pentru ultima zi a lunii.");
        RuleFor(x => x.BillingMode).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.Indexation).InclusiveBetween((byte)0, (byte)2).WithMessage("Indexarea este fără, cu procent fix anual sau după IPC.");
        RuleFor(x => x.IndexationPct).NotNull().GreaterThan(-100m).When(x => x.Indexation == 1).WithMessage("Indexarea fixă cere procentul anual.");
        RuleFor(x => x).Must(x => x.EndDate is null || x.EndDate >= x.StartDate).WithMessage("Sfârșitul planului nu poate fi înaintea începutului.");
        RuleFor(x => x.ContractRef).MaximumLength(50);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Planul are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m);
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m);
            l.RuleFor(x => x.LineText).MaximumLength(300);
            l.RuleFor(x => x).Must(x => x.ItemVariantId is not null || (!string.IsNullOrWhiteSpace(x.LineText) && x.UomId is not null))
                .WithMessage("Linia are un articol sau textul serviciului cu unitatea de măsură.");
            l.RuleFor(x => x).Must(x => x.ValidTo is null || x.ValidFrom is null || x.ValidTo >= x.ValidFrom).WithMessage("Valabilitatea liniei e inversată.");
        });
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class SuspendBillingPlanValidator : AbstractValidator<SuspendBillingPlan>
{
    public SuspendBillingPlanValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(300).WithMessage("Suspendarea cere motivul.");
}

public sealed class IndexBillingPlanValidator : AbstractValidator<IndexBillingPlan>
{
    public IndexBillingPlanValidator() => RuleFor(x => x.Pct).GreaterThan(-100m).NotEqual(0m).WithMessage("Procentul indexării e nenul și peste -100 %.");
}

internal static class BillingPlanErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Planul de facturare nu există în firmă.");

    public static ErpException State(string message) => new(ErpErrorKind.Conflict, "SALES_BILLING_PLAN_STATE", message);
}

internal sealed class GetBillingPlansHandler(IBillingPlanStore store, ICurrentContext context) : IQueryHandler<GetBillingPlans, IReadOnlyList<BillingPlanRow>>
{
    public Task<IReadOnlyList<BillingPlanRow>> Handle(GetBillingPlans request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.PartnerId, string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            cancellationToken);
}

internal sealed class GetBillingPlanHandler(IBillingPlanStore store, ICurrentContext context) : IQueryHandler<GetBillingPlan, BillingPlanDetail>
{
    public async Task<BillingPlanDetail> Handle(GetBillingPlan request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
}

internal sealed class GetDueBillingPlansHandler(IBillingPlanStore store, ICurrentContext context) : IQueryHandler<GetDueBillingPlans, IReadOnlyList<long>>
{
    public Task<IReadOnlyList<long>> Handle(GetDueBillingPlans request, CancellationToken cancellationToken) =>
        store.DueAsync(context.CompanyId, request.OnDate, cancellationToken);
}

internal sealed class SaveBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveBillingPlan request, CancellationToken cancellationToken)
    {
        if (request.Id is { } id)
        {
            var plan = await store.GetAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
            if (plan.Header.Status == BillingPlanStatus.Closed)
            {
                throw BillingPlanErrors.State("Planul încheiat nu se mai modifică.");
            }

            if (plan.Header.Status != BillingPlanStatus.Draft && (plan.Header.PartnerId != request.PartnerId || plan.Header.CurrencyCode != request.CurrencyCode.ToUpperInvariant()))
            {
                throw BillingPlanErrors.State("Clientul și moneda planului activat nu se schimbă; încheiați planul și creați altul.");
            }
        }

        var clean = request with
        {
            CurrencyCode = request.CurrencyCode.Trim().ToUpperInvariant(), ContractRef = Trim(request.ContractRef), Notes = Trim(request.Notes),
            Lines = [.. request.Lines.Select(l => l with { LineText = Trim(l.LineText) })],
        };
        var (planId, rowVersion) = await store.SaveAsync(context.CompanyId, clean, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", planId, new { request.PartnerId, request.Frequency, Lines = request.Lines.Count });
        return new SalesDocumentSaved(planId, rowVersion, []);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed class ActivateBillingPlanHandler(IBillingPlanStore store, INumberSeriesService numbers, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<ActivateBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ActivateBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var h = plan.Header;
        BillingPlanSchedule schedule;
        if (h.Status == BillingPlanStatus.Draft)
        {
            var number = await numbers.NextAsync(context.CompanyId, SalesDocumentTypes.BillingPlan, h.StartDate, cancellationToken,
                choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false);
            schedule = new BillingPlanSchedule(BillingPlanStatus.Active, h.StartDate, BillingCalendar.NextBilling(h, h.StartDate), null,
                h.Indexation == 0 ? null : h.StartDate.AddMonths(12), null, number);
        }
        else if (h.Status == BillingPlanStatus.Suspended)
        {
            // Perioadele cu data facturarii in timpul suspendarii nu se mai factureaza (decizie: nicio factura retroactiva fara cererea operatorului).
            var today = SalesDays.Today(time);
            var start = h.NextPeriodStart ?? h.StartDate;
            var months = BillingCalendar.Months(h.Frequency, h.IntervalCount);
            while (BillingCalendar.NextBilling(h, start) is { } billing && billing < today)
            {
                start = start.AddMonths(months);
            }

            schedule = new BillingPlanSchedule(BillingPlanStatus.Active, start, BillingCalendar.NextBilling(h, start), h.LastBilledPeriodEnd, h.NextIndexationDate,
                null, null);
        }
        else
        {
            throw BillingPlanErrors.State("Se activează doar planul în ciornă sau suspendat.");
        }

        var rowVersion = await store.SetScheduleAsync(context.CompanyId, h.Id, schedule, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", h.Id, new { Activated = true, schedule.Number?.Formatted, schedule.NextBillingDate });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class SuspendBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SuspendBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SuspendBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var h = plan.Header;
        if (h.Status != BillingPlanStatus.Active)
        {
            throw BillingPlanErrors.State("Se suspendă doar planul activ.");
        }

        var rowVersion = await store.SetScheduleAsync(context.CompanyId, h.Id, new BillingPlanSchedule(BillingPlanStatus.Suspended, h.NextPeriodStart,
            h.NextBillingDate, h.LastBilledPeriodEnd, h.NextIndexationDate, request.Reason.Trim(), null), request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", h.Id, new { Suspended = request.Reason });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class CloseBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<CloseBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CloseBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var h = plan.Header;
        if (h.Status is not (BillingPlanStatus.Active or BillingPlanStatus.Suspended))
        {
            throw BillingPlanErrors.State("Se încheie doar planul activ sau suspendat; ciorna se șterge.");
        }

        var rowVersion = await store.SetScheduleAsync(context.CompanyId, h.Id, new BillingPlanSchedule(BillingPlanStatus.Closed, h.NextPeriodStart, null,
            h.LastBilledPeriodEnd, null, h.SuspendReason, null), request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", h.Id, new { Closed = true });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class IndexBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<IndexBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(IndexBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        if (plan.Header.Status == BillingPlanStatus.Closed)
        {
            throw BillingPlanErrors.State("Planul încheiat nu se mai indexează.");
        }

        if (!plan.Header.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CONCURRENCY_CONFLICT", "Planul a fost schimbat de alt utilizator; reîncărcați datele.");
        }

        var source = plan.Header.Indexation == 2 ? (byte)2 : (byte)3;
        var rowVersion = await store.IndexAsync(context.CompanyId, request.Id, request.EffectiveFrom, request.Pct, source, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", request.Id, new { Indexed = request.Pct, request.EffectiveFrom });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}

internal sealed class DeleteBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DeleteBillingPlan, bool>
{
    public async Task<bool> Handle(DeleteBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        if (plan.Header.Status != BillingPlanStatus.Draft)
        {
            throw BillingPlanErrors.State("Se șterge doar ciorna planului; planul activ se încheie.");
        }

        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class RunBillingPlanHandler(IBillingPlanStore store, IInvoiceStore invoices, InvoiceBuilder builder, ITransactionTypeService transactions,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<RunBillingPlan, IReadOnlyList<BillingPlanInvoiceCreated>>
{
    private const int MaxPeriodsPerRun = 36;

    public async Task<IReadOnlyList<BillingPlanInvoiceCreated>> Handle(RunBillingPlan request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var plan = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var created = new List<BillingPlanInvoiceCreated>();
        if (plan.Header.Status != BillingPlanStatus.Active)
        {
            return created;
        }

        var transaction = await InvoiceTransactions.ChooseAsync(transactions, companyId, InvoiceBuilder.FromBillingPlanBehavior, null, cancellationToken)
            .ConfigureAwait(false);
        var rowVersion = plan.Header.RowVersion;
        for (var i = 0; i < MaxPeriodsPerRun; i++)
        {
            var h = plan.Header;
            if (h.NextPeriodStart is not { } start || h.NextBillingDate is not { } billing || billing > request.OnDate)
            {
                break;
            }

            var months = BillingCalendar.Months(h.Frequency, h.IntervalCount);
            var end = BillingCalendar.PeriodEnd(start, months, h.EndDate);
            if (h.Indexation == 1 && h.NextIndexationDate is { } anniversary && anniversary <= start && h.IndexationPct is { } pct && pct != 0m)
            {
                rowVersion = await store.IndexAsync(companyId, h.Id, anniversary, pct, 1, context.UserId, cancellationToken).ConfigureAwait(false);
                rowVersion = await store.SetScheduleAsync(companyId, h.Id, new BillingPlanSchedule(h.Status, h.NextPeriodStart, h.NextBillingDate,
                    h.LastBilledPeriodEnd, anniversary.AddMonths(12), h.SuspendReason, null), rowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
                plan = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
                h = plan.Header;
            }

            var lines = plan.Lines.Where(l => (l.ValidFrom is null || l.ValidFrom <= end) && (l.ValidTo is null || l.ValidTo >= start)).ToList();
            if (lines.Count > 0)
            {
                created.Add(await InvoiceAsync(plan, lines, transaction, start, end, request.OnDate, cancellationToken).ConfigureAwait(false));
            }

            var next = end.AddDays(1);
            rowVersion = await store.SetScheduleAsync(companyId, h.Id, new BillingPlanSchedule(h.Status, next, BillingCalendar.NextBilling(h, next), end,
                h.NextIndexationDate, h.SuspendReason, null), rowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
            plan = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        }

        audit.Describe("Sales.BillingPlan", request.Id, new { Run = request.OnDate, Invoices = created.Select(c => c.InvoiceId) });
        return created;
    }

    private async Task<BillingPlanInvoiceCreated> InvoiceAsync(BillingPlanDetail plan, IReadOnlyList<BillingPlanLineDto> lines, TransactionTypeDto transaction,
        DateOnly start, DateOnly end, DateOnly docDate, CancellationToken ct)
    {
        var h = plan.Header;
        var ctx = await invoices.GetContextAsync(context.CompanyId, h.PartnerId, docDate, [.. lines.Where(l => l.ItemVariantId is not null).Select(l => l.ItemVariantId!.Value)],
            null, ct).ConfigureAwait(false);
        if (ctx.Items.FirstOrDefault(i => i.IsStockable) is { } stock)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_BILLING_PLAN_STOCK_ITEM", $"Planul {h.Number} are articolul stocabil {stock.ItemVariantId}.");
        }

        var invoiceLines = new List<InvoiceLineSave>();
        foreach (var l in lines)
        {
            var rate = ctx.VatRates.FirstOrDefault(r => r.Id == l.VatRateId) ?? throw SalesErrors.InvalidReference($"Linia {l.LineNo} a planului are o cotă necunoscută.");
            var net = InvoiceCalculator.Money(l.Qty * l.UnitPrice);
            invoiceLines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.BillingPlan, null, null, l.ItemVariantId, BillingCalendar.LineText(l.LineText, start, end),
                l.UomId, l.Qty, l.Qty, null, l.UnitPrice, 0m, rate.Id, rate.Percent, "S", null, net, InvoiceCalculator.Money(net * rate.Percent / 100m), 0m, 0m,
                null, null, null, null, null, null, BillingPlanLineId: l.Id));
        }

        var draft = new InvoiceDraft(null, transaction, SalesInvoiceKind.Recurring, docDate, h.PartnerId, h.CurrencyCode, h.PaymentTermDays, h.PaymentMethodId, null,
            null, h.ContractRef, null, h.Notes, null, null, null, invoiceLines, null, BillingPlanId: h.Id, BillingPeriodFrom: start, BillingPeriodTo: end,
            CostCenterId: h.CostCenterId, ProjectId: h.ProjectId);
        var save = await builder.ComposeAsync(draft, ct).ConfigureAwait(false);
        var written = await invoices.SaveAsync(context.CompanyId, save, context.UserId, ct).ConfigureAwait(false);
        return new BillingPlanInvoiceCreated(written.Id, written.RowVersion, start, end, h.AutoValidate);
    }
}

/// <summary>Rezultatul unei rulari a planurilor scadente.</summary>
public sealed record BillingRunSummary(int Plans, int Invoices, int Validated, IReadOnlyList<string> Errors);

/// <summary>
/// Rularea planurilor scadente (BillingPlansDue, V5 3.6): fiecare plan in tranzactia lui (RunBillingPlan), apoi validarea fiecarei facturi a planurilor cu
/// validare automata, tot in tranzactia ei; o eroare nu opreste restul (factura nevalidata ramane ciorna, de verificat). Folosita de job si de ecran.
/// </summary>
public sealed class BillingPlansRunner(ISender sender)
{
    public async Task<BillingRunSummary> RunDueAsync(DateOnly onDate, CancellationToken ct)
    {
        var plans = await sender.Send(new GetDueBillingPlans(onDate), ct).ConfigureAwait(false);
        var (invoices, validated) = (0, 0);
        var errors = new List<string>();
        foreach (var planId in plans)
        {
            IReadOnlyList<BillingPlanInvoiceCreated> created;
            try
            {
                created = await sender.Send(new RunBillingPlan(planId, onDate), ct).ConfigureAwait(false);
            }
            catch (ErpException ex)
            {
                errors.Add($"Planul {planId}: {ex.Message}");
                continue;
            }

            invoices += created.Count;
            foreach (var invoice in created.Where(c => c.AutoValidate))
            {
                try
                {
                    await sender.Send(new ValidateInvoice(invoice.InvoiceId, invoice.RowVersion), ct).ConfigureAwait(false);
                    validated++;
                }
                catch (ErpException ex)
                {
                    errors.Add($"Planul {planId}, factura {invoice.InvoiceId} ({BillingCalendar.PeriodText(invoice.PeriodFrom, invoice.PeriodTo)}) a rămas ciornă: {ex.Message}");
                }
            }
        }

        return new BillingRunSummary(plans.Count, invoices, validated, errors);
    }
}
