using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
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
            { text.Append(token.Text); }
            else { return; }
            charactersToReplace += token.Text.Length;
        }
        if (calls < 2 || declarations.Count > MaxLetBindings) { return; }

        // Calc's XLSX importer can misinterpret adjacent LET calls. The
        // concatenation consumes all operands, so the bindings can share one scope.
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
