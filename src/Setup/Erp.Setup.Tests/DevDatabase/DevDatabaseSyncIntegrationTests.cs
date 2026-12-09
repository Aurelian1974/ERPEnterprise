using System.Text;
using Erp.DevDatabase.Sync;
using Erp.Security.Passwords;
using Erp.Setup.Sql.Database;
using Erp.Setup.Tests.Sql;
using Microsoft.Data.SqlClient;
using Serilog;

namespace Erp.Setup.Tests.DevDatabase;

/// <summary>
/// Baza de dezvoltare care se tine singura la zi (07, „Mediul de dezvoltare”), pe SQL Server real: un depozit temporar,
/// copiat din cel real, pe care se face pe rand fiecare fel de schimbare. Numai testul care incarca datele demonstrative copiaza
/// toate modulele; celelalte verifica mecanismul sincronizarii pe un depozit cu Nucleul si autentificarea (cateva sute de scripturi).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DevDatabaseSyncIntegrationTests(SqlServerFixture sql) : IDisposable
{
    private const string AdminPassword = "Dezvoltare#2026-Parola";
    private const string ProbeMigration = "2099.01.001_Create_DevProbe.sql";

    private string repo = CopyRepository(allModules: false);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Core => Path.Combine("src", "Modules", "Core", "Erp.Core.Infrastructure", "Database");

    public void Dispose() => Directory.Delete(repo, recursive: true);

    /// <summary>
    /// Depozitul de scripturi cu bootstrap-ul. Cu toate modulele (ids si hangfire incluse) vin si datele demonstrative: ele folosesc
    /// tipuri de documente din seed-urile modulelor (de exemplu Sales.Invoice), deci o copie doar cu Nucleul nu le poate incarca.
    /// Fara ele, depozitul are numai Nucleul si autentificarea si niciun fisier de date demonstrative.
    /// </summary>
    private static string CopyRepository(bool allModules)
    {
        var source = TestPaths.RepositoryRoot();
        var target = Path.Combine(Path.GetTempPath(), "erp-devsync-repo-" + Guid.NewGuid().ToString("N"));
        foreach (var folder in RepositoryScripts.DatabaseFolders(source).Where(f => allModules || f.Schema is "core" or "ids")
                     .Select(f => Path.GetRelativePath(source, f.Folder))
                     .Append(Path.Combine("src", "Setup", "Erp.Setup.Sql", "Database", "Bootstrap")))
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(source, folder), "*.sql", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
        }

        if (!allModules)
        {
            return target;
        }

        // Scriptul datelor demonstrative refuza orice baza care nu e ERP_DEV*, iar bazele de test sunt ERP_IT_* (singurele pe care
        // fixture-ul le poate sterge): in copia de test garda accepta bazele acestor teste, ERP_IT_DEVSYNC*.
        const string guard = "IF DB_NAME() NOT LIKE N'ERP[_]DEV%'";
        var sampleData = File.ReadAllText(Path.Combine(source, "build", "dev-sample-data.sql"));
        Assert.Contains(guard, sampleData, StringComparison.Ordinal);
        Directory.CreateDirectory(Path.Combine(target, "build"));
        File.WriteAllText(Path.Combine(target, "build", "dev-sample-data.sql"),
            sampleData.Replace(guard, "IF DB_NAME() NOT LIKE N'ERP[_]IT[_]DEVSYNC%'", StringComparison.Ordinal), new UTF8Encoding(false));
        return target;
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(repo, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static string Procedure(string body) => $"CREATE OR ALTER PROCEDURE core.usp_DevProbe_Get\nAS\n    SELECT {body} AS Value;\n";

    private DevDatabaseSync Sync(string database, string instance = "DEV") =>
        new(sql.Operator(new LoggerConfiguration().CreateLogger()),
            new DevSyncOptions(database, instance, repo, AdminPassword, Path.Combine(repo, "build", "dev-sample-data.sql")));

    private async Task<T?> Scalar<T>(string database, string query)
    {
        await using var connection = new SqlConnection(sql.ConnectionString(database));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(query, connection);
        return await command.ExecuteScalarAsync(Ct) is T value ? value : default;
    }

    [Fact]
    public async Task Changes_are_applied_one_file_at_a_time_and_a_changed_applied_migration_rebuilds_the_database()
    {
        const string database = "ERP_IT_DEVSYNC";
        await sql.DropTestDatabaseAsync(database);
        // Singurul test cu datele demonstrative reale: are nevoie de toate modulele.
        Directory.Delete(repo, recursive: true);
        repo = CopyRepository(allModules: true);
        Write(Path.Combine(Core, "Migrations", ProbeMigration), "CREATE TABLE core.DevProbe (Id int NOT NULL CONSTRAINT PK_DevProbe PRIMARY KEY);\n");
        var sync = Sync(database);

        // Baza lipseste: se creeaza cu tot ce trebuie pentru lucru — administratorul cu parola configurata si structura Carpatica.
        var created = await sync.SyncAsync(Ct);
        Assert.True(created.Succeeded, created.Reason);
        Assert.Null(created.SampleDataError);
        Assert.Equal(SyncAction.Create, created.Action);
        Assert.Equal(0, await Scalar<int>(database, "SELECT COUNT(*) FROM ids.UserAccount WHERE NormalizedUserName = N'ADMINISTRATOR' AND (MustChangePassword = 1 OR TwoFactorRequired = 1);"));
        Assert.True(IdentityPasswordHasher.Verify(
            (await Scalar<string>(database, "SELECT PasswordHash FROM ids.UserAccount WHERE NormalizedUserName = N'ADMINISTRATOR';"))!, AdminPassword));
        Assert.True(await Scalar<int>(database, "SELECT COUNT(*) FROM core.Company;") > 0);
        await sql.ExecuteAsync("INSERT INTO core.DevProbe (Id) VALUES (42);", database);

        Assert.Equal(SyncAction.UpToDate, (await sync.SyncAsync(Ct)).Action);

        // Procedura noua, apoi modificata: doar ea ruleaza, datele raman, jurnalul ii da versiunea noua.
        var procedure = Path.Combine(Core, "Programmability", "Procedures", "core.usp_DevProbe_Get.sql");
        Write(procedure, Procedure("1"));
        var added = await sync.SyncAsync(Ct);
        Assert.Equal((SyncAction.Apply, true), (added.Action, added.Succeeded));
        Write(procedure, Procedure("2"));
        Assert.Equal(SyncAction.Apply, (await sync.SyncAsync(Ct)).Action);
        Assert.Contains("SELECT 2", await Scalar<string>(database, "SELECT OBJECT_DEFINITION(OBJECT_ID(N'core.usp_DevProbe_Get'));"), StringComparison.Ordinal);
        Assert.Equal(2, await Scalar<int>(database, "SELECT COUNT(*) FROM core.ScriptVersion WHERE ScriptName = N'core/Procedures/core.usp_DevProbe_Get.sql';"));

        // O reformatare nu schimba nimic.
        Write(procedure, Procedure("2").Replace("\n", "   \r\n", StringComparison.Ordinal));
        Assert.Equal(SyncAction.UpToDate, (await sync.SyncAsync(Ct)).Action);

        // O migrare noua se aplica fara reconstruire.
        Write(Path.Combine(Core, "Migrations", "2099.01.002_Add_DevProbe_Name.sql"), "ALTER TABLE core.DevProbe ADD Name nvarchar(50) NULL;\n");
        var migrated = await sync.SyncAsync(Ct);
        Assert.Equal((SyncAction.Apply, true), (migrated.Action, migrated.Succeeded));
        Assert.Equal(1, await Scalar<int>(database, "SELECT COUNT(*) FROM core.DevProbe WHERE Id = 42;"));

        // Fisierul procedurii sters: avertisment cu migrarea care lipseste, procedura ramane (08, 5.9).
        File.Delete(Path.Combine(repo, procedure));
        var orphan = await sync.SyncAsync(Ct);
        Assert.Contains(orphan.Warnings, w => w.Contains("DROP PROCEDURE IF EXISTS core.usp_DevProbe_Get", StringComparison.Ordinal));
        Assert.NotEqual(0, await Scalar<int>(database, "SELECT COUNT(*) FROM sys.objects WHERE object_id = OBJECT_ID(N'core.usp_DevProbe_Get');"));

        // Migrarea deja aplicata se modifica: baza se reface, cu schema noua, administratorul si structura Carpatica.
        Write(Path.Combine(Core, "Migrations", ProbeMigration),
            "CREATE TABLE core.DevProbe (Id int NOT NULL CONSTRAINT PK_DevProbe PRIMARY KEY, Code nvarchar(20) NULL);\n");
        var rebuilt = await sync.SyncAsync(Ct);
        Assert.Equal((SyncAction.Rebuild, true), (rebuilt.Action, rebuilt.Succeeded));
        Assert.Contains(ProbeMigration, rebuilt.Reason, StringComparison.Ordinal);
        Assert.Equal(0, await Scalar<int>(database, "SELECT COUNT(*) FROM core.DevProbe;"));
        Assert.NotNull(await Scalar<int?>(database, "SELECT COLUMNPROPERTY(OBJECT_ID(N'core.DevProbe'), N'Code', 'ColumnId');"));
        Assert.Equal(1, await Scalar<int>(database, "SELECT COUNT(*) FROM ids.UserAccount WHERE NormalizedUserName = N'ADMINISTRATOR';"));
        Assert.True(await Scalar<int>(database, "SELECT COUNT(*) FROM core.Company;") > 0);
    }

    [Fact]
    public async Task A_broken_script_is_reported_and_retried_at_the_next_sync()
    {
        const string database = "ERP_IT_DEVSYNC_FAIL";
        await sql.DropTestDatabaseAsync(database);
        var sync = Sync(database);
        Assert.True((await sync.SyncAsync(Ct)).Succeeded);

        var procedure = Path.Combine(Core, "Programmability", "Procedures", "core.usp_DevProbe_Get.sql");
        Write(procedure, "CREATE OR ALTER PROCEDURE core.usp_DevProbe_Get AS SELECT NoSuchColumn FROM core.Company;\n");
        var broken = await sync.SyncAsync(Ct);
        Assert.False(broken.Succeeded);

        Write(procedure, Procedure("1"));
        var fixedResult = await sync.SyncAsync(Ct);
        Assert.Equal((SyncAction.Apply, true), (fixedResult.Action, fixedResult.Succeeded));
        Assert.NotNull(await Scalar<int?>(database, "SELECT OBJECT_ID(N'core.usp_DevProbe_Get');"));
    }

    [Fact]
    public async Task Failed_sample_data_is_reported_without_rebuilding_again_while_the_guard_refusal_is_not_an_error()
    {
        const string database = "ERP_IT_DEVSYNC_SAMPLE";
        await sql.DropTestDatabaseAsync(database);
        var sampleData = Path.Combine("build", "dev-sample-data.sql");
        Write(Path.Combine(Core, "Migrations", ProbeMigration), "CREATE TABLE core.DevProbe (Id int NOT NULL CONSTRAINT PK_DevProbe PRIMARY KEY);\n");
        var sync = Sync(database);

        // Scriptul datelor pica: structura e construita si marcata la zi, eroarea ajunge in rezultat, iar urmatoarea sincronizare nu reface baza.
        Write(sampleData, "THROW 50001, N'Tipul de document nu există.', 1;\n");
        var created = await sync.SyncAsync(Ct);
        Assert.True(created.Succeeded, created.Reason);
        Assert.Equal(SyncAction.Create, created.Action);
        Assert.Contains("Tipul de document nu există.", created.SampleDataError, StringComparison.Ordinal);
        var next = await sync.SyncAsync(Ct);
        Assert.Equal((SyncAction.UpToDate, true, null), (next.Action, next.Succeeded, next.SampleDataError));

        // Garda ERP_DEV* refuza voit baza: nu e o eroare a datelor demonstrative.
        Write(sampleData, $"THROW {DevDatabaseSync.SampleDataGuardError}, N'Doar într-o bază ERP_DEV*.', 1;\n");
        Write(Path.Combine(Core, "Migrations", ProbeMigration), "CREATE TABLE core.DevProbe (Id int NOT NULL CONSTRAINT PK_DevProbe PRIMARY KEY, Note int NULL);\n");
        var rebuilt = await sync.SyncAsync(Ct);
        Assert.Equal((SyncAction.Rebuild, true, null), (rebuilt.Action, rebuilt.Succeeded, rebuilt.SampleDataError));
    }

    [Fact]
    public async Task A_database_of_another_instance_is_never_dropped()
    {
        const string database = "ERP_IT_DEVSYNC_OTHER";
        await sql.DropTestDatabaseAsync(database);
        await new DatabaseCreator(sql.Operator()).CreateAsync(new DatabaseCreateOptions(database, "PROD", Guid.NewGuid(), null, null, 256, 256), Ct);
        await sql.ExecuteAsync("CREATE TABLE dbo.KeepMe (Id int NOT NULL);", database);

        // Prima sincronizare ar reface baza, dar ErpInstance = PROD, nu DEV: refuza, baza ramane.
        var result = await Sync(database).SyncAsync(Ct);

        Assert.False(result.Succeeded);
        Assert.Contains("nu o șterg", result.Reason, StringComparison.Ordinal);
        Assert.NotNull(await Scalar<int?>(database, "SELECT OBJECT_ID(N'dbo.KeepMe');"));
    }

    [Fact]
    public async Task A_saved_file_reaches_the_database_while_the_application_runs()
    {
        const string database = "ERP_IT_DEVSYNC_WATCH";
        await sql.DropTestDatabaseAsync(database);
        var sync = Sync(database);
        Assert.True((await sync.SyncAsync(Ct)).Succeeded);

        using var watcher = new DevDatabaseWatcher(sync, repo, new LoggerConfiguration().CreateLogger());
        await watcher.StartAsync(Ct);
        try
        {
            Write(Path.Combine(Core, "Programmability", "Procedures", "core.usp_DevProbe_Get.sql"), Procedure("7"));

            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (await Scalar<int?>(database, "SELECT OBJECT_ID(N'core.usp_DevProbe_Get');") is null && DateTime.UtcNow < deadline)
            {
                await Task.Delay(250, Ct);
            }

            Assert.NotNull(await Scalar<int?>(database, "SELECT OBJECT_ID(N'core.usp_DevProbe_Get');"));
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }
}
