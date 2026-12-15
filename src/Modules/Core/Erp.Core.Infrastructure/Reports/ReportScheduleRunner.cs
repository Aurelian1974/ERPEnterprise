using System.Data;
using Dapper;
using Erp.Core.Application.Abstractions;
using Erp.Core.Application.Reports;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Core.Infrastructure.Reports;

/// <summary>
/// Trimiterea programata a rapoartelor (02.01, 3.5; A4.3), din Worker: pentru fiecare programare scadenta, programarea e mutata MAI INTAI la urmatoarea rulare
/// (o cadere nu duplica mesajele), apoi raportul se ruleaza separat pentru fiecare destinatar, in contextul LUI (drepturile si filtrele de vizibilitate ale
/// modulului se aplica lui), se exporta in formatul ales si pleaca pe email prin outbox, cu fisierul atasat. Un destinatar fara drept e omis si consemnat;
/// rezultatul ultimei rulari ramane pe programare.
/// </summary>
public sealed class ReportScheduleRunner(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReportScheduleRunner> log)
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    /// <summary>Ruleaza programarile scadente acum; intoarce numarul de emailuri puse in outbox.</summary>
    public async Task<int> RunDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        IReadOnlyList<DueRow> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            due = [.. await session.Connection.QueryAsync<DueRow>(new CommandDefinition("core.usp_ReportSchedule_Due", new { Now = now.UtcDateTime },
                commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];
        }

        var sent = 0;
        foreach (var schedule in due)
        {
            try
            {
                sent += await RunOneAsync(schedule, now, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Programarea de raport {ScheduleId} a eșuat.", schedule.Id);
                await CompleteAsync(schedule, now, null, ReportRunStatuses.Failed, "Rularea a eșuat; vezi jurnalul serverului.", ct).ConfigureAwait(false);
            }
        }

        return sent;
    }

    private async Task<int> RunOneAsync(DueRow schedule, DateTimeOffset now, CancellationToken ct)
    {
        _ = ReportScheduleRules.TryParseTime(schedule.RunTime, out var runTime);
        var next = ReportScheduleRules.NextRunUtc(schedule.Frequency, runTime, schedule.DayOfWeek, schedule.DayOfMonth, now);
        await CompleteAsync(schedule, now, next, null, null, ct).ConfigureAwait(false);

        IReadOnlyList<RecipientRow> recipients;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            recipients = [.. await session.Connection.QueryAsync<RecipientRow>(new CommandDefinition("core.usp_ReportSchedule_Recipients", new { ScheduleId = schedule.Id },
                commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).DateTime);
        int sent = 0, skipped = 0, denied = 0, failed = 0;
        foreach (var recipient in recipients)
        {
            var outcome = await RunForRecipientAsync(schedule, recipient, today, ct).ConfigureAwait(false);
            switch (outcome)
            {
                case Outcome.Sent: sent++; break;
                case Outcome.Skipped: skipped++; break;
                case Outcome.Denied: denied++; break;
                default: failed++; break;
            }
        }

        var status = sent > 0 ? (denied + failed > 0 ? ReportRunStatuses.Partial : ReportRunStatuses.Sent)
            : denied + failed == 0 && skipped > 0 ? ReportRunStatuses.Skipped : ReportRunStatuses.Failed;
        var message = $"Trimis la {sent} din {recipients.Count} destinatari"
            + (skipped > 0 ? $"; {skipped} omiși (fără rânduri)" : string.Empty)
            + (denied > 0 ? $"; {denied} fără drept de vizualizare" : string.Empty)
            + (failed > 0 ? $"; {failed} cu eroare" : string.Empty) + ".";
        await CompleteAsync(schedule, now, next, status, message, ct).ConfigureAwait(false);
        return sent;
    }

    private async Task<Outcome> RunForRecipientAsync(DueRow schedule, RecipientRow recipient, DateOnly today, CancellationToken ct)
    {
        ExportedFile file;
        try
        {
            // Faza 1: raportul, in contextul destinatarului (doar citire, fara tranzactie).
            await using var scope = scopes.CreateAsyncScope();
            var user = await scope.ServiceProvider.GetRequiredService<IUserContextLoader>().LoadAsync(recipient.SubjectId, schedule.CompanyId, ct).ConfigureAwait(false);
            if (user is null || user.CompanyId != schedule.CompanyId)
            {
                return Outcome.Denied;
            }

            scope.ServiceProvider.GetRequiredService<SystemEventContext>().EnterAs(schedule.CompanyId, user.UserId, user.Permissions);
            var source = scope.ServiceProvider.GetServices<IReportSource>().FirstOrDefault(s => string.Equals(s.ReportCode, schedule.ReportCode, StringComparison.Ordinal));
            if (source is null)
            {
                log.LogWarning("Raportul {ReportCode} nu poate fi programat: nu are sursă înregistrată.", schedule.ReportCode);
                return Outcome.Failed;
            }

            var table = await source.RunAsync(schedule.FiltersJson, today, ct).ConfigureAwait(false);
            if (schedule.SendOnlyIfRows && table.Rows.Count == 0)
            {
                return Outcome.Skipped;
            }

            file = await scope.ServiceProvider.GetRequiredService<IReportExporter>()
                .ExportAsync(table, (ReportFormat)schedule.Format, $"{schedule.ReportCode}-{today:yyyyMMdd}", today, ct).ConfigureAwait(false);
        }
        catch (ErpException e) when (e.Kind == ErpErrorKind.Forbidden)
        {
            return Outcome.Denied;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Raportul programat {ScheduleId} nu s-a putut construi pentru utilizatorul {UserId}.", schedule.Id, recipient.UserId);
            return Outcome.Failed;
        }

        // Faza 2: fisierul si emailul, in tranzactia contextului de sistem.
        await using var send = scopes.CreateAsyncScope();
        send.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(schedule.CompanyId);
        var unit = send.ServiceProvider.GetRequiredService<IUnitOfWork>();
        try
        {
            await unit.BeginAsync(ct).ConfigureAwait(false);
            var company = await send.ServiceProvider.GetRequiredService<ICompanyDirectory>().GetAtAsync(schedule.CompanyId, today, ct).ConfigureAwait(false);
            using var content = new MemoryStream(file.Content);
            var attachmentId = await send.ServiceProvider.GetRequiredService<IAttachmentStore>()
                .SaveAsync("ReportSchedule", schedule.Id, file.FileName, file.ContentType, content, ct).ConfigureAwait(false);
            await send.ServiceProvider.GetRequiredService<IEmailOutbox>().EnqueueAsync(new EmailRequest(recipient.Email, null,
                $"Raport programat: {schedule.ViewName} · {company.Name}",
                $"Bună ziua,{Environment.NewLine}{Environment.NewLine}Raportul „{schedule.ViewName}” ({schedule.ReportCode}) din {today:dd.MM.yyyy} este atașat.{Environment.NewLine}"
                + "Mesaj generat automat din programarea rapoartelor.", false, [attachmentId], "ReportSchedule", schedule.Id), ct).ConfigureAwait(false);
            await unit.CommitAsync(ct).ConfigureAwait(false);
            return Outcome.Sent;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await unit.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            log.LogError(e, "Raportul programat {ScheduleId} nu a putut fi pus la trimitere pentru utilizatorul {UserId}.", schedule.Id, recipient.UserId);
            return Outcome.Failed;
        }
    }

    private async Task CompleteAsync(DueRow schedule, DateTimeOffset now, DateTime? next, byte? status, string? message, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
        // Fara urmatoarea rulare (esec neasteptat), programarea ramane scadenta doar pana la urmatorul ciclu: o mutam cu o ora, ca sa nu rescrie mesaje in bucla.
        var target = next ?? now.UtcDateTime.AddHours(1);
        await session.Connection.ExecuteAsync(new CommandDefinition("core.usp_ReportSchedule_Complete",
            new { schedule.Id, RanAt = now.UtcDateTime, NextRunAt = target, Status = status, Message = message?.Length > 500 ? message[..500] : message },
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
    }

    private enum Outcome
    {
        Sent,
        Skipped,
        Denied,
        Failed,
    }

    private sealed record DueRow(int Id, int CompanyId, int OwnerUserId, byte Frequency, string RunTime, byte? DayOfWeek, byte? DayOfMonth, byte Format, bool SendOnlyIfRows,
        string ViewName, string ReportCode, string? FiltersJson);

    private sealed record RecipientRow(int UserId, Guid SubjectId, string DisplayName, string Email);
}
