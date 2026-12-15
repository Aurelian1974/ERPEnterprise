using System.Globalization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Reports;

// Trimiterea programata a rapoartelor (02.01, 3.5; A4.3). O programare leaga o vizualizare salvata de o frecventa, un format si destinatari; jobul din Worker
// ruleaza raportul pentru fiecare destinatar cu DREPTURILE LUI (un destinatar fara dreptul de vizualizare nu primeste nimic) si trimite fisierul pe email.
// Bifa „Activa” opreste si reporneste programarea fara a-i sterge setarile.

public static class ReportFrequencies
{
    public const byte Daily = 1;
    public const byte Weekly = 2;
    public const byte Monthly = 3;
}

/// <summary>Rezultatul ultimei rulari: 1 trimis, 2 omis (fara randuri), 3 trimis partial (unii destinatari fara drept), 4 esuat.</summary>
public static class ReportRunStatuses
{
    public const byte Sent = 1;
    public const byte Skipped = 2;
    public const byte Partial = 3;
    public const byte Failed = 4;
}

public sealed record ReportRecipientDto(int UserId, string DisplayName, string? Email);

/// <param name="RunTime">Ora locala, „HH:mm” (Europe/Bucharest).</param>
/// <param name="DayOfWeek">1 luni … 7 duminica (saptamanal).</param>
/// <param name="DayOfMonth">1–28 (lunar).</param>
/// <param name="IsActive">Bifa de activare.</param>
public sealed record ReportScheduleDto(int Id, int ReportViewId, string ViewName, string ReportCode, byte Frequency, string RunTime, byte? DayOfWeek, byte? DayOfMonth,
    ReportFormat Format, bool SendOnlyIfRows, bool IsActive, DateTime? NextRunAt, DateTime? LastRunAt, byte? LastStatus, string? LastMessage, string RowVersion,
    IReadOnlyList<ReportRecipientDto> Recipients);

/// <summary>Programarile proprii ale utilizatorului, eventual ale unei singure vizualizari.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ReportScheduleManage)]
public sealed record ListReportSchedules(int? ReportViewId = null) : IQuery<IReadOnlyList<ReportScheduleDto>>;

/// <summary>Creeaza (Id gol) sau modifica o programare proprie; RowVersion e obligatoriu la modificare. Intoarce Id-ul.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ReportScheduleManage)]
[Audited("Core.ReportSchedule.Save")]
public sealed record SaveReportSchedule(int? Id, int ReportViewId, byte Frequency, string RunTime, byte? DayOfWeek, byte? DayOfMonth, ReportFormat Format, bool SendOnlyIfRows,
    bool IsActive, IReadOnlyList<int> RecipientIds, string? RowVersion) : ICommand<int>;

/// <summary>Bifa de activare: oprita, programarea nu ruleaza; la reactivare porneste de la urmatoarea ora programata (nu recupereaza ce s-a ratat).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ReportScheduleManage)]
[Audited("Core.ReportSchedule.SetActive")]
public sealed record SetReportScheduleActive(int Id, bool IsActive) : ICommand<bool>;

[Module("Core")]
[RequiresPermission(CorePermissions.ReportScheduleManage)]
[Audited("Core.ReportSchedule.Delete")]
public sealed record DeleteReportSchedule(int Id) : ICommand<bool>;

public interface IReportScheduleStore
{
    Task<IReadOnlyList<ReportScheduleDto>> ListAsync(int userId, int companyId, int? reportViewId, CancellationToken ct);

    Task<int> SaveAsync(int userId, int companyId, SaveReportSchedule schedule, TimeOnly runTime, DateTime? nextRunAt, CancellationToken ct);

    Task SetActiveAsync(int userId, int companyId, int id, bool isActive, DateTime? nextRunAt, CancellationToken ct);

    Task DeleteAsync(int userId, int companyId, int id, CancellationToken ct);
}

/// <summary>Cand ruleaza o programare: ora locala a firmei (Europe/Bucharest) transformata in UTC, in prima zi potrivita de dupa un moment dat.</summary>
public static class ReportScheduleRules
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Prima rulare strict dupa <paramref name="after"/>, in UTC; o ora inexistenta (trecerea la ora de vara) se muta cu o ora mai tarziu.</summary>
    public static DateTime NextRunUtc(byte frequency, TimeOnly runTime, byte? dayOfWeek, byte? dayOfMonth, DateTimeOffset after)
    {
        var local = TimeZoneInfo.ConvertTime(after, Zone).DateTime;
        for (var offset = 0; offset <= 62; offset++)
        {
            var day = local.Date.AddDays(offset);
            var matches = frequency switch
            {
                ReportFrequencies.Daily => true,
                ReportFrequencies.Weekly => ((int)day.DayOfWeek + 6) % 7 + 1 == dayOfWeek,
                ReportFrequencies.Monthly => day.Day == dayOfMonth,
                _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
            };
            var candidate = day + runTime.ToTimeSpan();
            if (!matches || candidate <= local)
            {
                continue;
            }

            if (Zone.IsInvalidTime(candidate))
            {
                candidate = candidate.AddHours(1);
            }

            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified), Zone);
        }

        throw new ArgumentException("Programarea nu are nicio zi potrivită.", nameof(dayOfWeek));
    }
}

internal sealed class ListReportSchedulesHandler(IReportScheduleStore store, ICurrentContext context) : IQueryHandler<ListReportSchedules, IReadOnlyList<ReportScheduleDto>>
{
    public Task<IReadOnlyList<ReportScheduleDto>> Handle(ListReportSchedules request, CancellationToken cancellationToken) =>
        store.ListAsync(context.UserId, context.CompanyId, request.ReportViewId, cancellationToken);
}

internal sealed class SaveReportScheduleHandler(IReportScheduleStore store, ICurrentContext context, TimeProvider time) : ICommandHandler<SaveReportSchedule, int>
{
    public Task<int> Handle(SaveReportSchedule request, CancellationToken cancellationToken)
    {
        _ = ReportScheduleRules.TryParseTime(request.RunTime, out var runTime);
        DateTime? next = request.IsActive
            ? ReportScheduleRules.NextRunUtc(request.Frequency, runTime, request.DayOfWeek, request.DayOfMonth, time.GetUtcNow())
            : null;
        return store.SaveAsync(context.UserId, context.CompanyId, request, runTime, next, cancellationToken);
    }
}

internal sealed class SetReportScheduleActiveHandler(IReportScheduleStore store, ICurrentContext context, TimeProvider time) : ICommandHandler<SetReportScheduleActive, bool>
{
    public async Task<bool> Handle(SetReportScheduleActive request, CancellationToken cancellationToken)
    {
        DateTime? next = null;
        if (request.IsActive)
        {
            var schedule = (await store.ListAsync(context.UserId, context.CompanyId, null, cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.Id == request.Id);
            if (schedule is not null && ReportScheduleRules.TryParseTime(schedule.RunTime, out var runTime))
            {
                next = ReportScheduleRules.NextRunUtc(schedule.Frequency, runTime, schedule.DayOfWeek, schedule.DayOfMonth, time.GetUtcNow());
            }
        }

        await store.SetActiveAsync(context.UserId, context.CompanyId, request.Id, request.IsActive, next, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class DeleteReportScheduleHandler(IReportScheduleStore store, ICurrentContext context) : ICommandHandler<DeleteReportSchedule, bool>
{
    public async Task<bool> Handle(DeleteReportSchedule request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.UserId, context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class SaveReportScheduleValidator : AbstractValidator<SaveReportSchedule>
{
    public SaveReportScheduleValidator()
    {
        RuleFor(x => x.Frequency).InclusiveBetween(ReportFrequencies.Daily, ReportFrequencies.Monthly).WithMessage("Frecvența este zilnică, săptămânală sau lunară.");
        RuleFor(x => x.RunTime).Must(v => ReportScheduleRules.TryParseTime(v, out _)).WithMessage("Ora are forma HH:mm.");
        RuleFor(x => x.DayOfWeek).NotNull().InclusiveBetween((byte)1, (byte)7).When(x => x.Frequency == ReportFrequencies.Weekly)
            .WithMessage("Ziua săptămânii este între 1 (luni) și 7 (duminică).");
        RuleFor(x => x.DayOfWeek).Null().When(x => x.Frequency != ReportFrequencies.Weekly).WithMessage("Ziua săptămânii se dă doar la frecvența săptămânală.");
        RuleFor(x => x.DayOfMonth).NotNull().InclusiveBetween((byte)1, (byte)28).When(x => x.Frequency == ReportFrequencies.Monthly)
            .WithMessage("Ziua lunii este între 1 și 28.");
        RuleFor(x => x.DayOfMonth).Null().When(x => x.Frequency != ReportFrequencies.Monthly).WithMessage("Ziua lunii se dă doar la frecvența lunară.");
        RuleFor(x => x.Format).IsInEnum().WithMessage("Formatul este Excel, CSV sau PDF.");
        RuleFor(x => x.RecipientIds).NotEmpty().WithMessage("Alegeți cel puțin un destinatar.")
            .Must(r => r.Count <= 50).WithMessage("Cel mult 50 de destinatari.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}
