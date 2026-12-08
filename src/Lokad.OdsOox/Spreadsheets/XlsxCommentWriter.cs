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
            var previous = TextScript.Latin;
            if (note.Runs.Count == 0) { _ = await XlsxRichText.WriteAsync(writer, note.Text, 0, note.Text.Length, FontSet.Initial, previous, styles.HasScriptFonts, context).ConfigureAwait(false); }
            else
            {
                foreach (var run in note.Runs)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var font = run.Font;
                    if (run.Start != 0 && note.ContinuationFont is { } continuation)
                    { font = font == FontPatch.Empty ? continuation : continuation.Overlay(font); }
                    previous = await XlsxRichText.WriteAsync(writer, note.Text, run.Start, run.Length,
                        styles.HeaderFonts(FontSet.Initial, font), previous, styles.HasScriptFonts, context).ConfigureAwait(false);
                }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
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
            if (note.StrokeDisabled) { await Attribute("stroked", "f").ConfigureAwait(false); }
            else if (note is { StrokeColor: { } stroke, StrokeWidth: > 0 and { } rgbWidth })
            {
                // XLSX notes use the shape-level RGB and physical width from Excel's own saves.
                await Attribute("stroked", "t").ConfigureAwait(false);
                await Attribute("strokecolor", "#" + stroke[2..].ToLowerInvariant()).ConfigureAwait(false);
                await Attribute("strokeweight", (rgbWidth / 36000m).ToString("0.######", CultureInfo.InvariantCulture) + "mm").ConfigureAwait(false);
            }
            await Attribute("id", "_x0000_s" + id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); id++;
            await Attribute("type", "#_x0000_t202").ConfigureAwait(false);
            var x = note.X ?? placement.Column * 48m + 9; var y = note.Y ?? (placement.Row - 1) * 15m + 2;
            await Attribute("style", "position:absolute;margin-left:" + Point(x) + ";margin-top:" + Point(y)
                + ";width:" + Point(note.Width) + ";height:" + Point(note.Height) + ";visibility:" + (note.Visible ? "visible" : "hidden")).ConfigureAwait(false);
            // Excel's legacy note parser needs the note-background color role to
            // resolve an explicit shadow RGB.
            var fill = note.Shadow is null ? "#ffffe1" : "#ffffe1 [80]";
            if (note.FillColor is { } color)
            {
                fill = "#" + color[2..].ToLowerInvariant() + (note.Shadow is null ? "" : " [80]");
            }
            await Attribute("fillcolor", fill).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("o", "insetmode", Office, "auto").ConfigureAwait(false);
            if (note.FillOpacity is { } opacity)
            {
                await writer.WriteStartElementAsync("v", "fill", Vml).ConfigureAwait(false);
                await Attribute("type", "solid").ConfigureAwait(false);
                await Attribute("opacity", (opacity / 100000m).ToString("0.#####", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (note.StartMarker is not null || note.StrokeWidth is > 0)
            {
                await writer.WriteStartElementAsync("v", "stroke", Vml).ConfigureAwait(false);
                if (note.StrokeColor is null && note.StrokeWidth is { } width && width > 0)
                { await Attribute("weight", width.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); }
                if (note.StrokeJoin is { } join) { await Attribute("joinstyle", join).ConfigureAwait(false); }
                if (note.LongOutlineDash) { await Attribute("dashstyle", "longdash").ConfigureAwait(false); }
                if (note.StartMarker is { } marker)
                {
                    var diamond = marker == NoteStartMarker.Diamond;
                    await Attribute("startarrow", diamond ? "diamond" : "block").ConfigureAwait(false);
                    await Attribute("startarrowwidth", diamond ? "wide" : "medium").ConfigureAwait(false);
                    await Attribute("startarrowlength", diamond ? "long" : "medium").ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (note.Shadow is { } shadow)
            {
                await writer.WriteStartElementAsync("v", "shadow", Vml).ConfigureAwait(false);
                await Attribute("on", "t").ConfigureAwait(false); await Attribute("type", "single").ConfigureAwait(false);
                await Attribute("color", "#" + shadow.Color[2..]).ConfigureAwait(false);
                await Attribute("opacity", (shadow.Opacity / 100000m).ToString("0.#####", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await Attribute("offset", Point(shadow.X / 12700m) + "," + Point(shadow.Y / 12700m)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteStartElementAsync("v", "textbox", Vml).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "div", null).ConfigureAwait(false);
            await Attribute("style", "text-align:" + note.Alignment.ToLowerInvariant()).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteStartElementAsync("x", "ClientData", Excel).ConfigureAwait(false);
            await Attribute("ObjectType", "Note").ConfigureAwait(false);
            await Value("AutoFill", "False").ConfigureAwait(false);
            await Value("TextVAlign", note.Vertical switch
            {
                "middle" => "Center",
                "bottom" => "Bottom",
                "justify" => "Justify",
                _ => "Top"
            }).ConfigureAwait(false);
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
