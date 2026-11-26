namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string SortBy = "COM.MICROSOFT.SORTBY";
    private const string NativeSortBy = "_xlfn.SORTBY";

    private string? CompileSortBy(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 255 || arguments[0].Start == arguments[0].End) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference("SORTBY requires rectangular worksheet operands outside defined expressions and validation rules."); }

        const string invalid = NativeSortBy + "({1;2},{1,2;3,4})";
        var keyCount = arguments.Count / 2;
        if (frames.Any(static frame => frame.Mapped?.Name is "ISLOGICAL" or "ISNUMBER")
            && !IsMultiElementConstantKey(arguments[2 * keyCount - 1])
            && MayContainSortLogicals(arguments[0]))
        { return UnsupportedReference("A SORTBY result that may keep logical values without sorting has no qualified mapping in this type predicate."); }
        var keys = new SortKey[keyCount];
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.sb.", nested: true), nested: true);
        var data = BindSortOperand(scope, "data", arguments[0]);
        var eagerErrors = new List<string>(arguments.Count);
        var scalarData = BindSortScalarState(scope, "values", arguments[0], data, eagerErrors);
        var materializedData = ProducesValues(arguments[0]);
        var uncertainKeys = false;
        var nativeArguments = 1;

        for (var index = 0; index < keyCount; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = arguments[2 * index + 1];
            var orderIndex = 2 * index + 2;
            var stem = "k" + Dimension(index);
            var missing = argument.Start == argument.End;
            var key = missing ? "0" : BindSortOperand(scope, stem, argument);
            var scalar = missing ? "TRUE()" : BindSortScalarState(scope, stem, argument, key, eagerErrors);
            var rows = BindOperandExtent(scope, stem + "h", "ROWS", key, null);
            var columns = BindOperandExtent(scope, stem + "w", "COLUMNS", key, null);
            var order = orderIndex == arguments.Count ? "1" : BindOrder(stem, arguments[orderIndex]);
            if (order is null) { return UnsupportedReference("SORTBY requires scalar sort orders."); }
            var qualified = !missing && IsQualifiedSortKey(argument);
            var canBeBlank = !missing && !qualified && !ProducesValues(argument);
            nativeArguments += canBeBlank ? 4 : 2;
            uncertainKeys |= !missing && scalar != "TRUE()" && !qualified;
            keys[index] = new(key, rows, columns, scalar, order, canBeBlank);
        }

        if (nativeArguments > 255)
        { return UnsupportedReference("SORTBY with these keys exceeds the XLSX limit of 255 function arguments."); }
        if (uncertainKeys)
        { context.Unsupported("SORTBY can receive text or errors in these keys. The live target uses native text and error ordering."); }
        if (!materializedData)
        { context.Unsupported("SORTBY can return blank cells or a reference from this operand. The live target represents blanks as empty text and can retain errors that Calc omits."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var last = keys[^1];
        var byRow = scope.Bind("byrow", $"{last.Columns}=1");
        var singleton = scope.Bind("singleton", $"AND({last.Rows}=1,{byRow})");
        var height = BindOperandExtent(scope, "height", "ROWS", data, null);
        var width = BindOperandExtent(scope, "width", "COLUMNS", data, null);
        var values = scope.Bind("values", materializedData ? NumericLogicals(data) : $"IF(ISBLANK({data}),\"\",{NumericLogicals(data)})");
        var sortArguments = new List<string>(nativeArguments) { values };
        foreach (var key in keys)
        {
            // A physical blank sorts last in either direction, even when a
            // later key breaks ties between blank entries.
            if (key.CanBeBlank) { sortArguments.Add($"--ISBLANK({key.Value})"); sortArguments.Add("1"); }
            sortArguments.Add(NumericLogicals(key.Value));
            sortArguments.Add(key.Order);
        }
        var sorted = $"IF({singleton},{values},{NativeCall(NativeSortBy, sortArguments)})";
        var result = $"IF(OR({scalarData},IF({byRow},{height}<>{last.Rows},{width}<>{last.Columns})),{invalid},{sorted})";

        // Calc pops each order and key from right to left. The last key
        // determines the direction, including row sorting for a singleton.
        foreach (var key in keys)
        {
            var badShape = $"OR({key.Scalar},{key.Rows}<>{last.Rows},{key.Columns}<>{last.Columns},AND({key.Rows}>1,{key.Columns}>1))";
            var check = $"IF(OR(ABS({key.Order})<>1,{badShape}),{invalid},{result})";
            result = key.Order is "1" or "-1" ? check : $"IF(ISERROR({key.Order}),{key.Order},{check})";
        }
        var matrix = scope.Bind("result", result);
        var fault = eagerErrors.Count == 0 ? "0" : scope.Bind("eager", FirstExpressionError(eagerErrors));
        var output = PreserveSingletonMatrix(matrix);
        var expression = scope.Finish(call, fault == "0" ? output : $"IF(ISERROR({fault}),{fault},{output})");
        CheckNesting(expression, "SORTBY");
        return expression;

        string? BindOrder(string stem, (int Start, int End) argument)
        {
            if (argument.Start == argument.End) { return "1"; }
            if (!IsSequenceScalar(argument)) { return null; }
            if (TrySignedNumericLiteral(argument, out var literal) && literal == Math.Truncate(literal) && literal >= int.MinValue && literal <= int.MaxValue)
            { return Dimension(unchecked((sbyte)(int)literal)); }
            var raw = BindCalcScalarOperand(scope, stem + "dir", argument);
            var reference = ReferenceSelectionTest(argument, includeAreas: true);
            if (reference != "TRUE()")
            {
                eagerErrors.Add(reference == "FALSE()" ? raw
                    : scope.Bind(stem + "direrr", $"IF(ISERROR({raw}),IF(IFERROR({reference},FALSE()),0,{raw}),0)"));
            }
            var number = scope.Bind(stem + "direction", BindCalcScalarCoercion(scope, stem + "dir", raw));
            var magnitude = BindApproximateNonnegativeFloor(scope, stem + "abs", number, "2147483648");
            var integer = scope.Bind(stem + "int", $"SIGN({number})*{magnitude}");
            return scope.Bind(stem + "ord", $"IF(OR({integer}<-2147483648,{integer}>2147483647),{invalid},MOD({integer}+128,256)-128)");
        }
    }

    private string BindSortOperand(LetScope scope, string stem, (int Start, int End) argument)
        => scope.Bind(stem, Argument(argument), GeneratedLetOperand(argument)
            ?? GeneratedLetArithmetic(argument, includeConstructedMatrices: true));

    private string BindSortScalarState(LetScope scope, string stem, (int Start, int End) argument, string value, List<string> eagerErrors)
    {
        var scalar = BindIsScalarArrayOperand(scope, stem + "scalar", argument, value, ReferenceSelectionTest(argument, includeAreas: true));
        if (scalar != "FALSE()") { eagerErrors.Add(scope.Bind(stem + "err", $"IF({scalar},{value},0)")); }
        return scalar;
    }

    private bool IsQualifiedSortKey((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1 && tokens[start].SortReturnsNumeric) { return true; }
        if (end == start + 1 && tokens[start] is { ConstantArray: true } token)
        { return token.Text.StartsWith('{') && token.Text.AsSpan().IndexOfAny('"', '#') < 0; }
        var opening = tokens[start].Text.AsSpan();
        var endOfName = opening.IndexOf('(');
        if (endOfName < 0 || opening[..endOfName] is not ("ISNUMBER" or "ISLOGICAL" or "ISTEXT" or "ISBLANK" or "ISERROR" or "ISNA"))
        { return false; }
        if (end == start + 1) { return opening[^1] == ')'; }
        if (endOfName != opening.Length - 1) { return false; }
        var depth = 1;
        for (var index = start + 1; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var text = tokens[index].Text;
            if (text.EndsWith('(')) { depth++; }
            else if (text == ")" && --depth == 0) { return index == end - 1; }
        }
        return false;
    }

    private bool IsMultiElementConstantKey((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is { ConstantArray: true } token
            && token.Text.StartsWith('{') && !token.Text.Contains('"') && token.Text.AsSpan().IndexOfAny(',', ';') >= 0;
    }

    private bool MayContainSortLogicals((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end != start + 1 || tokens[start] is not { ConstantArray: true } token
            || token.Text.Contains("TRUE", StringComparison.Ordinal) || token.Text.Contains("FALSE", StringComparison.Ordinal);
    }

    private readonly record struct SortKey(string Value, string Rows, string Columns, string Scalar, string Order, bool CanBeBlank);
}
