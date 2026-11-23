namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsQuotientFunction(string name) => name is "MROUND" or "QUOTIENT";

    private string? CompileQuotientFunction(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!ScalarArguments(call)) { return null; }

        var roundToMultiple = call.Name == "MROUND";
        var nested = InLetComposition();
        var namePrefix = roundToMultiple ? "_xlpm.mr." : "_xlpm.qt.";
        var scope = new LetScope(CalendarPrefix(call, namePrefix, nested), nested);
        var prefix = scope.Prefix;
        var rawValue = BindCalcScalarOperand(scope, "v", call.Arguments[0]);
        var rawDivisor = BindCalcScalarOperand(scope, "m", call.Arguments[1]);
        var value = BindCalcNumberWithBlankCells(scope, "v", rawValue);
        var divisor = BindCalcNumberWithBlankCells(scope, "m", rawDivisor);
        var quotient = prefix + "ratio";
        var magnitude = prefix + "mag";
        var bounded = prefix + "bounded";
        var rounded = prefix + "rounded";
        scope.Bind("ratio", $"IF({divisor}=0,0,{value}/{divisor})");
        scope.Bind("mag", $"ABS({quotient})");
        var approximated = BindRoundingApproximation(scope, "a", magnitude, pointwise: false);

        var floorInput = approximated;
        if (roundToMultiple)
        {
            // MROUND adds one half and approximates again before flooring.
            var shifted = prefix + "shifted";
            scope.Bind("shifted", $"{approximated}+0.5");
            floorInput = BindRoundingApproximation(scope, "b", shifted, pointwise: false);
        }
        scope.Bind("bounded", $"MIN({floorInput},{Binary64IntegralLimit})");
        var floor = BindNonnegativeFloor(scope, "final", bounded);
        scope.Bind("rounded", $"IF(SIGN(STANDARDIZE({approximated},{Binary64IntegralLimit},1))>=0,{approximated},{floor})");

        var zeroDivisor = roundToMultiple ? "0" : "#VALUE!";
        var signed = $"{rounded}*SIGN({quotient})";
        var calculation = roundToMultiple ? $"{signed}*{divisor}" : signed;
        var result = $"IF(ISERROR({divisor}),{divisor},IF(ISERROR({value}),{value},"
            + $"IF({divisor}=0,{zeroDivisor},IFERROR({calculation},#VALUE!))))";
        result = PreserveEagerOperandError(call.Arguments[0], rawValue, result, null);
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string PreserveEagerOperandError((int Start, int End) argument, string raw, string result, string? pairedOperand)
    {
        var eagerError = EagerOperandCondition(argument, raw, pairedOperand);
        return eagerError is null ? result : $"IF({eagerError},{raw},{result})";
    }

    private string? EagerOperandCondition((int Start, int End) argument, string raw, string? pairedOperand)
    {
        // Expression errors occur before the function coerces the operands in reverse order.
        var (start, end) = Unwrap(argument);
        var single = end == start + 1;
        if (single && IsError(tokens[start].Text)) { return null; }
        // Calc loses the reference type of an INDEX result with a cell error when LET binds it.
        var selection = single && tokens[start].FinanceIndexSelection ? tokens[start].Text : null;
        return pairedOperand is not null ? PairedEagerOperandError(raw, pairedOperand, selection)
            : selection is not null ? $"IF(ISERROR({raw}),NOT(ISREF({selection})),FALSE())"
            : $"AND(ISERROR({raw}),NOT(ISREF({raw})))";
    }

    private static string PairedEagerOperandError(string raw, string peer, string? reference = null)
        => $"IF(ISREF({reference ?? raw}),0,ISERROR({raw}))*(1+ISERROR({peer}))";

    private bool IsLiteralOperandError((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && IsError(tokens[start].Text);
    }

    private static string BindCalcNumberWithBlankCells(LetScope scope, string stem, string raw)
        => BindCalcNumberWithBlankCells(scope, stem, raw, directReference: false);

    private static string BindCalcNumberWithBlankCells(LetScope scope, string stem, string raw, bool directReference)
        => BindCalcNumberWithBlankCells(scope, stem, raw, directReference ? raw : null);

    private static string BindCalcNumberWithBlankCells(LetScope scope, string stem, string raw, string? reference)
        => BindBlankCellNumber(scope, stem, raw, reference, BindCalcScalarCoercion(scope, stem, raw));

    private static string BindBlankCellNumber(LetScope scope, string stem, string raw, string? reference, string number)
    {
        // Calc imports an empty literal cell as blank. Formula-produced empty text gives #VALUE!.
        if (reference is not null) { return scope.Bind(stem + "val", $"IF({raw}=\"\",IF(_xlfn.ISFORMULA({reference}),#VALUE!,0),{number})"); }
        var emptyCell = $"IF({raw}=\"\",IF(ISREF({raw}),NOT(_xlfn.ISFORMULA({raw})),FALSE()),FALSE())";
        return scope.Bind(stem + "val", $"IF({emptyCell},0,{number})");
    }

    private static string BindRoundingApproximation(LetScope scope, string stem, string magnitude, bool pointwise)
    {
        var bounded = Bind("bounded", "b", pointwise
            ? $"IF(SIGN(STANDARDIZE({magnitude},{DecimalApproximationLimit},1))<0,{magnitude},{DecimalApproximationLimit})"
            : $"MIN({magnitude},{DecimalApproximationLimit})");
        var floor = BindNonnegativeFloor(scope, stem, bounded, pointwise);
        var skip = BindSkipDecimalApproximation(scope, stem, magnitude, bounded, floor, pointwise);

        // Quotients below 0.1 round to zero. Keeping the scale bounded also avoids LOG10(0).
        var positive = Bind("pos", "p", pointwise ? $"IF({bounded}<0.1,0.1,{bounded})" : $"MAX(0.1,{bounded})");
        var exponent = Bind("exp", "e", $"INT(LOG10({positive}))");
        // LOG10 may give an exact integer just below a power of ten in Excel.
        var correction = $"IF(SIGN(STANDARDIZE({positive},POWER(10,{exponent}),1))<0,1,0)";
        var scale = Bind("scale", "s", $"POWER(10,14-{exponent}+{correction})");
        var scaled = Bind("scaled", "t", $"{bounded}*{scale}");
        var scaledFloor = BindNonnegativeFloor(scope, stem + "s", scaled, pointwise);
        var roundUp = $"IF(SIGN(STANDARDIZE({scaled},{scaledFloor}+0.5,1))>=0,1,0)";
        return Bind("apx", "a", $"IF({skip},{magnitude},({scaledFloor}+{roundUp})/{scale})");

        string Bind(string scalarName, string shortName, string value)
        {
            var name = stem + (pointwise ? shortName : scalarName);
            scope.Bind(name, value);
            return scope.Prefix + name;
        }
    }
}
