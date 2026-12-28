using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// SQL-16a (R248) pe catalogul bazei construite din scripturile tuturor modulelor: fiecare cheie straina are index (prima coloana, sau a doua dupa CompanyId),
/// in afara celor spre nomenclatoarele din lista de mai jos, ale caror randuri nu se sterg niciodata. Un index filtrat dupa altceva (o stare, de exemplu) nu
/// se socoteste: verificarea cheii la stergerea parintelui are nevoie de toate randurile. La o cheie compusa conteaza prima ei coloana in afara de CompanyId
/// (parintele), nu cele care o insotesc. O cheie spre un nomenclator din lista are index numai daca o
/// procedura ajunge la randuri dupa ea; asta se verifica la revizuire. core.VatRate nu se sterge, dar lipseste din lista: core.usp_VatRate_SaveBatch cauta
/// folosirile cotei dupa fiecare cheie spre ea, luata din sys.foreign_keys.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class ForeignKeyIndexTests(SqlServerFixture sql)
{
    /// <summary>Nomenclatoarele care nu se sterg: se dezactiveaza sau sunt liste livrate. Un nomenclator nou intra aici numai daca nicio procedura nu il sterge.</summary>
    private static readonly string[] NeverDeleted =
    [
        "core.AddressType", "core.Branch", "core.City", "core.Company", "core.Country", "core.County", "core.Currency", "core.DeliveryTerm",
        "core.DimensionType", "core.DimensionValue", "core.DocumentType", "core.ETransportOperationType", "core.ETransportPurpose", "core.Employee",
        "core.Item", "core.ItemAttributeDefinition", "core.ItemGroup", "core.Location", "core.NumberSeries", "core.Partner", "core.PartnerAddress",
        "core.PartnerBankAccount", "core.PartnerContact", "core.PaymentMeansCode", "core.PaymentMethod", "core.PrecisionPolicy", "core.PropertyOption",
        "core.TransactionNature", "core.TransactionType", "core.TransportMode", "core.UnitOfMeasure", "core.User", "core.ValueList", "core.ValueListValue",
        "core.VatExemptionReason", "fa.AssetBookType", "fa.AssetClassification", "fa.InventoryNumberSeries", "fa.LabelFormat",
        "fin.ChartOfAccounts", "fin.ExpenseType", "fin.GlAccount", "fin.TreasuryAccount", "fin.TreasuryOperationType", "inv.Depot", "inv.Lot",
        "inv.MovementReason", "inv.MovementType", "inv.Serial", "inv.SerialIdentifierType", "inv.Warehouse", "purch.CostSplitTemplate",
        "purch.CustomsCountryGroup", "sales.CustomerDeliveryPoint", "sales.ETransportRule", "sales.OrderImportProfile", "sales.PaymentScheduleTemplate",
        "sales.PriceList", "sales.ReasonCode", "sales.ReturnPolicy", "sales.SalesAgent", "sales.SalesChannel", "sales.ShippingMethod",
    ];

    [Fact]
    [Trait("Regula", "SQL-16a")]
    [Trait("Criteriu", "R248")]
    public async Task Every_foreign_key_has_an_index_except_those_to_master_data_that_is_never_deleted()
    {
        var database = $"ERP_IT_FKIX_{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        var connectionString = await sql.CreateErpDatabaseAsync(database, TestContext.Current.CancellationToken);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            // Tabelele Hangfire isi au indecsii lor, din biblioteca.
            var keys = (await connection.QueryAsync<(string Name, string Parent, bool Indexed)>("""
                SELECT CONCAT(SCHEMA_NAME(f.schema_id), N'.', OBJECT_NAME(f.parent_object_id), N'.', f.name) AS Name,
                       CONCAT(OBJECT_SCHEMA_NAME(f.referenced_object_id), N'.', OBJECT_NAME(f.referenced_object_id)) AS Parent,
                       CAST(CASE WHEN EXISTS (
                           SELECT 1
                           FROM sys.foreign_key_columns AS fc
                           JOIN sys.columns AS c ON c.object_id = fc.parent_object_id AND c.column_id = fc.parent_column_id AND c.name <> N'CompanyId'
                           JOIN sys.index_columns AS ic ON ic.object_id = fc.parent_object_id AND ic.column_id = fc.parent_column_id
                           JOIN sys.indexes AS i ON i.object_id = ic.object_id AND i.index_id = ic.index_id AND i.is_disabled = 0
                               AND (i.has_filter = 0 OR i.filter_definition = CONCAT(N'([', c.name, N'] IS NOT NULL)'))
                           WHERE fc.constraint_object_id = f.object_id
                             AND NOT EXISTS (
                                 SELECT 1 FROM sys.foreign_key_columns AS fb JOIN sys.columns AS cb ON cb.object_id = fb.parent_object_id AND cb.column_id = fb.parent_column_id
                                 WHERE fb.constraint_object_id = f.object_id AND fb.constraint_column_id < fc.constraint_column_id AND cb.name <> N'CompanyId')
                             AND (ic.key_ordinal = 1 OR (ic.key_ordinal = 2 AND EXISTS (
                                 SELECT 1 FROM sys.index_columns AS i1 JOIN sys.columns AS c1 ON c1.object_id = i1.object_id AND c1.column_id = i1.column_id
                                 WHERE i1.object_id = ic.object_id AND i1.index_id = ic.index_id AND i1.key_ordinal = 1 AND c1.name = N'CompanyId'))))
                           THEN 1 ELSE 0 END AS bit) AS Indexed
                FROM sys.foreign_keys AS f
                WHERE SCHEMA_NAME(f.schema_id) <> N'hangfire';
                """)).ToList();
            var modules = (await connection.QueryAsync<string>("SELECT definition FROM sys.sql_modules;")).ToList();
            var tables = (await connection.QueryAsync<string>("SELECT CONCAT(SCHEMA_NAME(schema_id), N'.', name) FROM sys.tables;")).ToHashSet(StringComparer.Ordinal);

            var missing = keys.Where(k => !k.Indexed && !NeverDeleted.Contains(k.Parent, StringComparer.Ordinal)).Select(k => $"{k.Name} -> {k.Parent}").Order(StringComparer.Ordinal).ToList();
            Assert.True(missing.Count == 0, $"Chei straine fara index:{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");

            // Lista ramane adevarata: tabelele exista si nicio procedura nu sterge din ele (direct sau prin alias).
            Assert.Equal([], NeverDeleted.Except(tables, StringComparer.Ordinal));
            var deleted = modules.SelectMany(DeletedTables).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("core.ItemVariant", deleted);
            Assert.Equal([], NeverDeleted.Intersect(deleted, StringComparer.Ordinal));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await sql.DropTestDatabaseAsync(database);
        }
    }

    [Fact]
    public void Deletes_are_found_by_name_and_by_alias()
    {
        Assert.Equal(["core.Role"], DeletedTables("DELETE FROM core.Role WHERE Id = @Id;"));
        Assert.Equal(["core.Attachment"], DeletedTables("DELETE a OUTPUT deleted.Id FROM core.Attachment AS a JOIN core.Role AS r ON r.Id = a.Id;"));
        Assert.Equal(["core.Role"], DeletedTables("DELETE r FROM core.Attachment AS a JOIN core.Role AS r ON r.Id = a.Id;"));
        Assert.Equal(["core.Role"], DeletedTables("MERGE core.Role AS t USING @Rows AS s ON s.Id = t.Id WHEN NOT MATCHED BY SOURCE THEN DELETE;"));
        Assert.Empty(DeletedTables("DELETE FROM @Rows; SELECT Id FROM core.Role;"));
        Assert.Equal(["core.User"], DeletedTables("DELETE FROM core.[User] WHERE Id = @Id;"));
        Assert.Equal(["core.User"], DeletedTables("DELETE u FROM core.[User] AS u JOIN core.Role AS r ON r.Id = u.Id;"));
        Assert.Equal(["core.User"], DeletedTables("DELETE u FROM core.[User] u;"));
        Assert.Equal(["core.User"], DeletedTables("MERGE core.[User] AS t USING @Rows AS s ON s.Id = t.Id WHEN NOT MATCHED BY SOURCE THEN DELETE;"));
    }

    private static IEnumerable<string> DeletedTables(string definition)
    {
        // Numele care sunt cuvinte rezervate se scriu intre paranteze drepte (core.[User]).
        foreach (var statement in BracketedName().Replace(definition, "${name}").Split(';'))
        {
            if (MergeDelete().Match(statement) is { Success: true } merge)
            {
                yield return merge.Groups["table"].Value;
            }

            if (Delete().Match(statement) is not { Success: true } delete)
            {
                continue;
            }

            var target = delete.Groups["target"].Value;
            if (target.Contains('.', StringComparison.Ordinal))
            {
                yield return target;
            }
            else if (Regex.Match(delete.Groups["rest"].Value, $@"\b(?:FROM|JOIN)\s+(?<table>\w+\.\w+)\s+(?:AS\s+)?{Regex.Escape(target)}\b") is { Success: true } alias)
            {
                yield return alias.Groups["table"].Value;
            }
        }
    }

    [GeneratedRegex(@"\[(?<name>\w+)\]")]
    private static partial Regex BracketedName();

    [GeneratedRegex(@"\bDELETE\s+(?:TOP\s*\([^)]*\)\s*)?(?:FROM\s+)?(?<target>[\w.]+)(?<rest>.*)", RegexOptions.Singleline)]
    private static partial Regex Delete();

    [GeneratedRegex(@"\bMERGE\s+(?:INTO\s+)?(?<table>\w+\.\w+).*\bTHEN\s+DELETE\b", RegexOptions.Singleline)]
    private static partial Regex MergeDelete();
}
