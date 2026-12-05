using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct PrintStart(uint? Number);
internal sealed record PrintMeasure(double Inches, string Native);
internal sealed record PrintStoryArea(double? Height, double? Gap, bool? Automatic, bool CalcProducer)
{
    public PrintStoryArea Overlay(PrintStoryArea child) => new(child.Height ?? Height, child.Gap ?? Gap, child.Automatic ?? Automatic, CalcProducer);

    public double Reservation(double scale, double singleLinePoints)
    {
        var height = Height ?? 0;
        var gap = Gap ?? 0;
        // A fixed extent includes the gap and scales with the sheet. Calc also
        // measures the automatic minimum against the text height plus the gap.
        if (Automatic == false) { return height * scale; }
        // Calc opens a native print story dynamically when the initial body
        // margin includes its nominal line height.
        if (CalcProducer && Automatic == true && Height == 0 && gap == 0)
        { return singleLinePoints / 72; }
        return CalcProducer ? Math.Max(height, gap) : height + gap;
    }
}
internal sealed record PrintStories(string? Header, string? Footer, string? EvenHeader, string? EvenFooter, string? FirstHeader, string? FirstFooter)
{
    public bool HeaderDisabled { get; init; }
    public bool FooterDisabled { get; init; }
    public double HeaderSingleLinePoints { get; init; }
    public double FooterSingleLinePoints { get; init; }

    public bool ReservesHeader(PrintStoryArea? area) => !HeaderDisabled && area?.Height is not null
        || !string.IsNullOrEmpty(Header) || !string.IsNullOrEmpty(EvenHeader) || !string.IsNullOrEmpty(FirstHeader);
    public bool ReservesFooter(PrintStoryArea? area) => !FooterDisabled && area?.Height is not null
        || !string.IsNullOrEmpty(Footer) || !string.IsNullOrEmpty(EvenFooter) || !string.IsNullOrEmpty(FirstFooter);
}
internal sealed record PrintLayout
{
    public PrintMeasure? Width { get; init; }
    public PrintMeasure? Height { get; init; }
    public double? Left { get; init; }
    public double? Right { get; init; }
    public double? Top { get; init; }
    public double? Bottom { get; init; }
    public string? Orientation { get; init; }
    public string? Order { get; init; }
    public bool? RightToLeft { get; init; }
    public bool? CenterHorizontal { get; init; }
    public bool? CenterVertical { get; init; }
    public bool? Headings { get; init; }
    public bool? Grid { get; init; }
    public bool? Annotations { get; init; }
    public bool? Zeros { get; init; }
    public uint? Scale { get; init; }
    public uint? FitWidth { get; init; }
    public uint? FitHeight { get; init; }
    public bool FitTwoPages { get; init; }
    public PrintStart? Start { get; init; }
    public PrintStoryArea? Header { get; init; }
    public PrintStoryArea? Footer { get; init; }
    public PrintLayout Overlay(PrintLayout child) => new()
    {
        Width = child.Width ?? Width, Height = child.Height ?? Height,
        Left = child.Left ?? Left, Right = child.Right ?? Right, Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom,
        Orientation = child.Orientation ?? Orientation, Order = child.Order ?? Order,
        RightToLeft = child.RightToLeft ?? RightToLeft,
        CenterHorizontal = child.CenterHorizontal ?? CenterHorizontal, CenterVertical = child.CenterVertical ?? CenterVertical,
        Headings = child.Headings ?? Headings, Grid = child.Grid ?? Grid, Annotations = child.Annotations ?? Annotations, Zeros = child.Zeros ?? Zeros,
        Scale = child.Scale ?? (child.FitWidth is not null || child.FitHeight is not null ? null : Scale),
        FitWidth = child.FitWidth ?? (child.Scale is not null ? null : FitWidth),
        FitHeight = child.FitHeight ?? (child.Scale is not null ? null : FitHeight),
        FitTwoPages = child.FitTwoPages || (child.Scale is null && child.FitWidth is null && child.FitHeight is null && FitTwoPages),
        Start = child.Start ?? Start,
        Header = child.Header is null ? Header : Header?.Overlay(child.Header) ?? child.Header,
        Footer = child.Footer is null ? Footer : Footer?.Overlay(child.Footer) ?? child.Footer
    };
}

internal sealed record SheetPrintLayout(PrintLayout Layout, uint? Paper, string Orientation, PrintMeasure? CustomWidth, PrintMeasure? CustomHeight)
{
    public PrintStories? Stories { get; init; }
}

// Owns print definitions and resolved master-page settings, not worksheet contents.
internal sealed class SpreadsheetPrintStyles(IMemoryBudget budget, ConversionContext context, SpreadsheetStyles styles, bool calcProducer, string? documentTitle) : IDisposable
{
    private const string Style = OdsStyleReader.Style;
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly Dictionary<(bool Document, string Name), PrintLayout> layouts = [];
    private readonly Dictionary<string, (bool Document, string? Layout, PrintStories Stories)> masters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SheetPrintLayout> resolved = new(StringComparer.Ordinal);
    private PrintLayout? defaults;
    private SheetPrintLayout? defaultResolved;
    private string? firstMaster;
    private bool frozen;
    private long bytes;

    public async Task ReadLayoutAsync(XmlPart xml, bool document, bool isDefault)
    {
        Mutable(); var name = isDefault ? "" : Required(xml.Reader.GetAttribute("name", Style));
        if (xml.Reader.GetAttribute("page-usage", Style) is { } usage)
        {
            if (usage is not ("all" or "left" or "right" or "mirrored")) { context.Invalid("A page-usage value is invalid."); }
            if (usage != "all") { context.Unsupported("Alternating or side-specific spreadsheet pages have no native mapping; one page layout is retained."); }
        }
        if (isDefault) { xml.CheckAttributes(); } else { xml.CheckAttributes((Style, "name"), (Style, "page-usage")); }
        var patch = new PrintLayout(); var depth = xml.Reader.Depth; var seen = false;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "page-layout-properties") && xml.Reader.Depth == depth + 1)
                {
                    if (seen) { context.Invalid("Page layout properties are duplicated."); } seen = true;
                    using var scratch = context.Reserve(budget, AttributeBytes(xml.Reader));
                    patch = ReadProperties(xml); Retain((patch.Width?.Native.Length ?? 0) + (patch.Height?.Native.Length ?? 0));
                    await EmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(Style, "header-style") || xml.Is(Style, "footer-style"))
                {
                    var footer = xml.Is(Style, "footer-style");
                    if ((footer ? patch.Footer : patch.Header) is not null) { context.Invalid("A print header/footer layout is duplicated."); }
                    var area = await ReadAreaAsync(xml, footer).ConfigureAwait(false);
                    patch = footer ? patch with { Footer = area } : patch with { Header = area };
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { xml.Unsupported("This spreadsheet page-layout content has no mapping in this profile."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a page layout."); }
            }
        }
        Retain(name.Length);
        if (isDefault) { if (defaults is not null) { context.Invalid("The default page layout is duplicated."); } defaults = patch; }
        else if (!layouts.TryAdd((document, name), patch)) { context.Invalid("A page layout is duplicated in its declaring part."); }
    }

    public async Task ReadMasterAsync(XmlPart xml, bool document)
    {
        Mutable(); var name = Required(xml.Reader.GetAttribute("name", Style)); var layout = xml.Reader.GetAttribute("page-layout-name", Style);
        var next = xml.Reader.GetAttribute("next-style-name", Style);
        if (next is not null && next != name) { context.Unsupported("A spreadsheet master-page sequence cannot be represented by one native worksheet page setup."); }
        xml.CheckAttributes((Style, "name"), (Style, "display-name"), (Style, "page-layout-name"), (Style, "next-style-name"));
        Retain(name.Length + (layout?.Length ?? 0));
        if (masters.ContainsKey(name)) { context.Invalid("A spreadsheet master-page name is duplicated."); }
        firstMaster ??= name;
        (string? Text, bool Disabled, double SingleLinePoints) header = default, footer = default;
        (string? Text, bool Shared) evenHeader = default, evenFooter = default, firstHeader = default, firstFooter = default;
        if (!xml.Reader.IsEmptyElement)
        {
            var depth = xml.Reader.Depth; var seen = new HashSet<string>(StringComparer.Ordinal);
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == Style && xml.Reader.LocalName is "header" or "footer" or "header-left" or "footer-left" or "header-first" or "footer-first")
                {
                    var kind = xml.Reader.LocalName;
                    if (!seen.Add(kind)) { context.Invalid("A print header/footer variant is duplicated."); }
                    var empty = xml.Reader.IsEmptyElement;
                    Retain(255); // Admit the retained string before the reader copies its bounded builder.
                    var (text, display, singleLinePoints) = await new OdsPrintStoryReader(styles, budget, context, calcProducer, documentTitle).ReadAsync(xml, document).ConfigureAwait(false);
                    var shared = calcProducer && empty && !display;
                    switch (kind)
                    {
                        case "header": header = (text, !display, singleLinePoints); break;
                        case "footer": footer = (text, !display, singleLinePoints); break;
                        case "header-left": evenHeader = (text, shared); break;
                        case "footer-left": evenFooter = (text, shared); break;
                        case "header-first": firstHeader = (text, shared); break;
                        default: firstFooter = (text, shared); break;
                    }
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { xml.Unsupported("This spreadsheet master-page content has no mapping in this profile."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a master page."); }
            }
        }
        // Calc exports unused variants as empty display=false elements. XLSX can share
        // the ordinary stories only when both roles leave the paired variant inactive.
        var even = Dedicated(evenHeader) || Dedicated(evenFooter);
        var first = Dedicated(firstHeader) || Dedicated(firstFooter);
        var stories = new PrintStories(header.Text, footer.Text, even ? evenHeader.Text : null, even ? evenFooter.Text : null,
            first ? firstHeader.Text : null, first ? firstFooter.Text : null)
        {
            HeaderDisabled = header.Disabled, FooterDisabled = footer.Disabled,
            HeaderSingleLinePoints = header.SingleLinePoints, FooterSingleLinePoints = footer.SingleLinePoints
        };
        masters.Add(name, (document, layout, stories));

        static bool Dedicated((string? Text, bool Shared) story) => story.Text is not null && !story.Shared;
    }

    public void Freeze()
    {
        if (frozen) { return; } frozen = true;
        foreach (var (name, master) in masters)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); var patch = defaults ?? new();
            if (master.Layout is { } reference)
            {
                if (!layouts.TryGetValue((master.Document, reference), out var layout)) { context.Invalid("A master page references a missing page layout in its declaring part."); }
                patch = patch.Overlay(layout);
                if (calcProducer && defaults is null)
                {
                    // Calc uses 2 cm for omitted edges in its saved page layouts.
                    const double defaultMargin = 2.0 / 2.54;
                    patch = patch with { Left = patch.Left ?? defaultMargin, Right = patch.Right ?? defaultMargin,
                        Top = patch.Top ?? defaultMargin, Bottom = patch.Bottom ?? defaultMargin };
                }
            }
            var header = master.Stories.ReservesHeader(patch.Header);
            var footer = master.Stories.ReservesFooter(patch.Footer);
            if (header && patch.Header?.Automatic != false || footer && patch.Footer?.Automatic != false)
            { context.Unsupported("Automatic or minimum header/footer height has no dynamic native body-margin mapping; the declared minimum reservation is retained."); }
            if ((patch.FitWidth is not null || patch.FitHeight is not null)
                && (header && patch.Header is { Automatic: false, Height: > 0 } || footer && patch.Footer is { Automatic: false, Height: > 0 }))
            { context.Unsupported("Fit-to-page scaling changes fixed print header/footer reservation; the unscaled extent is retained."); }
            Retain(0); resolved.Add(name, Prepare(patch) with { Stories = master.Stories });
        }
        if (defaults is not null) { Retain(0); defaultResolved = Prepare(defaults); }
    }

    public SheetPrintLayout? Resolve(string? master, PrintStart? start)
    {
        var name = master ?? firstMaster; SheetPrintLayout? result = defaultResolved;
        if (name is not null && !resolved.TryGetValue(name, out result)) { context.Invalid("A table style references a missing master page."); }
        if (start is not null) { result ??= Prepare(new()); result = result with { Layout = result.Layout with { Start = start } }; }
        return result;
    }

    private SheetPrintLayout Prepare(PrintLayout layout)
    {
        var orientation = layout.Orientation ?? (layout.Width?.Inches > layout.Height?.Inches ? "landscape" : "portrait");
        var width = orientation == "landscape" ? layout.Height : layout.Width;
        var height = orientation == "landscape" ? layout.Width : layout.Height;
        if (width is null && height is null) { return new(layout, null, orientation, null, null); }
        if (width is not null && height is not null)
        {
            foreach (var (id, w, h) in Papers)
            { if (SameDimensions(width, height, w, h)) { return new(layout, id, orientation, null, null); } }
            if (calcProducer)
            {
                foreach (var (id, w, h) in CalcPaperAliases)
                { if (SameDimensions(width, height, w, h)) { return new(layout, id, orientation, null, null); } }
            }
        }
        context.Unsupported("Custom or incomplete paper measurements are retained as standard OOXML attributes, which Excel ignores; no printer-specific settings are fabricated.");
        return new(layout, null, orientation, width, height);

        static bool SameDimensions(PrintMeasure width, PrintMeasure height, double expectedWidth, double expectedHeight)
            => Math.Abs(width.Inches - expectedWidth) <= 1e-9 && Math.Abs(height.Inches - expectedHeight) <= 1e-9;
    }

    private async Task<PrintStoryArea> ReadAreaAsync(XmlPart xml, bool footer)
    {
        xml.CheckAttributes(); var depth = xml.Reader.Depth; var seen = false;
        double? height = null, gap = null; bool? automatic = null;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "header-footer-properties"))
                {
                    if (seen) { context.Invalid("Print header/footer properties are duplicated."); } seen = true;
                    using var scratch = context.Reserve(budget, AttributeBytes(xml.Reader));
                    var r = xml.Reader; var fixedHeight = false; var minimumHeight = false;
                    if (r.MoveToFirstAttribute())
                    {
                        do
                        {
                            var ns = r.NamespaceURI; var name = r.LocalName; var value = r.Value;
                            if (ns == "http://www.w3.org/2000/xmlns/") { continue; }
                            if (ns == "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" && name == "height")
                            { fixedHeight = true; automatic = false; height = Measure(value, false)?.Inches ?? 0; }
                            else if (ns == Fo && name == "min-height") { minimumHeight = true; automatic = true; height = Measure(value, false)?.Inches ?? 0; }
                            else if (ns == Fo && name == (footer ? "margin-top" : "margin-bottom")) { gap = Measure(value, false)?.Inches ?? 0; }
                            else if (ns == Style && name == "dynamic-spacing")
                            {
                                var flag = value.AsSpan().Trim();
                                if (flag.SequenceEqual("true") || flag.SequenceEqual("1")) { context.Unsupported("Dynamic print header/footer spacing has no native mapping; fixed spacing is retained."); }
                                else if (!flag.SequenceEqual("false") && !flag.SequenceEqual("0")) { context.Invalid("A dynamic-spacing boolean is invalid."); }
                            }
                            else if (ns == Fo && name == "background-color" && value == "transparent") { }
                            else if (ns == Fo && name is "margin-left" or "margin-right" or "margin-top" or "margin-bottom" or "padding" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom"
                                && (Measure(value, false)?.Inches ?? 0) == 0) { }
                            else { xml.Unsupported("This print header/footer geometry has no preservation mapping."); }
                        } while (r.MoveToNextAttribute()); r.MoveToElement();
                    }
                    if (fixedHeight && minimumHeight) { context.Invalid("Fixed and minimum header/footer heights are mutually exclusive."); }
                    await ReadAreaContentAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("This header/footer style content is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected print header/footer style text."); }
            }
        }
        return new(height, gap, automatic, calcProducer);
    }

    private async Task ReadAreaContentAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        var backgroundSeen = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Style, "background-image"))
            {
                if (backgroundSeen) { context.Invalid("A print header/footer background image is duplicated."); }
                backgroundSeen = true;
                await ReadBackgroundAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("This print header/footer property group has no preservation mapping and is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in print header/footer properties."); }
        }
    }

    private async Task ReadBackgroundAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        var warned = false;
        if (reader.MoveToFirstAttribute())
        {
            do
            {
                if (reader.NamespaceURI != "http://www.w3.org/2000/xmlns/") { Unsupported(); break; }
            } while (reader.MoveToNextAttribute());
            reader.MoveToElement();
        }
        if (reader.IsEmptyElement) { return; }
        var depth = reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return; }
            if (reader.NodeType == XmlNodeType.Element)
            {
                Unsupported();
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a print header/footer background image."); }
        }

        void Unsupported()
        {
            if (warned) { return; }
            context.Unsupported("Print header/footer background images or image controls have no preservation mapping and are omitted.");
            warned = true;
        }
    }

    private PrintLayout ReadProperties(XmlPart xml)
    {
        var r = xml.Reader; var patch = new PrintLayout(); double? margin = null; var scaling = 0;
        if (r.MoveToFirstAttribute())
        {
            do
            {
                var ns = r.NamespaceURI; var name = r.LocalName; var value = r.Value;
                if (ns == "http://www.w3.org/2000/xmlns/") { continue; }
                if (ns == Fo && name is "page-width" or "page-height")
                { var measure = Measure(value, true); patch = name == "page-width" ? patch with { Width = measure } : patch with { Height = measure }; }
                else if (ns == Fo && name is "margin" or "margin-left" or "margin-right" or "margin-top" or "margin-bottom")
                {
                    var measure = Measure(value, false)?.Inches ?? 0;
                    if (name == "margin") { margin = measure; }
                    else { patch = name switch { "margin-left" => patch with { Left = measure }, "margin-right" => patch with { Right = measure }, "margin-top" => patch with { Top = measure }, _ => patch with { Bottom = measure } }; }
                }
                else if (ns == Style && name == "print-orientation")
                { if (value is not ("portrait" or "landscape")) { context.Invalid("A print orientation is invalid."); } patch = patch with { Orientation = value }; }
                else if (ns == Style && name == "print-page-order")
                { if (value is not ("ttb" or "ltr")) { context.Invalid("A print page order is invalid."); } patch = patch with { Order = value == "ttb" ? "downThenOver" : "overThenDown" }; }
                else if (ns == Style && name == "writing-mode")
                {
                    var mode = OdsStyleReader.WritingMode(xml, context);
                    if (mode == OdfWritingMode.ContainingLayout) { context.Invalid("A page layout cannot inherit its own writing mode."); }
                    if (mode is not null) { patch = patch with { RightToLeft = mode == OdfWritingMode.RightToLeft }; }
                }
                else if (ns == Style && name == "table-centering")
                { if (value is not ("none" or "both" or "horizontal" or "vertical")) { context.Invalid("A table centering mode is invalid."); } patch = patch with { CenterHorizontal = value is "both" or "horizontal", CenterVertical = value is "both" or "vertical" }; }
                else if (ns == Style && name == "first-page-number") { patch = patch with { Start = Start(value, false, context) }; }
                else if (ns == Style && name == "scale-to")
                {
                    scaling |= 1; var text = value.AsSpan().Trim();
                    if (text.Length < 2 || text[^1] != '%' || !double.TryParse(text[..^1], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var scale) || !double.IsFinite(scale) || scale < 0) { context.Invalid("A print scaling percentage is invalid."); }
                    else
                    {
                        if (scale < 10 || scale > 400 || Math.Truncate(scale) != scale) { context.Unsupported("This print percentage is rounded and clamped to the native integer range 10 through 400."); }
                        patch = patch with { Scale = (uint)Math.Clamp(Math.Round(scale, MidpointRounding.AwayFromZero), 10, 400) };
                    }
                }
                else if (ns == Style && name == "scale-to-pages")
                {
                    scaling |= 2; var count = Count(value, false, context);
                    if (count == 1) { patch = patch with { FitWidth = 1, FitHeight = 1 }; }
                    else
                    {
                        context.Unsupported(count == 2
                            ? "A two-page total has no independent native axis mapping. A qualified single-column print area fits one page wide and two tall; other layouts retain 100 percent."
                            : "A total-page limit above one cannot be encoded as independent horizontal/vertical limits; native scaling remains at 100 percent.");
                        patch = patch with { Scale = 100, FitTwoPages = count == 2 };
                    }
                }
                else if (ns == Style && name is "scale-to-X" or "scale-to-Y")
                { scaling |= 4; var count = Count(value, false, context); patch = name == "scale-to-X" ? patch with { FitWidth = count } : patch with { FitHeight = count }; }
                else if (ns == Style && name == "print") { patch = PrintOptions(value, patch); }
                else { xml.Unsupported("This spreadsheet page-layout property has no preservation mapping."); }
            } while (r.MoveToNextAttribute()); r.MoveToElement();
        }
        if ((scaling & (scaling - 1)) != 0) { context.Invalid("Print scaling modes are mutually exclusive."); }
        return patch with { Left = patch.Left ?? margin, Right = patch.Right ?? margin, Top = patch.Top ?? margin, Bottom = patch.Bottom ?? margin };
    }

    private PrintLayout PrintOptions(string value, PrintLayout patch)
    {
        var flags = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        foreach (var flag in flags) { context.CancellationToken.ThrowIfCancellationRequested(); if (flag is not ("headers" or "grid" or "annotations" or "objects" or "charts" or "drawings" or "formulas" or "zero-values")) { context.Invalid("A spreadsheet print option is invalid."); } }
        if (flags.Contains("formulas")) { context.Unsupported("Print-only formula display has no mapping independent of native worksheet view settings; cached cell display is retained."); }
        if (!flags.Contains("objects") || !flags.Contains("charts") || !flags.Contains("drawings")) { context.Unsupported("Separate graphics printing policies have no qualified native mapping; native graphics printing remains enabled."); }
        return patch with { Headings = flags.Contains("headers"), Grid = flags.Contains("grid"), Annotations = flags.Contains("annotations"), Zeros = flags.Contains("zero-values") };
    }

    private PrintMeasure? Measure(string value, bool positive)
    {
        var text = value.AsSpan().Trim(); var unit = text.Length < 2 ? default : text[^2..];
        var divisor = OdfLexical.LengthUnit(text) switch
        {
            OdfLengthUnit.Inch => 1.0, OdfLengthUnit.Centimeter => 2.54, OdfLengthUnit.Millimeter => 25.4,
            OdfLengthUnit.Point => 72, OdfLengthUnit.Pica => 6, _ => 0
        };
        if (divisor == 0) { context.Unsupported("Relative, automatic or unknown page measurements have no qualified mapping; paper dimensions are omitted or margins use zero only with loss permission."); return positive ? null : new(0, "0in"); }
        if (!double.TryParse(text[..^2], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || number < 0 || positive && number == 0) { context.Invalid("An absolute page measurement is invalid."); }
        var lexical = text[..^2].TrimStart('+'); var native = lexical.ToString();
        if (native.StartsWith('.')) { native = "0" + native; } if (native.EndsWith('.')) { native = native[..^1]; }
        return new(number / divisor, native + unit.ToString());
    }

    public static PrintStart Start(string value, bool table, ConversionContext context)
    {
        if (value == (table ? "auto" : "continue")) { return new(null); }
        return new(Count(value, table, context));
    }
    private static uint Count(string value, bool allowZero, ConversionContext context)
    {
        var text = value.AsSpan().Trim(); if (!text.IsEmpty && text[0] == '+') { text = text[1..]; }
        if (text.IsEmpty || text.IndexOfAnyExceptInRange('0', '9') >= 0 || !allowZero && text.IndexOfAnyExcept('0') < 0) { context.Invalid("A fitting count/layout first page must be positive; a table first page may also be zero."); }
        if (!uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > 32767) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A print count or first page exceeds Excel's 32767 bound."); }
        return count;
    }
    private string Required(string? value) { if (string.IsNullOrEmpty(value)) { context.Invalid("A print style requires a nonempty name."); } return value; }
    private void Mutable() { if (frozen) { context.Invalid("Print definitions must precede the spreadsheet body."); } }
    private void Retain(int characters) { bytes = checked(bytes + 4096 + characters * 8L); context.Grow(retained, Math.Max(65536, bytes)); }
    private static long AttributeBytes(XmlReader reader) { long bytes = 65536; for (var i = 0; i < reader.AttributeCount; i++) { bytes = checked(bytes + reader.GetAttribute(i).Length * 16L); } return bytes; }
    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; } var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        { if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; } if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Page properties must be empty."); } }
    }
    public void Dispose() => retained.Dispose();
    private static readonly IReadOnlyList<(uint Id, double Width, double Height)> Papers = Array.AsReadOnly<(uint Id, double Width, double Height)>(
    [
        (1, 8.5, 11), (3, 11, 17), (5, 8.5, 14), (6, 5.5, 8.5), (7, 7.25, 10.5),
        (8, 297 / 25.4, 420 / 25.4), (9, 210 / 25.4, 297 / 25.4), (11, 148 / 25.4, 210 / 25.4),
        (13, 182 / 25.4, 257 / 25.4), (14, 8.5, 13), (15, 215 / 25.4, 275 / 25.4), (16, 10, 14),
        (19, 3.875, 8.875), (20, 4.125, 9.5), (21, 4.5, 10.375), (22, 4.75, 11), (23, 5, 11.5),
        (27, 110 / 25.4, 220 / 25.4), (28, 162 / 25.4, 229 / 25.4), (29, 324 / 25.4, 458 / 25.4),
        (30, 229 / 25.4, 324 / 25.4), (31, 114 / 25.4, 162 / 25.4), (32, 114 / 25.4, 229 / 25.4),
        (33, 250 / 25.4, 353 / 25.4), (34, 176 / 25.4, 250 / 25.4),
        (37, 3.875, 7.5), (38, 3.625, 6.5), (43, 100 / 25.4, 148 / 25.4),
        (66, 420 / 25.4, 594 / 25.4), (70, 105 / 25.4, 148 / 25.4), (88, 128 / 25.4, 182 / 25.4)
    ]);
    // Exact Calc ODS save dimensions for named papers that reopen at the same native size.
    private static readonly (uint Id, double Width, double Height)[] CalcPaperAliases =
    [
        (8, 11.6929, 16.5354), (9, 8.2681, 11.6929), (11, 5.8272, 8.2681),
        (13, 7.1654, 10.1181), (19, 3.8752, 8.8752), (20, 4.1252, 9.5), (21, 4.5, 10.3752),
        (27, 4.3307, 8.661), (28, 6.378, 9.0161),
        (29, 12.7563, 18.0311), (30, 9.0161, 12.7563), (31, 4.4882, 6.378), (32, 4.4882, 9.0161),
        (33, 9.8425, 13.898), (34, 6.9291, 9.8425), (66, 16.5354, 23.3862),
        (70, 4.1339, 5.8272), (88, 5.0398, 7.1654)
    ];
}
