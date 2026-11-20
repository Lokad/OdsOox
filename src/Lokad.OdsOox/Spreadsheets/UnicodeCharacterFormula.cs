using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileUnicodeCodePoint(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!ScalarArgument(call, argument)) { return null; }

        var (start, end) = Unwrap(argument);
        var operand = TokenText((start, end));
        // XML literals cannot contain an isolated UTF-16 code unit.
        if (end == start + 1 && tokens[start].Text.StartsWith('"')) { return $"_xlfn.UNICODE({operand})"; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.up.", nested), nested);
        var raw = scope.Prefix + "raw";
        var native = scope.Prefix + "result";
        var pair = scope.Prefix + "pair";
        scope.Bind("raw", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var codePoint = $"_xlfn.UNICODE({raw})";
        if (end != start + 1 || !tokens[start].GeneratedCharacter)
        {
            var numeric = BindNumberCodePoint(scope, raw);
            codePoint = $"IF(ISNUMBER({raw}),{numeric},{codePoint})";
            usesNumberCodePoints = true;
        }
        // Calc coerces logical operands to the digits 1 and 0.
        scope.Bind("result", $"IF(ISLOGICAL({raw}),IF({raw},49,48),{codePoint})");

        // Excel can decode the high surrogate after completing it with U+DC00.
        // An empty operand or an unrelated error cannot produce a supplementary pair.
        var complete = $"_xlfn.UNICODE(MIDB({raw},1,1)&MIDB(_xlfn.UNICHAR(65536),2,1))";
        scope.Bind("pair", $"IF(ISERROR({native}),IFERROR({complete},0),0)");
        var expression = scope.Finish(call, $"IF({pair}>=65536,55296+QUOTIENT({pair}-65536,1024),{native})");
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string? CompileUnicodeCharacter(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArgument(call, call.Arguments[0])) { return null; }
        usesUnicodeCharacter = true;

        var scope = new LetScope(CalendarPrefix(call, "_xlpm.uc.", nested: true), nested: true);
        var value = BindCalcScalarNumber(scope, "", call.Arguments[0], emptyTextIsZero: false);
        var code = BindApproximateNonnegativeFloor(scope, "n", value, "1114112");
        var outside = $"OR({code}>1114111,AND(SIGN({value})<0,{code}>0))";

        // Calc handles the whole domain natively. Excel rejects NUL, noncharacters
        // and isolated UTF-16 surrogates even though its text can represent them.
        var native = $"_xlfn.UNICHAR({code})";
        var scalar = $"_xlfn.REGEXREPLACE(\"x\",\"x\",\"\\x{{\"&DEC2HEX({code})&\"}}\")";
        var high = $"{code}<56320";
        var pairedCode = $"65536+IF({high},({code}-55296)*1024,{code}-56320)";
        // MIDB slices the surrogate's code unit in both Excel text-position modes.
        var surrogate = $"MIDB(_xlfn.UNICHAR({pairedCode}),IF({high},1,2),1)";
        var alternate = $"IF(AND({code}>=55296,{code}<=57343),{surrogate},{scalar})";
        var expression = scope.Finish(call, $"IF({outside},#VALUE!,IFERROR({native},{alternate}))");
        CheckNesting(expression, call.Name);
        return expression;
    }

    private void ComposeCharacterConcatenation(int start)
    {
        if (tokens.Count - start < 3) { return; }
        List<LetDeclaration> declarations = [];
        var text = new StringBuilder();
        var calls = 0;
        var concatenates = false;
        var charactersToReplace = 0;
        for (var index = start; index < tokens.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return; }
            if (token.GeneratedCharacter && token.GeneratedLet is { } program)
            {
                declarations.AddRange(program.Declarations);
                text.Append('(').Append(program.Result).Append(')');
                calls++;
            }
            else if (token.Text is "&" or "(" or ")" || token.Text.StartsWith('"')
                || token.Area is { } area && IsSingleCell(area))
            {
                concatenates |= token.Text == "&";
                text.Append(token.Text);
            }
            else { return; }
            charactersToReplace += token.Text.Length;
        }
        if (!concatenates || calls == 0 || calls == 1 && !InLetComposition() || declarations.Count > MaxLetBindings) { return; }

        // Calc's XLSX importer can misinterpret adjacent or nested LET calls. A
        // concatenation consumes all operands, so its bindings can share a scope.
        var programResult = text.ToString();
        var expression = new StringBuilder(LetOpen);
        foreach (var declaration in declarations)
        { expression.Append(declaration.Name).Append(',').Append(declaration.Value).Append(','); }
        expression.Append(programResult).Append(')');
        if (characters - charactersToReplace + expression.Length > MaxFormulaLength) { return; }
        var combined = expression.ToString();
        CheckNesting(combined, "UNICHAR concatenation");
        characters -= charactersToReplace;
        tokens.RemoveRange(start, tokens.Count - start);
        Add(combined);
        tokens[^1] = tokens[^1] with { GeneratedCharacter = true, GeneratedLet = new(declarations, programResult) };
    }
}
