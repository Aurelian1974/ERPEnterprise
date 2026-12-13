using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Domain;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>
/// PDF-ul etichetelor (02.15 M2 3.10): pagini A4 cu etichetele asezate pe randuri, la dimensiunea formatului (margine de 10 mm, 2 mm intre etichete),
/// fiecare cu chenar de taiere. Code 128 desenat de aplicatie (Domain), QR cu QRCoder; ambele ca SVG, deci clare la orice rezolutie. QuestPDF.
/// </summary>
public sealed class AssetLabelPrinter : IAssetLabelPrinter
{
    private const float PageMarginMm = 10f;
    private const float GapMm = 2f;

    public byte[] Print(IReadOnlyList<(LabelLayout Layout, IReadOnlyList<LabelContent> Labels)> groups, int copies)
    {
        ArgumentNullException.ThrowIfNull(groups);
        return Document.Create(document =>
        {
            foreach (var (layout, labels) in groups)
            {
                var width = (float)layout.WidthMm;
                var height = (float)layout.HeightMm;
                var perRow = Math.Max(1, (int)((210f - 2 * PageMarginMm + GapMm) / (width + GapMm)));
                var all = labels.SelectMany(l => Enumerable.Repeat(l, copies)).ToList();
                document.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(PageMarginMm, Unit.Millimetre);
                    page.DefaultTextStyle(t => t.FontSize(Math.Clamp(height / 4f, 5f, 8f)));
                    page.Content().Column(column =>
                    {
                        column.Spacing(GapMm, Unit.Millimetre);
                        foreach (var row in all.Chunk(perRow))
                        {
                            column.Item().Row(r =>
                            {
                                r.Spacing(GapMm, Unit.Millimetre);
                                foreach (var label in row)
                                {
                                    r.ConstantItem(width, Unit.Millimetre).Height(height, Unit.Millimetre).Border(0.3f).BorderColor(Colors.Grey.Lighten1)
                                        .Padding(1.5f, Unit.Millimetre).Element(cell => Label(cell, layout, label, width, height));
                                }
                            });
                        }
                    });
                });
            }
        }).GeneratePdf();
    }

    /// <summary>Latimea minima a textului langa codul patrat; sub ea (etichete patrate sau inguste) codul sta deasupra textului.</summary>
    private const float SideTextMinMm = 12f;

    private static void Label(IContainer cell, LabelLayout layout, LabelContent label, float widthMm, float heightMm)
    {
        if (layout.Symbology is LabelSymbology.Qr or LabelSymbology.DataMatrix)
        {
            var innerWidth = widthMm - 3f;
            var innerHeight = heightMm - 3f;
            var code = layout.Symbology == LabelSymbology.Qr ? QrSvg(LabelPayload.Encode(layout, label)) : DataMatrixCode.Svg(LabelPayload.Encode(layout, label));
            if (innerWidth - innerHeight >= SideTextMinMm + 1.5f)
            {
                cell.Row(row =>
                {
                    row.ConstantItem(innerHeight, Unit.Millimetre).Height(innerHeight, Unit.Millimetre).Svg(code);
                    row.RelativeItem().PaddingLeft(1.5f, Unit.Millimetre).Column(text => Lines(text, label));
                });
                return;
            }

            var side = Math.Min(innerWidth, innerHeight * 0.6f);
            cell.Column(column =>
            {
                column.Item().AlignCenter().Width(side, Unit.Millimetre).Height(side, Unit.Millimetre).Svg(code);
                column.Item().PaddingTop(0.5f, Unit.Millimetre).ScaleToFit().Column(text => Lines(text, label));
            });
            return;
        }

        cell.Column(column =>
        {
            column.Item().Height((heightMm - 3f) * 0.45f, Unit.Millimetre).Svg(Code128.Svg(label.InventoryNumber));
            column.Item().PaddingTop(0.5f, Unit.Millimetre).Column(text => Lines(text, label));
        });
    }

    private static void Lines(ColumnDescriptor text, LabelContent label)
    {
        for (var i = 0; i < label.Lines.Count; i++)
        {
            var line = text.Item().Text(label.Lines[i]).ClampLines(1);
            if (i == 0)
            {
                line.Bold();
            }
        }
    }

    private static string QrSvg(string content)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: true);
    }
}
