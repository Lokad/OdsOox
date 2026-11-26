namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Filter = "COM.MICROSOFT.FILTER";
    private const string NativeFilter = "_xlfn._xlws.FILTER";
    private bool filtersPossibleBlanks;

    private string? CompileFilter(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments[0].Start == arguments[0].End || arguments[1].Start == arguments[1].End)
        { Invalid(); }
        if (namedDefinition || validationRange)
        { return UnsupportedReference("FILTER has no qualified mapping in defined expressions or validation rules."); }
        if (arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference("FILTER has no qualified mapping for three-dimensional worksheet ranges."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.fl.", nested: true), nested: true);
        var source = arguments[0];
        var include = arguments[1];
        var data = Bind("data", source);
        var mask = Bind("mask", include);
        var isScalarData = IsScalarValue("scalardata", source, data, ReferenceSelectionTest(source, includeAreas: true));
        var isScalarMask = IsScalarValue("scalarmask", include, mask, ReferenceSelectionTest(include, includeAreas: true));
        List<string> errors = [];
        AddScalarError("dataerror", isScalarData, data);
        AddScalarError("includeerror", isScalarMask, mask);

        // Calc uses positive numbers as selectors, skips blanks and raises an
        // error for text, including a formula-produced empty string.
        var textError = NativeFilter + "({0;0},{\"text\";0})";
        var positive = scope.Bind("positive", $"IF(ISBLANK({mask}),FALSE(),IF(ISLOGICAL({mask}),{mask},IF(ISNUMBER({mask}),{mask}>0,IF(ISERROR({mask}),{mask},{textError}))))");
        var rows = BindOperandExtent(scope, "maskrows", "ROWS", mask, null);
        var columns = BindOperandExtent(scope, "maskcols", "COLUMNS", mask, null);
        var invalidMask = scope.Bind("invalidmask", $"AND({rows}>1,{columns}>1)");
        var canScan = $"AND(NOT({invalidMask}),NOT({isScalarMask}),SUMPRODUCT(--ISERROR({positive}))>0)";
        var maskError = scope.Bind("maskerror", BindFirstColumnError(scope, positive, rows, columns, canScan, "0"));
        var hasMatches = scope.Bind("matched", $"IFERROR(SUMPRODUCT(--{positive})>0,FALSE())");

        var fallback = NativeFilter + "({0;0},{0;0})";
        if (arguments.Count == 3 && arguments[2].Start != arguments[2].End)
        {
            var missing = arguments[2];
            fallback = Bind("fallback", missing);
            var reference = ReferenceSelectionTest(missing, includeAreas: true);
            if (reference is not ("TRUE()" or "FALSE()"))
            { reference = scope.Bind("fallbackref", $"IFERROR({reference},FALSE())"); }
            AddScalarError("fallbackerror", IsScalarValue("scalarfallback", missing, fallback, reference), fallback);
            var value = reference switch
            {
                "TRUE()" => fallback,
                "FALSE()" => NumericLogicals(fallback),
                _ => $"IF({reference},{fallback},{NumericLogicals(fallback)})"
            };
            fallback = RepresentBlanksAsText(missing, fallback, value);
        }

        var validData = scope.Bind("compatible", $"OR(AND({rows}>1,{rows}=IFERROR(ROWS({data}),1)),AND({columns}>1,{columns}=IFERROR(COLUMNS({data}),1)))");
        errors.Add(maskError);
        var error = scope.Bind("error", FirstExpressionError(errors));

        // ScFilter validates the vector shape first, then returns the fallback
        // on zero matches before comparing the lengths of the two operands.
        // The data matrix carries logical values as 1 and 0 in its result.
        var values = RepresentBlanksAsText(source, data, NumericLogicals(data));
        var canSelect = $"AND({hasMatches},{validData},NOT({invalidMask}),NOT(ISERROR({error})))";
        var selected = scope.Bind("selected", $"IF({canSelect},{NativeFilter}({values},{positive}),0)");
        var invalidExtent = NativeFilter + "({0;0},{1;1;1})";
        var filtered = $"IF({hasMatches},IF({validData},{PreserveSingletonMatrix(selected)},{invalidExtent}),{fallback})";
        var result = $"IF({invalidMask},#VALUE!,IF(OR({isScalarData},{isScalarMask}),{invalidExtent},{filtered}))";
        var expression = scope.Finish(call, $"IF(ISERROR({error}),{error},{result})");
        CheckNesting(expression, "FILTER");
        return expression;

        string Bind(string name, (int Start, int End) argument)
            => scope.Bind(name, Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));

        void AddScalarError(string name, string isScalar, string value)
        {
            if (isScalar != "FALSE()") { errors.Add(scope.Bind(name, $"IF({isScalar},{value},0)")); }
        }

        string IsScalarValue(string name, (int Start, int End) argument, string value, string reference)
        {
            var (first, last) = Unwrap(argument);
            if (reference == "TRUE()" || last == first + 1 && tokens[first].ConstantArray) { return "FALSE()"; }
            if (IsScalarTest(argument)) { return "TRUE()"; }

            // A scalar error is evaluated with the arguments. References and
            // arrays can carry errors that the selector never reads.
            var isArray = $"OR(IFERROR(ROWS({value})*COLUMNS({value})>1,FALSE()),IFERROR(TYPE({value})=64,FALSE()))";
            var test = reference == "FALSE()" ? $"NOT({isArray})" : $"IF({isArray},FALSE(),NOT(IFERROR({reference},FALSE())))";
            return scope.Bind(name, test);
        }

        static string NumericLogicals(string operand) => $"IF(ISLOGICAL({operand}),--{operand},{operand})";

        string RepresentBlanksAsText((int Start, int End) argument, string operand, string value)
        {
            if (ProducesValues(argument)) { return value; }
            filtersPossibleBlanks = true;
            return $"IF(ISBLANK({operand}),\"\",{value})";
        }
    }
}
