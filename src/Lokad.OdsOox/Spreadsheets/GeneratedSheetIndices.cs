using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

// Keep a live, numeric index for each auxiliary sheet in column B of the first
// auxiliary sheet. The list stays valid when authored sheets move around them.
internal sealed class GeneratedSheetIndices(IReadOnlyList<string> sheets, int authored, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private int Count => sheets.Count - authored;

    public async Task WriteCellAsync(XmlWriter writer, int row)
    {
        if (row > Count) { return; }
        context.CancellationToken.ThrowIfCancellationRequested();
        var index = authored + row;
        var sheet = OpenFormula.QuoteSheet(sheets[index - 1]);
        await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, "B" + row.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteElementStringAsync(null, "f", Main, $"_xlfn.SHEET({sheet}!$A$1)").ConfigureAwait(false);
        await writer.WriteElementStringAsync(null, "v", Main, index.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public async Task WriteRemainingRowsAsync(XmlWriter writer, int lastRow)
    {
        for (var row = lastRow + 1; row <= Count; row++)
        {
            await writer.WriteStartElementAsync(null, "row", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, row.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await WriteCellAsync(writer, row).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }
}
