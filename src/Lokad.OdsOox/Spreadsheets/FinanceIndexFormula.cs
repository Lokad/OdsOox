using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private int financeIndexBindings;
    private bool financeIndexArrayFormula;

    private string? CompileFinanceIndexProjection(MappedCall call, MappedCall consumer)
    {
        if (call.Arguments.Count is < 1 or > 3)
        { return UnsupportedReference("INDEX in a finance operand requires at most three arguments for a worksheet range."); }
        if (!IsWorksheetIndexRange(call.Arguments[0]))
        { return UnsupportedReference("INDEX in a finance operand requires one explicit worksheet range."); }
        var array = InAuthoredArrayCalculation();
        var reduction = array && IsArrayDepreciation(consumer.Name) ? DepreciationArrayConsumer(consumer) : null;
        if (namedDefinition || validationScalar || validationRange || array && reduction is null)
        { return UnsupportedReference("INDEX with live finance positions requires a scalar worksheet formula or an SLN or SYD slice in SUMPRODUCT or a paired statistic."); }
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference("INDEX with live finance positions requires the default calendar settings for text coercion."); }
        if (!ScalarArgument(call, Selector(1)) || !ScalarArgument(call, Selector(2))) { return null; }

        var prefix = "_xlpm.ix." + (financeIndexBindings++).ToString(CultureInfo.InvariantCulture) + ".";
        var scope = new LetScope(prefix, true, consumer.Name == "VDB" || array ? NextVariableBalanceBinding : null);
        var (row, column, selector) = reduction is not null && LiteralPosition(1, int.MaxValue, out var rowLiteral)
                && LiteralPosition(2, short.MaxValue, out var columnLiteral)
            ? (rowLiteral, columnLiteral, null) : BindSelectors();

        var range = Argument(call.Arguments[0]);
        var height = scope.Bind("height", $"ROWS({range})");
        var width = scope.Bind("width", $"COLUMNS({range})");
        // With exactly two arguments Calc reads the second argument across a horizontal vector.
        if (call.Arguments.Count == 2)
        {
            column = scope.Bind("column", $"IF({height}=1,{row},0)");
            row = scope.Bind("row", $"IF({height}=1,0,{row})");
        }

        var outside = $"({row}>{height})+({column}>{width})";
        var failure = scope.Bind("failure", selector is null ? outside
            : $"IFERROR({outside}+(MIN({row},{column})<0)+ISERROR({selector}),1)");
        string expression;
        if (reduction is not null)
        {
            var firstRow = Endpoint(row, "1");
            var firstColumn = Endpoint(column, "1");
            var lastRow = Endpoint(row, height);
            var lastColumn = Endpoint(column, width);
            var reference = $"(INDEX({range},{firstRow},{firstColumn}):INDEX({range},{lastRow},{lastColumn}))";
            call.FinanceSliceReference = reference;
            RegisterDepreciationArrayOperand(consumer, reduction);
            var value = selector is null ? reference
                : $"IF(ISERROR({selector}),{selector},IF(MIN({row},{column})<0,#VALUE!,{reference}))";
            expression = scope.Finish(call, value);
        }
        else
        {
            expression = scope.Finish(call, Intersect());
        }
        CheckNesting(expression, "INDEX");
        call.FinanceSelectionFailure = failure;
        consumer.HasFinanceIndexProjection = true;
        // The generated selector vector needs an array record even though the source formula is scalar.
        financeIndexArrayFormula = true;
        return expression;

        (string Row, string Column, string Selector) BindSelectors()
        {
            var rawRow = Position(1, "rawRow", out var rowExpression);
            var rawColumn = Position(2, "rawColumn", out var columnExpression);
            var (row, column) = BindFinanceIndexPositions(scope, rawRow, rawColumn);
            // Evaluated expressions can fail before INDEX coerces its column and then its row.
            var error = $"0*{column}+{row}";
            if (columnExpression) { error = PreserveEagerOperandError(Selector(2), rawColumn, error, null); }
            if (rowExpression) { error = PreserveEagerOperandError(Selector(1), rawRow, error, null); }
            return (row, column, scope.Bind("selector", error));
        }

        bool LiteralPosition(int slot, int maximum, out string position)
        {
            var argument = Selector(slot);
            var (start, end) = Unwrap(argument);
            position = "0";
            if (start == end) { return true; }
            if (!TrySignedNumericLiteral(argument, out var value) || value < 0 || value > maximum || value != Math.Truncate(value))
            { return false; }
            position = Dimension((int)value);
            return true;
        }

        static string Endpoint(string selector, string fallback)
            => selector == "0" ? fallback : char.IsAsciiDigit(selector[0]) ? selector : $"IF({selector},{selector},{fallback})";

        string Intersect()
        {
            var (first, _) = Unwrap(call.Arguments[0]);
            var (localRow, localColumn, misses) =
                BindFinanceIntersection(scope, range, height, width, row, column, tokens[first].Area?.First.Sheet is not null);
            var selectedRow = $"IF(ISERROR({selector}),{selector},IF({failure},{row},IF({misses},#VALUE!,{localRow})))";
            var selectedColumn = $"IFERROR(IF({failure},{column},{localColumn}),1)";
            return $"INDEX({range},{selectedRow},{selectedColumn})";
        }

        (int Start, int End) Selector(int slot) => slot < call.Arguments.Count ? call.Arguments[slot] : default;

        string Position(int slot, string stem, out bool computed)
        {
            var argument = Selector(slot);
            var (start, end) = Unwrap(argument);
            computed = false;
            if (start == end) { return "0"; }
            if (end == start + 1 && (tokens[start].Area is not null || tokens[start].NumericLiteral
                || tokens[start].Text.StartsWith('"') || IsError(tokens[start].Text)))
            { return Argument(argument); }
            computed = true;
            return BindCalcScalarOperand(scope, stem, argument);
        }
    }

    private static (string Row, string Column, string Misses) BindFinanceIntersection(LetScope scope,
        string range, string height, string width, string row, string column, bool qualified)
    {
        var corner = $"INDEX({range},1,1)";
        var localRow = scope.Bind("localRow", $"IF({row},{row},IF({height}=1,1,ROW()-ROW({corner})+1))");
        var localColumn = scope.Bind("localColumn", $"IF({column},{column},IF({width}=1,1,COLUMN()-COLUMN({corner})+1))");
        var sameSheet = qualified ? $",_xlfn.SHEET({range})=_xlfn.SHEET()" : "";
        var rectangle = $"AND({row}=0,{column}=0,{height}>1,{width}>1{sameSheet})";
        var misses = $"OR({localRow}<1,{localRow}>{height},{localColumn}<1,{localColumn}>{width},{rectangle})";
        return (localRow, localColumn, misses);
    }

    private static (string Value, string Reference) BindDepreciationIntersection(LetScope scope, Token token)
    {
        var range = scope.Bind("area", token.Text);
        var height = scope.Bind("height", $"ROWS({range})");
        var width = scope.Bind("width", $"COLUMNS({range})");
        var (row, column, misses) = BindFinanceIntersection(scope, range, height, width, "0", "0", token.Area?.First.Sheet is not null);
        var selectedRow = scope.Bind("intersectionRow", $"IF({misses},#VALUE!,{row})");
        var reference = $"INDEX({token.Text},{selectedRow},{column})";
        return (scope.Bind("intersectionValue", reference), reference);
    }

    private MappedCall? DepreciationArrayConsumer(MappedCall depreciation)
    {
        // Qualify the pointwise wrappers together with the consuming reduction.
        var index = frames.FindLastIndex(frame => frame.Mapped == depreciation) - 1;
        for (; index >= 0; index--)
        {
            var frame = frames[index];
            if (frame.Mapped is { } reduction && (reduction.Name == "SUMPRODUCT" || IsPairedData(reduction))) { return reduction; }
            if (frame.Function && frame.Mapped?.Name is not ("IFERROR" or "ISERROR")) { return null; }
        }
        return null;
    }

    private void RegisterDepreciationArrayOperand(MappedCall depreciation, MappedCall reduction)
    {
        depreciation.FinanceArrayOperandCount++;
        reduction.HasArrayDepreciation = true;
        financeIndexArrayFormula = true;
    }

    private static (string Row, string Column) BindFinanceIndexPositions(LetScope scope, string rawRow, string rawColumn)
    {
        var operands = scope.Bind("operands", $"CHOOSE({{1;2}},{rawColumn},{rawRow})");
        var trimmed = scope.Bind("trimmed", $"IF(ISTEXT({operands}),TRIM({operands}),{operands})");
        var text = scope.Bind("text", $"""IF(MID({trimmed},11,1)="T",REPLACE({trimmed},11,1," "),{trimmed})""");
        var clock = scope.Bind("clock", $"""ISNUMBER(IFERROR(LEFT({text},FIND(":",{text})-1)*1,""))""");
        var number = scope.Bind("number", $"IFERROR(TRUNC({text}),"
            + $"""IF({clock}*(LEFT({text},1)="-"),-TRUNC(MID({text},2,32767)),IF({text}="TRUE",1,IF({text}="FALSE",0,#VALUE!))))""");
        var date = scope.Bind("date", $"IF(ISTEXT({text})*(1-{clock}),IFERROR(DATEVALUE({text}),-1),-1)");
        // Shift the dates around the ODF epoch into a Gregorian cycle supported by both readers.
        var shifted = scope.Bind("shifted", $"""SUBSTITUTE({text},"1899","2299")""");
        var shiftedDate = scope.Bind("shiftedDate", $"IF(({date}<0)*ISTEXT({text}),IFERROR(DATEVALUE({shifted}),0),0)");
        var shift = scope.Bind("shift", "2-DATE(1900,1,1)");
        var nearEpoch = $"IF(ABS({shiftedDate}-146097)<2,TRUNC({shifted}*1-146097),{number})";
        var positions = scope.Bind("positions", $"IF(({date}>0)*({date}<60),{number}+{shift},IF(({date}=60)*{shift},#VALUE!,{nearEpoch}))");
        // Signed-width overflow occurs during coercion. In-width negative ordinals fail after both coercions.
        var valid = scope.Bind("valid", $"IF(ABS({positions}+0.5)>{{32767.5;2147483647.5}},#VALUE!,{positions})");
        return (scope.Bind("ordinalRow", $"INDEX({valid},2)"), scope.Bind("ordinalColumn", $"INDEX({valid},1)"));
    }

    private string BindFinanceOperand(LetScope scope, string stem, (int Start, int End) argument, out string? selectionFailure)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1 && tokens[start] is { FinanceSelectionFailure: { } failure, GeneratedLet: { } selection })
        {
            foreach (var declaration in selection.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
            selectionFailure = failure;
            return scope.Bind(stem + "raw", selection.Result);
        }
        selectionFailure = null;
        return BindCalcScalarOperand(scope, stem, argument);
    }

    private string PreserveFinanceOperandError((int Start, int End) argument, string raw, string result, string? selectionFailure)
        => selectionFailure is null ? PreserveEagerOperandError(argument, raw, result, null)
            : $"IF(IF(ISERROR({raw}),{selectionFailure},FALSE()),{raw},{result})";
}
