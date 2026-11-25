using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtShapeReader(PackageImages images, DocumentGraphicStyles styles, OdtFrameReader frames,
    bool stylesDocument, IMemoryBudget budget, ConversionContext context)
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    private const string Text = OdfPackage.Text;
    public static bool IsDrawing(XmlReader reader) => reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == Draw
        && reader.LocalName is "frame" or "rect" or "ellipse" or "circle" or "line" or "custom-shape" or "connector" or "g";
    public static bool IsShape(XmlReader reader) => IsDrawing(reader) && reader.LocalName != "frame";

    public async Task<WordShapeFrame?> ReadAsync(XmlPart xml, WordParagraphFormat paragraph, int? pageLimit,
        ConnectorTargets? targets, Func<XmlPart, XmlWriter, WordStyleFormat, string?, Task> writeLabel)
    {
        var memory = context.Reserve(budget, 65536);
        var retained = 65536L;
        var r = xml.Reader;
        var ownedFrames = new List<WordDrawingFrame>();
        var returned = false;
        try
        {
            var header = ReadHeader();
            var anchor = r.GetAttribute("anchor-type", Text) ?? header.Format.Anchor ?? "paragraph";
            var page = r.GetAttribute("anchor-page-number", Text);
            var physicalPage = OdtDrawingLayout.ReadPhysicalPage(page, context);
            if (anchor is not ("as-char" or "char" or "paragraph" or "page")
                || (pageLimit is { } lastPage ? anchor != "page" || physicalPage is null || physicalPage > lastPage : page is not null))
            {
                xml.Unsupported("This document shape anchor has no qualified native mapping and the drawing is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false); return null;
            }
            var (root, savedBaseline) = header.Kind switch
            {
                "g" => (await ReadGroupAsync(header).ConfigureAwait(false), false),
                "connector" => await ReadConnectorAsync(header,
                    anchor == "as-char" ? ConnectorPlacement.Inline : ConnectorPlacement.Detached, targets).ConfigureAwait(false),
                _ => (await ReadPrimitiveAsync(header, false).ConfigureAwait(false), false)
            };
            if (root is null) { return null; }
            var box = root.Box;
            var format = pageLimit is not null ? header.Format with { FlowWithText = false } : header.Format;
            if (savedBaseline) { format = format with { Vertical = "from-top" }; }
            if (OdtDrawingLayout.UsesContour(anchor, format))
            { context.Unsupported("Contour wrapping on document shapes has no qualified native mapping. Lossy conversion uses square wrapping."); }
            var layout = OdtDrawingLayout.Resolve(anchor, format, paragraph, box.Height, box.Y, "shape", context);
            var frame = new WordShapeFrame(memory, root, ownedFrames)
            {
                Id = root.Id, Name = root.Name, Title = root.Title, Description = root.Description,
                Anchor = anchor, PhysicalPage = physicalPage, X = box.X, Y = box.Y, Width = box.Width, Height = box.Height,
                Format = layout.Format, HorizontalRelative = layout.Horizontal, VerticalRelative = layout.Vertical,
                Baseline = layout.Baseline, ZOrder = header.Order, Shadow = (root.Content as WordPrimitive)?.Shadow
            };
            returned = true;
            return frame;
        }
        finally
        {
            if (!returned)
            {
                foreach (var frame in ownedFrames) { frame.Dispose(); }
                memory.Dispose();
            }
        }

        async Task<WordDrawingMember?> ReadGroupAsync(ShapeHeader header)
        {
            var parents = new Stack<PendingGroup>();
            var root = OpenGroup(header, retained);
            parents.Push(root);
            if (r.IsEmptyElement) { return FinishGroup(root); }
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var current = parents.Peek();
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == current.Depth)
                {
                    var member = FinishGroup(parents.Pop());
                    if (!parents.TryPeek(out var parent)) { return member; }
                    if (member is not null) { parent.Add(member); }
                    else { retained = current.StartBytes; }
                }
                else if (await ReadAlternativeAsync(xml, current.Metadata).ConfigureAwait(false)) { }
                else if (r.NodeType == XmlNodeType.Element)
                {
                    if (!IsDrawing(r) || r.GetAttribute("anchor-type", Text) is not null
                        || r.GetAttribute("anchor-page-number", Text) is not null)
                    {
                        xml.Unsupported("This document drawing group member has no qualified group mapping and is omitted.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (r.GetAttribute("z-index", Draw) is not null)
                    { xml.Unsupported("An explicit child stacking index is omitted and group member order follows source XML."); }
                    var before = retained;
                    if (xml.Is(Draw, "g"))
                    {
                        var group = OpenGroup(ReadHeader(), before);
                        if (!r.IsEmptyElement) { parents.Push(group); }
                        else { FinishGroup(group); retained = before; }
                    }
                    else if (xml.Is(Draw, "frame"))
                    {
                        if (await frames.ReadGroupedAsync(xml).ConfigureAwait(false) is not { } frame) { continue; }
                        if (frame.Width == 0 || frame.Height == 0)
                        {
                            frame.Dispose();
                            context.Unsupported("A collapsed grouped frame has no qualified native geometry and is omitted.");
                            continue;
                        }
                        try { Admit(1024); ownedFrames.Add(frame); }
                        catch { frame.Dispose(); throw; }
                        var member = frame switch
                        {
                            ImageFrame picture => new WordDrawingMember(picture.Id, picture.Name, picture.Title, picture.Description,
                                new(picture.X, picture.Y, picture.Width, picture.Height), new WordPicture(picture)),
                            WordShapeFrame shape => shape.Drawing,
                            _ => throw new InvalidOperationException("Unknown document frame.")
                        };
                        current.Add(member);
                    }
                    else
                    {
                        var memberHeader = ReadHeader();
                        var member = memberHeader.Kind == "connector"
                            ? (await ReadConnectorAsync(memberHeader, ConnectorPlacement.Native, null).ConfigureAwait(false)).Member
                            : await ReadPrimitiveAsync(memberHeader, true).ConfigureAwait(false);
                        if (member is not null) { current.Add(member); } else { retained = before; }
                    }
                }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a document drawing group."); }
            }
            context.Invalid("A document drawing group is truncated.");
            return null;
        }

        PendingGroup OpenGroup(ShapeHeader header, long startBytes)
        {
            xml.CheckAttributes((Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (Text, "anchor-type"), (Text, "anchor-page-number"));
            if (header.Format.Shape != styles.Find(null, stylesDocument).Shape || header.Format.Shadow.Resolve(context) is not null
                || header.Format.HasVisibleBorder || header.Format.Background is not (null or "transparent") || header.Format.ImageCrop is { IsEmpty: false })
            { xml.Unsupported("Unmapped style effects on the drawing group are omitted."); }
            return new(header, r.Depth, startBytes);
        }

        WordDrawingMember? FinishGroup(PendingGroup group)
        {
            if (group.Members.Count == 0 || group.Left == group.Right || group.Top == group.Bottom)
            {
                context.Unsupported("An empty or collapsed document drawing group has no qualified native geometry and is omitted.");
                return null;
            }
            var box = new WordDrawingBox(Coordinate(group.Left), Coordinate(group.Top),
                Coordinate(group.Right - group.Left), Coordinate(group.Bottom - group.Top));
            ResolveConnectors(group);
            return Member(group.Header, group.Metadata, box, new WordGroup(group.Members));
        }

        void ResolveConnectors(PendingGroup group)
        {
            if (!group.HasConnectors) { return; }
            // Writer's route points and group member position and size are rounded separately.
            using var bindingMemory = context.Reserve(budget, checked(4096 + group.IdentifiedMembers * 256L));
            var rectangles = new Dictionary<string, ConnectorRectangle>(group.IdentifiedMembers, StringComparer.Ordinal);
            foreach (var member in group.Members)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (member.SourceId is not { } identity) { continue; }
                var box = member.Box;
                var rectangle = member.Content is WordPrimitive { Preset: "rect", CornerRadius: null or 0, FlipHorizontal: false, FlipVertical: false }
                    ? new ConnectorRectangle(member.Id, box.X, box.Y, box.Width, box.Height) : default;
                if (!rectangles.TryAdd(identity, rectangle))
                { context.Invalid("A connection shape identifier is duplicated in its drawing group."); }
            }
            for (var index = 0; index < group.Members.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var member = group.Members[index];
                if (member.Content is not WordConnector connector) { continue; }
                var source = connector.Source;
                group.Members[index] = member with
                {
                    Content = connector with
                    {
                        StartSite = OdfConnector.Bind(source.StartSite, source.Route.Start, rectangles, ConnectorTargets.SiteTolerance, context),
                        EndSite = OdfConnector.Bind(source.EndSite, source.Route.End, rectangles, ConnectorTargets.SiteTolerance, context)
                    }
                };
            }
        }

        async Task<(WordDrawingMember? Member, bool SavedBaseline)> ReadConnectorAsync(ShapeHeader shape, ConnectorPlacement placement,
            ConnectorTargets? anchoredTargets)
        {
            if (r.GetAttribute("transform", Draw) is not null)
            {
                xml.Unsupported("A transformed connector has no qualified native geometry and is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return default;
            }
            var source = OdfConnector.Read(xml, memory, retained - 65536, context, placement, anchoredTargets, out var freeform);
            if (source is null && freeform is null)
            {
                xml.Unsupported("The saved connector route has no qualified native geometry and is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return default;
            }
            Admit(source?.SiteMemory ?? freeform?.Path.RetainedBytes ?? 0);
            var format = shape.Format;
            var detached = placement != ConnectorPlacement.Native;
            if (!detached && source is not null && format.HasConnectorRoutingDistances)
            { xml.Unsupported("Connector routing distances have no native edit-time mapping; the saved route and supported attachments are retained."); }
            if (format.HasVisibleBorder || format.Background is not (null or "transparent") || format.ImageCrop is { IsEmpty: false }
                || format.ImageOpacity is not (null or 100000) || format.FlipHorizontal == true || format.FlipVertical == true)
            { xml.Unsupported("Unmapped frame or picture effects on the connector are omitted."); }
            if (format.Shape.Stroke is null || format.Shape.Stroke == "solid" && format.Shape.StrokeColor is null)
            { xml.Unsupported("An unspecified connector stroke has no qualified default; no stroke is used."); }

            var metadata = new AlternativeText();
            if (!r.IsEmptyElement)
            {
                var depth = r.Depth;
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                    if (await ReadAlternativeAsync(xml, metadata).ConfigureAwait(false)) { }
                    else if (xml.Is(Text, "p") && r.IsEmptyElement) { xml.CheckAttributes(); }
                    else if (r.NodeType == XmlNodeType.Element)
                    { xml.Unsupported("This connector child has no native mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a connector."); }
                }
            }

            var shadow = format.Shadow.Resolve(context);
            if (source is { } native)
            {
                var route = native.Route;
                WordDrawingContent content = detached
                    ? new WordPrimitive("line", null, format, shadow, route.FlipHorizontal, route.FlipVertical, null)
                    : new WordConnector(native, format, shadow);
                return (Member(shape, metadata, Bounds(route.Left, route.Top, route.Width, route.Height), content), false);
            }
            if (freeform is { } path)
            {
                return (Member(shape, metadata, Bounds(path.X, path.Y, path.Width, path.Height),
                    new WordPrimitive("line", null, format, shadow, false, false, null) { Path = path.Path }), path.BaselineRelative);
            }
            throw new InvalidOperationException("A connector requires native or freeform geometry.");
        }

        async Task<WordDrawingMember?> ReadPrimitiveAsync(ShapeHeader shape, bool grouped)
        {
            var line = shape.Kind == "line";
            var oval = shape.Kind is "circle" or "ellipse";
            var custom = shape.Kind == "custom-shape";
            var radial = oval && (r.GetAttribute("cx", Svg) is not null || r.GetAttribute("cy", Svg) is not null
                || r.GetAttribute(shape.Kind == "circle" ? "r" : "rx", Svg) is not null || r.GetAttribute("ry", Svg) is not null);
            var preset = line ? "line" : oval ? "ellipse" : "rect";
            var radius = r.GetAttribute("corner-radius", Draw) is { } corner && shape.Kind == "rect" ? OdfDrawingLength.Read(corner, false, context) : null;
            var labelStyle = r.GetAttribute("text-style-name", Draw);
            Admit((labelStyle?.Length ?? 0) * 8L);
            if (r.GetAttribute("transform", Draw) is not null || oval && r.GetAttribute("kind", Draw) is not (null or "full"))
            {
                xml.Unsupported("A transformed or partial document primitive has no qualified native geometry and is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false); return null;
            }
            var flipH = shape.Format.FlipHorizontal == true;
            var flipV = shape.Format.FlipVertical == true;
            WordDrawingBox box;
            if (line)
            {
                var x1 = Required("x1", true); var y1 = Required("y1", true);
                var x2 = Required("x2", true); var y2 = Required("y2", true);
                flipH ^= x2 < x1; flipV ^= y2 < y1;
                box = Bounds(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
            }
            else if (radial)
            {
                var x = Required("cx", true); var y = Required("cy", true);
                var rx = Required(shape.Kind == "circle" ? "r" : "rx", false); var ry = shape.Kind == "circle" ? rx : Required("ry", false);
                box = Bounds(x - rx, y - ry, 2 * rx, 2 * ry);
            }
            else
            {
                var width = Length("width", false);
                var height = Length("height", false);
                if (width is null || height is null)
                {
                    xml.Unsupported("A document primitive requires fixed dimensions and is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false); return null;
                }
                box = new(Length("x", true) ?? 0, Length("y", true) ?? 0, width.Value, height.Value);
            }
            List<(string Namespace, string Name)> attributes =
                [(Draw, "name"), (Draw, "style-name"), (Draw, "text-style-name"), (Draw, "z-index"), (Text, "anchor-type"), (Text, "anchor-page-number")];
            var canConnect = grouped && shape.Kind == "rect";
            var identity = canConnect ? OdfConnector.ShapeId(r, context) : null;
            if (identity is not null) { Admit(identity.Length * 8L); }
            if (canConnect) { attributes.AddRange([(OdfConnector.XmlNamespace, "id"), (Draw, "id")]); }
            if (line) { attributes.AddRange([(Svg, "x1"), (Svg, "y1"), (Svg, "x2"), (Svg, "y2")]); }
            else if (radial && shape.Kind == "circle") { attributes.AddRange([(Svg, "cx"), (Svg, "cy"), (Svg, "r")]); }
            else if (radial) { attributes.AddRange([(Svg, "cx"), (Svg, "cy"), (Svg, "rx"), (Svg, "ry")]); }
            else { attributes.AddRange([(Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height")]); }
            if (shape.Kind == "rect") { attributes.Add((Draw, "corner-radius")); }
            if (oval) { attributes.Add((Draw, "kind")); }
            xml.CheckAttributes(attributes.ToArray());

            var format = shape.Format;
            if (format.HasVisibleBorder || format.Background is not (null or "transparent"))
            { xml.Unsupported("Frame borders or backgrounds on drawing primitives have no qualified mapping and are omitted."); }
            var paint = format.Shape;
            if ((!line && paint.Fill is not ("solid" or "none")) || paint.Stroke is not ("solid" or "none")
                || !line && paint.Fill == "solid" && paint.FillColor is null || paint.Stroke == "solid" && paint.StrokeColor is null)
            {
                xml.Unsupported("A document primitive has unqualified paint defaults and uses explicit colors where available.");
                paint = paint with { Fill = paint.Fill ?? (paint.FillColor is null ? "none" : "solid"),
                    Stroke = paint.Stroke ?? (paint.StrokeColor is null ? "none" : "solid") };
                format = format with { Shape = paint };
            }
            if (format.ImageOpacity is not (null or 100000)) { xml.Unsupported("Image opacity on a shape has no qualified native mapping and is omitted."); }
            if (format.ImageCrop is { IsEmpty: false }) { xml.Unsupported("Cropping a drawing primitive has no qualified native mapping and is omitted."); }
            var metadata = new AlternativeText();
            XmlSnapshotBuffer? label;
            if (custom)
            {
                // The source may put paragraphs before geometry. Qualify the geometry before
                // allowing label conversion to create relationships for the drawing.
                using var snapshot = new OdtSourceSnapshot(budget, context);
                var hasGeometry = false;
                OdfEnhancedRectangle? rectangle = null;
                await snapshot.CaptureAsync(xml, source => source.Is(Draw, "enhanced-geometry") ? ReadGeometryAsync(source) : null).ConfigureAwait(false);
                if (rectangle is not { } geometry)
                {
                    context.Unsupported("This enhanced shape geometry has no qualified native mapping. The drawing and its label are omitted.");
                    return null;
                }
                flipH ^= geometry.MirrorHorizontal;
                flipV ^= geometry.MirrorVertical;
                await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
                await replay.ReadAsync().ConfigureAwait(false);
                label = await ReadPrimitiveContentAsync(replay, metadata, format, labelStyle).ConfigureAwait(false);

                async Task ReadGeometryAsync(XmlPart source)
                {
                    if (hasGeometry) { context.Invalid("A custom shape has duplicate enhanced geometry."); }
                    hasGeometry = true;
                    rectangle = await OdfEnhancedRectangle.ReadAsync(source, budget, context).ConfigureAwait(false);
                }
            }
            else { label = await ReadPrimitiveContentAsync(xml, metadata, format, labelStyle).ConfigureAwait(false); }
            if (label is not null)
            {
                format = format.PreserveWordTextWidth(xml, "Nonwrapping shape text can resize its containing shape in Word. Lossy conversion retains the authored shape width and allows text to wrap.");
            }
            return Member(shape, metadata, box, new WordPrimitive(preset, radius, format, format.Shadow.Resolve(context), flipH, flipV, label))
                with { SourceId = identity };
        }

        async Task<XmlSnapshotBuffer?> ReadPrimitiveContentAsync(XmlPart source, AlternativeText metadata, GraphicFormat format, string? style)
        {
            var reader = source.Reader;
            if (reader.IsEmptyElement) { return null; }
            var depth = reader.Depth;
            XmlSnapshotBuffer? buffer = null;
            XmlWriter? writer = null;
            var capacity = 0;
            try
            {
                while (await source.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (source.Is(Text, "p"))
                    {
                        if (writer is null)
                        {
                            Admit(32768);
                            buffer = new(context, GrowLabel, "A shape label exceeds managed buffer capacity.");
                            writer = XmlWriter.Create(buffer, new XmlWriterSettings
                            {
                                Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false, ConformanceLevel = ConformanceLevel.Fragment,
                                NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true
                            });
                        }
                        await writeLabel(source, writer, format.LabelStyle, style).ConfigureAwait(false);
                    }
                    else if (await ReadAlternativeAsync(source, metadata).ConfigureAwait(false)) { }
                    else if (reader.NodeType == XmlNodeType.Element)
                    { source.Unsupported("This primitive shape child and its content have no native mapping and are omitted."); await source.SkipElementAsync().ConfigureAwait(false); }
                    else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a document shape."); }
                }
                if (writer is not null) { await writer.FlushAsync().ConfigureAwait(false); retained -= 32768; }
                return buffer;
            }
            catch { buffer?.Abort(); throw; }
            finally { if (writer is not null) { await writer.DisposeAsync().ConfigureAwait(false); } }

            void GrowLabel(int next)
            {
                context.Grow(memory, checked(retained + next));
                retained = checked(retained - capacity + next);
                capacity = next;
            }
        }

        async Task<bool> ReadAlternativeAsync(XmlPart source, AlternativeText metadata)
        {
            var reader = source.Reader;
            var title = source.Is(Svg, "title");
            if (!title && !source.Is(Svg, "desc")) { return false; }
            if ((title ? metadata.Title : metadata.Description) is not null) { context.Invalid("Shape alternative text metadata is duplicated."); }
            source.CheckAttributes();
            var value = new StringBuilder();
            var depth = reader.Depth;
            if (!reader.IsEmptyElement)
            {
                while (await source.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (reader.NodeType == XmlNodeType.Element)
                    { source.Unsupported("Shape alternative text markup and its content are omitted."); await source.SkipElementAsync().ConfigureAwait(false); }
                    else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                    {
                        int count;
                        while ((count = await source.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                        {
                            context.Grow(memory, checked(retained + (value.Length + (long)count) * 8));
                            value.Append(source.TextChunk(count));
                        }
                    }
                }
            }
            Admit(value.Length * 8L);
            if (title) { metadata.Title = value.ToString(); } else { metadata.Description = value.ToString(); }
            return true;
        }

        ShapeHeader ReadHeader()
        {
            var kind = r.LocalName;
            var name = r.GetAttribute("name", Draw) ?? (kind switch { "g" => "Group", "connector" => "Connector", _ => "Shape" });
            Admit(checked(1024 + name.Length * 8L));
            var style = styles.Find(r.GetAttribute("style-name", Draw), stylesDocument);
            var orderText = r.GetAttribute("z-index", Draw);
            var order = 0U;
            if (orderText is not null && !uint.TryParse(orderText.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out order))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The drawing order exceeds the native unsigned integer range."); }
            return new(kind, name, style, order);
        }

        WordDrawingMember Member(ShapeHeader header, AlternativeText metadata, WordDrawingBox box, WordDrawingContent content)
            => new(images.NextDrawingId(), header.Name, metadata.Title, metadata.Description, box, content);

        int? Length(string attribute, bool negative) => r.GetAttribute(attribute, Svg) is { } value && OdfDrawingLength.Read(value, negative, context) is { } length
            ? Coordinate(length) : null;
        decimal Required(string attribute, bool negative)
        {
            var value = r.GetAttribute(attribute, Svg);
            if (value is null) { context.Invalid("A line or radial shape is missing a geometry coordinate."); }
            if (!OdfDrawingLength.TryReadValue(value, context, out var result))
            { xml.Unsupported("A relative shape coordinate has no qualified mapping and uses zero."); return 0; }
            if (!negative && result < 0) { context.Invalid("A shape radius must not be negative."); }
            return result;
        }
        WordDrawingBox Bounds(decimal x, decimal y, decimal width, decimal height)
            => new(Coordinate(x), Coordinate(y), Coordinate(width), Coordinate(height));
        int Coordinate(decimal value)
        {
            if (value < int.MinValue || value > int.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Document shape geometry exceeds the native coordinate range."); }
            return (int)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
        }
        void Admit(long bytes) { retained = checked(retained + bytes); context.Grow(memory, retained); }
    }

    private sealed record ShapeHeader(string Kind, string Name, GraphicFormat Format, uint Order);
    private sealed class AlternativeText
    {
        public string? Title { get; set; }
        public string? Description { get; set; }
    }
    private sealed class PendingGroup(ShapeHeader header, int depth, long startBytes)
    {
        public ShapeHeader Header { get; } = header;
        public int Depth { get; } = depth;
        public long StartBytes { get; } = startBytes;
        public AlternativeText Metadata { get; } = new();
        public List<WordDrawingMember> Members { get; } = [];
        public long Left { get; private set; } = long.MaxValue;
        public long Top { get; private set; } = long.MaxValue;
        public long Right { get; private set; } = long.MinValue;
        public long Bottom { get; private set; } = long.MinValue;
        public bool HasConnectors { get; private set; }
        public int IdentifiedMembers { get; private set; }
        public void Add(WordDrawingMember member)
        {
            var box = member.Box;
            if (member.Content is WordConnector connector)
            {
                HasConnectors = true;
                var route = connector.Source.Route;
                Left = Math.Min(Left, route.Minimum.X); Top = Math.Min(Top, route.Minimum.Y);
                Right = Math.Max(Right, route.Maximum.X); Bottom = Math.Max(Bottom, route.Maximum.Y);
            }
            else
            {
                Left = Math.Min(Left, box.X); Top = Math.Min(Top, box.Y);
                Right = Math.Max(Right, (long)box.X + box.Width); Bottom = Math.Max(Bottom, (long)box.Y + box.Height);
            }
            if (member.SourceId is not null) { IdentifiedMembers++; }
            Members.Add(member);
        }
    }
}
