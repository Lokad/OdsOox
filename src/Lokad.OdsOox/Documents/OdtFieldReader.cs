using System.Xml;

namespace Lokad.OdsOox;

internal sealed record WordField(string Instruction, bool Locked)
{
    public bool Dirty { get; init; } = true;
    public WordRunFormat Run { get; init; } = WordStyleFormat.Empty.Run;
}

internal sealed class OdtFieldReader(DocumentLinks links, DocumentTemporalStyles temporal, DocumentProperties properties,
    bool stylesDocument, bool emptyDatabaseFieldsHideParagraphs, ConversionContext context)
{
    public static bool IsField(XmlPart xml) => xml.Reader.NamespaceURI == OdfPackage.Text
        && (xml.Reader.LocalName is "page-number" or "page-count" or "bookmark-ref" or "note-ref" or "date" or "time"
            || IsCachedTextField(xml.Reader.LocalName) || OdtMetadataFieldReader.IsField(xml.Reader.LocalName));

    // These ODF fields permit character data, not nested document content. Their stored
    // displays can survive a diagnosed loss of live behavior without flattening unknown markup.
    private static bool IsCachedTextField(string name) => name is "author-name" or "author-initials"
        or "sender-firstname" or "sender-lastname" or "sender-initials" or "sender-title"
        or "sender-position" or "sender-email" or "sender-phone-private" or "sender-phone-work"
        or "sender-fax" or "sender-company" or "sender-street" or "sender-city" or "sender-postal-code"
        or "sender-country" or "sender-state-or-province" or "file-name" or "template-name" or "sheet-name"
        or "chapter" or "page-continuation" or "database-display" or "database-name" or "database-row-number";

    public async Task WriteAsync(XmlPart xml, WordParagraph paragraph, bool retainCache, bool historicalNote)
    {
        var field = Read(xml, historicalNote);
        if (retainCache && field is { Locked: false }) { field = field with { Dirty = false }; }
        var sourceDepth = xml.Reader.Depth;
        paragraph.Enter(sourceDepth, field?.Run ?? WordStyleFormat.Empty.Run, null);
        try
        {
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
        finally { paragraph.Exit(sourceDepth); }
    }

    private WordField? Read(XmlPart xml, bool historicalNote)
    {
        var reader = xml.Reader;
        if (IsCachedTextField(reader.LocalName))
        {
            if (reader.GetAttribute("fixed", OdfPackage.Text) is { } cachedFixedValue) { _ = Boolean(cachedFixedValue); }
            var message = "This " + reader.LocalName + " field has no live preservation mapping; its literal cached display is retained.";
            if (reader.LocalName == "database-display" && emptyDatabaseFieldsHideParagraphs)
            { message += " Lossy conversion also retains the paragraph when EmptyDbFieldHidesPara would hide it."; }
            context.Unsupported(message);
            return null;
        }
        if (OdtMetadataFieldReader.IsField(reader.LocalName)) { return new OdtMetadataFieldReader(properties, temporal, stylesDocument, context).Read(xml); }
        if (reader.LocalName is "date" or "time")
        {
            var time = reader.LocalName == "time";
            var kind = time ? "time" : "date";
            var temporalLocked = reader.GetAttribute("fixed", OdfPackage.Text) is { } temporalFixed && Boolean(temporalFixed);
            if (reader.GetAttribute(kind + "-value", OdfPackage.Text) is { } value && !TemporalFieldValues.Valid(value, time)) { context.Invalid("A temporal field has an invalid XML date/time value."); }
            var adjusted = false;
            if (reader.GetAttribute(kind + "-adjust", OdfPackage.Text) is { } adjustment)
            {
                if (!TemporalFieldValues.Duration(adjustment, context.CancellationToken, out var zero)) { context.Invalid("A temporal field adjustment must be an XML duration."); }
                if (!zero) { context.Unsupported("Adjusted temporal fields have no qualified native mapping; their cached display is retained."); adjusted = true; }
            }
            var style = temporal.Find(reader.GetAttribute("data-style-name", OdtStyleReader.Style), stylesDocument);
            xml.CheckAttributes((OdfPackage.Text, "fixed"), (OdfPackage.Text, kind + "-value"), (OdfPackage.Text, kind + "-adjust"), (OdtStyleReader.Style, "data-style-name"));
            if (adjusted || style?.Mapped == false) { return null; }
            return new(style is null ? (time ? "TIME" : "DATE") + " \\* MERGEFORMAT" : time ? style.TimeInstruction : style.DateInstruction, temporalLocked) { Run = style?.Run ?? WordStyleFormat.Empty.Run };
        }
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
            var target = links.FieldTarget(name, noteClass, historicalNote);
            if (target is null) { return null; }
            if (historicalNote && note)
            {
                context.Unsupported("Word keeps this historical note citation live. Writer can drop the native note field on reopening and keep its saved citation.");
            }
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
        else
        {
            xml.CheckAttributes((OdtStyleReader.Style, "num-format"), (OdtStyleReader.Style, "num-letter-sync"));
            if (historicalNote && mapped)
            {
                context.Unsupported("Word can save a provisional page count in a restored note before layout. The field updates when the document is paginated.");
            }
        }
        return mapped ? new((page ? "PAGE" : "NUMPAGES") + formatSwitch + " \\* MERGEFORMAT", locked) : null;
    }

    private bool Boolean(string value)
    {
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var result)) { context.Invalid("A field boolean is invalid."); }
        return result;
    }
}
