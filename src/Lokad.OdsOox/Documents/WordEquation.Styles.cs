namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    [Flags]
    internal enum MathTextStyle { Plain = 0, Italic = 1, Bold = 2, BoldItalic = Bold | Italic }

    internal readonly record struct MathStyleChange(MathTextStyle Axes, MathTextStyle Value)
    {
        public MathTextStyle Apply(MathTextStyle inherited) => (inherited & ~Axes) | Value;

        public MathStyleChange Then(MathStyleChange inner) => new(Axes | inner.Axes, inner.Apply(Value));
    }

    private static MathTextStyle? ReadMathVariant(string? variant) => variant switch
    {
        "normal" => MathTextStyle.Plain,
        "italic" => MathTextStyle.Italic,
        "bold" => MathTextStyle.Bold,
        "bold-italic" => MathTextStyle.BoldItalic,
        _ => null
    };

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
