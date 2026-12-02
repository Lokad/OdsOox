using System.Xml;

namespace Lokad.OdsOox;

internal static class WriterBodyTextStyle
{
    public const string SourceKey = "Text_20_body";
    public const string SourceName = "Text body";
    public const string NativeName = "Body Text";
    public const string StandardName = "Standard";
    public const string NormalName = "Normal";
    private const string Office = OdfPackage.Office;
    private const string Style = OdtStyleReader.Style;

    public static async Task<(bool BodyText, bool Standard, bool StandardSingleSpacing, bool? ContentFontAliasesAbsent)> InspectAsync(
        OdfPackage package, ConversionContext context)
    {
        var standard = false;
        var body = false;
        var bodyNames = true;
        var plainStandard = false;
        var normalEligible = true;
        var standardSingleSpacing = false;
        var normalStyles = false;
        var normalContent = false;
        var fonts = new ContentFontAliases();
        var available = await ProbeAsync(context, async probe =>
        {
            var bodyStyles = await package.ReadNestedPartAsync("styles.xml", probe, xml => ReadPartAsync(xml, true)).ConfigureAwait(false);
            if (!bodyStyles && !normalStyles) { return false; }
            var bodyContent = await package.ReadNestedPartAsync("content.xml", probe, xml => ReadPartAsync(xml, false)).ConfigureAwait(false);
            return bodyStyles && bodyContent;
        }).ConfigureAwait(false);
        return (available, normalStyles && normalContent, standardSingleSpacing, fonts.Absent);

        async Task<bool> ReadPartAsync(XmlPart xml, bool document)
        {
            var expectedRoot = document ? "document-styles" : "document-content";
            var root = false;
            var named = false;
            var automatic = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (!root)
                {
                    if (!xml.Is(Office, expectedRoot)) { return false; }
                    root = true;
                    continue;
                }
                if (reader.Depth != 1) { return false; }
                if (!document) { fonts.ObserveSection(xml); }
                // The normal parser accepts a first automatic-style container later in the part.
                // Its scope is known here only when that container was already read.
                if (xml.Is(Office, "body"))
                {
                    if (!document && automatic && normalStyles && normalEligible)
                    { normalContent = await HasNoIndexRemainderAsync(xml, false, standardSingleSpacing).ConfigureAwait(false); }
                    return !document && automatic && bodyNames;
                }
                if (xml.Is(Office, "master-styles"))
                {
                    if (document && named && automatic && plainStandard && normalEligible)
                    { normalStyles = await HasNoIndexRemainderAsync(xml, true, standardSingleSpacing).ConfigureAwait(false); }
                    return document && named && automatic && standard && body && bodyNames;
                }
                if (xml.Is(Office, "styles"))
                {
                    if (!document || named || !await ReadDeclarationsAsync(xml, true, false).ConfigureAwait(false)) { return false; }
                    named = true;
                }
                else if (xml.Is(Office, "automatic-styles"))
                {
                    if (automatic || !await ReadDeclarationsAsync(xml, false, !document).ConfigureAwait(false)) { return false; }
                    automatic = true;
                }
                else { await xml.SkipElementAsync().ConfigureAwait(false); }
            }
            return document && named && standard && body && bodyNames;
        }

        async Task<bool> ReadDeclarationsAsync(XmlPart xml, bool named, bool checkFonts)
        {
            var reader = xml.Reader;
            if (reader.IsEmptyElement) { return true; }
            var depth = reader.Depth;
            var paragraphDefaults = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return true; }
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (checkFonts) { fonts.ObserveStyle(reader); }
                if (reader.Depth == depth + 1)
                {
                    if (normalEligible)
                    {
                        paragraphDefaults = xml.Is(Style, "default-style") && reader.GetAttribute("family", Style) == "paragraph";
                        if (xml.Is(Style, "style")) { ObserveStandard(xml, named); }
                    }
                    if (bodyNames && xml.Is(Style, "style") && !CheckStyle(reader, named))
                    { bodyNames = false; if (!normalEligible) { return false; } }
                }
                if (normalEligible && paragraphDefaults && reader.Depth == depth + 2 && xml.Is(Style, "paragraph-properties"))
                {
                    var (eligible, singleSpacing) = DefaultLayout(reader, context.CancellationToken);
                    normalEligible = eligible;
                    standardSingleSpacing |= singleSpacing;
                }
                if (standardSingleSpacing && xml.Is(Style, "page-layout-properties")
                    && reader.GetAttribute("layout-grid-mode", Style) is { } grid && grid != "none") { normalEligible = false; }
                if (xml.Is(Style, "paragraph-properties") && reader.GetAttribute("contextual-spacing", Style) is { } contextual
                    && (!OdtStyleReader.TryContextualSpacing(contextual, out var enabled) || enabled))
                { normalEligible = false; return false; }
            }
            return false;
        }

        void ObserveStandard(XmlPart xml, bool named)
        {
            var reader = xml.Reader;
            var key = reader.GetAttribute("name", Style);
            var display = reader.GetAttribute("display-name", Style);
            if (!IsStandardLabel(key) && !IsStandardLabel(display)) { return; }
            if (plainStandard || !named || !IsPlainStandard(xml)) { normalEligible = false; }
            else { plainStandard = true; }
        }

        bool CheckStyle(XmlReader reader, bool named)
        {
            var family = reader.GetAttribute("family", Style);
            if (family is not ("paragraph" or "text")) { return true; }
            var key = reader.GetAttribute("name", Style);
            var name = reader.GetAttribute("display-name", Style) ?? key;
            if (named && family == "paragraph" && key == SourceKey)
            {
                if (body) { return false; }
                body = true;
                return true;
            }
            if (named && family == "paragraph" && key == "Standard")
            {
                if (standard || name != "Standard") { return false; }
                standard = true;
            }
            return !string.Equals(name, SourceName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, NativeName, StringComparison.OrdinalIgnoreCase)
                && (named || family != "paragraph" || reader.GetAttribute("parent-style-name", Style) != SourceKey);
        }
    }

    public static bool IsPlainStandard(XmlPart xml)
        => xml.Reader.IsEmptyElement && xml.Reader.GetAttribute("name", Style) == StandardName
            && xml.Reader.GetAttribute("family", Style) == "paragraph" && xml.Reader.GetAttribute("class", Style) == "text"
            && xml.FirstUnsupportedAttribute((Style, "name"), (Style, "family"), (Style, "class")) is null;

    private static bool IsStandardLabel(string? value)
        => string.Equals(value, StandardName, StringComparison.OrdinalIgnoreCase) || string.Equals(value, NormalName, StringComparison.OrdinalIgnoreCase);

    private static (bool Eligible, bool SingleSpacing) DefaultLayout(XmlReader reader, CancellationToken cancellationToken)
    {
        const string fo = OdtStyleReader.Fo;
        if (reader.GetAttribute("margin", fo) is not null || reader.GetAttribute("margin-left", fo) is not null
            || reader.GetAttribute("margin-right", fo) is not null || reader.GetAttribute("text-indent", fo) is not null
            || reader.GetAttribute("line-spacing", Style) is not null || reader.GetAttribute("line-height-at-least", Style) is not null
            || reader.GetAttribute("auto-text-indent", Style) is not null) { return default; }
        var before = reader.GetAttribute("margin-top", fo);
        var after = reader.GetAttribute("margin-bottom", fo);
        var height = reader.GetAttribute("line-height", fo);
        if (before is null && after is null && height is null) { return (true, false); }
        var single = height.AsSpan().Trim(" \t\r\n") is "100%"
            && IsZero(before.AsSpan().Trim(" \t\r\n"), cancellationToken)
            && IsZero(after.AsSpan().Trim(" \t\r\n"), cancellationToken);
        return (single, single);

        static bool IsZero(ReadOnlySpan<char> value, CancellationToken token)
            => OdfLexical.LengthUnit(value) != OdfLengthUnit.Unknown && OdfLexical.IsLength(value, token)
                && value[..^2].IndexOfAnyInRange('1', '9') < 0;
    }

    private static async Task<bool> HasNoIndexRemainderAsync(XmlPart xml, bool document, bool standardSingleSpacing)
    {
        try
        {
            var closed = false;
            var body = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 0) { closed = true; }
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (reader.Depth == 1
                    || reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "table-of-content" or "index-source-style") { return false; }
                if (standardSingleSpacing && reader.NamespaceURI == OdfPackage.Text)
                {
                    if (reader.LocalName == "tracked-changes" && !reader.IsEmptyElement) { return false; }
                    if (reader.LocalName is "p" or "h" && reader.GetAttribute("style-name", OdfPackage.Text) == StandardName
                        && (document || reader.Depth != 3 || reader.LocalName != "p")) { return false; }
                }
                if (!document && reader.Depth == 2)
                {
                    if (body || !xml.Is(Office, "text")) { return false; }
                    body = true;
                }
            }
            return closed && (document || body);
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.InvalidInput)
        { /* Only the normal reader reports malformed content. The Body Text prologue was already checked. */ }
        return false;
    }

    public static Task<bool> ContentFontAliasesAbsentAsync(OdfPackage package, ConversionContext context)
        => ProbeAsync(context, probe => package.ReadNestedPartAsync("content.xml", probe, ReadAsync));

    private static async Task<bool> ReadAsync(XmlPart xml)
    {
        var fonts = new ContentFontAliases();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (reader.Depth == 0)
            {
                if (!xml.Is(Office, "document-content")) { return false; }
            }
            else if (reader.Depth == 1)
            {
                fonts.ObserveSection(xml);
                if (fonts.Absent is { } absent) { return absent; }
                if (!xml.Is(Office, "automatic-styles")) { await xml.SkipElementAsync().ConfigureAwait(false); }
            }
            else
            {
                fonts.ObserveStyle(reader);
                if (fonts.Absent is false) { return false; }
            }
        }
        return false;
    }

    private struct ContentFontAliases
    {
        private int section;
        public bool? Absent { get; private set; }

        public void ObserveSection(XmlPart xml)
        {
            if (Absent.HasValue) { return; }
            if (section == 0 && xml.Is(Office, "scripts") && xml.Reader.IsEmptyElement) { section = 1; }
            else if (section <= 1 && xml.Is(Office, "font-face-decls")) { section = 2; }
            else if (section == 2 && xml.Is(Office, "automatic-styles")) { section = 3; }
            else { Absent = section == 3 && xml.Is(Office, "body"); }
        }

        public void ObserveStyle(XmlReader reader)
        {
            if (Absent.HasValue) { return; }
            if (reader.GetAttribute("font-name", Style) is not null || reader.GetAttribute("font-name-asian", Style) is not null
                || reader.GetAttribute("font-name-complex", Style) is not null) { Absent = false; }
        }
    }

    private static async Task<bool> ProbeAsync(ConversionContext context, Func<ConversionContext, Task<bool>> read)
    {
        var probe = new ConversionContext(UnsupportedContentHandling.Strict, ProbeSink.Instance, context.CancellationToken);
        try { return await read(probe).ConfigureAwait(false); }
        catch (ConversionException error) when (error.Failure == ConversionFailure.InvalidInput)
        {
            // Only the normal parser diagnoses invalid source in document order.
            return false;
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.ResourceLimit)
        {
            var originalPart = context.Part;
            context.Part = error.Diagnostic.Part;
            try { context.Fail(error.Failure, error.Diagnostic.Code, error.Diagnostic.Message); }
            finally { context.Part = originalPart; }
            throw;
        }
    }

    private sealed class ProbeSink : IConversionDiagnosticSink
    {
        public static ProbeSink Instance { get; } = new();
        public void Report(ConversionDiagnostic diagnostic) { }
    }
}
