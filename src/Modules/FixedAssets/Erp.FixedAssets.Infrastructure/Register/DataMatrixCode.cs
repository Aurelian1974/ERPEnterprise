using System.Globalization;
using System.Text;
using ZXing;
using ZXing.Common;
using ZXing.Datamatrix;
using ZXing.Datamatrix.Encoder;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>
/// Codul DataMatrix (ECC 200, simbol patrat) al etichetei (02.15 M2 3.10, M1 3.10; pasul M7.7b): matricea modulelor din ZXing.Net si desenul SVG
/// cu zona de liniste de un modul, pentru QuestPDF.
/// </summary>
public static class DataMatrixCode
{
    /// <summary>Modulele simbolului (true = negru), fara zona de liniste.</summary>
    public static BitMatrix Encode(string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(content);
        var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.DATA_MATRIX_SHAPE] = SymbolShapeHint.FORCE_SQUARE };
        return new DataMatrixWriter().encode(content, BarcodeFormat.DATA_MATRIX, 0, 0, hints);
    }

    public static string Svg(string content)
    {
        var matrix = Encode(content);
        var size = matrix.Width + 2;
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {matrix.Height + 2}\" shape-rendering=\"crispEdges\"><rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/><path fill=\"#000000\" d=\"");
        for (var y = 0; y < matrix.Height; y++)
        {
            for (var x = 0; x < matrix.Width; x++)
            {
                if (matrix[x, y])
                {
                    svg.Append(CultureInfo.InvariantCulture, $"M{x + 1} {y + 1}h1v1h-1z");
                }
            }
        }

        return svg.Append("\"/></svg>").ToString();
    }
}
