using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class OdsTextTokens
{
    public const string CellStory = "worksheet cells";

    public static async Task<bool> ReadAsync(XmlPart xml, CellTextBuilder text, SpreadsheetStyles styles, ConversionContext context, bool shapeText)
    {
        if (xml.Is(OdfPackage.Text, "span"))
        {
            var name = xml.Reader.GetAttribute("style-name", OdfPackage.Text);
            xml.CheckAttributes((OdfPackage.Text, "style-name"));
            var patch = name is null ? FontPatch.Empty : styles.TextPatch(name, shapeText);
            if (!xml.Reader.IsEmptyElement)
            { text.Enter(xml.Reader.Depth, shapeText ? patch : patch.WithoutShapeTypography(context, CellStory)); }
            return true;
        }
        if (xml.Is(OdfPackage.Text, "s"))
        {
            var repeat = Repetitions(xml.Reader.GetAttribute("c", OdfPackage.Text), text.MaximumLength, context);
            if (repeat > text.MaximumLength - text.Length)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                text.MaximumLength == 32767 ? "The string exceeds the XLSX cell text bound." : "The drawing paragraph exceeds the managed string bound."); }
            xml.CheckAttributes((OdfPackage.Text, "c")); text.Spaces(repeat);
        }
        else if (xml.Is(OdfPackage.Text, "tab") || xml.Is(OdfPackage.Text, "line-break"))
        { text.Append(xml.Is(OdfPackage.Text, "tab") ? "\t" : "\n"); xml.CheckAttributes(); }
        else { return false; }
        await RequireEmptyAsync(xml, context).ConfigureAwait(false); return true;
    }

    public static async Task RequireEmptyAsync(XmlPart xml, ConversionContext context)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("This OpenDocument element must be empty."); }
        }
    }

    public static bool IsCollapsedOutlineGroup(XmlReader reader, ConversionContext context)
    {
        if (reader.GetAttribute("display", OdfPackage.Table) is not { } value) { return false; }
        if (!OdfLexical.TryBoolean(value.Trim(), out var display)) { context.Invalid("The outline group display flag is invalid."); }
        return !display;
    }

    public static int Repetitions(string? value, int maximum, ConversionContext context)
    {
        if (value is null) { return 1; }
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+")) { digits = digits[1..]; }
        if (digits.Length == 0 || digits.IndexOfAnyExcept("0123456789") >= 0) { context.Invalid("A repeat count must be a positive integer."); }
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count)) { Limit(); }
        if (count < 1) { context.Invalid("A repeat count must be positive."); }
        if (count > maximum) { Limit(); }
        return count;

        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A repeat count exceeds an XLSX format bound.");
    }
}
