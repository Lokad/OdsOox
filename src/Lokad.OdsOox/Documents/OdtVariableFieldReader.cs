using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtVariableFieldReader(DocumentVariables variables, DocumentLinks links, IMemoryBudget budget, ConversionContext context)
{
    public static bool IsDisplayHidden(XmlReader reader, string? display)
        => display == "none" || reader.LocalName == "sequence" && reader.GetAttribute("num-format", OdtStyleReader.Style) == "";

    public async Task WriteAsync(XmlPart xml, WordParagraph paragraph, bool otherStory, bool suppressIdentities, bool retainCache)
    {
        var r = xml.Reader; var kind = r.LocalName; var name = r.GetAttribute("name", OdfPackage.Text);
        var display = r.GetAttribute("display", OdfPackage.Text) ?? "value";
        var hidden = IsDisplayHidden(r, display);
        WordField? field = null; DocumentBookmark? bookmark = null;
        using var scratch = context.Reserve(budget, 65536);
        string? buffered = null;
        if (kind == "sequence-ref")
        {
            xml.CheckAttributes((OdfPackage.Text, "ref-name"), (OdfPackage.Text, "reference-format"));
            var format = r.GetAttribute("reference-format", OdfPackage.Text) ?? "page";
            if (format is not ("page" or "value" or "direction" or "text" or "caption" or "category-and-value" or "chapter")) { context.Invalid("A sequence reference format is invalid."); }
            var reference = r.GetAttribute("ref-name", OdfPackage.Text);
            if (reference is null) { context.Invalid("A sequence reference requires a destination name."); }
            var target = variables.Target(reference, true);
            if (format is "page" or "value" or "direction" && target is not null)
            { field = new((format == "page" ? "PAGEREF " : "REF ") + target.NativeName + (format == "direction" ? " \\p" : "") + " \\* MERGEFORMAT", false); }
            else if (target is not null) { context.Unsupported("This sequence caption/chapter projection has no qualified mapping; its cached display is retained."); }
        }
        else
        {
            var definition = variables.Find(kind == "sequence" ? VariableKind.Sequence : kind.StartsWith("user-", StringComparison.Ordinal) ? VariableKind.User : VariableKind.Simple, name);
            var dataStyle = r.GetAttribute("data-style-name", OdtStyleReader.Style);
            if (display is not ("none" or "value" or "formula") || kind == "variable-get" && hidden || kind == "variable-set" && display == "formula") { context.Invalid("The variable display mode is invalid."); }
            if (definition.Type == "string" && dataStyle is not null) { context.Invalid("String variable fields cannot request a numeric data style."); }
            VariableFieldSyntax.ValidateValues(r, definition.Type, context);
            if (r.GetAttribute("value-type", OdfPackage.Office) is { } type && type != definition.Type) { context.Invalid("A variable assignment disagrees with its declaration type."); }
            CheckAttributes(xml, kind);
            var mapped = variables.Supported(definition);
            if (kind is "variable-input" or "user-field-input" || display == "formula" || definition.Kind == VariableKind.Simple && otherStory)
            { context.Unsupported("Interactive, formula-display or page/story-dependent variable fields have no qualified mapping; their cached display is retained."); mapped = false; }
            if (mapped && definition.Kind == VariableKind.User) { field = new(definition.Instruction, false); }
            else if (mapped && kind == "variable-get")
            {
                if (definition.CurrentAssignment is { } assignment) { field = new("REF " + assignment + " \\* MERGEFORMAT", false); }
                else { context.Unsupported("The variable value is undefined before its first assignment; its cached display is retained."); }
            }
            else if (mapped && kind == "variable-set")
            {
                var value = r.GetAttribute("string-value", OdfPackage.Office);
                if (r.GetAttribute("formula", OdfPackage.Text) is { } raw) { context.Grow(scratch, checked(65536 + raw.Length * 32L)); }
                if (!VariableFieldSyntax.Literal(r, true, context.CancellationToken, out var formula)) { throw new InvalidOperationException("An unmapped variable expression reached the writer."); }
                value = formula ?? value;
                if (value is null) { buffered = await ReadCacheAsync(xml, scratch).ConfigureAwait(false); value = buffered; }
                context.Grow(scratch, checked(65536 + value.Length * 32L));
                var assignment = links.NextFieldName(); definition.CurrentAssignment = assignment;
                var setter = new WordField("SET " + assignment + " " + VariableFieldSyntax.Argument(value), false) { Dirty = !retainCache };
                await paragraph.BeginFieldAsync(setter).ConfigureAwait(false);
                if (hidden)
                {
                    paragraph.Enter(r.Depth, new() { Hidden = true }, null);
                    try { await WriteCacheAsync(xml, paragraph, buffered).ConfigureAwait(false); await paragraph.EndFieldAsync(setter).ConfigureAwait(false); }
                    finally { paragraph.Exit(r.Depth); }
                    return;
                }
                await paragraph.EndFieldAsync(setter).ConfigureAwait(false);
                field = new("REF " + assignment + " \\* MERGEFORMAT", false);
            }
            else if (mapped && kind == "sequence")
            {
                if (!VariableFieldSyntax.Sequence(r, definition.Name, out var operation, out _)) { throw new InvalidOperationException("An unmapped sequence expression reached the writer."); }
                var number = r.GetAttribute("num-format", OdtStyleReader.Style);
                var format = number switch { null or "1" or "" => "Arabic", "i" => "roman", "I" => "ROMAN", "a" => "alphabetic", "A" => "ALPHABETIC", _ => null };
                if (r.GetAttribute("num-letter-sync", OdtStyleReader.Style) is { } sync && DocumentTemporalStyles.Boolean(sync, context) && number is "a" or "A") { format = null; }
                if (format is null) { context.Unsupported("This sequence number format has no qualified native mapping; its cached display is retained."); }
                else
                {
                    hidden = number == ""; field = new("SEQ " + definition.NativeName + operation + " \\* " + format + " \\* MERGEFORMAT", false);
                    bookmark = suppressIdentities ? null : variables.Target(r.GetAttribute("ref-name", OdfPackage.Text), false);
                }
            }
        }
        if (retainCache && field is not null) { field = field with { Dirty = false }; }
        var depth = xml.Reader.Depth;
        paragraph.Enter(depth, new() { Hidden = hidden ? true : null }, null);
        try
        {
            if (bookmark is not null) { await paragraph.BookmarkAsync(bookmark, false).ConfigureAwait(false); }
            await paragraph.BeginFieldAsync(field).ConfigureAwait(false); await WriteCacheAsync(xml, paragraph, buffered).ConfigureAwait(false); await paragraph.EndFieldAsync(field).ConfigureAwait(false);
            if (bookmark is not null) { await paragraph.BookmarkAsync(bookmark, true).ConfigureAwait(false); }
        }
        finally { paragraph.Exit(depth); }
    }

    private static void CheckAttributes(XmlPart xml, string kind)
    {
        if (kind == "sequence") { xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "formula"), (OdfPackage.Text, "ref-name"), (OdtStyleReader.Style, "num-format"), (OdtStyleReader.Style, "num-letter-sync")); }
        else if (kind == "variable-set")
        { xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "display"), (OdfPackage.Text, "formula"), (OdtStyleReader.Style, "data-style-name"), (OdfPackage.Office, "value-type"), (OdfPackage.Office, "string-value"), (OdfPackage.Office, "value"), (OdfPackage.Office, "boolean-value"), (OdfPackage.Office, "date-value"), (OdfPackage.Office, "time-value"), (OdfPackage.Office, "currency")); }
        else if (kind == "variable-input") { xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "display"), (OdfPackage.Text, "description"), (OdtStyleReader.Style, "data-style-name"), (OdfPackage.Office, "value-type")); }
        else if (kind == "user-field-input") { xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "description"), (OdtStyleReader.Style, "data-style-name")); }
        else { xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "display"), (OdtStyleReader.Style, "data-style-name")); }
    }

    private async Task<string> ReadCacheAsync(XmlPart xml, IMemoryReservation memory)
    {
        var builder = new StringBuilder(); await ReadAsync(xml, value =>
        { context.Grow(memory, checked(65536 + (builder.Length + (long)value.Length) * 32)); builder.Append(value); return Task.CompletedTask; }).ConfigureAwait(false);
        return builder.ToString();
    }
    private Task WriteCacheAsync(XmlPart xml, WordParagraph paragraph, string? buffered) => buffered is null ? ReadAsync(xml, paragraph.FieldCharactersAsync) : paragraph.FieldCharactersAsync(buffered);
    private async Task ReadAsync(XmlPart xml, Func<string, Task> consume)
    {
        if (xml.Reader.IsEmptyElement || xml.Reader.NodeType == XmlNodeType.EndElement) { return; } var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("A variable field's cached display permits character data only."); }
            if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            { int count; while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { await consume(new string(xml.TextChunk(count))).ConfigureAwait(false); } }
        }
    }
}
