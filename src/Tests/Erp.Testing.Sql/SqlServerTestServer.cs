using System.Collections.Concurrent;
using Erp.Setup.Core.Checks;
using Erp.Setup.Sql;
using Erp.Setup.Sql.Database;
using Erp.Setup.Sql.Logins;
using Erp.Setup.Sql.Probes;
using Microsoft.Data.SqlClient;
using Serilog;
using Testcontainers.MsSql;

namespace Erp.Testing.Sql;

public static class TestPaths
{
    public static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Erp.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Rădăcina depozitului nu a fost găsită.");
    }

    public static string BootstrapDirectory() => Path.Combine(RepositoryRoot(), "src", "Setup", "Erp.Setup.Sql", "Database", "Bootstrap");
}

/// <summary>
/// SQL Server 2022 real in container, cu collation-ul serverului SQL_Latin1_General_CP1_CS_AS (TST-09): ERP-ul cere un server case
/// sensitive (installer-ul refuza serverele case insensitive, 08 C-21, D33), deci testele nu ruleaza pe un server CI.
/// Fiecare proiect de teste il foloseste printr-un fixture propriu, de colectie sau de asamblare (xUnit cere fixture-ul in assembly-ul testelor).
/// Optional, pentru masinile fara Docker: ERP_TEST_SQL_SERVER = un SQL Server existent (Windows sau Linux, orice colatie a serverului),
/// operatorul cu autentificare Windows si sysadmin; bazele de test (doar ERP_IT_*) se recreeaza la fiecare rulare. Erp.Setup.Tests
/// creeaza si login-uri SQL (erp_it_*) si joburi SQL Agent, deci serverul cere autentificarea mixta si SQL Agent pornit.
/// </summary>
public class SqlServerTestServer
{
    public const string Image = "mcr.microsoft.com/mssql/server:2022-latest";
    public const string ExternalServerVariable = "ERP_TEST_SQL_SERVER";

    /// <summary>Imaginea containerului, in locul celei implicite (de exemplu mcr.microsoft.com/mssql/server:2025-latest).</summary>
    public const string ImageVariable = "ERP_TEST_SQL_IMAGE";

    /// <summary>Colatia serverului din container (MSSQL_COLLATION), in locul celei implicite (DefaultCollation).</summary>
    public const string CollationVariable = "ERP_TEST_SQL_COLLATION";

    /// <summary>Colatia implicita a serverului din container: case sensitive, ca la client (D33).</summary>
    public const string DefaultCollation = "SQL_Latin1_General_CP1_CS_AS";

    /// <summary>
    /// "1" = imaginea din ERP_TEST_SQL_IMAGE are deja colatia ceruta (pregatita de build/test-sql.ps1 cu docker commit): containerul
    /// porneste fara MSSQL_COLLATION, deci fara repornirea pentru colatie; colatia se verifica oricum la pornire.
    /// </summary>
    public const string BakedVariable = "ERP_TEST_SQL_BAKED";

    /// <summary>Parola sa a imaginii pregatite (fixata la crearea ei; MSSQL_SA_PASSWORD nu mai are efect pe un master existent).</summary>
    public const string SaPasswordVariable = "ERP_TEST_SQL_SA_PASSWORD";

    /// <summary>
    /// Volumul Docker cu bazele-sablon, comun containerelor unei rulari si pastrat intre rulari: un container care gaseste acolo sablonul
    /// scripturilor curente (TemplateKey) il restaureaza in loc sa ruleze din nou cele peste 1.000 de scripturi.
    /// </summary>
    public const string TemplateVolumeVariable = "ERP_TEST_SQL_TEMPLATE_VOLUME";

    /// <summary>"1" = procesul acesta scrie sablonul in volum (numai rularea de pregatire din build/test-sql.ps1, ca doua containere sa nu scrie acelasi fisier).</summary>
    public const string TemplateWriteVariable = "ERP_TEST_SQL_TEMPLATE_WRITE";

    private const string TemplateFolder = "/var/opt/mssql/erp-template";
    private bool sharedTemplates;

    private readonly string? externalServer = Environment.GetEnvironmentVariable(ExternalServerVariable) is { Length: > 0 } server ? server : null;
    private MsSqlContainer? container;
    private readonly ConcurrentDictionary<string, byte> createdDatabases = new(StringComparer.Ordinal);

    public string Server { get; private set; } = string.Empty;

    public string? SaPassword { get; private set; }

    /// <summary>Serverul vine din ERP_TEST_SQL_SERVER, nu din container.</summary>
    public bool IsExternal => externalServer is not null;

    private readonly Lock startGate = new();
    private Task? start;

    private const int StartAttempts = 3;

    /// <summary>
    /// Porneste serverul o singura data, oricate apeluri ar veni si pe orice drum: fixture-ul de colectie il porneste la inceput, iar cel de
    /// asamblare la prima baza ceruta (un fixture de asamblare se creeaza si la rularea testelor unitare, care nu au nevoie de Docker).
    /// Rezultatul primei porniri se pastreaza, inclusiv esecul: clasele urmatoare il primesc pe acelasi, fara alt container.
    /// </summary>
    public Task StartAsync()
    {
        lock (startGate)
        {
            return start ??= StartCoreAsync();
        }
    }

    private async Task StartCoreAsync()
    {
        if (externalServer is not null)
        {
            Server = externalServer;
            return;
        }

        // Optional, alt server in container (de exemplu copia masinii de dezvoltare: SQL Server 2025 cu colatia CS_AS, build/test-sql.ps1 -Server dev).
        var image = Environment.GetEnvironmentVariable(ImageVariable) is { Length: > 0 } custom ? custom : Image;
        var containerBuilder = new MsSqlBuilder(image).WithEnvironment("MSSQL_AGENT_ENABLED", "true");
        var collation = Environment.GetEnvironmentVariable(CollationVariable) is { Length: > 0 } requested ? requested : DefaultCollation;
        var baked = Environment.GetEnvironmentVariable(BakedVariable) == "1";
        if (!baked)
        {
            containerBuilder = containerBuilder.WithEnvironment("MSSQL_COLLATION", collation);
        }

        if (Environment.GetEnvironmentVariable(SaPasswordVariable) is { Length: > 0 } saPassword)
        {
            containerBuilder = containerBuilder.WithPassword(saPassword);
        }

        if (Environment.GetEnvironmentVariable(TemplateVolumeVariable) is { Length: > 0 } volume)
        {
            containerBuilder = containerBuilder.WithVolumeMount(volume, TemplateFolder);
            sharedTemplates = true;
        }

        // Containerul cade uneori chiar la pornire (sqlservr oprit in primele secunde, SQL Server 2025, 22.12.2026): pornirea se reincearca
        // cu un container nou, ca o cadere trecatoare sa nu pice toate clasele partii. Asteptarea colatiei, de mai jos, nu se reia.
        for (var attempt = 1; ; attempt++)
        {
            container = containerBuilder.Build();
            try
            {
                await container.StartAsync();
                break;
            }
            catch (Exception error) when (attempt < StartAttempts)
            {
                await Console.Error.WriteLineAsync($"Containerul SQL nu a pornit (incercarea {attempt} din {StartAttempts}): {error.Message}");
                await container.DisposeAsync();
                container = null;
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
            }
        }

        var builder = new SqlConnectionStringBuilder(container.GetConnectionString());
        Server = builder.DataSource;
        SaPassword = builder.Password;
        // Imaginea pregatita nu se mai reporneste: ajunge o verificare a colatiei, fara cele 10 secunde de stabilitate.
        await WaitForCollationRestartAsync(builder, collation, baked ? TimeSpan.Zero : TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Cu MSSQL_COLLATION, serverul raspunde o data, apoi se reporneste pentru schimbarea colatiei; testele pornite in acel interval pierd sesiunea
    /// („session is in the kill state”, CI 05.12.2026). Gata = colatia ceruta, cu aceeasi ora de pornire a serverului la verificari timp de 10 secunde.
    /// </summary>
    private static async Task WaitForCollationRestartAsync(SqlConnectionStringBuilder builder, string collation, TimeSpan stableFor)
    {
        var probe = new SqlConnectionStringBuilder(builder.ConnectionString) { InitialCatalog = "master", Pooling = false, ConnectTimeout = 5 };
        var deadline = DateTime.UtcNow.AddMinutes(4);
        (DateTime Started, DateTime Since)? stable = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var connection = new SqlConnection(probe.ConnectionString);
                await connection.OpenAsync();
                await using var command = new SqlCommand(
                    "SELECT CAST(SERVERPROPERTY('Collation') AS nvarchar(128)), (SELECT sqlserver_start_time FROM sys.dm_os_sys_info);", connection);
                await using var reader = await command.ExecuteReaderAsync();
                await reader.ReadAsync();
                var (current, started) = (reader.GetString(0), reader.GetDateTime(1));
                if (current != collation)
                {
                    stable = null;
                }
                else if (stable is { } s && s.Started == started)
                {
                    if (DateTime.UtcNow - s.Since >= stableFor)
                    {
                        SqlConnection.ClearAllPools();
                        return;
                    }
                }
                else
                {
                    stable = (started, DateTime.UtcNow);
                }
            }
            catch (SqlException)
            {
                stable = null;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        throw new InvalidOperationException($"Serverul din container nu a ajuns la colatia {collation} in 4 minute.");
    }

    public async ValueTask StopAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
            return;
        }

        // Containerul nu a pornit (Docker oprit si fara ERP_TEST_SQL_SERVER): nu e nimic de curatat; eroarea reala e cea de la pornire,
        // nu una de conexiune fara parola aici.
        // La fel cand serverul nu a fost cerut de niciun test (fixture de asamblare la o rulare numai cu teste unitare).
        if (externalServer is null || Server.Length == 0)
        {
            return;
        }

        // Pe un server existent backup-ul sablonului nu ramane in urma (xp_delete_file sterge doar backup-uri).
        if (template is { } done)
        {
            try
            {
                await ExecuteAsync($"EXEC master.dbo.xp_delete_file 0, N'{done.Backup}';");
            }
            catch (SqlException)
            {
                // Un fisier ramas nu strica nimic: rularea urmatoare are alt nume.
            }
        }

        // Bazele acestui proces nu raman pe server dupa rulare; nici sabloanele ramase de la rulari intrerupte (mai vechi de 3 ore,
        // ca sa nu atinga sablonul altui proiect de teste care ruleaza acum in paralel).
        foreach (var database in createdDatabases.Keys)
        {
            await TryDropAsync(database);
        }

        await TryDropStaleTemplatesAsync();
    }

    private async Task TryDropAsync(string database)
    {
        try
        {
            await DropTestDatabaseAsync(database);
        }
        catch (SqlException)
        {
            // O baza ramasa (de exemplu folosita inca) se sterge la rularea urmatoare.
        }
    }

    private async Task TryDropStaleTemplatesAsync()
    {
        var stale = new List<string>();
        await using (var connection = new SqlConnection(ConnectionString("master")))
        {
            await connection.OpenAsync();
            await using var command = new SqlCommand(
                "SELECT name FROM sys.databases WHERE name LIKE N'ERP[_]IT[_]TPL[_]%' AND create_date < DATEADD(HOUR, -3, GETDATE());", connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                stale.Add(reader.GetString(0));
            }
        }

        foreach (var database in stale)
        {
            await TryDropAsync(database);
        }
    }

    /// <summary>Tinta operatorului; in container autentificarea e SQL (vezi <see cref="Credentials"/>), altfel Windows.</summary>
    public SqlTarget Target(string database) => new(Server, database, "IT", TrustServerCertificate: true);

    /// <summary>
    /// Installer-ul foloseste doar Windows authentication (08, D3); containerul Linux nu o are, deci testele inlocuiesc
    /// autentificarea cu un login SQL. Pe un server extern (ERP_TEST_SQL_SERVER) operatorul implicit ramane contul Windows;
    /// un login sau o parola cerute explicit (operatorul fara sysadmin, parola gresita) se folosesc ca autentificare SQL.
    /// </summary>
    public Action<SqlConnectionStringBuilder>? Credentials(string login = "sa", string? password = null)
    {
        if (externalServer is not null && login == "sa" && password is null)
        {
            return null;
        }

        var secret = password ?? SaPassword;
        return builder =>
        {
            builder.IntegratedSecurity = false;
            builder.UserID = login;
            builder.Password = secret;
        };
    }

    /// <summary>Operatorul installer-ului (implicit sa).</summary>
    public SqlOperator Operator(ILogger? log = null, string login = "sa", string? password = null) =>
        new(Target("master"), log ?? new LoggerConfiguration().CreateLogger(), Credentials(login, password));

    public SqlServerConnector Connector(string login = "sa", string? password = null) => new(Credentials(login, password));

    /// <summary>
    /// Un folder sub folderul implicit de date al serverului (fara separator la final), cu separatorul serverului:
    /// /var/opt/mssql/data/... in container, D:\...\DATA\... pe un server Windows. Fara nume, folderul de date insusi.
    /// </summary>
    public string DataFolder(string? name = null)
    {
        using var connection = new SqlConnection(ConnectionString("master"));
        connection.Open();
        using var command = new SqlCommand("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260));", connection);
        var root = (string)command.ExecuteScalar()!;
        var separator = root.Contains('/', StringComparison.Ordinal) ? '/' : '\\';
        var trimmed = root.TrimEnd('/', '\\');
        return string.IsNullOrEmpty(name) ? trimmed : trimmed + separator + name.Replace('/', separator);
    }

    /// <summary>Colatia serverului (in container DefaultCollation sau ERP_TEST_SQL_COLLATION; pe un server extern, cea instalata).</summary>
    public string ServerCollation()
    {
        using var connection = new SqlConnection(ConnectionString("master"));
        connection.Open();
        using var command = new SqlCommand("SELECT CAST(SERVERPROPERTY('Collation') AS nvarchar(128));", connection);
        return (string)command.ExecuteScalar()!;
    }

    /// <summary>Sirul de conexiune ca sa la o baza anume.</summary>
    public string ConnectionString(string database) =>
        SqlServerConnector.BuildOperatorConnectionString(Target(database), database, Credentials()).ConnectionString;

    // Cu 8 servere in containere deodata, CreateErpDatabaseAsync si DropTestDatabaseAsync au depasit cele 30 de secunde implicite ale
    // comenzii („Execution Timeout Expired”, R206, 23–24.12.2026); la creare nu se stie care comanda. Timpul lung e pus pe comenzile
    // care asteapta discul: RESTORE si scrierea de dupa el, BACKUP-ul sablonului, stergerea (cu rollback-ul sesiunilor inchise fortat).
    // Cinci minute: o operatie inceata nu e un test picat; una care chiar esueaza ramane eroare.
    private const int DatabaseTimeoutSeconds = 300;

    /// <param name="commandTimeout">Secunde; implicit cele 30 ale SqlClient.</param>
    public async Task ExecuteAsync(string sql, string database = "master", int? commandTimeout = null)
    {
        await using var connection = new SqlConnection(ConnectionString(database));
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        if (commandTimeout is { } seconds)
        {
            command.CommandTimeout = seconds;
        }

        await command.ExecuteNonQueryAsync();
    }

    private readonly SemaphoreSlim templateLock = new(1, 1);
    private (string Backup, string DataFile, string LogFile)? template;

    /// <summary>
    /// Baza ERP completa, cu aceiasi pasi ca installer-ul (I-06, I-07, I-09…I-11): baza case sensitive, bootstrap,
    /// migratiile, obiectele programabile si datele livrate din depozit. Intoarce sirul de conexiune ca sa.
    /// Baza se construieste o singura data pe proces (sablonul, pastrat ca backup), apoi fiecare apel o restaureaza sub numele cerut:
    /// 1–2 s in loc de ~10 s pentru cele peste 1.000 de scripturi (durata CI-ului de integrare SQL, 03.12.2026). Fiecare clasa de
    /// teste are in continuare baza ei; ErpInstallId se regenereaza, ca la o instalare noua.
    /// </summary>
    public async Task<string> CreateErpDatabaseAsync(string database, CancellationToken ct)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(database, "^ERP_IT_[A-Z0-9_]+$"))
        {
            throw new InvalidOperationException($"Bazele de test se numesc ERP_IT_*, nu {database}.");
        }

        await StartAsync();

        if (externalServer is not null)
        {
            await DropTestDatabaseAsync(database);
        }

        createdDatabases.TryAdd(database, 0);
        var (backup, dataFile, logFile) = await TemplateAsync(ct);
        var dataPath = await ScalarAsync("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260));");
        var logPath = await ScalarAsync("SELECT CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(260));");
        await ExecuteAsync($"""
            RESTORE DATABASE [{database}] FROM DISK = N'{backup}'
            WITH MOVE N'{dataFile}' TO N'{dataPath}{database}.mdf', MOVE N'{logFile}' TO N'{logPath}{database}_log.ldf', RECOVERY, REPLACE;
            """, commandTimeout: DatabaseTimeoutSeconds);
        await ExecuteAsync($"EXEC sys.sp_updateextendedproperty @name = N'ErpInstallId', @value = N'{Guid.NewGuid()}';", database, DatabaseTimeoutSeconds);
        return ConnectionString(database);
    }

    private async Task<(string Backup, string DataFile, string LogFile)> TemplateAsync(CancellationToken ct)
    {
        await templateLock.WaitAsync(ct);
        try
        {
            if (template is { } ready)
            {
                return ready;
            }

            // Sablonul scripturilor curente, construit deja de alt container (volumul comun): se restaureaza direct.
            var shared = sharedTemplates ? $"{TemplateFolder}/{TemplateKey()}.bak" : null;
            if (shared is not null && await SharedTemplateAsync(shared) is { } cached)
            {
                template = cached;
                return cached;
            }

            var name = "ERP_IT_TPL_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            await BuildErpDatabaseAsync(name, ct);
            var backupFolder = await ScalarAsync("SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(260));");
            var separator = backupFolder.Contains('/', StringComparison.Ordinal) ? '/' : '\\';
            var backup = backupFolder.TrimEnd('/', '\\') + separator + name + ".bak";
            if (shared is not null && Environment.GetEnvironmentVariable(TemplateWriteVariable) == "1")
            {
                // Sabloanele scripturilor vechi nu se mai folosesc: volumul pastreaza numai sablonul curent.
                await ExecuteAsync($"EXEC master.dbo.xp_delete_file 0, N'{TemplateFolder}/', N'bak', N'2999-01-01', 0;");
                backup = shared;
            }

            var dataFile = await ScalarAsync($"SELECT name FROM sys.master_files WHERE database_id = DB_ID(N'{name}') AND type = 0;");
            var logFile = await ScalarAsync($"SELECT name FROM sys.master_files WHERE database_id = DB_ID(N'{name}') AND type = 1;");
            await ExecuteAsync($"BACKUP DATABASE [{name}] TO DISK = N'{backup}' WITH COPY_ONLY, INIT, FORMAT;", commandTimeout: DatabaseTimeoutSeconds);
            await DropTestDatabaseAsync(name);
            template = (backup, dataFile, logFile);
            return template.Value;
        }
        finally
        {
            templateLock.Release();
        }
    }

    /// <summary>
    /// Cheia sablonului: scripturile bazei (bootstrap, migratii, obiecte programabile, seed) si versiunea codului care le ruleaza.
    /// Orice schimbare a lor da alta cheie, deci alt sablon.
    /// </summary>
    private static string TemplateKey()
    {
        // Scripturile se citesc direct din depozit, cu numele lor din kit: fara o copie temporara a celor ~1.700 de fisiere in fiecare proces.
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        hash.AppendData(typeof(MigrationRunner).Assembly.ManifestModule.ModuleVersionId.ToByteArray());
        hash.AppendData(typeof(SqlServerTestServer).Assembly.ManifestModule.ModuleVersionId.ToByteArray());
        var bootstrap = TestPaths.BootstrapDirectory();
        var files = Directory.EnumerateFiles(bootstrap, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(file => (Name: "bootstrap/" + Path.GetRelativePath(bootstrap, file).Replace('\\', '/'), Path: file))
            .Concat(Erp.DevDatabase.Sync.RepositoryScripts.Enumerate(TestPaths.RepositoryRoot()).Select(s => (Name: s.KitPath, Path: s.SourcePath)));
        foreach (var (name, path) in files)
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(name));
            hash.AppendData(File.ReadAllBytes(path));
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..32];
    }

    /// <summary>Sablonul din volumul comun, daca exista si e un backup intreg (o scriere intrerupta lasa un fisier pe care nu ne bazam).</summary>
    private async Task<(string Backup, string DataFile, string LogFile)?> SharedTemplateAsync(string backup)
    {
        try
        {
            await using var connection = new SqlConnection(ConnectionString("master"));
            await connection.OpenAsync();
            await using (var exists = new SqlCommand("DECLARE @e int; EXEC master.dbo.xp_fileexist @file, @e OUTPUT; SELECT @e;", connection))
            {
                exists.Parameters.AddWithValue("@file", backup);
                if ((int)(await exists.ExecuteScalarAsync())! != 1)
                {
                    return null;
                }
            }

            await using (var verify = new SqlCommand($"RESTORE VERIFYONLY FROM DISK = N'{backup}';", connection) { CommandTimeout = 120 })
            {
                await verify.ExecuteNonQueryAsync();
            }

            string? dataFile = null, logFile = null;
            await using var list = new SqlCommand($"RESTORE FILELISTONLY FROM DISK = N'{backup}';", connection);
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var (logicalName, type) = (reader.GetString(reader.GetOrdinal("LogicalName")), reader.GetString(reader.GetOrdinal("Type")));
                if (type == "D")
                {
                    dataFile = logicalName;
                }
                else if (type == "L")
                {
                    logFile = logicalName;
                }
            }

            return dataFile is not null && logFile is not null ? (backup, dataFile, logFile) : null;
        }
        catch (SqlException)
        {
            return null;
        }
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task BuildErpDatabaseAsync(string database, CancellationToken ct)
    {
        var sql = Operator();
        await new DatabaseCreator(sql).CreateAsync(new DatabaseCreateOptions(database, "IT", Guid.NewGuid(), null, null, 256, 256), ct);
        await new BootstrapRunner(sql).RunAsync(database, TestPaths.BootstrapDirectory(), ct);
        using var kit = TempKitDatabase.FromRepository();
        var scripts = KitScripts.Load(kit.Root);
        var runner = new MigrationRunner(sql.Log);
        var connectionString = ConnectionString(database);
        runner.RunMigrations(connectionString, scripts);
        runner.RunProgrammability(connectionString, scripts);
        runner.RunSeed(connectionString, scripts);
    }

    /// <summary>
    /// Echivalentul identitatii aplicatiei (08, 5.8, I-11) in containerul Linux, unde loginurile Windows nu exista: un login SQL cu
    /// acelasi utilizator si aceleasi roluri ca loginul Windows real (fara db_owner). Intoarce sirul de conexiune al aplicatiei.
    /// </summary>
    public async Task<string> CreateAppLoginAsync(string database, string login, CancellationToken ct)
    {
        var password = "It#" + Guid.NewGuid().ToString("N") + "aA1!";
        await ExecuteAsync($"""
            IF SUSER_ID(N'{login}') IS NULL CREATE LOGIN [{login}] WITH PASSWORD = N'{password}', CHECK_POLICY = OFF;
            ELSE ALTER LOGIN [{login}] WITH PASSWORD = N'{password}';
            """);
        await new LoginManager(Operator()).EnsureUsersAsync(database, [new AppPrincipal(login, "erp_app")], ct);
        var builder = new SqlConnectionStringBuilder(ConnectionString(database))
        {
            IntegratedSecurity = false,
            UserID = login,
            Password = password,
            ApplicationName = "ERP-IT-App",
        };
        return builder.ConnectionString;
    }

    /// <summary>Pe un server existent (ERP_TEST_SQL_SERVER) se sterg doar bazele de test ERP_IT_*; snapshot-urile lor se sterg intai.</summary>
    public async Task DropTestDatabaseAsync(string database)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(database, "^ERP_IT_[A-Z0-9_]+$"))
        {
            throw new InvalidOperationException($"Se pot șterge doar bazele de test ERP_IT_*, nu {database}.");
        }

        await ExecuteAsync($"""
            DECLARE @snapshot sysname, @drop nvarchar(400);
            WHILE 1 = 1
            BEGIN
                SET @snapshot = (SELECT TOP (1) name FROM sys.databases WHERE source_database_id = DB_ID(N'{database}'));
                IF @snapshot IS NULL BREAK;
                SET @drop = N'DROP DATABASE ' + QUOTENAME(@snapshot) + N';';
                EXEC (@drop);
            END;
            IF DB_ID(N'{database}') IS NOT NULL AND (SELECT source_database_id FROM sys.databases WHERE name = N'{database}') IS NOT NULL
                DROP DATABASE [{database}];
            ELSE IF DB_ID(N'{database}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{database}];
            END;
            """, commandTimeout: DatabaseTimeoutSeconds);
    }
}
