using System.Text.RegularExpressions;

namespace Erp.Architecture.Tests;

/// <summary>
/// NET-07 si NET-08: clasele de acces construiesc comenzile cu <c>session.Proc</c>/<c>session.Sql</c> si parametrii de tip tabel cu <c>Tvp</c>
/// (<c>src/Shared/Erp.Data</c>), nu cu <c>new CommandDefinition</c> sau <c>new DataTable</c> copiate in fiecare store. Se citesc sursele
/// proiectelor cu acces la date trecute deja pe ajutoarele comune; lista creste cu fiecare modul migrat.
/// </summary>
public sealed partial class DataAccessHelperTests
{
    // Proiectele ale caror clase de acces folosesc numai ajutoarele comune (cai fata de src).
    private static readonly string[] MigratedProjects =
    [
        "Modules/Core/Erp.Core.Infrastructure",
        "Modules/Inventory/Erp.Inventory.Infrastructure",
        "Modules/Integrations/Erp.Integrations.Infrastructure",
        "Auth/Erp.Auth",
        "Worker/Erp.Worker",
        "Modules/Finance/Erp.Finance.Infrastructure",
        "Modules/FixedAssets/Erp.FixedAssets.Infrastructure",
        "Modules/Purchasing/Erp.Purchasing.Infrastructure",
        "Modules/Sales/Erp.Sales.Infrastructure",
    ];

    // Orice CommandDefinition scris in store (constructor explicit sau ajutor propriu cu „=> new(...)”), orice comanda ADO.NET, dupa numele tipului
    // sau prin CreateCommand (fisierele in flux trec tot prin session.Proc, ca TaxReturnStore), orice DataTable creat cu new,
    // cu tipul scris sau dedus, si lista de identificatori facuta de mana in locul lui Tvp.Ids (o singura coloana Id). Tipul DataTable
    // ramane permis ca tip intors de o metoda care foloseste Tvp.Create.
    [GeneratedRegex(@"\b(?:CommandDefinition|SqlCommand|DbCommand|IDbCommand)\b|\bCreateCommand\s*\(|\bnew\s+(?:System\.Data\.)?DataTable\s*\(|\bDataTable\s+\w+\s*=\s*new\s*\(|Tvp\.Create\(\(""Id"",\s*typeof\((?:int|long)\)\)\)",
        RegexOptions.CultureInvariant)]
    private static partial Regex ManualCommandOrTable();

    // Consumatorii de evenimente cer tranzactia explicit (NET-22): CommandDefinition cu session.RequireTransaction() ramane permis acolo.
    [GeneratedRegex(@"\bnew\s+CommandDefinition\s*\((?:[^;](?!\bnew\s+CommandDefinition\b))*?session\.RequireTransaction\(\)", RegexOptions.CultureInvariant)]
    private static partial Regex ConsumerCommand();

    internal static bool BuildsCommandsByHand(string source) => ManualCommandOrTable().IsMatch(ConsumerCommand().Replace(source, string.Empty));

    [Theory]
    [Trait("Regula", "NET-07")]
    [InlineData("session.Connection.ExecuteAsync(new CommandDefinition(\"inv.usp_X\", p, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));", true)]
    [InlineData("private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>\n    new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);", true)]
    [InlineData("session.Connection.QueryAsync<int>(new Dapper.CommandDefinition(\"SELECT 1\", transaction: session.Transaction, cancellationToken: ct));", true)]
    [InlineData("await using var command = session.Connection.CreateCommand();", true)]
    [InlineData("await using var command = new SqlCommand(\"inv.usp_X\", connection);", true)]
    [InlineData("SqlCommand command = new(\"inv.usp_X\", connection);", true)]
    [InlineData("await using var command = new Microsoft.Data.SqlClient.SqlCommand(\"inv.usp_X\", connection);", true)]
    [InlineData("private static async Task WriteAsync(DbCommand command, CancellationToken ct)", true)]
    [InlineData("var table = new DataTable();", true)]
    [InlineData("DataTable table = new();", true)]
    [InlineData("internal static DataTable LayerTable(IEnumerable<LayerWrite> writes)\n{\n    var table = Tvp.Create((\"LayerRef\", typeof(int)));", false)]
    [InlineData("session.Connection.ExecuteAsync(session.Proc(\"inv.usp_X\", p, ct));", false)]
    [InlineData("var table = Tvp.Create((\"Id\", typeof(int)));", true)]
    [InlineData("ValueIds = Tvp.Ids(valueIds, \"core.IdList\")", false)]
    [InlineData("var table = Tvp.Create((\"Id\", typeof(int)), (\"Code\", typeof(string)));", false)]
    [InlineData("session.Connection.ExecuteAsync(new CommandDefinition(\"inv.usp_Item_Merge\",\n    new { evt.KeptItemId },\n    session.RequireTransaction(),\n    commandType: CommandType.StoredProcedure, cancellationToken: ct));", false)]
    public void A_command_or_table_built_by_hand_is_found(string source, bool expected) => Assert.Equal(expected, BuildsCommandsByHand(source));

    [Fact]
    [Trait("Regula", "NET-07")]
    [Trait("Regula", "NET-08")]
    public void Migrated_projects_build_commands_and_table_parameters_with_the_common_helpers()
    {
        var root = TodaySourceTests.RepositoryRoot();
        var offenders = MigratedProjects
            .Select(project => Path.Combine(root, "src", project))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Relative.Contains("/obj/", StringComparison.Ordinal) && !f.Relative.Contains("/bin/", StringComparison.Ordinal))
            .Where(f => BuildsCommandsByHand(File.ReadAllText(f.Path)))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, "NET-07/NET-08: comenzile se construiesc cu session.Proc/session.Sql, iar parametrii de tip tabel cu Tvp (Erp.Data): "
            + string.Join(", ", offenders));
    }
}
