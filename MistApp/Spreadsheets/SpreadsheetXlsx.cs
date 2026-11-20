// Author: AAmistAI
using ClosedXML.Excel;
using System.Text.Json.Nodes;
namespace MistApp.Spreadsheets;

// Deliberately a basic-cell importer, not an Excel feature round-trip converter.
public static class SpreadsheetXlsx
{
    public static string Import(string path)
    {
        using var book = new XLWorkbook(path);
        var sheets = new JsonObject(); var order = new JsonArray();
        foreach (var sheet in book.Worksheets)
        {
            var id = Guid.NewGuid().ToString("N"); order.Add(id);
            var rows = new JsonObject();
            foreach (var cell in sheet.CellsUsed(XLCellsUsedOptions.All))
            {
                var r = (cell.Address.RowNumber - 1).ToString(); var c = (cell.Address.ColumnNumber - 1).ToString();
                if (rows[r] is null) rows[r] = new JsonObject();
                var font = cell.Style.Font;
                var style = new JsonObject { ["ff"] = font.FontName, ["fs"] = font.FontSize, ["bl"] = font.Bold ? 1 : 0, ["it"] = font.Italic ? 1 : 0 };
                if (font.FontColor.ColorType == XLColorType.Color) style["cl"] = new JsonObject { ["rgb"] = Color(font.FontColor) };
                if (cell.Style.Fill.PatternType == XLFillPatternValues.Solid && cell.Style.Fill.BackgroundColor.ColorType == XLColorType.Color)
                    style["bg"] = new JsonObject { ["rgb"] = Color(cell.Style.Fill.BackgroundColor) };
                if (font.Underline != XLFontUnderlineValues.None) style["ul"] = new JsonObject { ["s"] = 1 };
                if (!string.IsNullOrEmpty(cell.Style.NumberFormat.Format)) style["n"] = new JsonObject { ["pattern"] = cell.Style.NumberFormat.Format };
                var data = new JsonObject { ["s"] = style };
                if (cell.HasFormula) data["f"] = "=" + cell.FormulaA1;
                else if (cell.DataType == XLDataType.Number) { data["v"] = cell.GetDouble(); data["t"] = 2; }
                else if (cell.DataType == XLDataType.Boolean) { data["v"] = cell.GetBoolean(); data["t"] = 3; }
                else { data["v"] = cell.GetFormattedString(); data["t"] = 1; }
                rows[r]![c] = data;
            }
            var merges = new JsonArray();
            foreach (var range in sheet.MergedRanges) merges.Add(new JsonObject { ["startRow"] = range.FirstRow().RowNumber() - 1, ["endRow"] = range.LastRow().RowNumber() - 1, ["startColumn"] = range.FirstColumn().ColumnNumber() - 1, ["endColumn"] = range.LastColumn().ColumnNumber() - 1 });
            sheets[id] = new JsonObject { ["id"] = id, ["name"] = sheet.Name, ["rowCount"] = Math.Max(1000, sheet.LastRowUsed()?.RowNumber() ?? 0), ["columnCount"] = Math.Max(26, sheet.LastColumnUsed()?.ColumnNumber() ?? 0), ["cellData"] = rows, ["mergeData"] = merges };
        }
        return new JsonObject { ["id"] = Guid.NewGuid().ToString("N"), ["name"] = System.IO.Path.GetFileNameWithoutExtension(path), ["sheetOrder"] = order, ["sheets"] = sheets }.ToJsonString();
    }
    private static string Color(XLColor color) => $"rgb({color.Color.R},{color.Color.G},{color.Color.B})";
}
