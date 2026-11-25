using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

// Shared settings syntax; scalar admission remains live until its consumer finishes parsing.
internal static class OdfSettings
{
    public const string Config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";

    [Flags]
    public enum PrintSetting
    {
        None = 0, Name = 1, Setup = 2, Cancellation = 4, PrinterPaper = 8, WriterPrintPaper = 16,
        FaxName = 32, Reversed = 64, Tables = 128, LeftPages = 256, RightPages = 512, Booklet = 1024, BookletRtl = 2048
    }

    public static PrintSetting GetPrintSetting(string? name, bool writer) => name switch
    {
        "PrinterName" => PrintSetting.Name,
        "PrinterSetup" => PrintSetting.Setup,
        "AllowPrintJobCancel" => PrintSetting.Cancellation,
        "PrinterPaperFromSetup" => PrintSetting.PrinterPaper,
        "PrintPaperFromSetup" when writer => PrintSetting.WriterPrintPaper,
        "PrintFaxName" when writer => PrintSetting.FaxName,
        "PrintReversed" when writer => PrintSetting.Reversed,
        "PrintTables" when writer => PrintSetting.Tables,
        "PrintLeftPages" when writer => PrintSetting.LeftPages,
        "PrintRightPages" when writer => PrintSetting.RightPages,
        "PrintProspect" when writer => PrintSetting.Booklet,
        "PrintProspectRTL" when writer => PrintSetting.BookletRtl,
        _ => PrintSetting.None
    };

    public static void CheckApplyUserData(bool enabled, ConversionContext context)
    {
        if (!enabled)
        { context.Unsupported("ApplyUserData=false suppresses recording the editor's identity on save and has no equivalent native mapping."); }
    }

    public static void CheckSaveVersionOnClose(bool enabled, ConversionContext context)
    {
        if (enabled)
        { context.Unsupported("SaveVersionOnClose=true requests an automatic in-file version on close; that policy has no native mapping and is omitted."); }
    }

    public static void CheckSaveThumbnail(bool enabled, ConversionContext context)
    {
        if (enabled)
        { context.Unsupported("SaveThumbnail=true requests regenerating a preview on editor saves. Lossy conversion preserves any saved package preview and uses the native editor's save behavior."); }
    }

    public static bool IsPreferredImageDpiEnabled(ReadOnlySpan<char> scalar, ConversionContext context)
    {
        if (!int.TryParse(scalar.Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var dpi))
        { context.Invalid("ImagePreferredDPI is invalid for its int scalar type."); }
        return dpi > 0;
    }

    public static async Task ReadPrintSettingAsync(XmlPart xml, IMemoryBudget budget, ConversionContext context, PrintSetting setting)
    {
        var name = xml.Reader.GetAttribute("name", Config);
        var type = setting switch
        {
            PrintSetting.Name or PrintSetting.FaxName => "string",
            PrintSetting.Setup => "base64Binary",
            _ => "boolean"
        };
        if (xml.Reader.GetAttribute("type", Config) != type)
        { context.Invalid("A print setting has the wrong scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        bool active;
        if (type == "string")
        {
            active = await HasScalarTextAsync(xml, context).ConfigureAwait(false);
        }
        else if (setting == PrintSetting.Setup)
        {
            active = await HasBase64ScalarAsync(xml, context, "The printer setup").ConfigureAwait(false);
        }
        else
        {
            using var scalar = await ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
            if (!OdfLexical.TryBoolean(scalar.Value.AsSpan().Trim(" \t\r\n"), out var value))
            { context.Invalid("A print setting flag is invalid."); }
            var nativeDefault = setting is PrintSetting.Cancellation or PrintSetting.Tables or PrintSetting.LeftPages or PrintSetting.RightPages;
            active = value != nativeDefault;
        }
        if (active)
        { context.Unsupported("The explicit print setting \"" + name + "\" has no native mapping and is omitted."); }
    }

    public static async Task<bool> HasBase64ScalarAsync(XmlPart xml, ConversionContext context, string description)
    {
        // Validate opaque data in place without decoding or retaining the payload.
        var quartet = new char[4];
        var length = 0;
        var present = false;
        var padded = false;
        await ScanScalarAsync(xml, context, count =>
        {
            foreach (var c in xml.TextChunk(count))
            {
                if (c is ' ' or '\t' or '\r' or '\n') { continue; }
                if (padded) { Invalid(); }
                quartet[length++] = c;
                if (length != quartet.Length) { continue; }
                if (!Base64.IsValid(quartet)) { Invalid(); }
                padded = quartet[^1] == '=';
                present = true;
                length = 0;
            }
        }).ConfigureAwait(false);
        if (length != 0) { Invalid(); }
        return present;

        void Invalid() => context.Invalid(description + " is not valid base64.");
    }

    public static bool IsSet(XmlReader reader, string localName, IMemoryBudget budget, ConversionContext context)
    {
        var name = reader.GetAttribute("name", Config); if (name is null) { return false; }
        var text = name.AsSpan().Trim(); var colon = text.IndexOf(':');
        if (colon == 0 || !(colon < 0 ? text : text[(colon + 1)..]).SequenceEqual(localName)) { return false; }
        var prefix = colon < 0 ? default : text[..colon];
        using var scratch = context.Reserve(budget, checked(4096 + prefix.Length * 4L));
        return reader.LookupNamespace(prefix.ToString()) == "http://openoffice.org/2004/office";
    }
    public static async Task<ScalarValue> ReadScalarAsync(XmlPart xml, IMemoryBudget budget, ConversionContext context)
    {
        var scratch = context.Reserve(budget, 65536);
        try
        {
            var text = new StringBuilder();
            await ScanScalarAsync(xml, context, count =>
            {
                context.Grow(scratch, checked(65536 + (text.Length + (long)count) * 16));
                text.Append(xml.TextChunk(count));
            }).ConfigureAwait(false);
            return new(text.ToString(), scratch);
        }
        catch { scratch.Dispose(); throw; }
    }

    public static async Task<bool> HasScalarTextAsync(XmlPart xml, ConversionContext context)
    {
        var present = false;
        await ScanScalarAsync(xml, context, _ => present = true).ConfigureAwait(false);
        return present;
    }

    private static async Task ScanScalarAsync(XmlPart xml, ConversionContext context, Action<int> visit)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("A scalar document setting contains an element."); }
            if (xml.Reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
            { continue; }
            int count;
            while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { visit(count); }
        }
    }

    public sealed class ScalarValue(string value, IMemoryReservation reservation) : IDisposable
    {
        public string Value { get; } = value;
        public void Dispose() => reservation.Dispose();
    }
}
