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

    private string? CompileLiveLegacyLookup(MappedCall call, string table, string vector, bool horizontal, int extent)
    {
        if (!ScalarOperand(call.Arguments[0]))
        { return UnsupportedReference("A live lookup key requires a scalar value or a fixed single cell."); }
        var match = call.Name == "MATCH";
        if (!match && !ScalarOperand(call.Arguments[2]))
        { return UnsupportedReference("A live lookup result index requires a scalar value or a fixed single cell."); }

        var key = Argument(call.Arguments[0]);
        var index = match ? "" : Argument(call.Arguments[2]);
        var knownIndex = !match && TryNumericLiteral(call.Arguments[2], out var number) ? number : (double?)null;
        if (knownIndex is { } literal && (literal < 1 || Math.Floor(literal) > extent))
        { return UnsupportedReference("A literal lookup result index is outside the table."); }

        var (start, end) = Unwrap(call.Arguments[0]);
        var reduction = IsLookupReduction(start, end);
        LookupRegex? regex = null;
        if (MatchingSyntax == FormulaMatchSyntax.RegularExpression && !reduction)
        {
            regex = ReadLookupRegex(call.Arguments[0]);
            if (regex is null) { return null; }
        }
        var keyValue = end == start + 1 && tokens[start] is { ScalarCell: true } or { DefinedName: true }
            ? $"IF(ISBLANK({key}),\"\",{key})" : key;
        var prefix = CalendarPrefix(call, "_xlpm.lookup.", true);
        var wildcard = MatchingSyntax == FormulaMatchSyntax.Wildcard;
        var consumer = InnermostMappedCall()?.Name;
        if (regex is not null) { return CompileRegularExpression(regex); }
        var calc = Native(key);
        if (!wildcard || reduction)
        {
            var calcScope = new LetScope(prefix, false);
            var operand = calcScope.Bind("key", keyValue);
            var lookup = Native(wildcard ? operand : LiteralKey(operand));
            calc = calcScope.Finish($"IF(ISERROR({operand}),{operand},{lookup})", logical: false, out _);
        }

        var scope = new LetScope(prefix, false);
        var value = scope.Bind("key", ExcelOperand(call.Arguments[0], keyValue));
        var sequence = $"_xlfn.SEQUENCE(ROWS({vector}),COLUMNS({vector}),1,1)";
        var numeric = NumericLookupPosition(null, value + "*1", vector, sequence, 0, 1, lookup: false);
        var text = PatternLookupPosition(value, vector, sequence, wildcard ? 2 : 0, 1, lookup: false, null, "1", excelOnly: true);
        var position = $"IF(ISERROR({value}),{value},IF(OR(ISNUMBER({value}),ISLOGICAL({value})),{numeric},{text}))";
        if (match) { return Render(position, calc); }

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
            var position = $"IF(ISERROR({operand}),{error},IF({calcMode},{native},{excel}))";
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

        string Bounds(string resultIndex, string expression) => knownIndex is not null ? expression
            : $"IF(AND({resultIndex}>=1,{resultIndex}<={Dimension(extent)}),{expression},CHOOSE(0,1))";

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
