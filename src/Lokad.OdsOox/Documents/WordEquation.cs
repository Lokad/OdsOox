using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class WordEquation(WordEquation.Node root, IMemoryReservation memory, bool hasTransparency,
    WordEquation.MathSourceSizes sourceSizes, WordEquation.MathSourceFonts sourceFonts, bool writerSizing) : IDisposable
{
    private const string MathMl = "http://www.w3.org/1998/Math/MathML";
    private const int MaximumMathDepth = 64;
    private const string OfficeMath = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    public bool HasTransparency => hasTransparency;

    public static bool IsMathRoot(XmlPart xml) => xml.Is(MathMl, "math");

    public static async Task<(bool Recognized, WordEquation? Equation)> ReadObjectAsync(
        XmlPart xml, OdfPackage package, IMemoryBudget budget, ConversionContext context)
    {
        var reader = xml.Reader;
        var href = reader.GetAttribute("href", DocumentLinks.Xlink);
        var depth = reader.Depth;
        if (href is not null)
        {
            if (!package.HasEquationParts) { return await OmitOtherObjectAsync().ConfigureAwait(false); }
            using var linkMemory = context.Reserve(budget, checked(256 + href.Length * 16L));
            var directory = OdfMemberReference.ResolvePath(href, "formula", context);
            var part = directory is null ? null : directory.TrimEnd('/') + "/content.xml";
            if (part is null || !package.IsEquationPart(part)) { return await OmitOtherObjectAsync().ConfigureAwait(false); }
            var linked = reader.GetAttribute("type", DocumentLinks.Xlink) is (null or "simple")
                && reader.GetAttribute("show", DocumentLinks.Xlink) is (null or "embed")
                && reader.GetAttribute("actuate", DocumentLinks.Xlink) is (null or "onLoad");
            xml.CheckAttributes((DocumentLinks.Xlink, "href"), (DocumentLinks.Xlink, "type"),
                (DocumentLinks.Xlink, "show"), (DocumentLinks.Xlink, "actuate"));
            if (!linked)
            {
                xml.Unsupported("This equation link behavior has no native mapping; the equation is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return (true, null);
            }
            await xml.ConsumeEmptyAsync().ConfigureAwait(false);
            package.MarkEquationRead(part);
            return (true, await ReadAsync(part).ConfigureAwait(false));
        }
        if (reader.IsEmptyElement) { return await OmitOtherObjectAsync().ConfigureAwait(false); }
        xml.CheckAttributes();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                ReportOtherObject();
                return (false, null);
            }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (!IsMathRoot(xml))
                {
                    ReportOtherObject();
                    do { await xml.SkipElementAsync().ConfigureAwait(false); }
                    while (await xml.ReadAsync().ConfigureAwait(false)
                        && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth));
                    return (false, null);
                }
                var equation = await ReadAsync(null).ConfigureAwait(false);
                try
                {
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                        if (reader.NodeType == XmlNodeType.Element) { context.Invalid("An inline formula object contains multiple payloads."); }
                        await RequireWhitespaceAsync(xml, context).ConfigureAwait(false);
                    }
                    return (true, equation);
                }
                catch { equation?.Dispose(); throw; }
            }
            await RequireWhitespaceAsync(xml, context).ConfigureAwait(false);
        }
        return (false, null);

        void ReportOtherObject()
            => context.Unsupported("This frame child and its text/content have no image mapping and are omitted.");

        async Task<(bool, WordEquation?)> OmitOtherObjectAsync()
        {
            ReportOtherObject();
            await xml.SkipElementAsync().ConfigureAwait(false);
            return (false, null);
        }

        async Task<WordEquation?> ReadAsync(string? part)
        {
            var reservation = context.Reserve(budget, 4096);
            try
            {
                Func<MathSettings, Action<long>, Task<MathSourceSettings>>? sourceSettings = null;
                if (part is not null)
                {
                    var settings = part[..(part.LastIndexOf('/') + 1)] + "settings.xml";
                    if (package.IsDeclaredXml(settings))
                    {
                        sourceSettings = (requested, admit) => package.ReadNestedPartAsync(settings,
                            xmlPart => ReadSourceSettingsAsync(xmlPart, requested, admit, budget, context));
                    }
                }
                var parser = new Parser(reservation, context, sourceSettings);
                var node = part is not null
                    ? await package.ReadNestedPartAsync(part, parser.ReadPartAsync).ConfigureAwait(false)
                    : await parser.ReadMathAsync(xml).ConfigureAwait(false);
                if (node is not null)
                { return new WordEquation(node, reservation, parser.HasTransparency, parser.SourceSizes, parser.SourceFonts, parser.WriterSizing); }
            }
            catch { reservation.Dispose(); throw; }
            reservation.Dispose();
            return null;
        }
    }

    public async Task WriteAsync(XmlWriter writer, ConversionContext context, decimal inheritedHalfPoints)
    {
        MathStyleChange appearance = default;
        var authoredAppearance = false;
        MathPaint? paint = null;
        OdtFontSize? size = writerSizing && sourceSizes.Base != inheritedHalfPoints
            ? OdtFontSize.Absolute(sourceSizes.Base, context) : null;
        var authoredSize = size is not null;
        var reduced = false;
        await Start("oMath").ConfigureAwait(false);
        await WriteNodeAsync(root).ConfigureAwait(false);
        await End().ConfigureAwait(false);

        Task WriteNodeAsync(Node node) => node.Paint is not null || node.Size is not null ? WriteScopedNodeAsync(node) : WriteNodeBodyAsync(node);

        async Task WriteScopedNodeAsync(Node node)
        {
            var outer = (paint, size, authoredSize);
            paint = node.Paint ?? paint;
            var lift = false;
            if (node.Size is { } scoped && ResolveSize(scoped) is { } resolved)
            {
                size = resolved;
                authoredSize = node.WriterSize || scoped.Relative && authoredSize;
                lift = reduced && (authoredSize || !scoped.Relative);
            }
            try
            {
                if (lift) { await StartFullSizeBoxAsync().ConfigureAwait(false); }
                try { await WriteNodeBodyAsync(node).ConfigureAwait(false); }
                finally { if (lift) { reduced = true; } }
                if (lift) { await EndBoxAsync().ConfigureAwait(false); }
            }
            finally { (paint, size, authoredSize) = outer; }
        }

        OdtFontSize? ResolveSize(OdtFontSize change) => change.Relative
            ? change.Resolve(size ?? new(inheritedHalfPoints, FontSizeKind.Absolute), context)
            : OdtFontSize.Absolute(change.Value, context);

        async Task WriteNodeBodyAsync(Node node)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (node.Fence is { } fence)
            {
                await WriteFenceAsync(fence).ConfigureAwait(false);
                return;
            }
            if (node.Matrix is { } matrix)
            {
                await WriteMatrixAsync(node.Children, matrix).ConfigureAwait(false);
                return;
            }
            if (node.Accent is { } accent)
            {
                var element = accent.Kind switch { AccentKind.Bar => "bar", AccentKind.GroupingBrace => "groupChr", _ => "acc" };
                await Start(element).ConfigureAwait(false);
                await Start(element + "Pr").ConfigureAwait(false);
                await Value(accent.Kind == AccentKind.Bar ? "pos" : "chr", accent.Value).ConfigureAwait(false);
                if (accent.Kind == AccentKind.GroupingBrace)
                {
                    var below = node.Name == "munder";
                    await Value("pos", below ? "bot" : "top").ConfigureAwait(false);
                    await Value("vertJc", below ? "top" : "bot").ConfigureAwait(false);
                }
                await WriteControlFormattingAsync(accent.Paint ?? paint, size).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await Argument("e", node.Children[0]).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                return;
            }
            // Preserve the nested scripts when inline MathML moves a vertical bound to the side.
            if (node.Application is { } application && (application.Centered || !application.Mixed))
            {
                await WriteOperatorAsync(application).ConfigureAwait(false);
                return;
            }
            if (node.Scripts is { } scripts)
            {
                await WriteScriptsAsync(scripts).ConfigureAwait(false);
                return;
            }
            if (node.Text is { } text)
            {
                var style = ScopedTokenStyle(node);
                var (script, font) = RunFamily(node, text, style ?? TokenMathStyle(node));
                // Word's mathematical alphabets have bold digits but no italic digits.
                var normalText = font is not null || node.Name == "mtext" || node.Name == "mn" && style is MathTextStyle.Italic or MathTextStyle.BoldItalic;
                await Start("r").ConfigureAwait(false);
                await Start("rPr").ConfigureAwait(false);
                if (normalText) { await Empty("nor").ConfigureAwait(false); }
                else
                {
                    if (script is not null) { await Value("scr", script).ConfigureAwait(false); }
                    await Value("sty", style is { } scoped ? NativeMathStyle(scoped) : node.Style).ConfigureAwait(false);
                }
                await End().ConfigureAwait(false);
                var textStyle = normalText ? style ?? (font is not null ? TokenMathStyle(node) : null) : null;
                if (textStyle is not null || paint is not null || size is not null)
                {
                    await DocxWriter.Start(writer, "rPr").ConfigureAwait(false);
                    if (font is not null)
                    {
                        await DocxWriter.Start(writer, "rFonts").ConfigureAwait(false);
                        await DocxWriter.Attribute(writer, "ascii", font).ConfigureAwait(false);
                        await DocxWriter.Attribute(writer, "hAnsi", font).ConfigureAwait(false);
                        await DocxWriter.Attribute(writer, "eastAsia", font).ConfigureAwait(false);
                        await DocxWriter.Attribute(writer, "cs", font).ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    if (textStyle is { } textVariant)
                    {
                        var bold = (textVariant & MathTextStyle.Bold) != 0 ? "1" : "0";
                        var italic = (textVariant & MathTextStyle.Italic) != 0 ? "1" : "0";
                        await DocxWriter.Value(writer, "b", bold).ConfigureAwait(false);
                        if (font is not null) { await DocxWriter.Value(writer, "bCs", bold).ConfigureAwait(false); }
                        await DocxWriter.Value(writer, "i", italic).ConfigureAwait(false);
                        if (font is not null) { await DocxWriter.Value(writer, "iCs", italic).ConfigureAwait(false); }
                    }
                    await WriteRunFormattingAsync(paint, size).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                await Start("t").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("xml", "space", null, "preserve").ConfigureAwait(false);
                await writer.WriteStringAsync(text).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                return;
            }
            if (node.PreserveGrouping && node.Product?.Fraction != FractionLayout.Linear)
            {
                await Start("box").ConfigureAwait(false);
                await Start("e").ConfigureAwait(false);
                if (node.Product is { } grouped) { await WriteNodeAsync(grouped).ConfigureAwait(false); }
                else { await WriteChildrenAsync(node.Children).ConfigureAwait(false); }
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                return;
            }
            if (node.Product is { } product)
            {
                await WriteNodeAsync(product).ConfigureAwait(false);
                return;
            }
            switch (node.Name)
            {
                case "mstyle":
                    if (node.ScopedVariant is not { } variant)
                    {
                        await WriteNodeAsync(node.Children[0]).ConfigureAwait(false);
                        break;
                    }
                    var outerAppearance = appearance;
                    var outerAuthoredAppearance = authoredAppearance;
                    authoredAppearance = node.AuthoredStyle is not null;
                    appearance = node.AuthoredStyle is { } change ? appearance.Then(change)
                        : new(MathTextStyle.BoldItalic, variant.Style) { Family = variant.Family };
                    try { await WriteNodeAsync(node.Children[0]).ConfigureAwait(false); }
                    finally { (appearance, authoredAppearance) = (outerAppearance, outerAuthoredAppearance); }
                    break;
                case "mphantom":
                    await Start("phant").ConfigureAwait(false);
                    await Start("phantPr").ConfigureAwait(false);
                    await Value("show", "0").ConfigureAwait(false);
                    // Word otherwise allocates space for an empty argument's editing placeholder.
                    if (IsEmptyPhantomArgument(node.Children[0]))
                    {
                        await Value("zeroWid", "1").ConfigureAwait(false);
                        await Value("zeroAsc", "1").ConfigureAwait(false);
                        await Value("zeroDesc", "1").ConfigureAwait(false);
                    }
                    await End().ConfigureAwait(false);
                    await Argument("e", node.Children[0]).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case "mfrac":
                    await Start("f").ConfigureAwait(false);
                    if (node.Fraction != FractionLayout.Bar || paint is not null || size is not null)
                    {
                        await Start("fPr").ConfigureAwait(false);
                        if (node.Fraction != FractionLayout.Bar)
                        {
                            await Value("type", node.Fraction switch
                            { FractionLayout.NoBar => "noBar", FractionLayout.Linear => "lin", _ => "skw" }).ConfigureAwait(false);
                        }
                        await WriteControlFormattingAsync(paint, size).ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    var fractionSize = node.Fraction switch
                    {
                        FractionLayout.Linear => MathArgumentRole.None,
                        FractionLayout.Skewed => MathArgumentRole.Diagonal,
                        _ => MathArgumentRole.Fraction
                    };
                    await ArgumentCore("num", node.Children[0], fractionSize).ConfigureAwait(false);
                    await ArgumentCore("den", node.Children[1], fractionSize).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case "msqrt":
                case "mroot":
                    var indexed = node.Name == "mroot";
                    await Start("rad").ConfigureAwait(false);
                    if (!indexed || paint is not null || size is not null)
                    {
                        await Start("radPr").ConfigureAwait(false);
                        if (!indexed) { await Value("degHide", "1").ConfigureAwait(false); }
                        await WriteControlFormattingAsync(paint, size).ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    if (indexed) { await Argument("deg", node.Children[1]).ConfigureAwait(false); }
                    else { await Empty("deg").ConfigureAwait(false); }
                    await Start("e").ConfigureAwait(false);
                    if (indexed) { await WriteNodeAsync(node.Children[0]).ConfigureAwait(false); }
                    else { await WriteChildrenAsync(node.Children).ConfigureAwait(false); }
                    await End().ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case "msub":
                case "msup":
                case "msubsup":
                    var sub = node.Name != "msup";
                    var sup = node.Name != "msub";
                    await StartBoundAsync(RightScriptElement(sub, sup)).ConfigureAwait(false);
                    await WriteNodeAsync(node.Children[0]).ConfigureAwait(false);
                    await EndRightScriptsAsync(sub ? node.Children[1] : null, sup ? node.Children[^1] : null).ConfigureAwait(false);
                    break;
                default: await WriteChildrenAsync(node.Children).ConfigureAwait(false); break;
            }
        }

        Task WriteControlFormattingAsync(MathPaint? color, OdtFontSize? fontSize)
            => color is not null || fontSize is not null ? WriteMathControlAsync(color, fontSize) : Task.CompletedTask;

        async Task WriteMathControlAsync(MathPaint? color, OdtFontSize? fontSize)
        {
            await Start("ctrlPr").ConfigureAwait(false);
            await DocxWriter.Start(writer, "rPr").ConfigureAwait(false);
            await WriteRunFormattingAsync(color, fontSize).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task WriteRunFormattingAsync(MathPaint? color, OdtFontSize? fontSize)
        {
            var rgb = color?.NativeColor;
            if (rgb is not null) { await DocxWriter.Value(writer, "color", rgb).ConfigureAwait(false); }
            if (fontSize is { } measurement)
            { await DocxWriter.Value(writer, "sz", measurement.HalfPoints.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); }
            if (color is { Transparency: > 0 } paintColor && rgb is not null)
            {
                var transparency = (paintColor.Transparency * 100000 + 127) / 255;
                await DocxWriter.WriteTextPaintAsync(writer, rgb, transparency, false, false).ConfigureAwait(false);
            }
        }

        MathTextStyle? ScopedTokenStyle(Node node)
        {
            if (appearance.Axes == MathTextStyle.Plain) { return null; }
            if (!authoredAppearance) { return node.ExplicitVariant ? TokenMathStyle(node) : appearance.Value; }
            if (node.Name == "mo" || node.Text == "∞") { return null; }
            var styled = appearance.Apply(TokenMathStyle(node));
            // Writer records the effective identifier slant on the identifier itself.
            return node.Name == "mi" ? (styled & MathTextStyle.Bold) | (TokenMathStyle(node) & MathTextStyle.Italic) : styled;
        }

        (string? Script, string? Font) RunFamily(Node node, string text, MathTextStyle style)
        {
            if (authoredAppearance)
            {
                return appearance.Family != MathFamily.Roman && IsWriterFamilyText(node, text)
                    ? (null, sourceFonts.Name(appearance.Family)) : default;
            }
            var family = node.ExplicitVariant ? node.TokenFamily : appearance.Family;
            if (node.Name == "mo" || NativeMathScript(family) is not { } script) { return default; }
            return node.Name == "mtext" || !FitsMathScript(text, family, style, context.CancellationToken)
                ? (null, default(MathSourceFonts).Name(family)) : (script, null);
        }

        bool IsEmptyPhantomArgument(Node node)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (node.Name is not ("mrow" or "semantics" or "mphantom" or "mstyle")) { return false; }
            foreach (var child in node.Children)
            {
                if (!IsEmptyPhantomArgument(child)) { return false; }
            }
            return true;
        }

        async Task WriteScriptsAsync(PlacedScripts scripts)
        {
            var (rightLower, rightUpper, leftLower, leftUpper, centerLower, centerUpper) = scripts.Slots;
            var hasRight = rightLower is not null || rightUpper is not null;
            var hasLeft = leftLower is not null || leftUpper is not null;
            if (hasRight) { await StartBoundAsync(RightScriptElement(rightLower is not null, rightUpper is not null)).ConfigureAwait(false); }
            if (hasLeft)
            {
                await Start("sPre").ConfigureAwait(false);
                await OptionalArgumentAsync("sub", leftLower).ConfigureAwait(false);
                await OptionalArgumentAsync("sup", leftUpper).ConfigureAwait(false);
                await Start("e").ConfigureAwait(false);
            }
            if (centerLower is not null) { await StartBoundAsync("limLow").ConfigureAwait(false); }
            if (centerUpper is not null) { await StartBoundAsync("limUpp").ConfigureAwait(false); }
            await WriteNodeAsync(scripts.Basis).ConfigureAwait(false);
            var centerSize = scripts.Basis.Accent?.Kind == AccentKind.GroupingBrace ? MathArgumentRole.Brace : MathArgumentRole.Limit;
            if (centerUpper is not null) { await EndBoundAsync("lim", centerUpper, centerSize).ConfigureAwait(false); }
            if (centerLower is not null) { await EndBoundAsync("lim", centerLower, centerSize).ConfigureAwait(false); }
            if (hasLeft)
            {
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            if (hasRight) { await EndRightScriptsAsync(rightLower, rightUpper).ConfigureAwait(false); }
        }

        static string RightScriptElement(bool lower, bool upper) => lower && upper ? "sSubSup" : lower ? "sSub" : "sSup";

        async Task EndRightScriptsAsync(Node? lower, Node? upper)
        {
            await End().ConfigureAwait(false);
            if (lower is not null) { await Argument("sub", lower).ConfigureAwait(false); }
            if (upper is not null) { await Argument("sup", upper).ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }

        async Task WriteFenceAsync(Fence fence)
        {
            var (open, close, separator, arguments, growth) = fence;
            var asymmetric = growth is FenceGrowth.OpenOnly or FenceGrowth.CloseOnly;
            if (asymmetric)
            {
                // The outer delimiter grows around the operand and the fixed edge.
                var growOpen = growth == FenceGrowth.OpenOnly;
                await StartFenceAsync(growOpen ? open : "", growOpen ? "" : close, null, true).ConfigureAwait(false);
                await Start("e").ConfigureAwait(false);
                if (growOpen) { open = ""; }
                else { close = ""; }
            }
            await StartFenceAsync(open, close, separator, growth == FenceGrowth.Growing).ConfigureAwait(false);
            foreach (var argument in arguments) { await Argument("e", argument).ConfigureAwait(false); }
            await End().ConfigureAwait(false);
            if (asymmetric)
            {
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }

            async Task StartFenceAsync(string begin, string end, string? between, bool grow)
            {
                await Start("d").ConfigureAwait(false);
                await Start("dPr").ConfigureAwait(false);
                await Value("begChr", begin).ConfigureAwait(false);
                if (between is not null) { await Value("sepChr", between).ConfigureAwait(false); }
                await Value("endChr", end).ConfigureAwait(false);
                if (!grow) { await Value("grow", "0").ConfigureAwait(false); }
                await WriteControlFormattingAsync(fence.Paint ?? paint, size).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
        }

        async Task WriteOperatorAsync(OperatorApplication application)
        {
            var (head, symbol, lower, upper, operand, centered) = application;
            if (centered)
            {
                if (operand is not null)
                {
                    await Start("func").ConfigureAwait(false);
                    await Start("fName").ConfigureAwait(false);
                }
                // Word moves n-ary limits to the side in inline equations. Limit
                // elements retain vertical placement and an editable base.
                var subscript = lower is { Vertical: false };
                var script = subscript ? lower : upper is { Vertical: false } ? upper : null;
                if (script is not null) { await StartBoundAsync(subscript ? "sSub" : "sSup").ConfigureAwait(false); }
                if (upper is { Vertical: true }) { await StartBoundAsync("limUpp").ConfigureAwait(false); }
                if (lower is { Vertical: true }) { await StartBoundAsync("limLow").ConfigureAwait(false); }
                await WriteNodeAsync(head).ConfigureAwait(false);
                if (lower is { Vertical: true } under) { await EndBoundAsync("lim", under.Expression, MathArgumentRole.Limit).ConfigureAwait(false); }
                if (upper is { Vertical: true } over) { await EndBoundAsync("lim", over.Expression, MathArgumentRole.Limit).ConfigureAwait(false); }
                if (script is { } side) { await EndBoundAsync(subscript ? "sub" : "sup", side.Expression, MathArgumentRole.Index).ConfigureAwait(false); }
                if (operand is not null)
                {
                    await End().ConfigureAwait(false);
                    await Argument("e", operand).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                return;
            }
            await Start("nary").ConfigureAwait(false);
            await Start("naryPr").ConfigureAwait(false);
            await Value("chr", symbol.Glyph).ConfigureAwait(false);
            await Value("limLoc", "subSup").ConfigureAwait(false);
            await Value("grow", "0").ConfigureAwait(false);
            if (lower is null) { await Value("subHide", "1").ConfigureAwait(false); }
            if (upper is null) { await Value("supHide", "1").ConfigureAwait(false); }
            await WriteControlFormattingAsync(head.Paint ?? paint, head.Size is { } headSize ? ResolveSize(headSize) ?? size : size).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await OptionalArgumentAsync("sub", lower?.Expression).ConfigureAwait(false);
            await OptionalArgumentAsync("sup", upper?.Expression).ConfigureAwait(false);
            await OptionalArgumentAsync("e", operand).ConfigureAwait(false);
            await End().ConfigureAwait(false);

        }

        async Task StartBoundAsync(string element)
        {
            await Start(element).ConfigureAwait(false);
            await Start("e").ConfigureAwait(false);
        }
        async Task EndBoundAsync(string name, Node bound, MathArgumentRole sizeRole)
        {
            await End().ConfigureAwait(false);
            await ArgumentCore(name, bound, sizeRole).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        Task OptionalArgumentAsync(string name, Node? child) => child is null ? Empty(name) : Argument(name, child);

        async Task WriteMatrixAsync(IReadOnlyList<Node> rows, MatrixLayout matrix)
        {
            await Start(matrix.Stack ? "eqArr" : "m").ConfigureAwait(false);
            if (!matrix.Stack && matrix.HasColumnAlignment)
            {
                await Start("mPr").ConfigureAwait(false);
                await Start("mcs").ConfigureAwait(false);
                for (var start = 0; start < matrix.Columns.Count;)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var alignment = matrix.Columns[start];
                    var end = start + 1;
                    while (end < matrix.Columns.Count && matrix.Columns[end] == alignment)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        end++;
                    }
                    await Start("mc").ConfigureAwait(false);
                    await Start("mcPr").ConfigureAwait(false);
                    await Value("count", (end - start).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    await Value("mcJc", alignment switch
                    {
                        ColumnAlignment.Left => "left", ColumnAlignment.Right => "right", _ => "center"
                    }).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    start = end;
                }
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            foreach (var row in rows)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var inherited = paint;
                paint = row.Paint ?? paint;
                if (!matrix.Stack) { await Start("mr").ConfigureAwait(false); }
                foreach (var cell in row.Children) { await Argument("e", cell).ConfigureAwait(false); }
                for (var column = row.Children.Count; column < matrix.Columns.Count; column++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await Empty("e").ConfigureAwait(false);
                }
                if (!matrix.Stack) { await End().ConfigureAwait(false); }
                paint = inherited;
            }
            if (matrix.TrailingEmptyLine)
            {
                if (!matrix.Stack) { await Start("mr").ConfigureAwait(false); }
                await Empty("e").ConfigureAwait(false);
                if (!matrix.Stack) { await End().ConfigureAwait(false); }
            }
            await End().ConfigureAwait(false);
        }

        async Task WriteChildrenAsync(IReadOnlyList<Node> nodes)
        {
            foreach (var child in nodes) { await WriteNodeAsync(child).ConfigureAwait(false); }
        }
        Task Argument(string name, Node child) => ArgumentCore(name, child, ArgumentRole(name));

        static MathArgumentRole ArgumentRole(string name) => name switch
        {
            "sub" or "sup" => MathArgumentRole.Index,
            "lim" => MathArgumentRole.Limit,
            "deg" => MathArgumentRole.Degree,
            _ => MathArgumentRole.None
        };

        async Task ArgumentCore(string name, Node child, MathArgumentRole sizeRole)
        {
            await Start(name).ConfigureAwait(false);
            var outer = (reduced, size);
            var nativeReduced = sizeRole != MathArgumentRole.None;
            reduced |= nativeReduced;
            try
            {
                // A box resets Word's implicit reduction while leaving its containing argument editable.
                if (nativeReduced && authoredSize && size is { } basis && child.Size is null)
                {
                    var points = sourceSizes.Apply(basis.Value, sizeRole);
                    if (OdtFontSize.Absolute(points, context) is { } preserved)
                    {
                        size = preserved;
                        await StartFullSizeBoxAsync().ConfigureAwait(false);
                        await WriteNodeAsync(child).ConfigureAwait(false);
                        await EndBoxAsync().ConfigureAwait(false);
                    }
                    else { await WriteNodeAsync(child).ConfigureAwait(false); }
                }
                else { await WriteNodeAsync(child).ConfigureAwait(false); }
            }
            finally { (reduced, size) = outer; }
            await End().ConfigureAwait(false);
        }

        async Task StartFullSizeBoxAsync()
        {
            await Start("box").ConfigureAwait(false);
            await Start("e").ConfigureAwait(false);
            await Start("argPr").ConfigureAwait(false);
            await Value("argSz", "1").ConfigureAwait(false);
            await End().ConfigureAwait(false);
            reduced = false;
        }

        async Task EndBoxAsync()
        {
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task Value(string name, string value)
        {
            await Start(name).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("m", "val", OfficeMath, value).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task Empty(string name) { await Start(name).ConfigureAwait(false); await End().ConfigureAwait(false); }
        Task Start(string name) => writer.WriteStartElementAsync("m", name, OfficeMath);
        Task End() => writer.WriteEndElementAsync();
    }

    public void Dispose() => memory.Dispose();

    private static bool IsText(XmlNodeType kind)
        => kind is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;

    private static async ValueTask RequireWhitespaceAsync(XmlPart xml, ConversionContext context)
    {
        if (!IsText(xml.Reader.NodeType)) { return; }
        int count;
        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
        {
            if (xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") >= 0)
            { context.Invalid("Unexpected character data outside a MathML token."); }
        }
    }

    internal enum FractionLayout { Bar, NoBar, Skewed, Linear }

    internal sealed record Node(string Name, string? Text, string Style, IReadOnlyList<Node> Children)
    {
        public string? Text { get; set; } = Text;
        public string? LiteralText { get; init; }
        public bool ExplicitVariant { get; init; }
        public MathFamily TokenFamily { get; init; }
        public MathVariant? ScopedVariant { get; init; }
        public MathStyleChange? AuthoredStyle { get; set; }
        public MathPaint? Paint { get; set; }
        public OdtFontSize? Size { get; set; }
        public bool WriterSize { get; set; }
        public FenceRole Role { get; init; }
        public bool FixedFence { get; init; }
        public Fence? Fence { get; set; }
        public IReadOnlyList<ColumnAlignment> Alignments { get; init; } = [];
        public MatrixLayout? Matrix { get; set; }
        public FractionLayout Fraction { get; init; }
        public Node? Product { get; set; }
        public Accent? Accent { get; init; }
        public OperatorSymbol? Symbol { get; init; }
        public OperatorApplication? Application { get; set; }
        public PlacedScripts? Scripts { get; init; }
        public bool PreserveGrouping { get; set; }
    }

    private sealed partial class Parser(IMemoryReservation memory, ConversionContext context,
        Func<MathSettings, Action<long>, Task<MathSourceSettings>>? readSettings)
    {
        private long retained = 4096;
        private int unmatchedFenceTokens;
        private bool displayMath;

        public async Task<Node?> ReadPartAsync(XmlPart xml)
        {
            while (await xml.ReadAsync().ConfigureAwait(false) && xml.Reader.NodeType != XmlNodeType.Element) { }
            if (!IsMathRoot(xml)) { context.Invalid("The embedded formula content requires a MathML root."); }
            var node = await ReadMathAsync(xml).ConfigureAwait(false);
            while (await xml.ReadAsync().ConfigureAwait(false)) { }
            return node;
        }

        public async Task<Node?> ReadMathAsync(XmlPart xml)
        {
            var equation = await ReadNodeAsync(xml, 0, null).ConfigureAwait(false);
            if (equation is not null && unmatchedFenceTokens != 0)
            { context.Unsupported("A MathML fence or separator outside a qualified group uses literal operator text."); }
            if (equation is not null) { ReportAccentWidths(); }
            return equation;
        }

        private async Task<Node?> ReadNodeAsync(XmlPart xml, int nesting, string? parent)
        {
            var reader = xml.Reader;
            var name = reader.LocalName;
            var scopedVariant = name == "mstyle" ? ReadMathVariant(reader.GetAttribute("mathvariant")) : null;
            hasMathVariant |= scopedVariant is not null;
            if (nesting == MaximumMathDepth || nesting != 0 && name == "math" || reader.NamespaceURI != MathMl || name is not ("math" or "semantics" or "mrow"
                or "mi" or "mn" or "mo" or "mtext" or "mfenced" or "mfrac" or "mphantom" or "mstyle" or "msqrt" or "mroot" or "msub" or "msup" or "msubsup"
                or "mtable" or "mtr" or "mtd" or "mover" or "munder" or "munderover" or "mmultiscripts" or "mprescripts" or "none")
                || name == "mstyle" && scopedVariant is null && reader.GetAttribute("mathcolor") is null && reader.GetAttribute("mathsize") is null)
            {
                xml.Unsupported("This MathML structure has no native mapping; the equation is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return null;
            }
            if (name == "mtr" && parent != "mtable" || name == "mtd" && parent != "mtr"
                || parent == "mtable" && name != "mtr" || parent == "mtr" && name != "mtd")
            { context.Invalid("MathML matrix rows and cells have an invalid parent or child element."); }
            Admit(512);
            if (name is "mi" or "mn" or "mo" or "mtext") { return await ReadTokenAsync(xml, name).ConfigureAwait(false); }
            if (name is "mprescripts" or "none")
            {
                if (parent != "mmultiscripts") { context.Invalid("A MathML script marker must occur inside multiscripts."); }
                xml.CheckAttributes();
                if (await ReadLeafAsync(xml, true).ConfigureAwait(false) != "")
                { context.Invalid("A MathML script marker must be empty."); }
                return new Node(name, null, "", []);
            }
            var paint = ReadMathColor(xml);
            var size = name == "mstyle" ? ReadMathSize(xml) : null;
            var open = name == "mfenced" ? reader.GetAttribute("open") ?? "(" : "";
            var close = name == "mfenced" ? reader.GetAttribute("close") ?? ")" : "";
            var separators = name == "mfenced" ? reader.GetAttribute("separators") ?? "," : "";
            var limits = name is "mover" or "munder" or "munderover";
            var accented = false;
            var defaultAccent = false;
            Accent? accent = null;
            IReadOnlyList<ColumnAlignment> alignments = [];
            var fraction = FractionLayout.Bar;
            if (name == "math")
            {
                var display = reader.GetAttribute("display");
                displayMath = display == "block";
                if (display is not (null or "inline"))
                { xml.Unsupported("The equation's MathML display mode is replaced by native inline math."); }
                xml.CheckAttributes(("", "display"), ("", "mathcolor"));
            }
            else if (name == "mfenced") { xml.CheckAttributes(("", "open"), ("", "close"), ("", "separators"), ("", "mathcolor")); }
            else if (name == "mstyle")
            {
                if (scopedVariant is null && reader.GetAttribute("mathvariant") is not null)
                { xml.Unsupported("This MathML style variant has no native mapping; inherited typography is retained."); }
                xml.CheckAttributes(("", "mathvariant"), ("", "mathcolor"), ("", "mathsize"));
            }
            else if (name == "mfrac") { fraction = ReadFractionLayout(xml); }
            else if (limits)
            {
                var over = name == "munder" ? null : reader.GetAttribute("accent");
                var under = name == "mover" ? null : reader.GetAttribute("accentunder");
                if (name == "munderover") { xml.CheckAttributes(("", "accent"), ("", "accentunder"), ("", "align"), ("", "mathcolor")); }
                else { xml.CheckAttributes(("", name == "mover" ? "accent" : "accentunder"), ("", "align"), ("", "mathcolor")); }
                accented = over == "true" || under == "true";
                defaultAccent = over is null && under is null;
                if (reader.GetAttribute("align") is not (null or "center") || accented && name == "munderover"
                    || over is not (null or "true" or "false") || under is not (null or "true" or "false"))
                {
                    xml.Unsupported(UnsupportedOverOrUnder);
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    return null;
                }
            }
            else if (name is "mtable" or "mtr" or "mtd")
            {
                alignments = ReadColumnAlignments(reader.GetAttribute("columnalign"), name == "mtd");
                if (name == "mtd")
                {
                    var singleRow = IsSingleCellSpan(reader.GetAttribute("rowspan"));
                    var singleColumn = IsSingleCellSpan(reader.GetAttribute("columnspan"));
                    xml.CheckAttributes(("", "columnalign"), ("", "rowspan"), ("", "columnspan"), ("", "mathcolor"));
                    if (!singleRow || !singleColumn)
                    {
                        xml.Unsupported("Spanning MathML matrix cells have no native mapping; the equation is omitted.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        return null;
                    }
                }
                else { xml.CheckAttributes(("", "columnalign"), ("", "mathcolor")); }
            }
            else { xml.CheckAttributes(("", "mathcolor")); }
            var children = new List<Node>();
            var available = true;
            var starMathSeen = false;
            var unsupportedOrdinaryBound = false;
            var expressions = 0;
            var depth = reader.Depth;
            if (!reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (reader.NodeType != XmlNodeType.Element)
                    {
                        await RequireWhitespaceAsync(xml, context).ConfigureAwait(false);
                        continue;
                    }
                    if (name == "semantics" && expressions != 0 && (xml.Is(MathMl, "annotation") || xml.Is(MathMl, "annotation-xml")))
                    {
                        if (xml.Is(MathMl, "annotation") && reader.GetAttribute("encoding") == "StarMath 5.0")
                        {
                            if (starMathSeen) { context.Invalid("The equation has duplicate StarMath source annotations."); }
                            starMathSeen = true;
                            xml.CheckAttributes(("", "encoding"));
                            var notation = await ReadLeafAsync(xml, false).ConfigureAwait(false);
                            if (children.Count == 1 && notation is not null) { await ReadWriterSettingsAsync(notation).ConfigureAwait(false); }
                            if (children.Count == 1 && notation is not null && VerifyStarMath(children[0], notation) is { } verified)
                            { children[0] = verified; }
                            else
                            {
                                context.Unsupported("The StarMath authoring expression cannot be verified against MathML; the editable equation is omitted.");
                                available = false;
                            }
                        }
                        else
                        {
                            xml.Unsupported("Alternate equation authoring or semantic markup is omitted; editable math uses the presentation expression.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                        }
                        continue;
                    }
                    expressions++;
                    if (accented && expressions == 2)
                    {
                        accent = await ReadAccentAsync(xml, name == "munder", nesting + 1).ConfigureAwait(false);
                        available &= accent is not null;
                        continue;
                    }
                    if (limits && !accented && expressions > 1
                        && (children.Count == 0 || GetLimitSymbol(children[0], name) is null && xml.Is(MathMl, "mo")))
                    {
                        if (defaultAccent && name != "munderover" && expressions == 2 && children.Count == 1 && nesting + 1 < 64)
                        {
                            accent = await ReadDefaultGroupingBraceAsync(xml, name == "munder").ConfigureAwait(false);
                            accented = accent is not null;
                        }
                        else { await xml.SkipElementAsync().ConfigureAwait(false); }
                        unsupportedOrdinaryBound |= !accented;
                        continue;
                    }
                    var node = await ReadNodeAsync(xml, nesting + 1, name).ConfigureAwait(false);
                    if (node is null) { available = false; }
                    else { children.Add(node); }
                }
            }
            var required = name switch
            {
                "semantics" => 1, "mfrac" or "mroot" or "msub" or "msup" or "mover" or "munder" => 2,
                "msubsup" or "munderover" => 3, _ => expressions
            };
            if (expressions != required) { context.Invalid("A MathML structure has the wrong number of expressions."); }
            if (expressions == 0 && name is "math" or "msqrt")
            {
                context.Unsupported("An empty equation or square root has no qualified mapping; the equation is omitted.");
                available = false;
            }
            if (!available) { return null; }
            if (name == "mmultiscripts") { return Colored(ReadMultiscripts(children)); }
            if (name == "mfenced") { return Colored(ReadFencedGroup(open, close, separators, children)); }
            if (name is "mphantom" or "mstyle")
            {
                if (children.Count != 1)
                {
                    Admit(512);
                    var argument = ReadExpandedFence(children, paint) ?? new Node("mrow", null, "", children)
                    { Application = ApplyInlineOperator(children) };
                    children = [argument];
                }
                return new Node(name, null, "", children) { ScopedVariant = scopedVariant, Paint = paint, Size = size };
            }
            if (name == "mrow" && ReadExpandedFence(children, paint) is { } fence) { return Colored(fence); }
            if (name == "mtable") { return Colored(ReadMatrix(children, alignments)); }
            if (name == "mtd" && ReadExpandedFence(children, paint) is { } cellFence)
            { return new Node(name, null, "", [cellFence]) { Alignments = alignments, Paint = paint }; }
            OperatorApplication? application = null;
            if (limits && !accented)
            {
                if (GetLimitSymbol(children[0], name) is not { } symbol)
                {
                    if (unsupportedOrdinaryBound || IsOperatorBound(children[1]) || IsOperatorBound(children[^1]))
                    {
                        xml.Unsupported(UnsupportedOverOrUnder);
                        return null;
                    }
                    var lower = name == "mover" ? null : children[1];
                    var upper = name == "munder" ? null : children[^1];
                    return new Node(name, null, "", children)
                    { Scripts = new(children[0], new(null, null, null, null, lower, upper)), Paint = paint };
                }
                application = BindOperator(children[0], symbol, children, name);
                if (IsOperatorBound(application.Lower?.Expression) || IsOperatorBound(application.Upper?.Expression))
                {
                    xml.Unsupported("This MathML bound uses an unqualified operator or accent; the equation is omitted.");
                    return null;
                }
            }
            else if (name is "msub" or "msup")
            {
                application = BindMixedBounds(name, children[0], children[1]);
            }
            else if (name is "math" or "mrow" or "mtd")
            {
                application = ApplyInlineOperator(children);
            }
            return new Node(name, null, "", children)
            { Alignments = alignments, Fraction = fraction, Accent = accent, Application = application, Paint = paint };

            Node? Colored(Node? node)
            {
                if (node is not null) { node.Paint = paint; }
                return node;
            }
        }

        private OperatorApplication? ApplyInlineOperator(List<Node> children)
            => children.Count == 2 && children[1].Name != "mo" ? ApplyOperator(children[0], children[1]) : null;

        private FractionLayout ReadFractionLayout(XmlPart xml)
        {
            var bevelled = xml.Reader.GetAttribute("bevelled");
            var thickness = xml.Reader.GetAttribute("linethickness");
            var numerator = xml.Reader.GetAttribute("numalign");
            var denominator = xml.Reader.GetAttribute("denomalign");
            if (bevelled is not (null or "false" or "true")) { context.Invalid("A MathML fraction's bevelled value is invalid."); }
            if (InvalidAlignment(numerator) || InvalidAlignment(denominator))
            { context.Invalid("The MathML fraction argument alignment is invalid."); }
            xml.CheckAttributes(("", "bevelled"), ("", "linethickness"), ("", "numalign"), ("", "denomalign"), ("", "mathcolor"));
            if (numerator is "left" or "right" || denominator is "left" or "right")
            { xml.Unsupported("Custom MathML fraction argument alignment uses the native alignment."); }
            var hiddenBar = thickness is not null && IsZeroLength(thickness.AsSpan());
            if (thickness is not (null or "medium") && (!hiddenBar || bevelled == "true"))
            { xml.Unsupported("Custom MathML fraction rule thickness uses the native thickness."); }
            return bevelled == "true" ? FractionLayout.Skewed : hiddenBar ? FractionLayout.NoBar : FractionLayout.Bar;

            static bool InvalidAlignment(string? value) => value is not (null or "left" or "center" or "right");

            static bool IsZeroLength(ReadOnlySpan<char> value)
            {
                value = value.Trim(" \t\r\n");
                if (!value.IsEmpty && value[0] == '-') { value = value[1..]; }
                var index = 0;
                var digit = false;
                var point = false;
                for (; index < value.Length; index++)
                {
                    if (value[index] == '0') { digit = true; }
                    else if (value[index] == '.' && !point) { point = true; }
                    else { break; }
                }
                return digit && value[index..] is "" or "em" or "ex" or "px" or "in" or "cm" or "mm" or "pt" or "pc" or "%";
            }
        }

        private async Task<string?> ReadLeafAsync(XmlPart xml, bool collapseWhitespace)
        {
            var text = new StringBuilder();
            var reader = xml.Reader;
            var depth = reader.Depth;
            var plain = true;
            var pendingSpace = false;
            if (!reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        plain = false;
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (!plain || !IsText(reader.NodeType)) { continue; }
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        Admit(count * 8L);
                        if (collapseWhitespace) { AppendCollapsed(text, xml.TextChunk(count), ref pendingSpace); }
                        else { text.Append(xml.TextChunk(count)); }
                    }
                }
            }
            return plain ? text.ToString() : null;
        }

        private string CollapseTokenWhitespace(string value)
        {
            var trimmed = value.AsSpan().Trim(" \t\r\n");
            if (trimmed.IndexOfAny('\t', '\r', '\n') < 0 && !trimmed.Contains("  ", StringComparison.Ordinal))
            { return trimmed.Length == value.Length ? value : trimmed.ToString(); }

            var text = new StringBuilder(trimmed.Length);
            var pendingSpace = false;
            while (!trimmed.IsEmpty)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var count = Math.Min(4096, trimmed.Length);
                AppendCollapsed(text, trimmed[..count], ref pendingSpace);
                trimmed = trimmed[count..];
            }
            return text.ToString();
        }

        private static void AppendCollapsed(StringBuilder text, ReadOnlySpan<char> chunk, ref bool pendingSpace)
        {
            foreach (var character in chunk)
            {
                if (character is ' ' or '\t' or '\r' or '\n') { pendingSpace = text.Length != 0; continue; }
                if (pendingSpace) { text.Append(' '); pendingSpace = false; }
                text.Append(character);
            }
        }

        private async Task<Node?> ReadTokenAsync(XmlPart xml, string name)
        {
            var reader = xml.Reader;
            var paint = ReadMathColor(xml);
            var size = ReadMathSize(xml);
            var variant = reader.GetAttribute("mathvariant");
            var stretchy = name == "mo" ? reader.GetAttribute("stretchy") : null;
            var fence = name == "mo" ? reader.GetAttribute("fence") : null;
            var separator = name == "mo" ? reader.GetAttribute("separator") : null;
            var form = name == "mo" ? reader.GetAttribute("form") : null;
            var movableLimits = name == "mo" ? reader.GetAttribute("movablelimits") : null;
            var fixedFence = fence == "true" && stretchy == "false";
            var edge = fence is (null or "true") && separator is null && (stretchy is null or "true" || fixedFence)
                && form is (null or "prefix" or "postfix");
            var separatorToken = separator == "true" && fence is null && stretchy is null && form is (null or "infix");
            var parsed = ReadMathVariant(variant);
            var style = parsed is { } explicitVariant ? NativeMathStyle(explicitVariant.Style) : null;
            if (variant is not null && (style is null || name == "mtext" && style != "p" && parsed?.Family == MathFamily.Roman))
            { xml.Unsupported("This MathML token style has no native mapping and is omitted."); }
            if (name == "mo")
            {
                if (movableLimits is not (null or "true" or "false")) { context.Invalid("The MathML movablelimits value is invalid."); }
                if (!edge && stretchy is not (null or "false"))
                { xml.Unsupported("Stretching a MathML operator has no qualified inline mapping; the operator text is retained."); }
                if (edge || separatorToken)
                { xml.CheckAttributes(("", "mathvariant"), ("", "stretchy"), ("", "fence"), ("", "form"), ("", "separator"), ("", "movablelimits"), ("", "mathcolor"), ("", "mathsize")); }
                else { xml.CheckAttributes(("", "mathvariant"), ("", "stretchy"), ("", "movablelimits"), ("", "mathcolor"), ("", "mathsize")); }
            }
            else { xml.CheckAttributes(("", "mathvariant"), ("", "mathcolor"), ("", "mathsize")); }
            var literal = name == "mtext";
            var source = await ReadLeafAsync(xml, !literal).ConfigureAwait(false);
            if (source is null)
            {
                xml.Unsupported("Nested markup inside a MathML token has no native mapping; the equation is omitted.");
                return null;
            }
            var value = literal ? CollapseTokenWhitespace(source) : source;
            if (value.Length == 0)
            {
                context.Unsupported("An empty MathML token has no qualified mapping; the equation is omitted.");
                return null;
            }
            var role = FenceRole.None;
            OperatorSymbol? symbol = null;
            if (name == "mo")
            {
                if (style is (null or "p") && stretchy is (null or "false") && fence is null && separator is null && form is (null or "prefix"))
                { symbol = ReadOperatorSymbol(value, movableLimits); }
                if (movableLimits is not null && symbol is null)
                { xml.Unsupported("Movable limits on this MathML operator are unqualified; the operator text is retained."); }
                if (style is null or "p")
                {
                    if (separatorToken && IsSeparator(value)) { role = FenceRole.Separator; }
                    else if (edge && IsFence(value))
                    {
                        role = form switch { "prefix" => FenceRole.Open, "postfix" => FenceRole.Close, _ => FenceRole.Either };
                    }
                }
                if (role != FenceRole.None) { unmatchedFenceTokens++; }
                else if (symbol is null)
                {
                    if (fence is not null && edge || separatorToken || form is not null && edge || edge && stretchy == "true")
                    { xml.Unsupported("This MathML operator qualifier has no native delimiter layout; the operator text is retained."); }
                    else if (stretchy is null && value is not ("+" or "-" or "−" or "=" or "×" or "÷" or "*" or "∗" or "/" or "∖"
                        or "<" or ">" or "≤" or "≥" or "≠" or "±" or "∓" or "·" or "⋅"))
                    { xml.Unsupported("This operator's default MathML layout is unqualified; the operator text is retained."); }
                }
            }
            else if (name == "mi" && style is (null or "p")) { symbol = ReadNamedLimit(value); }
            return new Node(name, value, style ?? (name == "mi" && Rune.GetRuneAt(value, 0).Utf16SequenceLength == value.Length ? "i" : "p"), [])
            {
                Role = role, FixedFence = fixedFence, Symbol = symbol, ExplicitVariant = style is not null, Paint = paint, Size = size,
                TokenFamily = parsed?.Family ?? MathFamily.Roman,
                LiteralText = literal && !ReferenceEquals(source, value) ? source : null
            };
        }

        private void Admit(long bytes)
        {
            retained = checked(retained + bytes);
            context.Grow(memory, checked((retained + 4095) / 4096 * 4096));
        }
    }
}
