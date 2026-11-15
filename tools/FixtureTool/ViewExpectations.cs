using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Authored view intent is separate from package normalization and reference output.
public static class ViewExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var office = Read("_rels/.rels").Root?.Elements().Where(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).ToArray() ?? [];
        Require(office.Length == 1, "The view workbook relationship is missing or ambiguous."); if (office.Length != 1) { return errors; }
        var workbookPart = Resolve("", office[0]); var workbook = Read(workbookPart); var slash = workbookPart.LastIndexOf('/');
        var links = Read(workbookPart[..(slash + 1)] + "_rels/" + workbookPart[(slash + 1)..] + ".rels").Root?.Elements().ToArray() ?? [];
        var sheets = workbook.Root?.Element(s + "sheets")?.Elements().ToArray() ?? [];
        var windows = workbook.Root?.Element(s + "bookViews")?.Elements(s + "workbookView").ToArray() ?? [];
        var expected = intent.GetProperty("views").EnumerateArray().ToArray();
        XDocument? styles = null;
        if (expected.Any(e => e.TryGetProperty("gridColor", out _)))
        {
            var styleLinks = links.Where(e => ((string?)e.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).ToArray();
            Require(styleLinks.Length == 1, "The view styles relationship is missing or ambiguous.");
            if (styleLinks.Length == 1) { styles = Read(Resolve(workbookPart, styleLinks[0])); }
        }
        Require(windows.Length == expected.Length, "Workbook view count differs.");
        var tables = new Dictionary<string, XDocument>(StringComparer.Ordinal);
        foreach (var sheet in sheets)
        {
            var matches = links.Where(e => (string?)e.Attribute("Id") == (string?)sheet.Attribute(r + "id") && ((string?)e.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true).ToArray();
            Require(matches.Length == 1, "A view worksheet relationship is missing or ambiguous.");
            if (matches.Length == 1) { tables.Add((string?)sheet.Attribute("name") ?? "", Read(Resolve(workbookPart, matches[0]))); }
        }
        foreach (var table in tables.Values)
        {
            var ids = table.Root?.Element(s + "sheetViews")?.Elements(s + "sheetView").Select(e => Integer(e, "workbookViewId", -1)).ToArray() ?? [];
            Require(ids.Order().SequenceEqual(Enumerable.Range(0, expected.Length)), "Worksheet view IDs are missing, duplicated or bound to another workbook view.");
        }
        for (var id = 0; id < Math.Min(windows.Length, expected.Length); id++)
        {
            var authored = expected[id]; var window = windows[id]; var active = Integer(window, "activeTab", 0);
            Require(active >= 0 && active < sheets.Length && (string?)sheets[active].Attribute("name") == authored.GetProperty("activeSheet").GetString(), "Active worksheet differs for a workbook view.");
            Require(Flag(window, "showSheetTabs", true) == authored.GetProperty("tabs").GetBoolean(), "Sheet-tab visibility differs.");
            var expectedSheets = authored.GetProperty("sheets").EnumerateArray().ToArray(); Require(tables.Count == expectedSheets.Length, "Viewed worksheet count differs.");
            foreach (var item in expectedSheets)
            {
                var name = item.GetProperty("sheet").GetString() ?? ""; Require(tables.ContainsKey(name), "A viewed worksheet name is missing."); if (!tables.TryGetValue(name, out var document)) { continue; }
                var matches = document.Descendants(s + "sheetView").Where(e => Integer(e, "workbookViewId", -1) == id).ToArray();
                Require(matches.Length == 1, "A worksheet view binding is missing or duplicated."); if (matches.Length != 1) { continue; }
                var view = matches[0]; var preview = item.GetProperty("preview").GetBoolean();
                if (authored.TryGetProperty("gridColor", out var gridColor))
                {
                    var automatic = Flag(view, "defaultGridColor", true);
                    if (gridColor.ValueKind == JsonValueKind.Null) { Require(automatic, "Automatic grid color differs."); }
                    else
                    {
                        Require(!automatic, "The explicit grid color was replaced by the application default.");
                        var index = Integer(view, "colorId", 64);
                        var palette = styles?.Root?.Element(s + "colors")?.Element(s + "indexedColors")?.Elements(s + "rgbColor").ToArray();
                        var color = index >= 0 && index < 64 && index < (palette?.Length ?? 64)
                            ? palette is null ? "00" + DefaultPalette[index] : (string?)palette[index].Attribute("rgb") : null;
                        Require(color is not null && color.Length == 8 && color.StartsWith("00", StringComparison.Ordinal)
                            && ("#" + color[2..]).Equals(gridColor.GetString(), StringComparison.OrdinalIgnoreCase), "The indexed grid color differs or is outside the qualified palette profile.");
                    }
                }
                Require(((string?)view.Attribute("view") ?? "normal") == (preview ? "pageBreakPreview" : "normal"), "Worksheet view mode differs.");
                Require(((string?)view.Attribute("topLeftCell") ?? "A1") == item.GetProperty("topLeft").GetString(), "Worksheet scroll origin differs.");
                Require(Flag(view, "tabSelected", false) == (name == authored.GetProperty("activeSheet").GetString()), "Selected worksheet differs.");
                foreach (var (attribute, property, fallback) in new[] { ("showGridLines", "grid", true), ("showRowColHeaders", "headers", true), ("showZeros", "zeros", true), ("showOutlineSymbols", "outline", true) })
                { Require(Flag(view, attribute, fallback) == item.GetProperty(property).GetBoolean(), "View display flag differs: " + attribute); }
                var normal = item.GetProperty("normalZoom").GetInt32(); var page = item.GetProperty("pageZoom").GetInt32();
                Require(Integer(view, "zoomScale", 100) == (preview ? page : normal), "Current view zoom differs.");
                Require(Integer(view, "zoomScaleNormal", 0) == normal, "Normal-view zoom differs.");
                Require(Integer(view, "zoomScaleSheetLayoutView", 0) == page, "Page-break-preview zoom differs.");
                var pane = view.Element(s + "pane"); var columns = item.GetProperty("columns").GetInt32(); var rows = item.GetProperty("rows").GetInt32(); var split = columns != 0 || rows != 0;
                Require((pane is not null) == split, "Frozen pane presence differs.");
                if (pane is not null)
                {
                    Require((string?)pane.Attribute("state") == "frozen", "Pane freezing mode differs.");
                    Require(Number(pane, "xSplit", 0) == columns && Number(pane, "ySplit", 0) == rows, "Frozen column/row count differs.");
                    Require(((string?)pane.Attribute("topLeftCell") ?? "A1") == item.GetProperty("origin").GetString(), "Scrollable pane origin differs.");
                    Require(((string?)pane.Attribute("activePane") ?? "topLeft") == item.GetProperty("pane").GetString(), "Active pane differs.");
                }
                var selections = view.Elements(s + "selection").Where(e => ((string?)e.Attribute("pane") ?? "topLeft") == item.GetProperty("pane").GetString()).ToArray();
                Require(selections.Length == 1, "The active pane's selection is missing or ambiguous.");
                if (selections.Length == 1)
                {
                    Require(((string?)selections[0].Attribute("activeCell") ?? "A1") == item.GetProperty("cursor").GetString(), "The active cell differs.");
                    Require(((string?)selections[0].Attribute("sqref") ?? "A1") == item.GetProperty("cursor").GetString(), "The selected cell range differs.");
                }
            }
        }
        return errors;
        void Require(bool value, string message) { if (!value) { errors.Add(message); } }
        int Integer(XElement element, string name, int fallback) => element.Attribute(name) is not { } a ? fallback : int.TryParse(a.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : int.MinValue;
        double Number(XElement element, string name, double fallback) => element.Attribute(name) is not { } a ? fallback : double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;
        bool Flag(XElement element, string name, bool fallback)
        {
            if (element.Attribute(name) is not { } a) { return fallback; }
            Require(a.Value is "true" or "false" or "1" or "0", "A view flag is malformed."); return a.Value is "1" or "true";
        }
        XDocument Read(string part)
        {
            var entry = zip.GetEntry(part); if (entry is null) { errors.Add("Missing view graph part: " + part); return new(); }
            using var stream = entry.Open(); return XDocument.Load(stream);
        }
        string Resolve(string origin, XElement link)
        {
            if ((string?)link.Attribute("TargetMode") is null or "Internal" && Uri.TryCreate(new Uri("https://package.invalid/" + origin), (string?)link.Attribute("Target"), out var target)
                && target.Host == "package.invalid" && target.Query.Length == 0 && target.Fragment.Length == 0) { return Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')); }
            errors.Add("A view graph relationship has an invalid target."); return "";
        }
    }

    // ECMA-376 default indexed RGB values, independently of runtime palette planning.
    private static readonly string[] DefaultPalette =
    [
        "000000", "FFFFFF", "FF0000", "00FF00", "0000FF", "FFFF00", "FF00FF", "00FFFF",
        "000000", "FFFFFF", "FF0000", "00FF00", "0000FF", "FFFF00", "FF00FF", "00FFFF",
        "800000", "008000", "000080", "808000", "800080", "008080", "C0C0C0", "808080",
        "9999FF", "993366", "FFFFCC", "CCFFFF", "660066", "FF8080", "0066CC", "CCCCFF",
        "000080", "FF00FF", "FFFF00", "00FFFF", "800080", "800000", "008080", "0000FF",
        "00CCFF", "CCFFFF", "CCFFCC", "FFFF99", "99CCFF", "FF99CC", "CC99FF", "FFCC99",
        "3366FF", "33CCCC", "99CC00", "FFCC00", "FF9900", "FF6600", "666699", "969696",
        "003366", "339966", "003300", "333300", "993300", "993366", "333399", "333333"
    ];
}
