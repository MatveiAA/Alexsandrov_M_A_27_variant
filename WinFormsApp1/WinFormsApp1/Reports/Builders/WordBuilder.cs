using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Lab3.Builders;

/// <summary>Builds a DOCX with repeated table headers, fixed column widths and A4 page layout.</summary>
public sealed class WordBuilder
{
    private const int PageWidth = 11906;
    private const int PageMargin = 900;
    private const int AvailableWidth = PageWidth - 2 * PageMargin;
    private readonly W.Body body = new();

    public WordBuilder AddHeading(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        body.Append(Paragraph(text, "Lab3Heading", bold: true));
        return this;
    }

    public WordBuilder AddText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        body.Append(Paragraph(text, "Normal"));
        return this;
    }

    /// <summary>Column widths are centimeters; if omitted, distributes the printable width equally.</summary>
    public WordBuilder AddTable(IEnumerable<string> headers, IEnumerable<IReadOnlyList<string?>> rows,
        IReadOnlyList<double>? columnWidthsCm = null)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        var headings = headers.ToArray();
        if (headings.Length is < 1 or > 63 || headings.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Требуется от 1 до 63 непустых заголовков.", nameof(headers));
        if (columnWidthsCm is not null && (columnWidthsCm.Count != headings.Length ||
            columnWidthsCm.Any(cm => !double.IsFinite(cm) || cm < 0.1 || cm > 17.83)))
            throw new ArgumentException("Укажите допустимую ширину в сантиметрах для каждой колонки.", nameof(columnWidthsCm));
        var widths = columnWidthsCm is null
            ? headings.Select((_, i) => AvailableWidth / headings.Length + (i < AvailableWidth % headings.Length ? 1 : 0)).ToArray()
            : columnWidthsCm.Select(cm => (int)Math.Round(cm * 1440 / 2.54)).ToArray();
        if (widths.Sum() > AvailableWidth)
            throw new ArgumentException("Суммарная ширина таблицы превышает область печати (около 17,83 см).", nameof(columnWidthsCm));

        // Materialize all rows before changing the document; enumerate caller sequences only once.
        var allRows = new IReadOnlyList<string?>[] { headings }.Concat(rows.Select((row, index) =>
        {
            if (row is null || row.Count != headings.Length)
                throw new ArgumentException($"Строка {index + 1}: ожидается {headings.Length} ячеек.", nameof(rows));
            return (IReadOnlyList<string?>)row.ToArray();
        })).ToArray();
        var table = new W.Table(new W.TableProperties(
            new W.TableWidth { Type = W.TableWidthUnitValues.Dxa, Width = Dxa(widths.Sum()) },
            new W.TableBorders(Border<W.TopBorder>(), Border<W.LeftBorder>(), Border<W.BottomBorder>(),
                Border<W.RightBorder>(), Border<W.InsideHorizontalBorder>(), Border<W.InsideVerticalBorder>()),
            new W.TableLayout { Type = W.TableLayoutValues.Fixed }),
            new W.TableGrid(widths.Select(w => new W.GridColumn { Width = Dxa(w) })));
        table.Append(Row(allRows.First(), widths, true));
        table.Append(allRows.Skip(1).Select(row => Row(row, widths, false)));
        body.Append(table);
        return this;
    }

    public void Save(string path) => BuilderOutput.Save(path, stream =>
    {
        using var package = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        main.AddNewPart<StyleDefinitionsPart>().Styles = CreateStyles();
        var content = (W.Body)body.CloneNode(true);
        content.Append(new W.SectionProperties(
            new W.PageSize { Width = PageWidth, Height = 16838U },
            new W.PageMargin { Top = 1000, Bottom = 1000, Left = PageMargin, Right = PageMargin, Header = 450U, Footer = 450U, Gutter = 0U }));
        main.Document = new W.Document(content);
    });

    private static W.Styles CreateStyles() => new(
        new W.Style(
            new W.StyleName { Val = "Normal" },
            new W.StyleParagraphProperties(new W.SpacingBetweenLines { After = "120" }),
            new W.StyleRunProperties(new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" },
                new W.FontSize { Val = "22" }, new W.Languages { Val = "ru-RU" }))
        { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true },
        new W.Style(
            new W.StyleName { Val = "Заголовок отчёта" }, new W.BasedOn { Val = "Normal" },
            new W.StyleParagraphProperties(new W.KeepNext(), new W.SpacingBetweenLines { Before = "240", After = "120" },
                new W.OutlineLevel { Val = 0 }),
            new W.StyleRunProperties(new W.Bold(), new W.Color { Val = "17365D" }, new W.FontSize { Val = "32" }))
        { Type = W.StyleValues.Paragraph, StyleId = "Lab3Heading" },
        new W.Style(
            new W.StyleName { Val = "Ячейка отчёта" }, new W.BasedOn { Val = "Normal" },
            new W.StyleParagraphProperties(new W.SpacingBetweenLines { Before = "65", After = "65" }))
        { Type = W.StyleValues.Paragraph, StyleId = "Lab3Cell" });

    private static W.TableRow Row(IReadOnlyList<string?> cells, int[] widths, bool header)
    {
        var row = new W.TableRow();
        if (header) row.Append(new W.TableRowProperties(new W.TableHeader()));
        row.Append(cells.Select((text, i) =>
        {
            var properties = new W.TableCellProperties(new W.TableCellWidth
            { Width = Dxa(widths[i]), Type = W.TableWidthUnitValues.Dxa });
            if (header) properties.Append(new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = "DCE9F5" });
            return new W.TableCell(properties, Paragraph(text ?? string.Empty, "Lab3Cell", header));
        }));
        return row;
    }

    private static W.Paragraph Paragraph(string text, string style, bool bold = false)
    {
        var run = new W.Run();
        if (bold) run.Append(new W.RunProperties(new W.Bold()));
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i != 0) run.Append(new W.Break());
            var fields = lines[i].Split('\t');
            for (var j = 0; j < fields.Length; j++)
            {
                if (j != 0) run.Append(new W.TabChar());
                run.Append(new W.Text(fields[j]) { Space = SpaceProcessingModeValues.Preserve });
            }
        }
        return new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }), run);
    }

    private static string Dxa(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static T Border<T>() where T : W.BorderType, new() =>
        new() { Val = W.BorderValues.Single, Size = 6U, Color = "A8B9CB" };
}
