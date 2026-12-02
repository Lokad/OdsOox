using System.Xml;

namespace Lokad.OdsOox;

internal static class WriterBodyTextStyle
{
    public const string SourceKey = "Text_20_body";
    public const string SourceName = "Text body";
    public const string NativeName = "Body Text";
    private const string Office = OdfPackage.Office;
    private const string Style = OdtStyleReader.Style;

    public static async Task<bool> IsAvailableAsync(OdfPackage package, ConversionContext context)
    {
        var standard = false;
        var body = false;
        var probe = new ConversionContext(UnsupportedContentHandling.Strict, ProbeSink.Instance, context.CancellationToken);
        try
        {
            return await package.ReadNestedPartAsync("styles.xml", probe, xml => ReadPartAsync(xml, true)).ConfigureAwait(false)
                && await package.ReadNestedPartAsync("content.xml", probe, xml => ReadPartAsync(xml, false)).ConfigureAwait(false);
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.InvalidInput)
        {
            // Only the normal parser diagnoses invalid source in document order.
            return false;
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.ResourceLimit)
        {
            var part = context.Part;
            context.Part = error.Diagnostic.Part;
            try { context.Fail(error.Failure, error.Diagnostic.Code, error.Diagnostic.Message); }
            finally { context.Part = part; }
            throw;
        }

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
                // The normal parser accepts a first automatic-style container later in the part.
                // Its scope is known here only when that container was already read.
                if (xml.Is(Office, "body")) { return !document && automatic; }
                if (xml.Is(Office, "master-styles")) { return document && named && automatic && standard && body; }
                if (xml.Is(Office, "styles"))
                {
                    if (!document || named || !await ReadDeclarationsAsync(xml, true).ConfigureAwait(false)) { return false; }
                    named = true;
                }
                else if (xml.Is(Office, "automatic-styles"))
                {
                    if (automatic || !await ReadDeclarationsAsync(xml, false).ConfigureAwait(false)) { return false; }
                    automatic = true;
                }
                else { await xml.SkipElementAsync().ConfigureAwait(false); }
            }
            return document && named && standard && body;
        }

        async Task<bool> ReadDeclarationsAsync(XmlPart xml, bool named)
        {
            var reader = xml.Reader;
            if (reader.IsEmptyElement) { return true; }
            var depth = reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return true; }
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (reader.Depth == depth + 1 && xml.Is(Style, "style") && !CheckStyle(reader, named)) { return false; }
                if (xml.Is(Style, "paragraph-properties") && reader.GetAttribute("contextual-spacing", Style) is { } contextual
                    && (!OdtStyleReader.TryContextualSpacing(contextual, out var enabled) || enabled)) { return false; }
            }
            return false;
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

    private sealed class ProbeSink : IConversionDiagnosticSink
    {
        public static ProbeSink Instance { get; } = new();
        public void Report(ConversionDiagnostic diagnostic) { }
    }
}
