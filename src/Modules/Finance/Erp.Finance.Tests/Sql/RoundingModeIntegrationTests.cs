using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Testing.Sql;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Procedurile Finantelor rotunjesc sumele cu modul din politica firmei, prin core.fn_RoundMagnitude (marimea rotunjita, semnul dupa; NET-14, R112), la fel ca aplicatia.
/// Clasa are baza ei, deci schimbarea politicii nu atinge alte teste.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RoundingModeIntegrationTests(FinanceDatabase database) : FinanceTestBase(database), IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 10, 1);

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task Amounts_written_and_reported_by_procedures_follow_the_rounding_mode_of_the_company_like_the_application()
    {
        Permissions.Add(FinancePermissions.CommercialPaperManage);
        await Rate("EUR", 4.9m);
        await Rate("USD", 5.499001m);

        // Efect primit de 10,25 EUR la 4,90: partida e -50,225 lei, jumatate exacta cu ultima cifra pastrata para.
        // Politica implicita: jumatatea departe de zero.
        await Check("10.25", "EUR", 4.9m, TestPrecision.Default, 50.23m);

        // Aceeasi firma, cu jumatatea la par: partida scrisa de procedura, evenimentul din aplicatie si soldul raportat dau 50,22.
        await Mode(MidpointRounding.ToEven);
        await Check("10.25", "EUR", 4.9m, TestPrecision.ToEven, 50.22m);
        // 10,01 USD la 5,499001 = 55,04500001: peste jumatate abia la a opta zecimala; un produs scurtat in SQL ar da 55,04.
        await Check("10.01", "USD", 5.499001m, TestPrecision.ToEven, 55.05m);

        // Mod cu directie (in jos): se rotunjeste marimea (50,225 coboara la 50,22) si semnul partidei se pune dupa, in procedura
        // (core.fn_RoundMagnitude) si in aplicatie; rotunjirea valorii cu semn ar da -50,23 si un ban diferenta fata de eveniment.
        await Mode(MidpointRounding.ToNegativeInfinity);
        await Check("10.25", "EUR", 4.9m, TestPrecision.Default with { Rounding = MidpointRounding.ToNegativeInfinity }, 50.22m);
    }

    /// <summary>Partida efectului primit (negativa), valoarea din evenimentul contat (pozitiva) si soldul in lei al partenerului, fata de aplicatie.</summary>
    private async Task Check(string amount, string currency, decimal rate, PrecisionInfo precision, decimal expected)
    {
        Assert.Equal(-expected, PrecisionRounding.Magnitude(-TextDecimal.Parse(amount) * rate, precision));
        var partner = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Partener Rotunjire SRL', 1, @FiscalCode, 1, 1, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("PR-"),
            FiscalCode = Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var paper = await Send(new RegisterCommercialPaper(partner, PaperDirection.Received, PaperKind.Cheque, Unique("CEC"), "7700123", "BRD", null, amount, currency,
            Day, Day.AddDays(30), null, []));

        var item = await Query<decimal>(
            "SELECT AmountRon FROM fin.OpenItem WHERE CompanyId = @CompanyId AND SourceDocumentType = 'Finance.CommercialPaper' AND SourceDocumentId = @Id",
            new { Database.CompanyId, paper.Id });
        var payload = await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE '%EfectComercialModificat' AND Payload LIKE @Like ORDER BY Id DESC",
            new { Like = $"%\"commercialPaperId\":{paper.Id}[,}}]%" });
        using var json = System.Text.Json.JsonDocument.Parse(payload);
        var amountRon = json.RootElement.GetProperty("amountRon");
        var fromEvent = TextDecimal.Parse(amountRon.ValueKind == System.Text.Json.JsonValueKind.String ? amountRon.GetString()! : amountRon.GetRawText());
        var balance = await Query<decimal>("""
            DECLARE @Rows TABLE (CompanyId int, PartnerId int, Role tinyint, CurrencyCode char(3), Balance decimal(19,2), BalanceRon decimal(19,2),
                OverdueRon decimal(19,2), MaxOverdueDays int, UnallocatedPaymentsRon decimal(19,2));
            INSERT INTO @Rows EXEC fin.usp_PartnerBalance_Get @CompanyId = @CompanyId, @PartnerId = @PartnerId, @Role = 1, @AsOf = @AsOf;
            SELECT BalanceRon FROM @Rows;
            """, new { Database.CompanyId, PartnerId = partner, AsOf = Day.ToDateTime(TimeOnly.MinValue) });
        // Restul in lei al partidei la o data (fin.usp_OpenItem_AsOf), recalculat din restul in valuta × curs.
        var asOf = await Query<decimal>("""
            DECLARE @Items TABLE (OpenItemId bigint, Kind tinyint, DocumentNo nvarchar(50), DocumentDate date, DueDate date, CurrencyCode char(3),
                Amount decimal(19,2), OpenAsOf decimal(19,2), OpenRon decimal(19,2));
            INSERT INTO @Items EXEC fin.usp_OpenItem_AsOf @CompanyId = @CompanyId, @PartnerId = @PartnerId, @Role = 1, @AsOf = @AsOf;
            SELECT OpenRon FROM @Items;
            """, new { Database.CompanyId, PartnerId = partner, AsOf = Day.ToDateTime(TimeOnly.MinValue) });
        Assert.Equal((-expected, expected, -expected, -expected), (item, fromEvent, balance, asOf));
    }

    private Task Mode(MidpointRounding mode) => Execute("""
        UPDATE p SET RoundingMode = @Mode FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @CompanyId
        """, new { Mode = (byte)mode, Database.CompanyId });

    private Task Rate(string currency, decimal rate) => Execute("""
        MERGE core.ExchangeRate AS t USING (SELECT @Currency AS CurrencyCode, d.RateDate FROM (VALUES (@Day), (@Before)) AS d (RateDate)) AS s
            ON t.CurrencyCode = s.CurrencyCode AND t.RateDate = s.RateDate
        WHEN MATCHED THEN UPDATE SET Rate = @Rate, Multiplier = 1
        WHEN NOT MATCHED THEN INSERT (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES (@Currency, s.RateDate, @Rate, 1, 'BNR', 1);
        """, new { Currency = currency, Rate = rate, Day = Day.ToDateTime(TimeOnly.MinValue), Before = Day.AddDays(-1).ToDateTime(TimeOnly.MinValue) });

    private async Task Execute(string sql, object parameters)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(sql, parameters);
    }
}
