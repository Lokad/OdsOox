using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class RunFormattingExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return errors; }
        var resolver = new NativeRunProperties(Read(styles));
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var content = Read(main);
        foreach (var item in intent.EnumerateArray())
        {
            var found = content.Descendants(w + "r").Where(run => string.Concat(run.Descendants(w + "t").Select(text => text.Value)) == item.GetProperty("text").GetString()).ToArray();
            if (found.Length != 1) { errors.Add("An intended formatting run is missing or ambiguous."); continue; }
            var run = found[0];
            CheckSize("size", resolver.Size(run)); CheckSize("complexSize", resolver.ComplexSize(run));
            CheckFlag("bold", resolver.Bold(run)); CheckFlag("italic", resolver.Italic(run));
            CheckFlag("complexBold", resolver.ComplexBold(run)); CheckFlag("complexItalic", resolver.ComplexItalic(run));
            void CheckSize(string property, string? value)
            {
                if (item.TryGetProperty(property, out var expected) && (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var actual) || actual != expected.GetInt32()))
                { errors.Add("Run formatting differs: " + property); }
            }
            void CheckFlag(string property, bool actual)
            { if (item.TryGetProperty(property, out var expected) && actual != expected.GetBoolean()) { errors.Add("Run formatting differs: " + property); } }
        }
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}
