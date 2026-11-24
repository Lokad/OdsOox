namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    [Flags]
    internal enum MathTextStyle { Plain = 0, Italic = 1, Bold = 2, BoldItalic = Bold | Italic }

    internal enum MathFamily { Roman, Serif, SansSerif, Monospace }

    internal readonly record struct MathVariant(MathTextStyle Style, MathFamily Family);

    internal readonly record struct MathSourceFonts(string? Serif, string? SansSerif, string? Monospace)
    {
        public string Name(MathFamily family) => family switch
        {
            MathFamily.Serif => Portable(Serif, "Liberation Serif", "Times New Roman"),
            MathFamily.SansSerif => Portable(SansSerif, "Liberation Sans", "Arial"),
            MathFamily.Monospace => Portable(Monospace, "Liberation Mono", "Courier New"),
            _ => throw new ArgumentOutOfRangeException(nameof(family))
        };

        private static string Portable(string? declared, string writerDefault, string wordDefault)
            => declared is null || declared.Equals(writerDefault, StringComparison.OrdinalIgnoreCase) ? wordDefault : declared;
    }

    internal readonly record struct MathStyleChange(MathTextStyle Axes, MathTextStyle Value)
    {
        public MathFamily Family { get; init; }

        public MathTextStyle Apply(MathTextStyle inherited) => (inherited & ~Axes) | Value;

        public MathStyleChange Then(MathStyleChange inner) => new(Axes | inner.Axes, inner.Apply(Value))
        { Family = inner.Family != MathFamily.Roman ? inner.Family : Family };

        public MathVariant WriterVariant => new(Family == MathFamily.Monospace ? MathTextStyle.Plain : Value,
            Family == MathFamily.Serif ? MathFamily.Roman : Family);
    }

    private static MathVariant? ReadMathVariant(string? variant) => variant switch
    {
        "normal" => new(MathTextStyle.Plain, MathFamily.Roman),
        "italic" => new(MathTextStyle.Italic, MathFamily.Roman),
        "bold" => new(MathTextStyle.Bold, MathFamily.Roman),
        "bold-italic" => new(MathTextStyle.BoldItalic, MathFamily.Roman),
        "sans-serif" => new(MathTextStyle.Plain, MathFamily.SansSerif),
        "sans-serif-italic" => new(MathTextStyle.Italic, MathFamily.SansSerif),
        "bold-sans-serif" => new(MathTextStyle.Bold, MathFamily.SansSerif),
        "sans-serif-bold-italic" => new(MathTextStyle.BoldItalic, MathFamily.SansSerif),
        "monospace" => new(MathTextStyle.Plain, MathFamily.Monospace),
        _ => null
    };

    private static string? NativeMathScript(MathFamily family) => family switch
    {
        MathFamily.SansSerif => "sans-serif",
        MathFamily.Monospace => "monospace",
        _ => null
    };

    private static bool IsWriterFamilyText(Node node, string text) => node.Name is "mn" or "mtext"
        || node.Name == "mi" && char.IsAsciiLetter(text[0]);

    private static bool FitsMathScript(string text, MathFamily family, MathTextStyle style, CancellationToken cancellationToken)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (index % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
            var character = text[index];
            if (char.IsAsciiLetter(character) || char.IsAsciiDigit(character) && (style & MathTextStyle.Italic) == 0) { continue; }
            if (family == MathFamily.SansSerif && (style & MathTextStyle.Bold) != 0
                && character is >= 'Α' and <= 'Ω' and not '\u03A2' or >= 'α' and <= 'ω') { continue; }
            return false;
        }
        return true;
    }

    private static string NativeMathStyle(MathTextStyle style) => style switch
    {
        MathTextStyle.BoldItalic => "bi",
        MathTextStyle.Bold => "b",
        MathTextStyle.Italic => "i",
        _ => "p"
    };

    private static MathTextStyle TokenMathStyle(Node node) => node.Style switch
    {
        "bi" => MathTextStyle.BoldItalic,
        "b" => MathTextStyle.Bold,
        "i" => MathTextStyle.Italic,
        _ => MathTextStyle.Plain
    };
}
