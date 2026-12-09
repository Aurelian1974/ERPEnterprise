using Erp.Setup.Core;
using Erp.Setup.Core.Answers;
using Erp.Setup.Core.Health;
using Erp.Setup.Core.Kit;
using Erp.Setup.Core.State;
using Erp.Setup.Core.Steps;
using Erp.Setup.Engine;
using Erp.Setup.Sql;
using Erp.Setup.Tests.Checks;
using Microsoft.Data.SqlClient;
using Serilog;

namespace Erp.Setup.Tests.Sql;

/// <summary>
/// Actualizarea cu revenire automata (08, 10.2), „Repară” (11.1) si „Resetează accesul administratorului” (11.3) pe SQL Server real,
/// cu operatiile Windows simulate. Partea Windows reala (IIS, serviciu, app_offline.htm) a IA-10 ramane E2E pe masini virtuale.
/// Instalarea 2027.1.0 de la care porneste fiecare test ruleaza o singura data, prin planul real; testele urmatoare o readuc din
/// backup-ul ei si din copia folderului de date (instalarea insasi e subiectul InstallResumeIntegrationTests, nu al acestei clase).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UpgradeIntegrationTests(SqlServerFixture sql) : IDisposable
{
    private const string Instance = "ITUPG";
    private const string Database = "ERP_IT_UPG";
    private const string GoodMigration = "migrations/core/2099.01.001_Add_UpgradeProbe.sql";
    private const string DefectiveMigration = "migrations/core/2099.01.002_Defect.sql";

    // Comune testelor clasei, ca instalarea de pornire: cheia licentei salvate in baza si certificatele „create” la instalare.
    private static readonly TestLicenses Licenses = new();
    private static readonly FakeWindowsSetup Windows = new();
    private static Task<Baseline>? baseline;

    private readonly TestLicenses licenses = Licenses;
    private readonly FakeWindowsSetup windows = Windows;
    private readonly List<TempKitDatabase> kits = [];
    private readonly string dataRoot = Path.Combine(Path.GetTempPath(), "erp-upgrade-" + Guid.NewGuid().ToString("N"));
    private readonly CapturingSink logSink = new();
    private readonly RecordingReporter reporter = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string BackupFolder => sql.DataFolder("erp-upgrade-it");

    private ILogger Log => new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(logSink).CreateLogger();

    public void Dispose()
    {
        kits.ForEach(k => k.Dispose());
        if (Directory.Exists(dataRoot))
        {
            Directory.Delete(dataRoot, recursive: true);
        }
    }

    private static TempKitDatabase NewKit(params string[] extraMigrations)
    {
        // Kitul are numai Nucleul si autentificarea: testele verifica actualizarea si revenirea, nu scripturile modulelor.
        var kit = TempKitDatabase.FromRepository("core", "ids");
        foreach (var file in Directory.EnumerateFiles(TestPaths.BootstrapDirectory(), "*.sql"))
        {
            kit.Add($"bootstrap/{Path.GetFileName(file)}", File.ReadAllText(file));
        }

        foreach (var migration in extraMigrations)
        {
            kit.Add(migration, migration == DefectiveMigration
                ? "THROW 50000, N'Migrare defectă intenționat (IA-10).', 1;"
                : "CREATE TABLE core.UpgradeProbe (Id int NOT NULL CONSTRAINT PK_UpgradeProbe PRIMARY KEY);");
        }

        return kit;
    }

    private TempKitDatabase Kit(params string[] extraMigrations)
    {
        var kit = NewKit(extraMigrations);
        kits.Add(kit);
        return kit;
    }

    private static KitManifest Manifest(string version) => CheckFixtures.Manifest with { Version = version };

    private InstallRequest Request(string root, string licenseFile) => new(Instance, @"C:\Program Files\Erp",
        new SqlRequest(sql.Server, Database, null, null, AppIdentity.VirtualAccounts, null),
        new SiteRequest("erp.test.local", 443, true, CertificateKind.Internal, null),
        new BackupRequest(BackupFolder, new TimeOnly(1, 0), 15, 14, DayOfWeek.Saturday, new TimeOnly(2, 0)),
        licenseFile, new HashSet<string>())
    {
        DataRoot = root,
    };

    /// <summary>
    /// Instalarea 2027.1.0 a testului: baza readusa din backup-ul instalarii de pornire si folderul de date copiat din al ei.
    /// Apelurile Windows ale instalarii nu raman in <see cref="FakeWindowsSetup.Calls"/>: testul vede numai ce face el.
    /// </summary>
    private async Task<InstallRequest> InstalledAsync()
    {
        var start = await (baseline ??= InstallBaselineAsync());
        SqlConnection.ClearAllPools();
        await sql.DropTestDatabaseAsync(Database);
        await sql.ExecuteAsync($"RESTORE DATABASE [{Database}] FROM DISK = N'{start.Backup}' WITH RECOVERY, REPLACE;");
        foreach (var file in Directory.EnumerateFiles(start.DataRoot, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dataRoot, Path.GetRelativePath(start.DataRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        windows.Calls.Clear();
        return Request(dataRoot, start.LicenseFile);
    }

    /// <summary>Instalarea 2027.1.0 prin plan (loginurile Windows, I-11, nu exista in container), o data pe clasa.</summary>
    private async Task<Baseline> InstallBaselineAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "erp-upgrade-start-" + Guid.NewGuid().ToString("N"));
        var kit = NewKit();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            kit.Dispose();
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        };

        await sql.DropTestDatabaseAsync(Database);
        var request = Request(root, CheckFixtures.WriteTemp(licenses.Create(TestLicenses.Payload())));
        var session = InstallSession.ForTests(request, Manifest("2027.1.0"), kit.Root, sql.Operator(Log), sqlIsExpress: true, backupFolder: BackupFolder);
        var result = await Run(PlanBuilder.Install(session, windows, licenses.Reader, TimeProvider.System), session);
        Assert.True(result.Succeeded, string.Join("; ", result.Steps.Select(s => $"{s.StepId} {s.Result.Outcome} {s.Result.Message}")));

        var backup = BackupFolder + (BackupFolder.Contains('/', StringComparison.Ordinal) ? '/' : '\\') + Database + "_start.bak";
        await sql.ExecuteAsync($"EXEC master.dbo.xp_create_subdir N'{BackupFolder}';");
        await sql.ExecuteAsync($"BACKUP DATABASE [{Database}] TO DISK = N'{backup}' WITH COPY_ONLY, INIT, FORMAT;");
        return new Baseline(root, backup, kit.Root, request.LicenseFile);
    }

    private async Task<OrchestrationResult> Run(IReadOnlyList<PlannedStep> plan, IStepJournal journal)
    {
        var steps = plan.Select(p => p.Step.Id == "I-11"
            ? new PlannedStep(new DelegateStep("I-11", p.Step.Title, (_, _) => Task.FromResult(StepResult.Skipped("container Linux"))), p.FailureExitCode)
            : p).ToList();
        return await new StepOrchestrator(reporter, journal).RunAsync(steps, new SetupContext { Log = Log, KitRoot = dataRoot, Unattended = true }, Ct);
    }

    private async Task<UpgradeOutcome> UpgradeAsync(InstallRequest request, bool useSnapshot, params string[] migrations)
    {
        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        var session = UpgradeSession.ForTests(request, state, Manifest("2027.2.0"), Kit(migrations).Root, sql.Operator(Log), BackupFolder, useSnapshot);
        return await new UpgradeRunner(session, windows, licenses.Reader, TimeProvider.System, reporter)
            .RunAsync(new SetupContext { Log = Log, KitRoot = dataRoot, Unattended = true }, Ct);
    }

    private async Task<T?> Scalar<T>(string database, string query)
    {
        await using var connection = new SqlConnection(sql.ConnectionString(database));
        await connection.OpenAsync(Ct);
        return await SqlOperator.ScalarAsync<T>(connection, query, Ct);
    }

    private Task<string?> LastMigration() => Scalar<string>(Database, "SELECT TOP (1) ScriptName FROM core.SchemaVersion ORDER BY Id DESC;");

    [Theory]
    [Trait("Criteriu", "08-IA-10")]
    [InlineData(true, "din snapshot")]
    [InlineData(false, "din backup")]
    public async Task Defective_migration_rolls_back_automatically_with_the_database_as_before(bool useSnapshot, string source)
    {
        var request = await InstalledAsync();
        var before = await LastMigration();
        await sql.ExecuteAsync("INSERT INTO core.AuditEntry (OccurredAt, UserId, Action, EntityType, Changes, CorrelationId) " +
            "VALUES (SYSUTCDATETIME(), 1, N'Test.Before', N'Test', N'{}', NEWID());", Database);

        var outcome = await UpgradeAsync(request, useSnapshot, GoodMigration, DefectiveMigration);

        Assert.Equal(ExitCodes.UpgradeFailedRolledBack, outcome.ExitCode);
        Assert.Equal("U-06", outcome.FailedStep);
        Assert.Contains(reporter.Finished, f => f.Id == "R-02" && f.Result.Message!.Contains(source, StringComparison.Ordinal));
        Assert.Equal(before, await LastMigration());
        Assert.Null(await Scalar<int?>(Database, "SELECT OBJECT_ID(N'core.UpgradeProbe');"));
        Assert.Equal(1, await Scalar<int>(Database, "SELECT COUNT(*) FROM core.AuditEntry WHERE Action = N'Test.Before';"));
        Assert.Equal("MULTI_USER", await Scalar<string>("master", $"SELECT user_access_desc FROM sys.databases WHERE name = N'{Database}';"));
        Assert.Equal(0, await Scalar<int>("master", $"SELECT COUNT(*) FROM sys.databases WHERE name = N'{Database}_UPG';"));

        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        Assert.Equal(InstanceLifecycle.Installed, state.State);
        Assert.Equal("2027.1.0", state.CurrentVersion);
        Assert.False(File.Exists(UpgradeState.PathFor(dataRoot, request.Instance)));
        Assert.Contains("SwitchVersion 2027.1.0", windows.Calls);
        Assert.Contains("RemoveAppOffline 2027.1.0", windows.Calls);
        Assert.Contains("ClearMaintenanceFlag", windows.Calls);
    }

    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task Successful_upgrade_keeps_the_data_and_moves_to_the_new_version()
    {
        var request = await InstalledAsync();

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal(ExitCodes.Success, outcome.ExitCode);
        Assert.Equal("core/2099.01.001_Add_UpgradeProbe.sql", await LastMigration());
        Assert.Equal(1, await Scalar<int>(Database, "SELECT COUNT(*) FROM ids.UserAccount;"));
        Assert.Equal(0, await Scalar<int>("master", $"SELECT COUNT(*) FROM sys.databases WHERE name = N'{Database}_UPG';"));
        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        Assert.Equal(("2027.2.0", InstanceLifecycle.Installed), (state.CurrentVersion, state.State));
        Assert.Equal(["2027.1.0"], state.PreviousVersions);
        Assert.Single(state.UpgradeBackups);
        Assert.Contains("SwitchVersion 2027.2.0", windows.Calls);
        Assert.Contains("Health 2027.2.0", windows.Calls);
    }

    [Fact]
    public async Task Same_or_older_kit_is_refused_with_code_72_without_changes()
    {
        var request = await InstalledAsync();
        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        var kit = (await baseline!).KitRoot;
        var session = UpgradeSession.ForTests(request, state, Manifest("2027.1.0"), kit, sql.Operator(Log), BackupFolder, useSnapshot: true);

        var outcome = await new UpgradeRunner(session, windows, licenses.Reader, TimeProvider.System, reporter)
            .RunAsync(new SetupContext { Log = Log, KitRoot = dataRoot, Unattended = true }, Ct);

        Assert.Equal(ExitCodes.UnsupportedUpgradeVersion, outcome.ExitCode);
        Assert.DoesNotContain(windows.Calls, c => c.StartsWith("EnterMaintenance", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "08-IA-14")]
    public async Task Repair_keeps_users_and_the_data_protection_certificate_and_reset_admin_issues_a_new_temporary_password()
    {
        var request = await InstalledAsync();
        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        var kit = (await baseline!).KitRoot;
        var repair = InstallSession.ForTests(request, Manifest("2027.1.0"), kit, sql.Operator(Log), sqlIsExpress: true, backupFolder: BackupFolder,
            mode: SetupMode.Repair);

        var result = await Run(PlanBuilder.Install(repair, windows, licenses.Reader, TimeProvider.System), repair);

        Assert.True(result.Succeeded);
        Assert.Equal(StepOutcome.Skipped, result.Steps.Single(s => s.StepId == "I-14").Result.Outcome);
        // Certificatul HTTPS al instalarii ramane: „Repară” nu creeaza altul.
        Assert.DoesNotContain("CreateInternalHttpsCertificate", windows.Calls);
        Assert.Equal(state.InstallId, InstanceStateStore.Read(repair.StatePath)!.InstallId);
        Assert.Equal(1, await Scalar<int>(Database, "SELECT COUNT(*) FROM ids.UserAccount;"));

        var password = await AdministratorAccess.ResetAsync(state, sql.Operator(Log), "2027.1.0", Ct);

        Assert.Equal(20, password.Length);
        Assert.DoesNotContain(password, logSink.Text);
        Assert.Equal(1, await Scalar<int>(Database,
            "SELECT COUNT(*) FROM ids.UserAccount WHERE UserName = N'administrator' AND MustChangePassword = 1 AND TwoFactorRequired = 1 AND TwoFactorEnabled = 0;"));
        Assert.Equal(1, await Scalar<int>(Database, "SELECT COUNT(*) FROM core.AuditEntry WHERE Action = N'Core.User.EmergencyReset';"));
    }

    /// <summary>Instalarea de pornire: folderul de date, backup-ul bazei, kitul 2027.1.0 si fisierul de licenta.</summary>
    private sealed record Baseline(string DataRoot, string Backup, string KitRoot, string LicenseFile);

    private sealed class RecordingReporter : IStepReporter
    {
        public List<(string Id, StepResult Result)> Finished { get; } = [];

        public void Started(IInstallStep step)
        {
        }

        void IStepReporter.Finished(IInstallStep step, StepResult result, TimeSpan elapsed) => Finished.Add((step.Id, result));
    }
}
