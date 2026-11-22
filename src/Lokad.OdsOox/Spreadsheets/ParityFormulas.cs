namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsParityFunction(string name) => name is "ISEVEN" or "ISODD" or "EVEN" or "ODD";

    private string? CompileParity(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!ScalarArgument(call, argument)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.par.", nested), nested);
        var raw = BindParityOperand(scope, argument, out var error);
        var logical = call.Name is "ISEVEN" or "ISODD";
        var result = logical ? BindParityTest(call.Name, raw, scope) : BindParityRounding(call.Name, raw, scope);
        if (error is not null) { result = $"IF(ISERROR({error}),{error},{result})"; }
        var expression = logical ? scope.FinishLogical(call, result) : scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string BindParityOperand(LetScope scope, (int Start, int End) argument, out string? error)
    {
        var operand = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
        if (operand is not { Program.ArrayEagerError: { } eager } generated)
        {
            error = null;
            return scope.Bind("raw", Argument(argument), operand);
        }

        // Bind the error guard and its declarations together even if LET needs another scope.
        foreach (var declaration in generated.Program.Declarations)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            scope.BindName(declaration.Name, declaration.Value);
        }
        error = scope.Bind("eager", eager);
        return scope.Bind("raw", generated.Result);
    }

    private static string BindParityTest(string name, string raw, LetScope scope)
    {
        var value = scope.Prefix + "val";
        scope.Bind("val", $"IF(ISERROR({raw}),{raw},IF(OR(ISBLANK({raw}),ISTEXT({raw})),#VALUE!,{raw}*1))");

        scope.Bind("boundary", "POWER(2,52)");
        var whole = BindApproximateNonnegativeFloor(scope, "n", value, scope.Prefix + "boundary");
        // Native parity functions can replace an error passed through LET with a generic error.
        return $"IF(ISERROR({value}),{value},{name}({whole}))";
    }

    private static string BindParityRounding(string name, string raw, LetScope scope)
    {
        var value = scope.Bind("val", BindCalcScalarCoercion(scope, "", raw));
        var magnitude = scope.Prefix + "arg";
        var boundary = scope.Prefix + "boundary";
        // EVEN approximates the magnitude in units of two, while ODD uses units of one.
        var unit = name == "EVEN" ? "2" : "1";
        scope.Bind("arg", $"ABS({value})/{unit}");
        scope.Bind("boundary", "POWER(2,52)");
        var (bounded, floor, scale, skipApproximation) = BindIntegerApproximation(scope, "n", magnitude, boundary, pointwise: false);
        var roundsToFloor = $"SIGN(STANDARDIZE({bounded}*{scale},{floor}*{scale}+0.5,1))<0";
        var adjusted = $"IF(AND({floor}>0,NOT({skipApproximation}),{roundsToFloor}),SIGN({value})*{floor}*{unit},{value})";
        return $"{name}({adjusted})";
    }

    private string? CompileScalarIndex(MappedCall call)
    {
        var consumer = InnermostMappedCall();
        var parent = consumer?.Name ?? "";
        var finance = IsScalarFinance(parent);
        var owner = finance || IsMappedTextFunction(parent) ? parent : "parity";
        if (!TryScalarIndexCoordinates(call, out var row, out var column))
        {
            if (consumer is not null && (call.FinanceIndex || IsParityFunction(parent)))
            { return CompileWorksheetIndexProjection(call, consumer); }
            return UnsupportedReference("INDEX in a " + owner + " operand requires positive literal row and column indexes.");
        }
        if (call.FinanceIndex && !IsWorksheetIndexRange(call.Arguments[0]))
        { return UnsupportedReference("INDEX in a " + owner + " operand requires one explicit worksheet range."); }
        if (finance && (row > int.MaxValue || column > short.MaxValue))
        {
            // Calc checks signed 32-bit row and signed 16-bit column operands
            // before checking whether the position is within the source range.
            var rowText = Argument(call.Arguments[1]);
            var columnText = Argument(call.Arguments[2]);
            if (row > int.MaxValue) { rowText = $"IF({rowText}<=2147483647,{rowText},#VALUE!)"; }
            if (column > short.MaxValue) { columnText = $"IF({columnText}<=32767,{columnText},#VALUE!)"; }
            return NativeCall(call.Name, [Argument(call.Arguments[0]), rowText, columnText]);
        }
        return NativeCall(call.Name, call.Arguments.Select(Argument));
    }

    private bool IsFinanceIndexSelection(MappedCall call)
        => InnermostMappedCall() is { } parent && IsScalarFinance(parent.Name)
            && TryScalarIndexCoordinates(call, out _, out _) && IsWorksheetIndexRange(call.Arguments[0]);

    private bool TryScalarIndexCoordinates(MappedCall call, out double row, out double column)
    {
        row = column = 0;
        return call.Arguments.Count == 3 && call.Arguments[0].Start != call.Arguments[0].End
            && PositiveIntegerLiteral(call.Arguments[1], out row) && PositiveIntegerLiteral(call.Arguments[2], out column);

        bool PositiveIntegerLiteral((int Start, int End) argument, out double value)
        {
            value = 0;
            var (start, end) = Unwrap(argument);
            return end == start + 1 && tokens[start].TryNumericLiteral(out value)
                && value > 0 && value == Math.Truncate(value);
        }
    }

    private bool IsWorksheetIndexRange((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].Area is { } area && !IsSingleCell(area) && SameWorksheet(area);
    }
}
