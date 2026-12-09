using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Visible grid edges, independently of which adjacent cell carries the native declaration.
// Conditional table styles and unresolved native weight ties are deliberately unqualified.
public static class CollapsedBorderExpectations
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private sealed record Border(string Style, int Size, string? Color);
    private readonly record struct DoubleWidths(decimal First, decimal Gap, decimal Second)
    {
        public DoubleWidths Reverse() => new(Second, Gap, First);
    }
    private sealed record Cell(XElement Xml, XElement Row, int Identity);
    private static readonly Border None = new("none", 0, null);

    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var errors = new List<string>(); using var zip = ZipFile.OpenRead(path);
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true); if (main is null) { return errors; }
        return Check(zip, main, Read(zip, main), intent, errors);
    }

    internal static IReadOnlyList<string> Check(ZipArchive zip, string main, XDocument document, JsonElement intent, List<string> errors)
    {
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, false);
        var styles = stylePart is null ? new XDocument() : Read(zip, stylePart);
        foreach (var spec in intent.EnumerateArray())
        {
            var caption = spec.GetProperty("caption").GetString();
            var selected = document.Descendants(W + "tbl").Where(t => spec.TryGetProperty("firstCellText", out var anchor)
                ? t.Elements(W + "tr").FirstOrDefault()?.Elements(W + "tc").FirstOrDefault()?.Elements(W + "p").FirstOrDefault() is { } paragraph && DocumentText.Read(paragraph) == anchor.GetString()
                : (string?)t.Element(W + "tblPr")?.Element(W + "tblCaption")?.Attribute(W + "val") == caption).ToArray();
            if (selected.Length != 1) { errors.Add("A collapsed table is missing or ambiguous: " + caption); continue; }
            var table = selected[0]; var rows = table.Elements(W + "tr").ToArray(); var columns = table.Element(W + "tblGrid")?.Elements(W + "gridCol").Count() ?? 0;
            if (columns != spec.GetProperty("columns").GetInt32() || rows.Length != spec.GetProperty("rows").GetInt32())
            { errors.Add("Collapsed table geometry differs: " + caption); continue; }
            var chain = StyleChain(table); var grid = new Cell?[rows.Length, columns]; var active = new int?[columns]; var identity = 0;
            var direction = new[] { table.Element(W + "tblPr")?.Element(W + "bidiVisual") }
                .Concat(chain.Select(s => s.Element(W + "tblPr")?.Element(W + "bidiVisual"))).FirstOrDefault(n => n is not null);
            if (direction is not null && (string?)direction.Attribute(W + "val") is not ("false" or "0" or "off"))
            { errors.Add("Right-to-left table borders are unqualified by this reader."); }
            for (var r = 0; r < rows.Length; r++)
            {
                var column = 0;
                foreach (var cell in rows[r].Elements(W + "tc"))
                {
                    var properties = cell.Element(W + "tcPr"); var span = (int?)properties?.Element(W + "gridSpan")?.Attribute(W + "val") ?? 1;
                    if (span < 1 || span > columns - column) { errors.Add("A native collapsed cell exceeds its grid."); break; }
                    var merge = properties?.Element(W + "vMerge"); var continuing = merge is not null && (string?)merge.Attribute(W + "val") != "restart";
                    var id = continuing ? active[column] ?? -1 : identity++;
                    if (id < 0 || continuing && Enumerable.Range(column, span).Any(c => active[c] != id)) { errors.Add("A native collapsed vertical merge has no matching anchor."); }
                    var value = new Cell(cell, rows[r], id);
                    for (var c = column; c < column + span; c++) { grid[r, c] = value; active[c] = merge is null ? null : id; }
                    column += span;
                }
                if (column != columns) { errors.Add("A collapsed native row does not cover its grid."); }
            }
            var positions = new List<(int Row, int Column, int Identity)>();
            for (var r = 0; r < rows.Length; r++) { for (var c = 0; c < columns; c++) { if (grid[r, c] is { } cell) { positions.Add((r, c, cell.Identity)); } } }
            var merged = new List<(int Row, int Column, int Width, int Height)>();
            foreach (var group in positions.GroupBy(p => p.Identity).Where(g => g.Count() > 1))
            {
                var top = group.Min(p => p.Row); var left = group.Min(p => p.Column); var width = group.Max(p => p.Column) - left + 1; var height = group.Max(p => p.Row) - top + 1;
                if (group.Count() != width * height) { errors.Add("A collapsed native merge is not rectangular."); }
                merged.Add((top, left, width, height));
            }
            var wantedMerges = spec.TryGetProperty("merges", out var merges) ? merges.EnumerateArray().Select(m =>
                (Row: m.GetProperty("row").GetInt32(), Column: m.GetProperty("column").GetInt32(), Width: m.GetProperty("width").GetInt32(), Height: m.GetProperty("height").GetInt32())).ToArray() : [];
            if (!merged.Order().SequenceEqual(wantedMerges.Order())) { errors.Add("Collapsed table merge geometry differs: " + caption); }
            foreach (var node in table.Elements(W + "tblPr").Concat(rows.SelectMany(r => r.Elements(W + "tblPrEx"))).Concat(chain.SelectMany(s => s.Elements(W + "tblPr"))))
            {
                var spacing = node.Element(W + "tblCellSpacing");
                if (spacing is not null && (string?)spacing.Attribute(W + "w") != "0") { errors.Add("Native cell spacing prevents border collapse."); }
            }
            foreach (var edge in spec.GetProperty("edges").EnumerateArray())
            {
                var r = edge.GetProperty("row").GetInt32(); var c = edge.GetProperty("column").GetInt32(); var vertical = edge.GetProperty("axis").GetString() == "vertical";
                if (r < 0 || c < 0 || r >= rows.Length + (vertical ? 0 : 1) || c >= columns + (vertical ? 1 : 0))
                { errors.Add("An intended edge is outside its grid."); continue; }
                var first = vertical ? c == 0 ? null : grid[r, c - 1] : r == 0 ? null : grid[r - 1, c];
                var second = vertical ? c == columns ? null : grid[r, c] : r == rows.Length ? null : grid[r, c];
                var actual = first is not null && second is not null && first.Identity == second.Identity ? None
                    : Winner(Get(first, vertical ? "right" : "bottom", vertical ? c == columns : r == rows.Length),
                        Get(second, vertical ? "left" : "top", vertical ? c == 0 : r == 0));
                var color = edge.GetProperty("color").GetString()?.ToUpperInvariant();
                if (actual.Color != color || !Matches(actual, edge))
                { errors.Add("Visible collapsed border differs: " + caption + " " + edge.GetProperty("axis").GetString() + " " + r + "," + c); }
            }

            List<XElement> StyleChain(XElement selectedTable)
            {
                var result = new List<XElement>(); var seen = new HashSet<string>(StringComparer.Ordinal);
                var id = (string?)selectedTable.Element(W + "tblPr")?.Element(W + "tblStyle")?.Attribute(W + "val");
                while (id is not null)
                {
                    if (!seen.Add(id)) { errors.Add("Native table styles contain a cycle."); break; }
                    var found = styles.Descendants(W + "style").Where(n => (string?)n.Attribute(W + "styleId") == id && (string?)n.Attribute(W + "type") == "table").ToArray();
                    if (found.Length != 1) { errors.Add("A live native table style is missing or ambiguous."); break; }
                    if (found[0].Elements(W + "tblStylePr").SelectMany(p => p.Descendants()).Any(n => n.Name == W + "tblBorders" || n.Name == W + "tcBorders" || n.Name == W + "tblCellSpacing"))
                    { errors.Add("Conditional table borders are unqualified by this reader."); }
                    result.Add(found[0]); id = (string?)found[0].Element(W + "basedOn")?.Attribute(W + "val");
                }
                return result;
            }
            Border Get(Cell? cell, string side, bool outer)
            {
                if (cell is null) { return None; }
                var tableSide = outer ? side : side is "left" or "right" ? "insideV" : "insideH";
                var candidates = new[] { Side(cell.Xml.Element(W + "tcPr")?.Element(W + "tcBorders"), side) }
                    .Concat(chain.Select(s => Side(s.Element(W + "tcPr")?.Element(W + "tcBorders"), side)))
                    .Append(Side(cell.Row.Element(W + "tblPrEx")?.Element(W + "tblBorders"), tableSide))
                    .Append(Side(table.Element(W + "tblPr")?.Element(W + "tblBorders"), tableSide))
                    .Concat(chain.Select(s => Side(s.Element(W + "tblPr")?.Element(W + "tblBorders"), tableSide)));
                foreach (var node in candidates)
                {
                    var style = (string?)node?.Attribute(W + "val"); if (node is null || style == "none") { continue; }
                    if (style == "nil") { return new("nil", 0, null); }
                    if (!int.TryParse((string?)node.Attribute(W + "sz"), NumberStyles.None, CultureInfo.InvariantCulture, out var size)) { errors.Add("A visible native border has no qualified width."); }
                    if (node.Attribute(W + "themeColor") is not null) { errors.Add("A native themed border is unqualified by this reader."); }
                    var border = new Border(style ?? "", size, ((string?)node.Attribute(W + "color"))?.ToUpperInvariant());
                    if (Weight(border) == 0) { errors.Add("An edge uses an unqualified native border style or width."); }
                    return border;
                }
                return None;
            }
            static XElement? Side(XElement? borders, string side)
                => (side is "left" or "right" ? borders?.Element(W + (side == "left" ? "start" : "end")) : null) ?? borders?.Element(W + side);
        }
        return errors;

        Border Winner(Border a, Border b)
        {
            if (a.Style == "nil" || b.Style == "nil") { return None; }
            if (a == None) { return b; } if (b == None || a == b) { return a; }
            var first = Weight(a); var second = Weight(b);
            if (first == second)
            {
                var equivalent = Components(a) is { } widths && a.Color == b.Color && widths == Components(b);
                if (!equivalent)
                { errors.Add("A native edge has an unqualified style/color weight tie."); }
                return a;
            }
            return first > second ? a : b;
        }
    }

    private static XDocument Read(ZipArchive zip, string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }

    private static bool Matches(Border actual, JsonElement wanted)
    {
        if (wanted.TryGetProperty("components", out var components))
        {
            // The intent gives strokes in left-to-right or top-to-bottom order.
            var expected = new DoubleWidths(components.GetProperty("first").GetDecimal(),
                components.GetProperty("gap").GetDecimal(), components.GetProperty("second").GetDecimal());
            return Components(actual) == expected;
        }
        var style = wanted.GetProperty("style").GetString();
        var width = wanted.GetProperty("widthPoints").GetDecimal();
        var actualWidth = actual.Size * (actual.Style == "double" ? 3m : 1m) / 8;
        var tolerance = style == "none" ? 0 : style == "double" ? 3m / 16 : 1m / 16;
        return actual.Style == style && Math.Abs(actualWidth - width) <= tolerance;
    }

    private static DoubleWidths? Components(Border border)
    {
        var size = border.Size / 8m;
        var widths = border.Style switch
        {
            "double" => new DoubleWidths(size, size, size),
            "thinThickSmallGap" or "thickThinSmallGap" => new(size, 0.75m, 0.75m),
            "thinThickMediumGap" or "thickThinMediumGap" => new(size, size / 2, size / 2),
            "thinThickLargeGap" or "thickThinLargeGap" => new(1.5m, size, 0.75m),
            _ => (DoubleWidths?)null
        };
        return border.Style.StartsWith("thickThin", StringComparison.Ordinal) ? widths?.Reverse() : widths;
    }

    private static int Weight(Border value) => value.Style switch
    {
        "single" => value.Size, "dotted" or "dashed" => 1, "double" => value.Size * 3,
        "thinThickSmallGap" => value.Size * 11, "thickThinSmallGap" => value.Size * 12,
        "thinThickMediumGap" => value.Size * 14, "thickThinMediumGap" => value.Size * 15,
        "thinThickLargeGap" => value.Size * 17, "thickThinLargeGap" => value.Size * 18, _ => 0
    };
}
