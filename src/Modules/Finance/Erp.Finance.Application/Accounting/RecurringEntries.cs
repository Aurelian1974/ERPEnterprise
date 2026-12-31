using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using FluentValidation;

namespace Erp.Finance.Application.Accounting;

/// <summary>
/// O linie a sablonului recurent (C2 3.8): suma fixa (AmountRon) sau o fractie Numerator/Denominator din soldul absolut al contului BalanceAccountId
/// la data notei (de exemplu 1/12 din soldul 471). Pentru fractie, AmountRon ramane gol.
/// </summary>
public sealed record RecurringLineInput(int AccountId, byte Side, string? AmountRon = null, int? BalanceAccountId = null, int? Numerator = null,
    int? Denominator = null, int? PartnerId = null, int? EmployeeId = null, int? CostCenterId = null, int? ProjectId = null, int? WarehouseId = null,
    int? SiteId = null, string? Description = null)
{
    public bool IsFormula => BalanceAccountId is not null;
}

/// <summary>Un sablon de nota recurenta (C2 3.8). Periodicity: luni intre doua note (1, 3, 6, 12).</summary>
public sealed record RecurringTemplateDto(int Id, string Name, int JournalId, string JournalCode, byte Periodicity, DateOnly NextDate, DateOnly? EndDate,
    string? Description, IReadOnlyList<RecurringLineInput> Lines, bool IsActive, long? LastEntryId, byte[] RowVersion);

/// <summary>Sabloanele de note recurente prin fin.usp_RecurringEntryTemplate_* (NET-06).</summary>
public interface IRecurringEntryStore
{
    Task<(int Id, byte[] RowVersion)> SaveAsync(int? id, int companyId, string name, int journalId, byte periodicity, DateOnly nextDate, DateOnly? endDate,
        string? description, string lines, byte[]? rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<RecurringTemplateDto>> ListAsync(int companyId, DateOnly? dueOn, CancellationToken ct);

    Task SetActiveAsync(int companyId, int id, bool isActive, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>EntryId gol = perioada a trecut fara ciorna (toate liniile din sold au iesit zero); ultima nota generata ramane neschimbata.</summary>
    Task<bool> AdvanceAsync(int companyId, int id, DateOnly generatedFor, long? entryId, CancellationToken ct);

    /// <summary>Soldul contului (debit - credit) la data data (notele validate), ca baza a liniilor „fractie din sold”.</summary>
    Task<decimal> AccountBalanceAsync(int companyId, int accountId, DateOnly asOf, CancellationToken ct);
}

public static class RecurringLines
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(IReadOnlyList<RecurringLineInput> lines) => JsonSerializer.Serialize(lines, Json);

    public static IReadOnlyList<RecurringLineInput> Parse(string json) => JsonSerializer.Deserialize<List<RecurringLineInput>>(json, Json) ?? [];
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.JournalEntryView)]
public sealed record GetRecurringTemplates : IQuery<IReadOnlyList<RecurringTemplateDto>>;

internal sealed class GetRecurringTemplatesHandler(IRecurringEntryStore store, ICurrentContext context)
    : IQueryHandler<GetRecurringTemplates, IReadOnlyList<RecurringTemplateDto>>
{
    public Task<IReadOnlyList<RecurringTemplateDto>> Handle(GetRecurringTemplates request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, null, cancellationToken);
}

/// <summary>Salveaza un sablon de nota recurenta (C2 3.8): jurnalul, periodicitatea, prima data, data de sfarsit si liniile cu sume fixe.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ManualEntryCreate)]
[Audited("Fin.RecurringEntry.Save")]
public sealed record SaveRecurringTemplate(int? Id, string Name, int JournalId, byte Periodicity, DateOnly NextDate, DateOnly? EndDate, string? Description,
    IReadOnlyList<RecurringLineInput> Lines, byte[]? RowVersion = null) : ICommand<int>;

internal sealed class SaveRecurringTemplateValidator : AbstractValidator<SaveRecurringTemplate>
{
    public SaveRecurringTemplateValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(400);
        RuleFor(x => x.Periodicity).Must(p => p is 1 or 3 or 6 or 12).WithMessage("Periodicitatea e lunară, trimestrială, semestrială sau anuală.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.NextDate).When(x => x.EndDate is not null);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Adăugați cel puțin o linie.")
            .Must(l => l.Count <= 500).WithMessage("Un șablon are cel mult 500 de linii.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Side).InclusiveBetween((byte)1, (byte)2);
            l.RuleFor(x => x.AmountRon).Must(a => Domain.Money.ParseOptional(a) is { } v && v != 0).WithMessage("Suma liniei e diferită de zero.")
                .When(x => !x.IsFormula);
            l.RuleFor(x => x.AmountRon).Null().WithMessage("O linie din sold nu are sumă fixă.").When(x => x.IsFormula);
            l.RuleFor(x => x.Numerator).NotNull().GreaterThan(0).When(x => x.IsFormula);
            l.RuleFor(x => x.Denominator).NotNull().GreaterThan(0).When(x => x.IsFormula);
            l.RuleFor(x => x).Must(x => x.Numerator <= x.Denominator)
                .WithMessage("Fracția din sold e între 0 și 1.").When(x => x.IsFormula && x.Numerator is > 0 && x.Denominator is > 0);
        });
        // Fara linii din sold, totalul se verifica acum; cu linii din sold, echilibrul se vede la ciorna si la validare.
        RuleFor(x => x.Lines).Must(l => l.Where(x => x.Side == 1).Sum(x => Domain.Money.ParseOptional(x.AmountRon) ?? 0)
                == l.Where(x => x.Side == 2).Sum(x => Domain.Money.ParseOptional(x.AmountRon) ?? 0))
            .When(x => x.Lines.All(l => !l.IsFormula))
            .WithMessage("Șablonul nu e echilibrat: totalul debit diferă de totalul credit.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null);
    }
}

internal sealed class SaveRecurringTemplateHandler(IRecurringEntryStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveRecurringTemplate, int>
{
    public async Task<int> Handle(SaveRecurringTemplate request, CancellationToken cancellationToken)
    {
        var (id, _) = await store.SaveAsync(request.Id, context.CompanyId, request.Name.Trim(), request.JournalId, request.Periodicity, request.NextDate,
            request.EndDate, request.Description?.Trim(), RecurringLines.Serialize(request.Lines), request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.RecurringEntryTemplate", id, request with { RowVersion = null });
        return id;
    }
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ManualEntryCreate)]
[Audited("Fin.RecurringEntry.SetActive")]
public sealed record SetRecurringTemplateActive(int Id, bool IsActive, byte[] RowVersion) : ICommand<bool>;

internal sealed class SetRecurringTemplateActiveHandler(IRecurringEntryStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetRecurringTemplateActive, bool>
{
    public async Task<bool> Handle(SetRecurringTemplateActive request, CancellationToken cancellationToken)
    {
        await store.SetActiveAsync(context.CompanyId, request.Id, request.IsActive, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.RecurringEntryTemplate", request.Id, new { request.IsActive });
        return true;
    }
}

/// <summary>
/// Genereaza ciornele scadente ale sabloanelor active pana la data aleasa (implicit azi; C2 3.8): o ciorna pe fiecare perioada ramasa in urma
/// (cel mult 24 pe sablon intr-o rulare), cu justificativul „sablon #Id”. Ciornele se valideaza de om, ca orice nota manuala.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ManualEntryCreate)]
[Audited("Fin.RecurringEntry.Generate")]
public sealed record GenerateRecurringEntries(DateOnly? OnDate = null) : ICommand<int>;

internal sealed class GenerateRecurringEntriesHandler(IRecurringEntryStore store, IJournalEntryStore entries, IPrecisionService precision, ICurrentContext context,
    TimeProvider time)
    : ICommandHandler<GenerateRecurringEntries, int>
{
    public async Task<int> Handle(GenerateRecurringEntries request, CancellationToken cancellationToken)
    {
        var today = Treasury.BusinessDay.Today(time);
        var onDate = request.OnDate ?? today;
        var created = 0;
        foreach (var t in await store.ListAsync(context.CompanyId, onDate, cancellationToken).ConfigureAwait(false))
        {
            var due = t.NextDate;
            for (var i = 0; i < 24 && due <= onDate && (t.EndDate is null || due <= t.EndDate); i++)
            {
                var lines = await BuildLines(t, due, cancellationToken).ConfigureAwait(false);
                long? entryId = null;
                if (lines.Count > 0)
                {
                    entryId = (await entries.SaveDraftAsync(null, context.CompanyId, t.JournalId, today, due, EntrySourceKind.Manual, t.Description ?? t.Name,
                        $"Șablon #{t.Id}", lines, null, context.UserId, cancellationToken).ConfigureAwait(false)).Id;
                }

                if (!await store.AdvanceAsync(context.CompanyId, t.Id, due, entryId, cancellationToken).ConfigureAwait(false))
                {
                    throw new ErpException(ErpErrorKind.Conflict, "FIN_CONCURRENCY_CONFLICT", "Șablonul a fost generat între timp de altcineva.");
                }

                if (entryId is not null)
                {
                    created++;
                }

                due = due == new DateOnly(due.Year, due.Month, DateTime.DaysInMonth(due.Year, due.Month))
                    ? EndOfMonth(due.AddMonths(t.Periodicity)) : due.AddMonths(t.Periodicity);
            }
        }

        return created;
    }

    /// <summary>Liniile ciornei la data scadenta: sumele fixe ca atare, liniile din sold = fractia din soldul absolut al contului la data notei, rotunjita prin politica firmei; liniile cu suma zero se omit.</summary>
    private async Task<List<JournalLineRecord>> BuildLines(RecurringTemplateDto t, DateOnly due, CancellationToken ct)
    {
        var policy = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var lines = new List<JournalLineRecord>();
        foreach (var l in t.Lines)
        {
            var amount = Domain.Money.ParseOptional(l.AmountRon) ?? 0;
            if (l.IsFormula)
            {
                var balance = Math.Abs(await store.AccountBalanceAsync(context.CompanyId, l.BalanceAccountId!.Value, due, ct).ConfigureAwait(false));
                amount = precision.RoundAmount(balance * l.Numerator!.Value / l.Denominator!.Value, policy);
            }

            if (amount != 0)
            {
                lines.Add(new JournalLineRecord(l.AccountId, l.Side, amount, null, null, l.PartnerId, l.EmployeeId, l.CostCenterId, l.ProjectId, l.WarehouseId,
                    l.SiteId, l.Description));
            }
        }

        return lines;
    }

    private static DateOnly EndOfMonth(DateOnly d) => new(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month));
}
