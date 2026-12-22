using Microsoft.Data.SqlClient;

namespace Erp.Testing.Sql;

/// <summary>
/// Modul de rotunjire al firmei in testele de integrare (NET-14, R112): schimba politica de precizie implicita a firmei
/// (core.Company.DefaultPrecisionPolicyId). Valorile lui <see cref="MidpointRounding"/> sunt cele din core.PrecisionPolicy.RoundingMode.
/// Fiecare clasa de teste are baza ei, deci schimbarea nu ajunge la alte clase; testul readuce modul implicit
/// (<see cref="MidpointRounding.AwayFromZero"/>) intr-un <c>finally</c>, pentru testele urmatoare ale clasei.
/// </summary>
public static class CompanyRoundingMode
{
    public static async Task SetAsync(string connectionString, int companyId, MidpointRounding mode)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new SqlCommand("""
            UPDATE p SET RoundingMode = @Mode
            FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id
            WHERE c.Id = @CompanyId
            """, connection);
        command.Parameters.AddWithValue("@Mode", (byte)mode);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        if (await command.ExecuteNonQueryAsync().ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Firma {companyId} nu are o politica de precizie implicita.");
        }
    }
}
