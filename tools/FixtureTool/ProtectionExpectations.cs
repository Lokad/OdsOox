using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Uses the worksheet/styles already resolved by the shared content checker. A
// protection flag hides a formula, not the formula's result or other cell content.
public static class ProtectionExpectations
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static IReadOnlyList<string> Sheet(XDocument worksheet, bool enabled) => Sheet(worksheet, enabled, null);

    public static IReadOnlyList<string> Sheet(XDocument worksheet, bool enabled, string? password) => Sheet(worksheet, enabled, password, default);

    public static IReadOnlyList<string> Sheet(XDocument worksheet, bool enabled, string? password, JsonElement permissions)
    {
        var errors = new List<string>();
        var nodes = worksheet.Root?.Elements(S + "sheetProtection").ToArray() ?? [];
        if (nodes.Length > 1) { errors.Add("Worksheet protection is duplicated."); return errors; }
        var protection = nodes.SingleOrDefault();
        if (Flag(protection, "sheet", false) != enabled) { errors.Add("Worksheet protection differs."); }
        var verifier = (string?)protection?.Attribute("password");
        if (password is not null)
        {
            var expected = password.Length == 0 ? 0 : FileSharingExpectations.LegacyVerifier(password);
            if (verifier is not { Length: 4 } || !ushort.TryParse(verifier, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hash)
                || hash != expected) { errors.Add("Worksheet password verifier differs."); }
        }
        else if (verifier is not null) { errors.Add("Password-free worksheet acquired a password verifier."); }
        if (protection?.Attributes().Any(a => a.Name.LocalName is "hashValue" or "algorithmName" or "saltValue" or "spinCount") == true)
        { errors.Add("Worksheet acquired an unrequested password algorithm."); }
        if (enabled || permissions.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "objects", "scenarios", "formatCells", "formatColumns", "formatRows", "insertColumns", "insertRows", "insertHyperlinks", "deleteColumns", "deleteRows", "sort", "autoFilter", "pivotTables", "selectLockedCells", "selectUnlockedCells" })
            {
                var selection = name is "selectLockedCells" or "selectUnlockedCells";
                var allowed = permissions.ValueKind == JsonValueKind.Object && permissions.TryGetProperty(name, out var expected)
                    ? expected.GetBoolean() : selection;
                var fallback = name is not ("objects" or "scenarios") && !selection;
                if (Flag(protection, name, fallback) == allowed) { errors.Add("Worksheet permission differs: " + name + "."); }
            }
        }
        return errors;
    }

    public static IReadOnlyList<string> Cell(XDocument styles, XDocument worksheet, XElement? cell, JsonElement expected, string address)
    {
        var errors = new List<string>();
        var formats = styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ToArray() ?? [];
        var index = Index(cell, "s");
        if (cell?.Attribute("s") is null)
        {
            var letters = address.TakeWhile(c => c is >= 'A' and <= 'Z').ToArray();
            var column = letters.Aggregate(0, (number, c) => checked(number * 26 + c - 'A' + 1));
            var rowNumber = address[letters.Length..];
            var row = worksheet.Descendants(S + "row").SingleOrDefault(e => (string?)e.Attribute("r") == rowNumber);
            var col = worksheet.Root?.Element(S + "cols")?.Elements(S + "col").SingleOrDefault(e => Index(e, "min") <= column && column <= Index(e, "max"));
            index = AppliedRowStyle(row) is not null ? Index(row, "s") : Index(col, "style");
        }
        if (index < 0 || index >= formats.Length) { errors.Add(address + ": cell protection format is missing."); return errors; }
        var format = formats[index];
        // An explicit false applyProtection selects the named base. If a format has
        // no protection child, only an explicit applyProtection reset uses defaults.
        if (UsesParentProtection(format))
        {
            var bases = styles.Root?.Element(S + "cellStyleXfs")?.Elements(S + "xf").ToArray() ?? [];
            var basis = Index(format, "xfId");
            if (basis < 0 || basis >= bases.Length) { errors.Add(address + ": protection base style is missing."); return errors; }
            format = bases[basis];
        }
        var protection = format.Element(S + "protection");
        if (Flag(protection, "locked", true) != expected.GetProperty("locked").GetBoolean()) { errors.Add(address + ": cell edit protection differs."); }
        if (Flag(protection, "hidden", false) != expected.GetProperty("formulaHidden").GetBoolean()) { errors.Add(address + ": formula visibility differs."); }
        return errors;
    }

    internal static bool UsesParentProtection(XElement format) => !Flag(format, "applyProtection", format.Element(S + "protection") is not null);
    internal static XAttribute? AppliedRowStyle(XElement? row) => row is not null && Flag(row, "customFormat", false) ? row.Attribute("s") : null;

    private static bool Flag(XElement? element, string name, bool fallback) => element?.Attribute(name) is not { } value ? fallback
        : value.Value is "true" or "1";
    private static int Index(XElement? element, string name) => element?.Attribute(name) is not { } value ? 0
        : int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : -1;
}
