using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Erp.Core.Api;
using Erp.Core.Contracts;
using Erp.Elsewhere;

namespace Erp.Core.Tests;

/// <summary>Zecimalele modulelor trecute circula in API ca text (NET-25): scriere si citire fara numar JSON, restul tipurilor neatins.</summary>
public sealed class DecimalTextTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(DecimalText.Apply),
    };

    [Fact]
    [Trait("Criteriu", "NET-25")]
    public void A_decimal_of_a_migrated_module_is_written_as_text_without_trailing_zeros()
    {
        var json = JsonSerializer.Serialize(new GenerationPick("Purchasing.Order", 1, 2, 12.500000m, null, 1234567890123.40m), Options);

        Assert.Contains("\"qty\":\"12.5\"", json, StringComparison.Ordinal);
        Assert.Contains("\"amount\":null", json, StringComparison.Ordinal);
        Assert.Equal(["0", "100", "-0.000001", "0.5"], new[] { 0.00m, 100.00m, -0.000001m, 0.50m }.Select(DecimalText.Format));
        Assert.Contains("\"amountRon\":\"1234567890123.4\"", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "NET-25")]
    public void A_decimal_of_a_migrated_module_is_read_from_text_and_refused_as_a_number()
    {
        const string Text = """{"sourceDocumentType":"Purchasing.Order","sourceDocumentId":1,"sourceLineId":2,"qty":"0.000001","amount":null,"amountRon":"-3.10"}""";
        var pick = JsonSerializer.Deserialize<GenerationPick>(Text, Options)!;
        Assert.Equal((0.000001m, null, -3.10m), (pick.Qty, pick.Amount, pick.AmountRon));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GenerationPick>(Text.Replace("\"0.000001\"", "0.000001", StringComparison.Ordinal), Options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GenerationPick>(Text.Replace("\"0.000001\"", "\"1,5\"", StringComparison.Ordinal), Options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GenerationPick>(Text.Replace("\"0.000001\"", "\"1e3\"", StringComparison.Ordinal), Options));
    }

    [Fact]
    [Trait("Criteriu", "NET-25")]
    public void Types_outside_the_migrated_modules_keep_the_json_number()
    {
        Assert.Equal("""{"value":1.5}""", JsonSerializer.Serialize(new Outside(1.5m), Options));
        Assert.False(DecimalText.Applies(typeof(Outside), typeof(decimal)));
        Assert.True(DecimalText.Applies(typeof(GenerationPick), typeof(decimal?)));
        Assert.False(DecimalText.Applies(typeof(GenerationPick), typeof(int)));
    }
}
