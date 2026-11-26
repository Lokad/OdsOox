namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ChooseRows = "COM.MICROSOFT.CHOOSEROWS";
    private const string ChooseColumns = "COM.MICROSOFT.CHOOSECOLS";

    private string? CompileArraySelection(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count < 2 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var byColumn = call.Name == ChooseColumns;
        var name = byColumn ? "CHOOSECOLS" : "CHOOSEROWS";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires rectangular worksheet operands outside defined expressions and validation rules."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.pick.", nested: true), nested: true);
        var eager = new List<string>();
        var faults = new List<string>();
        var indices = new List<string>(arguments.Count - 1);
        var source = arguments[0];
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "source", source, data, eager);
        var reference = ReferenceSelectionTest(source, includeAreas: true);
        var known = StaticOperandExtent(source) ?? ConstantArrayExtent(source);
        var size = byColumn ? known?.Columns : known?.Rows;
        var extent = BindOperandExtent(scope, "extent", byColumn ? "COLUMNS" : "ROWS", data, size);
        var certainFailure = scalar == "TRUE()";
        if (scalar != "FALSE()") { faults.Add(scope.Bind("datascalar", $"IF({scalar},{InvalidSort},0)")); }
        if (IsCellOperand(source)) { faults.Add(data); }
        else if (reference != "FALSE()" && !ProducesValues(source))
        { faults.Add(scope.Bind("datafault", $"IF(AND(IFERROR({reference},FALSE()),IFERROR(ROWS({data})*COLUMNS({data}),1)=1),{data},0)")); }

        for (var position = 1; position < arguments.Count; position++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            BindSelector("p" + Dimension(position) + ".", arguments[position]);
        }

        var fault = scope.Bind("fault", FirstExpressionError([.. eager, .. faults]));
        if (certainFailure) { return Finish(fault); }

        var values = NumericLogicals(data);
        if (!ProducesValues(source))
        {
            context.Unsupported(name + " can return physical blanks from this operand. The live target returns empty text for those positions.");
            values = $"IF(ISBLANK({data}),\"\",{values})";
        }
        var materialized = scope.Bind("values", values);
        var input = scope.Bind("input", PreserveSingletonMatrix(materialized));
        var result = NativeCall("_xlfn." + name, indices.Prepend(input));
        var selected = scope.Bind("selected", $"IF(ISERROR({fault}),0,{result})");
        return Finish($"IF(ISERROR({fault}),{fault},{PreserveSingletonMatrix(selected)})");

        string Finish(string output)
        {
            var expression = scope.Finish(call, output);
            CheckNesting(expression, name);
            return expression;
        }

        void RejectSelector()
        {
            if (!certainFailure) { faults.Add(InvalidSort); }
            certainFailure = true;
        }

        void BindSelector(string stem, (int Start, int End) argument)
        {
            const string overflow = NativeSequence + "(-1,1)";
            var (start, end) = Unwrap(argument);
            if (start == end || end == start + 1 && tokens[start].Text.StartsWith('"'))
            {
                RejectSelector();
                return;
            }

            if (TrySignedNumericLiteral(argument, out var literal) && literal == Math.Truncate(literal)
                && literal is >= int.MinValue and <= int.MaxValue)
            {
                if (certainFailure) { return; }
                if (literal == 0 || size is { } limit && Math.Abs(literal) > limit)
                {
                    RejectSelector();
                    return;
                }
                var value = Dimension((int)literal);
                if (size is null) { faults.Add(scope.Bind(stem + "bound", $"IF(ABS({value})>{extent},{InvalidSort},0)")); }
                indices.Add(value);
                return;
            }

            var raw = BindArrayOperand(scope, stem + "raw", argument);
            BindArrayOperandScalarState(scope, stem, argument, raw, eager);
            if (certainFailure) { return; }
            var single = IsScalarOrSingletonArray(argument);
            // N converts logicals without parsing numeric text. A worksheet area
            // passed to N can collapse to its first cell in a legacy Excel array.
            var type = end == start + 1 && tokens[start].Area is not null ? Argument(argument) : raw;
            var number = scope.Bind(stem + "num", single ? $"IFERROR(N({raw}),0)"
                : $"IF(ISNUMBER({type})+ISLOGICAL({type}),IFERROR(--{raw},0),0)");
            var magnitude = BindApproximateNonnegativeFloor(scope, stem, number, "2147483649", pointwise: !single);
            var integer = scope.Bind(stem + "int", $"SIGN({number})*{magnitude}");
            var index = scope.Bind(stem + "idx", $"IF(ISERROR({raw}),{raw},IF(({integer}<-2147483648)+({integer}>2147483647),{overflow},"
                + $"IF(({integer}=0)+(ABS({integer})>{extent}),{InvalidSort},{integer})))");
            if (single)
            {
                faults.Add(index);
                indices.Add(index);
                return;
            }

            // Calc visits each selector in argument order and each selector's
            // cells by column. Excel accepts index vectors in either orientation.
            var vector = scope.Bind(stem + "vector", $"_xlfn.TOCOL({index},0,TRUE())");
            var firstFault = scope.Bind(stem + "bad", $"IFERROR(MATCH(TRUE(),ISERROR({vector}),0),0)");
            faults.Add(scope.Bind(stem + "error", $"IF({firstFault}=0,0,INDEX({vector},{firstFault},1))"));
            indices.Add(vector);
        }
    }
}
