using System.Xml;

namespace Lokad.OdsOox;

internal sealed record WordField(string Instruction, bool Locked);

internal sealed class OdtFieldReader(DocumentLinks links, ConversionContext context)
{
    public static bool IsField(XmlPart xml) => xml.Reader.NamespaceURI == OdfPackage.Text
        && xml.Reader.LocalName is "page-number" or "page-count" or "bookmark-ref" or "note-ref";

    public async Task WriteAsync(XmlPart xml, WordParagraph paragraph)
    {
        var field = Read(xml);
        await paragraph.BeginFieldAsync(field).ConfigureAwait(false);
        if (!xml.Reader.IsEmptyElement)
        {
            var depth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("This field's cached display permits character data only."); }
                if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    { await paragraph.FieldCharactersAsync(new string(xml.TextChunk(count))).ConfigureAwait(false); }
                }
            }
        }
        await paragraph.EndFieldAsync(field).ConfigureAwait(false);
    }

    private WordField? Read(XmlPart xml)
    {
        var reader = xml.Reader;
        if (reader.LocalName is "bookmark-ref" or "note-ref")
        {
            var note = reader.LocalName == "note-ref";
            var name = reader.GetAttribute("ref-name", OdfPackage.Text);
            var format = reader.GetAttribute("reference-format", OdfPackage.Text) ?? "page";
            var noteClass = note ? reader.GetAttribute("note-class", OdfPackage.Text) : null;
            if (note && noteClass is not ("footnote" or "endnote")) { context.Invalid("A note reference requires its footnote/endnote class."); }
            if (note) { xml.CheckAttributes((OdfPackage.Text, "ref-name"), (OdfPackage.Text, "reference-format"), (OdfPackage.Text, "note-class")); }
            else { xml.CheckAttributes((OdfPackage.Text, "ref-name"), (OdfPackage.Text, "reference-format")); }
            if (format is not ("page" or "text" or "direction"))
            {
                if (format is not ("chapter" or "number" or "number-no-superior" or "number-all-superior") || note && format != "chapter")
                { context.Invalid("The reference-field format is invalid."); }
                context.Unsupported("This cross-reference format has no qualified mapping; its cached display is retained."); return null;
            }
            var target = links.FieldTarget(name, noteClass);
            if (target is null) { return null; }
            var instruction = format == "page" ? "PAGEREF " + target : (note && format == "text" ? "NOTEREF " : "REF ") + target + (format == "direction" ? " \\p" : "");
            return new(instruction + " \\* MERGEFORMAT", false);
        }
        var page = reader.LocalName == "page-number";
        var locked = false;
        if (page && reader.GetAttribute("fixed", OdfPackage.Text) is { } fixedValue) { locked = Boolean(fixedValue); }
        var number = reader.GetAttribute("num-format", OdtStyleReader.Style);
        var formatSwitch = number switch { null => "", "1" => " \\* Arabic", "i" => " \\* roman", "I" => " \\* ROMAN", "a" => " \\* alphabetic", "A" => " \\* ALPHABETIC", _ => null };
        var mapped = formatSwitch is not null;
        if (reader.GetAttribute("num-letter-sync", OdtStyleReader.Style) is { } sync && Boolean(sync) && number is "a" or "A")
        { context.Unsupported("Synchronized letter field numbering has no qualified mapping; its cached display is retained."); mapped = false; }
        if (formatSwitch is null) { context.Unsupported("This field number format has no qualified mapping; its cached display is retained."); }
        if (page)
        {
            var select = reader.GetAttribute("select-page", OdfPackage.Text)?.Trim();
            if (select is not (null or "current" or "previous" or "next")) { context.Invalid("The page field's page selection is invalid."); }
            var adjustment = reader.GetAttribute("page-adjust", OdfPackage.Text);
            var adjusted = false;
            if (adjustment is not null)
            {
                var digits = adjustment.AsSpan().Trim();
                if (!digits.IsEmpty && digits[0] is '+' or '-') { digits = digits[1..]; }
                if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0) { context.Invalid("A page adjustment must be an integer."); }
                if (digits.IndexOfAnyExcept('0') >= 0) { adjusted = true; }
            }
            if (select is "previous" or "next" || adjusted)
            { context.Unsupported("Adjusted/adjacent page fields require page-existence checks; their cached display is retained."); mapped = false; }
            xml.CheckAttributes((OdfPackage.Text, "fixed"), (OdfPackage.Text, "select-page"), (OdfPackage.Text, "page-adjust"), (OdtStyleReader.Style, "num-format"), (OdtStyleReader.Style, "num-letter-sync"));
        }
        else { xml.CheckAttributes((OdtStyleReader.Style, "num-format"), (OdtStyleReader.Style, "num-letter-sync")); }
        return mapped ? new((page ? "PAGE" : "NUMPAGES") + formatSwitch + " \\* MERGEFORMAT", locked) : null;
    }

    private bool Boolean(string value)
    { value = value.Trim(); if (value is not ("true" or "false" or "1" or "0")) { context.Invalid("A field boolean is invalid."); } return value is "true" or "1"; }
}
