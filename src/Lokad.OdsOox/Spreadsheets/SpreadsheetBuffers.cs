using System.Text;

namespace Lokad.OdsOox;

internal enum CellKind { String, Number, Boolean }
internal readonly record struct CellData(int Column, int Repeat, CellKind Kind, string Value);

internal sealed class RowBuffer : IDisposable
{
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private long textBytes;
    private readonly List<CellData> cells = [];
    public IReadOnlyList<CellData> Cells => cells;

    public RowBuffer(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        // Includes the current cell's bounded text builder, ToString overlap and XML text chunk.
        reservation = context.Reserve(budget, 256 * 1024);
    }

    public string RetainText(StringBuilder builder)
    {
        Retain(builder.Length);
        return builder.ToString();
    }

    public void Retain(int characters)
    {
        textBytes = checked(textBytes + characters * 2L);
        Admit(cells.Capacity);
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

    private void Admit(int capacity)
    {
        // The estimate retains array-growth overlap; no reservations are made per cell.
        var required = checked(256 * 1024L + textBytes + capacity * 128L);
        var rounded = checked((required + 65535) / 65536 * 65536);
        context.Grow(reservation, rounded);
    }

    public void Dispose() => reservation.Dispose();
}

internal sealed class SheetNames : IDisposable
{
    private readonly List<string> names = [];
    private readonly HashSet<string> unique = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    public IReadOnlyList<string> Names => names;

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
            context.Grow(reservation, checked(8192 + capacity * 512L));
            names.Capacity = capacity;
            unique.EnsureCapacity(capacity);
        }
        if (!unique.Add(name))
        {
            context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidSheetName, "Sheet names must be unique under ordinal case-insensitive comparison.");
        }
        names.Add(name);
        return names.Count;
    }

    public void Dispose() => reservation.Dispose();
}
