using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

// Shared settings syntax; scalar admission remains live until its consumer finishes parsing.
internal static class OdfSettings
{
    public const string Config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
    public static bool IsSet(XmlReader reader, string localName, IMemoryBudget budget, ConversionContext context)
    {
        var name = reader.GetAttribute("name", Config); if (name is null) { return false; }
        var text = name.AsSpan().Trim(); var colon = text.IndexOf(':');
        if (colon == 0 || !(colon < 0 ? text : text[(colon + 1)..]).SequenceEqual(localName)) { return false; }
        var prefix = colon < 0 ? default : text[..colon];
        using var scratch = context.Reserve(budget, checked(4096 + prefix.Length * 4L));
        return reader.LookupNamespace(prefix.ToString()) == "http://openoffice.org/2004/office";
    }
    public static async Task<ScalarValue> ReadScalarAsync(XmlPart xml, IMemoryBudget budget, ConversionContext context)
    {
        var scratch = context.Reserve(budget, 65536);
        try
        {
            var text = new StringBuilder();
            if (!xml.Reader.IsEmptyElement)
            {
                var depth = xml.Reader.Depth;
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                    if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("A scalar document setting contains an element."); }
                    if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                    {
                        int count;
                        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                        {
                            context.Grow(scratch, checked(65536 + (text.Length + (long)count) * 16));
                            text.Append(xml.TextChunk(count));
                        }
                    }
                }
            }
            return new(text.ToString(), scratch);
        }
        catch { scratch.Dispose(); throw; }
    }

    public sealed class ScalarValue(string value, IMemoryReservation reservation) : IDisposable
    {
        public string Value { get; } = value;
        public void Dispose() => reservation.Dispose();
    }
}
