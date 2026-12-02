namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string AuthoredLet = "COM.MICROSOFT.LET";
    private const string AuthoredLetUnsupported = "Unsupported formula function: " + AuthoredLet + ".";
    private const string AuthoredLetParameterPrefix = "_xlpm.";

    private bool InAuthoredLet() => frames.Count > 1 && frames[1].Mapped?.Name == AuthoredLet;

    private static bool IsAuthoredLetParameter(string name)
        => name.StartsWith(AuthoredLetParameterPrefix, StringComparison.Ordinal)
            && IsName(name[AuthoredLetParameterPrefix.Length..]);

    private string? CompileAuthoredLetNumber(MappedCall call)
        => call.Arguments is [var input] && IsLiveAuthoredCell(input)
            ? CompileNativeScalar(call, 1, "N") : UnsupportedReference(AuthoredLetUnsupported);

    private string? CompileAuthoredLet(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (!remaining.TrimStart().IsEmpty || call.Arguments.Count is not (3 or 5))
        { return UnsupportedReference(AuthoredLetUnsupported); }

        var scope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var readsCell = false;
        for (var index = 0; index < call.Arguments.Count - 1; index += 2)
        {
            var (first, last) = call.Arguments[index];
            if (last != first + 1 || !IsAuthoredLetParameter(tokens[first].Text))
            { return UnsupportedReference(AuthoredLetUnsupported); }

            var value = call.Arguments[index + 1];
            var (start, end) = Unwrap(value);
            // The N call was validated with its original scalar reference token.
            if (end == start + 1 && tokens[start].Text.StartsWith("N(", StringComparison.Ordinal)) { readsCell = true; }
            else if (!NumericExpression(value)) { return UnsupportedReference(AuthoredLetUnsupported); }

            if (!scope.Add(tokens[first].Text)) { return UnsupportedReference(AuthoredLetUnsupported); }
        }

        return readsCell && NumericExpression(call.Arguments[^1])
            ? NativeCall("_xlfn.LET", call.Arguments.Select(Argument))
            : UnsupportedReference(AuthoredLetUnsupported);

        bool NumericExpression((int Start, int End) argument)
        {
            if (argument.Start == argument.End) { return false; }
            for (var index = argument.Start; index < argument.End; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Before || token.After || !token.NumericLiteral && !scope.Contains(token.Text)
                    && token.Text is not ("+" or "-" or "*" or "/" or "(" or ")"))
                { return false; }
            }
            return true;
        }
    }
}
