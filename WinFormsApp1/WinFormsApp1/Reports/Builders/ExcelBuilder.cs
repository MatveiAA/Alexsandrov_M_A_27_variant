using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using X = DocumentFormat.OpenXml.Spreadsheet;

namespace Lab3.Builders;

/// <summary>Builds a single-sheet XLSX with typed cells, bordered tables and optional totals.</summary>
public sealed class ExcelBuilder
{
    private const int MaximumRows = 1_048_576;
    private const int MaximumColumns = 16_384;
    private const uint Plain = 0, Heading = 1, Header = 2, Body = 3, Total = 4;
    private const uint BodyDate = 5, TotalDate = 6, BodyTimestamp = 7, TotalTimestamp = 8;
    private readonly string sheetName;
    private readonly X.SheetData data = new();
    private readonly Dictionary<int, double> columnWidths = new();
    private readonly List<int> mergedRows = new();
    private int nextRow = 1;
    private int maxColumns = 1;

    public ExcelBuilder(string sheetName = "Операции")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        if (sheetName.Length > 31 || sheetName.IndexOfAny(['[', ']', ':', '*', '?', '/', '\\']) >= 0 ||
            sheetName.StartsWith('\'') || sheetName.EndsWith('\'') || sheetName.Any(char.IsControl) ||
            sheetName.Equals("History", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Недопустимое имя листа Excel.", nameof(sheetName));
        this.sheetName = sheetName;
    }

    public ExcelBuilder AddHeading(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return AddLine(text, Heading);
    }

    public ExcelBuilder AddText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return AddLine(text, Plain);
    }

    /// <summary>
    /// Adds a table. <paramref name="totals"/> contains calculated values, normally projected with LINQ;
    /// put a label in its first cell or pass null/empty in that cell to use «Итого».
    /// Supported cells: null, string, bool, primitive numeric types, DateOnly, DateTime.
    /// </summary>
    public ExcelBuilder AddTable(IEnumerable<string> headers, IEnumerable<IReadOnlyList<object?>> rows,
        IReadOnlyList<object?>? totals = null)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        var captions = headers.Take(MaximumColumns + 1).ToArray();
        if (captions.Length is < 1 or > MaximumColumns || captions.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Укажите допустимое число непустых заголовков (1–16384).", nameof(headers));
        if (totals is not null && totals.Count != captions.Length)
            throw new ArgumentException($"Строка итогов должна содержать {captions.Length} ячеек.", nameof(totals));

        var stagedRows = new X.SheetData();
        var widths = new double[captions.Length];
        var rowIndex = nextRow;
        void Stage(IReadOnlyList<object?> values, uint style, string parameter)
        {
            EnsureRow(rowIndex);
            if (values is null || values.Count != captions.Length)
                throw new ArgumentException($"Строка Excel {rowIndex}: ожидается {captions.Length} ячеек.", parameter);
            var row = new X.Row { RowIndex = (uint)rowIndex };
            for (var i = 0; i < values.Count; i++)
            {
                var cell = CreateCell(values[i], style);
                cell.CellReference = ColumnName(i + 1) + rowIndex.ToString(CultureInfo.InvariantCulture);
                row.Append(cell);
                widths[i] = Math.Max(widths[i], EstimateWidth(values[i]));
            }
            stagedRows.Append(row);
            rowIndex++;
        }

        Stage(captions, Header, nameof(headers));
        foreach (var row in rows) Stage(row, Body, nameof(rows));
        if (totals is not null)
        {
            var values = totals.ToArray();
            if (values[0] is null or string { Length: 0 }) values[0] = "Итого";
            Stage(values, Total, nameof(totals));
        }

        foreach (var row in stagedRows.Elements<X.Row>().ToArray())
        {
            row.Remove();
            data.Append(row);
        }
        for (var i = 0; i < widths.Length; i++) Widen(i + 1, widths[i]);
        maxColumns = Math.Max(maxColumns, captions.Length);
        nextRow = rowIndex;
        return this;
    }

    public void Save(string path) => BuilderOutput.Save(path, stream =>
    {
        using var package = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
        var book = package.AddWorkbookPart();
        book.Workbook = new X.Workbook(new X.WorkbookProperties { Date1904 = false });
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = CreateStyles();
        var part = book.AddNewPart<WorksheetPart>();
        var sheet = new X.Worksheet(new X.SheetFormatProperties { DefaultRowHeight = 15D });
        if (columnWidths.Count != 0)
            sheet.Append(new X.Columns(columnWidths.OrderBy(pair => pair.Key).Select(pair => new X.Column
            {
                Min = (uint)pair.Key, Max = (uint)pair.Key, Width = pair.Value, CustomWidth = true
            })));
        sheet.Append(data.CloneNode(true));
        if (maxColumns > 1 && mergedRows.Count != 0)
        {
            var last = ColumnName(maxColumns);
            sheet.Append(new X.MergeCells(mergedRows.Select(row =>
            {
                var index = row.ToString(CultureInfo.InvariantCulture);
                return new X.MergeCell { Reference = $"A{index}:{last}{index}" };
            })));
        }
        part.Worksheet = sheet;
        book.Workbook.Append(new X.Sheets(new X.Sheet { Id = book.GetIdOfPart(part), SheetId = 1U, Name = sheetName }));
    });

    private ExcelBuilder AddLine(string text, uint style)
    {
        EnsureRow(nextRow);
        var cell = CreateCell(text, style);
        cell.CellReference = "A" + nextRow.ToString(CultureInfo.InvariantCulture);
        var row = new X.Row(cell) { RowIndex = (uint)nextRow };
        var lineCount = 1 + text.Replace("\r\n", "\n").Count(ch => ch is '\r' or '\n');
        // Excel does not automatically fit the height of merged cells.
        row.Height = Math.Min(409, (style == Heading ? 24 : 16) * lineCount + 2);
        row.CustomHeight = true;
        data.Append(row);
        mergedRows.Add(nextRow++);
        return this;
    }

    private static X.Cell CreateCell(object? value, uint style)
    {
        var cell = new X.Cell { StyleIndex = style };
        switch (value)
        {
            case null:
                break; // Styled but genuinely blank.
            case string text:
                if (text.Length > 32_767)
                    throw new ArgumentException("Текст ячейки Excel не может превышать 32767 знаков.", nameof(value));
                cell.DataType = X.CellValues.InlineString;
                cell.InlineString = new X.InlineString(new X.Text(EscapeExcelText(text)) { Space = SpaceProcessingModeValues.Preserve });
                break;
            case bool boolean:
                cell.DataType = X.CellValues.Boolean;
                cell.CellValue = new X.CellValue(boolean ? "1" : "0");
                break;
            case DateOnly date:
                SetDate(date.ToDateTime(TimeOnly.MinValue), false);
                break;
            case DateTime timestamp:
                SetDate(timestamp, timestamp.TimeOfDay != TimeSpan.Zero);
                break;
            case double d when double.IsFinite(d):
                SetNumber(d.ToString("R", CultureInfo.InvariantCulture));
                break;
            case float f when float.IsFinite(f):
                SetNumber(f.ToString("R", CultureInfo.InvariantCulture));
                break;
            case byte or sbyte or short or ushort or int or uint or long or ulong or decimal:
                SetNumber(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture));
                break;
            default:
                throw new ArgumentException($"Недопустимое значение Excel ({value.GetType().Name}).", nameof(value));
        }
        return cell;

        void SetNumber(string number)
        {
            cell.DataType = X.CellValues.Number;
            cell.CellValue = new X.CellValue(number);
        }

        void SetDate(DateTime date, bool includeTime)
        {
            if (date < new DateTime(1900, 1, 1))
                throw new ArgumentException("Числовая дата Excel должна быть не ранее 01.01.1900.", nameof(value));
            // Excel includes a fictitious 1900-02-29; before March its serial is one less than OA.
            var serial = date.ToOADate() - (date < new DateTime(1900, 3, 1) ? 1 : 0);
            SetNumber(serial.ToString("R", CultureInfo.InvariantCulture));
            cell.StyleIndex = (style == Total, includeTime) switch
            {
                (false, false) => BodyDate, (true, false) => TotalDate,
                (false, true) => BodyTimestamp, (true, true) => TotalTimestamp
            };
        }
    }

    private static string EscapeExcelText(string value)
    {
        // Protect literal _xHHHH_ sequences and encode XML-forbidden UTF-16 code units per ST_Xstring.
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                sb.Append(c).Append(value[++i]);
                continue;
            }
            if ((c < ' ' && c != '\n' && c != '\t') || char.IsSurrogate(c) || c is '\ufffe' or '\uffff' ||
                (c == '_' && i + 6 < value.Length && value[i + 1] == 'x' && value[i + 6] == '_' &&
                 Uri.IsHexDigit(value[i + 2]) && Uri.IsHexDigit(value[i + 3]) &&
                 Uri.IsHexDigit(value[i + 4]) && Uri.IsHexDigit(value[i + 5])))
            {
                sb.Append("_x").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append('_');
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static double EstimateWidth(object? value) => value switch
    {
        string text => Math.Clamp(text.Split('\n').Max(line => line.Length) + 3, 10, 52),
        DateTime date when date.TimeOfDay != TimeSpan.Zero => 21,
        DateTime or DateOnly => 13,
        IFormattable number => Math.Clamp(number.ToString(null, CultureInfo.InvariantCulture).Length + 3, 10, 26),
        _ => 10
    };

    private void Widen(int index, double width) =>
        columnWidths[index] = Math.Max(width, columnWidths.GetValueOrDefault(index));

    private static void EnsureRow(int row)
    {
        if (row > MaximumRows) throw new InvalidOperationException("Достигнут предел числа строк Excel (1048576).");
    }

    private static string ColumnName(int column)
    {
        Span<char> buffer = stackalloc char[3];
        var start = buffer.Length;
        while (column > 0)
        {
            column--;
            buffer[--start] = (char)('A' + column % 26);
            column /= 26;
        }
        return new string(buffer[start..]);
    }

    private static X.Stylesheet CreateStyles()
    {
        const uint date = 164, timestamp = 165;
        return new X.Stylesheet(
            new X.NumberingFormats(
                new X.NumberingFormat { NumberFormatId = date, FormatCode = "dd.mm.yyyy" },
                new X.NumberingFormat { NumberFormatId = timestamp, FormatCode = "dd.mm.yyyy hh:mm:ss" }) { Count = 2U },
            new X.Fonts(Font(), Font(bold: true), Font(bold: true, size: 16, rgb: "FF17365D"),
                Font(bold: true, rgb: "FFFFFFFF")) { Count = 4U },
            new X.Fills(
                new X.Fill(new X.PatternFill { PatternType = X.PatternValues.None }),
                new X.Fill(new X.PatternFill { PatternType = X.PatternValues.Gray125 }),
                Fill("FF315B7D"), Fill("FFDCE9F5")) { Count = 4U },
            new X.Borders(new X.Border(), new X.Border(
                new X.LeftBorder(new X.Color { Rgb = "FFA8B9CB" }) { Style = X.BorderStyleValues.Thin },
                new X.RightBorder(new X.Color { Rgb = "FFA8B9CB" }) { Style = X.BorderStyleValues.Thin },
                new X.TopBorder(new X.Color { Rgb = "FFA8B9CB" }) { Style = X.BorderStyleValues.Thin },
                new X.BottomBorder(new X.Color { Rgb = "FFA8B9CB" }) { Style = X.BorderStyleValues.Thin },
                new X.DiagonalBorder())) { Count = 2U },
            new X.CellStyleFormats(new X.CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0 }) { Count = 1U },
            new X.CellFormats(Style(), Style(font: 2), Style(font: 3, fill: 2, border: 1, center: true),
                Style(border: 1), Style(font: 1, fill: 3, border: 1), Style(border: 1, number: date),
                Style(font: 1, fill: 3, border: 1, number: date), Style(border: 1, number: timestamp),
                Style(font: 1, fill: 3, border: 1, number: timestamp)) { Count = 9U },
            new X.CellStyles(new X.CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1U });
    }

    private static X.Font Font(bool bold = false, double size = 11, string rgb = "FF202936")
    {
        var font = new X.Font();
        if (bold) font.Append(new X.Bold());
        font.Append(new X.FontSize { Val = size }, new X.Color { Rgb = rgb }, new X.FontName { Val = "Calibri" });
        return font;
    }

    private static X.Fill Fill(string rgb) => new(new X.PatternFill(
        new X.ForegroundColor { Rgb = rgb }, new X.BackgroundColor { Indexed = 64U }) { PatternType = X.PatternValues.Solid });

    private static X.CellFormat Style(uint font = 0, uint fill = 0, uint border = 0, uint number = 0, bool center = false) => new(
        new X.Alignment
        {
            Horizontal = center ? X.HorizontalAlignmentValues.Center : X.HorizontalAlignmentValues.General,
            Vertical = X.VerticalAlignmentValues.Center, WrapText = true
        })
        {
            FontId = font, FillId = fill, BorderId = border, NumberFormatId = number, FormatId = 0,
            ApplyFont = font != 0, ApplyFill = fill != 0, ApplyBorder = border != 0,
            ApplyNumberFormat = number != 0, ApplyAlignment = true
        };
}
