using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes.Charts;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using Color = MigraDoc.DocumentObjectModel.Color;

namespace Lab3.Builders;

/// <summary>Builds an A4 PDF with embedded Windows Arial (or Segoe UI) and native MigraDoc pie charts.</summary>
public sealed class PdfBuilder
{
    private static readonly Color Ink = Color.FromRgb(35, 44, 58);
    private static readonly Color Navy = Color.FromRgb(23, 54, 93);
    private static readonly Color Rule = Color.FromRgb(175, 193, 213);
    private static readonly Color Pale = Color.FromRgb(237, 244, 251);
    private static readonly Color[] Palette =
    [
        Color.FromRgb(41, 101, 169), Color.FromRgb(218, 115, 36), Color.FromRgb(45, 149, 122),
        Color.FromRgb(138, 90, 176), Color.FromRgb(198, 67, 89), Color.FromRgb(30, 134, 167),
        Color.FromRgb(191, 151, 34), Color.FromRgb(106, 130, 67), Color.FromRgb(120, 89, 63),
        Color.FromRgb(111, 123, 151)
    ];
    private readonly Document document;
    private readonly Section section;

    public PdfBuilder()
    {
        document = new Document();
        document.Info.Title = "Отчёт ЛР3";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Arial";
        normal.Font.Size = Unit.FromPoint(11);
        normal.Font.Color = Ink;
        normal.ParagraphFormat.SpaceAfter = Unit.FromPoint(6);
        var heading = document.Styles.AddStyle("Lab3Heading", StyleNames.Normal);
        heading.Font.Color = Navy;
        heading.Font.Bold = true;
        heading.Font.Size = Unit.FromPoint(17);
        heading.ParagraphFormat.SpaceBefore = Unit.FromPoint(9);
        heading.ParagraphFormat.SpaceAfter = Unit.FromPoint(9);
        heading.ParagraphFormat.KeepWithNext = true;

        section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = Unit.FromCentimeter(2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(2);
        section.PageSetup.TopMargin = Unit.FromCentimeter(2);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
    }

    public PdfBuilder AddHeading(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        AddParagraph(text, "Lab3Heading");
        return this;
    }

    public PdfBuilder AddText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        AddParagraph(text, StyleNames.Normal);
        return this;
    }

    /// <summary>Values must be finite and nonnegative. Zero categories remain in the legend.</summary>
    public PdfBuilder AddPieChart(IEnumerable<(string Label, double Value)> slices, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(slices);
        var entries = slices.ToArray();
        if (entries.Any(entry => string.IsNullOrWhiteSpace(entry.Label) || !double.IsFinite(entry.Value) || entry.Value < 0))
            throw new ArgumentException("Категории должны иметь названия и конечные неотрицательные значения.", nameof(slices));

        if (!string.IsNullOrWhiteSpace(title)) AddHeading(title);
        var largest = entries.Select(entry => entry.Value).DefaultIfEmpty().Max();
        if (largest == 0)
        {
            AddText("Нет положительных значений для построения диаграммы.");
            return this;
        }

        // Normalize by the largest value, so summing even several huge finite input values does not overflow.
        var weights = entries.Select(entry => entry.Value / largest).ToArray();
        var weightSum = weights.Sum();
        var chart = section.AddChart(ChartType.Pie2D);
        chart.Width = Unit.FromCentimeter(17);
        chart.Height = Unit.FromCentimeter(9);
        chart.PlotArea.TopPadding = Unit.FromPoint(6);
        chart.PlotArea.BottomPadding = Unit.FromPoint(8);
        chart.PlotArea.LeftPadding = Unit.FromPoint(8);
        chart.PlotArea.RightPadding = Unit.FromPoint(8);
        var series = chart.SeriesCollection.AddSeries();
        series.LineFormat.Color = Colors.White;
        series.LineFormat.Width = Unit.FromPoint(0.75);
        var labels = chart.XValues.AddXSeries();
        for (var i = 0; i < entries.Length; i++)
        {
            if (weights[i] == 0) continue;
            var point = series.Add(weights[i]);
            point.FillFormat.Color = Palette[i % Palette.Length];
            labels.Add(entries[i].Label);
        }
        AddLegend(entries, weights, weightSum);
        return this;
    }

    /// <summary>Saves the PDF. PDFsharp font resolution is initialized on the first save.</summary>
    /// <remarks>If the host already configures PDFsharp, its resolver must support Arial and Courier New,
    /// or it must leave the fallback resolver slot available before any fonts are used.</remarks>
    public void Save(string path)
    {
        WindowsFontResolver.EnsureRegistered();
        BuilderOutput.Save(path, stream =>
        {
            var renderer = new PdfDocumentRenderer { Document = document.Clone() };
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            pdf.Save(stream, closeStream: false);
        });
    }

    private void AddLegend((string Label, double Value)[] entries, double[] weights, double weightSum)
    {
        var table = section.AddTable();
        table.Borders.Color = Rule;
        table.Borders.Width = Unit.FromPoint(0.5);
        table.Format.Font.Size = Unit.FromPoint(10);
        table.Format.SpaceAfter = Unit.FromPoint(3);
        table.Format.SpaceBefore = Unit.FromPoint(3);
        table.AddColumn(Unit.FromCentimeter(0.8));
        table.AddColumn(Unit.FromCentimeter(9.2));
        table.AddColumn(Unit.FromCentimeter(4.0));
        table.AddColumn(Unit.FromCentimeter(3.0));

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Format.Font.Bold = true;
        header.Shading.Color = Pale;
        header.Cells[1].AddParagraph("Категория");
        header.Cells[2].AddParagraph("Значение");
        header.Cells[3].AddParagraph("Доля");

        var russian = CultureInfo.GetCultureInfo("ru-RU");
        for (var i = 0; i < entries.Length; i++)
        {
            var row = table.AddRow();
            if (weights[i] > 0) row.Cells[0].Shading.Color = Palette[i % Palette.Length];
            row.Cells[1].AddParagraph(entries[i].Label);
            row.Cells[2].AddParagraph(entries[i].Value.ToString("G", russian)).Format.Alignment = ParagraphAlignment.Right;
            row.Cells[3].AddParagraph((weights[i] / weightSum).ToString("P1", russian)).Format.Alignment = ParagraphAlignment.Right;
        }
    }

    private void AddParagraph(string text, string style)
    {
        var paragraph = section.AddParagraph();
        paragraph.Style = style;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i != 0) paragraph.AddLineBreak();
            paragraph.AddText(lines[i]);
        }
    }

    private sealed class WindowsFontResolver : IFontResolver
    {
        private static readonly object RegistrationLock = new();
        private static readonly string[][] Arial =
        [
            ["arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf"],
            ["segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf"]
        ];
        private readonly string directory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        internal static void EnsureRegistered()
        {
            // PDFsharp caches fonts process-wide. Never reset or replace a resolver owned by the host.
            lock (RegistrationLock)
            {
                if (GlobalFontSettings.FontResolver is WindowsFontResolver ||
                    GlobalFontSettings.FallbackFontResolver is WindowsFontResolver) return;
                if (!OperatingSystem.IsWindows())
                    throw new PlatformNotSupportedException("Для PDF требуются установленные шрифты Windows Arial или Segoe UI.");
                if (GlobalFontSettings.FontResolver is null)
                    GlobalFontSettings.FontResolver = new WindowsFontResolver();
                else if (GlobalFontSettings.FallbackFontResolver is null)
                    GlobalFontSettings.FallbackFontResolver = new WindowsFontResolver();
            }
        }

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            // MigraDoc also resolves its Courier New error and bullet faces before rendering any content.
            if (!familyName.Equals("Arial", StringComparison.OrdinalIgnoreCase) &&
                !familyName.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase) &&
                !familyName.Equals("Courier New", StringComparison.OrdinalIgnoreCase)) return null;
            var index = (bold ? 1 : 0) + (italic ? 2 : 0);
            foreach (var faces in Arial)
                if (faces.All(face => File.Exists(Path.Combine(directory, face))))
                    return new FontResolverInfo(faces[index]);
            throw new FileNotFoundException($"В каталоге «{directory}» не найден комплект Arial или Segoe UI.");
        }

        public byte[]? GetFont(string faceName) => Arial.Any(faces => faces.Contains(faceName, StringComparer.Ordinal))
            ? File.ReadAllBytes(Path.Combine(directory, faceName)) : null;
    }
}
