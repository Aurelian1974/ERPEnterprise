using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Licensing;
using Hangfire.Server;

namespace Erp.Worker.Jobs;

/// <summary>
/// Joburile modulelor nelicentiate nu ruleaza (02.01, 4.4 pasul 3; N4.2). Verificarea e la executie, cu licenta din memorie, reincarcata la
/// 5 minute: jobul recurent ramane programat si ruleaza din nou de la prima executie de dupa activarea modulului. Executia sarita se
/// incheie fara efect (Hangfire o trece ca reusita), nu ca eroare reincercata.
/// </summary>
public sealed class LicensedJobFilter(ILicenseInfo license, ILogger<LicensedJobFilter> log) : IServerFilter
{
    public void OnPerforming(PerformingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var type = context.BackgroundJob.Job.Type;
        if (LicensedModule.IsActive(license, type))
        {
            return;
        }

        log.LogInformation("Jobul {Job} nu rulează: modulul {Module} nu este inclus în licență.", type.Name, LicensedModule.Of(type));
        context.Canceled = true;
    }

    public void OnPerformed(PerformedContext context)
    {
    }
}
