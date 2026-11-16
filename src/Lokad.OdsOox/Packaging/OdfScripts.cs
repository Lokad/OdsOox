using System.Xml;

namespace Lokad.OdsOox;

// Empty script/event registries have no behavior to translate. Payloads retain
// diagnosed omission through the ordinary XML reader; nothing is executed.
internal static class OdfScripts
{
    public static Task ReadAsync(XmlPart xml, ConversionContext context) => ReadContainerAsync(xml, true, context);

    private static async Task ReadContainerAsync(XmlPart xml, bool scripts, ConversionContext context)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth; var events = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (scripts && xml.Is(OdfPackage.Office, "event-listeners"))
            {
                if (events) { context.Invalid("The document event-listener collection is duplicated."); }
                events = true;
                await ReadContainerAsync(xml, false, context).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("Scripts, event bindings and other script-registry payloads have no conversion mapping and are omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                { if (xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") >= 0) { context.Invalid("Unexpected text outside a script or event binding."); } }
            }
        }
    }
}
