namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ByteCharacterBindingPrefix = "_xlpm.bc.";

    private string? CompileByteCharacter(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!ScalarArgument(call, argument)) { return null; }

        var scope = new LetScope(CalendarPrefix(call, ByteCharacterBindingPrefix, nested: true), nested: true);
        var raw = BindGuardedScalarOperand(scope, argument, out var error);
        var result = call.Name == "CHAR" ? BindCharacter(scope, raw, argument) : BindCharacterCode(scope, raw, argument);
        var selected = $"IF({CalcRegexAvailable},{call.Name}({raw}),{result})";
        var expression = scope.Finish(call, error is null ? selected : $"IF(ISERROR({error}),{error},{selected})");
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string BindCharacter(LetScope scope, string raw, (int Start, int End) argument)
    {
        usesGeneratedText = true;
        var normalized = scope.Bind("normalized", $"IF(ISTEXT({raw}),SUBSTITUTE({raw},_xlfn.UNICHAR(160),\" \"),{raw})");
        var reference = IsCellOperand(argument) ? Argument(argument) : null;
        var number = BindSignedRadixNumber(scope, "n.", normalized, reference, pointwise: false);
        var outside = scope.Bind("outside", $"OR({number}<0,SIGN(STANDARDIZE({number},256,1))>=0)");
        var bounded = scope.Bind("bounded", $"IF({outside},0,{number})");
        var index = BindNonnegativeFloor(scope, "b.", bounded);
        // The pinned Calc profile decodes a single byte as UTF-8.
        const string nul = """_xlfn.REGEXREPLACE("x","x","\x{0}")""";
        var character = $"IF({index}=0,{nul},_xlfn.UNICHAR(IF({index}<128,{index},65533)))";
        return $"IF({outside},#VALUE!,{character})";
    }

    private string BindCharacterCode(LetScope scope, string raw, (int Start, int End) argument)
    {
        var text = scope.Bind("text", $"{raw}&\"\"");
        var point = scope.Bind("point", $"IFERROR(_xlfn.UNICODE({text}),0)");
        // Calc encodes only the leading UTF-16 code unit. A surrogate alone
        // supplies no byte. Larger BMP values return the first UTF-8 byte.
        var result = $"IF({point}<128,{point},IF({point}<2048,192+INT({point}/64),IF({point}<65536,224+INT({point}/4096),0)))";
        var (first, last) = Unwrap(argument);
        if (last != first + 1 || !tokens[first].ReturnsText && !tokens[first].Text.StartsWith('"'))
        {
            var numeric = BindNumberCodePoint(scope, raw);
            result = $"IF(ISNUMBER({raw}),{numeric},IF(ISLOGICAL({raw}),IF({raw},49,48),{result}))";
            usesNumberCodePoints = true;
        }
        return $"IF(ISERROR({raw}),{raw},{result})";
    }
}
