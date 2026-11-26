namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Sort = "COM.MICROSOFT.SORT";
    private const string NativeSort = "_xlfn._xlws.SORT";
    private const string InvalidSort = NativeSort + "({1;2},0)";
    private const string SortIndexOverflow = NativeSort + "({1;2},4294967298)";
    private const string SortTextIndex = NativeSort + "({1;2},\"text\")";

    private string? CompileSort(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 4 || arguments[0].Start == arguments[0].End) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference("SORT requires rectangular worksheet operands outside defined expressions and validation rules."); }
        var source = arguments[0];
        var indexArgument = Optional(1);
        var orderArgument = Optional(2);
        var orientation = Optional(3);
        if (orientation is { } flag && !IsCalcScalarArgument(flag))
        { return UnsupportedReference("SORT requires a scalar row or column selector."); }

        var literal = SortConstant(source);
        var byColumn = orientation is null ? false : TrySortLiteral(orientation.Value, out var number) ? number != 0 : (bool?)null;
        if (frames.Any(static frame => frame.Mapped?.Name is "ISLOGICAL" or "ISNUMBER") && MayContainSortLogicals(source)
            && !SortAlwaysReorders(literal, byColumn))
        { return UnsupportedReference("A SORT result that may keep logical values without sorting has no qualified mapping in this type predicate."); }
        var materialized = ProducesValues(source);
        call.SortReturnsNumeric = IsQualifiedSortKey(source);
        if (!IsScalarTest(source) && !call.SortReturnsNumeric && !SortFieldsAreNumeric(literal, indexArgument, byColumn))
        { context.Unsupported("SORT can receive text or errors in the selected fields. The live target uses native text and error ordering."); }
        if (!materialized)
        { context.Unsupported("SORT can return blank cells or a reference from this operand. The live target represents blanks as empty text and can retain errors that Calc omits."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.st.", nested: true), nested: true);
        var eagerErrors = new List<string>(4);
        var data = BindArrayOperand(scope, "data", source);
        var scalarData = BindArrayOperandScalarState(scope, "src", source, data, eagerErrors);
        var key = BindControl("key", indexArgument);
        var direction = BindControl("dir", orderArgument);
        var byColumns = byColumn is null && orientation is { } axis ? BindOrientation(axis) : byColumn == true ? "TRUE()" : "FALSE()";
        var height = BindOperandExtent(scope, "height", "ROWS", data, null);
        var width = BindOperandExtent(scope, "width", "COLUMNS", data, null);
        var fields = scope.Bind("fields", $"IF({byColumns},{height},{width})");
        var single = scope.Bind("single", $"IF({byColumns},{width},{height})=1");

        var ordinals = indexArgument is null ? "1" : BindKeyOrdinals();
        var keys = ordinals;
        var orders = direction.Values;
        if (key.Count != "1")
        {
            // Excel rejects duplicate fields. The first occurrence determines
            // the order, so remove subsequent occurrences in Calc's scan order.
            var positions = scope.Bind("positions", $"{NativeSequence}({key.Count})");
            var first = scope.Bind("first", $"IF({key.Count}>1,_xlfn.XMATCH({ordinals},{ordinals},0)={positions},TRUE())");
            keys = scope.Bind("keys", $"IF({key.Count}>1,{NativeFilter}({ordinals},{first}),{ordinals})");
            orders = scope.Bind("orders", $"IF(AND({key.Count}>1,{direction.Count}>1),{NativeFilter}({direction.Values},{first}),{direction.Values})");
        }

        var values = scope.Bind("values", materialized ? NumericLogicals(data) : $"IF(ISBLANK({data}),\"\",{NumericLogicals(data)})");
        var sorted = materialized ? $"{NativeSort}({values},{keys},{orders},{byColumns})" : SortWithBlanks();
        var result = $"IF({single},{values},{sorted})";
        if (indexArgument is not null)
        {
            var checkedKeys = scope.Bind("checkedkeys", $"IF(ISERROR({ordinals}),{ordinals},IF({ordinals}>{fields},{InvalidSort},0))");
            var fault = BindFirstSortControlError("keyfault", checkedKeys, key.Count);
            result = $"IF(ISERROR({fault}),{fault},{result})";
        }
        result = $"IF(OR({scalarData},AND({direction.Count}>1,{direction.Count}<>{key.Count})),{InvalidSort},{result})";
        if (indexArgument is not null)
        {
            var below = scope.Bind("below", $"SUMPRODUCT(ISNUMBER({key.Values})*IFERROR(SIGN(STANDARDIZE({key.Values},1,1))<0,FALSE()))>0");
            result = $"IF({below},{InvalidSort},{result})";
        }
        if (orderArgument is not null)
        {
            var badOrders = scope.Bind("badorder", $"SUMPRODUCT(--IFERROR((SIGN(STANDARDIZE(ABS({direction.Values}),1,1))<>0)+ISTEXT({direction.Values})>0,TRUE()))>0");
            var orderError = scope.Bind("dirfault", $"IF({direction.Count}=1,IF(ISERROR({direction.Raw}),{direction.Raw},{InvalidSort}),{InvalidSort})");
            result = $"IF({badOrders},{orderError},{result})";
        }
        if (byColumn is null) { result = $"IF(ISERROR({byColumns}),{byColumns},{result})"; }
        var matrix = scope.Bind("result", result);
        var output = PreserveSingletonMatrix(matrix);
        if (eagerErrors.Count != 0)
        {
            var fault = scope.Bind("eager", FirstExpressionError(eagerErrors));
            output = $"IF(ISERROR({fault}),{fault},{output})";
        }
        var expression = scope.Finish(call, output);
        CheckNesting(expression, "SORT");
        return expression;

        (int Start, int End)? Optional(int index)
            => index < arguments.Count && arguments[index].Start != arguments[index].End ? arguments[index] : null;

        (string Raw, string Values, string Count) BindControl(string stem, (int Start, int End)? argument)
        {
            if (argument is not { } operand) { return ("1", "1", "1"); }
            if (TrySortLiteral(operand, out var value) && value == Math.Truncate(value) && value is >= -2147483648 and <= 2147483647)
            {
                var integer = Dimension((int)value);
                return (integer, integer, "1");
            }
            var raw = BindArrayOperand(scope, stem + "raw", operand);
            var scalar = BindArrayOperandScalarState(scope, stem, operand, raw, eagerErrors);
            var count = scalar == "TRUE()" || IsCellOperand(operand) ? "1"
                : scope.Bind(stem + "count", $"IFERROR(ROWS({raw})*COLUMNS({raw}),1)");
            var numeric = $"IF(ISBLANK({raw}),0,{NumericLogicals(raw)})";
            var values = scope.Bind(stem + "values", count == "1" ? numeric : $"IF({count}>1,_xlfn.TOCOL({numeric},0,TRUE()),{numeric})");
            return (raw, values, count);
        }

        string BindOrientation((int Start, int End) argument)
        {
            var raw = BindCalcScalarOperand(scope, "axis", argument);
            BindArrayOperandScalarState(scope, "axis", argument, raw, eagerErrors);
            var value = BindCalcScalarCoercion(scope, "axis", raw);
            return scope.Bind("bycol", $"{value}<>0");
        }

        string BindKeyOrdinals()
        {
            if (key.Raw == key.Values) { return key.Values; } // Literal integer.
            var numeric = scope.Bind("numeric", $"IF(ISNUMBER({key.Values}),{key.Values},1)");
            // Work on the zero-based index used by Calc. Keep each position
            // independent when approximating its integer boundary.
            var signed = scope.Bind("zeroindex", $"IF({numeric}<1,0,STANDARDIZE({numeric},1,1))");
            var floor = BindApproximateNonnegativeFloor(scope, "round", signed, "2147483648", pointwise: true);
            return scope.Bind("ordinals", $"IF(ISERROR({key.Values}),{key.Values},IF(ISTEXT({key.Values}),{SortTextIndex},IF({floor}>=2147483648,{SortIndexOverflow},{floor}+1)))");
        }

        string BindFirstSortControlError(string stem, string values, string count)
        {
            if (count == "1") { return values; }
            var first = scope.Bind(stem + "row", $"IF({count}>1,IFERROR(_xlfn.XMATCH(TRUE(),ISERROR({values}),0),0),0)");
            return scope.Bind(stem, $"IF({count}=1,{values},IF({first}>0,INDEX({values},{first},1),0))");
        }

        string SortWithBlanks()
        {
            // Sort by a blank flag immediately before each corresponding
            // value key. Remove the appended flags from the returned data.
            var blanks = scope.Bind("blank", $"--ISBLANK({data})");
            var stacked = scope.Bind("stack", $"IF({byColumns},_xlfn.VSTACK({values},{blanks}),_xlfn.HSTACK({values},{blanks}))");
            var ones = scope.Bind("ones", $"{NativeSequence}(IFERROR(ROWS({keys}),1),1,1,0)");
            var numeric = scope.Bind("idx", $"{keys}+0*{ones}");
            var combined = scope.Bind("columns", $"_xlfn.TOCOL(_xlfn.HSTACK({numeric}+{fields},{numeric}))");
            var precedence = scope.Bind("precedence", $"_xlfn.TOCOL(_xlfn.HSTACK({ones},{ones}*{orders}))");
            return $"_xlfn.TAKE({NativeSort}({stacked},{combined},{precedence},{byColumns}),{height},{width})";
        }
    }

    private bool TrySortLiteral((int Start, int End) argument, out double value)
    {
        if (TrySignedNumericLiteral(argument, out value)) { return true; }
        var (start, end) = Unwrap(argument);
        var logical = NumericLogicalLiteral(start, end);
        value = logical == "1" ? 1 : 0;
        return logical is not null;
    }

    private string? SortConstant((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is { ConstantArray: true } token && token.Text.StartsWith('{') ? token.Text : null;
    }

    private bool SortAlwaysReorders(string? literal, bool? byColumn)
    {
        if (literal is null) { return false; }
        var last = ReadSortConstant(literal).Last();
        return byColumn switch { true => last.Column > 1, false => last.Row > 1, null => last.Row > 1 && last.Column > 1 };
    }

    private bool SortFieldsAreNumeric(string? data, (int Start, int End)? indexes, bool? byColumn)
    {
        if (data is null) { return false; }
        HashSet<int> fields = [];
        if (indexes is not { } operand) { fields.Add(1); }
        else if (TrySortLiteral(operand, out var value)) { AddPossibleFields(value); }
        else if (SortConstant(operand) is { } keys)
        {
            foreach (var entry in ReadSortConstant(keys))
            {
                var text = keys.AsSpan(entry.Start, entry.Length);
                if (text.SequenceEqual("TRUE")) { fields.Add(1); continue; }
                if (!TryFiniteNumber(text, out var field))
                { return false; }
                AddPossibleFields(field);
            }
        }
        else { return false; }

        foreach (var entry in ReadSortConstant(data))
        {
            if ((data[entry.Start] is '"' or '#')
                && (byColumn != false && fields.Contains(entry.Row) || byColumn != true && fields.Contains(entry.Column)))
            { return false; }
        }
        return true;

        void AddPossibleFields(double value)
        {
            // Approximate floor can promote a fraction just below an integer.
            if (value is < 1 or >= int.MaxValue) { return; }
            fields.Add((int)value);
            fields.Add((int)Math.Ceiling(value));
        }
    }

    private IEnumerable<(int Start, int Length, int Row, int Column)> ReadSortConstant(string text)
    {
        var row = 1;
        var column = 1;
        var first = 1;
        for (var index = first; index < text.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var character = text[index];
            if (character == '"') { SkipQuoted(text, ref index); continue; }
            if (character is ',' or ';' or '}')
            {
                yield return (first, index - first, row, column);
                first = index + 1;
                if (character == ';') { row++; column = 1; }
                else { column++; }
            }
            index++;
        }
    }
}
