namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string HStack = "COM.MICROSOFT.HSTACK";
    private const string VStack = "COM.MICROSOFT.VSTACK";

    private string? CompileStack(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count == 0 || arguments.Count == 1 && arguments[0].Start == arguments[0].End) { Invalid(); }
        var name = call.Name == HStack ? "HSTACK" : "VSTACK";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires rectangular worksheet operands outside defined expressions and validation rules."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.stack.", nested: true), nested: true);
        var eager = new List<string>();
        var inputs = new List<string>(arguments.Count);
        var missing = arguments.Exists(static argument => argument.Start == argument.End);
        var possibleBlanks = false;
        for (var index = 0; index < arguments.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = arguments[index];
            if (argument.Start == argument.End) { continue; }
            var (start, end) = Unwrap(argument);
            if (NumericLogicalLiteral(start, end) is { } logical)
            {
                inputs.Add(logical);
                continue;
            }
            if (TrySignedNumericLiteral(argument, out _) || end == start + 1
                && (tokens[start].Text.StartsWith('"') || tokens[start].ConstantArray && !ContainsLogicalConstant(tokens[start].Text)))
            {
                inputs.Add(Argument(argument));
                continue;
            }

            var stem = "a" + Dimension(index) + ".";
            var raw = BindArrayOperand(scope, stem + "raw", argument);
            // Error-inspecting functions can keep a scalar error as an array
            // entry. An unhandled scalar expression stops Calc before stacking.
            if (call.StackEagerFrom is { } first && index >= first
                && !(end == start + 1 && IsError(tokens[start].Text)))
            { BindArrayOperandScalarState(scope, stem, argument, raw, eager); }
            if (missing) { continue; }

            // Read the value before stacking. Calc's direct single-reference
            // path can replace a referenced error with zero or lose the rest.
            var values = NumericLogicals(raw);
            if (!StackOperandProducesValues(argument))
            {
                possibleBlanks = true;
                values = $"IF(ISBLANK({raw}),\"\",{values})";
            }
            var materialized = scope.Bind(stem + "values", values);
            inputs.Add(scope.Bind(stem + "input", PreserveSingletonMatrix(materialized)));
        }
        if (possibleBlanks)
        { context.Unsupported(name + " can copy physical blanks from its operands. The live target returns empty text for those positions."); }

        var fault = eager.Count == 0 ? null : scope.Bind("fault", FirstExpressionError(eager));
        string result;
        if (missing) { result = InvalidSort; }
        else
        {
            var stack = NativeCall("_xlfn." + name, inputs);
            var selected = scope.Bind("result", fault is null ? stack : $"IF(ISERROR({fault}),0,{stack})");
            result = PreserveSingletonMatrix(selected);
        }
        var guarded = fault is null ? result : $"IF(ISERROR({fault}),{fault},{result})";
        var formula = scope.Count == 0 ? guarded : scope.Finish(call, guarded);
        CheckNesting(formula, name);
        return formula;
    }

    private bool StackOperandProducesValues((int Start, int End) argument)
    {
        if (ProducesValues(argument)) { return true; }
        var (start, end) = Unwrap(argument);
        if (start == end) { return false; }
        if (end == start + 1) { return tokens[start].MaterializedValues; }

        // A predicate can read a range and still produce only logical values.
        if (tokens[start].Text is not ("ISBLANK(" or "ISERROR(" or "ISERR(" or "ISNA(" or "ISNUMBER("
            or "ISTEXT(" or "ISNONTEXT(" or "ISLOGICAL(")) { return false; }
        var depth = 1;
        for (var index = start + 1; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index].Text;
            if (token.EndsWith('(')) { depth++; }
            else if (token == ")" && --depth == 0) { return index == end - 1; }
        }
        return false;
    }

    private static bool ContainsLogicalConstant(string array)
    {
        // Only unquoted logical entries need conversion. A number or string
        // constant can go directly to the native stack.
        for (var index = 0; index < array.Length;)
        {
            if (array[index] == '"') { SkipQuoted(array, ref index); }
            else if (array[index++] is 'T' or 'F') { return true; }
        }
        return false;
    }

    private int LastStackErrorInspector(string source, int start)
    {
        if (!source.Contains(HStack, StringComparison.OrdinalIgnoreCase) && !source.Contains(VStack, StringComparison.OrdinalIgnoreCase))
        { return -1; }

        // Calc can continue after a scalar error while an error-reading
        // operation remains in its postfix code. IFERROR and IFNA inspect
        // the first argument before evaluating the fallback branch.
        var last = -1;
        var groups = new List<StackErrorInspector>();
        for (var index = start; index < source.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var character = source[index];
            if (character is '"' or '\'') { SkipQuoted(source, ref index); continue; }
            if (character == '(')
            {
                var end = index;
                while (end > start && char.IsWhiteSpace(source[end - 1])) { end--; }
                var begin = end;
                while (begin > start && IdentifierCharacter(source[begin - 1])) { begin--; }
                groups.Add(source[begin..end].ToUpperInvariant() switch
                {
                    "IFERROR" or "IFNA" or "COM.MICROSOFT.IFNA" => StackErrorInspector.FirstArgument,
                    "COUNT" or "COUNTA" or "ERROR.TYPE" or "ERRORTYPE" or "ISBLANK" or "ISERR" or "ISERROR" or "ISFORMULA"
                        or "ISLOGICAL" or "ISNA" or "ISNONTEXT" or "ISREF" or "ISTEXT" or "ISNUMBER" or "N" or "TYPE"
                        or "AGGREGATE" or "COM.MICROSOFT.AGGREGATE" or Ifs or Switch or XLookup => StackErrorInspector.Closing,
                    _ => StackErrorInspector.None
                });
            }
            else if (groups.Count != 0 && character == ';' && groups[^1] == StackErrorInspector.FirstArgument)
            {
                last = index;
                groups[^1] = StackErrorInspector.None;
            }
            else if (groups.Count != 0 && character == ')')
            {
                if (groups[^1] != StackErrorInspector.None) { last = index; }
                groups.RemoveAt(groups.Count - 1);
            }
            index++;
        }
        return last;
    }

    private enum StackErrorInspector { None, FirstArgument, Closing }
}
