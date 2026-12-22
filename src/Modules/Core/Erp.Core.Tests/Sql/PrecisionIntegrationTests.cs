using Dapper;
using Erp.Core.Application.Precision;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Politicile de zecimale pe SQL Server real (02.01, 3.5; macheta 07d): salvare, protectia politicii folosite, ierarhia.</summary>
public sealed partial class UserIntegrationTests
{
    [Fact]
    [Trait("Criteriu", "02.01-3.5")]
    public async Task Precision_comes_from_the_item_then_the_company_policy_and_a_used_policy_stays_active()
    {
        var code = Unique("EN").ToUpperInvariant();
        var saved = await Send(new SavePrecisionPolicy(null, code, "Energie: preț cu 6 zecimale", 6, 3, 1, true, null));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(new SavePrecisionPolicy(null, code.ToLowerInvariant(), "Dublură", 2, 2, 1, true, null)));
        Assert.Equal("CORE_DUPLICATE_CODE", duplicate.Code);

        var page = await Send(new GetPrecisionPolicies());
        var standard = page.Policies.Single(p => p.Code == "STANDARD");
        Assert.True(standard.CompanyCount >= 1);
        Assert.Contains(page.Policies, p => p.Id == saved.Id && p.AmountPrecision == 2);
        var inUse = await Assert.ThrowsAsync<ErpException>(() => Send(new SavePrecisionPolicy(standard.Id, standard.Code, standard.Name,
            standard.PricePrecision, standard.QuantityPrecision, standard.RoundingMode, false, standard.RowVersion)));
        Assert.Equal("CORE_ENTITY_IN_USE", inUse.Code);

        var company = await Send(new ResolvePrecision());
        Assert.Equal((standard.PricePrecision, standard.QuantityPrecision, (byte)2, MidpointRounding.AwayFromZero),
            (company.PriceDecimals, company.QuantityDecimals, company.AmountDecimals, company.Rounding));
        var item = await Send((await NewItem(Unique("PR"))) with { PricePrecision = 6 });
        var withItem = await Send(new ResolvePrecision(item.Id));
        Assert.Equal(((byte)6, standard.QuantityPrecision), (withItem.PriceDecimals, withItem.QuantityDecimals));
    }

    [Fact]
    [Trait("Criteriu", "02.01-A10")]
    [Trait("Regula", "NET-14")]
    public async Task The_sql_rounding_function_gives_the_same_result_as_the_application_for_every_mode()
    {
        // Jumatati exacte (cu ultima cifra pastrata para si impara), valori imediat sub si peste jumatate, valori exacte, negative, zero.
        decimal[] values =
        [
            0m, 0.125m, 0.135m, 0.1249999999m, 0.1250000001m, 0.12m, 2.5m, 3.5m, 2.4999m, 2.5001m, 1.005m, 1.015m, 1234567.895m, 1234567.885m,
            0.0000005m, 0.0000015m, 99.99995m, 99.99985m, 0.994999m, 17.3m, 999999999999.995m,
            0.05m, 0.15m, 0.0005m, 0.0015m, 0.00004999m, 0.00005001m, 0.0000004999m, 0.0000005001m, 0.0000000005m, 0.0000000015m,
            0.0000000004m, 0.0000000006m, 999999999999999999.995m, 999999999999999999.5m, 123456789012345678.0000000005m,
        ];
        byte[] decimals = [0, 1, 2, 3, 4, 6, 9, 10];
        await using var connection = new SqlConnection(database.ConnectionString);
        var cases = (from mode in Enum.GetValues<MidpointRounding>()
                     from d in decimals
                     from v in values
                     from value in new[] { v, -v }
                     select (Value: value, Decimals: d, Mode: mode)).ToList();

        // O singura interogare pe set, cu CROSS APPLY, cum apeleaza procedurile functia.
        var json = System.Text.Json.JsonSerializer.Serialize(cases.Select((c, i) => new
        {
            I = i, V = c.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), D = c.Decimals, M = (byte)c.Mode,
        }));
        var rounded = (await connection.QueryAsync<(int I, decimal Amount, decimal Magnitude)>("""
            SELECT c.I, r.Amount, m.Amount
            FROM OPENJSON(@Json) WITH (I int, V decimal(28,10), D tinyint, M tinyint) AS c
            CROSS APPLY core.fn_RoundAmount(c.V, c.D, c.M) AS r
            CROSS APPLY core.fn_RoundMagnitude(c.V, c.D, c.M) AS m
            """, new { Json = json })).ToDictionary(r => r.I, r => (r.Amount, r.Magnitude));
        Assert.Equal(cases.Count, rounded.Count);
        Assert.All(cases.Select((c, i) => (Case: c, Sql: rounded[i])), x =>
            Assert.True(PrecisionRounding.Round(x.Case.Value, x.Case.Decimals, x.Case.Mode) == x.Sql.Amount,
                $"{x.Case.Value} la {x.Case.Decimals} zecimale, {x.Case.Mode}: SQL {x.Sql.Amount}"));

        // core.fn_RoundMagnitude: marimea rotunjita, cu semnul dupa, ca PrecisionRounding.Magnitude; pe modurile fara directie, ca fn_RoundAmount.
        Assert.All(cases.Select((c, i) => (Case: c, Sql: rounded[i])), x =>
        {
            var p = new PrecisionInfo(x.Case.Decimals, x.Case.Decimals, x.Case.Decimals, x.Case.Mode);
            Assert.True(PrecisionRounding.Magnitude(x.Case.Value, p) == x.Sql.Magnitude,
                $"{x.Case.Value} la {x.Case.Decimals} zecimale, {x.Case.Mode}: marimea in SQL {x.Sql.Magnitude}");
            Assert.True(x.Case.Mode is MidpointRounding.ToNegativeInfinity or MidpointRounding.ToPositiveInfinity || x.Sql.Magnitude == x.Sql.Amount,
                $"{x.Case.Value} la {x.Case.Decimals} zecimale, {x.Case.Mode}: {x.Sql.Magnitude} fata de {x.Sql.Amount}");
        });
        Assert.Equal((-0.12m, -0.13m), await connection.QuerySingleAsync<(decimal, decimal)>(
            "SELECT m.Amount, r.Amount FROM core.fn_RoundMagnitude(-0.125, 2, 3) AS m CROSS JOIN core.fn_RoundAmount(-0.125, 2, 3) AS r"));
        Assert.Null(await connection.QuerySingleAsync<decimal?>("SELECT Amount FROM core.fn_RoundMagnitude(NULL, 2, 3)"));

        // Mod necunoscut sau lipsa: jumatatea departe de zero, ca politica implicita.
        Assert.Equal(0.13m, await connection.QuerySingleAsync<decimal>("SELECT Amount FROM core.fn_RoundAmount(0.125, 2, NULL)"));
        Assert.Equal(0.13m, await connection.QuerySingleAsync<decimal>("SELECT Amount FROM core.fn_RoundAmount(0.125, 2, 9)"));
        Assert.Equal(0.13m, await connection.QuerySingleAsync<decimal>("SELECT Amount FROM core.fn_RoundAmount(0.125, 2, 255)"));
        Assert.Null(await connection.QuerySingleAsync<decimal?>("SELECT Amount FROM core.fn_RoundAmount(NULL, 2, 1)"));
        // Zecimale peste scala parametrului: valoarea iese neschimbata, fara depasire, in orice mod.
        for (byte mode = 0; mode <= 4; mode++)
        {
            Assert.Equal(0.125m, await connection.QuerySingleAsync<decimal>(
                "SELECT Amount FROM core.fn_RoundAmount(0.125, 255, @Mode)", new { Mode = mode }));
        }

        // Politica firmei, citita ca IPrecisionService: aceleasi zecimale ale valorii si acelasi mod.
        var company = await Send(new ResolvePrecision());
        var (amountDecimals, roundingMode) = await connection.QuerySingleAsync<(byte, byte)>(
            "SELECT AmountDecimals, RoundingMode FROM core.fn_CompanyRounding(@CompanyId)", new { database.CompanyId });
        Assert.Equal((company.AmountDecimals, (byte)company.Rounding), (amountDecimals, roundingMode));
        Assert.Empty(await connection.QueryAsync<byte>("SELECT RoundingMode FROM core.fn_CompanyRounding(-1)"));

        // Si pe o politica cu alt mod: firma e mutata pe ea intr-o tranzactie anulata, ca testele paralele sa nu o vada.
        var floor = await Send(new SavePrecisionPolicy(null, Unique("RF").ToUpperInvariant(), "Rotunjire în jos", 4, 3, 3, true, null));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await connection.ExecuteAsync("UPDATE core.Company SET DefaultPrecisionPolicyId = @PolicyId WHERE Id = @CompanyId",
            new { PolicyId = floor.Id, database.CompanyId }, transaction);
        var moved = await connection.QuerySingleAsync<(byte, byte)>(
            "SELECT AmountDecimals, RoundingMode FROM core.fn_CompanyRounding(@CompanyId)", new { database.CompanyId }, transaction);
        Assert.Equal(((byte)2, (byte)MidpointRounding.ToNegativeInfinity), moved);
        await transaction.RollbackAsync(TestContext.Current.CancellationToken);
    }
}
