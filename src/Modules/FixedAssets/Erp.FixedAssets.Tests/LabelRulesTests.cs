using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Tests;

/// <summary>Etichetele (02.15 M2 3.10, pasul M2.7g): Code 128 setul B, sablonul ZPL si randurile din campurile formatului.</summary>
public sealed class LabelRulesTests
{
    [Fact]
    public void Code128_B_has_start_data_and_the_modulo_103_check()
    {
        // „MF 000433”: start B (104), M=45, F=38, spatiu=0, 0=16 … 3=19; suma ponderata 104 + 45 + 76 + 0 + 64 + 80 + 96 + 140 + 152 + 171 = 928 → 928 mod 103 = 1.
        var symbols = Code128.Symbols("MF 000433");
        Assert.Equal([104, 45, 38, 0, 16, 16, 16, 20, 19, 19, 1], symbols);

        // Fiecare simbol are 11 module (6 latimi), stopul 13 (7 latimi); bara la inceput si la sfarsit (numar impar de latimi).
        var widths = Code128.Widths("MF 000433");
        Assert.Equal(symbols.Count * 6 + 7, widths.Count);
        Assert.Equal(symbols.Count * 11 + 13, widths.Sum());
        Assert.Equal(1, widths.Count % 2);
    }

    [Fact]
    public void Code128_refuses_text_outside_the_printable_ascii_set()
    {
        Assert.True(Code128.CanEncode("MF 010000/2"));
        Assert.False(Code128.CanEncode("MF Ș01"));
        Assert.False(Code128.CanEncode(""));
        Assert.Throws<ArgumentException>(() => Code128.Symbols("Ă"));
        Assert.StartsWith("<svg", Code128.Svg("MF 1"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_label_lines_follow_the_format_fields_and_skip_empty_ones()
    {
        var layout = new LabelLayout("ET-40x20-QR", LabelSymbology.Qr, 40, 20, LabelLayout.ParseFields("InventoryNumber, Name,Location,CommissioningDate"));
        var row = new AssetLabelRow(1, 2, "MF 000433", "Laptop Dell Latitude", "Exemplu SRL", null, new DateOnly(2026, 3, 28));
        var content = LabelText.Content(row, layout);
        Assert.Equal(["MF 000433", "Laptop Dell Latitude", "PIF 28.03.2026"], content.Lines);
        Assert.Equal(LabelSymbology.Code128, LabelLayout.ParseSymbology("Code128"));
    }

    [Fact]
    public void Zpl_has_one_label_per_asset_with_the_code_the_size_and_the_copies()
    {
        var code = new LabelLayout("ET-50x25", LabelSymbology.Code128, 50, 25, ["InventoryNumber", "Name"]);
        var zpl = ZplLabels.Render(code, [new LabelContent("MF 000433", ["MF 000433", "Laptop ^ Dell"]), new LabelContent("MF 000434", ["MF 000434"])], 2);
        Assert.Equal(2, zpl.Split("^XA", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("^PW400^LL200", zpl, StringComparison.Ordinal);
        Assert.Contains("^BCN", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDMF 000433^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("Laptop   Dell", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ2^XZ", zpl, StringComparison.Ordinal);

        var qr = ZplLabels.Render(code with { Symbology = LabelSymbology.Qr }, [new LabelContent("MF 1", ["MF 1"])], 1);
        Assert.Contains("^BQN,2,", qr, StringComparison.Ordinal);
        Assert.Contains("^FDQA,MF 1^FS", qr, StringComparison.Ordinal);
    }
}
