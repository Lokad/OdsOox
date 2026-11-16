using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

// Only explicitly collapsing tables use this owner. Content is converted once; at most two
// native rows wait while the shared edge is resolved. Ordinary tables retain their direct path.
internal sealed class WordTableBorderRows(XmlWriter output, WordTablePatch table, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private WordTableBorderRow? pending;
    private bool first = true;

    public async Task CaptureAsync(Func<XmlWriter, WordTableBorderRow, Task> capture)
    {
        var next = new WordTableBorderRow(budget, context);
        try
        {
            await next.CaptureAsync(capture).ConfigureAwait(false);
            var cells = next.Cells;
            if (cells.Count != 0)
            {
                var left = cells[0]; left.Format = left.Format with { Left = left.Format.Left ?? table.Left };
                var right = cells[^1]; right.Format = right.Format with { Right = right.Format.Right ?? table.Right };
            }
            if (first)
            {
                foreach (var cell in cells) { cell.Format = cell.Format with { Top = cell.Format.Top ?? table.Top }; }
                first = false;
            }
            for (var index = 1; index < cells.Count; index++)
            {
                var previous = cells[index - 1]; var current = cells[index];
                var border = WordTableBorderResolution.Wider(previous.Format.Right, current.Format.Left, context);
                previous.Format = previous.Format with { Right = WordTableBorderResolution.None };
                current.Format = current.Format with { Left = border };
            }
            if (pending is { } previousRow)
            {
                WordTableBorderResolution.Resolve(previousRow.Cells, next.Cells, budget, context);
                await previousRow.WriteAsync(output).ConfigureAwait(false);
                previousRow.Dispose(); pending = null;
            }
            pending = next;
        }
        catch { next.Dispose(); throw; }
    }

    public async Task CompleteAsync()
    {
        if (pending is not { } row) { return; }
        foreach (var cell in row.Cells) { cell.Format = cell.Format with { Bottom = cell.Format.Bottom ?? table.Bottom }; }
        await row.WriteAsync(output).ConfigureAwait(false);
        row.Dispose(); pending = null;
    }

    public void Dispose() { pending?.Dispose(); pending = null; }
}

internal sealed class WordTableBorderCell(int column, WordTablePatch format, int span, string? merge, int? width)
{
    public int Column { get; } = column;
    public int Span { get; } = span;
    public string? Merge { get; } = merge;
    public int? Width { get; } = width;
    public WordTablePatch Format { get; set; } = format;
}

internal sealed class WordTableBorderRow : IDisposable
{
    private readonly IMemoryBudget budget;
    private readonly ConversionContext context;
    private readonly IMemoryReservation memory;
    private readonly XmlSnapshotBuffer bytes;
    public List<WordTableBorderCell> Cells { get; } = new(63);

    public WordTableBorderRow(IMemoryBudget budget, ConversionContext context)
    {
        this.budget = budget; this.context = context;
        memory = context.Reserve(budget, 192 * 1024);
        bytes = new(context, capacity => context.Grow(memory, checked(192 * 1024 + capacity * 4L)), "A pending collapsed table row exceeds managed buffer capacity.");
    }

    public async Task CaptureAsync(Func<XmlWriter, WordTableBorderRow, Task> capture)
    {
        await using var writer = XmlWriter.Create(bytes, new XmlWriterSettings
        { Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false, Indent = false, NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true });
        try { await capture(writer, this).ConfigureAwait(false); await writer.FlushAsync().ConfigureAwait(false); }
        catch { bytes.Abort(); throw; }
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        using var source = bytes.Open(); await using var xml = new XmlPart(source, budget, context); var cellIndex = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.Depth == 2 && reader.NamespaceURI == DocxWriter.Main && reader.LocalName == "tcPr")
                {
                    var cell = Cells[cellIndex++]; var format = cell.Format;
                    format = format with
                    {
                        Left = WordTableBorderResolution.Normalize(format.Left), Right = WordTableBorderResolution.Normalize(format.Right),
                        Top = WordTableBorderResolution.Normalize(format.Top), Bottom = WordTableBorderResolution.Normalize(format.Bottom)
                    };
                    await WordTableWriter.CellPropertiesAsync(writer, format, cell.Span, cell.Merge, cell.Width).ConfigureAwait(false);
                    await xml.SkipElementAsync().ConfigureAwait(false); continue;
                }
                await writer.WriteStartElementAsync(reader.Prefix, reader.LocalName, reader.NamespaceURI).ConfigureAwait(false);
                if (reader.MoveToFirstAttribute())
                {
                    do { await writer.WriteAttributeStringAsync(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value).ConfigureAwait(false); }
                    while (reader.MoveToNextAttribute());
                    reader.MoveToElement();
                }
                if (reader.IsEmptyElement) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
            }
            else if (reader.NodeType == XmlNodeType.EndElement) { await writer.WriteFullEndElementAsync().ConfigureAwait(false); }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                { await writer.WriteStringAsync(new string(xml.TextChunk(count))).ConfigureAwait(false); }
            }
        }
        if (cellIndex != Cells.Count) { throw new InvalidOperationException("The native row cell metadata is inconsistent."); }
    }

    public void Dispose() => memory.Dispose();
}
