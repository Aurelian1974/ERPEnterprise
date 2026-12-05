using Erp.Setup.Core;
using Erp.Setup.Core.Answers;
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
/// Actualizarea bazei din kitul publicat anterior la scripturile curente (08, 10.2), pe date: baza instalata din database/ al kitului dat in
/// ERP_TEST_PREVIOUS_KIT, cu datele demonstrative ale acelei versiuni (ERP_TEST_PREVIOUS_SAMPLE_DATA, optional), se actualizeaza cu scripturile din
/// depozit; schema rezultata trebuie sa fie aceeasi cu a unei instalari noi. Prinde o migrare publicata modificata si scripturile care pica pe date reale.
/// build/test-sql.ps1 si build/eod.ps1 dau kitul ultimei etichete din artifacts/; fara el (CI), testul se sare.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReleasedKitUpgradeIntegrationTests(SqlServerFixture sql) : IDisposable
{
    public const string PreviousKitVariable = "ERP_TEST_PREVIOUS_KIT";
    public const string PreviousSampleDataVariable = "ERP_TEST_PREVIOUS_SAMPLE_DATA";

    private readonly TestLicenses licenses = new();
    private readonly List<TempKitDatabase> kits = [];
    private readonly string dataRoot = Path.Combine(Path.GetTempPath(), "erp-kitupgrade-" + Guid.NewGuid().ToString("N"));
    private readonly FakeWindowsSetup windows = new();
    private readonly CapturingSink logSink = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string BackupFolder => sql.DataFolder("erp-kitupgrade-it");

    private ILogger Log => new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(logSink).CreateLogger();

    public void Dispose()
    {
        licenses.Dispose();
        kits.ForEach(k => k.Dispose());
        if (Directory.Exists(dataRoot))
        {
            Directory.Delete(dataRoot, recursive: true);
        }
    }

    private TempKitDatabase CurrentKit()
    {
        var kit = TempKitDatabase.FromRepository();
        foreach (var file in Directory.EnumerateFiles(TestPaths.BootstrapDirectory(), "*.sql"))
        {
            kit.Add($"bootstrap/{Path.GetFileName(file)}", File.ReadAllText(file));
        }

        kits.Add(kit);
        return kit;
    }

    private static KitManifest Manifest(string version) => CheckFixtures.Manifest with { Version = version };

    private InstallRequest Request(string instance, string database) => new(instance, @"C:\Program Files\Erp",
        new SqlRequest(sql.Server, database, null, null, AppIdentity.VirtualAccounts, null),
        new SiteRequest("erp.test.local", 443, true, CertificateKind.Internal, null),
        new BackupRequest(BackupFolder, new TimeOnly(1, 0), 15, 14, DayOfWeek.Saturday, new TimeOnly(2, 0)),
        CheckFixtures.WriteTemp(licenses.Create(TestLicenses.Payload())), new HashSet<string>())
    {
        DataRoot = dataRoot,
    };

    /// <summary>Instalarea din folderul database/ dat (loginurile Windows, I-11, nu exista in container).</summary>
    private async Task<InstallRequest> InstallAsync(string instance, string database, string kitDatabaseRoot)
    {
        var request = Request(instance, database);
        var session = InstallSession.ForTests(request, Manifest("2027.1.0"), kitDatabaseRoot, sql.Operator(Log), sqlIsExpress: true, backupFolder: BackupFolder);
        var steps = PlanBuilder.Install(session, windows, licenses.Reader, TimeProvider.System).Select(p => p.Step.Id == "I-11"
            ? new PlannedStep(new DelegateStep("I-11", p.Step.Title, (_, _) => Task.FromResult(StepResult.Skipped("container Linux"))), p.FailureExitCode)
            : p).ToList();
        var result = await new StepOrchestrator(new NullReporter(), session)
            .RunAsync(steps, new SetupContext { Log = Log, KitRoot = dataRoot, Unattended = true }, Ct);
        Assert.True(result.Succeeded, string.Join("; ", result.Steps.Select(s => $"{s.StepId} {s.Result.Outcome} {s.Result.Message}")));
        return request;
    }

    [Fact]
    [Trait("Criteriu", "08-IA-10")]
    public async Task The_database_of_the_previous_kit_with_its_sample_data_upgrades_to_the_schema_of_a_fresh_install()
    {
        var previousKit = Environment.GetEnvironmentVariable(PreviousKitVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(previousKit), $"{PreviousKitVariable} lipsește (kitul publicat anterior; build/test-sql.ps1 îl dă local).");
        var previousDatabase = Path.Combine(previousKit!, "database");
        Assert.True(Directory.Exists(previousDatabase), $"{previousDatabase} nu există.");

        var request = await InstallAsync("ITKITUP", "ERP_IT_KITUP", previousDatabase);
        if (Environment.GetEnvironmentVariable(PreviousSampleDataVariable) is { Length: > 0 } sampleData)
        {
            // Scriptul refuza orice baza in afara de ERP_DEV* (protectia bazelor de client); aici doar copia din memorie accepta baza de test.
            const string Guard = "DB_NAME() NOT LIKE N'ERP[_]DEV%'";
            var script = await File.ReadAllTextAsync(sampleData, Ct);
            Assert.True(script.Contains(Guard, StringComparison.Ordinal), $"Datele demonstrative din {sampleData} nu mai au protecția „{Guard}”; actualizați testul.");
            await sql.ExecuteAsync(script.Replace(Guard, "DB_NAME() <> N'ERP_IT_KITUP'", StringComparison.Ordinal), "ERP_IT_KITUP");
        }

        var state = InstanceStateStore.Read(InstanceStateStore.PathFor(dataRoot, request.Instance))!;
        var session = UpgradeSession.ForTests(request, state, Manifest("2027.2.0"), CurrentKit().Root, sql.Operator(Log), BackupFolder, useSnapshot: true);
        var outcome = await new UpgradeRunner(session, windows, licenses.Reader, TimeProvider.System, new NullReporter())
            .RunAsync(new SetupContext { Log = Log, KitRoot = dataRoot, Unattended = true }, Ct);
        Assert.True(outcome.ExitCode == ExitCodes.Success, $"Actualizarea a ieșit cu {outcome.ExitCode} la {outcome.FailedStep}: {logSink.Text[^Math.Min(4000, logSink.Text.Length)..]}");

        await InstallAsync("ITKITNEW", "ERP_IT_KITNEW", CurrentKit().Root);
        var upgraded = await SchemaAsync("ERP_IT_KITUP");
        var fresh = await SchemaAsync("ERP_IT_KITNEW");
        Assert.True(fresh.Count(r => r.StartsWith("col ", StringComparison.Ordinal)) > 100 && fresh.Any(r => r.StartsWith("mod ", StringComparison.Ordinal)),
            $"Amprenta instalării noi e aproape goală ({fresh.Count} rânduri).");
        var missing = fresh.Except(upgraded).Order(StringComparer.Ordinal).ToList();
        var extra = upgraded.Except(fresh).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0 && extra.Count == 0,
            $"Schema actualizată diferă de o instalare nouă.\nLipsesc după actualizare:\n  {string.Join("\n  ", missing.Take(40))}\nÎn plus după actualizare:\n  {string.Join("\n  ", extra.Take(40))}");
    }

    /// <summary>
    /// Amprenta schemei: coloanele (tip, lungime, nul, implicit, calculate), indecsii (coloane, unicitate, filtru), constrangerile CHECK si cheile straine
    /// cu nume, si suma de control a fiecarui obiect programabil. Numele generate de SQL Server (DF__, PK__ fara nume) nu intra.
    /// </summary>
    private async Task<HashSet<string>> SchemaAsync(string database)
    {
        const string Query = """
            SELECT CONCAT('col ', s.name COLLATE DATABASE_DEFAULT, '.', t.name COLLATE DATABASE_DEFAULT, '.', c.name COLLATE DATABASE_DEFAULT, ' ', ty.name COLLATE DATABASE_DEFAULT, '(', c.max_length, ',', c.precision, ',', c.scale, ') null=', c.is_nullable,
                          ' id=', c.is_identity, ' def=', d.definition COLLATE DATABASE_DEFAULT, ' calc=', cc.definition COLLATE DATABASE_DEFAULT, ' coll=', c.collation_name COLLATE DATABASE_DEFAULT)
            FROM sys.columns AS c JOIN sys.tables AS t ON t.object_id = c.object_id JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
            LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
            LEFT JOIN sys.computed_columns AS cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
            WHERE t.is_ms_shipped = 0
            UNION ALL
            SELECT CONCAT('idx ', s.name COLLATE DATABASE_DEFAULT, '.', t.name COLLATE DATABASE_DEFAULT, '.', i.name COLLATE DATABASE_DEFAULT, ' unique=', i.is_unique, ' pk=', i.is_primary_key, ' type=', i.type, ' filter=', i.filter_definition COLLATE DATABASE_DEFAULT, ' cols=',
                          (SELECT STRING_AGG(CONCAT(c.name COLLATE DATABASE_DEFAULT, IIF(ic.is_descending_key = 1, ' desc', ''), IIF(ic.is_included_column = 1, ' incl', '')), ',')
                                  WITHIN GROUP (ORDER BY ic.is_included_column, ic.key_ordinal, c.name)
                           FROM sys.index_columns AS ic JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                           WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id))
            FROM sys.indexes AS i JOIN sys.tables AS t ON t.object_id = i.object_id JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            WHERE t.is_ms_shipped = 0 AND i.type > 0 AND i.name NOT LIKE 'PK[_][_]%' AND i.name NOT LIKE 'UQ[_][_]%'
            UNION ALL
            SELECT CONCAT('chk ', SCHEMA_NAME(k.schema_id) COLLATE DATABASE_DEFAULT, '.', OBJECT_NAME(k.parent_object_id) COLLATE DATABASE_DEFAULT, '.', k.name COLLATE DATABASE_DEFAULT, ' ', k.definition COLLATE DATABASE_DEFAULT)
            FROM sys.check_constraints AS k WHERE k.is_system_named = 0
            UNION ALL
            SELECT CONCAT('fk ', SCHEMA_NAME(f.schema_id) COLLATE DATABASE_DEFAULT, '.', OBJECT_NAME(f.parent_object_id) COLLATE DATABASE_DEFAULT, '.', f.name COLLATE DATABASE_DEFAULT, ' -> ', OBJECT_SCHEMA_NAME(f.referenced_object_id) COLLATE DATABASE_DEFAULT, '.',
                          OBJECT_NAME(f.referenced_object_id) COLLATE DATABASE_DEFAULT, ' trusted=', 1 - f.is_not_trusted)
            FROM sys.foreign_keys AS f WHERE f.is_system_named = 0
            UNION ALL
            SELECT CONCAT('mod ', SCHEMA_NAME(o.schema_id) COLLATE DATABASE_DEFAULT, '.', o.name COLLATE DATABASE_DEFAULT, ' ', o.type COLLATE DATABASE_DEFAULT, ' ', CHECKSUM(m.definition))
            FROM sys.sql_modules AS m JOIN sys.objects AS o ON o.object_id = m.object_id WHERE o.is_ms_shipped = 0;
            """;
        await using var connection = new SqlConnection(sql.ConnectionString(database));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(Query, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private sealed class NullReporter : IStepReporter
    {
        public void Started(IInstallStep step)
        {
        }

        public void Finished(IInstallStep step, StepResult result, TimeSpan elapsed)
        {
        }
    }
}
