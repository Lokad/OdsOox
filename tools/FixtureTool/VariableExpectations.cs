using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Authored identities are independent of generated field names. Check the native
// state graph as well as caches: plausible displayed text alone cannot pass.
public static class VariableExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var dump = DocumentFields.Read(path); var errors = dump.Errors.ToList();
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var parts = zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .ToDictionary(e => e.FullName, e => { using var stream = e.Open(); return XDocument.Load(stream); });
        var expectedVariables = intent.GetProperty("variables");
        var relationships = zip.GetEntry("word/_rels/document.xml.rels"); XDocument rels;
        if (relationships is null) { rels = new(); } else { using var stream = relationships.Open(); rels = XDocument.Load(stream); }
        var settingsLinks = rels.Root?.Elements().Where(r => (string?)r.Attribute("Type") == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings").ToArray() ?? [];
        Require(settingsLinks.Length <= 1 && (!expectedVariables.EnumerateObject().Any() || settingsLinks.Length == 1), "The static settings relationship is missing or ambiguous.");
        XDocument? settings = null;
        if (settingsLinks.Length == 1)
        {
            var link = settingsLinks[0]; var mode = (string?)link.Attribute("TargetMode");
            if (mode is null or "Internal" && Uri.TryCreate(new Uri("https://package.invalid/word/document.xml"), (string?)link.Attribute("Target"), out var resolved)
                && resolved.Host == "package.invalid" && resolved.Query.Length == 0 && resolved.Fragment.Length == 0)
            {
                var name = Uri.UnescapeDataString(resolved.AbsolutePath.TrimStart('/')); settings = parts.GetValueOrDefault(name);
                var entry = zip.GetEntry("[Content_Types].xml"); XDocument types;
                if (entry is null) { types = new(); } else { using var stream = entry.Open(); types = XDocument.Load(stream); }
                Require(types.Root?.Elements().Count(t => (string?)t.Attribute("PartName") == "/" + name && (string?)t.Attribute("ContentType") == "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml") == 1, "Static settings content type differs.");
            }
            Require(settings?.Root?.Name == w + "settings", "The settings relationship does not resolve to native settings.");
        }
        var variables = settings?.Descendants(w + "docVar").ToArray() ?? [];
        Require(variables.Length == expectedVariables.EnumerateObject().Count(), "Static variable count differs.");
        Require(variables.Select(v => (string?)v.Attribute(w + "name") ?? "").Distinct(StringComparer.OrdinalIgnoreCase).Count() == variables.Length, "Static native variable names collide.");
        var bindings = new Dictionary<(string Kind, string Identity), string>();
        var assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sequenceTargets = new Dictionary<string, FieldValue>();
        var navigation = DocumentNavigation.Read(path); errors.AddRange(navigation.Errors);
        var matched = new List<(JsonElement Expected, FieldValue Actual)>();
        var expected = intent.GetProperty("variableFields").EnumerateArray().ToArray();
        Require(dump.Values.Count == expected.Length, "Stateful field count differs.");
        var consumed = new HashSet<FieldValue>();
        foreach (var item in expected)
        {
            var story = item.GetProperty("story").GetString(); var index = item.GetProperty("index").GetInt32();
            var fields = dump.Values.Where(f => Story(f.Part) == story).ToArray();
            if (index < 0 || index >= fields.Length) { errors.Add("A stateful field is missing from its story."); continue; }
            var field = fields[index]; Require(consumed.Add(field), "A stateful field is matched twice."); matched.Add((item, field));
            Require(field.Paragraph == item.GetProperty("paragraph").GetInt32() && field.Offset == item.GetProperty("offset").GetInt32(), "Stateful field attachment differs.");
            Require(!field.Locked, "A live stateful field is locked.");
            var hidden = item.TryGetProperty("hidden", out var hiddenValue) && hiddenValue.GetBoolean();
            // A visible setter's source display belongs to the accompanying REF.
            // SET itself has no normative display; its auxiliary cache is still dumped.
            Require(item.GetProperty("operation").GetString() == "SET" && !hidden || field.Result == item.GetProperty("result").GetString(), "Stateful field cache differs.");
            Require(field.ResultFormats.All(f => f.Hidden == hidden), "Stateful cached visibility differs.");
            if (item.TryGetProperty("sequence", out var sequence)) { Require(sequenceTargets.TryAdd(sequence.GetString() ?? "", field), "A sequence identity is repeated."); }
        }
        foreach (var (item, field) in matched)
        {
            var tokens = FieldInstructions.Tokens(field.Instruction, errors); var operation = item.GetProperty("operation").GetString() ?? "";
            Require(tokens.Length >= 2 && tokens[0].Equals(operation, StringComparison.OrdinalIgnoreCase), "Stateful field operation differs."); if (tokens.Length < 2) { continue; }
            var name = tokens[1];
            if (operation == "SET")
            {
                Require(tokens.Length == 3 && tokens[2] == item.GetProperty("value").GetString(), "Assignment value or arguments differ.");
                var identity = item.GetProperty("assignment").GetString() ?? "";
                Require(assignments.TryAdd(name, identity), "Assignments reuse a native target."); Bind("assignment", identity, name);
            }
            else if (operation == "DOCVARIABLE")
            {
                var identity = item.GetProperty("variable").GetString() ?? ""; Bind("user", identity, name);
                var values = variables.Where(v => (string?)v.Attribute(w + "name") == name).ToArray();
                Require(values.Length == 1 && expectedVariables.TryGetProperty(identity, out var expectedValue) && (string?)values[0].Attribute(w + "val") == expectedValue.GetString(), "Static variable binding/value differs.");
                Require(Tail(tokens, 2, ["\\*", "MERGEFORMAT"]), "Static variable switches differ.");
            }
            else if (operation == "SEQ")
            {
                Bind("sequence", item.GetProperty("counter").GetString() ?? "", name);
                var action = item.GetProperty("action").GetString(); var tail = new List<string>();
                if (action == "repeat") { tail.Add("\\c"); }
                else if (action == "reset") { tail.Add("\\r"); tail.Add(item.GetProperty("reset").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                else { Require(action == "increment", "Unknown authored counter action."); }
                tail.Add("\\*"); tail.Add(item.GetProperty("format").GetString() ?? ""); tail.Add("\\*"); tail.Add("MERGEFORMAT");
                Require(tokens.Count(t => t == "\\n") <= 1, "Sequence increment switch is repeated.");
                Require(Tail(action == "increment" ? tokens.Where(t => t != "\\n").ToArray() : tokens, 2, tail), "Sequence action, reset or number format differs.");
            }
            else if (item.TryGetProperty("assignment", out var assignment))
            {
                Require(assignments.TryGetValue(name, out var identity) && identity == assignment.GetString(), "A getter reads the wrong preceding assignment.");
                Require(Tail(tokens, 2, ["\\*", "MERGEFORMAT"]), "Assignment reference switches differ.");
            }
            else if (item.TryGetProperty("target", out var target))
            {
                var direction = item.TryGetProperty("direction", out var dir) && dir.GetBoolean();
                Require(Tail(tokens.Where(t => t != "\\h").ToArray(), 2, direction ? ["\\p", "\\*", "MERGEFORMAT"] : ["\\*", "MERGEFORMAT"]), "Sequence reference projection differs.");
                var starts = parts.Values.SelectMany(p => p.Descendants(w + "bookmarkStart")).Where(b => (string?)b.Attribute(w + "name") == name).ToArray();
                Require(starts.Length == 1 && sequenceTargets.ContainsKey(target.GetString() ?? ""), "A sequence reference target is missing or ambiguous.");
                if (starts.Length != 1 || !sequenceTargets.TryGetValue(target.GetString() ?? "", out var destination)) { continue; }
                var start = starts[0]; var id = (string?)start.Attribute(w + "id");
                var nodes = start.Document?.Descendants().SkipWhile(e => e != start).Skip(1).TakeWhile(e => e.Name != w + "bookmarkEnd" || (string?)e.Attribute(w + "id") != id).ToArray() ?? [];
                var codes = nodes.Where(n => n.Name == w + "instrText").Select(n => n.Value.Trim()).ToArray();
                var ranges = navigation.Bookmarks.Where(b => b.Name == name).ToArray();
                Require(ranges.Length == 1 && ranges[0].Start == new DocumentPosition(destination.Paragraph, destination.Offset)
                    && ranges[0].End == new DocumentPosition(destination.Paragraph, destination.Offset + destination.Result.Length), "A sequence bookmark position differs.");
                Require(parts[destination.Part] == start.Document && codes.SequenceEqual([destination.Instruction])
                    && string.Concat(nodes.Where(n => n.Name == w + "t").Select(n => n.Value)) == destination.Result, "A sequence reference encloses the wrong sequence or range.");
            }
        }
        return errors;
        void Require(bool condition, string error) { if (!condition) { errors.Add(error); } }
        void Bind(string kind, string identity, string name)
        {
            if (bindings.TryGetValue((kind, identity), out var existing)) { Require(existing.Equals(name, StringComparison.OrdinalIgnoreCase), "One source identity has inconsistent native bindings."); }
            else { Require(!bindings.Any(b => b.Key.Kind == kind && b.Value.Equals(name, StringComparison.OrdinalIgnoreCase)), "Distinct source identities share a native binding."); bindings[(kind, identity)] = name; }
        }
        static bool Tail(string[] tokens, int index, IEnumerable<string> expected) => Canonical(tokens.Skip(index)).SequenceEqual(Canonical(expected), StringComparer.Ordinal);
        static IEnumerable<string> Canonical(IEnumerable<string> arguments)
        {
            var tokens = arguments.ToArray(); var switches = new List<string>();
            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                if (token is "\\*" or "\\r" && i + 1 < tokens.Length)
                {
                    var value = tokens[++i];
                    if (token == "\\*" && value.Equals("MERGEFORMAT", StringComparison.OrdinalIgnoreCase)) { continue; }
                    switches.Add(token + " " + (value.Equals("Arabic", StringComparison.OrdinalIgnoreCase) ? "Arabic" : value));
                }
                else { switches.Add(token); }
            }
            return switches.OrderBy(s => s, StringComparer.Ordinal);
        }
        static string Story(string part) => part == "word/document.xml" ? "body" : part == "word/footnotes.xml" ? "footnotes" : part == "word/endnotes.xml" ? "endnotes" : part.StartsWith("word/header", StringComparison.Ordinal) ? "header" : "footer";
    }
}
