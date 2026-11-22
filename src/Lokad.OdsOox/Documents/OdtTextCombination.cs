using System.Buffers;
using System.Text;

namespace Lokad.OdsOox;

internal enum TextCombinationMode { None, Letters, Lines }

internal readonly record struct OdtTextCombination(TextCombinationMode? Mode, int? Left, int? Right)
{
    public long LetterScope { get; init; }

    public OdtTextCombination Active => Mode switch
    {
        TextCombinationMode.Lines => this,
        TextCombinationMode.Letters => new(Mode, null, null) { LetterScope = LetterScope },
        _ => default
    };

    public OdtTextCombination Overlay(OdtTextCombination child)
        => new(child.Mode ?? Mode, child.Left ?? Left, child.Right ?? Right)
        { LetterScope = child.Mode is null ? LetterScope : child.LetterScope };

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

internal readonly record struct WordTextCombination(int Id, string? Brackets, int? Tracking, int? WidthScale, int Raise)
{
    public WordTextCombination(int id, string? brackets) : this(id, brackets, null, null, 0) { }

    public static WordTextCombination Kumimoji(int id, int count, int halfPoints)
    {
        // Two half-size fullwidth glyphs already fill one em. A shorter row
        // needs extra advance, while a three-glyph row needs horizontal scaling.
        int? tracking = count <= 2 ? halfPoints * 5 : null;
        int? scale = count == 5 ? 67 : null;
        var raise = count == 1 ? (halfPoints * 5 + 6) / 12 : 0;
        return new(id, null, tracking, scale, raise);
    }
}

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
