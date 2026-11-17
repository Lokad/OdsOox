namespace Lokad.OdsOox;

internal enum WordEmphasis { None, Dot, Circle, Comma, UnderDot }

internal static class OdtTextEmphasis
{
    public static WordEmphasis Parse(string source, ConversionContext context)
    {
        var text = source.AsSpan().Trim(" \t\r\n");
        var boundary = text.IndexOfAny(" \t\r\n");
        var mark = boundary < 0 ? text : text[..boundary];
        var position = boundary < 0 ? [] : text[boundary..].Trim(" \t\r\n");
        if (mark is not ("none" or "disc" or "circle" or "accent" or "dot")
            || position is not ("above" or "below") && !(mark is "none" && position.IsEmpty))
        { context.Invalid("The text emphasis mark requires a defined mark and above/below position, or none."); }
        if (mark is "none") { return WordEmphasis.None; }
        if (mark is "disc") { return position is "above" ? WordEmphasis.Dot : WordEmphasis.UnderDot; }
        if (position is "above" && mark is "circle") { return WordEmphasis.Circle; }
        if (position is "above" && mark is "accent") { return WordEmphasis.Comma; }
        context.Unsupported("This emphasis mark or position has no native mapping; emphasis is omitted.");
        return WordEmphasis.None;
    }
}
