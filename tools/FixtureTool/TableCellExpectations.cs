using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Authored table-property fixture only. Native paragraph/character styles can supply text
// properties; conditional table styles remain outside this reader's qualified representations.
public static class TableCellExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var errors = new List<string>(); using var zip = ZipFile.OpenRead(path);
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true); if (main is null) { return errors; }
        return Check(zip, main, Read(zip, main), intent, errors);
    }

    internal static IReadOnlyList<string> Check(ZipArchive zip, string main, XDocument document, JsonElement intent, List<string> errors)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, false);
        var styles = stylePart is null ? new XDocument() : Read(zip, stylePart); var runs = new NativeRunProperties(styles);
        Require(document.Descendants(w + "p").Select(DocumentText.Read).SequenceEqual(intent.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString())), "Live table-fixture paragraphs differ.");
        Require(!document.Descendants(w + "fldChar").Any() && !document.Descendants(w + "fldSimple").Any(), "Unexpected field behavior in table-fixture text.");
        var tables = document.Descendants(w + "tbl").ToArray(); Require(tables.Length == 1, "Table-format fixture table count differs."); if (tables.Length != 1) { return errors; }
        var table = tables[0]; Require((string?)table.Element(w + "tblPr")?.Element(w + "tblCaption")?.Attribute(w + "val") == "Cascade", "Table-format fixture identity differs.");
        Require(table.Element(w + "tblGrid")?.Elements(w + "gridCol").Count() == 3 && table.Elements(w + "tr").Count() == 1, "Table-format fixture grid differs.");
        var selected = (string?)table.Element(w + "tblPr")?.Element(w + "tblStyle")?.Attribute(w + "val");
        var tableStyle = selected is null ? null : styles.Descendants(w + "style").SingleOrDefault(s => (string?)s.Attribute(w + "styleId") == selected);
        Require(tableStyle?.Descendants(w + "tblStylePr").Any() != true, "Conditional table styles are unqualified by this fixture reader.");
        var cells = table.Elements(w + "tr").SelectMany(r => r.Elements(w + "tc")).ToArray(); var expected = intent.GetProperty("tableCellFormatting").EnumerateArray().ToArray(); Require(cells.Length == expected.Length, "Table-format fixture cell count differs.");
        for (var index = 0; index < Math.Min(cells.Length, expected.Length); index++)
        {
            var cell = cells[index]; var spec = expected[index]; var properties = cell.Element(w + "tcPr");
            Require(((int?)properties?.Element(w + "gridSpan")?.Attribute(w + "val") ?? 1) == 1 && properties?.Element(w + "vMerge") is null, "Unexpected table-format fixture merge.");
            Require(string.Concat(cell.Elements(w + "p").Select(DocumentText.Read)) == spec.GetProperty("text").GetString(), "Table-format fixture cell text differs.");
            var segments = cell.Descendants(w + "r").Where(r => r.Descendants(w + "t").Any()).ToArray(); Require(segments.Length != 0, "Table-format fixture text runs are missing.");
            foreach (var run in segments)
            {
                Require(runs.Bold(run) == spec.GetProperty("bold").GetBoolean() && runs.Italic(run) == spec.GetProperty("italic").GetBoolean(), "Table-format fixture font weight/slant differs.");
                Require(!runs.Strike(run) && runs.Underline(run) == "none", "Unexpected table-format fixture text decoration.");
                Require(Equal(runs.Color(run), spec.GetProperty("color").GetString()), "Table-format fixture font color differs.");
                Require(runs.Font(run) == spec.GetProperty("font").GetString(), "Table-format fixture font face differs.");
                Require(decimal.TryParse(runs.Size(run), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var size) && size / 2 == spec.GetProperty("sizePoints").GetDecimal(), "Table-format fixture font size differs.");
            }
            var fill = (string?)properties?.Element(w + "shd")?.Attribute(w + "fill") ?? "auto";
            Require(Equal(fill, spec.GetProperty("fill").GetString()), "Table-format fixture fill differs.");
            var border = properties?.Element(w + "tcBorders")?.Element(w + "left"); var borderSpec = spec.GetProperty("leftBorder");
            Require((string?)border?.Attribute(w + "val") == "single" && (int?)border?.Attribute(w + "sz") == 6 && Equal((string?)border?.Attribute(w + "color"), borderSpec.GetString()), "Table-format fixture left border differs.");
        }
        return errors;

        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        static bool Equal(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static XDocument Read(ZipArchive zip, string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing live table-fixture part.")).Open(); return XDocument.Load(stream); }
}
