using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileExtendedLookup(MappedCall call)
    {
        var lookup = call.Name == XLookup;
        var count = call.Arguments.Count;
        if ((lookup ? count is < 3 or > 6 : count is < 2 or > 4)
            || Empty(1) || (lookup ? Empty(2) : Empty(0))) { Invalid(); }
        if (namedDefinition)
        { return UnsupportedReference("Extended lookups currently require a worksheet cell formula."); }

        var firstMode = lookup ? 4 : 2;
        if (!LiteralMode(firstMode, 0, out var match) || match is not (-1 or 0 or 1))
        { return UnsupportedReference("Extended lookup match mode requires a literal -1, 0 or 1. Wildcards and regular expressions have no qualified mapping."); }
        if (!LiteralMode(firstMode + 1, 1, out var search) || search is not (-2 or -1 or 1 or 2))
        { return UnsupportedReference("Extended lookup search mode requires a literal -2, -1, 1 or 2."); }

        var keys = Extent(1, vector: true, out var namedKeys);
        if (keys is null) { return null; }
        if (lookup)
        {
            var results = Extent(2, vector: !authoredArray, out var namedResults);
            if (results is null) { return null; }
            // Calc treats a single search cell as a column. Only an authored
            // array declares where the extra return values belong.
            var aligned = keys.Value.Columns == 1 ? keys.Value.Rows == results.Value.Rows : keys.Value.Columns == results.Value.Columns;
            if (keys != results && (!authoredArray || !aligned))
            {
                return UnsupportedReference(authoredArray ? "An XLOOKUP array requires matching lookup-axis lengths."
                    : "XLOOKUP requires search and return vectors with the same dimensions.");
            }
            call.LookupArrayResult = authoredArray && (keys != results || namedKeys || namedResults);
        }
        var (keyStart, keyEnd) = Unwrap(call.Arguments[0]);
        var name = lookup ? "XLOOKUP" : "XMATCH";
        if (keyEnd != keyStart + 1 || tokens[keyStart] is not ({ ScalarCell: true } or { DefinedName: true }))
        { return FutureCall(name, call.Arguments.Select(Argument)); }

        // Calc reads a blank cell key as empty text. An omitted XLOOKUP key
        // still searches for a physically blank cell.
        var key = tokens[keyStart].Text;
        var arguments = call.Arguments.Select(Argument).ToArray();
        arguments[0] = $"IF(ISBLANK({key}),\"\",{key})";
        var expression = FutureCall(name, arguments);
        if (lookup && count > 3 && !Empty(3))
        {
            // Calc searches for zero when the key cell contains an error. It
            // keeps the key error on a hit and uses the fallback on a miss.
            var vector = arguments[1];
            var comparison = match switch { -1 => "<=", 1 => ">=", _ => "=" };
            var test = NumericComparisonPredicate(vector, "0", comparison);
            if (match != 0 && search is (-1 or 1)) { test += $"+ISBLANK({vector})"; }
            // AGGREGATE tests the full vector, ignoring errors and nonmatches.
            var hit = $"ISNUMBER(_xlfn.AGGREGATE(14,6,1/({test}),1))";
            var miss = $"IF(ISERROR({key}),NOT({hit}),FALSE())";
            // Delegate matching errors to XLOOKUP so reference consumers
            // receive the lookup result and its original error type.
            expression = $"IF({miss},{arguments[3]},{expression})";
        }
        CheckNesting(expression, name);
        return expression;

        bool Empty(int index) => call.Arguments[index].Start == call.Arguments[index].End;

        bool LiteralMode(int index, int fallback, out double value)
        {
            value = fallback;
            return index >= count || Empty(index) || TryNumericLiteral(call.Arguments[index], out value);
        }

        (int Rows, int Columns)? Extent(int index, bool vector, out bool named)
        {
            var (start, end) = Unwrap(call.Arguments[index]);
            named = end == start + 1 && tokens[start].DefinedName;
            (int Rows, int Columns)? extent = null;
            if (named)
            {
                extent = lookupNames.Resolve(tokens[start].Text, context.Sheet);
                if (extent is null)
                {
                    UnsupportedReference("An extended lookup name requires a fixed cell range in its visible scope.");
                    return null;
                }
            }
            else if (end == start + 1 && tokens[start].Area is { First.Shape: 0, Last.Shape: 0 } area && SameWorksheet(area))
            { extent = (Math.Abs(area.Last.Row - area.First.Row) + 1, Math.Abs(area.Last.Column - area.First.Column) + 1); }
            if (extent is null || vector && extent.Value.Rows != 1 && extent.Value.Columns != 1)
            {
                UnsupportedReference(vector ? "Extended lookup ranges require one bounded worksheet row or column."
                    : "XLOOKUP returns require a bounded worksheet cell area.");
                return null;
            }
            return extent;
        }
    }

    private bool ReturnsLookupArray((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].LookupArrayResult;
    }

    private static bool IsExtendedLookupVector(MappedCall call) => call.Name switch
    {
        XMatch => call.Arguments.Count == 1,
        XLookup => call.Arguments.Count is 1 or 2,
        _ => false
    };

    private bool InExtendedLookupScalarArgument() => ExtendedLookupCall() is { } call && !IsExtendedLookupVector(call);

    private MappedCall? ExtendedLookupCall()
    {
        if (mappedFunctions == 0) { return null; }
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            if (frames[index].Mapped is { Name: XMatch or XLookup } call) { return call; }
        }
        return null;
    }

    private string? CompileLookup(MappedCall call)
    {
        var match = call.Name == "MATCH";
        var count = match ? 3 : 4;
        if (call.Arguments.Count < count - 1 || call.Arguments.Count > count
            || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (call.Arguments.Count != count)
        { return UnsupportedReference("Only an explicit exact-match lookup mode is implemented."); }
        var mode = Argument(call.Arguments[^1]);
        if (mode != "FALSE()" && (!TryNumericLiteral(call.Arguments[^1], out var modeNumber) || modeNumber != 0))
        { return UnsupportedReference("Only an explicit exact-match lookup mode is implemented."); }
        if (namedDefinition)
        { return UnsupportedReference("Array lookup expressions in named definitions have no implemented mapping."); }
        var source = StaticArea(call.Arguments[1]);
        if (source is null) { return null; }
        var (table, area) = source.Value;
        if (area.First.Shape != 0)
        { return UnsupportedReference("Lookup arrays currently require bounded cell rectangles."); }
        var left = Math.Min(area.First.Column, area.Last.Column);
        var right = Math.Max(area.First.Column, area.Last.Column);
        var top = Math.Min(area.First.Row, area.Last.Row);
        var bottom = Math.Max(area.First.Row, area.Last.Row);
        if (match && left != right && top != bottom)
        { return UnsupportedReference("MATCH requires one row or column."); }
        var horizontal = match ? top == bottom : call.Name == "HLOOKUP";
        var vector = match ? table : Vector();
        var key = Argument(call.Arguments[0]);
        string predicate; var predicateDepth = 2;
        if (key is "TRUE()" or "FALSE()" || TryNumericLiteral(call.Arguments[0], out _))
        {
            if (key is "TRUE()" or "FALSE()") { key = key == "TRUE()" ? "1" : "0"; }
            predicate = NumericPredicate(vector, key, "=");
        }
        else
        {
            var (start, end) = Unwrap(call.Arguments[0]);
            if (end != start + 1 || key.Length < 2 || key[0] != '"' || key[^1] != '"')
            { return UnsupportedReference("Lookup keys currently require literal numeric, logical or text values."); }
            var text = key[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
            var textPredicate = MatchingPredicate(vector, text, true, out predicateDepth);
            if (textPredicate is null) { return null; }
            predicate = textPredicate;
        }
        // Excel does not treat a computed scalar as MATCH's lookup array.
        var single = horizontal ? left == right : top == bottom;
        var position = single ? "IF(" + predicate + ",1,NA())" : "MATCH(1," + predicate + ",0)";
        var depth = predicateDepth + (match ? 1 : 2);
        if (functions + depth > 64) { Limit("A translated lookup exceeds the XLSX 64-function nesting bound."); }
        arrayFormula = true;
        if (match) { return position; }
        var index = Argument(call.Arguments[2]);
        var extent = horizontal ? bottom - top + 1 : right - left + 1;
        if (int.TryParse(index, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ordinal) && ordinal >= 1 && ordinal <= extent)
        { return Select(index); }
        var literal = TryNumericLiteral(call.Arguments[2], out var number);
        if (literal && (number < 1 || Math.Floor(number) > extent))
        { return UnsupportedReference("A literal lookup result index is outside the table."); }
        var (indexStart, indexEnd) = Unwrap(call.Arguments[2]);
        var direct = indexEnd == indexStart + 1 && tokens[indexStart].Area is { } indexArea && IsSingleCell(indexArea);
        var prefix = "_xlpm.lookup" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
        var value = prefix + "index";
        var input = prefix + "input";
        var size = (horizontal ? "ROWS(" : "COLUMNS(") + table + ")";
        const string invalidIndex = "CHOOSE(0,1)";
        // Check bounds before the match. INDEX with zero can return a whole axis.
        var scalar = literal || direct;
        var selector = scalar ? index : input;
        var binding = scalar ? "" : $"{input},{index},";
        // Some consumers reject scalar arguments to dimension queries.
        var dimensions = scalar ? "" : $"IFERROR(ROWS({input}),1)=1,IFERROR(COLUMNS({input}),1)=1,";
        var selection = $"IF(AND({dimensions}{value}>=1,{value}<={size}),{Select(value)},{invalidIndex})";
        var expression = $"_xlfn.LET({binding}{value},INT({selector}),{selection})";
        CheckNesting(expression, call.Name);
        return expression;

        string Select(string index) => horizontal ? $"INDEX({table},{index},{position})" : $"INDEX({table},{position},{index})";

        string Vector()
        {
            var leftEnd = area.First.Column <= area.Last.Column ? area.First : area.Last;
            var rightEnd = area.First.Column <= area.Last.Column ? area.Last : area.First;
            var topEnd = area.First.Row <= area.Last.Row ? area.First : area.Last;
            var bottomEnd = area.First.Row <= area.Last.Row ? area.Last : area.First;
            var prefix = area.First.Sheet is { } sheet ? QuoteSheet(sheet) + "!" : "";
            return prefix + Address(left, top, leftEnd.FixedColumn, topEnd.FixedRow) + ":"
                + (horizontal ? Address(right, top, rightEnd.FixedColumn, topEnd.FixedRow)
                    : Address(left, bottom, leftEnd.FixedColumn, bottomEnd.FixedRow));

            static string Address(int column, int row, bool fixedColumn, bool fixedRow)
                => (fixedColumn ? "$" : "") + XlsxWriter.ColumnName(column) + (fixedRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
        }
    }
}
