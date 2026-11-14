using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct ReferenceEnd(string? Sheet, bool FixedSheet, int Column, bool FixedColumn,
        int Row, bool FixedRow, string Address)
    {
        public int Shape => Row == 0 ? 1 : Column == 0 ? 2 : 0;
        public bool Absolute => Sheet is not null && FixedSheet && FixedAxes;
        public bool FixedAxes => (Column == 0 || FixedColumn) && (Row == 0 || FixedRow);
    }

    private string? NamedReference(ReferenceEnd first, ReferenceEnd last, bool range)
    {
        // These references are offsets from the authored base, evaluated at each name use.
        // A wrapped A1 coordinate can capture an unrelated far-edge cell. INDEX retains a
        // reference result; guarded indices also keep zero from meaning an entire row/column.
        // https://support.microsoft.com/en-us/excel/functions/index-function
        if (first.Sheet is null && last.Sheet is null && first.FixedAxes && last.FixedAxes)
        { return range ? first.Address + ":" + last.Address : first.Address; }
        if (baseAddress is null)
        {
            if (validationRange) { return UnsupportedReference("Relative validation areas without an explicit base-cell address have no implemented mapping."); }
            context.Invalid("A relative named expression/range requires a base-cell address.");
        }
        if (nameBase is null)
        {
            var parsed = Endpoint(baseAddress);
            if (parsed is null) { return null; }
            if (parsed.Value.Shape != 0 || parsed.Value.Sheet is null)
            { context.Invalid("A relative name's base must identify one cell and its worksheet."); }
            nameBase = parsed.Value;
            sheets.Reference(parsed.Value.Sheet);
        }
        var origin = nameBase.Value;
        // An omitted end qualifier inherits the first endpoint's sheet and its fixed flag.
        if (range && last.Sheet is null) { last = last with { Sheet = first.Sheet, FixedSheet = first.FixedSheet }; }
        var firstSheet = NameSheet(first, origin);
        if (firstSheet is null) { return null; }
        var lastSheet = range ? NameSheet(last, origin) : firstSheet;
        if (lastSheet is null) { return null; }
        if (!string.Equals(firstSheet, lastSheet, StringComparison.OrdinalIgnoreCase))
        { return UnsupportedReference("Relative named ranges crossing worksheets have no implemented native reference mapping."); }
        var start = NameEndpoint(first, origin, firstSheet);
        return range ? start + ":" + NameEndpoint(last, origin, lastSheet) : start;
    }

    private string? NameSheet(ReferenceEnd endpoint, ReferenceEnd origin)
    {
        if (endpoint.FixedSheet && endpoint.Sheet is { } sheet) { return QuoteSheet(sheet) + "!"; }
        if (endpoint.Sheet is null || string.Equals(endpoint.Sheet, origin.Sheet, StringComparison.OrdinalIgnoreCase)) { return ""; }
        return UnsupportedReference("A relative named reference shifting worksheet identity has no implemented native mapping.");
    }

    private string NameEndpoint(ReferenceEnd endpoint, ReferenceEnd origin, string sheet)
    {
        // A bare column/row token is meaningful only in an A1 area. When the other
        // endpoint is computed, both whole-axis endpoints must be native references.
        if (endpoint.FixedAxes && endpoint.Shape == 0) { return sheet + endpoint.Address; }
        var depth = 1 + Math.Max(Depth(endpoint.Row, endpoint.FixedRow, origin.Row),
            Depth(endpoint.Column, endpoint.FixedColumn, origin.Column));
        if (functions + depth > 64) { Limit("A rebased named reference exceeds the XLSX 64-function nesting bound."); }
        var row = Axis(endpoint.Row, endpoint.FixedRow, origin.Row, "ROW", 1_048_576);
        var column = Axis(endpoint.Column, endpoint.FixedColumn, origin.Column, "COLUMN", 16_384);
        return "INDEX(" + sheet + "$A$1:$XFD$1048576," + row + "," + column + ")";

        static int Depth(int coordinate, bool fixedAxis, int origin) => coordinate == 0 || fixedAxis ? 0 : coordinate == origin ? 1 : 2;

        static string Axis(int coordinate, bool fixedAxis, int origin, string function, int upper)
        {
            if (coordinate == 0 || fixedAxis) { return coordinate.ToString(CultureInfo.InvariantCulture); }
            var offset = coordinate - origin;
            // Explicit zero-offset references also retain the caller in array contexts
            // such as list validation; argumentless ROW/COLUMN can lose that context.
            var call = function == "ROW" ? "ROW($A1)" : "COLUMN(A$1)";
            if (offset == 0) { return call; }
            var expression = call + (offset > 0 ? "+" : "") + offset.ToString(CultureInfo.InvariantCulture);
            var outside = offset > 0 ? ">" + upper.ToString(CultureInfo.InvariantCulture) : "<1";
            return "IF(" + expression + outside + "," + (upper + 1).ToString(CultureInfo.InvariantCulture) + "," + expression + ")";
        }
    }
}
