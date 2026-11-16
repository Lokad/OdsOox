using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record HyphenationResult(bool Automatic, IReadOnlyList<bool> Paragraphs, IReadOnlyList<string> Errors);

// Effective native behavior depends on both the document switch and the paragraph/style mask.
public static class DocumentHyphenation
{
    public static HyphenationResult Read(string path)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        return main is null ? new(false, [], errors) : Read(zip, main, main, errors);
    }

    public static HyphenationResult Read(string path, string story)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        return main is null ? new(false, [], errors) : Read(zip, main, story, errors);
    }

    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var found = Read(path); var errors = found.Errors.ToList();
        if (found.Automatic != intent.GetProperty("automatic").GetBoolean()) { errors.Add("Document automatic hyphenation differs."); }
        if (!found.Paragraphs.SequenceEqual(intent.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetBoolean())))
        { errors.Add("Effective paragraph hyphenation differs."); }
        return errors;
    }

    private static HyphenationResult Read(ZipArchive zip, string main, string story, List<string> errors)
    {
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return new(false, [], errors); }
        var settings = DocumentPackage.RelatedPart(zip, main, "settings", errors, false);
        var w = NativeParagraphProperties.W;
        var automatic = settings is not null && Flag(Load(settings).Root?.Element(w + "autoHyphenation"), false);
        var resolver = new NativeParagraphProperties(Load(styles));
        var paragraphs = Load(story).Descendants(w + "p").Select(p =>
        { var suppressed = Flag(resolver.Find(p, "suppressAutoHyphens"), false); return automatic && !suppressed; }).ToArray();
        return new(automatic, paragraphs, errors);
        XDocument Load(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing hyphenation package part.")).Open(); return XDocument.Load(stream); }
        bool Flag(XElement? flag, bool fallback)
        {
            if (flag is null) { return fallback; }
            var value = (string?)flag.Attribute(w + "val");
            if (value is not (null or "true" or "false" or "on" or "off" or "1" or "0")) { errors.Add("A native hyphenation flag is malformed."); }
            return value is not ("false" or "off" or "0");
        }
    }
}
