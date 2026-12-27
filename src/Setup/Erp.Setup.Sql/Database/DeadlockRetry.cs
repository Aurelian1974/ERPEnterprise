using Microsoft.Data.SqlClient;

namespace Erp.Setup.Sql.Database;

/// <summary>
/// Reincercarea la deadlock (eroarea SQL 1205) a comenzilor care schimba starea bazei: setarile de la creare (08, 5.6), accesul restrans si
/// revenirea de la actualizare (R226). Numai pentru comenzi care se pot relua intocmai: victima unui deadlock e anulata de server. Orice alta
/// eroare opreste imediat.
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

    /// <summary>Comanda, cu reluarile notate in jurnal. Conexiunea are deja <see cref="DatabaseScripts.LowDeadlockPriority"/>.</summary>
    public static Task ExecuteAsync(SqlOperator sql, SqlConnection connection, string description, string statement, CancellationToken ct) =>
        RunAsync(
            () => sql.ExecuteAsync(connection, description, statement, ct),
            (attempt, delay) => sql.Log.Warning(
                "{Description}: deadlock (eroarea SQL 1205) la încercarea {Attempt} din {MaxAttempts}; se reia peste {DelaySeconds} s",
                description, attempt, MaxAttempts, delay.TotalSeconds),
            TimeProvider.System, ct);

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
