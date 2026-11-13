using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Resolve the package relationship graph before checking authored source properties.
// These checks never treat a property's value or a field cache as display metadata.
public static class PropertyExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var errors = new List<string>(); using var zip = ZipFile.OpenRead(path);
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace core = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
        XNamespace dc = "http://purl.org/dc/elements/1.1/"; XNamespace terms = "http://purl.org/dc/terms/";
        XNamespace app = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
        XNamespace custom = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
        XNamespace variant = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
        var relationships = Read("_rels/.rels")?.Root?.Elements(rel + "Relationship").ToArray() ?? [];
        var parts = new Dictionary<string, XDocument>();
        foreach (var (kind, relationship) in new[] { ("core", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"), ("app", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties"), ("custom", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/custom-properties") })
        {
            var matches = relationships.Where(r => (string?)r.Attribute("Type") == relationship).ToArray();
            Require(matches.Length <= 1, "Property relationship is duplicated.");
            if (matches.Length != 1) { continue; }
            var item = matches[0];
            if ((string?)item.Attribute("TargetMode") == "External") { errors.Add("A property relationship is external."); continue; }
            var uri = new Uri(new Uri("https://package.invalid/"), (string?)item.Attribute("Target") ?? "");
            if (uri.Host != "package.invalid") { errors.Add("A property target is outside the package."); continue; }
            var xml = Read(Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')));
            if (xml is not null) { parts.Add(kind, xml); }
        }
        var metadata = intent.GetProperty("properties");
        foreach (var expected in metadata.EnumerateObject())
        {
            if (expected.Name == "custom")
            {
                var actual = parts.TryGetValue("custom", out var xml) ? xml.Descendants(custom + "property").ToArray() : [];
                Require(actual.Length == expected.Value.GetArrayLength(), "Custom property count differs.");
                Require(actual.Select(p => (string?)p.Attribute("pid")).Distinct().Count() == actual.Length, "Custom property IDs are duplicated.");
                foreach (var property in expected.Value.EnumerateArray())
                {
                    var name = property.GetProperty("name").GetString(); var matches = actual.Where(p => (string?)p.Attribute("name") == name).ToArray();
                    Require(matches.Length == 1, "Custom property name is missing or duplicated.");
                    if (matches.Length != 1) { continue; }
                    var value = matches[0].Elements().ToArray(); var type = property.GetProperty("type").GetString();
                    Require(value.Length == 1 && value[0].Name.Namespace == variant && ValueType(value[0].Name.LocalName) == type, "Custom property type differs.");
                    if (value.Length == 1) { Require(Equal(type, value[0].Value, property.GetProperty("value").GetString() ?? ""), "Custom property value differs."); }
                }
                continue;
            }
            var (part, ns, local, typeName) = expected.Name switch
            {
                "title" or "subject" or "description" or "language" => ("core", dc, expected.Name, "string"),
                "initialCreator" => ("core", dc, "creator", "string"), "lastModifier" => ("core", core, "lastModifiedBy", "string"),
                "created" or "modified" => ("core", terms, expected.Name, "date"), "lastPrinted" => ("core", core, "lastPrinted", "date"),
                "keywords" => ("core", core, "keywords", "string"), "revision" => ("core", core, "revision", "integer"),
                "application" => ("app", app, "Application", "string"), "totalMinutes" => ("app", app, "TotalTime", "integer"),
                "pages" => ("app", app, "Pages", "integer"), "words" => ("app", app, "Words", "integer"), "paragraphs" => ("app", app, "Paragraphs", "integer"),
                "characters" => ("app", app, "CharactersWithSpaces", "integer"), "nonWhitespaceCharacters" => ("app", app, "Characters", "integer"),
                _ => throw new InvalidDataException("Unknown authored property expectation.")
            };
            var matchesForProperty = parts.TryGetValue(part, out var document) ? document.Root?.Elements(ns + local).ToArray() ?? [] : [];
            Require(matchesForProperty.Length == 1, "Document property is missing or duplicated: " + expected.Name + ".");
            if (matchesForProperty.Length == 1) { Require(Equal(typeName, matchesForProperty[0].Value, expected.Value.GetString() ?? ""), "Document property value differs: " + expected.Name + "."); }
        }
        return errors;

        XDocument? Read(string name)
        {
            var entry = zip.GetEntry(name); if (entry is null) { errors.Add("A property graph part is missing: " + name + "."); return null; }
            using var stream = entry.Open(); return XDocument.Load(stream);
        }
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        static string ValueType(string type) => type switch { "lpwstr" or "lpstr" or "bstr" => "string", "r8" => "float", "bool" => "boolean", "filetime" or "date" => "date", "i1" or "i2" or "i4" or "i8" or "int" or "ui1" or "ui2" or "ui4" or "ui8" or "uint" => "integer", _ => type };
        static bool Equal(string? type, string actual, string expected)
        {
            if (type == "boolean") { return actual.Trim() is "1" or "true" or "0" or "false" && (actual.Trim() is "1" or "true") == (expected.Trim() is "1" or "true"); }
            if (type == "integer")
            { return BigInteger.TryParse(actual, NumberStyles.Integer, CultureInfo.InvariantCulture, out var left) && BigInteger.TryParse(expected, NumberStyles.Integer, CultureInfo.InvariantCulture, out var right) && left == right; }
            if (type == "float")
            { return Number(actual, out var left) && Number(expected, out var right) && left.Equals(right); }
            if (type == "date")
            {
                if (actual.Trim() == expected.Trim()) { return true; }
                if (Precision(actual) > 7 || Precision(expected) > 7) { return false; }
                if (!Zoned(actual) || !Zoned(expected)) { return actual.Trim() == expected.Trim(); }
                return DateTimeOffset.TryParse(actual, CultureInfo.InvariantCulture, DateTimeStyles.None, out var left) && DateTimeOffset.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.None, out var right) && left.Equals(right);
            }
            return actual == expected;
            static bool Zoned(string value) { var text = value.AsSpan().Trim(); return text.EndsWith("Z", StringComparison.Ordinal) || text.Length >= 6 && text[^3] == ':' && text[^6] is '+' or '-'; }
            static int Precision(string value)
            { var start = value.IndexOf('.'); if (start < 0) { return 0; } var end = start + 1; while (end < value.Length && char.IsAsciiDigit(value[end])) { end++; } return end - start - 1; }
            static bool Number(string value, out double number)
            {
                if (value.Trim() is "INF" or "-INF") { number = value.Trim() == "INF" ? double.PositiveInfinity : double.NegativeInfinity; return true; }
                return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
            }
        }
    }
}
