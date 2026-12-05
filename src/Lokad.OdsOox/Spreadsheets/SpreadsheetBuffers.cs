using System.Text;

namespace Lokad.OdsOox;

internal enum CellKind { Blank, String, Number, Boolean, Date, DateTime, Time, Percentage, Currency, Error }
internal readonly record struct CellData(int Column, int Repeat, CellKind Kind, string Value, CellStyleReference? Style, IReadOnlyList<TextRun> Runs, string? Currency, string? SourceValue, CellFormula? Formula, HyperlinkSpec? Hyperlink);
internal readonly record struct TextRun(int Start, int Length, FontPatch Font);
internal readonly record struct RowFormat(bool Hidden, double? Height, CellStyleReference? Style, bool? Optimal, int OutlineLevel);
internal readonly record struct ColumnFormat(int First, int Last, bool Hidden, double? Width, CellStyleReference? Style);
internal readonly record struct StyleColumn(int First, int Last, CellStyleReference Style);
internal readonly record struct MatrixExtent(int Columns, int Rows)
{
    public bool SpansCells => Columns > 1 || Rows > 1;
}
internal readonly record struct CellPlacement(int Column, int Repeat, int Columns, int Rows, bool Covered, bool HasFormula, MatrixExtent? Matrix);
internal readonly record struct IndexRange(int First, int Last);
internal readonly record struct PrintTitles(IndexRange? Rows, IndexRange? Columns);

internal sealed class RowBuffer : IDisposable
{
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private long textBytes;
    private long richBytes;
    private long textScratch;
    private long largeTextScratch;
    private long hyperlinkScratch;
    private char[]? writeBuffer;
    private readonly List<CellData> cells = [];
    private readonly List<CellPlacement> placements = [];
    public IReadOnlyList<CellData> Cells => cells;
    public IReadOnlyList<CellPlacement> Placements => placements;
    public int NextColumn { get; set; } = 1;

    public RowBuffer(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        // Includes the current cell's bounded text builder, ToString overlap and XML text chunk.
        reservation = context.Reserve(budget, 256 * 1024);
    }

    // The row's base admission covers this buffer in the writing phase,
    // when the bounded parsing scratch is no longer live.
    public char[] GetWriteBuffer() => writeBuffer ??= new char[4096];

    public string RetainText(StringBuilder builder)
    {
        Retain(builder.Length);
        return builder.ToString();
    }

    public void Retain(long characters)
    {
        textBytes = checked(textBytes + characters * 2L);
        Admit(cells.Capacity);
    }

    public void AdmitTextScratch(int frames, int runs)
    {
        textScratch = Math.Max(textScratch, checked(frames * 512L + runs * 256L));
        Admit(cells.Capacity);
    }

    public void AdmitTextBuffer(int characters)
    {
        // The base owner already covers a full cell builder. Drawing paragraphs can
        // exceed that cell limit; admit their chunk/growth overlap before appending.
        if (characters <= 32767) { return; }
        largeTextScratch = Math.Max(largeTextScratch, checked((characters - 32767L) * 8));
        Admit(cells.Capacity);
    }

    public void AdmitHyperlinkScratch(long characters)
    {
        hyperlinkScratch = Math.Max(hyperlinkScratch, checked(characters * 2L));
        Admit(cells.Capacity);
    }

    public IReadOnlyList<TextRun> RetainRuns(List<TextRun> runs)
    {
        richBytes = checked(richBytes + 32 + runs.Count * 160L);
        Admit(cells.Capacity);
        return runs.ToArray();
    }

    public void Add(CellData cell)
    {
        if (cells.Count == cells.Capacity)
        {
            var capacity = cells.Capacity == 0 ? 4 : checked(cells.Capacity * 2);
            Admit(capacity);
            cells.Capacity = capacity;
        }
        cells.Add(cell);
    }

    public void AddPlacement(CellPlacement placement)
    {
        if (placements.Count == placements.Capacity)
        {
            var capacity = placements.Capacity == 0 ? 4 : checked(placements.Capacity * 2);
            Admit(capacity);
            placements.Capacity = capacity;
        }
        placements.Add(placement);
    }

    private void Admit(int capacity)
    {
        // The estimate retains array-growth overlap; no reservations are made per cell.
        capacity = Math.Max(capacity, Math.Max(cells.Capacity, placements.Capacity));
        var required = checked(256 * 1024L + textBytes + richBytes + textScratch + largeTextScratch + hyperlinkScratch + capacity * 256L);
        var rounded = checked((required + 65535) / 65536 * 65536);
        context.Grow(reservation, rounded);
    }

    public void Dispose() => reservation.Dispose();
}

internal sealed class SheetNames : IDisposable
{
    private readonly List<string> names = [];
    private readonly Dictionary<string, int> unique = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> referenced = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? chartReferences;
    private readonly Dictionary<int, PrintTitles> titles = [];
    private readonly Dictionary<int, string> areas = [];
    private readonly List<int> hidden = [];
    private long areaBytes;
    private long referenceBytes;
    private long chartReferenceBytes;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    public IReadOnlyList<string> Names => names;
    public bool ContainsSheet(string name) => unique.ContainsKey(name);
    public bool HasReference(string name) => referenced.Contains(name);
    public int IndexOfSheet(string name) => unique.TryGetValue(name, out var index) ? index : -1;
    public bool IsHidden(int index) => hidden.BinarySearch(index) >= 0;

    public void Hide(int index)
    {
        if (hidden.Count == hidden.Capacity)
        {
            var capacity = hidden.Capacity == 0 ? 4 : checked(hidden.Capacity * 2);
            Admit(names.Capacity, capacity);
            hidden.Capacity = capacity;
        }
        hidden.Add(index);
    }

    public void ShowFirst() => hidden.RemoveAt(0);
    public int AddAuxiliary(string prefix, ref int candidate)
    {
        string name;
        do
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            name = prefix + (candidate == 1 ? "" : candidate.ToString(System.Globalization.CultureInfo.InvariantCulture));
            candidate++;
        } while (unique.ContainsKey(name) || referenced.Contains(name));
        return Add(name);
    }

    public void Reference(string name)
    {
        // Helper-like identities must stay unavailable even when the original worksheet is
        // missing. Retain distinct referenced identities, never processed formula/link history.
        if (name.Length > 31 || !(name.StartsWith(SpreadsheetValidations.SourceSheetPrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(SpreadsheetValidations.TemporalSheetPrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(NumberCodePoints.SheetPrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(SheetAddressLookup.SheetPrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(SpreadsheetFormulas.OffsetAnchorSheetPrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(SpreadsheetFormulas.NamedSelectorSheetPrefix, StringComparison.OrdinalIgnoreCase))
            || unique.ContainsKey(name) || referenced.Contains(name)) { return; }
        referenceBytes = checked(referenceBytes + 512);
        Admit(names.Capacity);
        referenced.Add(name);
    }

    public void RequireChartSource(string sheet)
    {
        if (ContainsSheet(sheet) || chartReferences?.Contains(sheet) == true) { return; }
        chartReferenceBytes = checked(chartReferenceBytes + 384L + sheet.Length * 4L);
        Admit(names.Capacity);
        (chartReferences ??= new(StringComparer.OrdinalIgnoreCase)).Add(sheet);
    }

    public void CheckChartSources()
    {
        if (chartReferences is null) { return; }
        foreach (var sheet in chartReferences)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!ContainsSheet(sheet))
            {
                context.Part = "content.xml"; context.Sheet = sheet; context.Cell = null;
                context.Invalid("A chart source names a worksheet that is absent from the workbook.");
            }
        }
    }

    public SheetNames(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        reservation = context.Reserve(budget, 8192);
    }

    public int Add(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 31 || name[0] == '\'' || name[^1] == '\''
            || name.AsSpan().IndexOfAny("[]:*?/\\") >= 0 || name.Any(c => c < ' '))
        {
            context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidSheetName, "The sheet name cannot be represented in XLSX without renaming.");
        }
        context.Sheet = name;
        if (names.Count == names.Capacity)
        {
            var capacity = names.Capacity == 0 ? 4 : checked(names.Capacity * 2);
            // Covers retained names, both identity indexes and old/new capacity overlap.
            Admit(capacity);
            names.Capacity = capacity;
            unique.EnsureCapacity(capacity);
            titles.EnsureCapacity(capacity);
            areas.EnsureCapacity(capacity);
        }
        if (!unique.TryAdd(name, names.Count))
        {
            context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidSheetName, "Sheet names must be unique under ordinal case-insensitive comparison.");
        }
        names.Add(name);
        return names.Count;
    }

    public void SetPrintTitles(int sheet, IndexRange range, bool rows)
    {
        titles.TryGetValue(sheet, out var current);
        var previous = rows ? current.Rows : current.Columns;
        if (previous is { } old)
        {
            if (old.Last + 1 != range.First)
            {
                context.Unsupported("Noncontiguous print-title ranges cannot be represented; the first range is preserved.");
                return;
            }
            range = new(old.First, range.Last);
        }
        titles[sheet] = rows ? current with { Rows = range } : current with { Columns = range };
    }

    public bool TryGetPrintTitles(int sheet, out PrintTitles value) => titles.TryGetValue(sheet, out value);
    public void SetPrintArea(int sheet, string value)
    {
        areaBytes = checked(areaBytes + value.Length * 8L);
        Admit(names.Capacity);
        areas.Add(sheet, value);
    }
    public string? PrintArea(int sheet) => areas.GetValueOrDefault(sheet);

    private void Admit(int capacity) => Admit(capacity, hidden.Capacity);
    private void Admit(int capacity, int hiddenCapacity) => context.Grow(reservation,
        checked(8192 + capacity * 512L + hiddenCapacity * 8L + areaBytes + referenceBytes + chartReferenceBytes));

    public void Dispose() => reservation.Dispose();
}
