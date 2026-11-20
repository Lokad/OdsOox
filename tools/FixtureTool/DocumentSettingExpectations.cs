using System.IO.Compression;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class DocumentSettingExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var part = DocumentPackage.RelatedPart(zip, main, "settings", errors, false);
        XElement? root = new(w + "settings");
        if (part is not null)
        { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); root = XDocument.Load(stream).Root; }
        if (root?.Name != w + "settings") { errors.Add("The live document settings root is invalid."); return errors; }
        foreach (var property in intent.EnumerateObject())
        {
            if (property.Name == "revisionSessions")
            {
                var table = Single(root, "rsids");
                var rootNode = table is null ? null : Single(table, "rsidRoot");
                var ancestry = property.Value.GetProperty("root");
                if (ancestry.ValueKind == JsonValueKind.Null ? rootNode is not null : RevisionId(rootNode) != ancestry.GetUInt32())
                { errors.Add("The original revision session differs."); }
                var sessions = table?.Elements(w + "rsid").Select(RevisionId).ToArray() ?? [];
                var wanted = property.Value.GetProperty("sessions").EnumerateArray().Select(id => (uint?)id.GetUInt32());
                if (!sessions.Order().SequenceEqual(wanted.Order()))
                { errors.Add("The revision session table differs."); }
                continue;
            }
            if (property.Name == "protectedParagraphs")
            {
                using var stream = (zip.GetEntry(main) ?? throw new InvalidDataException()).Open(); var document = XDocument.Load(stream);
                var protection = Single(root, "documentProtection"); var enforced = Flag(protection, "enforcement", false); var mode = (string?)protection?.Attribute(w + "edit") ?? "none";
                var policies = new bool[document.Descendants(w + "p").Count()]; var paragraph = -1; var filled = 0;
                foreach (var node in document.Descendants())
                {
                    if (node.Name == w + "p") { paragraph++; }
                    if (node.Name != w + "sectPr") { continue; }
                    var locked = enforced && (mode is "readOnly" or "comments" || mode == "forms" && Flag(Single(node, "formProt"), "val", true));
                    while (filled <= paragraph) { policies[filled++] = locked; }
                }
                while (filled < policies.Length) { policies[filled++] = enforced && mode is "forms" or "readOnly" or "comments"; }
                if (!policies.SequenceEqual(property.Value.EnumerateArray().Select(v => v.GetBoolean()))) { errors.Add("The effective paragraph editing policies differ."); }
                continue;
            }
            if (property.Name == "sectionProtectionEnds")
            {
                var ends = DocumentSections.Read(zip, main, null).Select(s => s.EndParagraph);
                if (!ends.SequenceEqual(property.Value.EnumerateArray().Select(v => v.GetInt32()))) { errors.Add("The native protection section boundaries differ."); }
                continue;
            }
            if (property.Name == "sectionProtection")
            {
                using var stream = (zip.GetEntry(main) ?? throw new InvalidDataException()).Open();
                var document = XDocument.Load(stream); var sections = document.Descendants(w + "sectPr").ToArray();
                var values = sections.Length == 0 ? [true] : sections.Select(s => Flag(Single(s, "formProt"), "val", true)).ToArray();
                if (!values.SequenceEqual(property.Value.EnumerateArray().Select(v => v.GetBoolean()))) { errors.Add("The native section protection policies differ."); }
                continue;
            }
            if (property.Name == "editingRestriction")
            {
                var node = Single(root, "documentProtection");
                var mode = Flag(node, "enforcement", false) ? (string?)node?.Attribute(w + "edit") ?? "none" : "none";
                if (mode != property.Value.GetString()) { errors.Add("The enforced document editing restriction differs."); }
                continue;
            }
            if (property.Name == "readOnlyRecommended")
            {
                var protection = Single(root, "writeProtection");
                var expected = property.Value.GetBoolean();
                if (expected ? !Flag(protection, "recommended", false) : protection is not null)
                { errors.Add("Document settings behavior differs: " + property.Name); }
                continue;
            }
            if (property.Name == "compatibilityMode")
            {
                var value = (string?)CompatibilitySetting("compatibilityMode")?.Attribute(w + "val") ?? "12";
                if (value != property.Value.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture))
                { errors.Add("The native compatibility mode differs."); }
                continue;
            }
            if (property.Name == "consecutiveHyphenLimit")
            {
                var value = (string?)Single(root, "consecutiveHyphenLimit")?.Attribute(w + "val") ?? "0";
                if (!int.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var count)
                    || count < 0 || count != property.Value.GetInt32()) { errors.Add("The consecutive hyphenation limit differs."); }
                continue;
            }
            if (property.Name == "hyphenationZone")
            {
                var node = Single(root, "hyphenationZone");
                if (!Zone(node is null ? "360" : (string?)node.Attribute(w + "val"), property.Value.GetInt32()))
                { errors.Add("The hyphenation zone differs."); }
                continue;
            }
            if (property.Name == "showRevisionChanges")
            {
                var node = Single(root, "revisionView"); var expected = property.Value.GetBoolean();
                foreach (var attribute in new[] { "insDel", "formatting" })
                { if (Flag(node, attribute, true) != expected) { errors.Add("Revision display differs: " + attribute); } }
                continue;
            }
            if (property.Name == "characterCompression")
            {
                var node = Single(root, "characterSpacingControl");
                var value = node is null ? "doNotCompress" : (string?)node.Attribute(w + "val");
                if (value is not ("doNotCompress" or "compressPunctuation" or "compressPunctuationAndJapaneseKana"))
                { errors.Add("The native character compression value is invalid."); }
                if (value != property.Value.GetString()) { errors.Add("Document character compression differs."); }
                continue;
            }
            if (property.Name == "defaultTabStop")
            {
                var value = (string?)Single(root, "defaultTabStop")?.Attribute(w + "val") ?? "720";
                if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var interval)
                    || interval != property.Value.GetInt32()) { errors.Add("The default tab interval differs."); }
                continue;
            }
            if (property.Name == "view")
            {
                var node = Single(root, "view");
                if (((string?)node?.Attribute(w + "val") ?? "none") != property.Value.GetString()) { errors.Add("Document view mode differs."); }
                continue;
            }
            var actual = property.Name switch
            {
                "externalLeading" => !Flag(Compatibility("noLeading"), "val", false),
                "underlineTrailingSpace" => Flag(Compatibility("ulTrailSpace"), "val", false),
                "wrapTrailingSpaces" => Flag(Compatibility("wrapTrailSpaces"), "val", false),
                "justifyManualBreak" => !Flag(Compatibility("doNotExpandShiftReturn"), "val", false),
                "tableLineHeightsUseGrid" => Flag(Compatibility("adjustLineHeightInTable"), "val", false),
                "balanceHalfFullWidthSpaces" => Flag(Compatibility("balanceSingleByteDoubleByteWidth"), "val", false),
                "addParagraphTableSpacing" => Flag(Compatibility("doNotUseHTMLParagraphAutoSpacing"), "val", false),
                "usePrinterMetrics" => Flag(Compatibility("usePrinterMetrics"), "val", false),
                "gutterAtTop" => Flag(Single(root, "gutterAtTop"), "val", false),
                "mirrorMargins" => Flag(Single(root, "mirrorMargins"), "val", false),
                "embedFonts" => Flag(Single(root, "embedTrueTypeFonts"), "val", false),
                "embedSystemFonts" => Flag(Single(root, "embedSystemFonts"), "val", false),
                "subsetEmbeddedFontGlyphs" => Flag(Single(root, "saveSubsetFonts"), "val", false),
                "punctuationKerning" => !Flag(Single(root, "noPunctuationKerning"), "val", false),
                "doNotHyphenateCaps" => Flag(Single(root, "doNotHyphenateCaps"), "val", false),
                "allowBoundaryHyphenation" => Flag(CompatibilitySetting("allowHyphenationAtTrackBottom"), "val", false),
                "moveBoundaryHyphenationLine" => Flag(CompatibilitySetting("useWord2013TrackBottomHyphenation"), "val", true),
                _ => throw new InvalidDataException("Unknown document settings expectation: " + property.Name)
            };
            if (actual != property.Value.GetBoolean()) { errors.Add("Document settings behavior differs: " + property.Name); }
        }
        return errors;

        uint? RevisionId(XElement? node)
        {
            var value = (string?)node?.Attribute(w + "val");
            return value?.Length == 8 && uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
                ? id : null;
        }

        static bool Zone(string? text, int expected)
        {
            if (text is null) { return false; }
            var unit = text.Length >= 2 ? text[^2..] : "";
            var physical = unit is "pt" or "in" or "mm" or "cm" or "pc" or "pi";
            var digits = physical ? text.AsSpan(0, text.Length - 2) : text.AsSpan();
            if (!digits.IsEmpty && digits[0] == '+') { digits = digits[1..]; }
            var point = digits.IndexOf('.');
            var whole = point < 0 ? digits : digits[..point];
            var fraction = point < 0 ? ReadOnlySpan<char>.Empty : digits[(point + 1)..];
            if (whole.IsEmpty || whole.IndexOfAnyExceptInRange('0', '9') >= 0 || point >= 0
                && (!physical || fraction.IsEmpty || fraction.IndexOfAnyExceptInRange('0', '9') >= 0)) { return false; }
            var number = BigInteger.Parse(string.Concat(whole, fraction), System.Globalization.CultureInfo.InvariantCulture);
            var numerator = unit switch { "pt" => 20, "in" => 1440, "mm" => 7200, "cm" => 72000, "pc" or "pi" => 240, _ => 1 };
            var denominator = unit is "mm" or "cm" ? 127 : 1;
            return number * numerator == (BigInteger)expected * denominator * BigInteger.Pow(10, fraction.Length);
        }

        XElement? Single(XElement parent, string name)
        {
            var found = parent.Elements(w + name).ToArray();
            if (found.Length > 1) { errors.Add("A document settings element is duplicated: " + name); }
            return found.FirstOrDefault();
        }
        XElement? Compatibility(string name)
        {
            var compat = Single(root, "compat");
            return compat is null ? null : Single(compat, name);
        }
        XElement? CompatibilitySetting(string name)
        {
            var found = Single(root, "compat")?.Elements(w + "compatSetting").Where(e => (string?)e.Attribute(w + "name") == name
                && (string?)e.Attribute(w + "uri") == "http://schemas.microsoft.com/office/word").ToArray() ?? [];
            if (found.Length > 1) { errors.Add("A native compatibility setting is duplicated: " + name); }
            if (found.Length != 0 && found[0].Attribute(w + "val") is null) { errors.Add("A native compatibility setting requires a value: " + name); }
            return found.FirstOrDefault();
        }
        bool Flag(XElement? node, string attribute, bool absent)
        {
            if (node is null) { return absent; }
            var value = (string?)node.Attribute(w + attribute);
            if (value is not (null or "1" or "true" or "on" or "0" or "false" or "off")) { errors.Add("A document settings flag is invalid."); }
            // OnOffType val is enabled when omitted; other attributes use their schema default.
            return value is "1" or "true" or "on" || value is null && (attribute == "val" || absent);
        }
    }
}
