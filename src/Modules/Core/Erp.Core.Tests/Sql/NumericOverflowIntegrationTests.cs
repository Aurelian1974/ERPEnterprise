using Dapper;
using Erp.Core.Infrastructure.Data;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Erorile SQL Server care inseamna „valoare prea mare” (R109, NET-10), deosebite de cele care raman neprevazute, pe server real.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class NumericOverflowIntegrationTests(CoreDatabase database) : IClassFixture<CoreDatabase>
{
    private const string Procedure = "CREATE PROCEDURE #Take @Value decimal(19,4) AS SELECT @Value;";

    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData(null, "SELECT CONVERT(decimal(19,4), CONVERT(decimal(38,0), 10000000000000000000));", 8115, true)]
    [InlineData(null, "SELECT * FROM OPENJSON(N'{\"v\":10000000000000000000}') WITH (v decimal(19,4));", 8115, true)]
    [InlineData(Procedure, "EXEC #Take @Value = 10000000000000000000;", 8114, true)]
    [InlineData(null, "SELECT CONVERT(decimal(19,4), N'text');", 8114, false)]
    [InlineData("CREATE TABLE #Full (Id tinyint IDENTITY(255,1), V int); INSERT INTO #Full (V) VALUES (1);", "INSERT INTO #Full (V) VALUES (2);", 8115, false)]
    public async Task Only_a_value_too_large_counts_as_an_overflow(string? setup, string sql, int number, bool overflow)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        if (setup is not null)
        {
            await connection.ExecuteAsync(setup);
        }

        var error = await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(sql));

        Assert.Equal((number, overflow), (error.Number, new SqlErrorTranslator([]).IsNumericOverflow(error)));
    }
}
