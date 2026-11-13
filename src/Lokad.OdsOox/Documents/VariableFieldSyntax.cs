using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class VariableFieldSyntax
{
    public static string Argument(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    public static bool Identifier(string name) => name.Length is > 0 and <= 40 && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public static bool Literal(XmlReader reader, bool decode, CancellationToken cancellationToken, out string? value)
    {
        value = null; if (reader.GetAttribute("formula", OdfPackage.Text) is not { } formula) { return true; }
        if (!Payload(reader, formula, out var text)) { return false; }
        text = text.Trim(); if (text.Length < 2 || text[0] != '"' || text[^1] != '"') { return false; }
        var inner = text[1..^1];
        for (var i = 0; i < inner.Length; i++)
        { if ((i & 4095) == 0) { cancellationToken.ThrowIfCancellationRequested(); } if (inner[i] == '"' && (++i == inner.Length || inner[i] != '"')) { return false; } }
        if (decode) { value = inner.ToString().Replace("\"\"", "\"", StringComparison.Ordinal); } return true;
    }

    public static bool Sequence(XmlReader reader, string name, out string operation, out int reset)
    {
        operation = ""; reset = 0; var formula = reader.GetAttribute("formula", OdfPackage.Text);
        if (formula is null) { return true; }
        if (!Payload(reader, formula, out var text)) { return false; } text = text.Trim();
        if (Identifier(name) && text.SequenceEqual(name)) { operation = " \\c"; return true; }
        if (Identifier(name) && text.EndsWith("+1", StringComparison.Ordinal) && text[..^2].TrimEnd().SequenceEqual(name)) { return true; }
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out reset) && reset >= 0)
        { operation = " \\r " + reset.ToString(CultureInfo.InvariantCulture); return true; }
        return false;
    }

    private static bool Payload(XmlReader reader, string formula, out ReadOnlySpan<char> text)
    {
        text = default; var colon = formula.IndexOf(':'); if (colon <= 0) { return false; }
        var ns = reader.LookupNamespace(formula[..colon]);
        if (ns is not ("http://openoffice.org/2004/writer" or "urn:oasis:names:tc:opendocument:xmlns:of:1.2")) { return false; }
        text = formula.AsSpan(colon + 1); if (!text.IsEmpty && text[0] == '=') { text = text[1..]; } return true;
    }

    public static void ValidateValues(XmlReader reader, string expectedType, ConversionContext context)
    {
        var count = 0;
        foreach (var type in new[] { "string", "value", "boolean", "date", "time" })
        {
            var name = type == "value" ? type : type + "-value";
            if (reader.GetAttribute(name, OdfPackage.Office) is not { } value) { continue; } count++;
            var expected = expectedType is "float" or "percentage" or "currency" ? "value" : expectedType;
            if (type != expected) { context.Invalid("A variable's value attribute disagrees with its declared type."); }
            if (type == "boolean") { DocumentTemporalStyles.Boolean(value, context); }
            if (type == "value" && !DocumentProperties.ValidDouble(value) || type == "date" && !TemporalFieldValues.Valid(value, false)
                || type == "time" && !TemporalFieldValues.Duration(value, context.CancellationToken, out _)) { context.Invalid("A variable has an invalid typed value."); }
        }
        if (count > 1) { context.Invalid("A variable has conflicting typed value attributes."); }
        if (reader.GetAttribute("currency", OdfPackage.Office) is not null && expectedType != "currency") { context.Invalid("A non-currency variable cannot have a currency code."); }
    }
}
