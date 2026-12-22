using System.Data;
using Microsoft.Data.SqlClient;

namespace Erp.Testing.Sql;

/// <summary>
/// Cursul BNR al unei monede pentru o zi, in testele de integrare: pus sau inlocuit in core.ExchangeRate, cu multiplicatorul 1.
/// Cursurile nu sunt pe firma; fiecare clasa de teste are baza ei.
/// </summary>
public static class TestExchangeRate
{
    public static async Task SetAsync(string connectionString, string currencyCode, DateOnly day, decimal rate)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new SqlCommand("""
            MERGE core.ExchangeRate AS t USING (SELECT @Currency AS CurrencyCode, @Day AS RateDate) AS s ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
            WHEN MATCHED THEN UPDATE SET Rate = @Rate, Multiplier = 1
            WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES (@Currency, @Day, @Rate, 1, 'BNR', 1);
            """, connection);
        command.Parameters.Add("@Currency", SqlDbType.Char, 3).Value = currencyCode;
        command.Parameters.Add("@Day", SqlDbType.Date).Value = day.ToDateTime(TimeOnly.MinValue);
        command.Parameters.AddWithValue("@Rate", rate);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
