using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    // This character cannot occur in the authored XML. Resolve every marker
    // after composition, when the enclosing LET and its available space are known.
    private const char ExactZTestMarker = '\u0001';
    private readonly List<ExactZTestSite> exactZTests = [];

    private sealed record ExactZTestSite(string ScaledStatistic, string Eligibility, string Count,
        string Mean, string Deviation, string[] Samples, string? RepeatableCall);

    private readonly record struct FormulaGroup(int Opening, int Argument, int PreviousArgument, int Separators, bool Let);
    private readonly record struct ExactZTestLocation(int Scope, int Binding, int Argument, int Separators);

    private string DeferExactZTest(ExactZTestSite site)
    {
        var marker = ExactZTestMarker + Dimension(exactZTests.Count) + ExactZTestMarker;
        exactZTests.Add(site);
        // Keep the size of the scaled calculation visible to the ordinary
        // composition and length checks.
        return marker.PadRight(site.ScaledStatistic.Length);
    }

    private ExactZTestSite ReadExactZTest(string expression, ref int position)
    {
        var end = expression.IndexOf(ExactZTestMarker, position + 1);
        var index = int.Parse(expression.AsSpan(position + 1, end - position - 1), CultureInfo.InvariantCulture);
        var site = exactZTests[index];
        position += Math.Max(end - position + 1, site.ScaledStatistic.Length);
        return site;
    }

    private string ApplyExactZTests(string expression)
    {
        Dictionary<(int Scope, string Key), string>? shared = null;
        var position = 0;
        while ((position = expression.IndexOf(ExactZTestMarker, position)) >= 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var end = position;
            var site = ReadExactZTest(expression, ref end);
            var replacement = site.ScaledStatistic;
            if (FindExactZTestLocation(expression, position) is { } location)
            {
                var completeBinding = location.Argument == position && expression.AsSpan(end).StartsWith(",");
                var key = completeBinding ? site.RepeatableCall : null;
                if (key is not null && shared?.TryGetValue((location.Scope, key), out var existing) == true)
                { replacement = existing; }
                else
                {
                    var solver = new LetScope("", nested: false, NextAvailableName());
                    var enabled = solver.Bind("exactSum", site.Eligibility);
                    var exact = BindExactZTestStatistic(solver, site.Samples, site.Count, site.Mean, site.Deviation, enabled);
                    if (location.Separators + solver.Count * 2 <= MaxLetBindings * 2)
                    {
                        var wrapped = solver.Finish("0", logical: false, out _);
                        var declarations = wrapped.AsSpan(LetOpen.Length, wrapped.Length - LetOpen.Length - 2);
                        var statistic = $"IF({enabled},{exact},{replacement})";
                        var prefix = string.Concat(expression.AsSpan(0, location.Binding), declarations,
                            expression.AsSpan(location.Binding, position - location.Binding));
                        var expanded = string.Concat(prefix, statistic, expression.AsSpan(end));
                        if (expanded.Length <= MaxFormulaLength && FitsNesting(expanded, 0))
                        {
                            if (key is not null)
                            {
                                var name = expression[location.Binding..(location.Argument - 1)];
                                (shared ??= []).Add((location.Scope, key), name);
                            }
                            expression = expanded;
                            position += declarations.Length + statistic.Length;
                            continue;
                        }
                    }
                }
            }
            expression = string.Concat(expression.AsSpan(0, position), replacement, expression.AsSpan(end));
            position += replacement.Length;
        }
        return expression;

        Func<string> NextAvailableName()
        {
            // This scope can contain compacted names that differ from the
            // compiler's original allocation.
            var index = 0;
            return () =>
            {
                while (true)
                {
                    var name = index < CompactVariableBalanceLetters.Length
                        ? LetParameterPrefix + CompactVariableBalanceLetters[index] : VariableBalanceBinding(index);
                    index++;
                    if (!expression.Contains(name, StringComparison.OrdinalIgnoreCase)) { return name; }
                }
            };
        }
    }

    private ExactZTestLocation? FindExactZTestLocation(string expression, int marker)
    {
        List<FormulaGroup> groups = [];
        var scope = -1;
        var binding = -1;
        var argument = -1;
        var array = false;
        for (var index = 0; index < expression.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (index == marker)
            {
                var nearest = groups.FindLastIndex(static group => group.Let);
                if (nearest < 0 || (groups[nearest].Separators & 1) == 0) { return null; }
                scope = groups[nearest].Opening;
                binding = groups[nearest].PreviousArgument;
                argument = groups[nearest].Argument;
                if (!expression.AsSpan(binding).StartsWith(LetParameterPrefix, StringComparison.Ordinal)) { return null; }
            }

            var c = expression[index];
            if (c is '"' or '\'')
            {
                SkipQuoted(expression, ref index);
                continue;
            }
            if (c == '{') { array = true; }
            else if (c == '}') { array = false; }
            else if (!array)
            {
                if (c == '(')
                {
                    var let = index >= LetOpen.Length - 1 && expression.AsSpan(index - LetOpen.Length + 1, LetOpen.Length).SequenceEqual(LetOpen);
                    groups.Add(new(index, index + 1, -1, 0, let));
                }
                else if (c == ',' && groups.Count > 0)
                {
                    var group = groups[^1];
                    groups[^1] = group with { Argument = index + 1, PreviousArgument = group.Argument, Separators = group.Separators + 1 };
                }
                else if (c == ')' && groups.Count > 0)
                {
                    var group = groups[^1];
                    if (group.Opening == scope) { return new(scope, binding, argument, group.Separators); }
                    groups.RemoveAt(groups.Count - 1);
                }
            }
            index++;
        }
        return null;
    }

    private string? RepeatableZTestCall(MappedCall call)
    {
        // Only reuse calls whose arguments are direct references or numbers.
        // Composed expressions can read or calculate a new value on each use.
        foreach (var argument in call.Arguments)
        {
            var (start, end) = Unwrap(argument);
            if (end != start + 1 || tokens[start] is not ({ Area: not null } or { NumericLiteral: true })) { return null; }
        }
        return string.Join(';', call.Arguments.Select(Argument));
    }
}
