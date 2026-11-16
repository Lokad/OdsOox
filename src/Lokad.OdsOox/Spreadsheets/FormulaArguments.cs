using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record FormulaArea(ReferenceEnd First, ReferenceEnd Last);
    private sealed class MappedCall(string name, int opening)
    {
        public string Name { get; } = name;
        public int Opening { get; } = opening;
        public List<(int Start, int End)> Arguments { get; } = [];
    }

    private (string Text, FormulaArea Area)? StaticArea((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1 || tokens[start].Area is not { } area)
        { Unsupported("Matching functions currently require one explicit static worksheet reference per range argument."); return null; }
        var first = area.First.Sheet ?? context.Sheet;
        var last = area.Last.Sheet ?? first;
        if (!string.Equals(first, last, StringComparison.OrdinalIgnoreCase))
        { Unsupported("Matching functions do not support three-dimensional worksheet ranges."); return null; }
        return (tokens[start].Text, area);
    }

    private string? RegexLiteral(string source)
    {
        const string operators = "\\.^$|?*+()[]{}";
        var result = new StringBuilder(source.Length);
        for (var index = 0; index < source.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var value = source[index];
            if (value == '\\')
            {
                if (++index == source.Length || !operators.Contains(source[index]))
                { return UnsupportedReference("This criterion uses a regular-expression escape without a literal mapping."); }
                result.Append(source[index]);
            }
            else if (operators.Contains(value))
            { return UnsupportedReference("This criterion uses a regular-expression operator without a literal mapping."); }
            else { result.Append(value); }
        }
        return result.ToString();
    }

    private static bool FiniteNumber(string source)
        => TryFiniteNumber(source, out _);

    private static bool TryFiniteNumber(string source, out double number)
        => double.TryParse(source, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private (int Start, int End) Unwrap((int Start, int End) argument)
    {
        var (start, end) = argument;
        while (end - start >= 2 && tokens[start].Text == "(" && tokens[end - 1].Text == ")") { start++; end--; }
        return (start, end);
    }

    private void ReplaceMapped(int opening, string expression)
    {
        for (var index = opening; index < tokens.Count; index++)
        { characters -= tokens[index].Text.Length + (tokens[index].Before ? 1 : 0) + (tokens[index].After ? 1 : 0); }
        tokens.RemoveRange(opening, tokens.Count - opening);
        Add(expression);
    }

    private string Argument((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        var output = new StringBuilder();
        for (var index = start; index < end; index++) { AppendToken(output, tokens[index]); }
        return output.ToString();
    }

    private static void AppendToken(StringBuilder output, Token token)
    {
        if (token.Before) { output.Append('('); }
        output.Append(token.Text);
        if (token.After) { output.Append(')'); }
    }

    private string CompileTime(MappedCall call)
    {
        var (hours, minutes, seconds) = ThreeArguments(call);
        // ODF TIME is a duration, including fractional/negative and multiple-day fields.
        // Divide first to avoid overflow from finite inputs multiplied into seconds.
        return "((" + hours + ")/24+(" + minutes + ")/1440+(" + seconds + ")/86400)";
    }

    private (string First, string Second, string Third) ThreeArguments(MappedCall call)
    {
        if (call.Arguments.Count != 3 || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        return (Argument(call.Arguments[0]), Argument(call.Arguments[1]), Argument(call.Arguments[2]));
    }

    private static string NumericPredicate(string range, string value, string comparison)
        => "IFERROR(((ISNUMBER(" + range + ")+ISLOGICAL(" + range + "))>0)*(" + range + "*1" + comparison + "(" + value + ")),0)";

    private static string TextPredicate(string range, string value)
    {
        var quoted = "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return "IFERROR(ISTEXT(" + range + ")*(" + range + "=" + quoted + "),0)";
    }
}
