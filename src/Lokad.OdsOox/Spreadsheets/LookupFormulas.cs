using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileLookup(MappedCall call)
    {
        var match = call.Name == "MATCH";
        var count = match ? 3 : 4;
        if (call.Arguments.Count < count - 1 || call.Arguments.Count > count
            || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (call.Arguments.Count != count)
        { return UnsupportedReference("Only an explicit exact-match lookup mode is implemented."); }
        var mode = Argument(call.Arguments[^1]);
        if (mode != "FALSE()" && (!TryFiniteNumber(mode, out var modeNumber) || modeNumber != 0))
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
        if (key is "TRUE()" or "FALSE()" || FiniteNumber(key))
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
        var literal = TryFiniteNumber(index, out var number);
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
