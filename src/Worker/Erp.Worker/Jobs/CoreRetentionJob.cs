using Erp.Core.Infrastructure.Retention;

namespace Erp.Worker.Jobs;

/// <summary>
/// Retentia datelor tehnice (02.01, 4.9; PLAN-NUCLEU N2): zilnic, la 02:30 ora Romaniei, sterge in loturi ce a depasit duratele din
/// Configurare › Setari; pasii si loturile sunt in <see cref="RetentionRunner"/>.
/// </summary>
public sealed class CoreRetentionJob(RetentionRunner runner, ILogger<CoreRetentionJob> log)
{
    public const string Id = "core-retention";

    public const string Schedule = "30 2 * * *";

    public async Task RunAsync(CancellationToken ct)
    {
        var results = await runner.RunAsync(ct);
        log.LogInformation("Retenție: {Deleted} rânduri șterse în {Steps} pași.", results.Sum(r => r.Deleted), results.Count);
    }
}
