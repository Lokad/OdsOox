using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsDrawingReader(OdfPackage package, SheetNames sheets, PackageImages images, SpreadsheetStyles styles,
    bool defaultDateCalendar, IMemoryBudget budget, ConversionContext context, OdfWritingMode anchorDirection)
{
    public const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    public const string UnsupportedSheetShape = "This worksheet shape has no native preservation mapping and is omitted.";
    private const string DrawOoo = "http://openoffice.org/2010/draw";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Xlink = "http://www.w3.org/1999/xlink";

    public static bool IsDrawingElement(XmlReader reader) => reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == Draw
        && reader.LocalName is "g" or "frame" or "rect" or "ellipse" or "circle" or "line" or "polygon" or "polyline" or "path" or "regular-polygon" or "connector";

    public Task ReadAsync(XmlPart xml, SheetDrawings pictures, string sheet, int column, int row, int columns, int rows)
    {
        if (xml.Is(Draw, "connector")) { return ReadConnectorAsync(xml, column == 0, Add); }
        if (xml.Is(Draw, "custom-shape")) { return ReadEnhancedPresetAsync(xml, sheet, Add); }
        return xml.Is(Draw, "g") ? ReadGroupAsync(xml, sheet, column, row, Add) : ReadObjectAsync(xml, sheet, column, row, Add, 0, null);

        void Add(SpreadsheetDrawing drawing) => pictures.Add(drawing, columns, rows);
    }

    private async Task ReadEnhancedPresetAsync(XmlPart xml, string sheet, Action<SpreadsheetDrawing> add)
    {
        if (xml.Reader.IsEmptyElement || xml.Reader.GetAttribute("width", Svg) is null || xml.Reader.GetAttribute("height", Svg) is null
            || xml.FirstUnsupportedAttribute((Draw, "name"), (Draw, "z-index"), (Draw, "style-name"), (Draw, "text-style-name"),
                (Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height")) is not null)
        {
            context.Unsupported(UnsupportedSheetShape);
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }

        // Calc can put the insertion paragraph before geometry. Verify the whole
        // fixed profile before sending its ordinary paint and text to the shape reader.
        var qualified = true;
        string? preset = null;
        var mirrorHorizontal = false;
        var mirrorVertical = false;
        var geometry = false;
        var paragraph = false;
        using var snapshot = new OdtSourceSnapshot(budget, context);
        await snapshot.CaptureAsync(xml, ReadChild).ConfigureAwait(false);
        if (!qualified || preset is null)
        {
            context.Unsupported(UnsupportedSheetShape);
            return;
        }
        await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
        await replay.ReadAsync().ConfigureAwait(false);
        await ReadObjectAsync(replay, sheet, 0, 0, add, 0, (preset, mirrorHorizontal, mirrorVertical)).ConfigureAwait(false);

        Task? ReadChild(XmlPart child)
        {
            var reader = child.Reader;
            if (child.Is(Draw, "enhanced-geometry"))
            {
                qualified &= !geometry && TokensMatch(reader.GetAttribute("viewBox", Svg), "0 0 21600 21600");
                geometry = true;
                var type = reader.GetAttribute("type", Draw);
                if (qualified && type == "isosceles-triangle" && !reader.IsEmptyElement
                    && TokensMatch(reader.GetAttribute("modifiers", Draw), "10800")
                    && child.FirstUnsupportedAttribute((Draw, "type"), (Draw, "enhanced-path"), (Draw, "text-areas"),
                        (Draw, "glue-points"), (Draw, "modifiers"), (Svg, "viewBox")) is null
                    && MatchesGeometry("M ?f0 0 L 21600 21600 0 21600 Z N", "?f1 10800 ?f2 18000 ?f3 7200 ?f4 21600",
                        "?f0 0 ?f1 10800 0 21600 10800 21600 21600 21600 ?f7 10800"))
                {
                    return ReadCenteredTriangleAsync(child);
                }
                var horizontal = reader.GetAttribute("mirror-horizontal", Draw);
                var vertical = reader.GetAttribute("mirror-vertical", Draw);
                qualified &= reader.IsEmptyElement
                    && (type == "right-triangle" ? horizontal is null or "true" && vertical is null or "true"
                        : horizontal is null && vertical is null)
                    && child.FirstUnsupportedAttribute((Draw, "type"), (Draw, "enhanced-path"), (Draw, "text-areas"),
                        (Draw, "glue-points"), (Draw, "mirror-horizontal"), (Draw, "mirror-vertical"), (Svg, "viewBox")) is null;
                if (qualified)
                {
                    mirrorHorizontal = horizontal == "true";
                    mirrorVertical = vertical == "true";
                    preset = type switch
                    {
                        "diamond" when MatchesGeometry("M 10800 0 L 21600 10800 10800 21600 0 10800 10800 0 Z N",
                            "5400 5400 16200 16200", "10800 0 0 10800 10800 21600 21600 10800") => "diamond",
                        "right-triangle" when MatchesGeometry("M 0 0 L 21600 21600 0 21600 0 0 Z N",
                            "1900 12700 12700 19700", "0 0 0 10800 0 21600 10800 21600 21600 21600 10800 10800") => "rtTriangle",
                        _ => null
                    };
                }
            }
            else if (!paragraph && child.Is(OdfPackage.Text, "p") && reader.IsEmptyElement && child.FirstUnsupportedAttribute() is null)
            {
                paragraph = true;
                return null;
            }
            else { qualified = false; }
            return child.SkipElementAsync().AsTask();

            bool MatchesGeometry(string contour, string textArea, string gluePoints) =>
                TokensMatch(reader.GetAttribute("enhanced-path", Draw), contour)
                && TokensMatch(reader.GetAttribute("text-areas", Draw), textArea)
                && TokensMatch(reader.GetAttribute("glue-points", Draw), gluePoints);
        }

        async Task ReadCenteredTriangleAsync(XmlPart child)
        {
            // Only Calc's standard centered triangle equations and apex handle map to the native preset.
            var reader = child.Reader;
            var depth = reader.Depth;
            var index = 0;
            while (await child.ReadAsync().ConfigureAwait(false) && reader.Depth > depth)
            {
                if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace or XmlNodeType.Comment)
                { continue; }
                var equation = index switch
                {
                    0 => ("f0", "$0"), 1 => ("f1", "$0 /2"), 2 => ("f2", "?f1 +10800"), 3 => ("f3", "$0 *2/3"),
                    4 => ("f4", "?f3 +7200"), 5 => ("f5", "21600-?f0"), 6 => ("f6", "?f5 /2"), 7 => ("f7", "21600-?f6"),
                    _ => (null, null)
                };
                var matches = reader.Depth == depth + 1 && reader.IsEmptyElement
                    && (index < 8 && child.Is(Draw, "equation")
                        && reader.GetAttribute("name", Draw) == equation.Item1
                        && TokensMatch(reader.GetAttribute("formula", Draw), equation.Item2.AsSpan())
                        && child.FirstUnsupportedAttribute((Draw, "name"), (Draw, "formula")) is null
                    || index == 8 && child.Is(Draw, "handle")
                        && TokensMatch(reader.GetAttribute("handle-position", Draw), "$0 top")
                        && reader.GetAttribute("handle-position-x", Draw) == "$0"
                        && reader.GetAttribute("handle-position-y", Draw) == "top"
                        && reader.GetAttribute("handle-range-x-minimum", Draw) == "0"
                        && reader.GetAttribute("handle-range-x-maximum", Draw) == "21600"
                        && child.FirstUnsupportedAttribute((Draw, "handle-position"), (Draw, "handle-position-x"),
                            (Draw, "handle-position-y"), (Draw, "handle-range-x-minimum"), (Draw, "handle-range-x-maximum")) is null);
                qualified &= matches;
                if (reader.Depth == depth + 1 && reader.NodeType == XmlNodeType.Element)
                { await child.SkipElementAsync().ConfigureAwait(false); }
                index++;
            }
            qualified &= reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && index == 9;
            if (qualified) { preset = "triangle"; }
        }

        static bool TokensMatch(string? value, ReadOnlySpan<char> expected)
        {
            const string whitespace = " \t\r\n";
            var remaining = value.AsSpan().Trim(whitespace);
            while (!expected.IsEmpty)
            {
                var separator = expected.IndexOf(' ');
                var token = separator < 0 ? expected : expected[..separator];
                if (!remaining.StartsWith(token, StringComparison.Ordinal)
                    || remaining.Length > token.Length && !whitespace.Contains(remaining[token.Length])) { return false; }
                remaining = remaining[token.Length..].TrimStart(whitespace);
                expected = separator < 0 ? [] : expected[(separator + 1)..];
            }
            return remaining.IsEmpty;
        }
    }

    private async Task ReadGroupAsync(XmlPart xml, string sheet, int column, int row, Action<SpreadsheetDrawing> add)
    {
        using var memory = context.Reserve(budget, 65536);
        var r = xml.Reader;
        long retained = 65536;
        var parents = new Stack<PendingGroup>();
        var root = OpenGroup();
        parents.Push(root);
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var group = parents.Peek();
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == group.Depth)
                {
                    if (group == root) { break; }
                    CloseMember();
                }
                else if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                {
                    var title = xml.Is(Svg, "title");
                    if ((title ? group.Title : group.Description) is not null) { context.Invalid("Drawing group alternative metadata is duplicated."); }
                    var text = await ReadMetadataAsync(xml, memory, retained).ConfigureAwait(false);
                    if (title) { group.Title = text; } else { group.Description = text; }
                    AddMemory(checked(text.Length * 8L));
                }
                else if (r.NodeType == XmlNodeType.Element)
                {
                    if (!IsDrawingElement(r) || xml.Is(Draw, "connector") || HasEndpoint())
                    {
                        xml.Unsupported("This drawing group member has no qualified group mapping and is omitted.");
                        group.MissingMember = true;
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    // ODF 19.231 uses XML order within a group.
                    if (r.GetAttribute("z-index", Draw) is not null)
                    { xml.Unsupported("A drawing group member has an explicit stacking index; its XML order is used."); }
                    if (xml.Is(Draw, "g"))
                    {
                        parents.Push(OpenGroup());
                        if (r.IsEmptyElement) { CloseMember(); }
                    }
                    else
                    {
                        var before = group.Members.Count;
                        await ReadObjectAsync(xml, sheet, 0, 0, member =>
                        {
                            var bytes = checked(1024 + member.RetainedMemory());
                            AddMemory(bytes);
                            group.Add(member, bytes);
                        }, parents.Count, null).ConfigureAwait(false);
                        group.MissingMember |= before == group.Members.Count;
                    }
                }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid("Unexpected character data in a drawing group."); }
            }
        }
        if (Build(root, column, row) is { } drawing) { add(drawing); }

        bool HasEndpoint() => r.GetAttribute("end-cell-address", OdfPackage.Table) is not null
            || r.GetAttribute("end-x", OdfPackage.Table) is not null || r.GetAttribute("end-y", OdfPackage.Table) is not null;

        PendingGroup OpenGroup()
        {
            var name = r.GetAttribute("name", Draw) ?? "Group";
            var cell = r.GetAttribute("end-cell-address", OdfPackage.Table);
            var x = r.GetAttribute("end-x", OdfPackage.Table);
            var y = r.GetAttribute("end-y", OdfPackage.Table);
            AddMemory(checked(1024 + (name.Length + (long)(cell?.Length ?? 0) + (x?.Length ?? 0) + (y?.Length ?? 0)) * 8));
            var style = r.GetAttribute("style-name", Draw);
            var format = styles.Layout(StyleFamily.Graphic, style);
            if (format.ImageCrop is { IsEmpty: false } || style is not null && format != styles.Layout(StyleFamily.Graphic, null))
            { xml.Unsupported("Unmapped drawing group style effects are omitted."); }
            var anchor = r.GetAttribute("anchor-type", OdfPackage.Text);
            if (anchor is not null && anchor != (parents.Count == 0 && column != 0 ? "paragraph" : "page"))
            { xml.Unsupported("This drawing group anchor policy has no qualified mapping; its physical anchor is retained."); }
            var hidden = parents.Count == 0 && column == 0 && HasHiddenDisplay(r);
            xml.CheckAttributes((Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (OdfPackage.Text, "anchor-type"),
                (OdfPackage.Table, "end-cell-address"), (OdfPackage.Table, "end-x"), (OdfPackage.Table, "end-y"));
            return new(name, r.Depth, parents.Count == 0 ? ReadOrder(r) : 0, cell, x, y) { HiddenFromScreenAndPrint = hidden };
        }

        void CloseMember()
        {
            var child = parents.Pop();
            var parent = parents.Peek();
            var member = Build(child, 0, 0);
            if (member is not null) { parent.Add(member, checked(1024 + member.RetainedMemory())); }
            else
            {
                retained = checked(retained - child.MemberMemory - 1024 - (child.Name.Length
                    + (long)(child.Title?.Length ?? 0) + (child.Description?.Length ?? 0)) * 8);
            }
            parent.MissingMember |= member is null || child.MissingMember;
        }

        SpreadsheetDrawing? Build(PendingGroup group, int startColumn, int startRow)
        {
            if (group.Members.Count == 0 || group.Right == group.Left || group.Bottom == group.Top)
            {
                context.Unsupported("An empty or collapsed drawing group has no qualified native geometry and is omitted.");
                return null;
            }
            DrawingMarker? start = startColumn == 0 ? null : new(startColumn - 1, startRow - 1, group.Left, group.Top);
            var end = ReadEnd(sheet, start, group.EndCell, group.EndX, group.EndY, group: true);
            if (end is not null && group.MissingMember)
            {
                context.Unsupported("A drawing group with omitted members keeps its fixed extent instead of resizing with cells.");
                end = null;
            }
            var width = OdfDrawingLength.Round(group.Right - group.Left, false, context);
            var height = OdfDrawingLength.Round(group.Bottom - group.Top, false, context);
            return new(new SpreadsheetGroupContent(group.Members, group.Count, group.MemberMemory),
                group.Name, group.Title, group.Description, start, end, group.Left, group.Top, width, height, group.Order, false, false)
            { HiddenFromScreenAndPrint = group.HiddenFromScreenAndPrint };
        }

        void AddMemory(long bytes)
        {
            retained = checked(retained + bytes);
            context.Grow(memory, retained);
        }
    }

    private sealed class PendingGroup(string name, int depth, uint order, string? endCell, string? endX, string? endY)
    {
        public string Name { get; } = name;
        public int Depth { get; } = depth;
        public uint Order { get; } = order;
        public string? EndCell { get; } = endCell;
        public string? EndX { get; } = endX;
        public string? EndY { get; } = endY;
        public string? Title { get; set; }
        public string? Description { get; set; }
        public List<SpreadsheetDrawing> Members { get; } = [];
        public bool MissingMember { get; set; }
        public long MemberMemory { get; private set; }
        public bool HiddenFromScreenAndPrint { get; init; }
        public uint Count { get; private set; } = 1;
        public long Left { get; private set; } = long.MaxValue;
        public long Top { get; private set; } = long.MaxValue;
        public long Right { get; private set; } = long.MinValue;
        public long Bottom { get; private set; } = long.MinValue;

        public void Add(SpreadsheetDrawing member, long bytes)
        {
            Left = Math.Min(Left, member.X);
            Top = Math.Min(Top, member.Y);
            Right = Math.Max(Right, member.X + member.Width);
            Bottom = Math.Max(Bottom, member.Y + member.Height);
            Count = checked(Count + (member.Content is SpreadsheetGroupContent group ? group.Count : 1));
            MemberMemory = checked(MemberMemory + bytes);
            Members.Add(member);
        }
    }

    private static bool HasHiddenDisplay(XmlReader reader) => reader.GetAttribute("display", DrawOoo) == "none"
        && reader.GetAttribute("display", Draw) is null;

    private async Task ReadObjectAsync(XmlPart xml, string sheet, int column, int row, Action<SpreadsheetDrawing> add, int groupDepth,
        (string Name, bool MirrorHorizontal, bool MirrorVertical)? enhancedPreset)
    {
        var grouped = groupDepth != 0;
        using var memory = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var source = r.LocalName;
        var shape = source != "frame";
        var line = source == "line";
        var partial = false;
        var circleKind = "full";
        if (source is "circle" or "ellipse" && r.GetAttribute("kind", Draw) is { } kindText)
        {
            var kind = kindText.AsSpan().Trim(" \t\r\n");
            if (kind is not ("full" or "section" or "cut" or "arc")) { context.Invalid("The circle or ellipse kind is invalid."); }
            partial = kind is not "full";
            circleKind = kind.ToString();
        }
        var sourceName = r.GetAttribute("name", Draw);
        var name = sourceName ?? (shape ? "Shape" : "Picture");
        var graphicStyle = r.GetAttribute("style-name", Draw);
        var style = styles.Layout(StyleFamily.Graphic, graphicStyle, out var watermark);
        var paragraphStyle = r.GetAttribute("text-style-name", Draw);
        var endText = r.GetAttribute("end-cell-address", OdfPackage.Table);
        var transformText = r.GetAttribute("transform", Draw);
        var relativeSize = !shape && (r.GetAttribute("rel-width", OdsStyleReader.Style) is not null
            || r.GetAttribute("rel-height", OdsStyleReader.Style) is not null);
        var canConnect = source == "rect" && !grouped && column == 0 && transformText is null;
        var shapeId = canConnect ? OdfConnector.ShapeId(r, context) : null;
        long owned = checked(name.Length * 8L + (endText?.Length ?? 0) * 16L + (transformText?.Length ?? 0) * 8L);
        owned = checked(owned + (shapeId?.Length ?? 0) * 8L);
        context.Grow(memory, checked(65536 + owned));
        var x = Length("x", true) ?? 0; var y = Length("y", true) ?? 0;
        decimal? derivedWidth = null, derivedHeight = null;
        var radial = source is "circle" or "ellipse" && (r.GetAttribute("cx", Svg) is not null || r.GetAttribute("cy", Svg) is not null
            || r.GetAttribute(source == "circle" ? "r" : "rx", Svg) is not null || r.GetAttribute("ry", Svg) is not null);
        if (radial)
        {
            var supported = true;
            var cx = CenterLength("cx", true); var cy = CenterLength("cy", true);
            var rx = CenterLength(source == "circle" ? "r" : "rx", false); var ry = source == "circle" ? rx : CenterLength("ry", false);
            if (!supported)
            {
                context.Unsupported("A circle or ellipse center/radius length has no native mapping; the whole shape is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false); return;
            }
            x = OdfDrawingLength.Round(cx - rx, true, context); y = OdfDrawingLength.Round(cy - ry, true, context);
            derivedWidth = 2 * rx; derivedHeight = 2 * ry;

            decimal CenterLength(string attribute, bool negative)
            {
                var value = r.GetAttribute(attribute, Svg); if (value is null) { context.Invalid("Center/radius geometry requires both centers and all radii."); }
                if (!OdfDrawingLength.TryReadValue(value, context, out var result)) { supported = false; }
                if (!negative && result < 0) { context.Invalid("A circle or ellipse radius must not be negative."); }
                return result;
            }
        }
        var flipHorizontal = enhancedPreset?.MirrorHorizontal == true || !shape && style.PictureFlipHorizontal == true;
        var flipVertical = enhancedPreset?.MirrorVertical == true || !shape && style.PictureFlipVertical == true;
        if (line)
        {
            var x1 = Endpoint("x1"); var y1 = Endpoint("y1"); var x2 = Endpoint("x2"); var y2 = Endpoint("y2");
            x = Math.Min(x1, x2); y = Math.Min(y1, y2); derivedWidth = checked(Math.Max(x1, x2) - x); derivedHeight = checked(Math.Max(y1, y2) - y);
            flipHorizontal ^= x2 < x1; flipVertical ^= y2 < y1;
        }
        DrawingMarker? start = column == 0 ? null : new(column - 1, row - 1, x, y);
        var end = ReadEnd(sheet, start, endText, r.GetAttribute("end-x", OdfPackage.Table), r.GetAttribute("end-y", OdfPackage.Table));
        // ODF 19.636/19.637: explicit cell endpoints supersede the shape size attributes.
        var width = end is null ? (derivedWidth is { } knownWidth ? OdfDrawingLength.Round(knownWidth, false, context) : Length("width", false)) : null;
        var height = end is null ? (derivedHeight is { } knownHeight ? OdfDrawingLength.Round(knownHeight, false, context) : Length("height", false)) : null;
        if (source == "custom-shape" && (width is null or 0 || height is null or 0))
        {
            context.Unsupported(UnsupportedSheetShape);
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        var arc = source is "circle" or "ellipse"
            ? OdsDrawingArc.Read(circleKind, r.GetAttribute("start-angle", Draw), r.GetAttribute("end-angle", Draw), context) : null;
        if (partial && arc is null)
        {
            await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        if (partial && (end is null && (width.GetValueOrDefault() == 0 || height.GetValueOrDefault() == 0)
            || end is { } last && start is { } first && (last.Column == first.Column && last.X == first.X || last.Row == first.Row && last.Y == first.Y)))
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Collapsed partial ellipse bounds have no qualified native contour."); }
        var radius = shape && r.GetAttribute("corner-radius", Draw) is { } corner ? Measure(corner, false) : null;
        var isPath = source is "polygon" or "polyline" or "path" or "regular-polygon";
        var path = isPath ? ReadPath() : null;
        if (isPath && path is null) { await xml.SkipElementAsync().ConfigureAwait(false); return; }
        if (path is { Arc: not null, Fill: false } && style.Shape.Fill != "none")
        {
            context.Unsupported(OdfDrawingPath.UnsupportedArc);
            await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        if (path?.MixedClosure == true && style.Shape.Fill == "solid")
        {
            context.Unsupported("A filled path mixing open and closed contours has no qualified native mapping; the whole shape is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        var order = ReadOrder(r);
        if (r.GetAttribute("anchor-type", OdfPackage.Text) is { } anchor && anchor != (start is null ? "page" : "paragraph"))
        { context.Unsupported("This spreadsheet image anchor policy has no qualified mapping; its physical worksheet anchor is retained."); }
        if (r.GetAttribute("anchor-page-number", OdfPackage.Text) is not null)
        { context.Unsupported("A physical print-page image anchor has no native worksheet mapping; its sheet position is retained."); }
        List<(string Namespace, string Name)> attributes = [(Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (Draw, "transform"),
            (OdfPackage.Table, "end-cell-address"), (OdfPackage.Table, "end-x"), (OdfPackage.Table, "end-y"),
            (OdfPackage.Text, "anchor-type"), (OdfPackage.Text, "anchor-page-number")];
        if (line) { attributes.AddRange([(Svg, "x1"), (Svg, "y1"), (Svg, "x2"), (Svg, "y2")]); }
        else if (radial)
        {
            attributes.AddRange([(Svg, "cx"), (Svg, "cy")]);
            if (source == "circle") { attributes.Add((Svg, "r")); } else { attributes.AddRange([(Svg, "rx"), (Svg, "ry")]); }
        }
        else { attributes.AddRange([(Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height")]); }
        if (source is "circle" or "ellipse") { attributes.AddRange([(Draw, "kind"), (Draw, "start-angle"), (Draw, "end-angle")]); }
        attributes.Add((Draw, "text-style-name"));
        if (source == "rect") { attributes.Add((Draw, "corner-radius")); }
        if (canConnect) { attributes.AddRange([(OdfConnector.XmlNamespace, "id"), (Draw, "id")]); }
        if (source == "regular-polygon") { attributes.AddRange([(Draw, "corners"), (Draw, "concave"), (Draw, "sharpness")]); }
        else if (path is not null) { attributes.Add((Svg, "viewBox")); attributes.Add(source == "path" ? (Svg, "d") : (Draw, "points")); }
        // Keep diagnosing the independent display policy. Preserve the current hidden state in the lossy rectangle.
        var fixedRectangle = source == "rect" && transformText is null && radius is null;
        var hiddenFromScreenAndPrint = fixedRectangle && (canConnect || groupDepth == 1) && HasHiddenDisplay(r);
        xml.CheckAttributes(attributes.ToArray());
        string? title = null, description = null;
        if (shape)
        {
            var shapePlacement = ReadFixedShapeTransform();
            if (shapePlacement is null) { RejectTransform(); }
            using var scratch = new RowBuffer(budget, context);
            if (await ReadShapeAsync(scratch, false, false).ConfigureAwait(false) is { } content)
            {
                if (shapePlacement is { } placement)
                {
                    if (content.Paragraphs.Any(paragraph => paragraph.Text.Length != 0)) { RejectTransform(); }
                    else
                    {
                        x = Coordinate(placement.X, true);
                        y = Coordinate(placement.Y, true);
                        content = content with { Rotation = placement.Rotation };
                    }
                }
                AddShape(content);
            }
            return;
        }
        var representations = new ImageRepresentations();
        var imagePayload = false;
        var multipleImages = false;
        var objectSeen = false;
        SpreadsheetChartContent? chart = null;
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Draw, "image"))
                {
                    multipleImages |= imagePayload;
                    if (chart is not null)
                    {
                        xml.Unsupported("The chart's image replacement is omitted while the live chart is retained.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (!imagePayload)
                    {
                        if (style.Shape.Fill is not (null or "none") || style.Shape.Stroke is not (null or "none"))
                        { context.Unsupported("Graphic fill or stroke on an image frame has no qualified mapping; the original image is retained."); }
                        if (style.Shape.StrokeJoin is not null || style.Shape.StrokeCap is not null)
                        { context.Unsupported("Graphic stroke caps and joins on an image frame have no qualified mapping; the original image is retained."); }
                        if (paragraphStyle is not null) { context.Unsupported("An image frame has no native text-style selection; the original image is retained."); }
                    }
                    imagePayload = true;
                    var href = r.GetAttribute("href", Xlink); var media = r.GetAttribute("mime-type", Draw);
                    PackageImage? candidate = null;
                    if (href is null) { context.Unsupported("Inline image binary data has no implemented package mapping and is omitted."); }
                    else
                    {
                        context.Grow(memory, checked(65536 + owned + href.Length * 16L));
                        candidate = images.Reference(href);
                        if (candidate is not null && media is not null && media != candidate.Media) { context.Invalid("An image element and its manifest disagree on media type."); }
                    }
                    if (r.GetAttribute("type", Xlink) is not (null or "simple") || r.GetAttribute("show", Xlink) is not (null or "embed")
                        || r.GetAttribute("actuate", Xlink) is not (null or "onLoad"))
                    { context.Unsupported("This image link behavior is omitted."); candidate = null; }
                    representations.Add(candidate);
                    xml.CheckAttributes((Xlink, "href"), (Xlink, "type"), (Xlink, "show"), (Xlink, "actuate"), (Draw, "mime-type"));
                    if (!r.IsEmptyElement)
                    {
                        var imageDepth = r.Depth;
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (r.NodeType == XmlNodeType.EndElement && r.Depth == imageDepth) { break; }
                            if (r.NodeType == XmlNodeType.Element)
                            { context.Unsupported("This image-associated content is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text inside an image payload reference."); }
                        }
                    }
                }
                else if (xml.Is(Draw, "object"))
                {
                    if (objectSeen || imagePayload)
                    {
                        xml.Unsupported("A chart object must precede its frame's image replacements.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    objectSeen = true;
                    var chartReader = new OdsChartReader(package, budget, memory, owned, defaultDateCalendar, context);
                    chart = await chartReader.ReadObjectAsync(xml, sheet).ConfigureAwait(false);
                    owned = checked(owned + (chart?.RetainedBytes ?? 0));
                    // Keep the model charged in the frame while releasing the chart parser's scratch.
                    _ = memory.TryResize(checked(65536 + owned));
                }
                else if (xml.Is(Draw, "text-box"))
                {
                    RejectTransform();
                    if (imagePayload || objectSeen) { context.Invalid("A drawing frame cannot combine a text box with images or objects."); }
                    var explicitBoxSizing = !xml.CheckAttributes();
                    using var scratch = new RowBuffer(budget, context);
                    var content = await ReadShapeAsync(scratch, true, explicitBoxSizing).ConfigureAwait(false);
                    // Keep borrowed paragraph storage admitted until late frame metadata has
                    // been read and the complete drawing is transferred to its sheet owner.
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                        if (xml.Is(Svg, "title") || xml.Is(Svg, "desc")) { await AlternativeAsync(false).ConfigureAwait(false); }
                        else if (xml.Is(Draw, "text-box") || xml.Is(Draw, "image"))
                        { context.Invalid("A drawing frame has multiple primary text/image payloads."); }
                        else if (r.NodeType == XmlNodeType.Element)
                        { context.Unsupported("This frame child and its content have no native text-box mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                        else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a text-box frame."); }
                    }
                    name = sourceName ?? "Text box";
                    if (content is not null) { AddShape(content); }
                    return;
                }
                else if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                {
                    await AlternativeAsync(false).ConfigureAwait(false);
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("This frame child and its content have no native image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in an image frame."); }
            }
        }
        if (chart is not null)
        {
            RejectTransform();
            if (end is null && (width is not > 0 || height is not > 0))
            { context.Unsupported("A chart frame needs positive extents or cell endpoints and is omitted."); return; }
            if (paragraphStyle is not null || flipHorizontal || flipVertical || style.PictureOpacity is not (null or 100000) || style.ImageCrop is { IsEmpty: false }
                || style.Shape.Fill is not (null or "none") || style.Shape.Stroke is not (null or "none") || style.Shape.Shadow.Resolve(context) is not null)
            { context.Unsupported("Unmapped chart frame effects are omitted."); }
            if (chart.LocalData is null)
            {
                if (chart.Categories is { } categories) { sheets.RequireChartSource(categories.Sheet); }
                if (chart.Title?.Source is { } titleSource) { sheets.RequireChartSource(titleSource.Sheet); }
                if (chart.XAxis.Title?.Source is { } xTitleSource) { sheets.RequireChartSource(xTitleSource.Sheet); }
                if (chart.YAxis.Title?.Source is { } yTitleSource) { sheets.RequireChartSource(yTitleSource.Sheet); }
                foreach (var series in chart.Series)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    sheets.RequireChartSource(series.Values.Sheet);
                    if (series.Label is { } label) { sheets.RequireChartSource(label.Sheet); }
                    if (series.XCoordinates is { } coordinates) { sheets.RequireChartSource(coordinates.Sheet); }
                    if (series.BubbleSizes is { } sizes) { sheets.RequireChartSource(sizes.Sheet); }
                    RequireErrorSources(series.XErrorBar);
                    RequireErrorSources(series.YErrorBar);
                }
            }
            name = sourceName ?? "Chart";
            add(new(chart, name, title, description, start, end, x, y, width ?? 0, height ?? 0, order, false, false));
            return;

            void RequireErrorSources(ChartErrorBar? errorBar)
            {
                if (errorBar?.Plus is { } plus) { sheets.RequireChartSource(plus.Sheet); }
                if (errorBar?.Minus is { } minus) { sheets.RequireChartSource(minus.Sheet); }
            }
        }
        if (representations.Selected is not { } image)
        {
            RejectTransform();
            if (!objectSeen || imagePayload) { context.Unsupported("The frame contains no supported image payload and is omitted."); }
            return;
        }
        if (!image.Primary.IsSvg) { watermark?.ObserveUse(); }
        var rotation = 0;
        if (transformText is not null)
        {
            if (grouped || start is not null || endText is not null || width is not > 0 || height is not > 0
                || anchorDirection != OdfWritingMode.LeftToRight)
            { RejectTransform(); }
            else if (OdfPictureTransform.Read(transformText, context) is { } transform)
            {
                var placement = transform.Place(x, y, width.Value, height.Value);
                x = Coordinate(placement.X, true);
                y = Coordinate(placement.Y, true);
                rotation = placement.Rotation;
            }
        }
        if (end is null && (width is null || height is null) && image.Raster is null)
        { context.Unsupported("An SVG frame without a raster alternative requires explicit dimensions or cell endpoints; this frame is omitted."); return; }
        if (end is null && (width is null || height is null))
        { context.Unsupported("Missing image dimensions have no qualified layout mapping; intrinsic/aspect dimensions are used only with loss permission."); }
        var metrics = image.Metrics;
        var intrinsicX = metrics.Width * 914400m / metrics.DpiX; var intrinsicY = metrics.Height * 914400m / metrics.DpiY;
        var crop = style.ImageCrop?.Resolve(image, ref intrinsicX, ref intrinsicY, context);
        var resolvedWidth = end is not null ? 0 : width ?? Coordinate(height is { } h ? h * intrinsicX / intrinsicY : intrinsicX, false);
        var resolvedHeight = end is not null ? 0 : height ?? Coordinate(width is { } w ? w * intrinsicY / intrinsicX : intrinsicY, false);
        var approximate = watermark is not null && !grouped && start is null && end is null && !objectSeen
            && !multipleImages && image.Primary.Metrics.IsSimpleOpaquePng && width is > 0 && height is > 0
            && style.PictureOpacity is null or 100000 && style.ImageCrop is not { IsEmpty: false }
            && transformText is null && style.PictureFlipHorizontal != true && style.PictureFlipVertical != true
            && style.Shape.Fill is null or "none" && style.Shape.Stroke is null or "none" && style.Shape.FillOpacity is null or 100000
            && style.Shape.StrokeJoin is null && style.Shape.StrokeCap is null && style.Shape.Shadow.Visible != true && paragraphStyle is null;
        var picture = new SpreadsheetImageContent(image, style.PictureOpacity ?? 100000, crop, rotation)
        { Shadow = style.Shape.Shadow.Resolve(context), Watermark = approximate ? watermark : null };
        add(new(picture, name, title, description, start, end, x, y, resolvedWidth, resolvedHeight, order,
            style.PictureFlipHorizontal == true, style.PictureFlipVertical == true));

        long? Length(string attribute, bool negative) => r.GetAttribute(attribute, Svg) is { } value ? Measure(value, negative) : null;
        long? Measure(string value, bool negative) => OdfDrawingLength.Read(value, negative, context);
        long Coordinate(decimal value, bool negative) => OdfDrawingLength.Round(value, negative, context);
        PictureTransform? ReadFixedShapeTransform()
        {
            var ellipse = source == "ellipse" && !partial && !radial && width != height;
            if (transformText is null || source != "rect" && !ellipse || grouped || start is not null || endText is not null
                || width is not > 0 || height is not > 0 || radius is not null || anchorDirection != OdfWritingMode.LeftToRight
                || r.GetAttribute("x", Svg) is not null || r.GetAttribute("y", Svg) is not null
                || style.Shape.Fill is not (null or "none" or "solid") || style.Shape.Stroke is not (null or "none" or "solid")
                || style.Shape.Shadow.Visible == true) { return null; }

            // Calc saves these fixed shapes' origins in this two-operation list.
            // Keep skew, including nonzero rounding residues, outside that profile.
            const string whitespace = " \t\r\n";
            var text = transformText.AsSpan().Trim(whitespace);
            var open = text.IndexOf('(');
            var close = text.IndexOf(')');
            if (open < 0 || close <= open || !text[..open].TrimEnd(whitespace).SequenceEqual("rotate")) { return null; }
            var translation = text[(close + 1)..].TrimStart(whitespace);
            var translateOpen = translation.IndexOf('(');
            if (translateOpen < 0 || !translation[..translateOpen].TrimEnd(whitespace).SequenceEqual("translate")
                || translation.IndexOf(')') != translation.Length - 1) { return null; }
            if (OdfPictureTransform.Read(transformText, context) is not { } transform) { return null; }
            var position = transform.Place(x, y, width.Value, height.Value);
            // Calc swaps an absolute anchor's unrotated axes at 45 degrees clockwise,
            // but only beyond 45 degrees counterclockwise.
            const int unitsPerDegree = 60000;
            return position.Rotation is > 0 and < 45 * unitsPerDegree
                or >= 315 * unitsPerDegree and < 360 * unitsPerDegree ? position : null;
        }

        void RejectTransform()
        {
            if (transformText is not null)
            { context.Unsupported("Drawing transforms require an ungrouped fixed-size picture with an absolute anchor on a left-to-right worksheet. The transform is omitted."); }
        }
        long Endpoint(string attribute)
        {
            var raw = r.GetAttribute(attribute, Svg);
            if (raw is null) { context.Invalid("A line requires all four endpoint coordinates."); }
            return Measure(raw, true) ?? 0;
        }
        void AddShape(SpreadsheetShapeContent content) => add(new(content, name, title, description, start, end, x, y,
            width ?? 0, height ?? 0, order, shape && flipHorizontal, shape && flipVertical)
        { SourceId = shapeId, HiddenFromScreenAndPrint = hiddenFromScreenAndPrint });
        async Task<SpreadsheetShapeContent?> ReadShapeAsync(RowBuffer scratch, bool textBox, bool explicitBoxSizing)
        {
            if (style.ImageCrop is { IsEmpty: false }) { xml.Unsupported("Cropping a sheet shape has no qualified native mapping and is omitted."); }
            List<DrawingParagraph> paragraphs = [];
            var baseParagraph = styles.Layout(StyleFamily.Paragraph, paragraphStyle);
            var defaults = styles.Layout(StyleFamily.Paragraph, null);
            var declared = styles.Declared(StyleFamily.Paragraph, paragraphStyle);
            var graphic = styles.Declared(StyleFamily.Graphic, graphicStyle);
            var defaultDirection = declared.Direction ?? graphic.Direction ?? defaults.Direction ?? style.Direction;
            var automaticDirection = declared.AutomaticDirection ?? graphic.AutomaticDirection ?? defaults.AutomaticDirection ?? style.AutomaticDirection;
            var hangingPunctuation = declared.HangingPunctuation ?? style.HangingPunctuation ?? defaults.HangingPunctuation;
            var tabStops = declared.TabStops ?? graphic.TabStops ?? defaults.TabStops ?? style.TabStops;
            var languages = defaults.Font.Languages?.Overlay(style.Font.Languages) ?? style.Font.Languages;
            languages = languages?.Overlay(declared.Font.Languages) ?? declared.Font.Languages;
            var kerning = declared.Font.Kerning ?? style.Font.Kerning ?? defaults.Font.Kerning;
            var automaticDirectionReported = false;
            string? firstParagraphStyle = null;
            string? secondParagraphStyle = null;
            var depth = r.Depth;
            if (!r.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                    if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                    {
                        await AlternativeAsync(true).ConfigureAwait(false);
                    }
                    else if (xml.Is(OdfPackage.Text, "p"))
                    {
                        scratch.Retain(512);
                        var local = r.GetAttribute("style-name", OdfPackage.Text);
                        if (paragraphs.Count == 0) { firstParagraphStyle = local; }
                        else if (paragraphs.Count == 1) { secondParagraphStyle = local; }
                        var paragraph = local is null ? baseParagraph : baseParagraph.Overlay(styles.Layout(StyleFamily.Paragraph, local));
                        xml.CheckAttributes((OdfPackage.Text, "style-name"));
                        var text = new CellTextBuilder(scratch, context, int.MaxValue); text.BeginParagraph();
                        var paragraphDepth = r.Depth;
                        if (!r.IsEmptyElement)
                        {
                            while (await xml.ReadAsync().ConfigureAwait(false))
                            {
                                if (r.NodeType == XmlNodeType.EndElement && r.Depth == paragraphDepth) { break; }
                                if (r.NodeType == XmlNodeType.EndElement) { text.Exit(r.Depth); }
                                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                                {
                                    int count;
                                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { text.AppendCharacters(xml.TextChunk(count)); }
                                }
                                else if (await OdsTextTokens.ReadAsync(xml, text, styles, context, shapeText: true).ConfigureAwait(false)) { }
                                else if (r.NodeType == XmlNodeType.Element)
                                { context.Unsupported("This shape text element and its content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                            }
                        }
                        text.EndParagraph();
                        var localStyle = styles.Declared(StyleFamily.Paragraph, local);
                        if (!automaticDirectionReported && (localStyle.AutomaticDirection ?? automaticDirection) == true)
                        {
                            context.Unsupported("Automatic paragraph-direction changes after editing have no qualified native mapping; the saved writing mode is retained.");
                            automaticDirectionReported = true;
                        }
                        var font = style.Font.Overlay(paragraph.Font) with
                        {
                            Languages = languages?.Overlay(localStyle.Font.Languages) ?? localStyle.Font.Languages,
                            Kerning = localStyle.Font.Kerning ?? kerning
                        };
                        paragraphs.Add(new(text.RetainText(), paragraph.Horizontal ?? style.Horizontal ?? ((localStyle.Direction ?? defaultDirection) is null ? "left" : "start"),
                            styles.ShapeFonts(FontSet.Initial, font), text.RetainRuns())
                        {
                            Direction = localStyle.Direction ?? defaultDirection,
                            HangingPunctuation = localStyle.HangingPunctuation ?? hangingPunctuation,
                            TabStops = localStyle.TabStops ?? tabStops,
                            LabelLeftMargin = localStyle.LabelLeftMargin,
                            LabelFirstLineIndent = localStyle.LabelFirstLineIndent,
                            LabelLineSpacing = localStyle.LabelLineSpacing,
                            LabelSpaceBefore = localStyle.LabelSpaceBefore,
                            LabelSpaceAfter = localStyle.LabelSpaceAfter
                        });
                    }
                    else if (r.NodeType == XmlNodeType.Element)
                    { context.Unsupported("This drawing child and its content have no native shape mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a drawing shape."); }
                }
            }
            if (end is null && (width is null || height is null))
            { context.Unsupported("A drawing shape requires explicit dimensions or cell endpoints; the shape is omitted."); return null; }
            var format = style.Shape;
            var gradientRectangle = source == "rect" && radius is null or 0;
            var gradientEllipse = source == "ellipse" && !partial && paragraphs is [] or [{ Text.Length: 0 }];
            if ((gradientRectangle || gradientEllipse) && !grouped && column == 0 && end is null && transformText is null
                && width is > 0 && height is > 0 && paragraphs.Count <= 1
                && (firstParagraphStyle is null || firstParagraphStyle == paragraphStyle)
                && format is { Fill: "gradient", FillOpacity: null or 100000 }
                && styles.MatchShapeGradient(graphicStyle, paragraphStyle) is { } gradient
                && (!gradientEllipse || gradient.StartPosition == 0))
            {
                format = format with { LinearGradient = gradient };
                styles.ReportLinearGradient(gradient.StartPosition != 0, gradientEllipse);
            }
            var autoGrowHeight = textBox && !grouped && column == 0 && end is null && width is > 0 && height is > 0
                && !relativeSize && transformText is null && !explicitBoxSizing && !style.HasUnsupportedTextBoxSizing
                && format is { GrowHeight: true, GrowWidth: false, Wrap: true, Vertical: null or "top" }
                && (style.Direction is null or OdfWritingMode.LeftToRight
                    || style.Direction == OdfWritingMode.ContainingLayout && anchorDirection == OdfWritingMode.LeftToRight)
                && defaultDirection is null or OdfWritingMode.LeftToRight
                && automaticDirection != true && !automaticDirectionReported
                && paragraphs.Count == 1 && paragraphs[0].Text.Length > 0
                && paragraphs[0].Direction is null or OdfWritingMode.LeftToRight;
            if (autoGrowHeight)
            { context.Unsupported("Automatic text-box height is retained at the fixed width, but the native box can shrink below the source's saved minimum height after editing."); }
            else if (textBox && (format.GrowHeight == true || format.GrowWidth == true))
            { context.Unsupported("Automatic text-box growth axes have no qualified native mapping; fixed frame geometry and all text are retained."); }
            if (textBox && !grouped && column == 0 && width is > 0 && height is > 0
                && format.GrowHeight != true && format.GrowWidth != true && firstParagraphStyle is { } tabStyle)
            {
                if (paragraphs.Count == 1 && styles.TabIntervals.Consume(tabStyle) is { } interval)
                { paragraphs[0] = paragraphs[0] with { DefaultTabInterval = interval }; }
                // Calc can inherit an omitted XLSX interval from the preceding paragraph.
                else if (paragraphs.Count == 2 && end is null && !relativeSize && transformText is null
                    && secondParagraphStyle is { } secondTabStyle
                    && styles.TabIntervals.ConsumePair(tabStyle, secondTabStyle) is { } pair)
                {
                    paragraphs[0] = paragraphs[0] with { DefaultTabInterval = pair.First };
                    paragraphs[1] = paragraphs[1] with { DefaultTabInterval = pair.Second };
                }
            }
            if (!line && format.Fill is null || format.Stroke is null)
            { context.Unsupported("An unspecified shape paint policy has no qualified default; transparent fill and no stroke are used where absent."); }
            if (!line && format.Fill == "solid" && format.FillColor is null || format.Stroke == "solid" && format.StrokeColor is null)
            { context.Unsupported("A solid shape paint requires an explicit color; the incomplete paint is omitted."); }
            var shadow = format.Shadow.Resolve(context);
            var preset = source switch
            {
                "rect" or "frame" => "rect",
                "ellipse" or "circle" => "ellipse",
                "line" => "line",
                "regular-polygon" => "polygon",
                "polygon" or "polyline" or "path" => source,
                "custom-shape" when enhancedPreset is { } geometry => geometry.Name,
                _ => throw new InvalidOperationException("Unexpected shape source.")
            };
            if (partial) { preset = circleKind switch { "arc" => "arc", "cut" => "chord", _ => "pie" }; }
            long? cornerRadius = null;
            if (source == "rect" && radius > 0)
            {
                preset = "roundRect"; cornerRadius = radius;
            }
            var direction = style.Direction;
            if (direction == OdfWritingMode.ContainingLayout) { direction = anchorDirection; }
            if (direction is null && paragraphs.Count != 0 && paragraphs[0].Direction is { } uniform && OdfLexical.IsVertical(uniform)
                && paragraphs.All(p => p.Direction == uniform)) { direction = uniform; }
            if (direction is null && paragraphs.Count == 0 && defaultDirection is { } caretMode && OdfLexical.IsVertical(caretMode)) { direction = caretMode; }
            var orientationReported = false;
            CheckOrientation(defaultDirection);
            foreach (var paragraph in paragraphs) { CheckOrientation(paragraph.Direction); }
            void CheckOrientation(OdfWritingMode? paragraphDirection)
            {
                if (!orientationReported && paragraphDirection is { } mode && mode != OdfWritingMode.ContainingLayout
                    && (OdfLexical.IsVertical(mode) || direction is { } bodyMode && OdfLexical.IsVertical(bodyMode)) && mode != direction)
                {
                    context.Unsupported("Mixed paragraph text orientations cannot share one native shape text body; the shape's text orientation and all label text are retained.");
                    orientationReported = true;
                }
            }
            if (paragraphs.Count == 0 && automaticDirection == true)
            { context.Unsupported("Automatic paragraph-direction changes after editing have no qualified native mapping; the saved writing mode is retained."); }
            var defaultRightToLeft = defaultDirection is null ? (bool?)null : defaultDirection == OdfWritingMode.RightToLeft
                || defaultDirection == OdfWritingMode.ContainingLayout && direction == OdfWritingMode.RightToLeft;
            for (var index = 0; index < paragraphs.Count; index++)
            {
                var paragraph = paragraphs[index];
                if (paragraph.Direction == OdfWritingMode.ContainingLayout)
                { paragraph = paragraph with { Direction = direction ?? OdfWritingMode.LeftToRight }; }
                if (direction is not (null or OdfWritingMode.LeftToRight)
                    || paragraph.Direction is not (null or OdfWritingMode.LeftToRight))
                {
                    if (paragraph.LabelLeftMargin is > 0 || paragraph.LabelFirstLineIndent is not (null or 0))
                    {
                        context.Unsupported("Label paragraph margins and first-line indentation have no qualified mapping outside horizontal left-to-right text.");
                        paragraph = paragraph with { LabelLeftMargin = null, LabelFirstLineIndent = null };
                    }
                    if (paragraph.LabelLineSpacing is not null)
                    {
                        context.Unsupported("Label paragraph line spacing has no qualified mapping outside horizontal left-to-right text.");
                        paragraph = paragraph with { LabelLineSpacing = null };
                    }
                    if (paragraph.LabelSpaceBefore is > 0 || paragraph.LabelSpaceAfter is > 0)
                    {
                        context.Unsupported("Before and after label paragraph spacing has no qualified mapping outside horizontal left-to-right text.");
                        paragraph = paragraph with { LabelSpaceBefore = null, LabelSpaceAfter = null };
                    }
                }
                paragraphs[index] = paragraph;
            }
            var insertion = styles.ShapeFonts(FontSet.Initial, style.Font with { Languages = languages, Kerning = kerning });
            return new SpreadsheetShapeContent(preset, cornerRadius, format, insertion, paragraphs)
                {
                    Shadow = shadow, Path = path, Arc = arc, TextBox = textBox, AutoGrowHeight = autoGrowHeight, Decorative = style.Decorative == true,
                    Direction = direction, DefaultRightToLeft = defaultRightToLeft,
                    DefaultHangingPunctuation = hangingPunctuation,
                    InsertionTabStops = tabStops,
                    DefaultAlignment = paragraphs.Count == 0 && (defaultDirection is not null || textBox
                        && (declared.Horizontal ?? graphic.Horizontal ?? defaults.Horizontal ?? style.Horizontal) is not null)
                        ? declared.Horizontal ?? graphic.Horizontal ?? defaults.Horizontal ?? style.Horizontal ?? "start" : null
                };
        }
        async Task AlternativeAsync(bool drawing)
        {
            var isTitle = xml.Is(Svg, "title");
            if (isTitle ? title is not null : description is not null)
            { context.Invalid(drawing ? "Drawing alternative metadata is duplicated." : "Image alternative metadata is duplicated."); }
            var text = await ReadMetadataAsync(xml, memory, checked(65536 + owned)).ConfigureAwait(false);
            owned = checked(owned + text.Length * 8L);
            if (isTitle) { title = text; } else { description = text; }
        }
        DrawingPathGeometry? ReadPath()
        {
            DrawingPathGeometry? result;
            if (source == "regular-polygon")
            {
                result = OdsRegularPolygon.Read(r.GetAttribute("corners", Draw), r.GetAttribute("concave", Draw), r.GetAttribute("sharpness", Draw), memory, owned, context);
            }
            else
            {
                var box = r.GetAttribute("viewBox", Svg);
                var data = source == "path" ? r.GetAttribute("d", Svg) : r.GetAttribute("points", Draw);
                if (box is null || data is null) { context.Invalid("A drawing path requires a view box and coordinate sequence."); }
                var allowArc = source == "path" && !grouped && start is null && end is null && endText is null
                    && transformText is null && width is > 0 && height is > 0;
                result = new OdfDrawingPath(source, data, memory, owned, context).Read(box, allowArc);
            }
            if (result is not null) { owned = checked(owned + result.RetainedBytes); context.Grow(memory, checked(65536 + owned)); }
            return result;
        }
    }

    private async Task ReadConnectorAsync(XmlPart xml, bool sheetLevel, Action<SpreadsheetDrawing> add)
    {
        var r = xml.Reader;
        if (!sheetLevel || r.GetAttribute("transform", Draw) is not null || r.GetAttribute("end-cell-address", OdfPackage.Table) is not null
            || r.GetAttribute("end-x", OdfPackage.Table) is not null || r.GetAttribute("end-y", OdfPackage.Table) is not null)
        {
            xml.Unsupported("A connected route with a cell anchor or transform has no native mapping and is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }

        using var memory = context.Reserve(budget, 65536);
        var name = r.GetAttribute("name", Draw) ?? "Connector";
        var format = styles.Layout(StyleFamily.Graphic, r.GetAttribute("style-name", Draw)).Shape;
        var order = ReadOrder(r);
        var geometry = OdfConnector.Read(xml, memory, 0, context, ConnectorPlacement.Native, null, out var freeform);
        if (geometry is null && freeform is null)
        {
            xml.Unsupported("The saved connector route has no qualified native geometry and is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        if (format.Stroke is null || format.Stroke == "solid" && format.StrokeColor is null)
        { xml.Unsupported("An unspecified connector stroke has no qualified default; no stroke is used."); }

        var retained = checked(65536 + name.Length * 8L + (geometry?.SiteMemory ?? freeform?.Path.RetainedBytes ?? 0));
        context.Grow(memory, retained);
        string? title = null, description = null;
        if (!r.IsEmptyElement)
        {
            var depth = r.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                {
                    var isTitle = xml.Is(Svg, "title");
                    if ((isTitle ? title : description) is not null) { context.Invalid("Connector alternative metadata is duplicated."); }
                    var value = await ReadMetadataAsync(xml, memory, retained).ConfigureAwait(false);
                    retained = checked(retained + value.Length * 8L);
                    if (isTitle) { title = value; } else { description = value; }
                }
                else if (xml.Is(OdfPackage.Text, "p") && r.IsEmptyElement) { xml.CheckAttributes(); }
                else if (r.NodeType == XmlNodeType.Element)
                { xml.Unsupported("This connector child has no native mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a connector."); }
            }
        }

        var shadow = format.Shadow.Resolve(context);
        if (freeform is { } path)
        {
            var shape = new SpreadsheetShapeContent("line", null, format with { Wrap = null }, FontSet.Initial, [])
                { Path = path.Path, Shadow = shadow };
            add(new(shape, name, title, description, null, null, path.X, path.Y, path.Width, path.Height, order, false, false));
            return;
        }
        if (geometry is not { } native) { throw new InvalidOperationException("A connector requires native or freeform geometry."); }
        var route = native.Route;
        var width = OdfDrawingLength.Round(route.Width, false, context);
        var height = OdfDrawingLength.Round(route.Height, false, context);
        var content = new SpreadsheetConnectorContent(native, format) { Shadow = shadow };
        add(new(content, name, title, description, null, null, route.Left, route.Top, width, height, order,
            route.FlipHorizontal, route.FlipVertical));
    }

    private uint ReadOrder(XmlReader r)
    {
        var text = r.GetAttribute("z-index", Draw);
        if (text is null) { return 0; }
        if (!uint.TryParse(text.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var order))
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The image stacking order exceeds the native unsigned integer range."); }
        return order;
    }

    private DrawingMarker? ReadEnd(string sheet, DrawingMarker? start, string? cell, string? x, string? y, bool group = false)
    {
        if (cell is null)
        {
            if (x is not null || y is not null)
            { context.Invalid(group ? "Drawing group endpoint offsets require an endpoint cell." : "Image endpoint offsets require an endpoint cell."); }
            return null;
        }
        if (start is not { } first)
        {
            context.Unsupported(group ? "A sheet-level drawing group has an endpoint without a starting cell; its fixed extent is retained."
                : "A sheet-level image has an endpoint without a starting cell; its fixed extent is retained.");
            return null;
        }
        if (OdfCellAddress.ReadReference(cell.AsSpan(), sheet, context) is not { } point) { return null; }
        if (x is null || y is null) { context.Invalid(group ? "A cell-resizing drawing group requires both endpoint offsets." : "A cell-resizing picture requires both endpoint offsets."); }
        var end = new DrawingMarker(point.Column - 1, point.Row - 1, OdfDrawingLength.Read(x, true, context) ?? 0, OdfDrawingLength.Read(y, true, context) ?? 0)
        { AbsoluteColumn = point.AbsoluteColumn, AbsoluteRow = point.AbsoluteRow };
        if (end.Column < first.Column || end.Row < first.Row
            || end.Column == first.Column && end.X < first.X || end.Row == first.Row && end.Y < first.Y)
        {
            context.Unsupported(group ? "Reversed drawing group endpoints have no qualified native mapping; its fixed extent is retained."
                : "Reversed image endpoints have no qualified native mapping; its fixed extent is retained.");
            return null;
        }
        return end;
    }

    private async Task<string> ReadMetadataAsync(XmlPart xml, IMemoryReservation memory, long retained)
    {
        var r = xml.Reader;
        xml.CheckAttributes(); if (r.IsEmptyElement) { return ""; } var text = new StringBuilder(); var metadataDepth = r.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == metadataDepth) { break; }
            if (r.NodeType == XmlNodeType.Element)
            { context.Unsupported("Nested image alternative metadata and its content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                { context.Grow(memory, checked(retained + (text.Length + (long)count) * 8L)); text.Append(xml.TextChunk(count)); }
            }
        }
        return text.ToString();
    }
}
