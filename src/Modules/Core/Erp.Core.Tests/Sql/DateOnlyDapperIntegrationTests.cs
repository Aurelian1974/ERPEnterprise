using Dapper;
using Erp.Data;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Baza goala ERP_IT_DATE_* cu un tip tabel de proba, pentru felul in care Dapper si SqlClient trimit si citesc DateOnly.</summary>
public sealed class DateOnlyDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        DapperTypes.Register();
        databaseName = $"ERP_IT_DATE_{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        // Baza goala nu trece prin CreateErpDatabaseAsync, care porneste serverul la prima cerere.
        await sql.StartAsync();
        await sql.ExecuteAsync($"CREATE DATABASE [{databaseName}];");
        ConnectionString = sql.ConnectionString(databaseName);
        await sql.ExecuteAsync("CREATE TYPE dbo.DateProbeList AS TABLE (Id int NOT NULL PRIMARY KEY, Day date NULL);", databaseName);
    }

    public async ValueTask DisposeAsync() => await sql.DropTestDatabaseAsync(databaseName);
}

/// <summary>
/// DateOnly fara conversii manuale (pasul DA6): parametrul pleaca drept date, coloanele date se citesc direct in DateOnly (record cu
/// constructor, proprietati, tuple, scalar, NULL), iar tabelul trimis ca parametru primeste DateOnly prin Tvp.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DateOnlyDapperIntegrationTests(DateOnlyDatabase database) : IClassFixture<DateOnlyDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Day = new(2026, 12, 21);

    [Fact]
    [Trait("Regula", "NET-07")]
    public async Task A_DateOnly_parameter_reaches_SQL_as_date()
    {
        await using var connection = new SqlConnection(database.ConnectionString);

        var type = await connection.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT CAST(SQL_VARIANT_PROPERTY(CAST(@Day AS sql_variant), 'BaseType') AS nvarchar(30));", new { Day }, cancellationToken: Ct));
        var nullDay = await connection.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN @Day IS NULL THEN 1 ELSE 0 END;", new { Day = (DateOnly?)null }, cancellationToken: Ct));
        var back = await connection.QuerySingleAsync<DateTime>(new CommandDefinition("SELECT CAST(@Day AS datetime2(3));", new { Day }, cancellationToken: Ct));

        Assert.Equal("date", type);
        Assert.Equal(1, nullDay);
        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Unspecified), back);
    }

    [Fact]
    [Trait("Regula", "NET-07")]
    public async Task A_date_column_is_read_into_DateOnly_records_properties_tuples_and_scalars()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        const string Sql = "SELECT CAST('2026-12-21' AS date) AS Day, CAST(NULL AS date) AS Missing;";

        var record = await connection.QuerySingleAsync<DayRecord>(new CommandDefinition(Sql, cancellationToken: Ct));
        var properties = await connection.QuerySingleAsync<DayProperties>(new CommandDefinition(Sql, cancellationToken: Ct));
        var tuple = await connection.QuerySingleAsync<(DateOnly Day, DateOnly? Missing)>(new CommandDefinition(Sql, cancellationToken: Ct));
        var scalar = await connection.QuerySingleAsync<DateOnly>(new CommandDefinition("SELECT CAST('2026-12-21' AS date);", cancellationToken: Ct));
        var nullScalar = await connection.QuerySingleAsync<DateOnly?>(new CommandDefinition("SELECT CAST(NULL AS date);", cancellationToken: Ct));

        Assert.Equal(new DayRecord(Day, null), record);
        Assert.Equal((Day, (DateOnly?)null), (properties.Day, properties.Missing));
        Assert.Equal((Day, (DateOnly?)null), tuple);
        Assert.Equal(Day, scalar);
        Assert.Null(nullScalar);
    }

    [Fact]
    [Trait("Regula", "NET-08")]
    public async Task A_table_parameter_takes_DateOnly_values()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        var table = Tvp.Create(("Id", typeof(int)), ("Day", typeof(DateOnly?)));
        table.AddRow(1, Day);
        table.AddRow(2, null);

        var rows = (await connection.QueryAsync<(int Id, DateOnly? Day)>(new CommandDefinition(
            "SELECT Id, Day FROM @Rows ORDER BY Id;", new { Rows = table.AsTableValuedParameter("dbo.DateProbeList") }, cancellationToken: Ct))).ToList();

        Assert.Equal([(1, (DateOnly?)Day), (2, null)], rows);
    }

    private sealed record DayRecord(DateOnly Day, DateOnly? Missing);

    private sealed class DayProperties
    {
        public DateOnly Day { get; init; }

        public DateOnly? Missing { get; init; }
    }
}
