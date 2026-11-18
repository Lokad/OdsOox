using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string LetOpen = "_xlfn.LET(";
    private readonly record struct LetLayout(int Count, int ResultStart);

    private CalendarLet CalendarScope(MappedCall call, string name)
    {
        // Nested scopes can be joined later. The parser's invocation order is
        // unique even when earlier mapped tokens collapse, and ignores trivia.
        var suffix = frames.Any(frame => frame.Mapped?.Name is "DATE" or "EDATE" or "EOMONTH")
            ? call.Sequence.ToString(CultureInfo.InvariantCulture) + "." : "";
        return new("_xlpm.OdsOox." + name + "." + suffix);
    }

    private void BindCalendarOperand(CalendarLet scope, string name, (int Start, int End) argument)
    {
        var (first, last, negative) = UnwrapSignedOperand(argument);
        // A complete generated operand is evaluated by this binding anyway.
        // Never pull a call out of a larger expression or a conditional branch.
        if (last == first + 1 && tokens[first] is { Let.Count: > 0 } token)
        { scope.Bind(name, token.Text, token.Let, negative); }
        else { scope.Bind(name, Argument(argument)); }
    }

    private (int First, int Last, bool Negative) UnwrapSignedOperand((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        var negative = false;
        while (first < last && tokens[first].Text is "+" or "-")
        {
            negative ^= tokens[first].Text == "-";
            (first, last) = Unwrap((first + 1, last));
        }
        return (first, last, negative);
    }

    private sealed class CalendarLet(string prefix)
    {
        private const int MaxBindings = 126;
        private readonly List<Binding> bindings = [];
        public string Prefix { get; } = prefix;

        public void Bind(string name, string expression) => Bind(name, expression, default, false);
        public void Bind(string name, string expression, LetLayout nested, bool negative)
            => bindings.Add(new(name, expression, nested, negative));

        public string Finish(MappedCall call, string result)
        {
            var output = new StringBuilder(LetOpen);
            var count = bindings.Count;
            foreach (var binding in bindings)
            {
                var expression = binding.Expression.AsSpan();
                var nested = binding.Nested;
                if (nested.Count > 0 && nested.Count <= MaxBindings - count)
                {
                    // The compiler recorded these slices. No authored formula or
                    // quoted content takes part in a name rewrite or second parse.
                    output.Append(expression[LetOpen.Length..nested.ResultStart]);
                    expression = expression[nested.ResultStart..^1];
                    count += nested.Count;
                }
                output.Append(Prefix).Append(binding.Name).Append(',');
                if (binding.Negative) { output.Append("-(").Append(expression).Append(')'); }
                else { output.Append(expression); }
                output.Append(',');
            }
            call.Let = new(count, output.Length);
            return output.Append(result).Append(')').ToString();
        }

        private readonly record struct Binding(string Name, string Expression, LetLayout Nested, bool Negative);
    }
}
