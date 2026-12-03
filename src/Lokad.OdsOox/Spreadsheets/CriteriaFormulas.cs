using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string MinIfs = "COM.MICROSOFT.MINIFS";
    private const string MaxIfs = "COM.MICROSOFT.MAXIFS";

    private static bool IsCriteriaFunction(string name)
        => name is "COUNTIF" or "SUMIF" or "AVERAGEIF" || IsMultipleCriteria(name);

    private static bool IsMultipleCriteria(string name)
        => name is "COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs;

    private string? CompileCriteria(MappedCall call, bool wholeCell)
    {
        if (IsMultipleCriteria(call.Name)) { return CompileMultipleCriteria(call); }
        if (call.Arguments.Count is < 2 or > 3 || call.Name == "COUNTIF" && call.Arguments.Count != 2) { Invalid(); }
        if (call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        var source = StaticArea(call.Arguments[0]);
        if (source is null) { return null; }
        var (reference, bounds) = source.Value;
        var sum = reference;
        if (call.Arguments.Count == 3)
        {
            var destination = StaticArea(call.Arguments[2]);
            if (destination is null) { return null; }
            (reference, sum) = AlignCriteriaAreas(bounds, destination.Value.Area);
        }
        if (wholeCell && TryCompileLiveOrderedCriteria(call, reference, sum) is { } ordered) { return ordered; }
        var predicate = CriteriaPredicate(call.Arguments[1], reference, out var predicateDepth);
        if (predicate is null) { return null; }
        return CompileCriteriaResult(call.Name, predicate, sum, predicateDepth);
    }

    private string? TryCompileLiveOrderedCriteria(MappedCall call, string range, string values)
    {
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation()
            || call.Name is not ("COUNTIF" or "SUMIF") || !VectorLength(call.Arguments[0], out var height)
            || call.Name == "SUMIF" && (call.Arguments.Count != 3 || !VectorLength(call.Arguments[2], out var valueHeight) || valueHeight != height))
        { return null; }

        var (start, end) = Unwrap(call.Arguments[1]);
        if (end != start + 3 || tokens[start].Text is not ("\">=\"" or "\">\"" or "\"<=\"" or "\"<\"")
            || tokens[start + 1].Text != "&" || call.LiveNumericCriterionArgument != start + 2)
        { return null; }

        var comparison = tokens[start].Text[1..^1];
        var input = tokens[start + 2].Text;
        var criterion = $"{tokens[start].Text}&{input}";
        var native = call.Name == "COUNTIF" ? NativeCall(call.Name, [range, criterion])
            : NativeCall(call.Name, [range, criterion, values]);
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.criteria.", nested: true), nested: true);
        var raw = scope.Bind("raw", input);
        var rendered = scope.Bind("t.text", BindCalcNumberText(scope, "t.", raw, pointwise: false, out var integral));

        var threshold = scope.Bind("threshold", BindOrderedCriteriaThreshold(scope, raw, rendered, integral));
        var valid = scope.Bind("valid", NumericCriteriaKey(range));
        var key = scope.Bind("key", $"IF({valid},IFERROR({range}*1,0),0)");
        // The shared comparison bindings are pointwise on these numeric operands.
        var (available, difference) = BindComparisonDifference(scope, key, threshold);
        var compare = $"IF({available},{difference}{comparison}0,SIGN({key}){comparison}SIGN({threshold}))";
        var result = CompileCriteriaResult(call.Name, $"IF({valid},--({compare}),0)", values, nesting: 1);
        var expression = $"IF({CalcRegexAvailable},{native},IF(ISERROR({input}),{input},{scope.Finish(call, result)}))";
        CheckNesting(expression, call.Name);
        return expression;

        bool VectorLength((int Start, int End) argument, out int length)
        {
            var (first, last) = Unwrap(argument);
            length = 0;
            if (last != first + 1 || tokens[first] is not
                { AuthoredReference: true, ContainsAbsentWorksheet: false, Area: { } area }
                || area.First.Shape != 0)
            { return false; }
            var (left, top, right, bottom) = CriteriaBounds(area);
            length = bottom - top + 1;
            return left == right;
        }
    }

    private static string BindOrderedCriteriaThreshold(LetScope scope, string raw, string rendered, string integral)
    {
        // A value just below 1E308 can round into the upper decimal decade.
        var separator = scope.Bind("parse.sep", "MID(1.5&\"\",2,1)");
        var scientific = scope.Bind("parse.sci", $"IF(ABS({raw})>=1E307,TEXT({raw},\"0\"&{separator}&\"##############E+000\"),\"\")");
        var upper = scope.Bind("parse.upper", $"RIGHT({scientific},5)=\"E+308\"");
        var exact = scope.Bind("parse.exact", $"SIGN(STANDARDIZE(ABS({raw}),{CalcRoundTripMagnitude(LargestNumberTexts.Length)},1))>=0");
        var mantissa = scope.Bind("parse.m", $"IF({upper},LEFT({scientific},LEN({scientific})-5),\"\")");
        var digits = scope.Bind("parse.d", $"SUBSTITUTE(SUBSTITUTE({mantissa},{separator},\"\"),\"-\",\"\")");

        // VALUE rejects exponent +308 in Excel. The at-most-15-digit mantissa
        // times five remains an exact integer. Parsing at exponent +307 and
        // doubling then rounds exactly as parsing the original decimal.
        var halfDigits = scope.Bind("parse.h", $"IF(AND({upper},NOT({exact})),TEXT(5*VALUE({digits}),\"0\"),\"\")");
        var half = $"IF({raw}<0,\"-\",\"\")&LEFT({halfDigits})&IF(LEN({halfDigits})>1,{separator}&MID({halfDigits},2,15),\"\")&\"E+307\"";

        // The largest doubles round-trip exactly through their dedicated text.
        // The lower path retains the existing formatted and exact-integer rules.
        return $"IF({integral},{raw},IF({upper},IF({exact},{raw},2*VALUE({half})),VALUE({rendered})))";
    }

    private string? CompileMultipleCriteria(MappedCall call)
    {
        var first = call.Name == "COUNTIFS" ? 0 : 1;
        if (call.Arguments.Count < first + 2 || (call.Arguments.Count - first) % 2 != 0
            || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        var basis = StaticArea(call.Arguments[0]);
        if (basis is null) { return null; }
        var bounds = CriteriaBounds(basis.Value.Area);
        var predicates = new List<string>((call.Arguments.Count - first) / 2); var nesting = 0;
        for (var index = first; index < call.Arguments.Count; index += 2)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var area = index == 0 ? basis : StaticArea(call.Arguments[index]);
            if (area is null) { return null; }
            var rectangle = CriteriaBounds(area.Value.Area);
            if (rectangle.Right - rectangle.Left != bounds.Right - bounds.Left || rectangle.Bottom - rectangle.Top != bounds.Bottom - bounds.Top)
            { return UnsupportedReference("Multiple-criteria ranges must have identical row and column counts."); }
            var predicate = CriteriaPredicate(call.Arguments[index + 1], area.Value.Text, out var depth);
            if (predicate is null) { return null; }
            predicates.Add(predicate); nesting = Math.Max(nesting, depth);
        }
        var mask = string.Join("*", predicates.Select(predicate => "(" + predicate + ")"));
        return CompileCriteriaResult(call.Name, mask, basis.Value.Text, nesting);
    }

    private string CompileCriteriaResult(string function, string predicate, string values, int nesting)
    {
        var count = function is "COUNTIF" or "COUNTIFS";
        var average = function is "AVERAGEIF" or "AVERAGEIFS";
        var extrema = function is MinIfs or MaxIfs;
        var depth = count ? nesting + 1 : average ? Math.Max(5, nesting + 1) : Math.Max(4, nesting + 2);
        if (extrema && namedDefinition) { depth++; }
        if (functions + depth > 64) { Limit("A translated criteria formula exceeds the XLSX 64-function nesting bound."); }
        arrayFormula = true;
        if (count) { return "SUMPRODUCT(" + predicate + ")"; }
        if (average)
        {
            // Explicit counts avoid consumers counting FALSE exclusions as zero.
            // LET evaluates the shared matching mask once.
            const string mask = "_xlpm.OdsOox.Criteria.mask";
            return "_xlfn.LET(" + mask + "," + predicate + ",SUMPRODUCT(IF(" + mask + ",IF(ISTEXT(" + values
                + ")+ISLOGICAL(" + values + "),0," + values + "*1),0))/SUMPRODUCT(" + mask + "*ISNUMBER(" + values
                + ")*NOT(ISLOGICAL(" + values + "))))";
        }
        if (extrema)
        {
            // A text sentinel keeps excluded entries and matched blanks out of the extremum.
            // Multiplication converts selected logicals to numbers and keeps selected errors.
            var reduction = function == MinIfs ? "MIN" : "MAX";
            var expression = reduction + "(IF(" + predicate + ",IF(ISTEXT(" + values + ")+ISBLANK(" + values
                + "),\"\"," + values + "*1),\"\"))";
            // Defined names have no worksheet array metadata. SUMPRODUCT supplies array context.
            return namedDefinition ? "SUMPRODUCT(" + expression + ")" : expression;
        }
        return "SUMPRODUCT(IF(" + predicate + ",IF(ISTEXT(" + values + "),0," + values + "*1),0))";
    }

    private string? CriteriaPredicate((int Start, int End) argument, string range, out int nesting)
    {
        nesting = 2;
        var (start, end) = Unwrap(argument);
        if (start == end) { Invalid(); }
        var text = string.Concat(tokens.GetRange(start, end - start).Select(t => t.Text));
        if (text is "TRUE()" or "FALSE()") { return Numeric(text == "TRUE()" ? "1" : "0", "="); }
        if (TryNumericLiteral(argument, out _)) { return Numeric(text, "="); }
        if (end != start + 1 || text.Length < 2 || text[0] != '"' || text[^1] != '"')
        { return UnsupportedReference("Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted."); }
        text = text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        var op = "=";
        if (text.Length != 0 && text[0] is '<' or '>' or '=')
        {
            var length = text.Length > 1 && (text[0] == '<' && text[1] is '=' or '>' || text[0] == '>' && text[1] == '=') ? 2 : 1;
            op = text[..length];
            text = text[length..];
        }
        string equal;
        if (text.Length == 0)
        {
            nesting = 1;
            if (op is not ("=" or "<>")) { return UnsupportedReference("An empty ordered criterion has no implemented mapping."); }
            equal = "IFERROR(--(" + range + "=\"\"),0)";
        }
        else if (TryFiniteNumber(text, out var number))
        {
            var operand = RequiresExactNumber(text, number) ? ExpandNumber(number) : text;
            if (op is not ("=" or "<>")) { return Numeric(operand, op); }
            equal = "(" + Numeric(operand, "=") + "+" + TextPredicate(range, text) + ")";
        }
        else
        {
            if (op is not ("=" or "<>")) { return UnsupportedReference("Ordered text criteria have no implemented collation mapping."); }
            var predicate = MatchingPredicate(range, text, false, out nesting);
            if (predicate is null) { return null; }
            equal = predicate;
        }
        return op == "<>" ? "(1-(" + equal + "))" : equal;

        string Numeric(string value, string comparison) => NumericPredicate(range, value, comparison);
    }

    private (string Range, string Values) AlignCriteriaAreas(FormulaArea criteria, FormulaArea sums)
    {
        var source = CriteriaBounds(criteria);
        var destination = CriteriaBounds(sums);
        var width = Math.Min(source.Right - source.Left + 1, 16384 - destination.Left + 1);
        var height = Math.Min(source.Bottom - source.Top + 1, 1_048_576 - destination.Top + 1);
        return (Area(criteria, source.Left, source.Top, width, height), Area(sums, destination.Left, destination.Top, width, height));

        static string Area(FormulaArea value, int left, int top, int width, int height)
        {
            var fixedColumn = value.First.Column <= value.Last.Column ? value.First.FixedColumn : value.Last.FixedColumn;
            var fixedRow = value.First.Row <= value.Last.Row ? value.First.FixedRow : value.Last.FixedRow;
            var sheet = value.First.Sheet is { } name ? QuoteSheet(name) + "!" : "";
            return sheet + Address(left, top) + ":" + Address(left + width - 1, top + height - 1);
            string Address(int column, int row) => (fixedColumn ? "$" : "") + XlsxWriter.ColumnName(column) + (fixedRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static (int Left, int Top, int Right, int Bottom) CriteriaBounds(FormulaArea value)
        => (value.First.Shape == 2 ? 1 : Math.Min(value.First.Column, value.Last.Column),
            value.First.Shape == 1 ? 1 : Math.Min(value.First.Row, value.Last.Row),
            value.First.Shape == 2 ? 16384 : Math.Max(value.First.Column, value.Last.Column),
            value.First.Shape == 1 ? 1_048_576 : Math.Max(value.First.Row, value.Last.Row));
}
