namespace Erp.Setup.Tests.Sql;

/// <summary>
/// Containerul SQL comun (Erp.Testing.Sql), ca fixture de colectie al acestui assembly. Pe un server existent (ERP_TEST_SQL_SERVER)
/// testele pornesc de la zero ca in container si nu lasa nimic in urma: bazele, joburile SQL Agent, trigger-ul si login-urile lor se sterg
/// la pornire (resturile unei rulari intrerupte) si la oprire.
/// </summary>
public sealed class SqlServerFixture : SqlServerTestServer, IAsyncLifetime
{
    /// <summary>
    /// Bazele acestui assembly. Lista e explicita (nu ERP_IT_%), pentru ca testele de modul ruleaza in paralel pe acelasi server
    /// cu bazele lor ERP_IT_*; un test Setup cu o baza noua o adauga aici.
    /// </summary>
    private static readonly string[] Databases =
    [
        "ADMIN", "ADMIN2", "ADMINBAD", "ADMINLOG", "ADOPT", "APP", "BOOT", "CHECKS", "CI", "CREATE", "CS", "DATA", "DEADLOCK", "DEVSYNC", "DEVSYNC_FAIL",
        "DEVSYNC_OTHER", "DEVSYNC_REBUILD", "DEVSYNC_SAMPLE", "DEVSYNC_WATCH", "DPKEYS", "DPKEYS2", "EMPTY", "FAIL", "FILES", "FLOW", "GUARD", "HANGFIRE", "HASDATA",
        "INSTRESUME", "JOBFAIL", "JOBS", "JOBS2", "KITNEW", "KITUP", "LIC", "LICAPP", "LICDATES", "MAINT", "NEW", "NOROLE", "NOSA", "OWNER", "REPAIR", "REPO",
        "RERUN", "RESUME", "STATE", "STATE2", "SV_FAIL", "SV_FORMAT", "SV_INSTALL", "SV_UPGRADE", "SYSTEM", "THROW", "UPG", "UPGBAK", "UPGOK", "UPGOK_UPG", "UPGSAME",
        "UPGSNAP", "WRONGCOLL",
    ];

    public async ValueTask InitializeAsync()
    {
        await StartAsync();
        await CleanAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await CleanAsync();
        await StopAsync();
    }

    private async Task CleanAsync()
    {
        if (!IsExternal)
        {
            return;
        }

        await ExecuteAsync("""
            DECLARE @job sysname;
            DECLARE jobs CURSOR LOCAL FAST_FORWARD FOR SELECT name FROM msdb.dbo.sysjobs WHERE name LIKE N'ERP ERP[_]IT[_]%';
            OPEN jobs;
            FETCH NEXT FROM jobs INTO @job;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                EXEC msdb.dbo.sp_delete_job @job_name = @job, @delete_unused_schedule = 1;
                FETCH NEXT FROM jobs INTO @job;
            END;
            """);

        // Trigger-ul de server al testului de deadlock, inaintea bazelor: ar opri stergerea lor (ALTER DATABASE … SET SINGLE_USER).
        await ExecuteAsync("DROP TRIGGER IF EXISTS erp_it_deadlock ON ALL SERVER;");
        foreach (var name in Databases)
        {
            await DropTestDatabaseAsync("ERP_IT_" + name);
        }

        await ExecuteAsync("""
            DECLARE @login sysname, @sql nvarchar(max);
            DECLARE logins CURSOR LOCAL FAST_FORWARD FOR SELECT name FROM sys.server_principals WHERE name LIKE N'erp[_]it[_]%' AND type = 'S';
            OPEN logins;
            FETCH NEXT FROM logins INTO @login;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM sys.dm_exec_sessions WHERE login_name = @login)
                BEGIN
                    SET @sql = N'DROP LOGIN ' + QUOTENAME(@login) + N';';
                    EXEC (@sql);
                END;
                FETCH NEXT FROM logins INTO @login;
            END;
            """);

        // Backup-urile testelor de joburi si de actualizare (xp_delete_file sterge doar fisiere de backup, si in subfoldere).
        foreach (var folder in new[] { "erp-backup-it", "erp-upgrade-it", "erp-state-it" })
        {
            foreach (var extension in new[] { "bak", "trn" })
            {
                try
                {
                    await ExecuteAsync($"EXEC master.dbo.xp_delete_file 0, N'{DataFolder(folder)}', N'{extension}', N'2999-01-01', 1;");
                }
                catch (Microsoft.Data.SqlClient.SqlException)
                {
                    // Folderul lipseste: nimic de sters.
                }
            }
        }
    }
}

/// <summary>Un singur container SQL pentru toate clasele de integrare.</summary>
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}
