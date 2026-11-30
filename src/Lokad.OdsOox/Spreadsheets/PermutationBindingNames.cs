using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string LetParameterPrefix = "_xlpm.";
    private const string CompactPermutationBindingPrefix = "_xlpm.y";
    // C and R are reserved. J, U and W name factors, and P is used by SUMPRODUCT.
    private const string CompactPermutationLetters = "abdefghiklmnoqstvxyz";

    private LetProgram CompactPermutationBindings(LetProgram program)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var declaration in program.Declarations)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (IsLongPermutationBinding(declaration.Name) && !names.ContainsKey(declaration.Name))
            { names.Add(declaration.Name, NextCompactPermutationBinding()); }
        }
        return RenameLetBindings(program, names);
    }

    private LetProgram RenameLetBindings(LetProgram program, Dictionary<string, string> names)
    {
        var declarations = program.Declarations.Select(declaration => new LetDeclaration(
            names.GetValueOrDefault(declaration.Name, declaration.Name), Rewrite(declaration.Value))).ToArray();
        return new(declarations, Rewrite(program.Result))
        {
            ArrayEagerError = program.ArrayEagerError is { } eager ? Rewrite(eager) : null
        };

        string Rewrite(string expression)
        {
            // Authored identifiers cannot contain a dot. Generated parameters are
            // distinct from worksheet names and literal text inside XLSX quotes.
            StringBuilder? output = null;
            var copied = 0;
            var lookup = names.GetAlternateLookup<ReadOnlySpan<char>>();
            for (var index = 0; index < expression.Length;)
            {
                if (expression[index] == ExactZTestMarker)
                {
                    var startMarker = index;
                    var site = ReadExactZTest(expression, ref index);
                    output ??= new StringBuilder(expression.Length);
                    output.Append(expression.AsSpan(copied, startMarker - copied)).Append(DeferExactZTest(site with
                    {
                        ScaledStatistic = Rewrite(site.ScaledStatistic),
                        Eligibility = Rewrite(site.Eligibility),
                        Count = Rewrite(site.Count),
                        Mean = Rewrite(site.Mean),
                        Deviation = Rewrite(site.Deviation),
                        Samples = site.Samples.Select(Rewrite).ToArray()
                    }));
                    copied = index;
                    continue;
                }
                if (expression[index] is '"' or '\'')
                {
                    SkipQuoted(expression, ref index);
                    continue;
                }
                if (!IdentifierCharacter(expression[index])) { index++; continue; }
                var start = index++;
                while (index < expression.Length && IdentifierCharacter(expression[index])) { index++; }
                var identifier = expression.AsSpan(start, index - start);
                if (!identifier.StartsWith(LetParameterPrefix, StringComparison.Ordinal) || !lookup.TryGetValue(identifier, out var alias))
                { continue; }
                output ??= new StringBuilder(expression.Length);
                output.Append(expression.AsSpan(copied, start - copied)).Append(alias);
                copied = index;
            }
            return output?.Append(expression.AsSpan(copied)).ToString() ?? expression;
        }
    }

    private string NextCompactPermutationBinding()
    {
        var index = compactPermutationBindings++;
        if (index < CompactPermutationLetters.Length) { return LetParameterPrefix + CompactPermutationLetters[index]; }
        index -= CompactPermutationLetters.Length;
        return index < 26 ? CompactPermutationBindingPrefix + (char)('a' + index)
            : CompactPermutationBindingPrefix + "_" + index.ToString(CultureInfo.InvariantCulture);
    }

    private static bool IsLongPermutationBinding(string name)
        => name.Length > PermutationProductBindingPrefix.Length
            && (name.StartsWith(PermutationProductBindingPrefix, StringComparison.Ordinal)
                || name.StartsWith(ExtraPermutationProductBindingPrefix, StringComparison.Ordinal));

    private static bool IsCompactPermutationBinding(string name)
        => name.StartsWith(CompactPermutationBindingPrefix, StringComparison.Ordinal)
            || (name.Length == LetParameterPrefix.Length + 1 && name.StartsWith(LetParameterPrefix, StringComparison.Ordinal)
                && CompactPermutationLetters.Contains(name[^1]));
}
