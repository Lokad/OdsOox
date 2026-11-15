using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct CellProtection(bool Locked, bool FormulaHidden)
{
    public static CellProtection Default => new(true, false);

    public static CellProtection Read(string value, ConversionContext context)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text.SequenceEqual("none")) { return new(false, false); }
        if (text.SequenceEqual("hidden-and-protected"))
        {
            context.Unsupported("Hiding all cell content only while its sheet is protected has no qualified XLSX mapping; the cell remains locked with its formula hidden, but its displayed content remains visible.");
            return new(true, true);
        }
        var locked = false; var hidden = false;
        while (!text.IsEmpty)
        {
            var end = text.IndexOfAny(" \t\r\n");
            var token = end < 0 ? text : text[..end];
            if (token.SequenceEqual("protected")) { locked = true; }
            else if (token.SequenceEqual("formula-hidden")) { hidden = true; }
            else { context.Invalid("A cell protection value is invalid."); }
            text = end < 0 ? [] : text[(end + 1)..].TrimStart(" \t\r\n");
        }
        if (!locked && !hidden) { context.Invalid("A cell protection value is empty."); }
        return new(locked, hidden);
    }
}

internal readonly record struct SheetProtection(bool Enabled)
{
    public static SheetProtection Read(XmlPart xml, ConversionContext context)
    {
        var value = xml.Reader.GetAttribute("protected", OdfPackage.Table);
        var enabled = false;
        if (value is not null && !OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out enabled))
        { context.Invalid("A worksheet protection flag is invalid."); }
        if (xml.Reader.GetAttribute("protection-key", OdfPackage.Table) is { Length: > 0 })
        {
            context.Unsupported("Worksheet password verification has no qualified XLSX mapping; the original protection flag is retained without its password requirement.");
        }
        return new(enabled);
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        if (!Enabled) { return; }
        await writer.WriteStartElementAsync(null, "sheetProtection", "http://schemas.openxmlformats.org/spreadsheetml/2006/main").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "sheet", null, "1").ConfigureAwait(false);
        // ODF's default protected sheet allows selection but disallows these editing
        // operations. XLSX otherwise defaults objects and scenarios to editable.
        await writer.WriteAttributeStringAsync(null, "objects", null, "1").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "scenarios", null, "1").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
