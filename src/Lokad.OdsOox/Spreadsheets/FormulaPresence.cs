namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    // The low bit records formula presence. The remaining value is zero, two
    // for an ordinary error, or four for #N/A. This lets a parent fallback use
    // the selected branch's status without evaluating that branch again.
    private const int FormulaPresenceError = 2;
    private const int FormulaPresenceNotAvailable = 4;
    private sealed record FormulaPresenceStatus(LetProgram Program, bool ArrayFormula);

    private bool InFormulaPresenceBranch()
    {
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var frame = frames[index];
            if (!frame.Function) { continue; }
            var function = tokens[frame.Opening].Text;
            if (function == "ISFORMULA(") { return true; }
            if (function is "IFERROR(" or "IFNA(" || function is "IF(" or "CHOOSE(" && frame.Separators > 0) { continue; }
            return false;
        }
        return false;
    }

    private FormulaPresenceStatus? CompileConditionalPresence(MappedCall call)
    {
        if (call.Name == "CHOOSE") { return CompileChoice(); }
        var branch = call.Name == "IF";
        var valid = branch ? call.Arguments.Count is 2 or 3 && call.Arguments[0].Start != call.Arguments[0].End
            : call.Arguments.Count == 2 && !call.Arguments.Exists(static arg => arg.Start == arg.End);
        if (!valid) { return null; }

        var binding = NextVariableBalanceBinding();
        var second = ReadStatus(call.Arguments[1]);
        List<LetDeclaration> declarations = [];
        if (branch)
        {
            var third = ReadStatus(call.Arguments.Count == 3 ? call.Arguments[2] : default);
            var condition = BindValue(call.Arguments[0], declarations);
            declarations.Add(new(binding, $"IF({condition},1,0)"));
            AppendGuardedBindings(declarations, second.Program, $"IFERROR({binding}=1,FALSE())");
            AppendGuardedBindings(declarations, third.Program, $"IFERROR({binding}=0,FALSE())");
            var result = $"IFERROR(IF({binding},{second.Program.Result},{third.Program.Result}),IF(ISNA({binding}),{FormulaPresenceNotAvailable},{FormulaPresenceError}))";
            return new(new(declarations, result), second.ArrayFormula || third.ArrayFormula);
        }

        var first = ReadStatus(call.Arguments[0]);
        var threshold = call.Name == "IFNA" ? FormulaPresenceNotAvailable : FormulaPresenceError;
        var test = $"{binding}>={threshold}";
        declarations.AddRange(first.Program.Declarations);
        declarations.Add(new(binding, first.Program.Result));
        AppendGuardedBindings(declarations, second.Program, test);
        var selection = $"IF({test},{second.Program.Result},{binding})";
        return new(new(declarations, selection), first.ArrayFormula || second.ArrayFormula);

        FormulaPresenceStatus? CompileChoice()
        {
            if (call.Arguments.Count < 2 || call.Arguments[0].Start == call.Arguments[0].End) { return null; }
            List<LetDeclaration> bindings = [];
            var selector = NextVariableBalanceBinding();
            var position = NextVariableBalanceBinding();
            var operand = BindValue(call.Arguments[0], bindings);
            bindings.Add(new(selector, operand));
            bindings.Add(new(position, $"TRUNC({selector})"));
            var choices = new string[call.Arguments.Count - 1];
            var array = false;
            for (var index = 0; index < choices.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var choice = ReadStatus(call.Arguments[index + 1]);
                AppendGuardedBindings(bindings, choice.Program, $"IFERROR({position}={Dimension(index + 1)},FALSE())");
                choices[index] = choice.Program.Result;
                array |= choice.ArrayFormula;
            }
            var status = $"IFERROR(CHOOSE({position},{string.Join(',', choices)}),IF(ISNA({selector}),{FormulaPresenceNotAvailable},{FormulaPresenceError}))";
            return new(new(bindings, status), array);
        }

        FormulaPresenceStatus ReadStatus((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (start == end) { return new(new([], "0"), false); }
            if (end == start + 1 && tokens[start].PresenceStatus is { } selectionStatus) { return selectionStatus; }

            var operand = TokenText((start, end));
            // A direct cell can be inspected without moving its reference through
            // a guarded LET binding, which Calc evaluates as a value.
            if (end == start + 1 && IsFormulaPresenceReferenceAtom(tokens[start]))
            { return new(new([], FormulaPresenceCode(operand, operand)), false); }

            var value = NextVariableBalanceBinding();
            List<LetDeclaration> bindings = [];
            var boundOperand = BindValue(argument, bindings);
            bindings.Add(new(value, boundOperand));
            return new(new(bindings, FormulaPresenceCode(value, value)), false);
        }
    }

    private string BindValue((int Start, int End) argument, List<LetDeclaration> declarations)
    {
        if (GeneratedLetOperand(argument) is not { } generated) { return Argument(argument); }
        declarations.AddRange(generated.Program.Declarations);
        return generated.Result;
    }

    private static bool IsFormulaPresenceReferenceAtom(Token token)
        => token.Area is not null || IsName(token.Text[0] == '\'' ? token.Text[(token.Text.LastIndexOf('!') + 1)..] : token.Text);

    private bool IsNamedFormulaPresenceIndexSource(MappedCall call)
    {
        if (call.WorksheetIndex != WorksheetIndexUse.FormulaStatus) { return false; }
        var (start, end) = Unwrap(call.Arguments[0]);
        return end == start + 1 && tokens[start].Area is null && IsFormulaPresenceReferenceAtom(tokens[start]);
    }

    private static string FormulaPresenceCode(string value, string reference)
        => $"{FormulaPresenceError}*(ISERROR({value})+ISNA({value}))+{TestFormulaPresence(reference)}";
}
