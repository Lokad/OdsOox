namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string RomanBindingPrefix = "_xlpm.rm.";

    private string? CompileRoman(MappedCall call)
    {
        if (call.Arguments.Count is < 1 or > 2 || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        var pointwise = InArrayCalculation();
        if (!ScalarOperandsStayWithinSheets(call)) { return null; }

        usesGeneratedText = true;
        var scope = new LetScope(CalendarPrefix(call, RomanBindingPrefix, nested: true), nested: true);
        var (rawNumber, number, whole) = ReadOperand(call.Arguments[0], "n", "4000");
        var hasMode = call.Arguments.Count == 2 && call.Arguments[1].Start != call.Arguments[1].End;
        var (rawMode, mode, form) = hasMode ? ReadOperand(call.Arguments[1], "m", "5") : ("0", "0", "0");

        // Give the native formatter numeric modes. Excel treats logical modes
        // differently from Calc even though the five numeric modes agree.
        var outside = $"(SIGN({number})<0)+({whole}>=4000)";
        if (hasMode) { outside += $"+(SIGN({mode})<0)+({form}>=5)"; }
        var result = $"IF({outside},#VALUE!,ROMAN({whole},{form}))";
        if (scope.Count == 0) { return result; }
        result = $"IF(ISERROR({number})*(1+ISERROR({mode})),{number},{result})";
        if (hasMode)
        {
            result = $"IF(ISERROR({mode})*(1+ISERROR({number})),{mode},{result})";
            var literalError = IsLiteralOperandError(call.Arguments[0]);
            var eager = literalError
                ? EagerOperandCondition(call.Arguments[1], rawMode, pointwise ? number : null)
                : EagerOperandCondition(call.Arguments[0], rawNumber, pointwise ? mode : null);
            if (eager is not null)
            {
                var error = literalError ? rawMode : rawNumber;
                result = $"IF({eager},{error},{result})";
            }
            if (pointwise) { result = GuardMissingArrayOperands(scope, call, number, mode, result); }
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        (string Raw, string Number, string Whole) ReadOperand((int Start, int End) argument, string stem, string limit)
        {
            if (TrySignedNumericLiteral(argument, out var literal) && literal is >= 0 and <= 4000 && literal == Math.Truncate(literal))
            {
                var integer = Dimension((int)literal);
                return (integer, integer, integer);
            }
            var (raw, reference) = BindWorksheetScalarOperand(scope, stem, argument, pointwise);
            var coerced = BindNumeralNumber(scope, stem, raw, reference, pointwise);
            return (raw, coerced, BindApproximateNonnegativeFloor(scope, stem, coerced, limit, pointwise));
        }
    }

    private static bool IsNumeralFunction(string name) => name is "ROMAN" or "ARABIC" or "DECIMAL" or "BASE" or "VALUE" || IsSignedRadixFunction(name);

    private string BindNumeralNumber(LetScope scope, string stem, string raw, string? reference, bool pointwise)
        => DateCalendarSupported
            ? BindBlankCellNumber(scope, stem, raw, reference, BindCalcCalendarSerial(scope, stem + "date.", raw, pointwise))
            : BindCalcNumberWithBlankCells(scope, stem, raw, reference);

    private static string ExpandNumeralOperand(LetScope scope, string name, string input,
        string inputRows, string inputColumns, string rows, string columns)
    {
        // Broadcast singleton axes before padding unequal non-singleton axes.
        var positions = $"_xlfn.SEQUENCE(IF({inputRows}=1,{rows},{inputRows}),IF({inputColumns}=1,{columns},{inputColumns}),1,1)";
        return scope.Bind(name, $"_xlfn.EXPAND(IF({positions}>0,{input},{input}),{rows},{columns},0)");
    }

    private bool ScalarOperandsStayWithinSheets(MappedCall call)
    {
        foreach (var argument in call.Arguments)
        {
            var (first, last) = Unwrap(argument);
            if (last != first + 1 || tokens[first].Area is not { } area || SameWorksheet(area)) { continue; }
            UnsupportedReference(call.Name + " cannot dereference an area across multiple worksheets.");
            return false;
        }
        return true;
    }

    private (string Value, string? Reference) BindWorksheetScalarOperand(LetScope scope, string stem, (int Start, int End) argument, bool pointwise)
    {
        var (first, last) = Unwrap(argument);
        var token = tokens[first];
        var area = last == first + 1 ? token.Area : null;
        var raw = BindCalcScalarOperand(scope, stem, argument);
        if (last == first + 1 && token.DefinedName && SelectorReadsFixedName(token.Text)) { return (raw, token.Text); }
        var reference = area is not null ? token.Text : null;
        if (pointwise || last == first + 1 && token.ComputedExtent == (1, 1) && token.ReferenceTest is not null
            || !(area is not null && !IsSingleCell(area) || last == first + 1 && token.MayReturnReference))
        { return (raw, reference); }

        // Calc can read a conditional reference from its original
        // expression but loses its usable geometry in a LET binding.
        var address = token.ReferenceTest is null ? raw : Argument(argument);
        var selected = area is null
            ? scope.Bind(stem + "ref", $"IFERROR({ReferenceSelectionTest(argument, includeAreas: true)},FALSE())")
            : null;
        var rows = Extent("rows", "ROWS");
        var columns = Extent("columns", "COLUMNS");
        var (row, column, misses) = BindWorksheetIntersection(scope, stem, address, rows, columns, "0", "0",
            area?.First.Sheet is not null, named: selected is not null);
        reference = $"INDEX({address},IF({misses},#VALUE!,{row}),{column})";
        var value = scope.Bind(stem + "selected", selected is null ? reference : $"IF({selected},{reference},{raw})");
        return (value, selected is null ? reference : null);

        string Extent(string name, string function) => scope.Bind(stem + name,
            selected is null ? $"{function}({address})" : $"IF({selected},{function}({address}),1)");
    }
}
