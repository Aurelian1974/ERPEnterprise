using Dapper;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// SQL-16c (R151) pe catalogul bazei construite din scripturile tuturor modulelor: pe o tabela pe firma, indexul unei chei spre partener, articol, varianta
/// sau grupele lor incepe cu CompanyId. Raman in afara tabelele cu CompanyId NULL (randul fara firma e al tuturor), indecsii unici (cheia lor e regula de
/// unicitate) si celelalte chei straine (verificate la revizuire).
/// </summary>
[Trait("Category", "Integration")]
public sealed class CompanyIndexTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("Regula", "SQL-16c")]
    [Trait("Criteriu", "R151")]
    public async Task Indexes_on_partner_and_item_keys_of_company_tables_start_with_the_company()
    {
        var database = $"ERP_IT_CIDX_{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        var connectionString = await sql.CreateErpDatabaseAsync(database, TestContext.Current.CancellationToken);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            const string Keys = """
                SELECT CONCAT(SCHEMA_NAME(t.schema_id), N'.', t.name, N'.', i.name) AS IndexName, first.name AS FirstColumn
                FROM sys.tables AS t
                JOIN sys.columns AS company ON company.object_id = t.object_id AND company.name = N'CompanyId' AND company.is_nullable = 0
                JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.is_unique = 0 AND i.type = 2
                JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 1
                JOIN sys.columns AS first ON first.object_id = ic.object_id AND first.column_id = ic.column_id
                """;

            var wrong = (await connection.QueryAsync<string>($"""
                SELECT k.IndexName FROM ({Keys}
                WHERE EXISTS (SELECT 1 FROM sys.foreign_key_columns AS f
                              WHERE f.parent_object_id = ic.object_id AND f.parent_column_id = ic.column_id
                                AND f.referenced_object_id IN (OBJECT_ID(N'core.Partner'), OBJECT_ID(N'core.PartnerGroup'), OBJECT_ID(N'core.Item'),
                                    OBJECT_ID(N'core.ItemVariant'), OBJECT_ID(N'core.ItemGroup')))) AS k
                ORDER BY k.IndexName;
                """)).ToList();
            var aligned = (await connection.QueryAsync<string>($"SELECT k.IndexName FROM ({Keys} WHERE first.name = N'CompanyId') AS k;")).ToList();

            Assert.Empty(wrong);
            // Interogarea chiar vede indecsii: unul refacut la R151 din fiecare modul.
            Assert.Superset(new HashSet<string>(["fin.PaymentOrder.IX_PaymentOrder_CompanyId_PartnerId_Status", "fa.AssetIntake.IX_AssetIntake_Partner",
                "inv.StockDocument.IX_StockDocument_Partner", "purch.SupplierInvoice.IX_SupplierInvoice_Partner", "sales.SalesOrder.IX_SalesOrder_Payer"],
                StringComparer.Ordinal), aligned.ToHashSet(StringComparer.Ordinal));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await sql.DropTestDatabaseAsync(database);
        }
    }
}
