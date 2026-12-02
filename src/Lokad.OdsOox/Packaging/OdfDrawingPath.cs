using System.Numerics;

namespace Lokad.OdsOox;

internal readonly record struct DrawingPathPoint(long X, long Y);
internal enum DrawingPathCommand { Move, Line, Quadratic, Cubic, Close, Arc }
internal sealed record DrawingPathArc(long RadiusX, long RadiusY, int StartAngle, int SweepAngle)
{
    public const long RetainedBytes = 48;
}
internal readonly record struct DrawingPathSegment(DrawingPathCommand Command, int PointStart)
{
    public int PointCount => CountPoints(Command);
    public static int CountPoints(DrawingPathCommand command) => command switch
    {
        DrawingPathCommand.Close or DrawingPathCommand.Arc => 0, DrawingPathCommand.Quadratic => 2, DrawingPathCommand.Cubic => 3,
        DrawingPathCommand.Move or DrawingPathCommand.Line => 1, _ => throw new InvalidOperationException("Unexpected drawing path command.")
    };
}
internal sealed record DrawingPathGeometry(long Width, long Height, bool Fill, bool MixedClosure,
    IReadOnlyList<DrawingPathSegment> Commands, IReadOnlyList<DrawingPathPoint> Points)
{
    public DrawingPathArc? Arc { get; init; }
    public DrawingPathArc? SecondArc { get; init; }
    public long RetainedBytes => 128L + Commands.Count * 8L + Points.Count * 16L
        + DrawingPathArc.RetainedBytes * (SecondArc is not null ? 2 : Arc is not null ? 1 : 0);
}

// Decimal coordinates stay exact through source parsing and relative moves.
// The caller owns the scratch reservation through consumption of the parsed geometry.
internal sealed class OdfDrawingPath(string source, string data, IMemoryReservation memory, long retainedBytes, ConversionContext context)
{
    private const long Maximum = 27273042316900, Minimum = -27273042329600;
    private const int ViewportMaximum = int.MaxValue;
    private const int QuarterTurn = 5400000;
    private const string Whitespace = " \t\r\n";
    public const string UnsupportedArc = "Elliptical path arcs have no qualified native mapping; the whole shape is omitted.";
    private readonly record struct Number(Int128 Value, long Divisor)
    {
        public long Denominator => Divisor == 0 ? 1 : Divisor;
    }
    private readonly record struct Fraction(BigInteger Value, BigInteger Denominator);
    private readonly record struct Point(Number X, Number Y);
    private readonly record struct CardinalArc(Point Start, Point Radii, int StartQuarter, int SweepQuarters);
    private readonly List<DrawingPathSegment> commands = [];
    private readonly List<Point> points = [];
    private int position;
    private long lattice = 1;
    private long originX, originY;
    private bool separator;
    private CardinalArc? arc;
    private CardinalArc? secondArc;
    private bool IsContour => source == "contour-path";
    public long ScratchBytes => commands.Capacity * 16L + points.Capacity * 64L;

    public bool VisitLinearContour(long x, long y, Action<decimal, decimal> visit)
    {
        originX = x; originY = y;
        if (!Curve(null, false, out _, out _) || points.Count < 3) { return false; }
        // A wrap contour bounds an area. Its final edge can be implicit.
        var end = commands[^1].Command == DrawingPathCommand.Close ? commands.Count - 1 : commands.Count;
        // A second move requires another ring. Connecting it would add wrap geometry.
        for (var index = 1; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (commands[index].Command != DrawingPathCommand.Line) { return false; }
        }
        VisitPoints(visit);
        return true;
    }

    public bool VisitOpenPath(DrawingPathCommand? segment, Action<decimal, decimal> visit)
    {
        if (!Curve(segment, false, out _, out _) || commands.Count < 2) { return false; }
        for (var index = 1; index < commands.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var command = commands[index].Command;
            if (command is DrawingPathCommand.Move or DrawingPathCommand.Close || segment is { } expected && command != expected)
            { return false; }
        }
        VisitPoints(visit);
        return true;
    }

    private void VisitPoints(Action<decimal, decimal> visit)
    {
        foreach (var point in points)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            visit(Value(point.X), Value(point.Y));
        }
    }

    public DrawingPathGeometry? Read(string box, bool allowArc)
    {
        var bounds = OdfDrawingCoordinates.ViewBox(box, context);
        originX = bounds.X; originY = bounds.Y;
        bool fill, mixed;
        if (source == "path") { if (!Curve(null, allowArc, out fill, out mixed)) { return null; } }
        else { Vertices(); fill = source == "polygon"; mixed = false; }
        if (arc is not null && !TightArcViewport(bounds.Width, bounds.Height))
        { context.Unsupported(UnsupportedArc); return null; }
        if (bounds.Width == 0 || bounds.Height == 0)
        { context.Unsupported("A drawing path with a zero-size view box has no qualified native mapping and is omitted."); return null; }
        return BuildGeometry(bounds.Width, bounds.Height, 0, 0, fill, mixed);
    }

    // The connector route is already parsed and validated as one open subpath.
    public ConnectorFreeform? ConnectorFreeform(bool baselineRelative, ConnectorTranslation? translation)
    {
        var left = Value(points[0].X); var right = left;
        var top = Value(points[0].Y); var bottom = top;
        foreach (var point in points)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var x = Value(point.X); var y = Value(point.Y);
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        if (left == right && top == bottom) { return null; }
        // Word clamps the top of an inline drawing at the text baseline when
        // lowered. Include the baseline in the viewport for a route below it.
        if (baselineRelative) { top = Math.Min(0, top); }
        // A control-point box keeps the full path in its viewport, including overshoot.
        var x0 = (long)decimal.Floor(left); var y0 = (long)decimal.Floor(top);
        var x1 = (long)decimal.Ceiling(right);
        var height = (long)decimal.Ceiling(bottom) - y0;
        const long emus = DrawingConnectorRoute.EmusPerPathUnit;
        var shift = translation.GetValueOrDefault();
        if (shift.Edges is { } edges)
        {
            // Word fits the square wrap box on the page. The signed local
            // path retains overhangs outside that box at their authored scale.
            var insideLeft = Math.Max(x0, (long)decimal.Ceiling((edges.Left - shift.X) / (decimal)emus));
            var insideRight = Math.Min(x1, (long)decimal.Floor((edges.Right - shift.X) / (decimal)emus));
            if (insideLeft < insideRight) { x0 = insideLeft; x1 = insideRight; }
        }
        var width = x1 - x0;
        return new(OdfDrawingLength.Round(x0 * (decimal)emus + shift.X, true, context),
            OdfDrawingLength.Round(y0 * (decimal)emus + shift.Y, true, context),
            OdfDrawingLength.Round(width * (decimal)emus, false, context),
            OdfDrawingLength.Round(height * (decimal)emus, false, context),
            BuildGeometry(Math.Max(1, width), Math.Max(1, height), x0, y0, false, false)) { BaselineRelative = baselineRelative };
    }

    private static decimal Value(Number value) => (decimal)value.Value / value.Denominator;

    private DrawingPathGeometry BuildGeometry(long boxWidth, long boxHeight, long left, long top, bool fill, bool mixed)
    {
        var width = (Int128)boxWidth * lattice; var height = (Int128)boxHeight * lattice;
        var xOffset = (Int128)left * lattice; var yOffset = (Int128)top * lattice;
        Int128 divisor = 1;
        if (lattice != 1 || width > ViewportMaximum || height > ViewportMaximum)
        {
            divisor = Gcd(width, height);
            if (arc is { } first) { IncludeRadii(first); }
            if (secondArc is { } second) { IncludeRadii(second); }
            foreach (var point in points)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                divisor = Gcd(divisor, Scaled(point.X) - xOffset); divisor = Gcd(divisor, Scaled(point.Y) - yOffset);
            }
        }
        width /= divisor; height /= divisor;
        if (width > ViewportMaximum || height > ViewportMaximum) { Limit(); }
        Admit(commands.Capacity, points.Capacity, checked(commands.Count * 8L + points.Count * 16L
            + DrawingPathArc.RetainedBytes * (secondArc is not null ? 2 : arc is not null ? 1 : 0)));
        var result = new DrawingPathPoint[points.Count]; var operations = commands.ToArray();
        for (var index = 0; index < result.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); result[index] = Convert(points[index]);
        }
        return new((long)width, (long)height, fill, mixed, operations, result)
        {
            Arc = arc is { } firstArc ? ConvertArc(firstArc) : null,
            SecondArc = secondArc is { } nextArc ? ConvertArc(nextArc) : null
        };

        Int128 Scaled(Number value) => value.Value * (lattice / value.Denominator);
        void IncludeRadii(CardinalArc cardinal)
        {
            divisor = Gcd(divisor, Scaled(cardinal.Radii.X));
            divisor = Gcd(divisor, Scaled(cardinal.Radii.Y));
        }
        DrawingPathArc ConvertArc(CardinalArc cardinal)
            => new(CheckedCoordinate(Scaled(cardinal.Radii.X) / divisor), CheckedCoordinate(Scaled(cardinal.Radii.Y) / divisor),
                cardinal.StartQuarter * QuarterTurn, cardinal.SweepQuarters * QuarterTurn);
        DrawingPathPoint Convert(Point point) => new(CheckedCoordinate((Scaled(point.X) - xOffset) / divisor),
            CheckedCoordinate((Scaled(point.Y) - yOffset) / divisor));
        long CheckedCoordinate(Int128 value)
        {
            if (value < Minimum || value > Maximum) { Limit(); }
            return (long)value;
        }
    }

    private void Vertices()
    {
        var remaining = data.AsSpan().Trim(Whitespace);
        while (!remaining.IsEmpty)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); var pair = OdfDrawingCoordinates.Take(ref remaining); var comma = pair.IndexOf(',');
            if (comma < 0) { context.Invalid("A drawing path point requires two comma-separated integer coordinates."); }
            var point = Local(new(new(Integer(pair[..comma]), 1), new(Integer(pair[(comma + 1)..]), 1)));
            Add(commands.Count == 0 ? DrawingPathCommand.Move : DrawingPathCommand.Line, point, default, default);
        }
        if (commands.Count == 0) { context.Invalid("A drawing path point sequence must not be empty."); }
        if (source == "polygon") { Add(DrawingPathCommand.Close, default, default, default); }
    }

    private bool Curve(DrawingPathCommand? openSegment, bool allowArc, out bool fill, out bool mixed)
    {
        Point current = default, start = default, control = default;
        var command = '\0'; var previous = DrawingPathCommand.Move; var closed = false; var active = false; var anyOpen = false; var anyClosed = false;
        while (true)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); Space();
            if (position == data.Length) { break; }
            if (char.IsAsciiLetter(data[position]))
            {
                command = data[position++]; separator = false;
                if (commands.Count == 0 && command is not ('M' or 'm')) { Invalid(); }
            }
            else if (command == '\0') { Invalid(); }
            var relative = command is >= 'a' and <= 'z'; var kind = char.ToUpperInvariant(command);
            if ((IsContour || source == "connector") && kind == 'A'
                || (IsContour || openSegment is not null) && kind is 'Q' or 'T'
                || (IsContour || openSegment == DrawingPathCommand.Line) && kind is 'C' or 'S')
            { fill = mixed = false; return false; }
            if (kind == 'A' && (!allowArc || secondArc is not null))
            {
                context.Unsupported(UnsupportedArc);
                fill = mixed = false; return false;
            }
            if (kind == 'Z')
            {
                if (!closed) { Add(DrawingPathCommand.Close, default, default, default); anyClosed = true; }
                current = start; closed = true; active = false; previous = DrawingPathCommand.Close; command = '\0'; continue;
            }
            if (kind is not ('M' or 'L' or 'H' or 'V' or 'C' or 'S' or 'Q' or 'T' or 'A')) { Invalid(); }
            if (kind != 'M' && closed)
            {
                // SVG starts a subpath at the previous start after close; Excel needs moveTo.
                Add(DrawingPathCommand.Move, Local(current), default, default); closed = false;
            }
            Point end;
            if (kind is 'M' or 'L')
            {
                end = Pair(relative, current);
                if (kind == 'M')
                {
                    if (active) { anyOpen = true; }
                    start = end; closed = false; command = relative ? 'l' : 'L';
                }
                previous = kind == 'M' ? DrawingPathCommand.Move : DrawingPathCommand.Line;
                Add(previous, Local(end), default, default);
            }
            else if (kind is 'H' or 'V')
            {
                var value = Scalar();
                end = kind == 'H' ? current with { X = relative ? Plus(current.X, value) : Exact(value) }
                    : current with { Y = relative ? Plus(current.Y, value) : Exact(value) };
                Add(DrawingPathCommand.Line, Local(end), default, default); previous = DrawingPathCommand.Line;
            }
            else if (kind == 'A')
            {
                if (!ReadArc(current, relative, out end))
                { context.Unsupported(UnsupportedArc); fill = mixed = false; return false; }
                Add(DrawingPathCommand.Arc, default, default, default); previous = DrawingPathCommand.Arc;
            }
            else if (kind is 'C' or 'S')
            {
                var first = kind == 'C' ? Pair(relative, current) : previous == DrawingPathCommand.Cubic ? Reflect(current, control) : current;
                var second = Pair(relative, current); end = Pair(relative, current);
                Add(DrawingPathCommand.Cubic, Local(first), Local(second), Local(end)); control = second; previous = DrawingPathCommand.Cubic;
            }
            else
            {
                var first = kind == 'Q' ? Pair(relative, current) : previous == DrawingPathCommand.Quadratic ? Reflect(current, control) : current;
                end = Pair(relative, current); Add(DrawingPathCommand.Quadratic, Local(first), Local(end), default); control = first; previous = DrawingPathCommand.Quadratic;
            }
            current = end; active = kind != 'M';
        }
        if (active) { anyOpen = true; }
        fill = !anyOpen && anyClosed; mixed = anyOpen && anyClosed;
        if (commands.Count != 0) { return true; }
        if (!IsContour) { context.Unsupported("An empty drawing path has no qualified native mapping; the whole shape is omitted."); }
        return false;
    }

    private bool ReadArc(Point current, bool relative, out Point end)
    {
        var rx = Scalar(); var ry = Scalar(); var rotation = Scalar();
        var large = Flag(true); var clockwise = Flag(false);
        end = Pair(relative, current);
        if (rotation.Value != 0 || rx.Value <= 0 || ry.Value <= 0) { return false; }

        var radii = new Point(Exact(rx), Exact(ry));
        var start = Local(current); var finish = Local(end);
        var deltaX = Difference(finish.X, start.X); var deltaY = Difference(finish.Y, start.Y);
        var size = large ? 3 : 1;
        var direction = clockwise ? 1 : -1;
        for (var quarter = 0; quarter < 4; quarter++)
        {
            var from = Offset(radii, quarter);
            // Both size flags describe the same directed sweep for diametrically opposed endpoints.
            if (Match(size) || Match(2)) { return true; }

            bool Match(int steps)
            {
                var sweep = steps * direction;
                var to = Offset(radii, quarter + sweep);
                if (Difference(to.X, from.X) != deltaX || Difference(to.Y, from.Y) != deltaY) { return false; }
                Include(radii.X.Denominator); Include(radii.Y.Denominator);
                var match = new CardinalArc(start, radii, quarter, sweep);
                if (arc is null) { arc = match; }
                else { secondArc = match; }
                return true;
            }
        }
        return false;
    }

    private bool TightArcViewport(long width, long height)
    {
        for (var index = 1; index < commands.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (commands[index].Command is not (DrawingPathCommand.Line or DrawingPathCommand.Arc or DrawingPathCommand.Close)) { return false; }
        }
        var edges = 0;
        foreach (var point in points)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!IncludePoint(point)) { return false; }
        }
        if (arc is { } first && !IncludeArc(first) || secondArc is { } second && !IncludeArc(second)) { return false; }
        return edges == 15;

        bool IncludeArc(CardinalArc cardinal)
        {
            // A cardinal arc reaches all its extrema at the visited quarter-turn boundaries.
            var from = Offset(cardinal.Radii, cardinal.StartQuarter);
            var center = new Point(Difference(cardinal.Start.X, from.X), Difference(cardinal.Start.Y, from.Y));
            var direction = Math.Sign(cardinal.SweepQuarters);
            for (var step = 1; step <= Math.Abs(cardinal.SweepQuarters); step++)
            {
                var offset = Offset(cardinal.Radii, cardinal.StartQuarter + step * direction);
                if (!IncludePoint(new(Sum(center.X, offset.X), Sum(center.Y, offset.Y)))) { return false; }
            }
            return true;
        }

        bool IncludePoint(Point point)
        {
            var x = point.X.Value; var y = point.Y.Value;
            var right = (Int128)width * point.X.Denominator; var bottom = (Int128)height * point.Y.Denominator;
            if (x < 0 || y < 0 || x > right || y > bottom) { return false; }
            if (x == 0) { edges |= 1; }
            if (y == 0) { edges |= 2; }
            if (x == right) { edges |= 4; }
            if (y == bottom) { edges |= 8; }
            return true;
        }
    }

    private static Point Offset(Point radii, int quarter)
    {
        var zero = new Number(0, 1);
        return (quarter & 3) switch
        {
            0 => new(radii.X, zero), 1 => new(zero, radii.Y),
            2 => new(Negate(radii.X), zero), _ => new(zero, Negate(radii.Y))
        };
    }

    private bool Flag(bool requireSeparator)
    {
        var start = position; Space();
        if (position < data.Length && data[position] == ',') { position++; Space(); }
        else if (requireSeparator && start == position) { Invalid(); }
        if (position == data.Length || data[position] is not ('0' or '1')) { Invalid(); }
        return data[position++] == '1';
    }

    private Point Pair(bool relative, Point current)
    {
        var x = Scalar(); var y = Scalar();
        return relative ? new(Plus(current.X, x), Plus(current.Y, y)) : new(Exact(x), Exact(y));
    }
    private Point Local(Point point)
    {
        var x = Sum(point.X, new(-(Int128)originX, 1)); var y = Sum(point.Y, new(-(Int128)originY, 1));
        var minimum = IsContour ? long.MinValue : Minimum;
        var maximum = IsContour ? long.MaxValue : Maximum;
        if (x.Value < (Int128)minimum * x.Denominator || x.Value > (Int128)maximum * x.Denominator
            || y.Value < (Int128)minimum * y.Denominator || y.Value > (Int128)maximum * y.Denominator) { Limit(); }
        return new(x, y);
    }
    private Point Reflect(Point current, Point control) => new(Sum(Sum(current.X, current.X), new(-control.X.Value, control.X.Denominator)), Sum(Sum(current.Y, current.Y), new(-control.Y.Value, control.Y.Denominator)));
    private Number Sum(Number left, Number right) => Plus(left, new((BigInteger)right.Value, right.Denominator));
    private Number Difference(Number left, Number right) => Sum(left, Negate(right));
    private static Number Negate(Number number) => new(-number.Value, number.Denominator);
    private Number Plus(Number left, Fraction right)
        => Exact(new((BigInteger)left.Value * right.Denominator + right.Value * left.Denominator, left.Denominator * right.Denominator));
    private Number Exact(Fraction value)
    {
        var divisor = BigInteger.GreatestCommonDivisor(value.Value, value.Denominator);
        var denominator = value.Denominator / divisor; var numerator = value.Value / divisor;
        if (denominator > ViewportMaximum || numerator < Int128.MinValue || numerator > Int128.MaxValue) { Limit(); }
        return new((Int128)numerator, (long)denominator);
    }

    private Fraction Scalar()
    {
        Space();
        if (position < data.Length && data[position] == ',')
        {
            if (!separator) { Invalid(); }
            position++; Space();
        }
        var negative = false;
        if (position < data.Length && data[position] is '+' or '-') { negative = data[position++] == '-'; }
        var start = position; var digits = 0; var first = -1; var last = -1; var fraction = 0;
        Scan(false);
        if (position < data.Length && data[position] == '.') { position++; Scan(true); }
        if (digits == 0) { Invalid(); }
        var end = position; long exponent = 0;
        if (position < data.Length && data[position] is 'e' or 'E')
        {
            position++; var sign = 1;
            if (position < data.Length && data[position] is '+' or '-') { if (data[position++] == '-') { sign = -1; } }
            var before = position;
            while (position < data.Length && char.IsAsciiDigit(data[position]))
            {
                if ((position & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                exponent = Math.Min(int.MaxValue + 32L, exponent * 10 + data[position++] - '0');
            }
            if (position == before) { Invalid(); }
            exponent *= sign;
        }
        separator = true;
        if (first < 0) { return new(BigInteger.Zero, BigInteger.One); }
        var precision = fraction - exponent - (digits - 1 - last); var significant = last - first + 1;
        // After decimal trailing zeros are removed, a larger precision needs at least
        // 2^31 units. Neither a native viewport lattice nor a difference of admitted
        // coordinates can carry that power of two (or the larger power of five).
        if (precision > 30 || significant - precision > 20 || significant > 50) { Limit(); }
        BigInteger value = 0; var ordinal = 0;
        for (var index = start; index < end; index++)
        {
            if ((index & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            if (data[index] == '.') { continue; }
            if (ordinal >= first && ordinal <= last) { value = value * 10 + data[index] - '0'; }
            ordinal++;
        }
        if (precision < 0) { value *= BigInteger.Pow(10, (int)-precision); precision = 0; }
        return new(negative ? -value : value, BigInteger.Pow(10, (int)precision));

        void Scan(bool fractional)
        {
            while (position < data.Length && char.IsAsciiDigit(data[position]))
            {
                if ((position & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                if (data[position] != '0') { if (first < 0) { first = digits; } last = digits; }
                digits++; if (fractional) { fraction++; } position++;
            }
        }
    }

    private void Add(DrawingPathCommand command, Point first, Point second, Point third)
    {
        if (commands.Count == commands.Capacity)
        {
            var capacity = commands.Capacity == 0 ? 4 : checked(commands.Capacity * 2);
            Admit(capacity, points.Capacity, commands.Capacity * 16L); commands.Capacity = capacity;
        }
        var count = DrawingPathSegment.CountPoints(command);
        if (points.Capacity - points.Count < count)
        {
            var capacity = Math.Max(points.Capacity == 0 ? 4 : checked(points.Capacity * 2), checked(points.Count + count));
            Admit(commands.Capacity, capacity, points.Capacity * 64L); points.Capacity = capacity;
        }
        commands.Add(new(command, points.Count));
        for (var index = 0; index < count; index++)
        {
            var point = index == 0 ? first : index == 1 ? second : third;
            if (!IsContour) { Include(point.X.Denominator); Include(point.Y.Denominator); }
            points.Add(point);
        }
    }
    private void Include(long denominator)
    {
        var common = (Int128)lattice / Gcd(lattice, denominator) * denominator;
        if (common > ViewportMaximum) { Limit(); }
        lattice = (long)common;
    }
    private void Admit(int commandCapacity, int pointCapacity, long overlap)
        => context.Grow(memory, checked(65536 + retainedBytes + commandCapacity * 16L + pointCapacity * 64L + overlap));
    private long Integer(ReadOnlySpan<char> text) => OdfDrawingCoordinates.Integer(text, "A drawing path integer is malformed.",
        "A drawing path coordinate or decimal precision exceeds the native range.", context);
    private void Space()
    {
        while (position < data.Length && Whitespace.Contains(data[position]))
        { if ((position & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); } position++; }
    }
    private static Int128 Gcd(Int128 left, Int128 right)
    { if (right < 0) { right = -right; } while (right != 0) { (left, right) = (right, left % right); } return left; }
    private void Invalid() => context.Invalid("The SVG path command or coordinate sequence is malformed.");
    private void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A drawing path coordinate or decimal precision exceeds the native range.");
}
