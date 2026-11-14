using System.Globalization;

namespace Lokad.OdsOox;

internal sealed class ReferencedValidationList(string name, string expression, string? basis, bool scoped) : ValidationListSource(name)
{
    public string Expression { get; } = expression;
    public string? Basis { get; } = basis;
    public bool Scoped { get; } = scoped;
}

internal sealed partial class SpreadsheetValidations
{
    private readonly List<ReferencedValidationList> references = [];

    private ValidationCondition? CompileSourceList(ReadOnlySpan<char> source, string? basis)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!source.EndsWith(")", StringComparison.Ordinal)) { return Unsupported(); }
        var body = source[..^1].Trim();
        var named = body.Length <= 255 && OpenFormula.IsName(body.ToString());
        string? expression; string? baseSheet = null;
        if (named)
        {
            if (!formulas.TryValidationBase(basis, out baseSheet)) { return null; }
            expression = body.ToString();
        }
        else
        {
            if (body.Length < 2 || body[0] != '[' || body[^1] != ']' || body[1..^1].IndexOfAny('[', ']') >= 0) { return Unsupported(); }
            Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
            expression = formulas.CompileValidationRange(body.ToString(), basis);
        }
        if (expression is null) { return null; }
        // Dotted native helper identities are outside the supported source name grammar.
        var name = "_OdsOox.ValidationRange" + (references.Count + 1).ToString(CultureInfo.InvariantCulture);
        Retain(name.Length + (long)expression.Length + (baseSheet?.Length ?? 0));
        var reference = new ReferencedValidationList(name, expression, baseSheet, named); references.Add(reference);
        return new("list", "between", null, null, reference);

        ValidationCondition? Unsupported()
        {
            context.Unsupported("Only literal choices, defined names and validation source areas are mapped; this list rule is omitted."); return null;
        }
    }

    public string ListFormula(ValidationListSource source)
    {
        if (source is not ReferencedValidationList { Scoped: true } reference) { return source.Name; }
        // ODF resolves the operand's name from the rule's base sheet, even when a
        // binding is on another sheet. A local alias retains that lookup namespace
        // without freezing the referenced name's caller-relative cell coordinates.
        var basis = reference.Basis ?? workbook.Names[0];
        return "'" + basis.Replace("'", "''", StringComparison.Ordinal) + "'!" + source.Name;
    }

    public IEnumerable<DefinedFormula> NameDefinitions(SheetNames workbook)
    {
        foreach (var list in lists)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!list.Used) { continue; }
            var sheet = "'" + workbook.Names[list.Sheet - 1].Replace("'", "''", StringComparison.Ordinal) + "'!$A$";
            yield return new(list.Name, null, sheet + list.FirstRow.ToString(CultureInfo.InvariantCulture) + ":$A$" + (list.FirstRow + list.Entries.Count - 1).ToString(CultureInfo.InvariantCulture));
        }
        foreach (var reference in references)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!reference.Used) { continue; }
            int? scope = null;
            if (reference.Scoped)
            {
                var basis = reference.Basis ?? workbook.Names[0];
                var index = workbook.IndexOfSheet(basis);
                if (index < 0) { context.Invalid("A validation's base worksheet does not exist."); }
                scope = index;
            }
            yield return new(reference.Name, scope, reference.Expression);
        }
    }
}

internal sealed partial class OpenFormula
{
    public string? TranslateValidationRange(string source, string? basis)
    {
        validationRange = true;
        try { return Translate(source, Namespace, 0, true, basis)?.Expression; }
        finally { validationRange = false; }
    }

    private bool SupportedValidationRange(ReferenceEnd first, ReferenceEnd last)
    {
        if (!string.Equals(first.Sheet, last.Sheet, StringComparison.OrdinalIgnoreCase))
        { context.Unsupported("A validation source spanning worksheets is outside the implemented list-source profile; this rule is omitted."); return false; }
        return true;
    }

    public bool TryValidationBase(string? source, out string? sheet)
    {
        sheet = null;
        if (source is null) { return true; }
        if (source.Length > 8192) { Limit("A validation base exceeds the native formula bound."); }
        var parsed = Endpoint(source);
        if (parsed is null) { return false; }
        if (parsed.Value.Shape != 0 || parsed.Value.Sheet is null)
        { context.Invalid("A validation base must identify one cell and its worksheet."); }
        sheet = parsed.Value.Sheet; sheets.Reference(sheet); return true;
    }
}
