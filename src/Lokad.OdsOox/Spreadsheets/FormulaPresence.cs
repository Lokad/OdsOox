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
            if (function is "IFERROR(" or "IFNA(" || function == "IF(" && frame.Separators > 0) { continue; }
            return false;
        }
        return false;
    }

    private FormulaPresenceStatus? CompileConditionalPresence(MappedCall call)
    {
        var branch = call.Name == "IF";
        if (call.Arguments.Count != (branch ? 3 : 2) || call.Arguments.Exists(static arg => arg.Start == arg.End))
        { return null; }

        var binding = NextVariableBalanceBinding();
        var second = ReadStatus(call.Arguments[1]);
        List<LetDeclaration> declarations = [];
        if (branch)
        {
            var third = ReadStatus(call.Arguments[2]);
            declarations.Add(new(binding, $"IF({Argument(call.Arguments[0])},1,0)"));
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

        FormulaPresenceStatus ReadStatus((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start].PresenceStatus is { } selectionStatus) { return selectionStatus; }

            var operand = TokenText((start, end));
            // A direct cell can be inspected without moving its reference through
            // a guarded LET binding, which Calc evaluates as a value.
            if (end == start + 1 && IsFormulaPresenceReferenceAtom(tokens[start]))
            { return new(new([], FormulaPresenceCode(operand, operand)), false); }

            var value = NextVariableBalanceBinding();
            return new(new([new(value, operand)], FormulaPresenceCode(value, value)), false);
        }
    }

    private static bool IsFormulaPresenceReferenceAtom(Token token)
        => token.Area is not null || IsName(token.Text[0] == '\'' ? token.Text[(token.Text.LastIndexOf('!') + 1)..] : token.Text);

    private static string FormulaPresenceCode(string value, string reference)
        => $"{FormulaPresenceError}*(ISERROR({value})+ISNA({value}))+{TestFormulaPresence(reference)}";
}
