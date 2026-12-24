using Microsoft.Data.SqlClient;

namespace Erp.Setup.Sql.Database;

/// <summary>
/// Reincercarea la deadlock (eroarea SQL 1205) a setarilor bazei (08, 5.6). Numai pentru comenzi idempotente: victima unui deadlock e
/// anulata de server, deci comanda se poate relua intocmai. Orice alta eroare opreste imediat.
/// </summary>
internal static class DeadlockRetry
{
    public const int DeadlockVictim = 1205;

    public const int MaxAttempts = 5;

    /// <summary>Pauza dupa incercarea data: 1, 2, 4, 8 secunde (pornirea serverului dureaza cateva secunde).</summary>
    public static TimeSpan DelayAfter(int attempt) => TimeSpan.FromSeconds(1 << (attempt - 1));

    /// <summary>1205 se cauta in toate erorile exceptiei: la ALTER DATABASE vine impreuna cu 5069 („ALTER DATABASE statement failed”).</summary>
    public static bool IsDeadlock(Exception? error)
    {
        for (; error is not null; error = error.InnerException)
        {
            if (error is SqlException sql && sql.Errors.Cast<SqlError>().Any(e => e.Number == DeadlockVictim))
            {
                return true;
            }
        }

        return false;
    }

    public static async Task RunAsync(Func<Task> action, Action<int, TimeSpan> onRetry, TimeProvider time, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await action().ConfigureAwait(false);
                return;
            }
            catch (Exception error) when (attempt < MaxAttempts && IsDeadlock(error))
            {
                var delay = DelayAfter(attempt);
                onRetry(attempt, delay);
                await Task.Delay(delay, time, ct).ConfigureAwait(false);
            }
        }
    }
}
