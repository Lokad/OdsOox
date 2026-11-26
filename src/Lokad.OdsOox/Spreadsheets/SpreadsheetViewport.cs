using System.Globalization;

namespace Lokad.OdsOox;

internal readonly record struct ViewportRange(int FirstColumn, int FirstRow, int LastColumn, int LastRow);

// Calc's embedded-object rectangle uses hundredths of a millimetre. Resolve its
// boundaries against streamed source geometry; never retain processed rows.
internal sealed class SpreadsheetViewport(ConversionContext context)
{
    private const string Config = OdfSettings.Config;
    private int seen, left, top, width, height;
    private Axis? horizontal, vertical;
    private double? defaultWidth;
    private Projection projection;
    private ViewportRange projectedRange;
    public ViewportRange? Range { get; private set; }
    public bool HasArea => width != 0 && height != 0;

    public static bool IsProperty(string? name) => name is "VisibleAreaLeft" or "VisibleAreaTop" or "VisibleAreaWidth" or "VisibleAreaHeight";

    public async Task ReadAsync(XmlPart xml, IMemoryBudget budget)
    {
        var name = xml.Reader.GetAttribute("name", Config);
        var flag = name switch { "VisibleAreaLeft" => 1, "VisibleAreaTop" => 2, "VisibleAreaWidth" => 4, "VisibleAreaHeight" => 8, _ => 0 };
        if (flag == 0 || (seen & flag) != 0) { context.Invalid("An embedded viewport property is missing its name or duplicated."); }
        seen |= flag;
        if (xml.Reader.GetAttribute("type", Config) != "int") { context.Invalid("An embedded viewport coordinate requires the integer scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        using var text = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
        if (!int.TryParse(text.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        { context.Invalid("An embedded viewport coordinate is invalid for its integer scalar type."); }
        switch (flag)
        {
            case 1: left = value; break;
            case 2: top = value; break;
            case 4: width = value; break;
            case 8: height = value; break;
        }
    }

    public void Begin(SpreadsheetStyles styles, bool rightToLeft)
    {
        horizontal = vertical = null;
        var start = rightToLeft ? -(long)left - width : left;
        if (start < 0 || top < 0 || width < 0 || height < 0) { return; }
        defaultWidth = styles.Layout(StyleFamily.Column, null).Width;
        horizontal = new(start, start + width);
        vertical = new(top, (long)top + height);
    }

    public void Columns(IReadOnlyList<ColumnFormat> columns, int declaredColumns)
    {
        if (horizontal is not { } axis) { return; }
        var next = 1;
        foreach (var column in columns)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            axis.Add(column.First - next, defaultWidth, false);
            axis.Add(column.Last - column.First + 1, column.Width ?? defaultWidth, column.Hidden);
            next = column.Last + 1;
        }
        axis.Add(declaredColumns - next + 1, defaultWidth, false);
        axis.Add(SheetGeometry.MaxColumns - declaredColumns, null, false);
    }

    public void Rows(int count, bool hidden, double? points) => vertical?.Add(count, points, hidden);

    public void Complete(int rows)
    {
        if (horizontal is not { } x || vertical is not { } y) { projection = Projection.Invalid; return; }
        y.Add(SheetGeometry.MaxRows - rows, null, false);
        if (x.Unknown || y.Unknown) { projection = Projection.Unknown; return; }
        if (!x.Complete || !y.Complete) { projection = Projection.OutOfBounds; return; }
        projection = x.Exact && y.Exact ? Projection.Exact : Projection.Cropped;
        projectedRange = new(x.First + 1, y.First + 1, x.Last, y.Last);
    }

    public void Apply()
    {
        var part = context.Part;
        context.Part = "settings.xml";
        try
        {
            switch (projection)
            {
                case Projection.Invalid:
                    context.Unsupported("The embedded viewport lies outside the sheet's coordinate space or has negative dimensions; its range is omitted.");
                    return;
                case Projection.Unknown:
                    context.Unsupported("The embedded viewport needs source column widths and cached row heights; its range is omitted where physical geometry is unspecified.");
                    return;
                case Projection.OutOfBounds:
                    context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                        "The embedded viewport exceeds the XLSX worksheet bounds.");
                    return;
                case Projection.Cropped:
                    context.Unsupported("A partial-cell embedded viewport cannot retain its crop in XLSX; its boundaries are snapped to whole cells.");
                    break;
            }
            Range = projectedRange;
        }
        finally { context.Part = part; }
    }

    private enum Projection { Invalid, Unknown, OutOfBounds, Cropped, Exact }

    private sealed class Axis(long startMm, long endMm)
    {
        private readonly long start = (startMm * 72 + 63) / 127;
        private readonly long end = (endMm * 72 + 63) / 127;
        private long offset, firstOffset;
        private int next;
        private bool firstFound;
        public int First { get; private set; }
        public int Last { get; private set; }
        public bool Complete { get; private set; }
        public bool Unknown { get; private set; }
        public bool Exact { get; private set; } = true;

        public void Add(int count, double? points, bool hidden)
        {
            if (count == 0 || Complete || Unknown) { return; }
            if (!hidden && points is null) { Unknown = true; return; }
            var step = hidden ? 0 : (long)Math.Round((points ?? 0) * 20, MidpointRounding.AwayFromZero);
            var limit = checked(offset + count * step);
            if (!firstFound && start <= limit)
            {
                var boundary = step == 0 ? 0 : Math.Clamp((start - offset + (step - 1) / 2) / step, 0, count);
                First = checked(next + (int)boundary); firstOffset = offset + boundary * step;
                Exact &= start == firstOffset; firstFound = true;
            }
            if (firstFound && step > 0 && end <= limit)
            {
                var boundary = Math.Max(First + 1L, next + Math.Clamp((end - offset + (step - 1) / 2) / step, 0, count));
                // A hidden prefix must still expose at least one visible cell.
                if (offset + (boundary - next) * step <= firstOffset) { boundary++; }
                if (boundary <= next + count)
                {
                    Last = (int)boundary; Complete = true;
                    Exact &= end == offset + (boundary - next) * step;
                }
            }
            next = checked(next + count); offset = limit;
        }
    }
}
