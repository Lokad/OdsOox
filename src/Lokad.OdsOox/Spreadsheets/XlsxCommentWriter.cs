using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class XlsxCommentWriter(SpreadsheetStyles styles, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Vml = "urn:schemas-microsoft-com:vml";
    private const string Office = "urn:schemas-microsoft-com:office:office";
    private const string Excel = "urn:schemas-microsoft-com:office:excel";

    public async Task CommentsAsync(XmlWriter writer, SheetComments comments)
    {
        await writer.WriteStartElementAsync(null, "comments", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "authors", Main).ConfigureAwait(false);
        foreach (var author in comments.Authors)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "author", Main).ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, author).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "commentList", Main).ConfigureAwait(false);
        foreach (var placement in comments.Placements)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var note = placement.Comment;
            await writer.WriteStartElementAsync(null, "comment", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "ref", null, XlsxWriter.Address(placement.Column, placement.Row)).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "authorId", null, placement.Author.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "text", Main).ConfigureAwait(false);
            if (note.Runs.Count == 0) { await RunAsync(note.Text, new()).ConfigureAwait(false); }
            else
            {
                foreach (var run in note.Runs)
                { context.CancellationToken.ThrowIfCancellationRequested(); await RunAsync(note.Text.Substring(run.Start, run.Length), run.Font).ConfigureAwait(false); }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        async Task RunAsync(string value, FontPatch patch)
        {
            await writer.WriteStartElementAsync(null, "r", Main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "rPr", Main).ConfigureAwait(false);
            await XlsxStyleWriter.WriteFontAsync(writer, styles.HeaderFont(SpreadsheetStyles.InitialFont, patch), true).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "t", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    public async Task VmlAsync(XmlWriter writer, SheetComments comments)
    {
        await writer.WriteStartElementAsync(null, "xml", null).ConfigureAwait(false);
        await writer.WriteStartElementAsync("v", "shapetype", Vml).ConfigureAwait(false);
        await Attribute("id", "_x0000_t202").ConfigureAwait(false);
        await Attribute("coordsize", "21600,21600").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("o", "spt", Office, "202").ConfigureAwait(false);
        await Attribute("path", "m,l,21600l21600,21600l21600,xe").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        var id = 1025L;
        foreach (var placement in comments.Placements)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var note = placement.Comment;
            await writer.WriteStartElementAsync("v", "shape", Vml).ConfigureAwait(false);
            await Attribute("id", "_x0000_s" + id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); id++;
            await Attribute("type", "#_x0000_t202").ConfigureAwait(false);
            var x = note.X ?? placement.Column * 48m + 9; var y = note.Y ?? (placement.Row - 1) * 15m + 2;
            await Attribute("style", "position:absolute;margin-left:" + Point(x) + ";margin-top:" + Point(y)
                + ";width:" + Point(note.Width) + ";height:" + Point(note.Height) + ";visibility:" + (note.Visible ? "visible" : "hidden")).ConfigureAwait(false);
            await Attribute("fillcolor", "#ffffe1").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("o", "insetmode", Office, "auto").ConfigureAwait(false);
            await writer.WriteStartElementAsync("v", "textbox", Vml).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "div", null).ConfigureAwait(false);
            await Attribute("style", "text-align:" + note.Alignment.ToLowerInvariant()).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteStartElementAsync("x", "ClientData", Excel).ConfigureAwait(false);
            await Attribute("ObjectType", "Note").ConfigureAwait(false);
            await Value("AutoFill", "False").ConfigureAwait(false);
            await Value("TextVAlign", "Top").ConfigureAwait(false);
            await Value("TextHAlign", note.Alignment).ConfigureAwait(false);
            await Value("Row", (placement.Row - 1).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await Value("Column", (placement.Column - 1).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            if (note.Visible) { await Value("Visible", "").ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        async Task Value(string name, string value)
        {
            await writer.WriteStartElementAsync("x", name, Excel).ConfigureAwait(false);
            if (value.Length != 0) { await writer.WriteStringAsync(value).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        static string Point(decimal value) => value.ToString(CultureInfo.InvariantCulture) + "pt";
    }
}
