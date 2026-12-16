using Microsoft.Data.SqlClient;

namespace Erp.Testing.Sql;

/// <summary>
/// Randuri minime ale unei firme date, pentru testele de izolare (SP-25): o salvare a firmei curente care primeste Id-ul unui rand al altei firme trebuie
/// refuzata. Randurile se scriu direct, ca testul sa nu depinda de ecranele altor module.
/// </summary>
public static class CompanyRows
{
    /// <summary>O valoare de dimensiune (COST_CENTER, PROJECT, WAREHOUSE, SITE) a firmei.</summary>
    public static Task<int> DimensionAsync(string connectionString, int companyId, string type) =>
        InsertAsync(connectionString, companyId, """
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, @Type, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, type);

    public static Task<int> EmployeeAsync(string connectionString, int companyId) =>
        InsertAsync(connectionString, companyId, """
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, @Code, N'Angajat', N'Test', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);

    public static Task<int> LocationAsync(string connectionString, int companyId) =>
        InsertAsync(connectionString, companyId, """
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsActive, CreatedBy) VALUES (@CompanyId, @Code, N'Loc test', 2, 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);

    /// <summary>Un depozit al Stocurilor, cu locatia si valoarea lui de dimensiune.</summary>
    public static async Task<int> DepotAsync(string connectionString, int companyId)
    {
        var location = await LocationAsync(connectionString, companyId).ConfigureAwait(false);
        var dimension = await DimensionAsync(connectionString, companyId, "WAREHOUSE").ConfigureAwait(false);
        return await InsertAsync(connectionString, companyId, $"""
            INSERT INTO inv.Depot (CompanyId, Code, Name, LocationId, DimensionValueId, CreatedBy) VALUES (@CompanyId, @Code, N'Depozit test', {location}, {dimension}, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """).ConfigureAwait(false);
    }

    private static async Task<int> InsertAsync(string connectionString, int companyId, string sql, string type = "")
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        command.Parameters.AddWithValue("@Code", "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant());
        if (type.Length > 0)
        {
            command.Parameters.AddWithValue("@Type", type);
        }

        return (int)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }
}
