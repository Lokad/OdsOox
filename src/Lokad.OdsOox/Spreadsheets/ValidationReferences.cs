using System.Globalization;

namespace Lokad.OdsOox;

internal sealed class ReferencedValidationSource(string name, string? expression, string? basis, bool scoped, bool scalar) : ValidationSource(name)
{
    public string? Expression { get; set; } = expression;
    public string? PendingArea { get; set; }
    public string? Basis { get; } = basis;
    public bool Scoped { get; } = scoped;
    public bool Scalar { get; } = scalar;
}

internal sealed partial class SpreadsheetValidations
{
    private readonly List<ReferencedValidationSource> references = [];
    private bool referencesPrepared;

    private ValidationCondition? CompileSourceList(ReadOnlySpan<char> source, string? basis)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!source.EndsWith(")", StringComparison.Ordinal)) { return Unsupported(); }
        var body = source[..^1].Trim();
        var reference = CompileReference(body, basis, false);
        return reference is null ? null : new("list", "between", new ReferencedValidationOperand(reference), null);

        ValidationCondition? Unsupported()
        {
            context.Unsupported("Only literal choices, defined names and validation source areas are mapped; this list rule is omitted."); return null;
        }
    }

    private ReferencedValidationSource? CompileReference(ReadOnlySpan<char> body, string? basis, bool scalar)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var identifier = body.Length is > 0 and <= 255 && body[0] != '[' ? body.ToString() : null;
        var named = identifier is not null && OpenFormula.IsName(identifier);
        string? expression; string? baseSheet = null; string? pending = null;
        if (named)
        {
            if (!formulas.TryValidationBase(basis, out baseSheet)) { return null; }
            expression = identifier;
        }
        else
        {
            if (body.Length < 2 || body[0] != '[' || body[^1] != ']' || body[1..^1].IndexOfAny('[', ']') >= 0) { return Unsupported(); }
            Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
            if (basis is null) { pending = body.ToString(); expression = null; }
            else { expression = formulas.CompileValidationRange(body.ToString(), basis, scalar); }
        }
        if (expression is null && pending is null) { return null; }
        // Dotted native helper identities are outside the supported source name grammar.
        var name = "_OdsOox.ValidationRange" + (references.Count + 1).ToString(CultureInfo.InvariantCulture);
        Retain(name.Length + (long)(expression?.Length ?? 0) + (pending?.Length ?? 0) + (baseSheet?.Length ?? 0));
        var reference = new ReferencedValidationSource(name, expression, baseSheet, named, scalar) { PendingArea = pending }; references.Add(reference);
        return reference;

        ReferencedValidationSource? Unsupported()
        {
            context.Unsupported("Only mapped literals, defined names and bracketed internal validation references are supported. Literal date bounds must be at least 61 (1900-03-01); this rule is omitted."); return null;
        }
    }

    public void CompleteReferences()
    {
        if (referencesPrepared) { return; }
        referencesPrepared = true;
        if (!references.Any(n => n.PendingArea is not null)) { return; }
        if (workbook.Names.Count == 0) { context.Invalid("A validation source requires a source worksheet."); }
        // ODF's omitted base is A1 on the first source sheet. Wait until that
        // identity is known, then use the ordinary reference compiler once.
        var basis = "$'" + workbook.Names[0].Replace("'", "''", StringComparison.Ordinal) + "'.$A$1";
        var sheet = context.Sheet; var cell = context.Cell;
        try
        {
            context.Sheet = null; context.Cell = null;
            foreach (var reference in references)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (reference.PendingArea is not { } area) { continue; }
                var expression = formulas.CompileValidationRange(area, basis, reference.Scalar);
                if (expression is not null) { Retain(expression.Length); }
                reference.Expression = expression; reference.PendingArea = null;
                // The compiled copy is admitted before releasing its authored area.
                characters = checked(characters - area.Length);
            }
        }
        finally { context.Sheet = sheet; context.Cell = cell; }
    }

    public string OperandFormula(ValidationOperand operand)
        => operand switch
        {
            LiteralValidationOperand literal => literal.Value,
            ReferencedValidationOperand reference => SourceFormula(reference.Source),
            _ => throw new InvalidOperationException("Unknown validation operand.")
        };

    private string SourceFormula(ValidationSource source)
    {
        if (source is not ReferencedValidationSource { Scoped: true } reference) { return source.Name; }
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
            var expression = reference.Expression;
            if (expression is null) { context.Invalid("A bound validation source was not compiled."); }
            int? scope = null;
            if (reference.Scoped)
            {
                var basis = reference.Basis ?? workbook.Names[0];
                var index = workbook.IndexOfSheet(basis);
                if (index < 0) { context.Invalid("A validation's base worksheet does not exist."); }
                scope = index;
            }
            yield return new(reference.Name, scope, expression);
        }
    }
}

internal sealed partial class OpenFormula
{
    public string? TranslateValidationRange(string source, string basis, bool scalar)
    {
        validationRange = true;
        validationScalar = scalar;
        try { return Translate(source, Namespace, 0, true, basis)?.Expression; }
        finally { validationRange = false; validationScalar = false; }
    }

    private bool SupportedValidationRange(ReferenceEnd first, ReferenceEnd last)
    {
        if (validationScalar && (first.Shape != 0 || last.Shape != 0 || first.Column != last.Column || first.Row != last.Row))
        { context.Unsupported("A bracketed comparison operand must identify one cell; area operands require a qualified scalar expression."); return false; }
        if (!string.Equals(first.Sheet, last.Sheet, StringComparison.OrdinalIgnoreCase))
        { context.Unsupported("A validation reference spanning worksheets is outside the implemented profile; this rule is omitted."); return false; }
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
