using Dapper;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Rularea de pregatire din build/test-sql.ps1 (ERP_TEST_SQL_TEMPLATE_WRITE=1): construieste baza-sablon a scripturilor curente si o lasa
/// in volumul comun, de unde o restaureaza apoi toate containerele rularii (TST-03). Intr-o rulare obisnuita e un test ca oricare altul:
/// baza ERP restaurata din sablon are schemele modulelor.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TemplateWarmupTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("Criteriu", "TST-03")]
    public async Task The_erp_database_restored_from_the_template_has_the_module_schemas()
    {
        var database = $"ERP_IT_TPLW_{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        var connectionString = await sql.CreateErpDatabaseAsync(database, TestContext.Current.CancellationToken);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            var schemas = (await connection.QueryAsync<string>("SELECT name FROM sys.schemas WHERE name IN (N'core', N'fin', N'inv', N'ids');")).ToList();
            Assert.Equal(4, schemas.Count);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await sql.DropTestDatabaseAsync(database);
        }
    }
}
