using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Full-axis manual boundaries are independent of cells, styles and automatic pagination.
public static class PageBreakExpectations
{
    public static IReadOnlyList<string> CheckGuides(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); List<string> errors = [];
        var sheet = NativeWorksheet.ReadSheet(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (sheet is null) { return errors; }
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var value = (string?)sheet.Root?.Element(s + "sheetPr")?.Element(s + "pageSetUpPr")?.Attribute("autoPageBreaks") ?? "true";
        if (value is not ("true" or "1" or "false" or "0")) { errors.Add("The page-break guide flag is malformed."); }
        else if ((value is "true" or "1") != intent.GetProperty("pageBreakGuides").GetBoolean()) { errors.Add("Page-break guide visibility differs."); }
        return errors;
    }

    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var sheet = NativeWorksheet.ReadSheet(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (sheet is null) { return errors; }
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var specification = intent.GetProperty("pageBreaks");
        Axis("rows", "rowBreaks", 1048576, 16383); Axis("columns", "colBreaks", 16384, 1048575);
        return errors;

        void Axis(string label, string element, int limit, int maximum)
        {
            var wanted = specification.GetProperty(label).EnumerateArray().Select(n => n.GetInt32()).ToHashSet();
            if (wanted.Any(n => n < 2 || n > limit)) { throw new InvalidDataException("A page-break expectation must precede an interior grid row or column."); }
            var groups = sheet.Root?.Elements(s + element).ToArray() ?? [];
            if (groups.Length > 1) { errors.Add("The native page-break collection is duplicated."); }
            var positions = new HashSet<int>();
            foreach (var group in groups)
            {
                // Pinned Excel consumes the declared manual prefix. An absent/zero
                // manualBreakCount disables it; the optional total count is redundant.
                var count = Number(group, "manualBreakCount", 0);
                if (count < 0) { errors.Add("The native manual-break count is malformed."); continue; }
                foreach (var item in group.Elements(s + "brk").Take(count))
                {
                    var manual = (string?)item.Attribute("man");
                    if (manual is null or "0" or "false") { continue; }
                    if (manual is not ("1" or "true")) { errors.Add("The native manual-break flag is malformed."); continue; }
                    var id = Number(item, "id", -1); var first = Number(item, "min", 0); var last = Number(item, "max", 0);
                    if (id < 1 || id >= limit || first < 0 || last < first || last > maximum)
                    { errors.Add("A native page-break position or extent is invalid."); continue; }
                    if (first != 0 || last != maximum) { errors.Add(label + ": a manual page break does not cover the full axis."); }
                    positions.Add(id + 1);
                }
            }
            if (!wanted.SetEquals(positions)) { errors.Add(label + ": manual page-break positions differ."); }
        }
        static int Number(XElement item, string name, int missing) => item.Attribute(name) is not { } value ? missing
            : int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;
    }
}
