using Erp.Core.Contracts;

namespace Erp.Finance.Application.Declarations;

/// <summary>
/// Termenele fiscale nedepuse (C4 3.7, 02.01 4.7): cu cel mult 5 zile lucratoare inainte de termen si, dupa termen, pentru o declaratie care nu e depusa,
/// Contabilul sef primeste o notificare (Administratorul, fara niciun Contabil sef activ). O singura data pe termen si etapa: cheia de deduplicare nu
/// depinde de ziua jobului. Zilele lucratoare exclud sambetele, duminicile si sarbatorile legale din Nucleu. Intoarce numarul de notificari create.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
public sealed record NotifyTaxDeadlines(DateOnly Today) : ICommand<int>;

internal sealed class NotifyTaxDeadlinesHandler(ITaxReturnStore store, IWorkingCalendar calendar, INotificationService notifications, ICurrentContext context)
    : ICommandHandler<NotifyTaxDeadlines, int>
{
    public const string TypeCode = "Fin.TaxDeadline";
    public const string ChiefRole = "CONTABIL_SEF";
    public const string AdministratorRole = "ADMIN";

    /// <summary>Cu cate zile lucratoare inainte de termen incepe notificarea.</summary>
    public const int WorkingDaysAhead = 5;

    /// <summary>Cat timp dupa termen mai e semnalat un termen depasit.</summary>
    public const int OverdueDays = 30;

    private const byte Filed = 4;

    public async Task<int> Handle(NotifyTaxDeadlines request, CancellationToken cancellationToken)
    {
        var today = request.Today;
        var last = today.AddDays(30);
        var items = (await store.CalendarAsync(context.CompanyId, today.AddDays(-OverdueDays), last, cancellationToken).ConfigureAwait(false))
            .Where(i => i.Status is not Filed).ToList();
        if (items.Count == 0)
        {
            return 0;
        }

        var holidays = await calendar.GetHolidaysAsync(today, last, cancellationToken).ConfigureAwait(false);
        var created = 0;
        foreach (var item in items)
        {
            var overdue = item.DueDate < today;
            if (!overdue && WorkingDaysUntil(today, item.DueDate, holidays) > WorkingDaysAhead)
            {
                continue;
            }

            var title = overdue ? $"Termenul {item.FormCode} ({item.PeriodFrom:MM.yyyy}) a fost depășit" : $"Termen fiscal {item.FormCode}: {item.DueDate:dd.MM.yyyy}";
            var body = $"{item.FormName}, perioada {item.PeriodFrom:dd.MM.yyyy}–{item.PeriodTo:dd.MM.yyyy}: declarația nu e depusă"
                + (item.ReturnId is null ? " și nici nu a fost calculată." : ".");
            var notification = new NotificationDto(TypeCode, title, body, "/finante/declaratii/calendar", "TaxCalendar", null,
                $"tax-deadline:{item.FormCode}:{item.PeriodFrom:yyyyMMdd}:{(overdue ? "overdue" : "soon")}");
            created += await notifications.NotifyRoleOrFallbackAsync(context.CompanyId, ChiefRole, AdministratorRole, notification, cancellationToken).ConfigureAwait(false);
        }

        return created;
    }

    /// <summary>Zilele lucratoare de la maine pana la termen inclusiv (termenul in ziua nelucratoare conteaza ca zilele pana la ea).</summary>
    internal static int WorkingDaysUntil(DateOnly today, DateOnly due, IReadOnlySet<DateOnly> holidays)
    {
        var count = 0;
        for (var day = today.AddDays(1); day <= due; day = day.AddDays(1))
        {
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(day))
            {
                count++;
            }
        }

        return count;
    }
}
