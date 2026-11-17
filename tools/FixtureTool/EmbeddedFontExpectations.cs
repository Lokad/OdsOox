using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Font bytes, variants and character-set bindings are independent from saved body text.
public static class EmbeddedFontExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement expected)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var table = DocumentPackage.RelatedPart(zip, main, "fontTable", errors, true);
        if (table is null) { return errors; }
        var fonts = Read(table); var types = Read("[Content_Types].xml");
        var families = expected.EnumerateArray().ToArray();
        var actualNames = fonts.Root?.Elements(w + "font").Where(f => f.Elements().Any(IsEmbedding)).Select(f => (string?)f.Attribute(w + "name") ?? "").ToArray() ?? [];
        if (!actualNames.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(families.Select(f => f.GetProperty("family").GetString() ?? "").Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase))
        { errors.Add("The embedded font family set differs."); }
        foreach (var family in expected.EnumerateArray())
        {
            var name = family.GetProperty("family").GetString() ?? "";
            var matches = fonts.Root?.Elements(w + "font").Where(f => string.Equals((string?)f.Attribute(w + "name"), name, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
            if (matches.Length != 1) { errors.Add("An embedded font family is missing or ambiguous: " + name); continue; }
            var font = matches[0]; var charset = font.Elements(w + "charset").ToArray();
            var value = charset.Length == 0 ? "00" : (string?)charset[0].Attribute(w + "val");
            if (charset.Length > 1 || !byte.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
                || code != family.GetProperty("charset").GetInt32()) { errors.Add("The embedded font character-set binding differs: " + name); }
            var slots = family.GetProperty("slots").EnumerateArray().ToArray();
            foreach (var slot in slots)
            {
                var style = slot.GetProperty("style").GetString() ?? "";
                var element = style switch { "regular" => "embedRegular", "bold" => "embedBold", "italic" => "embedItalic", "boldItalic" => "embedBoldItalic", _ => throw new InvalidDataException("Unknown authored font style.") };
                var bindings = font.Elements(w + element).ToArray();
                if (bindings.Length != 1) { errors.Add("An embedded font variant is missing or duplicated: " + name + "/" + style); continue; }
                var binding = bindings[0]; var id = (string?)binding.Attribute(r + "id");
                if (string.IsNullOrEmpty(id)) { errors.Add("An embedded font relationship ID is missing."); continue; }
                var part = DocumentPackage.RelatedPart(zip, table, "font", id, errors, true);
                if (part is null) { continue; }
                var media = Media(part); var keyText = (string?)binding.Attribute(w + "fontKey");
                var key = Guid.Empty;
                if (keyText is not null && !Guid.TryParse(keyText, out key)) { errors.Add("An embedded font key is invalid."); continue; }
                if (media is not ("application/x-font-ttf" or "application/vnd.openxmlformats-officedocument.obfuscatedFont"))
                { errors.Add("An embedded font part has an unsupported content type."); continue; }
                if (media == "application/x-font-ttf" && key != Guid.Empty)
                { errors.Add("An unobfuscated font requires the zero font key."); continue; }
                var subset = (string?)binding.Attribute(w + "subsetted");
                if (subset is not (null or "0" or "false" or "off")) { errors.Add("An original complete font was replaced by a glyph subset."); }
                var entry = zip.GetEntry(part) ?? throw new InvalidDataException("A live font part is missing.");
                if (entry.Length < 32) { errors.Add("An embedded font part is truncated."); continue; }
                using var stream = entry.Open(); var prefix = new byte[32]; stream.ReadExactly(prefix);
                if (media == "application/vnd.openxmlformats-officedocument.obfuscatedFont")
                {
                    var mask = Convert.FromHexString(key.ToString("N"));
                    for (var i = 0; i < prefix.Length; i++) { prefix[i] ^= mask[15 - i % 16]; }
                }
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); hash.AppendData(prefix);
                var buffer = new byte[65536]; int count;
                while ((count = stream.Read(buffer)) != 0) { hash.AppendData(buffer.AsSpan(0, count)); }
                var actual = Convert.ToHexString(hash.GetHashAndReset());
                if (!actual.Equals(slot.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
                { errors.Add("Embedded font bytes differ from the authored source: " + name + "/" + style); }
            }
            if (font.Elements().Count(IsEmbedding) != slots.Length)
            { errors.Add("The embedded font variant set differs: " + name); }
        }
        return errors;

        bool IsEmbedding(XElement element) => element.Name.Namespace == w && element.Name.LocalName is "embedRegular" or "embedBold" or "embedItalic" or "embedBoldItalic";

        XDocument Read(string part)
        { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("An embedded-font inspection part is missing.")).Open(); return XDocument.Load(stream); }
        string? Media(string part)
        {
            var overrides = types.Root?.Elements(ct + "Override").Where(e => (string?)e.Attribute("PartName") == "/" + part).ToArray() ?? [];
            if (overrides.Length > 1) { errors.Add("A font content-type override is duplicated."); return null; }
            if (overrides.Length == 1) { return (string?)overrides[0].Attribute("ContentType"); }
            var extension = Path.GetExtension(part).TrimStart('.');
            var defaults = types.Root?.Elements(ct + "Default").Where(e => string.Equals((string?)e.Attribute("Extension"), extension, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
            if (defaults.Length != 1) { errors.Add("A font content-type default is missing or duplicated."); return null; }
            return (string?)defaults[0].Attribute("ContentType");
        }
    }
}
