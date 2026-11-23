using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct OdfEnhancedRectangle(bool MirrorHorizontal, bool MirrorVertical)
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    private const string Whitespace = " \t\r\n";

    public static async Task<OdfEnhancedRectangle?> ReadAsync(XmlPart xml, IMemoryBudget budget, ConversionContext context)
    {
        var reader = xml.Reader;
        var type = reader.GetAttribute("type", Draw);
        var viewBox = reader.GetAttribute("viewBox", Svg);
        var path = reader.GetAttribute("enhanced-path", Draw);
        var textArea = reader.GetAttribute("text-areas", Draw);
        var glue = reader.GetAttribute("glue-points", Draw);
        if (type is not (null or "non-primitive" or "rectangle" or "ooxml-rect") || path is null
            || !ViewBox.TryRead(viewBox, out var box))
        {
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }
        var mirror = new OdfEnhancedRectangle(Mirror("mirror-horizontal"), Mirror("mirror-vertical"));
        var supported = xml.CheckAttributes((Draw, "type"), (Draw, "enhanced-path"), (Draw, "text-areas"),
            (Draw, "glue-points"), (Draw, "mirror-horizontal"), (Draw, "mirror-vertical"), (Svg, "viewBox"));
        using var memory = context.Reserve(budget, 4096 + 4L * (path.Length + (long)(textArea?.Length ?? 0) + (glue?.Length ?? 0)));
        var guides = new Dictionary<string, Guide>(StringComparer.Ordinal);
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                if (xml.Is(Draw, "equation"))
                {
                    var name = reader.GetAttribute("name", Draw);
                    var formula = reader.GetAttribute("formula", Draw);
                    if (string.IsNullOrEmpty(name) || formula is null) { context.Invalid("A shape equation requires a name and a formula."); }
                    supported &= xml.CheckAttributes((Draw, "name"), (Draw, "formula"));
                    context.Grow(memory, checked(memory.Bytes + 256 + name.Length * 4L));
                    if (!guides.TryAdd(name, ReadGuide(formula))) { context.Invalid("A shape equation name is duplicated."); }
                    await xml.ConsumeEmptyAsync().ConfigureAwait(false);
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    supported = false;
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in enhanced drawing geometry."); }
            }
        }
        return supported && box.IsRectangle(path, guides) && box.HasNativeTextArea(textArea, guides) && box.HasNativeGluePoints(glue, guides)
            ? mirror : null;

        bool Mirror(string name)
        {
            var value = reader.GetAttribute(name, Draw);
            if (value is null) { return false; }
            if (!OdfLexical.TryBoolean(value.AsSpan().Trim(Whitespace), out var mirror)) { context.Invalid("A shape mirror flag is invalid."); }
            return mirror;
        }
    }

    private enum Guide { Other, Width, Height, HalfWidth, HalfHeight }

    private static Guide ReadGuide(ReadOnlySpan<char> formula)
    {
        formula = formula.Trim(Whitespace);
        var slash = formula.IndexOf('/');
        if (slash < 0) { return formula switch { "logwidth" => Guide.Width, "logheight" => Guide.Height, _ => Guide.Other }; }
        if (!formula[(slash + 1)..].Trim(Whitespace).SequenceEqual("2")) { return Guide.Other; }
        return formula[..slash].Trim(Whitespace) switch { "logwidth" => Guide.HalfWidth, "logheight" => Guide.HalfHeight, _ => Guide.Other };
    }

    private readonly record struct ViewBox(decimal Left, decimal Top, decimal Width, decimal Height, bool Dynamic)
    {
        public static bool TryRead(string? value, out ViewBox box)
        {
            box = default;
            var tokens = new Tokens(value, allowCommas: false);
            if (!Integer(tokens.Next(), out var x) || !Integer(tokens.Next(), out var y)
                || !Integer(tokens.Next(), out var width) || !Integer(tokens.Next(), out var height) || !tokens.AtEnd) { return false; }
            // Writer uses a zero view box for imported shapes whose paths follow logwidth/logheight.
            if (x == 0 && y == 0 && width == 0 && height == 0) { box = new(0, 0, 1, 1, true); return true; }
            if (width <= 0 || height <= 0) { return false; }
            box = new(x, y, width, height, false);
            return true;

            static bool Integer(ReadOnlySpan<char> token, out long value)
                => long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        public bool IsRectangle(string path, Dictionary<string, Guide> guides)
        {
            var tokens = new Tokens(path, allowCommas: true);
            if (!tokens.Next().SequenceEqual("M") || !Point(tokens.Next(), tokens.Next(), guides, out var first)
                || !tokens.Next().SequenceEqual("L")) { return false; }
            var previous = Corner(first);
            if (previous < 0) { return false; }
            var visited = 1 << previous;
            for (var i = 0; i < 3; i++)
            {
                var x = tokens.Next();
                if (i != 0 && x.SequenceEqual("L")) { x = tokens.Next(); }
                if (!Point(x, tokens.Next(), guides, out var point)) { return false; }
                var corner = Corner(point);
                if (corner < 0 || (corner ^ previous) is not (1 or 2) || (visited & (1 << corner)) != 0) { return false; }
                visited |= 1 << corner;
                previous = corner;
            }
            var close = tokens.Next();
            if (!close.SequenceEqual("Z"))
            {
                if (close.SequenceEqual("L")) { close = tokens.Next(); }
                if (!Point(close, tokens.Next(), guides, out var last) || last != first || !tokens.Next().SequenceEqual("Z")) { return false; }
            }
            return tokens.Next().SequenceEqual("N") && tokens.AtEnd;
        }

        public bool HasNativeTextArea(string? value, Dictionary<string, Guide> guides)
        {
            if (value is null) { return true; }
            var tokens = new Tokens(value, allowCommas: false);
            return Point(tokens.Next(), tokens.Next(), guides, out var start) && start == (Left, Top)
                && Point(tokens.Next(), tokens.Next(), guides, out var end) && end == (Left + Width, Top + Height) && tokens.AtEnd;
        }

        public bool HasNativeGluePoints(string? value, Dictionary<string, Guide> guides)
        {
            if (value is null) { return true; }
            var tokens = new Tokens(value, allowCommas: false);
            // The native rectangle exposes the four side midpoints in this order.
            return Point(tokens.Next(), tokens.Next(), guides, out var top) && top == (Left + Width / 2, Top)
                && Point(tokens.Next(), tokens.Next(), guides, out var left) && left == (Left, Top + Height / 2)
                && Point(tokens.Next(), tokens.Next(), guides, out var bottom) && bottom == (Left + Width / 2, Top + Height)
                && Point(tokens.Next(), tokens.Next(), guides, out var right) && right == (Left + Width, Top + Height / 2)
                && tokens.AtEnd;
        }

        private int Corner((decimal X, decimal Y) point)
        {
            var x = point.X == Left ? 0 : point.X == Left + Width ? 1 : -1;
            var y = point.Y == Top ? 0 : point.Y == Top + Height ? 2 : -1;
            return x | y;
        }

        private bool Point(ReadOnlySpan<char> x, ReadOnlySpan<char> y, Dictionary<string, Guide> guides, out (decimal X, decimal Y) point)
        {
            point = default;
            return Coordinate(x, true, guides, out point.X) && Coordinate(y, false, guides, out point.Y);
        }

        private bool Coordinate(ReadOnlySpan<char> token, bool horizontal, Dictionary<string, Guide> guides, out decimal value)
        {
            if (Dynamic && token.StartsWith("?", StringComparison.Ordinal)
                && guides.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(token[1..], out var guide))
            {
                // A width reference in a vertical coordinate can match a square but changes on resize.
                value = guide switch
                {
                    Guide.Width when horizontal => 1,
                    Guide.Height when !horizontal => 1,
                    Guide.HalfWidth when horizontal => 0.5m,
                    Guide.HalfHeight when !horizontal => 0.5m,
                    _ => -1
                };
                return value >= 0;
            }
            return ExactNumber(token, out value) && (!Dynamic || value == 0);
        }
    }

    private static bool ExactNumber(ReadOnlySpan<char> token, out decimal value)
    {
        if (!decimal.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) { return false; }
        // Parsing can round a precise coordinate onto a corner or underflow it to zero.
        var exponent = token.IndexOfAny('e', 'E');
        var mantissa = exponent < 0 ? token : token[..exponent];
        var digits = 0;
        var significant = 0;
        foreach (var character in mantissa)
        {
            if (character is >= '1' and <= '9') { significant = ++digits; }
            else if (character == '0' && digits != 0) { digits++; }
        }
        return value == 0 ? significant == 0 : significant <= 28;
    }

    private ref struct Tokens(ReadOnlySpan<char> remaining, bool allowCommas)
    {
        private ReadOnlySpan<char> remaining = remaining;
        private bool previousWasParameter;

        public bool AtEnd => remaining.Trim(Whitespace).IsEmpty;

        public ReadOnlySpan<char> Next()
        {
            const string separators = Whitespace + ",";
            remaining = remaining.TrimStart(Whitespace);
            if (allowCommas && previousWasParameter && remaining.StartsWith(",", StringComparison.Ordinal))
            {
                var afterComma = remaining[1..].TrimStart(Whitespace);
                if (IsParameter(afterComma)) { remaining = afterComma; }
            }
            var end = remaining.IndexOfAny(separators);
            if (end < 0) { end = remaining.Length; }
            var token = remaining[..end];
            remaining = remaining[end..];
            previousWasParameter = IsParameter(token);
            return token;
        }

        private static bool IsParameter(ReadOnlySpan<char> token)
            => !token.IsEmpty && token[0] is >= '0' and <= '9' or '?' or '+' or '-' or '.';
    }
}
