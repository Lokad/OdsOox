using System.Globalization;

namespace Lokad.OdsOox;

internal readonly record struct FramePictureAnchor(int X, int Y, string Horizontal, string Vertical);

internal readonly record struct OdtDrawingLayout(GraphicFormat Format, string Horizontal, string Vertical, int Baseline)
{
    public static bool UsesContour(string anchor, GraphicFormat format)
        => anchor != "as-char" && format.WrapContour == true && format.Wrap is not ("none" or "run-through");

    public static int? ReadPhysicalPage(string? value, ConversionContext context)
    {
        if (value is null) { return null; }
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0 || digits.IndexOfAnyExcept('0') < 0)
        { context.Invalid("The physical anchor page must be a positive integer."); }
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var page) ? page : null;
    }

    public static FramePictureAnchor? BackgroundPictureAnchor(string anchor, GraphicFormat format, WordParagraphFormat paragraph, int? x, int? y)
    {
        if (anchor != "paragraph" || format.Horizontal != "from-left" || format.Vertical != "from-top"
            || x is not { } left || y is not { } top) { return null; }
        var horizontal = HorizontalReference(anchor, format, paragraph);
        var vertical = VerticalReference(anchor, format);
        return horizontal is not null && vertical is not null ? new(left, top, horizontal, vertical) : null;
    }

    public static OdtDrawingLayout Resolve(string anchor, GraphicFormat format, WordParagraphFormat paragraph, int height, int y, string subject, ConversionContext context)
    {
        var baseline = 0;
        var horizontalRelative = "margin";
        var verticalRelative = "paragraph";
        if (anchor == "as-char")
        {
            if ((format.Left ?? 0) != 0 || (format.Right ?? 0) != 0 || (format.Top ?? 0) != 0 || (format.Bottom ?? 0) != 0)
            { context.Unsupported($"Inline {subject} margins have no qualified advance mapping and are omitted."); }
            if (format.VerticalRelative is not (null or "baseline"))
            { context.Unsupported($"This inline {subject} vertical reference has no qualified mapping; the baseline is used."); }
            var shift = format.Vertical switch
            {
                null or "bottom" => 0L, "top" or "below" => -(long)height,
                "middle" => -(long)height / 2, "from-top" => -(long)y - height,
                _ => UnsupportedShift()
            };
            baseline = (int)decimal.Round(shift / 6350m, 0, MidpointRounding.AwayFromZero);
            baseline = DocxWriter.ValidateBaseline(baseline, context);
        }
        else
        {
            horizontalRelative = HorizontalReference(anchor, format, paragraph) ?? UnsupportedReference("horizontal", "margin");
            verticalRelative = VerticalReference(anchor, format) ?? UnsupportedReference("vertical", "paragraph");
            if (format.Horizontal is not (null or "from-left" or "left" or "right" or "center" or "inside" or "outside"))
            { context.Unsupported($"This horizontal {subject} alignment uses its physical offset in lossy mode."); format = format with { Horizontal = "from-left" }; }
            if (format.Vertical is not (null or "from-top" or "top" or "bottom" or "middle"))
            { context.Unsupported($"This vertical {subject} alignment uses its physical offset in lossy mode."); format = format with { Vertical = "from-top" }; }
            if (format.Wrap is not (null or "none" or "parallel" or "left" or "right" or "biggest" or "run-through"))
            { context.Unsupported($"This {subject} wrapping behavior uses square wrapping in lossy mode."); format = format with { Wrap = "parallel" }; }
        }
        return new(format, horizontalRelative, verticalRelative, baseline);

        long UnsupportedShift() { context.Unsupported($"This inline {subject} vertical alignment uses the baseline in lossy mode."); return 0; }
        string UnsupportedReference(string axis, string fallback) { context.Unsupported($"This {subject} {axis} reference area has no qualified mapping; a native default is used."); return fallback; }
    }

    private static string? HorizontalReference(string anchor, GraphicFormat format, WordParagraphFormat paragraph) => format.HorizontalRelative switch
    {
        null => anchor == "page" ? "page" : anchor == "char" ? "character" : "margin",
        "page" => "page", "page-content" => "margin", "paragraph" => "column", "char" => "character",
        "paragraph-content" when (paragraph.Left ?? 0) == 0 && (paragraph.Right ?? 0) == 0 => "column",
        _ => null
    };

    private static string? VerticalReference(string anchor, GraphicFormat format) => format.VerticalRelative switch
    {
        null => anchor == "page" ? "page" : "paragraph", "page" => "page", "page-content" => "margin",
        "paragraph" => "paragraph", _ => null
    };
}
