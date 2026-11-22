using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private int financeIndexBindings;
    private bool financeIndexArrayFormula;
    private bool ordinaryIndexArithmetic;

    private enum WorksheetIndexUse { Native, Scalar, SumRange }

    private readonly record struct FinanceSliceKey(string Source, string Row, string Column, int Arity);
    private readonly record struct FinanceIndexOrdinals(string RawRow, string RawColumn, string Row, string Column, string First);

    private readonly record struct FinanceIndexSlice(FinanceSliceKey Key, string Height, string Width, string Row, string Column,
        string? Selector, FinanceIndexOrdinals? Ordinals)
    {
        public string Source => Key.Source;

        public string Reference(string source)
            => $"(INDEX({source},{Endpoint(Row, "1")},{Endpoint(Column, "1")}):INDEX({source},{Endpoint(Row, Height)},{Endpoint(Column, Width)}))";

        public string Value(string reference) => Selector is null ? reference
            : $"IF(ISERROR({Selector}),{Selector},IF(MIN({Row},{Column})<0,#VALUE!,{reference}))";

        private static string Endpoint(string selector, string fallback)
            => selector == "0" ? fallback : char.IsAsciiDigit(selector[0]) ? selector : $"IF({selector},{selector},{fallback})";
    }

    private string? CompileWorksheetIndexProjection(MappedCall call, MappedCall? consumer)
    {
        var ordinary = call.WorksheetIndex != WorksheetIndexUse.Native;
        var consumerName = consumer?.Name ?? "";
        var parity = IsParityFunction(consumerName);
        var text = IsMappedTextFunction(consumerName);
        var operand = parity ? "parity" : text ? consumerName : "finance";
        if (call.Arguments.Count is < 1 or > 3)
        { return UnsupportedReference($"INDEX in a {operand} operand requires at most three arguments for a worksheet range."); }
        if (!IsWorksheetIndexSource(call.Arguments[0], allowSingleCell: ordinary))
        { return UnsupportedReference($"INDEX in a {operand} operand requires one explicit worksheet range."); }
        var array = InAuthoredArrayCalculation();
        var reduction = array && consumer is not null && IsArrayDepreciation(consumerName) ? DepreciationArrayConsumer(consumer) : null;
        if (namedDefinition || validationScalar || validationRange || array && reduction is null)
        { return UnsupportedReference(parity || text ? $"INDEX with live {operand} positions requires a scalar worksheet formula."
            : "INDEX with live finance positions requires a scalar worksheet formula or an SLN or SYD slice in SUMPRODUCT or a paired statistic."); }
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference($"INDEX with live {operand} positions requires the default calendar settings for text coercion."); }
        if (!ScalarArgument(call, Selector(1)) || !ScalarArgument(call, Selector(2))) { return null; }

        var prefix = "_xlpm.ix." + (financeIndexBindings++).ToString(CultureInfo.InvariantCulture) + ".";
        var scope = new LetScope(prefix, true, ordinary || consumerName == "VDB" || array ? NextVariableBalanceBinding : null);
        FinanceIndexOrdinals? ordinals = null;
        var (row, column, selector) = (reduction is not null || call.WorksheetIndex == WorksheetIndexUse.SumRange)
                && LiteralPosition(1, int.MaxValue, out var rowLiteral)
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
            var key = new FinanceSliceKey(range, Argument(Selector(1)), Argument(Selector(2)), call.Arguments.Count);
            var slice = new FinanceIndexSlice(key, height, width, row, column, selector, ordinals);
            call.FinanceSlice = slice;
            if (consumer is not null) { RegisterDepreciationArrayOperand(consumer, reduction); }
            expression = scope.Finish(call, slice.Value(slice.Reference(range)));
        }
        else if (call.WorksheetIndex == WorksheetIndexUse.SumRange)
        {
            expression = scope.Finish(call, OrdinaryReference(row, column, null));
        }
        else
        {
            var selected = Intersect();
            if (parity || text || ordinary)
            {
                selected = scope.Bind("selected", selected);
                scope.ArrayEagerError = $"IF({failure},{selected},0)";
            }
            expression = scope.Finish(call, selected);
        }
        CheckNesting(expression, "INDEX");
        call.FinanceSelectionFailure = failure;
        if (consumer is not null)
        {
            if (ordinary) { consumer.HasOrdinaryIndex = true; }
            else { consumer.HasFinanceIndexProjection = true; }
        }
        ordinaryIndexArithmetic |= ordinary && !frames.Exists(static frame => frame.Function);
        // The generated selector vector needs an array record even though the source formula is scalar.
        financeIndexArrayFormula = true;
        return expression;

        (string Row, string Column, string Selector) BindSelectors()
        {
            var rawRow = Position(1, "rawRow", out var rowExpression);
            var rawColumn = Position(2, "rawColumn", out var columnExpression);
            var (row, column) = BindFinanceIndexPositions(scope, rawRow, rawColumn, out var first);
            if (reduction is not null) { ordinals = new(rawRow, rawColumn, row, column, first); }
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

        string Intersect()
        {
            var (first, _) = Unwrap(call.Arguments[0]);
            var (localRow, localColumn, misses) =
                BindFinanceIntersection(scope, range, height, width, row, column, tokens[first].Area?.First.Sheet is not null);
            if (ordinary) { return OrdinaryReference(localRow, localColumn, misses); }
            var selectedRow = $"IF(ISERROR({selector}),{selector},IF({failure},{row},IF({misses},#VALUE!,{localRow})))";
            var selectedColumn = $"IFERROR(IF({failure},{column},{localColumn}),1)";
            return $"INDEX({range},{selectedRow},{selectedColumn})";
        }

        string OrdinaryReference(string selectRow, string selectColumn, string? misses)
        {
            // Native INDEX could coerce the shifted column a second time in Calc's two-argument form.
            var outsideRow = $"{height}+1";
            var fault = selector is null ? outsideRow : $"IF(ISERROR({selector}),{selector},IF(MIN({row},{column})<0,#VALUE!,{outsideRow}))";
            var insideRow = misses is null ? selectRow : $"IF({misses},#VALUE!,{selectRow})";
            var insideColumn = misses is null ? selectColumn : $"IF({misses},1,{selectColumn})";
            return $"INDEX({range},IF({failure},{fault},{insideRow}),IF({failure},1,{insideColumn}))";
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

    private string CompileWorksheetAbs(MappedCall call)
    {
        RequireArguments(call, 1);
        var scope = new LetScope("", InLetComposition(), NextVariableBalanceBinding);
        var operand = BindGuardedScalarOperand(scope, call.Arguments[0], out var error);
        var result = $"ABS({operand})";
        if (error is not null) { result = $"IF(ISERROR({error}),{error},{result})"; }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string CompileWorksheetSum(MappedCall call)
    {
        var scope = new LetScope("", InLetComposition(), NextVariableBalanceBinding);
        var arguments = new string[call.Arguments.Count];
        List<string> eagerErrors = [];
        List<string> referenceErrors = [];
        for (var i = 0; i < arguments.Length; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[i];
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start] is { FinanceSelectionFailure: { } failure, GeneratedLet: { } selection })
            {
                foreach (var binding in selection.Declarations) { scope.BindName(binding.Name, binding.Value); }
                var numbers = BindReference(selection.Result, false);
                eagerErrors.Add(scope.Bind("selectionError", $"IF({failure},INDEX({numbers},1,1),0)"));
                arguments[i] = numbers;
            }
            else if (end == start + 1 && tokens[start].Area is { } area && SameWorksheet(area))
            { arguments[i] = BindReference(tokens[start].Text, IsSingleCell(area)); }
            else if (IsLiteralOperandError(argument))
            {
                arguments[i] = TokenText(argument);
                referenceErrors.Add(arguments[i]);
            }
            else if (start < end && !(end == start + 1 && (tokens[start].NumericLiteral || tokens[start].Text.StartsWith('"')))
                && (IsScalarTest(argument) || GeneratedLetOperand(argument) is not null))
            {
                var value = BindGuardedScalarOperand(scope, argument, out var error);
                if (error is not null) { eagerErrors.Add(error); }
                eagerErrors.Add(scope.Bind("scalarError", ScalarResultError(value)));
                arguments[i] = value;
            }
            else { arguments[i] = TokenText(argument); }
        }
        // Positions and other expressions fail in authored order. SUM then reads references
        // from the last argument to the first, and cells within each range by column.
        referenceErrors.Reverse();
        var errorOrder = scope.Bind("firstError", FirstExpressionError([.. eagerErrors, .. referenceErrors]));
        var sum = NativeCall(call.Name, arguments);
        var expression = scope.Finish(call, $"IF(ISERROR({errorOrder}),{errorOrder},{sum})");
        CheckNesting(expression, call.Name);
        return expression;

        string BindReference(string reference, bool singleCell)
        {
            // Calc sums referenced logicals and ignores text, including a formula returning empty text.
            var numbers = scope.Bind("numbers", CoerceSumProductOperand(reference));
            if (singleCell) { referenceErrors.Add(numbers); }
            else
            {
                var rows = BindOperandExtent(scope, "rows", "ROWS", numbers, null);
                var columns = BindOperandExtent(scope, "columns", "COLUMNS", numbers, null);
                var scan = $"SUMPRODUCT(--ISERROR({numbers}))>0";
                referenceErrors.Add(scope.Bind("cellError", BindFirstColumnError(scope, numbers, rows, columns, scan, "0")));
            }
            return numbers;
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

    private static (string Row, string Column) BindFinanceIndexPositions(LetScope scope, string rawRow, string rawColumn, out string first)
    {
        first = scope.Bind("operands", $"CHOOSE({{1;2}},{rawColumn},{rawRow})");
        var valid = BindFinanceOrdinals(scope, first, "{32767.5;2147483647.5}");
        return (scope.Bind("ordinalRow", $"INDEX({valid},2)"), scope.Bind("ordinalColumn", $"INDEX({valid},1)"));
    }

    private static string BindFinanceOrdinals(LetScope scope, string operands, string limits)
    {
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
        return scope.Bind("valid", $"IF(ABS({positions}+0.5)>{limits},#VALUE!,{positions})");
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

    private static (string Raw, string Reference) BindFinanceSlice(LetScope scope, FinanceIndexSlice slice, LetProgram selection, bool packed)
    {
        var source = scope.Bind("indexSource", slice.Source);
        var skipThrough = packed ? slice.Ordinals?.Column : null;
        foreach (var declaration in selection.Declarations)
        {
            if (skipThrough is not null)
            {
                if (declaration.Name == skipThrough) { skipThrough = null; }
                continue;
            }
            var value = declaration.Name == slice.Height ? $"ROWS({source})"
                : declaration.Name == slice.Width ? $"COLUMNS({source})" : declaration.Value;
            scope.BindName(declaration.Name, value);
        }
        // ISFORMULA needs the selected reference to distinguish empty text from blank cells in Calc.
        var reference = slice.Reference(source);
        return (scope.Bind("indexValue", slice.Value(reference)), reference);
    }

    private static bool BindPackedFinanceIndexPositions(LetScope scope, IReadOnlyList<(FinanceIndexOrdinals Ordinals, LetProgram Program)> selections)
    {
        // CHOOSE accepts up to 254 choices. Wider expressions retain the per-slice decoder and format checks.
        if (selections.Count is < 2 or > 127) { return false; }
        var operands = new List<string>(selections.Count * 2);
        foreach (var (ordinals, program) in selections)
        {
            foreach (var declaration in program.Declarations)
            {
                if (declaration.Name == ordinals.First) { break; }
                scope.BindName(declaration.Name, declaration.Value);
            }
            operands.Add(ordinals.RawColumn);
            operands.Add(ordinals.RawRow);
        }
        var indexes = string.Join(';', Enumerable.Range(1, operands.Count).Select(Dimension));
        var limits = string.Join(';', Enumerable.Repeat("32767.5;2147483647.5", selections.Count));
        var packed = scope.Bind("operands", $"CHOOSE({{{indexes}}},{string.Join(',', operands)})");
        var valid = BindFinanceOrdinals(scope, packed, $"{{{limits}}}");
        for (var index = 0; index < selections.Count; index++)
        {
            var ordinals = selections[index].Ordinals;
            scope.BindName(ordinals.Row, $"INDEX({valid},{Dimension(index * 2 + 2)})");
            scope.BindName(ordinals.Column, $"INDEX({valid},{Dimension(index * 2 + 1)})");
        }
        return true;
    }

    private string PreserveFinanceOperandError((int Start, int End) argument, string raw, string result, string? selectionFailure)
        => selectionFailure is null ? PreserveEagerOperandError(argument, raw, result, null)
            : $"IF(IF(ISERROR({raw}),{selectionFailure},FALSE()),{raw},{result})";
}
