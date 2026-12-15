namespace Erp.Testing.Sql;

/// <summary>
/// Ziua pe care o vede SQL prin <c>CAST(SYSUTCDATETIME() AS date)</c>. Numai pentru testele care verifica o valoare scrisa sau comparata de o
/// procedura care isi ia inca „azi” din ceasul UTC al serverului; restul testelor folosesc <c>RomaniaTime.Today</c> (NET-29). Dispare cand
/// procedurile primesc ziua de la aplicatie (Ramase generale, R85).
/// </summary>
public static class SqlServerDay
{
    public static DateOnly UtcToday => DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);
}
