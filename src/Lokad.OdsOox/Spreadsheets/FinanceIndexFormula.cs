using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private int financeIndexBindings;
    private bool ordinaryIndexArithmetic;

    private enum WorksheetIndexUse { Native, Scalar, SumRange, ReferenceTest, FormulaTest, FormulaStatus }
    private enum IndexNumberUse { Arithmetic, Ordinal }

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

    private string? CompileWorksheetIndexProjection(MappedCall call, MappedCall? consumer, bool preciseOrdinals)
    {
        var ordinary = call.WorksheetIndex != WorksheetIndexUse.Native;
        var consumerName = consumer?.Name ?? "";
        var parity = IsParityFunction(consumerName);
        var text = IsMappedTextFunction(consumerName);
        var operand = parity ? "parity" : text ? consumerName : "finance";
        if (call.Arguments.Count is < 1 or > 3)
        { return UnsupportedReference($"INDEX in a {operand} operand requires at most three arguments for a worksheet range."); }
        var named = IsNamedFormulaPresenceIndexSource(call);
        if (!IsWorksheetIndexSource(call.Arguments[0], allowSingleCell: ordinary) && !named)
        { return UnsupportedReference($"INDEX in a {operand} operand requires one explicit worksheet range."); }
        var array = InAuthoredArrayCalculation();
        var reduction = array && consumer is not null && IsArrayDepreciation(consumerName) ? DepreciationArrayConsumer(consumer) : null;
        if (namedDefinition || validationScalar || validationRange || array && reduction is null)
        { return UnsupportedReference(parity || text ? $"INDEX with live {operand} positions requires a scalar worksheet formula."
            : "INDEX with live finance positions requires a scalar worksheet formula or an SLN or SYD slice in SUMPRODUCT or a paired statistic."); }
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference($"INDEX with live {operand} positions requires the default calendar settings for text coercion."); }
        if (!ScalarArgument(call, Selector(1)) || !ScalarArgument(call, Selector(2))) { return null; }

        var rowSteps = ReadIndexArithmetic(Selector(1));
        var columnSteps = ReadIndexArithmetic(Selector(2));
        var prefix = "_xlpm.ix." + (financeIndexBindings++).ToString(CultureInfo.InvariantCulture) + ".";
        var compact = ordinary || consumerName == "VDB" || array || rowSteps is not null || columnSteps is not null;
        var scope = new LetScope(prefix, true, compact ? NextVariableBalanceBinding : null);
        FinanceIndexOrdinals? ordinals = null;
        var (row, column, selector) = (reduction is not null || call.WorksheetIndex is WorksheetIndexUse.SumRange or WorksheetIndexUse.FormulaTest or WorksheetIndexUse.FormulaStatus)
                && TryLiteralIndexPosition(Selector(1), int.MaxValue, out var rowLiteral)
                && TryLiteralIndexPosition(Selector(2), short.MaxValue, out var columnLiteral)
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
        else if (call.WorksheetIndex == WorksheetIndexUse.ReferenceTest)
        {
            expression = scope.FinishLogical(call, $"NOT({failure})");
        }
        else if (call.WorksheetIndex == WorksheetIndexUse.FormulaTest)
        {
            expression = scope.FinishLogical(call, TestFormulaPresence(Intersect()));
        }
        else if (call.WorksheetIndex == WorksheetIndexUse.FormulaStatus)
        {
            var reference = Intersect();
            var value = scope.Bind("selectedValue", reference);
            var presence = FormulaPresenceCode(value, reference);
            if (named)
            {
                // A scalar named value is not a Calc INDEX range. A failing
                // selector can still supply the original #N/A error.
                var wrongSource = selector is null ? Dimension(FormulaPresenceError)
                    : $"IF(ISNA({selector}),{FormulaPresenceNotAvailable},{FormulaPresenceError})";
                presence = $"IF(ISREF({range}),{presence},{wrongSource})";
            }
            scope.Finish(call, presence);
            if (call.GeneratedLet is { } status) { call.PresenceStatus = new(status, true); }
            call.GeneratedLet = null;
            return TokenText((call.Opening, tokens.Count)) + ")";
        }
        else
        {
            var selected = Intersect();
            if (call.WorksheetIndex == WorksheetIndexUse.Scalar) { call.ComparisonIndexReference = selected; }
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
        requiresSingleCellArray = true;
        return expression;

        (string Row, string Column, string Selector) BindSelectors()
        {
            var rowExpression = rowSteps is not null;
            var columnExpression = columnSteps is not null;
            var rawRow = rowSteps is null ? Position(1, "rawRow", out rowExpression) : "";
            var rawColumn = columnSteps is null ? Position(2, "rawColumn", out columnExpression) : "";
            string row, column;
            if (rowSteps is null && columnSteps is null)
            {
                (row, column) = BindFinanceIndexPositions(scope, rawRow, rawColumn, preciseOrdinals, out var first);
                if (reduction is not null) { ordinals = new(rawRow, rawColumn, row, column, first); }
            }
            else
            {
                var (rowNumber, columnNumber) = BindIndexExpressions(scope, (tokens, rowSteps, rawRow),
                    (tokens, columnSteps, rawColumn), preciseOrdinals);
                if (rowSteps is not null) { rawRow = rowNumber; }
                if (columnSteps is not null) { rawColumn = columnNumber; }
                column = BindPosition(columnNumber, short.MaxValue);
                row = BindPosition(rowNumber, int.MaxValue);
            }
            // Evaluated expressions can fail before INDEX coerces its column and then its row.
            var error = $"0*{column}+{row}";
            if (columnExpression) { error = PreserveEagerOperandError(Selector(2), rawColumn, error, null); }
            if (rowExpression) { error = PreserveEagerOperandError(Selector(1), rawRow, error, null); }
            return (row, column, scope.Bind("selector", error));

            string BindPosition(string input, int limit)
            {
                if (TryFiniteNumber(input, out var number) && number >= 0 && number <= limit && number == Math.Truncate(number))
                { return Dimension((int)number); }
                var position = preciseOrdinals ? BindPreciseOrdinal(scope, input)
                    : scope.Bind("position", $"TRUNC({input})");
                return scope.Bind("ordinal", $"IF(ABS({position}+0.5)>{Dimension(limit)}.5,#VALUE!,{position})");
            }
        }

        string Intersect()
        {
            var (first, _) = Unwrap(call.Arguments[0]);
            var (localRow, localColumn, misses) =
                BindWorksheetIntersection(scope, "", range, height, width, row, column, tokens[first].Area?.First.Sheet is not null, named);
            if (ordinary) { return OrdinaryReference(localRow, localColumn, misses); }
            var selectedRow = $"IF(ISERROR({selector}),{selector},IF({failure},{row},IF({misses},#VALUE!,{localRow})))";
            var selectedColumn = $"IFERROR(IF({failure},{column},{localColumn}),1)";
            return $"INDEX({range},{selectedRow},{selectedColumn})";
        }

        string OrdinaryReference(string selectRow, string selectColumn, string? misses)
            => BindWorksheetIndexReference(scope, range, height, row, column, selector, failure, selectRow, selectColumn, misses,
                bindCoordinates: call.WorksheetIndex == WorksheetIndexUse.FormulaStatus);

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

    private static string BindWorksheetIndexReference(LetScope scope, string range, string height, string row, string column,
        string? selector, string failure, string selectRow, string selectColumn, string? misses, bool bindCoordinates)
    {
        // An out-of-range INDEX preserves the reference error in both readers.
        var outsideRow = $"{height}+1";
        var fault = selector is null ? outsideRow : $"IF(ISERROR({selector}),{selector},IF(MIN({row},{column})<0,#VALUE!,{outsideRow}))";
        var insideRow = misses is null ? selectRow : $"IF({misses},#VALUE!,{selectRow})";
        var insideColumn = misses is null ? selectColumn : $"IF({misses},1,{selectColumn})";
        var indexRow = $"IF({failure},{fault},{insideRow})";
        var indexColumn = $"IF({failure},1,{insideColumn})";
        if (bindCoordinates)
        {
            indexRow = scope.Bind("selectedRow", indexRow);
            indexColumn = scope.Bind("selectedColumn", indexColumn);
        }
        return $"INDEX({range},{indexRow},{indexColumn})";
    }

    private bool TryLiteralIndexPosition((int Start, int End) argument, int maximum, out string position)
    {
        var (start, end) = Unwrap(argument);
        position = "0";
        if (start == end) { return true; }
        if (!TrySignedNumericLiteral(argument, out var value) || value < 0 || value > maximum || value != Math.Truncate(value))
        { return false; }
        position = Dimension((int)value);
        return true;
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

    private static (string Row, string Column, string Misses) BindWorksheetIntersection(LetScope scope, string stem,
        string range, string height, string width, string row, string column, bool qualified, bool named)
    {
        var corner = $"INDEX({range},1,1)";
        var localRow = scope.Bind(stem + "localRow", $"IF({row},{row},IF({height}=1,1,ROW()-ROW({corner})+1))");
        var localColumn = scope.Bind(stem + "localColumn", $"IF({column},{column},IF({width}=1,1,COLUMN()-COLUMN({corner})+1))");
        var sameSheet = qualified || named ? $"_xlfn.SHEET({range})=_xlfn.SHEET()" : "";
        var rectangle = $"AND({row}=0,{column}=0,{height}>1,{width}>1{(qualified ? "," + sameSheet : "")})";
        if (named) { rectangle = $"IF({rectangle},{sameSheet},FALSE())"; }
        var misses = $"OR({localRow}<1,{localRow}>{height},{localColumn}<1,{localColumn}>{width},{rectangle})";
        return (localRow, localColumn, misses);
    }

    private static (string Value, string Reference) BindWorksheetCellIntersection(LetScope scope, string stem, Token token)
    {
        var range = scope.Bind(stem + "area", token.Text);
        var height = scope.Bind(stem + "height", $"ROWS({range})");
        var width = scope.Bind(stem + "width", $"COLUMNS({range})");
        var (row, column, misses) = BindWorksheetIntersection(scope, stem, range, height, width, "0", "0", token.Area?.First.Sheet is not null, false);
        var selectedRow = scope.Bind(stem + "intersectionRow", $"IF({misses},#VALUE!,{row})");
        var reference = $"INDEX({token.Text},{selectedRow},{column})";
        return (scope.Bind(stem + "intersectionValue", reference), reference);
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
        requiresSingleCellArray = true;
    }

    private static (string Row, string Column) BindFinanceIndexPositions(LetScope scope, string rawRow, string rawColumn,
        bool preciseOrdinals, out string first)
    {
        first = scope.Bind("operands", $"CHOOSE({{1;2}},{rawColumn},{rawRow})");
        var valid = BindFinanceOrdinals(scope, first, "{32767.5;2147483647.5}", preciseOrdinals);
        return (scope.Bind("ordinalRow", $"INDEX({valid},2)"), scope.Bind("ordinalColumn", $"INDEX({valid},1)"));
    }

    private IReadOnlyList<ArithmeticStep>? ReadIndexArithmetic((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end <= start + 1) { return null; }
        var readsData = false;
        for (var i = start; i < end; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[i];
            if (token.Before || token.After) { return null; }
            if (token.Area is { } area)
            {
                if (!IsSingleCell(area)) { return null; }
                readsData = true;
            }
            else if (token.Text.StartsWith('"')) { readsData = true; }
            else if (!token.NumericLiteral && !IsError(token.Text)
                && token.Text is not ("+" or "-" or "*" or "/" or "%" or "(" or ")")) { return null; }
        }
        return readsData ? ReadArithmeticSteps(start, end, pointwise: false, out _) : null;
    }

    private (string Row, string Column) BindIndexExpressions(LetScope scope,
        (IReadOnlyList<Token> Tokens, IReadOnlyList<ArithmeticStep>? Steps, string Raw) row,
        (IReadOnlyList<Token> Tokens, IReadOnlyList<ArithmeticStep>? Steps, string Raw) column, bool preciseOrdinals)
    {
        var inputs = new List<string>();
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
        AddInputs(column.Tokens, column.Steps, column.Raw);
        AddInputs(row.Tokens, row.Steps, row.Raw);
        if (inputs.Count > 254) { Limit("An INDEX position expression exceeds the XLSX CHOOSE argument bound."); }
        var packed = inputs[0];
        if (inputs.Count > 1)
        {
            var indexes = string.Join(';', Enumerable.Range(1, inputs.Count).Select(Dimension));
            packed = scope.Bind("operands", $"CHOOSE({{{indexes}}},{string.Join(',', inputs)})");
        }
        var decoded = BindIndexNumbers(scope, packed, IndexNumberUse.Arithmetic, preciseOrdinals);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        return (Evaluate(row.Tokens, row.Steps, row.Raw), Evaluate(column.Tokens, column.Steps, column.Raw));

        void AddInputs(IReadOnlyList<Token> leaves, IReadOnlyList<ArithmeticStep>? steps, string raw)
        {
            if (steps is null) { Add(raw); return; }
            foreach (var step in steps)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (step.Operator == '\0' && IsIndexArithmeticData(leaves[step.Token])) { Add(leaves[step.Token].Text); }
            }
        }

        void Add(string value)
        {
            if (TryFiniteNumber(value, out _)) { return; }
            if (ordinals.TryAdd(value, inputs.Count + 1)) { inputs.Add(value); }
        }

        string Read(string input)
        {
            if (TryFiniteNumber(input, out _)) { return input; }
            if (inputs.Count == 1) { return decoded; }
            if (!values.TryGetValue(input, out var value))
            {
                value = scope.Bind("operand" + Dimension(ordinals[input]), $"INDEX({decoded},{Dimension(ordinals[input])})");
                values.Add(input, value);
            }
            return value;
        }

        string Evaluate(IReadOnlyList<Token> leaves, IReadOnlyList<ArithmeticStep>? steps, string raw)
        {
            if (steps is null) { return Read(raw); }
            var results = new string[steps.Count];
            List<string> operations = [];
            for (var slot = 0; slot < steps.Count; slot++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var step = steps[slot];
                if (step.Operator == '\0')
                {
                    var token = leaves[step.Token];
                    results[slot] = IsIndexArithmeticData(token) ? Read(token.Text) : token.Text;
                    continue;
                }
                var right = results[step.Right];
                var expression = step.Operator switch { 'n' => $"-({right})", 'p' => right, _ => $"({right})%" };
                if (step.Left >= 0)
                {
                    var left = results[step.Left];
                    var arithmetic = $"({left}){step.Operator}({right})";
                    if (step.Operator is '+' or '-')
                    {
                        // With a small literal, cancellation at the final step cannot change the truncated position.
                        var finalOffset = slot == steps.Count - 1 && (SmallLiteral(left) || SmallLiteral(right));
                        var subtrahend = step.Operator == '-' ? right : finalOffset ? $"-({right})" : scope.Bind("negative", $"-({right})");
                        arithmetic = finalOffset ? $"STANDARDIZE({left},{subtrahend},1)"
                            : BindCalcApproximateDifference(scope, left, subtrahend, null);
                    }
                    expression = PreserveScalarArithmeticErrors(arithmetic, left, right, skipLiteralErrors: true);
                }
                results[slot] = scope.Bind("arithmetic", expression);
                operations.Add(results[slot]);
            }
            if (operations.Count == 1) { return results[^1]; }
            // A failed subexpression precedes a later operation's operand coercion.
            var fault = scope.Bind("arithmeticError", FirstExpressionError(operations));
            return scope.Bind("computed", $"IF(ISERROR({fault}),{fault},{results[^1]})");
        }

        static bool SmallLiteral(string value) => TryFiniteNumber(value, out var number) && Math.Abs(number) <= int.MaxValue;
    }

    private static bool IsIndexArithmeticData(Token token) => token.ScalarCell || token.Area is not null || token.Text.StartsWith('"');

    private static string BindFinanceOrdinals(LetScope scope, string operands, string limits, bool precise)
    {
        var numbers = BindIndexNumbers(scope, operands, IndexNumberUse.Ordinal, precise);
        var positions = precise ? BindPreciseOrdinal(scope, numbers) : numbers;
        return BindSignedIndexOrdinal(scope, positions, limits);
    }

    // Signed-width overflow occurs during coercion. In-width negative ordinals fail after both coercions.
    private static string BindSignedIndexOrdinal(LetScope scope, string positions, string limits)
        => scope.Bind("valid", $"IF(ABS({positions}+0.5)>{limits},#VALUE!,{positions})");

    private static string BindPreciseOrdinal(LetScope scope, string number)
    {
        // Above the signed row width, only the sign and overflow are relevant.
        var magnitude = scope.Bind("ordinalMagnitude", $"IF(ABS({number})>2147483649,2147483649,ABS({number}))");
        var floor = BindNonnegativeFloor(scope, "ordinal", magnitude, pointwise: true);
        var scale = BindIntegerScale(scope, "ordinal", floor, pointwise: true);
        return scope.Bind("positions", $"SIGN({number})*({floor}+{RoundAcrossInteger(magnitude, floor, scale)})");
    }

    private static string BindIndexNumbers(LetScope scope, string operands, IndexNumberUse use, bool precise)
    {
        var trimmed = scope.Bind("trimmed", $"IF(ISTEXT({operands}),TRIM({operands}),{operands})");
        var text = scope.Bind("text", $"""IF(MID({trimmed},11,1)="T",REPLACE({trimmed},11,1," "),{trimmed})""");
        var clock = scope.Bind("clock", $"""ISNUMBER(IFERROR(LEFT({text},FIND(":",{text})-1)*1,""))""");
        var number = scope.Bind("number", $"IFERROR({Numeric(text)},"
            + $"""IF({clock}*(LEFT({text},1)="-"),-{Numeric($"MID({text},2,32767)")},IF({text}="TRUE",1,IF({text}="FALSE",0,#VALUE!))))""");
        if (precise) { number = BindIndexDecimalText(scope, text, number); }
        var date = scope.Bind("date", $"IF(ISTEXT({text})*(1-{clock}),IFERROR(DATEVALUE({text}),-1),-1)");
        if (use == IndexNumberUse.Arithmetic)
        {
            var iso = scope.Bind("iso", $"""ISTEXT({text})*(MID({text},5,1)="-")*(MID({text},8,1)="-")""");
            var digits = scope.Bind("digits", $"LEFT({text},4)&MID({text},6,2)&MID({text},9,2)");
            var dateKey = scope.Bind("dateKey", $"IFERROR({digits}*1,0)");
            var year = scope.Bind("year", $"INT({dateKey}/10000)");
            var monthDay = scope.Bind("monthDay", $"MOD({dateKey},10000)");
            // Calc date text uses Julian dates before the Gregorian cutover. Move
            // a Julian-only leap day to March 1 in the proleptic Gregorian cycle.
            var julian = scope.Bind("julian", $"{dateKey}<=15821004");
            var valid = $"""({year}>0)*(TEXT({dateKey},"00000000")={digits})*((({julian})+({dateKey}>=15821015))>0)""";
            var leap = $"{julian}*({monthDay}=229)*(MOD({year},100)=0)*(MOD({year},400)<>0)";
            var safeDate = $"""DATEVALUE((2000+MOD({year},400))&IF({leap},"-03-01",MID({text},5,6)))""";
            var adjusted = scope.Bind("adjustedYear", $"{year}-({monthDay}<300)");
            var correction = $"IF({julian},INT({adjusted}/100)-INT({adjusted}/400)-2,0)";
            var serial = $"{safeDate}+{GregorianCycleDays}*INT(({year}-2000)/400)+{correction}";
            var time = $"""IF(LEN({text})=10,0,IF(MID({text},11,1)=" ",MID({text},12,32767)*1,#VALUE!))""";
            var offset = "(2-DATE(1900,1,1))";
            var native = $"IF(({date}>0)*({date}<60),{number}+{offset},IF(({date}=60)*{offset},#VALUE!,{number}))";
            return scope.Bind("decoded", $"IF(ISERROR({operands}),{operands},IF({iso},IF({valid},{serial}+{time},#VALUE!),{native}))");
        }
        // Shift the dates around the ODF epoch into a Gregorian cycle supported by both readers.
        var shifted = scope.Bind("shifted", $"""SUBSTITUTE({text},"1899","2299")""");
        var shiftedDate = scope.Bind("shiftedDate", $"IF(({date}<0)*ISTEXT({text}),IFERROR(DATEVALUE({shifted}),0),0)");
        var shift = scope.Bind("shift", "2-DATE(1900,1,1)");
        var shiftedNumber = $"{shifted}*1-146097";
        if (!precise) { shiftedNumber = $"TRUNC({shiftedNumber})"; }
        var nearEpoch = $"IF(ABS({shiftedDate}-146097)<2,{shiftedNumber},{number})";
        return scope.Bind("positions", $"IF(({date}>0)*({date}<60),{number}+{shift},IF(({date}=60)*{shift},#VALUE!,{nearEpoch}))");

        string Numeric(string value) => use == IndexNumberUse.Ordinal && !precise ? $"TRUNC({value})" : $"{value}*1";
    }

    private static string BindIndexDecimalText(LetScope scope, string text, string numeric)
    {
        // Excel reads only 15 digits from decimal text. Read the fractional
        // digits independently before applying Calc's integer approximation.
        var signed = scope.Bind("signedText", $"""(LEFT({text},1)="+")+(LEFT({text},1)="-")""");
        var unsigned = scope.Bind("unsignedText", $"MID({text},1+{signed},32767)");
        var dot = scope.Bind("decimalPoint", $"""IFERROR(FIND(".",{unsigned}),0)""");
        var fractional = scope.Bind("fractionalText", $"IF({dot},MID({unsigned},{dot}+1,32767),\"\")");
        var head = scope.Bind("decimalHead", $"LEFT({fractional},15)");
        var tail = scope.Bind("decimalTail", $"MID({fractional},16,15)");
        var integral = $"""("0"&LEFT({unsigned},{dot}-1))*1""";
        var fraction = $"{head}*1/POWER(10,LEN({head}))+IFERROR({tail}*1/POWER(10,15+LEN({tail})),0)";
        var signedNumber = $"""IF(LEFT({text},1)="-",-1,1)*({integral}+{fraction})""";
        var plainDecimal = $"""(LEN({head})>=5)*(LEN({fractional})<=30)*(TEXT({head}*1,REPT("0",LEN({head})))={head})"""
            + $"""*IF(LEN({tail}),TEXT({tail}*1,REPT("0",LEN({tail})))={tail},1)*ISNUMBER({numeric})""";
        return scope.Bind("extendedNumber", $"IFERROR(IF(ISTEXT({text})*{plainDecimal},{signedNumber},{numeric}),{numeric})");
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
        var valid = BindFinanceOrdinals(scope, packed, $"{{{limits}}}", precise: false);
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
