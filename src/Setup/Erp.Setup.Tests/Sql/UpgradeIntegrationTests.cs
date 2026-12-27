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
        windows.HealthFor = null;
        windows.FailsOn = null;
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

    private Task<UpgradeOutcome> UpgradeAsync(InstallRequest request, bool useSnapshot, params string[] migrations) =>
        Runner(request, useSnapshot, migrations).RunAsync(Context(), Ct);

    /// <summary>„Revino la versiunea anterioară”, comanda separata: porneste de la starea scrisa pe disc.</summary>
    private Task<UpgradeOutcome> RollbackAsync(InstallRequest request) => Runner(request, useSnapshot: true, GoodMigration).RollbackAsync(Context(), Ct);

    private UpgradeRunner Runner(InstallRequest request, bool useSnapshot, params string[] migrations) =>
        new(UpgradeSession.ForTests(request, State(request), Manifest("2027.2.0"), Kit(migrations).Root, sql.Operator(Log), BackupFolder, useSnapshot),
            windows, licenses.Reader, TimeProvider.System, reporter);

    /// <summary>„Repară” cu kitul versiunii instalate.</summary>
    private async Task<OrchestrationResult> RepairAsync(InstallRequest request)
    {
        var repair = InstallSession.ForTests(request, Manifest("2027.1.0"), (await baseline!).KitRoot, sql.Operator(Log), sqlIsExpress: true,
            backupFolder: BackupFolder, mode: SetupMode.Repair);
        return await Run(PlanBuilder.Install(repair, windows, licenses.Reader, TimeProvider.System), repair);
    }

    private SetupContext Context() => new() { Log = Log, KitRoot = dataRoot, Unattended = true };

    private InstanceState State(InstallRequest request) => InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;

    /// <summary>
    /// Fisierul de stare nu se mai poate scrie sau sterge pana la <see cref="Release"/>, ca atunci cand e deschis in alt program: in locul lui sta un
    /// folder, refuzat la fel pe orice sistem de operare.
    /// </summary>
    private static void Hold(string path)
    {
        File.Move(path, path + ".held");
        Directory.CreateDirectory(path);
    }

    private static void Release(string path)
    {
        Directory.Delete(path);
        File.Move(path + ".held", path);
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

    /// <summary>
    /// Cod 71: revenirea se opreste la programul vechi (R-01) sau la pornirea lui (R-04), deci operatorul primeste pasii manuali. Comenzile lor, rulate
    /// intocmai, redau baza si accesul normal, din snapshot sau, daca el nu poate fi folosit, din backup; cu un esec dinaintea migrarilor (U-05), baza nu se
    /// restaureaza.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "08-IA-10")]
    [InlineData(true, "SwitchVersion 2027.1.0", "U-09", "Readuceți baza din snapshot: ")]
    [InlineData(true, "SwitchVersion 2027.1.0", "U-09", "Numai dacă snapshot-ul lipsește sau nu poate fi folosit, readuceți baza din backup: ")]
    [InlineData(false, "SwitchVersion 2027.1.0", "U-09", "Readuceți baza din backup: ")]
    [InlineData(true, "DeployBinaries 2027.2.0", "U-05", "Baza nu a fost modificată; redați accesul normal: ")]
    public async Task The_manual_steps_of_a_failed_rollback_give_the_database_back_with_normal_access(bool useSnapshot, string failingCall, string failedStep,
        string instruction)
    {
        var request = await InstalledAsync();
        var before = await LastMigration();
        windows.HealthFor = _ => new HealthCheckOutcome(false, "database: Unhealthy", null);
        windows.FailsOn = call => call == failingCall;

        var outcome = await UpgradeAsync(request, useSnapshot, GoodMigration);

        Assert.Equal((ExitCodes.UpgradeFailedRollbackFailed, failedStep), (outcome.ExitCode, outcome.FailedStep));
        var restore = Assert.Single(outcome.ManualSteps, s => s.StartsWith(instruction, StringComparison.Ordinal));
        Assert.Equal(failedStep == "U-09", restore.Contains("RESTORE DATABASE", StringComparison.Ordinal));
        await sql.ExecuteAsync(restore[instruction.Length..]);
        await sql.ExecuteAsync($"DROP DATABASE IF EXISTS [{Database}_UPG];");

        Assert.Equal(before, await LastMigration());
        Assert.Equal("MULTI_USER", await Scalar<string>("master", $"SELECT user_access_desc FROM sys.databases WHERE name = N'{Database}';"));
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

    /// <summary>
    /// R255: baza readusa la R-02 nu se mai readuce o data, nici de operator (cod 71, versiunea veche nu porneste), nici de „Revino la versiunea
    /// anterioară” rulat dupa aceea: s-ar pierde ce s-a scris intre timp.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task A_database_already_restored_is_never_restored_again()
    {
        var request = await InstalledAsync();
        var before = await LastMigration();
        windows.HealthFor = _ => new HealthCheckOutcome(false, "database: Unhealthy", null);

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal((ExitCodes.UpgradeFailedRollbackFailed, "U-09"), (outcome.ExitCode, outcome.FailedStep));
        Assert.StartsWith("Baza a fost deja readusă; nu o mai restaurați.", outcome.ManualSteps[0], StringComparison.Ordinal);
        Assert.DoesNotContain(outcome.ManualSteps, s => s.Contains("RESTORE DATABASE", StringComparison.Ordinal));
        await WriteAsUserAsync();

        windows.HealthFor = null;
        Assert.Equal(InstanceLifecycle.Maintenance, State(request).State);
        var again = await RollbackAsync(request);

        Assert.Equal(ExitCodes.UpgradeFailedRolledBack, again.ExitCode);
        Assert.Equal(StepOutcome.Skipped, reporter.Finished.Last(f => f.Id == "R-02").Result.Outcome);
        Assert.Equal(before, await LastMigration());
        await AssertUserDataKeptAsync();
    }

    /// <summary>R255: si revenirea se incheie in stare inaintea lui maintenance.flag; daca el nu se poate sterge, ramane un avertisment, nu un cod 71.</summary>
    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task A_rollback_is_closed_before_the_users_can_write_again()
    {
        var request = await InstalledAsync();
        windows.HealthFor = version => version == "2027.2.0" ? new HealthCheckOutcome(false, "database: Unhealthy", null) : null;
        var atTheFlag = StateAtTheFlag(request, call => false);

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal((ExitCodes.UpgradeFailedRolledBack, "U-09"), (outcome.ExitCode, outcome.FailedStep));
        Assert.Equal([(InstanceLifecycle.Installed, "2027.1.0", false)], atTheFlag);
        var finish = reporter.Finished.Single(f => f.Id == "R-06").Result;
        Assert.Equal(StepOutcome.Warning, finish.Outcome);
        Assert.Contains("maintenance.flag (utilizatorii văd încă pagina de mentenanță", finish.Message, StringComparison.Ordinal);
    }

    /// <summary>Starea instalarii si existenta lui upgrade-state.json cand se sterge maintenance.flag; stergerea lui esueaza, ca si <paramref name="others"/>.</summary>
    private List<(InstanceLifecycle State, string? Version, bool Unfinished)> StateAtTheFlag(InstallRequest request, Func<string, bool> others)
    {
        var seen = new List<(InstanceLifecycle, string?, bool)>();
        windows.FailsOn = call =>
        {
            if (call != "ClearMaintenanceFlag")
            {
                return others(call);
            }

            var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
            seen.Add((state.State, state.CurrentVersion, File.Exists(UpgradeState.PathFor(dataRoot, request.Instance))));
            return true;
        };
        return seen;
    }

    private Task WriteAsUserAsync() => sql.ExecuteAsync("INSERT INTO core.AuditEntry (OccurredAt, UserId, Action, EntityType, Changes, CorrelationId) " +
        "VALUES (SYSUTCDATETIME(), 1, N'Test.After', N'Test', N'{}', NEWID());", Database);

    private async Task AssertUserDataKeptAsync() =>
        Assert.Equal(1, await Scalar<int>(Database, "SELECT COUNT(*) FROM core.AuditEntry WHERE Action = N'Test.After';"));

    /// <summary>
    /// R255: la U-10 utilizatorii pot scrie din nou, deci un fisier sau un folder care nu se poate sterge nu mai porneste revenirea: baza si programul
    /// raman pe versiunea noua, iar operatorul afla ce a ramas de sters.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task A_cleanup_that_fails_at_the_end_is_a_warning_and_never_restores_the_database()
    {
        var request = await InstalledAsync();
        var atTheFlag = StateAtTheFlag(request, call => call == "RemoveAppOffline 2027.1.0" || call.StartsWith("PruneVersions", StringComparison.Ordinal));

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal([(InstanceLifecycle.Installed, "2027.2.0", false)], atTheFlag);
        Assert.Equal(ExitCodes.SuccessWithWarnings, outcome.ExitCode);
        Assert.DoesNotContain(reporter.Finished, f => f.Id.StartsWith("R-", StringComparison.Ordinal));
        Assert.Equal("core/2099.01.001_Add_UpgradeProbe.sql", await LastMigration());
        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        Assert.Equal(("2027.2.0", InstanceLifecycle.Installed), (state.CurrentVersion, state.State));
        Assert.False(File.Exists(UpgradeState.PathFor(dataRoot, request.Instance)));

        // Restul curateniei se face, iar avertismentul numeste tot ce a ramas.
        Assert.Equal(0, await Scalar<int>("master", $"SELECT COUNT(*) FROM sys.databases WHERE name = N'{Database}_UPG';"));
        var finish = reporter.Finished.Single(f => f.Id == "U-10").Result;
        Assert.Equal(StepOutcome.Warning, finish.Outcome);
        Assert.All(["maintenance.flag (utilizatorii văd încă pagina de mentenanță", @"app_offline.htm din versions\2027.1.0: Fișier folosit de alt program", "versiunile vechi de program: "],
            text => Assert.Contains(text, finish.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// R255: actualizarea se incheie cand instance.json trece pe versiunea noua. Un upgrade-state.json care nu se poate sterge dupa aceea e un avertisment: nu
    /// porneste revenirea, iar „Revino la versiunea anterioară” nu il mai foloseste.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task An_upgrade_state_that_cannot_be_deleted_at_the_end_never_starts_a_rollback()
    {
        var request = await InstalledAsync();
        var upgradeState = UpgradeState.PathFor(dataRoot, request.Instance);
        reporter.OnStarted = id =>
        {
            if (id == "U-10")
            {
                Hold(upgradeState);
            }
        };

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal((ExitCodes.SuccessWithWarnings, null), (outcome.ExitCode, outcome.FailedStep));
        Assert.Contains("Nu s-au putut șterge: upgrade-state.json: ", reporter.Finished.Single(f => f.Id == "U-10").Result.Message, StringComparison.Ordinal);
        Assert.Contains("ClearMaintenanceFlag", windows.Calls);
        await WriteAsUserAsync();
        Release(upgradeState);

        Assert.Equal(ExitCodes.InvalidCommandLine, (await RollbackAsync(request)).ExitCode);
        Assert.DoesNotContain(reporter.Finished, f => f.Id.StartsWith("R-", StringComparison.Ordinal));
        Assert.Equal(("2027.2.0", InstanceLifecycle.Installed), (State(request).CurrentVersion, State(request).State));
        Assert.Equal("core/2099.01.001_Add_UpgradeProbe.sql", await LastMigration());
        await AssertUserDataKeptAsync();
    }

    /// <summary>R255: un upgrade-state.json care nu se mai poate scrie pe drum opreste pasul, iar revenirea merge pana la capat fara notitele ei.</summary>
    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task An_upgrade_state_that_cannot_be_written_rolls_back_to_the_end()
    {
        var request = await InstalledAsync();
        var before = await LastMigration();
        windows.FailsOn = call =>
        {
            if (call == "SwitchVersion 2027.2.0")
            {
                Hold(UpgradeState.PathFor(dataRoot, request.Instance));
            }

            return false;
        };

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal((ExitCodes.UpgradeFailedRolledBack, "U-08"), (outcome.ExitCode, outcome.FailedStep));
        Assert.Contains("Nu s-au putut șterge: upgrade-state.json: ", reporter.Finished.Single(f => f.Id == "R-06").Result.Message, StringComparison.Ordinal);
        Assert.Equal(("2027.1.0", InstanceLifecycle.Installed), (State(request).CurrentVersion, State(request).State));
        Assert.Equal(before, await LastMigration());
    }

    /// <summary>
    /// R255: daca instance.json nu se poate scrie la U-10, revenirea porneste de la versiunea instalata, nu de la cea la care nu s-a ajuns: si dupa codul 71,
    /// „Repară” cere kitul versiunii vechi, ca in pasii manuali. Un fisier care nu se mai poate scrie deloc nu ii ia operatorului pasii manuali.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "08-IA-10")]
    [InlineData("R-01", true, ExitCodes.UpgradeFailedRolledBack, InstanceLifecycle.Installed)]
    [InlineData("R-01", false, ExitCodes.UpgradeFailedRollbackFailed, InstanceLifecycle.Maintenance)]
    [InlineData(null, true, ExitCodes.UpgradeFailedRollbackFailed, InstanceLifecycle.Upgrading)]
    public async Task An_installation_state_that_cannot_be_written_at_the_end_keeps_the_old_version(string? releasedAt, bool oldVersionStarts, int exitCode,
        InstanceLifecycle lifecycle)
    {
        var request = await InstalledAsync();
        var path = InstanceStateStore.PathFor(dataRoot, request.Instance);
        var before = State(request);
        reporter.OnStarted = id =>
        {
            if (id == "U-10")
            {
                Hold(path);
            }
            else if (id == releasedAt)
            {
                Release(path);
            }
        };
        windows.HealthFor = version => version == "2027.1.0" && !oldVersionStarts ? new HealthCheckOutcome(false, "database: Unhealthy", null) : null;

        var outcome = await UpgradeAsync(request, useSnapshot: true, GoodMigration);

        Assert.Equal((exitCode, "U-10"), (outcome.ExitCode, outcome.FailedStep));
        Assert.Equal(exitCode == ExitCodes.UpgradeFailedRollbackFailed, outcome.ManualSteps.Count > 0);
        if (releasedAt is null)
        {
            Release(path);
        }

        var after = State(request);
        Assert.Equal((lifecycle, "2027.1.0", before.LastMigration, before.LastUpgradeAt),
            (after.State, after.CurrentVersion, after.LastMigration, after.LastUpgradeAt));
        Assert.Equal(before.PreviousVersions, after.PreviousVersions);
        Assert.Equal(before.UpgradeBackups, after.UpgradeBackups);
        Assert.Equal(before.LastMigration, await LastMigration());
    }

    /// <summary>
    /// R255: „Repară” dupa un cod 71 scoate app_offline.htm ramas, dar lasa utilizatorii inauntru numai dupa ce instalarea e din nou Installed; pana atunci „Revino
    /// la versiunea anterioară” ramane posibila, iar de atunci nu mai readuce baza peste ce au scris ei.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task Repair_after_a_failed_rollback_lets_the_users_in_only_when_the_installation_is_whole()
    {
        var request = await InstalledAsync();
        windows.HealthFor = _ => new HealthCheckOutcome(false, "database: Unhealthy", null);
        Assert.Equal(ExitCodes.UpgradeFailedRollbackFailed, (await UpgradeAsync(request, useSnapshot: true, GoodMigration)).ExitCode);
        var atTheFlag = new List<InstanceLifecycle>();
        windows.FailsOn = call =>
        {
            if (call == "ClearMaintenanceFlag")
            {
                atTheFlag.Add(State(request).State);
            }

            return false;
        };

        Assert.Equal("I-17", (await RepairAsync(request)).FailedStep);
        Assert.Empty(atTheFlag);
        Assert.Equal(InstanceLifecycle.Maintenance, State(request).State);

        windows.HealthFor = null;
        windows.Calls.Clear();
        Assert.True((await RepairAsync(request)).Succeeded);

        Assert.Equal([InstanceLifecycle.Installed], atTheFlag);
        Assert.Equal(["RemoveAppOffline 2027.1.0", "StartApplication"], windows.Calls.Where(c => c.StartsWith("RemoveAppOffline", StringComparison.Ordinal) || c == "StartApplication"));
        await WriteAsUserAsync();
        Assert.Equal(ExitCodes.InvalidCommandLine, (await RollbackAsync(request)).ExitCode);
        await AssertUserDataKeptAsync();
    }

    /// <summary>
    /// R255: dupa un cod 71 reparat manual, upgrade-state.json al actualizarii vechi ramane. O actualizare noua, oprita la U-01, nu readuce baza din
    /// backup-ul lui, iar pe instalarea reparata sau facuta din nou nici „Revino la versiunea anterioară” nu il mai foloseste.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "08-IA-10")]
    [InlineData(InstanceLifecycle.Installed)]
    [InlineData(InstanceLifecycle.Installing)]
    [InlineData(InstanceLifecycle.Maintenance)]
    public async Task An_upgrade_refused_at_the_first_step_never_restores_the_backup_of_an_older_upgrade(InstanceLifecycle lifecycle)
    {
        var request = await InstalledAsync();
        var start = await baseline!;
        UpgradeState.Write(UpgradeState.PathFor(dataRoot, request.Instance), new UpgradeState
        {
            FromVersion = "2027.1.0",
            ToVersion = "2027.1.5",
            FromLastMigration = await LastMigration(),
            BackupFile = start.Backup,
            DatabaseChanged = true,
        });
        await WriteAsUserAsync();
        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))! with { State = lifecycle };
        var session = UpgradeSession.ForTests(request, state, Manifest("2027.1.0"), start.KitRoot, sql.Operator(Log), BackupFolder, useSnapshot: true);
        var runner = new UpgradeRunner(session, windows, licenses.Reader, TimeProvider.System, reporter);
        var context = new SetupContext { Log = Log, KitRoot = dataRoot, Unattended = true };

        var outcome = await runner.RunAsync(context, Ct);

        Assert.Equal((ExitCodes.UnsupportedUpgradeVersion, "U-01"), (outcome.ExitCode, outcome.FailedStep));
        Assert.DoesNotContain(reporter.Finished, f => f.Id.StartsWith("R-", StringComparison.Ordinal));
        if (lifecycle != InstanceLifecycle.Maintenance)
        {
            Assert.Equal(ExitCodes.InvalidCommandLine, (await runner.RollbackAsync(context, Ct)).ExitCode);
        }

        await AssertUserDataKeptAsync();
        Assert.DoesNotContain(windows.Calls, c => c.StartsWith("SwitchVersion", StringComparison.Ordinal));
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

        /// <summary>Ce se intampla chiar inaintea pasului (de exemplu un fisier deschis in alt program).</summary>
        public Action<string>? OnStarted { get; set; }

        public void Started(IInstallStep step) => OnStarted?.Invoke(step.Id);

        void IStepReporter.Finished(IInstallStep step, StepResult result, TimeSpan elapsed) => Finished.Add((step.Id, result));
    }
}
