
using System.Xml;

namespace Lokad.OdsOox;

internal enum NoteStartMarker : byte { Block, Diamond }

internal sealed class NoteStartMarkers(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Office = OdfPackage.Office;
    private const string Style = OdsStyleReader.Style;
    private const string Draw = OdsDrawingReader.Draw;
    private const string Table = OdfPackage.Table;
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    private Dictionary<string, Use>? styles;
    private Dictionary<string, Definition>? definitions;
    private IMemoryReservation? memory;
    private ConversionContext? probe;
    private string? graphicStyle;
    private bool automatic, root, body, parent, earlyMarkerReference, earlyStyleReference, graphicDefaults, checkedStyles;
    private int notePath;
    private Use? firstNote;
    private bool noteSeenInCell;

    public bool Observe(XmlReader reader)
    {
        var depth = reader.Depth;
        if (!body)
        {
            if (depth == 0) { root = Is(reader, Office, "document-content"); }
            if (!root) { return true; }
            if (depth == 1)
            {
                automatic = Is(reader, Office, "automatic-styles");
                graphicStyle = null;
                body = Is(reader, Office, "body");
                if (body && styles is null) { return true; }
            }
            else if (depth == 2)
            {
                graphicStyle = automatic && IsGraphicStyle(reader) ? reader.GetAttribute("name", Style) : null;
                parent = reader.GetAttribute("parent-style-name", Style) is not null;
                graphicDefaults |= IsGraphicDefault(reader);
            }
            else if (depth == 3 && graphicStyle is not null && Is(reader, Style, "graphic-properties")
                && Track(reader, graphicStyle))
            {
                ShareMarker(reader.GetAttribute("marker-end", Draw));
                return false;
            }
        }

        ShareMarker(reader.GetAttribute("marker-start", Draw));
        ShareMarker(reader.GetAttribute("marker-end", Draw));
        if (Is(reader, Draw, "marker")) { ShareMarker(reader.GetAttribute("name", Draw)); }
        var name = reader.GetAttribute("style-name", Draw);
        if (!body && name is not null)
        {
            if (styles?.TryGetValue(name, out var owner) == true) { owner.Shared = true; }
            else { earlyStyleReference = true; }
        }
        if (styles is null) { return false; }
        ShareStyle(reader.GetAttribute("parent-style-name", Style));
        ShareStyle(reader.GetAttribute("apply-style-name", Style));
        if (!body) { return false; }

        notePath = Math.Min(notePath, depth - 1);
        if (notePath == depth - 1 && (depth, reader.NamespaceURI, reader.LocalName) is
            (1, Office, "body") or (2, Office, "spreadsheet") or (3, Table, "table")
            or (4, Table, "table-row") or (5, Table, "table-cell"))
        { notePath = depth; }
        if (depth <= 5) { firstNote = null; noteSeenInCell = false; }

        var use = name is not null && styles.TryGetValue(name, out var item) ? item : null;
        if (Is(reader, Office, "annotation") && depth > 5 && notePath == 5)
        {
            if (noteSeenInCell)
            {
                if (firstNote is not null) { firstNote.Shared = true; }
                if (use is not null) { use.Shared = true; }
            }
            else if (use is not null)
            {
                if (depth == 6) { use.Seen = true; firstNote = use; }
                else { use.Shared = true; }
            }
            noteSeenInCell = true;
        }
        else if (use is not null) { use.Shared = true; }
        return false;
    }

    private bool Track(XmlReader reader, string style)
    {
        if (reader.GetAttribute("marker-start", Draw) is not { Length: > 0 } marker
            || reader.GetAttribute("marker-start-center", Draw) is not { } center
            || !OdfLexical.TryBoolean(center, out var centered)
            || reader.GetAttribute("marker-end", Draw) is not null
            || reader.GetAttribute("stroke", Draw) is not (null or "solid")
            || !string.Equals(reader.GetAttribute("stroke-color", Svg), "#000000", StringComparison.OrdinalIgnoreCase)
            || reader.GetAttribute("stroke-opacity", Svg) is not null
            || reader.GetAttribute("mirror", Style) is not null
            || !MatchesWidth(reader.GetAttribute("marker-start-width", Draw), reader.GetAttribute("stroke-width", Svg), centered, out var strokeWidth))
        { return false; }

        if (styles?.TryGetValue(style, out var existing) == true) { existing.Shared = true; return false; }
        var bytes = checked((memory?.Bytes ?? 0L) + 768L + (style.Length + (long)marker.Length) * 4L);
        if (memory is null) { memory = context.Reserve(budget, bytes); }
        else { context.Grow(memory, bytes); }
        styles ??= new(StringComparer.Ordinal);
        definitions ??= new(StringComparer.Ordinal);
        if (!definitions.TryGetValue(marker, out var definition)) { definitions.Add(marker, definition = new()); }
        styles.Add(style, new(definition, centered ? NoteStartMarker.Diamond : NoteStartMarker.Block, strokeWidth, !parent) { Shared = earlyStyleReference });
        return true;
    }

    public async Task CheckStylesAsync(OdfPackage package)
    {
        if (styles is null || !styles.Values.Any(use => use is { Seen: true, Shared: false })) { Dispose(); return; }
        // The ordinary reader still owns XML and package diagnostics. This read only qualifies
        // the narrowly supported marker definitions and checks for external ownership.
        try { checkedStyles = await package.ReadNestedPartAsync("styles.xml", Probe, ReadStylesAsync).ConfigureAwait(false); }
        catch (ConversionException error) when (error.Failure == ConversionFailure.InvalidInput) { }
        catch (ConversionException error) when (error.Failure == ConversionFailure.ResourceLimit)
        {
            var part = context.Part;
            context.Part = error.Diagnostic.Part;
            try { context.Fail(error.Failure, error.Diagnostic.Code, error.Diagnostic.Message); }
            finally { context.Part = part; }
            throw;
        }

        if (!checkedStyles) { Dispose(); return; }
        foreach (var use in styles.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (use is { Seen: false } or { Shared: true } or { DirectStroke: false } || use.Marker != use.Definition.Marker)
            { use.Definition.Shared = true; }
        }
        if (!styles.Values.Any(Admits)) { Dispose(); }
    }

    private async Task<bool> ReadStylesAsync(XmlPart xml)
    {
        var known = definitions;
        if (known is null) { return false; }
        var common = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            var depth = reader.Depth;
            if (depth == 0 && !Is(reader, Office, "document-styles")) { return false; }
            if (depth == 1) { common = Is(reader, Office, "styles"); }
            if (IsGraphicDefault(reader)) { graphicDefaults = true; }
            if (IsGraphicStyle(reader)) { ShareStyle(reader.GetAttribute("name", Style)); }
            ShareStyle(reader.GetAttribute("style-name", Draw));
            ShareStyle(reader.GetAttribute("parent-style-name", Style));
            ShareStyle(reader.GetAttribute("apply-style-name", Style));
            ShareMarker(reader.GetAttribute("marker-start", Draw), fromStyles: true);
            ShareMarker(reader.GetAttribute("marker-end", Draw), fromStyles: true);
            if (!Is(reader, Draw, "marker") || reader.GetAttribute("name", Draw) is not { } name
                || !known.TryGetValue(name, out var definition)) { continue; }

            if (definition.Seen) { definition.Marker = null; definition.Shared = true; continue; }
            definition.Seen = true;
            if (!common || depth != 2 || !reader.IsEmptyElement || HasOtherMarkerAttributes(reader)) { continue; }
            definition.Marker = (reader.GetAttribute("viewBox", Svg), reader.GetAttribute("d", Svg)) switch
            {
                ("0 0 300 300", "M150 0l150 300h-300z") => NoteStartMarker.Block,
                ("0 0 500 500", "M250 0l250 250-250 250-250-250z") => NoteStartMarker.Diamond,
                _ => null
            };
        }
        return true;
    }

    public NoteStartMarker? Get(string? name, long? strokeWidth)
        => name is not null && styles?.TryGetValue(name, out var use) == true && Admits(use)
            && use.StrokeWidth == (strokeWidth ?? 0L) ? use.Marker : null;

    public bool AdmitsLocalDeclaration(string? name)
        => !graphicDefaults && name is not null && styles?.TryGetValue(name, out var use) == true
            && use.DirectStroke && Admits(use);

    public bool AdmitsMarkerDeclaration(string? name)
        => !graphicDefaults && !earlyMarkerReference && name is not null && definitions?.TryGetValue(name, out var definition) == true
            && checkedStyles && definition is { Marker: not null, Shared: false };

    private bool Admits(Use use) => checkedStyles && use is { Seen: true, Shared: false } && use.Marker == use.Definition.Marker;

    private void ShareStyle(string? name)
    {
        if (name is not null && styles?.TryGetValue(name, out var use) == true) { use.Shared = true; }
    }

    private void ShareMarker(string? name, bool fromStyles = false)
    {
        if (name is null or "") { return; }
        if (definitions?.TryGetValue(name, out var definition) == true) { definition.Shared = true; }
        else if (!fromStyles) { earlyMarkerReference = true; }
    }

    private ConversionContext Probe => probe ??= new(UnsupportedContentHandling.Strict, QuietDiagnostics.Instance, context.CancellationToken);

    private bool MatchesWidth(string? markerWidth, string? lineWidth, bool centered, out long strokeWidth)
    {
        strokeWidth = 0;
        try
        {
            if (lineWidth is not null)
            {
                if (!OdfDrawingLength.TryReadValue(lineWidth, Probe, out var lineEmu, "A marker stroke width") || lineEmu < 0)
                { return false; }
                strokeWidth = (long)decimal.Round(lineEmu, 0, MidpointRounding.AwayFromZero);
                if (lineEmu > 0 && HundredthMillimeters(strokeWidth) == 0) { return false; }
            }
            // Native arrow width follows the stroke above the editor's hairline floor.
            var expected = (HundredthMillimeters(strokeWidth), centered) switch
            {
                (0, false) or (35, false) => 210,
                (0, true) => 350,
                (80, false) => 240,
                (80, true) => 400,
                _ => 0
            };
            return expected != 0 && OdfDrawingLength.TryReadValue(markerWidth, Probe, out var markerEmu, "A marker width")
                && HundredthMillimeters(markerEmu) == expected;
        }
        catch (ConversionException error) when (error.Failure is ConversionFailure.InvalidInput or ConversionFailure.UnsupportedInput)
        {
            // Preserve the usual unsupported-attribute diagnostic for unqualified widths.
            return false;
        }
    }

    private static decimal HundredthMillimeters(decimal emu) => decimal.Round(emu / 360m, 0, MidpointRounding.AwayFromZero);

    private static bool HasOtherMarkerAttributes(XmlReader reader)
    {
        var other = false;
        while (reader.MoveToNextAttribute())
        {
            var ns = reader.NamespaceURI;
            if (ns == "http://www.w3.org/2000/xmlns/" || ns == Draw && reader.LocalName is "name" or "display-name"
                || ns == Svg && reader.LocalName is "viewBox" or "d") { continue; }
            other = true;
            break;
        }
        reader.MoveToElement();
        return other;
    }

    private static bool IsGraphicStyle(XmlReader reader) => Is(reader, Style, "style") && reader.GetAttribute("family", Style) == "graphic";
    private static bool IsGraphicDefault(XmlReader reader) => Is(reader, Style, "default-style") && reader.GetAttribute("family", Style) == "graphic";
    private static bool Is(XmlReader reader, string ns, string local) => reader.NamespaceURI == ns && reader.LocalName == local;
    public void Dispose()
    {
        styles = null;
        definitions = null;
        graphicStyle = null;
        firstNote = null;
        memory?.Dispose();
        memory = null;
        probe = null;
    }

    private sealed class Use(Definition definition, NoteStartMarker marker, long strokeWidth, bool directStroke)
    {
        public Definition Definition { get; } = definition;
        public NoteStartMarker Marker { get; } = marker;
        public long StrokeWidth { get; } = strokeWidth;
        public bool DirectStroke { get; } = directStroke;
        public bool Seen { get; set; }
        public bool Shared { get; set; }
    }

    private sealed class Definition
    {
        public NoteStartMarker? Marker { get; set; }
        public bool Seen { get; set; }
        public bool Shared { get; set; }
    }

    private sealed class QuietDiagnostics : IConversionDiagnosticSink
    {
        public static QuietDiagnostics Instance { get; } = new();
        public void Report(ConversionDiagnostic diagnostic) { }
    }
}
