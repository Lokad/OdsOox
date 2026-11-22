using System.Buffers;
using System.Text;

namespace Lokad.OdsOox;

internal enum TextCombinationMode { None, Letters, Lines }

internal readonly record struct OdtTextCombination(TextCombinationMode? Mode, int? Left, int? Right)
{
    public OdtTextCombination Active => Mode switch
    {
        TextCombinationMode.Lines => this,
        TextCombinationMode.Letters => new(Mode, null, null),
        _ => default
    };

    public OdtTextCombination Overlay(OdtTextCombination child)
        => new(child.Mode ?? Mode, child.Left ?? Left, child.Right ?? Right);

    public string? NativeBrackets(ConversionContext context)
    {
        switch (Left, Right)
        {
            case (null, null): return null;
            case ('(', ')'): return "round";
            case ('[', ']'): return "square";
            case ('<', '>'): return "angle";
            case ('{', '}'): return "curly";
            default:
                context.Unsupported("This pair of two-line text brackets has no native Word mapping; the brackets are omitted.");
                return null;
        }
    }

    public static TextCombinationMode ReadMode(string value, ConversionContext context)
    {
        switch (value.AsSpan().Trim(" \t\r\n"))
        {
            case "none": return TextCombinationMode.None;
            case "letters": return TextCombinationMode.Letters;
            case "lines": return TextCombinationMode.Lines;
            default: context.Invalid("The text combination mode is invalid."); return default;
        }
    }

    public static int ReadBracket(string value, ConversionContext context)
    {
        if (Rune.DecodeFromUtf16(value, out var rune, out var consumed) != OperationStatus.Done || consumed != value.Length)
        { context.Invalid("A text combination bracket must contain one Unicode scalar."); }
        return rune.Value;
    }
}

internal readonly record struct WordTextCombination(int Id, string? Brackets);

internal sealed class TextCombinationIds(ConversionContext context)
{
    private int last;
    public bool Any => last != 0;

    public int Next()
    {
        if (last == int.MaxValue)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native text combination identifiers exceed the signed integer range."); }
        return ++last;
    }
}
