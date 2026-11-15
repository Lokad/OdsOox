using System.Globalization;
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

internal readonly record struct SheetProtection(bool Enabled, ushort? Password)
{
    internal const string Extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string LegacyAlgorithm = "http://docs.oasis-open.org/office/ns/table/legacy-hash-excel";

    public static SheetProtection Read(XmlPart xml, ConversionContext context)
    {
        var value = xml.Reader.GetAttribute("protected", OdfPackage.Table);
        var enabled = false;
        if (value is not null && !OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out enabled))
        { context.Invalid("A worksheet protection flag is invalid."); }
        ushort? password = null;
        if (xml.Reader.GetAttribute("protection-key", OdfPackage.Table) is { Length: > 0 } key)
        {
            var algorithm = xml.Reader.GetAttribute("protection-key-digest-algorithm", OdfPackage.Table);
            var second = xml.Reader.GetAttribute("protection-key-digest-algorithm-2", OdfPackage.Table);
            var extensionSecond = xml.Reader.GetAttribute("protection-key-digest-algorithm-2", Extension);
            Span<byte> hash = stackalloc byte[2];
            if (algorithm == LegacyAlgorithm && second is null && extensionSecond is null
                && Convert.TryFromBase64Chars(key, hash, out var length) && length == 2)
            {
                // Calc's implementation-defined ODF legacy profile stores the XLSX
                // verifier in big-endian order. No password recovery or rehashing.
                password = (ushort)((hash[0] << 8) | hash[1]);
            }
            else
            {
                context.Unsupported("Worksheet password verification requires a two-byte legacy Excel key without a second digest; the original protection flag is retained without its password requirement.");
            }
        }
        return new(enabled, password);
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        if (!Enabled && Password is null) { return; }
        await writer.WriteStartElementAsync(null, "sheetProtection", "http://schemas.openxmlformats.org/spreadsheetml/2006/main").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "sheet", null, Enabled ? "1" : "0").ConfigureAwait(false);
        if (Password is { } password)
        { await writer.WriteAttributeStringAsync(null, "password", null, password.ToString("X4", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
        // ODF's default protected sheet allows selection but disallows these editing
        // operations. XLSX otherwise defaults objects and scenarios to editable.
        await writer.WriteAttributeStringAsync(null, "objects", null, "1").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "scenarios", null, "1").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
