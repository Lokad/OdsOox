using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct LookupRangeBounds(int Rows, int Columns, int Top, int Left);

internal sealed class LookupRangeNames(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Table = OdfPackage.Table;
    private readonly Dictionary<string, LookupRangeBounds?> global = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, LookupRangeBounds?>> local = new(StringComparer.OrdinalIgnoreCase);
    private IMemoryReservation? reservation;
    private long bytes;

    public async Task ReadAsync(XmlPart xml, string? sheet)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.Depth == depth && reader.NodeType == XmlNodeType.EndElement) { return; }
            if (reader.Depth != depth + 1 || !xml.Is(Table, "named-range") && !xml.Is(Table, "named-expression")) { continue; }
            var name = reader.GetAttribute("name", Table);
            if (name is null || !OpenFormula.IsName(name)) { continue; }
            var bounds = xml.Is(Table, "named-range") && reader.GetAttribute("cell-range-address", Table) is { } address
                ? OpenFormula.FixedLookupRangeBounds(address) : null;
            if (sheet is null && bounds is null) { continue; }
            Record(sheet, name, bounds);
        }
    }

    public (int Rows, int Columns)? Resolve(string native, string? caller)
        => ResolveBounds(native, caller) is { } bounds ? (bounds.Rows, bounds.Columns) : null;

    public LookupRangeBounds? ResolveBounds(string native, string? caller)
    {
        var split = native.LastIndexOf('!');
        if (split >= 0)
        {
            // The formula reader writes one quoted sheet qualifier. A name
            // itself cannot contain the separator.
            var sheet = native[1..(split - 1)].Replace("''", "'", StringComparison.Ordinal);
            return local.TryGetValue(sheet, out var qualified) ? qualified.GetValueOrDefault(native[(split + 1)..]) : null;
        }
        if (caller is not null && local.TryGetValue(caller, out var scoped) && scoped.TryGetValue(native, out var extent))
        { return extent; }
        return global.GetValueOrDefault(native);
    }

    private void Record(string? sheet, string name, LookupRangeBounds? bounds)
    {
        var names = global;
        if (sheet is not null && !local.TryGetValue(sheet, out names))
        {
            Retain(512 + 2L * sheet.Length);
            names = new(StringComparer.OrdinalIgnoreCase);
            local.Add(sheet, names);
        }
        if (names.ContainsKey(name)) { return; } // The main parser diagnoses duplicate declarations.
        Retain(160 + 2L * name.Length);
        // A local expression shadows a global name even when it has no fixed shape.
        names.Add(name, bounds);
    }

    private void Retain(long amount)
    {
        bytes = checked(bytes + amount);
        var required = checked((bytes + 8191) / 8192 * 8192);
        if (reservation is null) { reservation = context.Reserve(budget, required); }
        else if (required > reservation.Bytes) { context.Grow(reservation, required); }
    }

    public void Dispose() => reservation?.Dispose();
}
