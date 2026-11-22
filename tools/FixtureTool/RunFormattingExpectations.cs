using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class RunFormattingExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
        => Check(path, intent, false);

    // Uses physical native paragraphs and stored text, including deleted runs.
    public static IReadOnlyList<string> CheckHistorical(string path, JsonElement intent)
        => Check(path, intent, true);

    private static IReadOnlyList<string> Check(string path, JsonElement intent, bool historical)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return errors; }
        var resolver = new NativeRunProperties(Read(styles));
        var content = Read(main);
        if (historical) { DocumentText.DecodeDeletedText(content); }
        foreach (var item in intent.EnumerateArray())
        {
            var found = NativeTextSelections.ForIntent(content, item);
            if (found.Count != 1) { errors.Add("An intended formatting run is missing or ambiguous."); continue; }
            foreach (var run in found[0]) { CheckProperties(run, item, resolver, errors); }
        }
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }

    // The same independent native-property checks cover text and note markers.
    internal static void CheckProperties(XElement run, JsonElement item, NativeRunProperties resolver, List<string> errors)
    {
        CheckSize("size", resolver.Size(run)); CheckSize("complexSize", resolver.ComplexSize(run));
        CheckFlag("bold", resolver.Bold(run)); CheckFlag("italic", resolver.Italic(run));
        CheckFlag("hidden", resolver.Hidden(run));
        CheckFlag("smallCaps", resolver.SmallCaps(run)); CheckFlag("allCaps", resolver.AllCaps(run));
        if (item.TryGetProperty("strikethrough", out var strike) && resolver.Strikethrough(run) != strike.GetString())
        { errors.Add("Run formatting differs: strikethrough"); }
        if (item.TryGetProperty("emphasis", out var emphasis) && resolver.Emphasis(run) != emphasis.GetString())
        { errors.Add("Run formatting differs: emphasis"); }
        CheckFlag("complexBold", resolver.ComplexBold(run)); CheckFlag("complexItalic", resolver.ComplexItalic(run));
        if (item.TryGetProperty("underline", out var underline) && resolver.Underline(run) != underline.GetString())
        { errors.Add("Run formatting differs: underline"); }
        if (item.TryGetProperty("underlineColor", out var underlineColor))
        {
            var expectedPaint = underlineColor.GetString();
            if (expectedPaint != "font-color" && (expectedPaint is not { Length: 6 } || expectedPaint.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0))
            { throw new InvalidDataException("An intended underline color binding is unknown."); }
            if (!string.Equals(resolver.UnderlineColor(run), expectedPaint, StringComparison.OrdinalIgnoreCase))
            { errors.Add(expectedPaint == "font-color" ? "The underline no longer follows its text color." : "Run formatting differs: underlineColor"); }
        }
        if (item.TryGetProperty("baselinePosition", out var baseline)
            && (!int.TryParse(resolver.BaselinePosition(run), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var offset) || offset != baseline.GetInt32()))
        { errors.Add("Run formatting differs: baselinePosition"); }
        if (item.TryGetProperty("verticalAlignment", out var alignment) && resolver.VerticalAlignment(run) != alignment.GetString())
        { errors.Add("Run formatting differs: verticalAlignment"); }
        if (item.TryGetProperty("characterSpacing", out var spacing)
            && (!int.TryParse(resolver.CharacterSpacing(run), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var units) || units != spacing.GetInt32()))
        { errors.Add("Run formatting differs: characterSpacing"); }
        if (item.TryGetProperty("kerning", out var kerning))
        {
            var threshold = resolver.KerningThreshold(run);
            var enabled = false;
            if (threshold is not null)
            {
                if (!int.TryParse(threshold, NumberStyles.None, CultureInfo.InvariantCulture, out var minimum)
                    || !int.TryParse(resolver.Size(run), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                { errors.Add("A native kerning threshold or font size is invalid."); return; }
                enabled = size >= minimum;
            }
            CheckFlag("kerning", enabled);
        }
        var paint = resolver.Paint(run);
        if (item.TryGetProperty("color", out var color) && !string.Equals(paint.Color, color.GetString(), StringComparison.OrdinalIgnoreCase))
        { errors.Add("Run formatting differs: color"); }
        var opacity = item.TryGetProperty("opacity", out var wantedOpacity) ? wantedOpacity.GetInt32() : 100000;
        if (paint.Opacity != opacity) { errors.Add("Run formatting differs: opacity"); }
        if (item.TryGetProperty("background", out var background) && !string.Equals(resolver.Background(run), background.GetString(), StringComparison.OrdinalIgnoreCase))
        { errors.Add("Run formatting differs: background"); }
        void CheckSize(string property, string? value)
        {
            if (item.TryGetProperty(property, out var expected) && (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var actual) || actual != expected.GetInt32()))
            { errors.Add("Run formatting differs: " + property); }
        }
        void CheckFlag(string property, bool actual)
        { if (item.TryGetProperty(property, out var expected) && actual != expected.GetBoolean()) { errors.Add("Run formatting differs: " + property); } }
    }
}
