using System.IO.Compression;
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
            if (property.Name == "compatibilityMode")
            {
                var matches = Single(root, "compat")?.Elements(w + "compatSetting").Where(e => (string?)e.Attribute(w + "name") == "compatibilityMode"
                    && (string?)e.Attribute(w + "uri") == "http://schemas.microsoft.com/office/word").ToArray() ?? [];
                var value = matches.Length == 0 ? "12" : (string?)matches[0].Attribute(w + "val");
                if (matches.Length > 1 || value != property.Value.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture))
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
                "readOnlyRecommended" => Flag(Single(root, "writeProtection"), "recommended", false),
                "externalLeading" => !Flag(Compatibility("noLeading"), "val", false),
                "underlineTrailingSpace" => Flag(Compatibility("ulTrailSpace"), "val", false),
                "justifyManualBreak" => !Flag(Compatibility("doNotExpandShiftReturn"), "val", false),
                "tableLineHeightsUseGrid" => Flag(Compatibility("adjustLineHeightInTable"), "val", false),
                "balanceHalfFullWidthSpaces" => Flag(Compatibility("balanceSingleByteDoubleByteWidth"), "val", false),
                "addParagraphTableSpacing" => Flag(Compatibility("doNotUseHTMLParagraphAutoSpacing"), "val", false),
                "usePrinterMetrics" => Flag(Compatibility("usePrinterMetrics"), "val", false),
                "gutterAtTop" => Flag(Single(root, "gutterAtTop"), "val", false),
                "punctuationKerning" => !Flag(Single(root, "noPunctuationKerning"), "val", false),
                "doNotHyphenateCaps" => Flag(Single(root, "doNotHyphenateCaps"), "val", false),
                _ => throw new InvalidDataException("Unknown document settings expectation: " + property.Name)
            };
            if (actual != property.Value.GetBoolean()) { errors.Add("Document settings behavior differs: " + property.Name); }
        }
        return errors;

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
