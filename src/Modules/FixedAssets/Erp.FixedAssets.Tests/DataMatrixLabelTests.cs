using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Domain;
using Erp.FixedAssets.Infrastructure.Register;
using ZXing;
using ZXing.Common;
using ZXing.Datamatrix;

namespace Erp.FixedAssets.Tests;

/// <summary>
/// Etichetele DataMatrix si formatele de eticheta (02.15 M1 3.10, M2 3.10; pasul M7.7b): simbolul generat se citeste inapoi cu un decodor
/// DataMatrix (ZXing) la acelasi numar de inventar, SVG-ul are zona de liniste, ZPL-ul foloseste ^BX, iar campurile formatului sunt cele cunoscute.
/// </summary>
public sealed class DataMatrixLabelTests
{
    /// <summary>Decodeaza matricea desenata la 4 pixeli pe modul, cu o zona de liniste de 2 module.</summary>
    private static string? Decode(BitMatrix matrix)
    {
        const int scale = 4, quiet = 2;
        var width = (matrix.Width + 2 * quiet) * scale;
        var height = (matrix.Height + 2 * quiet) * scale;
        var pixels = new byte[width * height];
        Array.Fill(pixels, (byte)255);
        for (var y = 0; y < matrix.Height; y++)
        {
            for (var x = 0; x < matrix.Width; x++)
            {
                if (!matrix[x, y])
                {
                    continue;
                }

                for (var dy = 0; dy < scale; dy++)
                {
                    for (var dx = 0; dx < scale; dx++)
                    {
                        pixels[((y + quiet) * scale + dy) * width + (x + quiet) * scale + dx] = 0;
                    }
                }
            }
        }

        var source = new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        return new DataMatrixReader().decode(new BinaryBitmap(new HybridBinarizer(source)))?.Text;
    }

    [Theory]
    [InlineData("MF 000433")]
    [InlineData("MF 010000/2")]
    [InlineData("OB-2026-000688")]
    [Trait("Criteriu", "02.15-M2-3.10")]
    public void The_datamatrix_symbol_decodes_back_to_the_inventory_number(string number)
    {
        var matrix = DataMatrixCode.Encode(number);
        Assert.Equal(matrix.Width, matrix.Height);
        Assert.Equal(number, Decode(matrix));

        var svg = DataMatrixCode.Svg(number);
        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Contains($"viewBox=\"0 0 {matrix.Width + 2} {matrix.Height + 2}\"", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Zpl_uses_the_native_datamatrix_command()
    {
        var layout = new LabelLayout("ET-30x30-DM", LabelSymbology.DataMatrix, 30, 30, ["InventoryNumber", "Name"]);
        var zpl = ZplLabels.Render(layout, [new LabelContent("MF 000433", ["MF 000433", "Laptop"])], 1);
        Assert.Contains("^BXN,", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDMF 000433^FS", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^BQN", zpl, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M2-3.10")]
    public void The_datamatrix_carries_the_number_and_the_ascii_name_and_the_scan_keeps_only_the_number()
    {
        var layout = new LabelLayout("ET-30x30-DM", LabelSymbology.DataMatrix, 30, 30, ["InventoryNumber"]);
        var label = new LabelContent("MF 000402", ["MF 000402"], "Videoproiector | ședință ţ");

        var payload = LabelPayload.Encode(layout, label);

        Assert.Equal("MF 000402|Videoproiector / sedinta t", payload);
        Assert.Equal(payload, Decode(DataMatrixCode.Encode(payload)));
        Assert.Equal("MF 000402", LabelPayload.ScannedCode(payload));
        Assert.Equal("MF 000402", LabelPayload.ScannedCode(" MF 000402 "));
        Assert.Equal("MF 000402", LabelPayload.Encode(layout with { Symbology = LabelSymbology.Code128 }, label));
        Assert.Equal("MF 000402", LabelPayload.Encode(layout with { Symbology = LabelSymbology.Qr }, label));
        // Plan 5.3, punctul 9: cu adresa aplicatiei, QR-ul are linkul spre fisa; scanarea citeste numarul din parametrul nr.
        var link = LabelPayload.AssetLink("https://erp.firma.ro/", "MF 000402");
        Assert.Equal("https://erp.firma.ro/mijloace-fixe/fise?nr=MF%20000402", link);
        Assert.Equal(link, LabelPayload.Encode(layout with { Symbology = LabelSymbology.Qr }, label with { Link = link }));
        Assert.Equal("MF 000402", LabelPayload.Encode(layout with { Symbology = LabelSymbology.Code128 }, label with { Link = link }));
        Assert.Equal("MF 000402", LabelPayload.ScannedCode(link!));
        Assert.Equal("MF 000402", LabelPayload.ScannedCode("HTTPS://erp.firma.ro/mijloace-fixe/fise?nr=MF+000402&x=1"));
        Assert.Null(LabelPayload.AssetLink(" ", "MF 000402"));
        Assert.Contains("^FDMF 000402|Videoproiector / sedinta t^FS", ZplLabels.Render(layout, [label], 1), StringComparison.Ordinal);
        Assert.Equal(60, LabelPayload.Encode(layout, label with { Name = new string('x', 80) }).Length - "MF 000402|".Length);
    }

    [Fact]
    public void The_format_fields_are_known_and_unique()
    {
        Assert.True(LabelFormatRules.ValidFields("InventoryNumber, Name,CommissioningDate"));
        Assert.False(LabelFormatRules.ValidFields(""));
        Assert.False(LabelFormatRules.ValidFields("InventoryNumber,Serial"));
        Assert.False(LabelFormatRules.ValidFields("Name,Name"));
    }
}
