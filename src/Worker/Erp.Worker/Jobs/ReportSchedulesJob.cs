using Erp.Core.Infrastructure.Reports;

namespace Erp.Worker.Jobs;

/// <summary>
/// Trimiterea programata a rapoartelor (02.01, 3.5; A4.3): la fiecare 15 minute ruleaza programarile active scadente. Fiecare raport se construieste cu
/// drepturile destinatarului si pleaca pe email prin outbox; detaliile sunt in <see cref="ReportScheduleRunner"/>.
/// </summary>
public sealed class ReportSchedulesJob(ReportScheduleRunner runner, ILogger<ReportSchedulesJob> log)
{
    public const string JobId = "core-report-schedules";

    public const string Schedule = "*/15 * * * *";

    public async Task RunAsync(CancellationToken ct)
    {
        var sent = await runner.RunDueAsync(ct);
        if (sent > 0)
        {
            log.LogInformation("Rapoarte programate: {Count} emailuri puse la trimitere.", sent);
        }
    }
}
