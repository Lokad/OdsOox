using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private (int Token, ValidationListRange Range)? relativeNamedRange;
    private (int Token, DefinedOffsetAnchor Reference)? namedAlias;

    public ValidationListRange? RelativeDefinitionRange
    {
        get
        {
            return relativeNamedRange is { } reference && IsSingleDefinitionToken(reference.Token) ? reference.Range : null;
        }
    }

    public DefinedOffsetAnchor? SimpleDefinitionAlias
        => namedAlias is { } alias && IsSingleDefinitionToken(alias.Token) ? alias.Reference : null;

    private bool IsSingleDefinitionToken(int index)
    {
        var (start, end) = Unwrap((0, tokens.Count));
        return start == index && end == start + 1;
    }

    private bool InOffsetDefinition()
        => namedDefinition && frames.Exists(static frame => frame.Mapped?.Name == "OFFSET");

    private readonly record struct ReferenceEnd(string? Sheet, bool FixedSheet, int Column, bool FixedColumn,
        int Row, bool FixedRow, string Address)
    {
        public int Shape => Row == 0 ? 1 : Column == 0 ? 2 : 0;
        public bool Absolute => Sheet is not null && FixedSheet && FixedAxes;
        public bool FixedAxes => (Column == 0 || FixedColumn) && (Row == 0 || FixedRow);
    }

    internal readonly record struct LocalValidationOffset(int Row, int Column, bool FixedRow, bool FixedColumn)
    {
        public string R1C1() => Axis("R", Row, FixedRow) + Axis("C", Column, FixedColumn);

        public string Formula(string caller)
        {
            if (FixedRow && FixedColumn) { return "$" + XlsxWriter.ColumnName(Column) + "$" + Row.ToString(CultureInfo.InvariantCulture); }
            // Native rule formulas are relative to the first validated cell. Anchor
            // each axis explicitly so repeated bindings can rebase independently.
            var row = ReferenceAxis(Row, FixedRow, "ROW(" + caller + ")", 1_048_576);
            var column = ReferenceAxis(Column, FixedColumn, "COLUMN(" + caller + ")", 16_384);
            return "INDEX($A$1:$XFD$1048576," + row + "," + column + ")";
        }

        private static string Axis(string axis, int coordinate, bool fixedAxis)
            => fixedAxis ? coordinate == 0 ? "" : axis + coordinate.ToString(CultureInfo.InvariantCulture)
                : coordinate == 0 ? axis : axis + "[" + coordinate.ToString(CultureInfo.InvariantCulture) + "]";
    }

    private string? NamedReference(ReferenceEnd first, ReferenceEnd last, bool range, bool offsetDefinition)
    {
        // These references are offsets from the authored base, evaluated at each name use.
        // A wrapped A1 coordinate can capture an unrelated far-edge cell. INDEX retains a
        // reference result; guarded indices also keep zero from meaning an entire row/column.
        // https://support.microsoft.com/en-us/excel/functions/index-function
        if (!validationDateExpression && !offsetDefinition && first.Sheet is null && last.Sheet is null && first.FixedAxes && last.FixedAxes)
        {
            if (!validationRange) { relativeNamedRange = (tokens.Count, RangeAt(first, last, null)); }
            var localSheet = validationBareSelector ? OffsetReferenceMarker(ValidationCallerSheetSlot) : "";
            return localSheet + "!" + (range ? first.Address + ":" + last.Address : first.Address);
        }
        if (baseAddress is null)
        { context.Invalid("A relative named expression/range requires a base-cell address."); }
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
        var rebased = RangeAt(first, last, origin);
        if (!validationRange) { relativeNamedRange = (tokens.Count, rebased); }
        if (validationOffsetList)
        { return BindValidationOffsetReference(rebased.Sheet, rebased.First, rebased.Last); }
        if ((validationDateExpression || offsetDefinition) && firstSheet == "!")
        {
            if (functions >= 64) { Limit("A rebased named reference exceeds the XLSX 64-function nesting bound."); }
            // Both readers resolve an internal R1C1 address in the caller's
            // sheet. A sheetless A1 reference in the name can use Calc's open sheet.
            var firstOffset = rebased.First;
            var lastOffset = range ? rebased.Last : (LocalValidationOffset?)null;
            var address = firstOffset.R1C1() + (lastOffset is { } end ? ":" + end.R1C1() : "");
            var reference = offsetDefinition ? BoundNamedOffsetAddress(address, firstOffset, lastOffset) : "\"" + address + "\"";
            var expression = $"INDIRECT({reference},FALSE())";
            if (offsetDefinition)
            {
                CheckNesting(expression, "Named OFFSET");
                return DeferDefinedOffsetRange(rebased, expression);
            }
            return expression;
        }
        var useCallerCoordinates = validationDateExpression || offsetDefinition;
        var start = NameEndpoint(first, origin, firstSheet, useCallerCoordinates);
        var native = range ? start + ":" + NameEndpoint(last, origin, lastSheet, useCallerCoordinates) : start;
        return offsetDefinition && !validationRange ? DeferDefinedOffsetRange(rebased, native) : native;

        static ValidationListRange RangeAt(ReferenceEnd start, ReferenceEnd end, ReferenceEnd? basis)
            => new(start.FixedSheet ? start.Sheet : null, ValidationOffset(start, basis), ValidationOffset(end, basis));
    }

    private static string BoundNamedOffsetAddress(string address, LocalValidationOffset first, LocalValidationOffset? last,
        string rowCaller = "ROW()", string columnCaller = "COLUMN()")
    {
        // Prevent a relative R1C1 address outside the grid from wrapping on import.
        List<string> bounds = [];
        AddBounds(first);
        if (last is { } end) { AddBounds(end); }
        var literal = "\"" + address + "\"";
        if (bounds.Count == 0) { return literal; }
        var outside = bounds.Count == 1 ? bounds[0] : NativeCall("OR", bounds);
        return $"IF({outside},\"\",{literal})";

        void AddBounds(LocalValidationOffset offset)
        {
            if (!offset.FixedRow) { AddAxis(offset.Row, rowCaller, 1_048_576); }
            if (!offset.FixedColumn) { AddAxis(offset.Column, columnCaller, 16_384); }
        }

        void AddAxis(int displacement, string caller, int upper)
        {
            if (displacement == 0) { return; }
            var comparison = displacement < 0 ? "<=" : ">";
            var limit = displacement < 0 ? -displacement : upper - displacement;
            var bound = caller + comparison + limit.ToString(CultureInfo.InvariantCulture);
            if (!bounds.Contains(bound)) { bounds.Add(bound); }
        }
    }

    private string? NameSheet(ReferenceEnd endpoint, ReferenceEnd origin)
    {
        if (endpoint.FixedSheet && endpoint.Sheet is { } sheet) { return QuoteSheet(sheet) + "!"; }
        if (endpoint.Sheet is null || string.Equals(endpoint.Sheet, origin.Sheet, StringComparison.OrdinalIgnoreCase)) { return "!"; }
        return UnsupportedReference("A relative named reference shifting worksheet identity has no implemented native mapping.");
    }

    private string NameEndpoint(ReferenceEnd endpoint, ReferenceEnd origin, string sheet, bool useCallerCoordinates)
    {
        // A bare column/row token is meaningful only in an A1 area. When the other
        // endpoint is computed, both whole-axis endpoints must be native references.
        if (endpoint.FixedAxes && endpoint.Shape == 0) { return sheet + endpoint.Address; }
        var depth = 1 + Math.Max(Depth(endpoint.Row, endpoint.FixedRow, origin.Row),
            Depth(endpoint.Column, endpoint.FixedColumn, origin.Column));
        if (functions + depth > 64) { Limit("A rebased named reference exceeds the XLSX 64-function nesting bound."); }
        // An explicit zero-offset reference retains caller context inside a name.
        var fixedRow = endpoint.FixedRow || endpoint.Row == 0;
        var fixedColumn = endpoint.FixedColumn || endpoint.Column == 0;
        var row = ReferenceAxis(fixedRow ? endpoint.Row : endpoint.Row - origin.Row, fixedRow, useCallerCoordinates ? "ROW()" : "ROW(!$A1)", 1_048_576);
        var column = ReferenceAxis(fixedColumn ? endpoint.Column : endpoint.Column - origin.Column, fixedColumn, useCallerCoordinates ? "COLUMN()" : "COLUMN(!A$1)", 16_384);
        return "INDEX(" + sheet + "$A$1:$XFD$1048576," + row + "," + column + ")";

        static int Depth(int coordinate, bool fixedAxis, int origin) => coordinate == 0 || fixedAxis ? 0 : coordinate == origin ? 1 : 2;
    }

    private static string ReferenceAxis(int coordinateOrOffset, bool fixedAxis, string caller, int upper)
    {
        if (fixedAxis) { return coordinateOrOffset.ToString(CultureInfo.InvariantCulture); }
        if (coordinateOrOffset == 0) { return caller; }
        var expression = caller + (coordinateOrOffset > 0 ? "+" : "") + coordinateOrOffset.ToString(CultureInfo.InvariantCulture);
        var outside = coordinateOrOffset > 0 ? ">" + upper.ToString(CultureInfo.InvariantCulture) : "<1";
        return "IF(" + expression + outside + "," + (upper + 1).ToString(CultureInfo.InvariantCulture) + "," + expression + ")";
    }
}
