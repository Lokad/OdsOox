namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool transposesPossibleBlanks;

    private string? CompileTranspose(MappedCall call, ReadOnlySpan<char> following)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (HasThreeDimensionalMatrixOperand(argument))
        { return UnsupportedReference("TRANSPOSE has no qualified mapping for three-dimensional worksheet ranges."); }
        if (namedDefinition || validationRange)
        { return UnsupportedReference("TRANSPOSE has no qualified mapping in defined expressions or validation rules."); }

        var expression = Argument(argument);
        var dimensionCall = TransposeDimensionCall(call, following);
        var (start, end) = Unwrap(argument);
        if (dimensionCall >= 0 && end == start + 1 && tokens[start].Area is not null)
        {
            // A rectangular reference has dimensions independently of its
            // values. Leave the native query on that reference.
            var token = tokens[dimensionCall];
            var dimension = token.Text == "ROWS(" ? "COLUMNS(" : "ROWS(";
            characters += dimension.Length - token.Text.Length;
            tokens[dimensionCall] = token with { Text = dimension };
            return expression;
        }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.tr.", nested: true), nested: true);
        var generated = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
        string result;
        if (dimensionCall >= 0 || ProducesValues(argument))
        {
            if (generated is { } value)
            {
                foreach (var binding in value.Program.Declarations) { scope.BindName(binding.Name, binding.Value); }
                expression = value.Result;
            }
            result = $"TRANSPOSE({expression})";
            if (dimensionCall >= 0)
            {
                var dimensionOperand = scope.Count == 0 ? result : scope.Finish(call, result);
                CheckNesting(dimensionOperand, call.Name);
                return dimensionOperand;
            }
        }
        else
        {
            transposesPossibleBlanks = true;
            var data = scope.Bind("data", expression, generated);
            result = $"IF(TRANSPOSE(ISBLANK({data})),\"\",TRANSPOSE({data}))";
        }

        // Excel can collapse a singleton transpose to a scalar, including a
        // scalar error. Calc keeps the one-element matrix visible to consumers.
        var matrix = scope.Bind("matrix", result);
        var singleton = $"IFERROR(ROWS({matrix})*COLUMNS({matrix}),1)=1";
        var translated = scope.Finish(call, $"IF({singleton},IF(_xlfn.SEQUENCE(1)>0,{matrix},0),{matrix})");
        CheckNesting(translated, call.Name);
        return translated;
    }

    private int TransposeDimensionCall(MappedCall call, ReadOnlySpan<char> following)
    {
        var index = frames.Count - 1;
        var opening = call.Opening;
        following = following.TrimStart();
        while (index > 0 && !frames[index].Function && frames[index].Start == opening && following.StartsWith(")"))
        {
            index--;
            opening--;
            following = following[1..].TrimStart();
        }
        var parent = frames[index];
        return parent.Function && parent.Start == opening && following.StartsWith(")")
            && tokens[parent.Opening].Text is "ROWS(" or "COLUMNS(" ? parent.Opening : -1;
    }

    private bool ProducesValues((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        if (last == first + 1)
        {
            var token = tokens[first];
            return token.ConstantArray || token.MatrixValue != MatrixValueKind.None || token.ReturnsText || token.Numeric
                || token.ScalarComparison || token.Text.StartsWith('"') || IsError(token.Text);
        }
        if (last == first + 2 && tokens[last - 1].Text == ")" && tokens[first].Text is "TRUE(" or "FALSE(" or "NA(")
        { return true; }

        // Worksheet arithmetic, comparison and concatenation materialize values.
        // Ignore operators inside reference-producing functions such as INDEX.
        var nesting = 0;
        for (var index = first; index < last; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var text = tokens[index].Text;
            if (text.EndsWith('(')) { nesting++; }
            else if (text == ")") { nesting--; }
            else if (nesting == 0 && (text is "*" or "/" or "^" or "%" or "&" or "=" or "<>" or "<" or "<=" or ">" or ">="
                || index > first && text is "+" or "-" && tokens[index - 1].Text is not ("+" or "-"))) { return true; }
        }
        return false;
    }
}
