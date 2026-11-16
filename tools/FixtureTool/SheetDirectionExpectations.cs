using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class SheetDirectionExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var binding = NativeWorksheet.Bind(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (binding is null) { return errors; }
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var views = Math.Max(1, binding.Value.Workbook.Root?.Element(s + "bookViews")?.Elements(s + "workbookView").Count() ?? 0);
        var specification = intent.GetProperty("sheetDirection"); var wanted = specification.GetProperty("rightToLeft").GetBoolean();
        if (specification.TryGetProperty("views", out var count) && count.GetInt32() != views) { errors.Add("The worksheet direction is bound to another workbook view set."); }
        var groups = binding.Value.Sheet.Root?.Elements(s + "sheetViews").ToArray() ?? [];
        if (groups.Length > 1) { errors.Add("The native sheet-view collection is duplicated."); }
        var actual = new Dictionary<int, bool>();
        foreach (var view in groups.SelectMany(g => g.Elements(s + "sheetView")))
        {
            if (!int.TryParse((string?)view.Attribute("workbookViewId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id < 0 || id >= views || actual.ContainsKey(id))
            { errors.Add("A worksheet direction view has an invalid, missing or ambiguous workbook binding."); continue; }
            var value = (string?)view.Attribute("rightToLeft") ?? "0";
            if (value is not ("0" or "1" or "false" or "true")) { errors.Add("A worksheet direction flag is malformed."); }
            actual.Add(id, value is "1" or "true");
        }
        for (var id = 0; id < views; id++)
        { if (actual.GetValueOrDefault(id) != wanted) { errors.Add("Worksheet column direction differs in workbook view " + id.ToString(CultureInfo.InvariantCulture) + "."); } }
        return errors;
    }
}
