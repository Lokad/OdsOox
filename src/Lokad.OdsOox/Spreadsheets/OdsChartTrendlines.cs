using System.Globalization;

namespace Lokad.OdsOox;

internal enum ChartTrendlineKind { None, Linear, Polynomial, Logarithmic, Exponential, Power, MovingAverage }

internal readonly record struct ChartTrendline(ChartTrendlineKind Kind, string? Name, int? Order, int? Period,
    double? Intercept, double? Forward, double? Backward, bool ShowEquation, bool ShowRSquared)
{
    public ChartStroke Stroke { get; init; }
}

internal sealed partial class OdsChartReader
{
    private enum MovingAveragePlacement { Prior, Central, AveragedAbscissa }

    private readonly record struct RegressionStyle(ChartTrendlineKind Kind, string? Name, int? Order, int? Period,
        MovingAveragePlacement Placement, bool ForceIntercept, double? Intercept, double? Forward, double? Backward);

    private RegressionStyle ReadRegressionStyle(XmlPart xml)
    {
        var reader = xml.Reader;
        var type = reader.GetAttribute("regression-type", Chart)?.Trim() switch
        {
            null or "none" => ChartTrendlineKind.None,
            "linear" => ChartTrendlineKind.Linear,
            "polynomial" => ChartTrendlineKind.Polynomial,
            "logarithmic" => ChartTrendlineKind.Logarithmic,
            "exponential" => ChartTrendlineKind.Exponential,
            "power" => ChartTrendlineKind.Power,
            "moving-average" => ChartTrendlineKind.MovingAverage,
            _ => InvalidTrendlineKind()
        };
        var position = reader.GetAttribute("regression-moving-type", Chart)?.Trim() switch
        {
            null or "prior" => MovingAveragePlacement.Prior,
            "central" => MovingAveragePlacement.Central,
            "averaged-abscissa" => MovingAveragePlacement.AveragedAbscissa,
            _ => InvalidMovingAveragePlacement()
        };
        var name = reader.GetAttribute("regression-name", Chart);
        return new(type, name is { Length: > 0 } ? name : null, Integer("regression-max-degree"), Integer("regression-period"),
            position, ReadChartBoolean(xml, "regression-force-intercept") == true, ReadChartDouble(xml, Chart, "regression-intercept-value"),
            ReadChartDouble(xml, Loext, "regression-extrapolate-forward"), ReadChartDouble(xml, Loext, "regression-extrapolate-backward"));

        ChartTrendlineKind InvalidTrendlineKind()
        {
            context.Invalid("The chart regression-type property requires an ODF regression type.");
            return default;
        }

        MovingAveragePlacement InvalidMovingAveragePlacement()
        {
            context.Invalid("The chart regression-moving-type property requires prior, central or averaged-abscissa.");
            return default;
        }

        int? Integer(string name)
        {
            if (reader.GetAttribute(name, Chart) is not { } source) { return null; }
            context.CancellationToken.ThrowIfCancellationRequested();
            var digits = source.AsSpan().Trim(" \t\r\n");
            if (digits.StartsWith("+")) { digits = digits[1..]; }
            digits = digits.TrimStart('0');
            if (digits.IsEmpty || digits is "1" || digits.IndexOfAnyExceptInRange('0', '9') >= 0)
            { context.Invalid("The chart " + name + " property requires an integer of at least two."); }
            // Keep valid but oversized values distinct from absent values and reject them when used.
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : int.MaxValue;
        }
    }

    private double? ReadChartDouble(XmlPart xml, string ns, string name)
    {
        if (xml.Reader.GetAttribute(name, ns) is not { } source) { return null; }
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!OdfLexical.TryDouble(source.AsSpan().Trim(" \t\r\n"), out var value))
        { context.Invalid("The chart " + name + " property requires an XML double."); }
        return value;
    }

    private bool? ReadChartBoolean(XmlPart xml, string name)
    {
        if (xml.Reader.GetAttribute(name, Chart) is not { } value) { return null; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var result))
        { context.Invalid("The chart " + name + " property requires an XML Boolean."); }
        return result;
    }

    private async Task<ChartTrendline?> ReadTrendlineAsync(XmlPart xml, ChartStyle? style, bool allowed, bool scatter, int points)
    {
        var fit = style?.Regression ?? default;
        var equationSeen = false;
        var (showEquation, showRSquared) = (false, false);
        xml.CheckAttributes((Chart, "style-name"));
        await ChildrenAsync(xml, async () =>
        {
            if (!xml.Is(Chart, "equation"))
            { await OmitAsync(xml, "This chart trendline feature is omitted.").ConfigureAwait(false); return; }
            Once(ref equationSeen);
            var automatic = ReadChartBoolean(xml, "automatic-content") != false;
            showEquation = ReadChartBoolean(xml, "display-equation") ?? true;
            showRSquared = ReadChartBoolean(xml, "display-r-square") ?? false;
            xml.CheckAttributes((Chart, "automatic-content"), (Chart, "display-equation"), (Chart, "display-r-square"));
            var paragraph = false;
            await ChildrenAsync(xml, async () =>
            {
                if (!xml.Is(OdfPackage.Text, "p"))
                { await OmitAsync(xml, "This chart trendline equation content is omitted.").ConfigureAwait(false); return; }
                Once(ref paragraph);
                if (!automatic)
                {
                    xml.Unsupported("A custom chart trendline equation caption has no qualified mapping. The caption is omitted.");
                    (showEquation, showRSquared) = (false, false);
                }
                // With automatic content the paragraph is a saved result. The native label recalculates.
                await xml.SkipElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (fit.Kind == ChartTrendlineKind.None)
        {
            if (fit != default || equationSeen || style?.Graphic.Stroke is { } stroke && stroke != default)
            { xml.Unsupported("A chart regression curve needs a local active type to retain its settings. The curve is omitted."); }
            return null;
        }
        if (!allowed)
        {
            xml.Unsupported("Chart trendlines require an unstacked Cartesian plot. The curve is omitted.");
            return null;
        }
        var order = fit.Kind == ChartTrendlineKind.Polynomial ? fit.Order ?? 2 : (int?)null;
        if (order is > 6)
        {
            xml.Unsupported("A native polynomial trendline supports degrees two through six. The curve is omitted.");
            return null;
        }
        var period = fit.Kind == ChartTrendlineKind.MovingAverage ? fit.Period ?? 2 : (int?)null;
        if (period is { } window)
        {
            if (window > 255 || window >= points)
            {
                xml.Unsupported("A native moving-average period must be within 255 and smaller than the series. The curve is omitted.");
                return null;
            }
            if (fit.Placement != MovingAveragePlacement.Prior)
            { xml.Unsupported("This moving-average placement has no native selector. The preceding window placement is used."); }
            if (showEquation || showRSquared)
            {
                xml.Unsupported("A native moving-average trendline cannot show an equation or R-squared caption.");
                (showEquation, showRSquared) = (false, false);
            }
        }
        double? intercept = null;
        if (fit.ForceIntercept && fit.Kind is ChartTrendlineKind.Linear or ChartTrendlineKind.Polynomial or ChartTrendlineKind.Exponential)
        {
            intercept = fit.Intercept ?? (fit.Kind == ChartTrendlineKind.Exponential ? 1 : 0);
            if (!double.IsFinite(intercept.Value))
            {
                xml.Unsupported("A native trendline intercept must be finite. The curve uses an automatic intercept.");
                intercept = null;
            }
        }
        return new(fit.Kind, fit.Name, order, period, intercept, Forecast(fit.Forward), Forecast(fit.Backward), showEquation, showRSquared);

        double? Forecast(double? distance)
        {
            if (distance is null or 0) { return null; }
            if (scatter && period is null && double.IsFinite(distance.Value) && distance.Value > 0) { return distance; }
            xml.Unsupported("Trendline extrapolation requires a finite nonnegative distance on an XY regression. This distance is omitted.");
            return null;
        }
    }
}
