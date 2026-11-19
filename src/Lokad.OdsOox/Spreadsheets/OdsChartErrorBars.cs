namespace Lokad.OdsOox;

internal enum ChartErrorKind { None, Range, Fixed, Percentage, StandardDeviation, StandardError, Variance, Margin }

internal sealed record ChartErrorBar(ChartErrorKind Kind, bool Positive, bool Negative, double? Value,
    ChartRange? Plus, ChartRange? Minus, ChartStroke Stroke);

internal sealed partial class OdsChartReader
{
    private readonly record struct ErrorBarStyle(ChartErrorKind Kind, bool? Positive, bool? Negative,
        double? Upper, double? Lower, double? Percentage, double? Margin, string? Plus, string? Minus);

    private ErrorBarStyle ReadErrorBarStyle(XmlPart xml)
    {
        var reader = xml.Reader;
        var kind = reader.GetAttribute("error-category", Chart)?.Trim() switch
        {
            null or "none" => ChartErrorKind.None,
            "cell-range" => ChartErrorKind.Range,
            "constant" => ChartErrorKind.Fixed,
            "percentage" => ChartErrorKind.Percentage,
            "standard-deviation" => ChartErrorKind.StandardDeviation,
            "standard-error" => ChartErrorKind.StandardError,
            "variance" => ChartErrorKind.Variance,
            "error-margin" => ChartErrorKind.Margin,
            _ => InvalidCategory()
        };
        return new(kind, ReadChartBoolean(xml, "error-upper-indicator"), ReadChartBoolean(xml, "error-lower-indicator"),
            ReadChartDouble(xml, Chart, "error-upper-limit"), ReadChartDouble(xml, Chart, "error-lower-limit"),
            ReadChartDouble(xml, Chart, "error-percentage"), ReadChartDouble(xml, Chart, "error-margin"),
            reader.GetAttribute("error-upper-range", Chart), reader.GetAttribute("error-lower-range", Chart));

        ChartErrorKind InvalidCategory()
        {
            context.Invalid("The chart error-category property requires an ODF error indicator category.");
            return default;
        }
    }

    private ChartErrorBar? ResolveErrorBar(XmlPart xml, ChartStyle? style, string sheet, bool supportedAxis, int count, ChartStroke stroke)
    {
        if (style is null) { return null; }
        var definition = style.ErrorBar;
        if (definition.Kind == ChartErrorKind.None)
        {
            if (definition != default || stroke != default)
            { xml.Unsupported("A chart error indicator requires a local active category to retain its settings."); }
            return null;
        }
        var positive = definition.Positive != false;
        var negative = definition.Negative != false;
        if (!positive && !negative) { return null; }
        if (!supportedAxis)
        {
            xml.Unsupported("This plot or axis has no qualified error-bar mapping. The error bar is omitted.");
            return null;
        }

        double? value = null;
        ChartRange? plus = null, minus = null;
        switch (definition.Kind)
        {
            case ChartErrorKind.Range:
                if (positive) { plus = ErrorRange(definition.Plus, "positive"); }
                if (negative) { minus = ErrorRange(definition.Minus, "negative"); }
                positive = plus.HasValue;
                negative = minus.HasValue;
                if (!positive && !negative) { return null; }
                break;
            case ChartErrorKind.Fixed:
                if (positive && negative && definition.Upper != definition.Lower)
                {
                    xml.Unsupported("Different positive and negative fixed values have no qualified native error-bar mapping. The error bar is omitted.");
                    return null;
                }
                value = positive ? definition.Upper : definition.Lower;
                if (!ValidMagnitude(value)) { return null; }
                break;
            case ChartErrorKind.Percentage:
                value = definition.Percentage;
                if (!ValidMagnitude(value)) { return null; }
                break;
            case ChartErrorKind.StandardDeviation:
                xml.Unsupported("The native standard deviation error bar can use a different statistic. Native standard deviation is used.");
                value = 1;
                break;
            case ChartErrorKind.StandardError:
                xml.Unsupported("The native standard error bar can use a different statistic. Native standard error is used.");
                break;
            default:
                xml.Unsupported("Variance and maximum-value margin have no qualified native error-bar mapping. The error bar is omitted.");
                return null;
        }
        Admit(192);
        return new(definition.Kind, positive, negative, value, plus, minus, stroke);

        ChartRange? ErrorRange(string? address, string direction)
        {
            if (Range(address, sheet) is { } range && range.Count == count) { return range; }
            xml.Unsupported("The " + direction + " error bar requires a worksheet range matching the series axis. This direction is omitted.");
            return null;
        }

        bool ValidMagnitude(double? magnitude)
        {
            if (magnitude is >= 0 && double.IsFinite(magnitude.Value)) { return true; }
            xml.Unsupported("A fixed or percentage error bar requires a finite nonnegative magnitude. The error bar is omitted.");
            return false;
        }
    }
}
