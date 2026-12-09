using System.Text;
using Erp.DevDatabase.Sync;
using Erp.Setup.Tests.Sql;
using Microsoft.Data.SqlClient;
using Serilog;

namespace Erp.Setup.Tests.DevDatabase;

/// <summary>
/// Reconstruirea bazei de dezvoltare cand o migrare deja aplicata se modifica (07, „Mediul de dezvoltare”), pe SQL Server real, cu
/// toate modulele si datele demonstrative. Clasa e separata de <see cref="DevDatabaseSyncIntegrationTests"/> ca cele doua construiri
/// complete ale bazei sa ruleze in parti diferite ale integrarii (build/test-sql.ps1).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DevDatabaseRebuildIntegrationTests(SqlServerFixture sql) : IDisposable
{
    private const string Database = "ERP_IT_DEVSYNC_REBUILD";
    private const string AdminPassword = "Dezvoltare#2026-Parola";

    private readonly string repo = DevDatabaseSyncIntegrationTests.CopyRepository(allModules: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string ProbeMigration => Path.Combine(repo, "src", "Modules", "Core", "Erp.Core.Infrastructure", "Database", "Migrations", "2099.01.001_Create_DevProbe.sql");

    public void Dispose() => Directory.Delete(repo, recursive: true);

    private DevDatabaseSync Sync(bool sampleData) =>
        new(sql.Operator(new LoggerConfiguration().CreateLogger()),
            new DevSyncOptions(Database, "DEV", repo, AdminPassword, sampleData ? Path.Combine(repo, "build", "dev-sample-data.sql") : null));

    private async Task<T?> Scalar<T>(string query)
    {
        await using var connection = new SqlConnection(sql.ConnectionString(Database));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(query, connection);
        return await command.ExecuteScalarAsync(Ct) is T value ? value : default;
    }

    [Fact]
    public async Task A_changed_applied_migration_rebuilds_the_database_with_the_administrator_and_the_sample_data()
    {
        await sql.DropTestDatabaseAsync(Database);
        File.WriteAllText(ProbeMigration, "CREATE TABLE core.DevProbe (Id int NOT NULL CONSTRAINT PK_DevProbe PRIMARY KEY);\n", new UTF8Encoding(false));

        // Pregatirea: baza la zi, fara datele demonstrative (incarcarea lor la creare e verificata in DevDatabaseSyncIntegrationTests).
        Assert.True((await Sync(sampleData: false).SyncAsync(Ct)).Succeeded);
        await sql.ExecuteAsync("INSERT INTO core.DevProbe (Id) VALUES (42);", Database);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM core.Company;"));

        // Migrarea deja aplicata se modifica: baza se reface, cu schema noua, administratorul si structura Carpatica.
        File.WriteAllText(ProbeMigration,
            "CREATE TABLE core.DevProbe (Id int NOT NULL CONSTRAINT PK_DevProbe PRIMARY KEY, Code nvarchar(20) NULL);\n", new UTF8Encoding(false));
        var rebuilt = await Sync(sampleData: true).SyncAsync(Ct);

        Assert.Equal((SyncAction.Rebuild, true, null), (rebuilt.Action, rebuilt.Succeeded, rebuilt.SampleDataError));
        Assert.Contains("2099.01.001_Create_DevProbe.sql", rebuilt.Reason, StringComparison.Ordinal);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM core.DevProbe;"));
        Assert.NotNull(await Scalar<int?>("SELECT COLUMNPROPERTY(OBJECT_ID(N'core.DevProbe'), N'Code', 'ColumnId');"));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ids.UserAccount WHERE NormalizedUserName = N'ADMINISTRATOR';"));
        Assert.True(await Scalar<int>("SELECT COUNT(*) FROM core.Company;") > 0);
    }
}
