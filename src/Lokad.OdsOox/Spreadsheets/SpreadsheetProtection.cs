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

[Flags]
internal enum SheetPermission
{
    None = 0, SelectLocked = 1, SelectUnlocked = 2, InsertColumns = 4, InsertRows = 8,
    DeleteColumns = 16, DeleteRows = 32, AutoFilter = 64, PivotTables = 128
}

internal readonly record struct SheetProtection(bool Enabled, ushort? Password, SheetPermission? Permissions)
{
    internal const string Extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string OfficeExtension = "http://openoffice.org/2009/office";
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
        return new(enabled, password, null);
    }

    public static bool IsPermissions(XmlPart xml) => xml.Reader.LocalName == "table-protection"
        && xml.Reader.NamespaceURI is Extension or OfficeExtension or OdfPackage.Table;

    public async Task<SheetProtection> ReadPermissionsAsync(XmlPart xml, ConversionContext context)
    {
        if (Permissions is not null) { context.Invalid("A worksheet can have only one protection permission element."); }
        // A present extension defaults every permission to false. Without the
        // element, cell selection is permitted instead.
        var permissions = SheetPermission.None;
        Read("select-protected-cells", SheetPermission.SelectLocked, true);
        Read("select-unprotected-cells", SheetPermission.SelectUnlocked, true);
        Read("insert-columns", SheetPermission.InsertColumns, false);
        Read("insert-rows", SheetPermission.InsertRows, false);
        Read("delete-columns", SheetPermission.DeleteColumns, false);
        Read("delete-rows", SheetPermission.DeleteRows, false);
        Read("use-autofilter", SheetPermission.AutoFilter, false);
        Read("use-pivot", SheetPermission.PivotTables, false);
        xml.CheckAttributes((Extension, "select-protected-cells"), (Extension, "select-unprotected-cells"),
            (OdfPackage.Table, "select-protected-cells"), (OdfPackage.Table, "select-unprotected-cells"),
            (OfficeExtension, "select-protected-cells"), (OfficeExtension, "select-unprotected-cells"),
            (Extension, "insert-columns"), (Extension, "insert-rows"), (Extension, "delete-columns"),
            (Extension, "delete-rows"), (Extension, "use-autofilter"), (Extension, "use-pivot"));
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("Nested worksheet protection content has no mapping; its subtree is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid("Unexpected text in worksheet protection permissions."); }
            }
        }
        return this with { Permissions = permissions };

        void Read(string name, SheetPermission permission, bool aliases)
        {
            var value = xml.Reader.GetAttribute(name, Extension);
            if (aliases)
            {
                var table = xml.Reader.GetAttribute(name, OdfPackage.Table);
                var office = xml.Reader.GetAttribute(name, OfficeExtension);
                if ((value is null ? 0 : 1) + (table is null ? 0 : 1) + (office is null ? 0 : 1) > 1)
                { context.Invalid("A worksheet protection permission is specified through multiple namespace aliases."); }
                value ??= table ?? office;
            }
            if (value is null) { return; }
            var token = value.AsSpan().Trim(" \t\r\n");
            if (token.SequenceEqual("true")) { permissions |= permission; }
            else if (!token.SequenceEqual("false"))
            { context.Invalid("A worksheet protection permission must be true or false."); }
        }
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        if (!Enabled && Password is null && Permissions is null) { return; }
        await writer.WriteStartElementAsync(null, "sheetProtection", "http://schemas.openxmlformats.org/spreadsheetml/2006/main").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "sheet", null, Enabled ? "1" : "0").ConfigureAwait(false);
        if (Password is { } password)
        { await writer.WriteAttributeStringAsync(null, "password", null, password.ToString("X4", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
        // ODF's default protected sheet allows selection but disallows these editing
        // operations. XLSX otherwise defaults objects and scenarios to editable.
        await writer.WriteAttributeStringAsync(null, "objects", null, "1").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "scenarios", null, "1").ConfigureAwait(false);
        var permissions = Permissions ?? (SheetPermission.SelectLocked | SheetPermission.SelectUnlocked);
        await Write("selectLockedCells", SheetPermission.SelectLocked, true).ConfigureAwait(false);
        await Write("selectUnlockedCells", SheetPermission.SelectUnlocked, true).ConfigureAwait(false);
        await Write("insertColumns", SheetPermission.InsertColumns, false).ConfigureAwait(false);
        await Write("insertRows", SheetPermission.InsertRows, false).ConfigureAwait(false);
        await Write("deleteColumns", SheetPermission.DeleteColumns, false).ConfigureAwait(false);
        await Write("deleteRows", SheetPermission.DeleteRows, false).ConfigureAwait(false);
        await Write("autoFilter", SheetPermission.AutoFilter, false).ConfigureAwait(false);
        await Write("pivotTables", SheetPermission.PivotTables, false).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        Task Write(string name, SheetPermission permission, bool defaultAllowed)
        {
            var allowed = (permissions & permission) != 0;
            return allowed == defaultAllowed ? Task.CompletedTask
                : writer.WriteAttributeStringAsync(null, name, null, allowed ? "0" : "1");
        }
    }
}
