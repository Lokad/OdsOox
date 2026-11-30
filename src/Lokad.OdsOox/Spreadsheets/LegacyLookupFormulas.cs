namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool NeedsRegularExpressionLookup(string pattern)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (pattern[i] == '\\')
            {
                if (++i == pattern.Length || !RegexLiteralOperators.Contains(pattern[i])) { return true; }
            }
            else if (RegexLiteralOperators.Contains(pattern[i])) { return true; }
        }
        return false;
    }

    private string? CompileVectorLookup(MappedCall call)
    {
        if (call.Arguments.Count is not (2 or 3) || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
        if (namedDefinition || authoredArray)
        { return UnsupportedReference("LOOKUP requires an ordinary worksheet formula."); }
        var keyArgument = call.Arguments[0];
        var key = Argument(keyArgument);
        if ((!IsNumericOperand(keyArgument) && key is not ("TRUE()" or "FALSE()")) || HasCalcArrayArgument(keyArgument)
            || HasThreeDimensionalMatrixOperand(keyArgument))
        { return UnsupportedReference("LOOKUP requires a numeric or logical scalar key."); }

        var source = ReadLegacyLookupRange(call.Arguments[1], call.Name, "LOOKUP requires a bounded search range.");
        if (source is null) { return null; }
        var (table, search, area) = source.Value;
        var horizontal = search.Columns > search.Rows;
        var resultHorizontal = horizontal;
        var result = area is { } direct && search.Rows > 1 && search.Columns > 1
            ? LegacyLookupEdge(direct, horizontal, lastEdge: true) : table;
        var emptyResult = call.Arguments.Count == 3 && call.Arguments[2].Start == call.Arguments[2].End;
        var explicitResult = call.Arguments.Count == 3 && !emptyResult;
        var native = emptyResult ? $"LOOKUP({key},{table},0)" : $"LOOKUP({key},{table})";
        FormulaArea? resultArea = null;
        var extendResult = false;
        if (explicitResult)
        {
            var destination = ReadLegacyLookupRange(call.Arguments[2], call.Name, "LOOKUP requires a bounded result vector.");
            if (destination is null) { return null; }
            var (resultText, bounds, directResult) = destination.Value;
            if (bounds.Rows != 1 && bounds.Columns != 1)
            { return UnsupportedReference("LOOKUP requires a bounded result vector."); }
            resultHorizontal = bounds.Columns > bounds.Rows;
            var searchLength = Math.Max(search.Rows, search.Columns);
            extendResult = Math.Max(bounds.Rows, bounds.Columns) < searchLength;
            if (extendResult)
            {
                if (bounds.Rows == 1 && bounds.Columns == 1)
                { return UnsupportedReference("Calc and OpenFormula extend a single-cell LOOKUP result along different axes."); }
                var start = resultHorizontal ? bounds.Left : bounds.Top;
                var bound = resultHorizontal ? SheetGeometry.MaxColumns : SheetGeometry.MaxRows;
                if (searchLength > bound - start + 1)
                { return UnsupportedReference("Calc and OpenFormula return different values when a LOOKUP result extends past the sheet edge."); }
            }
            result = resultText;
            resultArea = directResult;
            native = $"LOOKUP({key},{table},{result})";
        }

        var scope = new LetScope(CalendarPrefix(call, "_xlpm.lkp.", true), false);
        var operand = scope.Bind("key", key, GeneratedLetOperand(keyArgument) ?? GeneratedLetArithmetic(keyArgument));
        var across = area is null ? scope.Bind("across", $"COLUMNS({table})>ROWS({table})") : null;
        var vector = area is { } reference
            ? search.Rows == 1 || search.Columns == 1 ? table : LegacyLookupEdge(reference, horizontal, lastEdge: false)
            : $"INDEX({table},--{across},--NOT({across}))";
        var inspected = frames.Exists(static frame => frame.Mapped is { Name: "IFNA" or "N", Arguments.Count: 0 });
        if (!inspected && !TrySignedNumericLiteral(keyArgument, out _) && key is not ("TRUE()" or "FALSE()"))
        { native = $"IF(ISERROR({key}),{key},{native})"; }
        var position = BindLegacyNumericPosition(scope, operand, vector, descending: false, choice: null, inspected);
        var selected = SelectResult();
        var numeric = NumericLogicals(selected);
        var value = $"IF(ISERROR({position}),{position},{numeric})";
        call.LegacyLookupDisplay = Finish($"IF(ISERROR({position}),{position},IF(ISBLANK({selected}),\"\",{numeric}))", native);
        call.LookupQuery = InnermostMappedCall()?.Name switch
        {
            "TYPE" => Finish($"IF(ISERROR({value}),16,IF(ISTEXT({value}),2,1))", $"TYPE({native})"),
            "ISBLANK" => Finish($"IF(ISERROR({position}),FALSE(),ISBLANK({selected}))", $"ISBLANK({native})"),
            "ISNUMBER" => Finish($"ISNUMBER({value})", $"ISNUMBER({native})"),
            "SUM" => Finish($"IF(ISTEXT({value}),#VALUE!,{value})", native),
            "ISREF" or "ISFORMULA" => "FALSE()",
            _ => null
        };
        return Finish(value, native);

        string SelectResult()
        {
            if (emptyResult) { return $"IF({position}=1,0,NA())"; }
            if (explicitResult && resultArea is null) { return SelectNamedResult(); }
            if (extendResult) { return SelectExtendedResult(resultArea?.First.Sheet); }
            if (!explicitResult && across is not null)
            { return $"INDEX({table},IF({across},ROWS({table}),{position}),IF({across},{position},COLUMNS({table})))"; }
            return resultHorizontal ? $"INDEX({result},1,{position})" : $"INDEX({result},{position},1)";
        }

        string SelectNamedResult()
        {
            var rows = scope.Bind("resultrows", $"ROWS({result})");
            var columns = scope.Bind("resultcols", $"COLUMNS({result})");
            var alongRow = scope.Bind("resultacross", $"{columns}>1");
            // OFFSET follows a result name when an edit moves or shortens the range.
            var origin = $"INDEX({result},1,1)";
            var coordinate = $"IF({alongRow},COLUMN({origin}),ROW({origin}))+{position}-1";
            var bound = $"IF({alongRow},{Dimension(SheetGeometry.MaxColumns)},{Dimension(SheetGeometry.MaxRows)})";
            var valid = $"AND(OR({rows}>1,{columns}>1,{position}=1),{coordinate}<={bound})";
            var offset = scope.Bind("offset", $"IF(AND({rows}>1,{columns}>1),#VALUE!,IF({valid},{position}-1,NA()))");
            return $"OFFSET({origin},IF({alongRow},0,{offset}),IF({alongRow},{offset},0))";
        }

        string SelectExtendedResult(string? sheet)
        {
            var origin = $"INDEX({result},1,1)";
            var row = $"ROW({origin})";
            var column = $"COLUMN({origin})";
            var bound = resultHorizontal ? SheetGeometry.MaxColumns : SheetGeometry.MaxRows;
            var begin = resultHorizontal ? column : row;
            var coordinate = scope.Bind("address", $"{begin}+{position}-1");
            var offset = $"IF({coordinate}<={Dimension(bound)},{coordinate},NA())";
            var prefix = sheet is null ? "" : QuoteSheet(sheet) + "!";
            return $"INDEX({prefix}$A$1:$XFD$1048576,{(resultHorizontal ? row : offset)},{(resultHorizontal ? offset : column)})";
        }

        string Finish(string excel, string calc)
        {
            var formula = $"IF({CalcRegexAvailable},{calc},{scope.Finish(excel, logical: false, out _)})";
            CheckNesting(formula, call.Name);
            return formula;
        }
    }

    private (string Text, LookupRangeBounds Bounds, FormulaArea? Direct)? ReadLegacyLookupRange(
        (int Start, int End) argument, string function, string unbounded)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1 && tokens[start] is { DefinedName: true } name)
        {
            if (lookupNames.ResolveBounds(name.Text, context.Sheet) is { } bounds) { return (name.Text, bounds, null); }
            UnsupportedReference($"A {function} name requires a fixed cell range in its visible scope.");
            return null;
        }
        var range = StaticArea(argument);
        if (range is not { } source) { return null; }
        var (text, reference) = source;
        if (reference.First.Shape != 0) { UnsupportedReference(unbounded); return null; }
        return (text, new(Math.Abs(reference.First.Row - reference.Last.Row) + 1,
            Math.Abs(reference.First.Column - reference.Last.Column) + 1,
            Math.Min(reference.First.Row, reference.Last.Row), Math.Min(reference.First.Column, reference.Last.Column)), reference);
    }

    private string CompileLookupSum(MappedCall call)
    {
        return "SUM(" + string.Join(',', call.Arguments.Select(Operand)) + ")";

        string Operand((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            return end == start + 1 && tokens[start].LookupQuery is { } projection ? projection : TokenText(argument);
        }
    }

    private string? CompileLiveLegacyLookup(MappedCall call, string table, string vector, bool horizontal, int extent, int? direction, bool namedTable)
    {
        if (!ScalarOperand(call.Arguments[0]))
        { return UnsupportedReference("A live lookup key requires a scalar value or a fixed single cell."); }
        var match = call.Name == "MATCH";
        if (!match && !ScalarOperand(call.Arguments[2]))
        { return UnsupportedReference("A live lookup result index requires a scalar value or a fixed single cell."); }

        var key = Argument(call.Arguments[0]);
        var index = match ? "" : Argument(call.Arguments[2]);
        var consumer = InnermostMappedCall()?.Name;
        var dimension = namedTable ? (horizontal ? $"ROWS({table})" : $"COLUMNS({table})") : Dimension(extent);
        if (direction != 0) { return CompileNumericModes(); }
        var knownIndex = !match && TryNumericLiteral(call.Arguments[2], out var number) ? number : (double?)null;
        if (knownIndex is { } literal && (literal < 1 || Math.Floor(literal) > extent))
        { return UnsupportedReference("A literal lookup result index is outside the table."); }

        var (start, end) = Unwrap(call.Arguments[0]);
        var reduction = IsLookupReduction(start, end);
        var numericLiteral = namedTable && (TrySignedNumericLiteral(call.Arguments[0], out _) || key is "TRUE()" or "FALSE()");
        LookupRegex? regex = null;
        if (MatchingSyntax == FormulaMatchSyntax.RegularExpression && !reduction && !numericLiteral)
        {
            regex = ReadLookupRegex(call.Arguments[0]);
            if (regex is null) { return null; }
        }
        var keyValue = end == start + 1 && tokens[start] is { ScalarCell: true } or { DefinedName: true }
            ? $"IF(ISBLANK({key}),\"\",{key})" : key;
        var prefix = CalendarPrefix(call, "_xlpm.lookup.", true);
        var wildcard = MatchingSyntax == FormulaMatchSyntax.Wildcard;
        if (regex is not null) { return CompileRegularExpression(regex); }
        var calc = Native(key);
        if ((!wildcard || reduction) && !numericLiteral)
        {
            var calcScope = new LetScope(prefix, false);
            var operand = calcScope.Bind("key", keyValue);
            var lookup = Native(wildcard ? operand : LiteralKey(operand));
            calc = calcScope.Finish($"IF(ISERROR({operand}),{operand},{lookup})", logical: false, out _);
        }

        var scope = new LetScope(prefix, false);
        var value = scope.Bind("key", ExcelOperand(call.Arguments[0], keyValue));
        var sequence = $"_xlfn.SEQUENCE(ROWS({vector}),COLUMNS({vector}),1,1)";
        var candidate = NumericLookupPosition(null, value + "*1", vector, sequence, 0, 1, lookup: false);
        if (!numericLiteral)
        {
            var text = PatternLookupPosition(value, vector, sequence, wildcard ? 2 : 0, 1, lookup: false, null, "1", excelOnly: true);
            candidate = $"IF(ISERROR({value}),{value},IF(OR(ISNUMBER({value}),ISLOGICAL({value})),{candidate},{text}))";
        }
        var position = GuardMatch(candidate);
        if (match)
        {
            if (namedTable && consumer == "TYPE") { call.LookupQuery = Render($"IF(ISERROR({position}),16,1)", $"TYPE({calc})"); }
            return Render(position, calc);
        }

        var resultIndex = knownIndex is { } fixedIndex ? Dimension((int)Math.Floor(fixedIndex))
            : scope.Bind("index", $"INT({ExcelOperand(call.Arguments[2], index)})");
        var ordinal = scope.Bind("position", position);
        var selected = SelectCell(resultIndex, ordinal);
        // The selected blank cell acts as a reference during composition.
        var result = NumericLogicals(selected);
        var display = Bounds(resultIndex, $"IF(ISBLANK({selected}),\"\",{result})");
        result = Bounds(resultIndex, result);
        call.LegacyLookupDisplay = Render(display, calc);
        if (consumer == "TYPE")
        { call.LookupQuery = Render($"TYPE({result})", $"TYPE({calc})"); }
        else if (consumer is "ISREF" or "ISFORMULA")
        { call.LookupQuery = "FALSE()"; }
        return Render(result, calc);

        string Native(string operand) => match ? $"MATCH({operand},{table},0)" : $"{call.Name}({operand},{table},{index},0)";

        string? CompileNumericModes()
        {
            var keyArgument = call.Arguments[0];
            var (first, last) = Unwrap(keyArgument);
            var sum = tokens[first].Text == "SUM(" && IsCompleteNativeCall(first, last);
            if (!sum && !IsNumericOperand(keyArgument) && key is not ("TRUE()" or "FALSE()"))
            { return UnsupportedReference("Sorted legacy lookups require a numeric or logical scalar key."); }
            var editable = direction is null;
            if (editable && (!ScalarOperand(call.Arguments[^1]) || ExplicitModeReferenceOperator()))
            { return UnsupportedReference("An editable lookup mode requires a scalar value or a fixed single cell."); }
            var keyFirst = namedTable && !editable;
            var bindings = new LetScope(CalendarPrefix(call, "_xlpm.lkp.", true), false);
            var excelKey = ExcelOperand(keyArgument, key);
            var number = bindings.Bind("key", excelKey, excelKey == key ? GeneratedLetOperand(keyArgument) ?? GeneratedLetArithmetic(keyArgument) : null);
            var mode = editable ? Argument(call.Arguments[^1]) : direction > 0 ? "1" : "-1";
            var choice = editable ? BindMode() : null;
            var calc = match ? $"MATCH({key},{table},{mode})" : $"{call.Name}({key},{table},{index},{mode})";
            var inspected = frames.Exists(static frame => frame.Mapped is { Name: "IFNA", Arguments.Count: 0 })
                || editable && call.LookupKeyErrorInspected;
            var guardKey = !inspected && !TrySignedNumericLiteral(keyArgument, out _) && key is not ("TRUE()" or "FALSE()");
            var position = GuardMatch(BindLegacyNumericPosition(bindings, number, vector, direction < 0, choice, inspected));
            if (match)
            {
                if (guardKey) { calc = $"IF({CalcKeyFailed()},{key},{calc})"; }
                if (consumer == "TYPE") { call.LookupQuery = Finish($"IF(ISERROR({position}),16,1)", $"TYPE({calc})"); }
                return Finish(position, calc);
            }

            var indexArgument = call.Arguments[2];
            var fixedIndex = TrySignedNumericLiteral(indexArgument, out var value) && value == Math.Truncate(value);
            if (fixedIndex && (value < 1 || value > extent))
            { return UnsupportedReference("A literal lookup result index is outside the table."); }
            var rawIndex = "";
            var selectedIndex = fixedIndex ? Dimension((int)value) : BindIndex(out rawIndex);
            var selected = SelectCell(selectedIndex, position);
            var result = NumericLogicals(selected);
            if (guardKey) { calc = $"IF({CalcKeyFailed()},{(fixedIndex || keyFirst ? key : CalcIndexFailure(calc))},{calc})"; }
            call.LegacyLookupDisplay = Finish(WithinIndex($"IF(ISBLANK({selected}),\"\",{result})", "#VALUE!", propagate: true), calc);
            call.LookupQuery = consumer switch
            {
                "TYPE" => Finish(WithinIndex($"IF(ISERROR({result}),16,IF(ISTEXT({result}),2,1))", "16", propagate: false), $"TYPE({calc})"),
                "ISBLANK" => Finish(WithinIndex($"ISBLANK({selected})", "FALSE()", propagate: false), $"ISBLANK({calc})"),
                "ISNUMBER" => Finish(WithinIndex($"ISNUMBER({result})", "FALSE()", propagate: false), $"ISNUMBER({calc})"),
                "ISREF" or "ISFORMULA" => "FALSE()",
                _ => null
            };
            return Finish(WithinIndex(result, "#VALUE!", propagate: true), calc);

            bool ExplicitModeReferenceOperator()
            {
                var (start, end) = call.Arguments[^1];
                return tokens.FindIndex(start, end - start, static token => token.UnionOperator || token.Text is ":" or " ") >= 0;
            }

            string CalcKeyFailed()
            {
                if (!editable) { return $"ISERROR({key})"; }
                var valid = match ? $"IFERROR(SIGN(STANDARDIZE(ABS(({mode})*1),2,1))<0,FALSE())" : $"NOT(ISERROR(({mode})*1))";
                return $"AND(ISERROR({key}),{valid})";
            }

            string BindMode()
            {
                var argument = call.Arguments[^1];
                var expression = ExcelOperand(argument, mode);
                var raw = bindings.Bind("mode", expression, expression == mode ? GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument) : null);
                var logical = $"UPPER(TRIM({raw}))";
                var normalized = bindings.Bind("modeval", $"IF(ISTEXT({raw}),IF({logical}=\"TRUE\",1,IF({logical}=\"FALSE\",0,{raw}*1)),{raw}*1)");
                if (!match) { return bindings.Bind("choice", $"ABS(SIGN({normalized}))"); }
                // Calc truncates MATCH modes toward zero before checking their range.
                var magnitude = $"ABS({normalized})";
                return bindings.Bind("choice", $"IF(SIGN(STANDARDIZE({magnitude},2,1))>=0,#VALUE!,IF(SIGN(STANDARDIZE({magnitude},1,1))<0,0,SIGN({normalized})))");
            }

            string BindIndex(out string raw)
            {
                var expression = ExcelOperand(indexArgument, index);
                raw = bindings.Bind("idx", expression, expression == index ? GeneratedLetOperand(indexArgument) ?? GeneratedLetArithmetic(indexArgument) : null);
                var coerced = bindings.Bind("num", $"IFERROR({raw}*1,0)");
                var limit = namedTable ? $"({dimension}+1)" : Dimension(extent + 1);
                var bounded = bindings.Bind("bounded", $"IF(AND({coerced}>0,{coerced}<{limit}),{coerced},0)");
                return BindApproximateFloorOfBoundedMagnitude(bindings, "ix.", bounded);
            }

            string WithinIndex(string expression, string failed, bool propagate)
            {
                var bounded = expression;
                if (!fixedIndex || namedTable) { bounded = $"IF(AND({selectedIndex}>=1,{selectedIndex}<={dimension}),{expression},{failed})"; }
                if (choice is not null) { bounded = $"IF(ISERROR({choice}),{(propagate ? choice : failed)},{bounded})"; }
                if (!fixedIndex && propagate) { bounded = $"IF(ISERROR({rawIndex}),{rawIndex},{bounded})"; }
                if (!namedTable || !guardKey || !propagate || !fixedIndex && !keyFirst) { return bounded; }
                // With a valid lookup mode, a failed key can take precedence over the edited table's index.
                var keyError = $"ISERROR({number})";
                if (choice is not null) { keyError = $"AND(NOT(ISERROR({choice})),{keyError})"; }
                return $"IF({keyError},{number},{bounded})";
            }

            string CalcIndexFailure(string native)
            {
                var failure = new LetScope(bindings.Prefix, false);
                var raw = failure.Bind("idx", index, GeneratedLetOperand(indexArgument) ?? GeneratedLetArithmetic(indexArgument));
                var ordinal = failure.Bind("ord", $"INT({raw})");
                // Calc checks the result index before propagating a failed key.
                var valid = $"IFERROR(AND({ordinal}>=1,{ordinal}<={dimension}),FALSE())";
                return failure.Finish($"IF(ISERROR({raw}),{raw},IF({valid},{key},{native}))", logical: false, out _);
            }

            string Finish(string expression, string calcExpression)
            {
                var formula = $"IF({CalcRegexAvailable},{calcExpression},{bindings.Finish(expression, logical: false, out _)})";
                CheckNesting(formula, call.Name);
                return formula;
            }
        }

        string CompileRegularExpression(LookupRegex pattern)
        {
            var bindings = new LetScope(prefix, false);
            var operand = BindRegularKey(bindings, pattern);
            var calcMode = bindings.Bind("calc", CalcRegexAvailable);
            var choice = BindLookupRegexChoice(bindings, pattern, operand);
            var sequence = $"_xlfn.SEQUENCE(ROWS({vector}),COLUMNS({vector}),1,1)";
            var excel = PatternLookupPosition(operand, vector, sequence, 3, 1, lookup: false, pattern, choice, excelOnly: true);
            var native = $"_xlfn.XMATCH({operand},{vector},3,1)";
            // Calc can propagate a failed criterion as an invalid parameter
            // when the source expression evaluates an error handler.
            var parameterError = !pattern.Source.Literal && (pattern.Source.UsesErrorHandler
                || frames.Exists(static frame => frame.Mapped is { Name: "IFNA", Arguments.Count: 0 }));
            var error = parameterError ? $"IF({calcMode},MATCH(0,{{1,2;3,4}},0),#VALUE!)" : operand;
            var position = $"IF(ISERROR({operand}),{error},IF({calcMode},{native},{GuardMatch(excel)}))";
            if (match)
            {
                if (consumer == "TYPE") { call.LookupQuery = Finish($"TYPE({position})"); }
                return Finish(position);
            }
            var resultIndex = knownIndex is { } constant ? Dimension((int)Math.Floor(constant))
                : bindings.Bind("index", $"INT({ExcelOperand(call.Arguments[2], index)})");
            var ordinal = bindings.Bind("position", position);
            var selected = SelectCell(resultIndex, ordinal);
            var calcSelection = $"IF(ISERROR({ordinal}),{ordinal},LOOKUP(1,1,{selected}))";
            var excelSelection = NumericLogicals(selected);
            var result = Bounds(resultIndex, $"IF({calcMode},{calcSelection},{excelSelection})");
            var display = Bounds(resultIndex, $"IF({calcMode},{calcSelection},IF(ISBLANK({selected}),\"\",{excelSelection}))");
            call.LegacyLookupDisplay = Finish(display);
            if (consumer == "TYPE") { call.LookupQuery = Finish($"TYPE({result})"); }
            else if (consumer is "ISREF" or "ISFORMULA") { call.LookupQuery = "FALSE()"; }
            return Finish(result);

            string Finish(string expression)
            {
                var formula = bindings.Finish(expression, logical: false, out _);
                CheckNesting(formula, call.Name);
                return formula;
            }
        }

        // Calc imports XLSX legacy lookups with wildcard matching enabled.
        static string LiteralKey(string operand)
            => $"IF(ISTEXT({operand}),SUBSTITUTE(SUBSTITUTE(SUBSTITUTE({operand},\"~\",\"~~\"),\"*\",\"~*\"),\"?\",\"~?\"),{operand})";

        string SelectCell(string resultIndex, string ordinal)
            => horizontal ? $"INDEX({table},{resultIndex},{ordinal})" : $"INDEX({table},{ordinal},{resultIndex})";

        string Bounds(string resultIndex, string expression) => knownIndex is not null && !namedTable ? expression
            : $"IF(AND({resultIndex}>=1,{resultIndex}<={dimension}),{expression},CHOOSE(0,1))";

        string GuardMatch(string expression) => match && namedTable ? $"IF(AND(ROWS({table})>1,COLUMNS({table})>1),#VALUE!,{expression})" : expression;

        string Render(string expression, string calcExpression)
        {
            var formula = $"IF({CalcRegexAvailable},{calcExpression},{scope.Finish(expression, logical: false, out _)})";
            CheckNesting(formula, call.Name);
            return formula;
        }

        string BindRegularKey(LetScope target, LookupRegex pattern)
        {
            if (pattern.Source.Program is not { } program) { return target.Bind("key", keyValue); }
            foreach (var declaration in program.Declarations) { target.BindName(declaration.Name, declaration.Value); }
            if (!pattern.Source.EncodesLiteralError) { return target.Bind("key", program.Result); }
            var encoded = target.Bind("encoded", program.Result);
            return target.Bind("key", $"IF(ISNUMBER({encoded}),CHOOSE({encoded},{string.Join(',', Errors)}),{encoded})");
        }

        string ExcelOperand((int Start, int End) argument, string expression)
        {
            var (first, last) = Unwrap(argument);
            if (last != first + 3 || tokens[first].Text != "SUM(" || tokens[first + 2].Text != ")"
                || tokens[first + 1] is not ({ Area: not null } or { DefinedName: true }))
            { return expression; }
            // Calc counts logical cells in a summed range as numbers.
            var source = tokens[first + 1].Text;
            return $"SUMPRODUCT(_xlfn._xlws.FILTER({source},NOT(ISTEXT({source})),0)*1)";
        }

        bool ScalarOperand((int Start, int End) argument)
        {
            var (first, last) = Unwrap(argument);
            var reduction = IsLookupReduction(first, last);
            if (HasThreeDimensionalMatrixOperand(argument) || !reduction && HasCalcArrayArgument(argument)) { return false; }
            for (var i = argument.Start; i < argument.End; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (tokens[i] is not { DefinedName: true } token) { continue; }
                var bounds = lookupNames.Resolve(token.Text, context.Sheet);
                if (bounds is null || !reduction && bounds is not (1, 1)) { return false; }
            }
            return true;
        }
    }

    private static string BindLegacyNumericPosition(LetScope scope, string value, string vector, bool descending, string? choice, bool inspected)
    {
        var number = scope.Bind("number", $"{value}*1");
        // Excel keeps the full mask inside FILTER in an ordinary scalar cell formula.
        var numeric = $"ISNUMBER({vector})+ISLOGICAL({vector})";
        var keys = scope.Bind("keys", $"_xlfn._xlws.FILTER({vector},{numeric},NA())*1");
        var sequence = $"_xlfn.SEQUENCE(ROWS({vector}),COLUMNS({vector}),1,1)";
        var positions = scope.Bind("slots", $"_xlfn._xlws.FILTER({sequence},{numeric},NA())");
        // In a scalar formula Excel can reduce IF over the search vector to one value.
        // Select the smaller magnitude elementwise before deriving its decimal threshold.
        var smaller = $"--(ABS({keys})<ABS({number}))";
        var magnitude = scope.Bind("magnitude", $"_xlfn._xlws.FILTER(ABS({keys})*{smaller}+ABS({number})*(1-{smaller}),{positions},NA())");
        var delta = scope.Bind("delta", $"_xlfn._xlws.FILTER(ABS(STANDARDIZE({keys},{number},1)),{positions},NA())");
        // Calc compares with either a relative binary or a significant decimal threshold.
        var decimalThreshold = $"10^INT(LOG10({magnitude}+({magnitude}=0)))*5E-15";
        var close = $"(({delta}<{magnitude}*3.552713678800501E-15)+({delta}<{decimalThreshold}))";
        const string exactIntegerLimit = "POWER(2,53)";
        var fractional = $"((SIGN(STANDARDIZE({keys},INT({keys}),1))<>0)+(SIGN(STANDARDIZE({number},INT({number}),1))<>0)"
            + $"+(ABS({keys})>={exactIntegerLimit})+(ABS({number})>={exactIntegerLimit}))";
        var equal = $"(({delta}=0)+(({magnitude}>0)*(SIGN({keys})=SIGN({number}))*{close}*{fractional}))";
        var tied = LookupExtreme(maximum: true, $"{positions}/({equal}>0)");
        var mode = choice is null ? descending ? "1" : "-1" : $"-{choice}";
        var nearest = $"INDEX({positions},_xlfn.XMATCH({number},{keys},{mode},-1))";
        var sorted = $"IFERROR({tied},{nearest})";
        var error = inspected ? "#VALUE!" : number;
        if (choice is null) { return scope.Bind("position", $"IF(ISERROR({number}),{error},{sorted})"); }
        var first = $"INDEX({keys},1)";
        var last = $"INDEX({keys},ROWS({keys})*COLUMNS({keys}))";
        var wrongDirection = $"IF({choice}=1,{first}>{last},{first}<{last})";
        var native = $"INDEX({positions},MATCH({number},{keys},{choice}))";
        var exact = $"IFERROR({LookupExtreme(maximum: false, $"{positions}/({equal}>0)")},NA())";
        return scope.Bind("position", $"IF(ISERROR({choice}),{choice},IF(ISERROR({number}),{error},IF({choice}=0,{exact},IF({wrongDirection},{native},{sorted}))))");
    }

    private string? LegacyLookupDisplay((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 ? tokens[start].LegacyLookupDisplay : null;
    }

    private string? LegacyLookupBranchDisplay(MappedCall call)
    {
        var first = call.Name switch
        {
            "IF" or "CHOOSE" => 1,
            "IFERROR" or "IFNA" => 0,
            _ => -1
        };
        if (first < 0) { return null; }
        string[]? operands = null;
        for (var i = first; i < call.Arguments.Count; i++)
        {
            if (LegacyLookupDisplay(call.Arguments[i]) is not { } display) { continue; }
            operands ??= call.Arguments.Select(Argument).ToArray();
            operands[i] = display;
        }
        return operands is not null ? NativeCall(call.Name == "IFNA" ? "_xlfn.IFNA" : call.Name, operands) : null;
    }
}
