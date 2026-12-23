using System.Data;
using Microsoft.Data.SqlClient;

namespace Erp.Testing.Sql;

/// <summary>
/// Seriile de numerotare ale unei firme de test pe anii dinaintea celui curent (R187). Procedurile de initializare ale modulelor creeaza seriile pe
/// anul curent, iar reinnoirea anuala (core.usp_NumberSeries_Next) creeaza numai serii pe ani urmatori; testele valideaza insa si documente cu date
/// fixe din 2026 ori cu date relative care cad in anul trecut la inceput de an. Fara seriile acelor ani, numarul e refuzat cu 50001.
/// </summary>
public static class TestNumberSeries
{
    /// <summary>Primul an al datelor fixe din teste.</summary>
    public const short FirstYear = 2026;

    /// <summary>
    /// Copiaza seriile firmei din anul curent pe <see cref="FirstYear"/> si pe anul trecut, acolo unde lipsesc, cu numerotarea de la inceput.
    /// In anul <see cref="FirstYear"/> nu adauga nimic. Se poate chema de mai multe ori. Intoarce numarul seriilor adaugate.
    /// <paramref name="currentYear"/> se da numai in testul ajutorului; altfel e anul zilei Romaniei de pe server, ca in procedurile de initializare.
    /// </summary>
    public static async Task<int> CoverEarlierYearsAsync(string connectionString, int companyId, short? currentYear = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new SqlCommand("""
            DECLARE @Year smallint = ISNULL(@CurrentYear, YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)));

            INSERT INTO core.NumberSeries (CompanyId, BranchId, DocumentTypeId, Prefix, [Year], NextNumber, FirstNumber, Padding, IsFiscal, IsDefault,
                AutoRollover, CreatedBy)
            SELECT s.CompanyId, s.BranchId, s.DocumentTypeId, s.Prefix, y.[Year], 1, 1, s.Padding, s.IsFiscal, s.IsDefault, s.AutoRollover, s.CreatedBy
            FROM core.NumberSeries AS s
            JOIN (SELECT @FirstYear AS [Year] UNION SELECT @Year - 1) AS y ON y.[Year] >= @FirstYear AND y.[Year] < @Year
            WHERE s.CompanyId = @CompanyId AND s.[Year] = @Year AND s.ClosedAt IS NULL
              AND NOT EXISTS (SELECT 1 FROM core.NumberSeries AS e
                              WHERE e.CompanyId = s.CompanyId AND e.BranchId IS NOT DISTINCT FROM s.BranchId AND e.DocumentTypeId = s.DocumentTypeId
                                AND e.PrefixKey = s.PrefixKey AND e.[Year] = y.[Year]);

            SELECT @@ROWCOUNT;
            """, connection);
        command.Parameters.Add("@CompanyId", SqlDbType.Int).Value = companyId;
        command.Parameters.Add("@FirstYear", SqlDbType.SmallInt).Value = FirstYear;
        command.Parameters.Add("@CurrentYear", SqlDbType.SmallInt).Value = currentYear is null ? DBNull.Value : currentYear.Value;
        return (int)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }
}
