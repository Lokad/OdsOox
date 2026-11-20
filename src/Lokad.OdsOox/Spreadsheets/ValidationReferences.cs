using System.Globalization;

namespace Lokad.OdsOox;

internal enum ValidationFormulaKind { ListReference, CellReference, ScalarExpression }

internal sealed class ReferencedValidationSource(string name, string? expression, string? basis, bool scoped, ValidationFormulaKind kind, bool? predicateAllowEmpty) : ValidationSource(name)
{
    public string? Expression { get; set; } = expression;
    public string? PendingExpression { get; set; }
    public string? Basis { get; } = basis;
    public bool Scoped { get; } = scoped;
    public ValidationFormulaKind Kind { get; } = kind;
    public bool? PredicateAllowEmpty { get; } = predicateAllowEmpty;
    public ReferencedValidationSource? Parent { get; set; }
    public bool UsesNumberCodePoints { get; set; }
}

internal sealed partial class SpreadsheetValidations
{
    private readonly List<ReferencedValidationSource> references = [];
    private bool referencesPrepared;
    public bool UsesNumberCodePoints => references.Any(reference => reference.Used && reference.UsesNumberCodePoints);

    private ValidationCondition? CompileSourceList(ReadOnlySpan<char> source, string? basis)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!source.EndsWith(")", StringComparison.Ordinal)) { return Unsupported(); }
        var body = source[..^1].Trim();
        var reference = CompileReference(body, basis, ValidationFormulaKind.ListReference);
        return reference is null ? null : new("list", "between", new ReferencedValidationOperand(reference), null);

        ValidationCondition? Unsupported()
        {
            context.Unsupported("Only literal choices, defined names and validation source areas are mapped; this list rule is omitted."); return null;
        }
    }

    private ReferencedValidationSource? CompileReference(ReadOnlySpan<char> body, string? basis, ValidationFormulaKind kind)
        => CompileReference(body, basis, kind, null);

    private ReferencedValidationSource? CompileReference(ReadOnlySpan<char> body, string? basis, ValidationFormulaKind kind, bool? predicateAllowEmpty)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var identifier = body.Length is > 0 and <= 255 && body[0] != '[' ? body.ToString() : null;
        var named = predicateAllowEmpty is null && identifier is not null && OpenFormula.IsName(identifier);
        string? expression; string? baseSheet = null; string? pending = null;
        if (named)
        {
            if (!formulas.TryValidationBase(basis, out baseSheet)) { return null; }
            expression = identifier;
        }
        else
        {
            var area = IsBracketedValidationReference(body);
            if (!area && kind != ValidationFormulaKind.ScalarExpression) { return Unsupported(); }
            if (area && kind == ValidationFormulaKind.ScalarExpression && predicateAllowEmpty is null) { kind = ValidationFormulaKind.CellReference; }
            Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
            if (basis is not null && kind != ValidationFormulaKind.ScalarExpression)
            { expression = formulas.CompileValidationFormula(body.ToString(), basis, kind, static _ => null)?.Expression; }
            else { pending = body.ToString(); expression = null; }
        }
        if (expression is null && pending is null) { return null; }
        // Dotted native helper identities are outside the supported source name grammar.
        var name = "_OdsOox.ValidationRange" + (references.Count + 1).ToString(CultureInfo.InvariantCulture);
        Retain(name.Length + (long)(expression?.Length ?? 0) + (pending?.Length ?? 0) + (baseSheet?.Length ?? 0));
        var reference = new ReferencedValidationSource(name, expression, baseSheet, named, kind, predicateAllowEmpty) { PendingExpression = pending }; references.Add(reference);
        if (basis is not null && pending is not null) { CompileExpression(reference, pending, basis); }
        return reference;

        ReferencedValidationSource? Unsupported()
        {
            context.Unsupported("This validation operand has no mapping. Lists require a name or internal area; dates require a literal at least 61 (1900-03-01), a current date/time bound, a name or a single cell. The rule is omitted."); return null;
        }
    }

    private static bool IsBracketedValidationReference(ReadOnlySpan<char> value)
        => value.Length >= 2 && value[0] == '[' && value[^1] == ']' && value[1..^1].IndexOfAny('[', ']') < 0;

    private static bool IsLocalValidationCell(ReadOnlySpan<char> value)
        => value.StartsWith("[.", StringComparison.Ordinal) && IsBracketedValidationReference(value)
            && value[2..^1].IndexOfAny(':', '#') < 0;

    private OpenFormula.LocalValidationOffset? ReadLocalValidationCell(ReadOnlySpan<char> value, string? basis)
    {
        Bound(value.Length, 8192, "A validation source reference exceeds the native formula bound.");
        return formulas.ReadLocalValidationOffset(value[1..^1].ToString(), basis);
    }

    private void CompileExpression(ReferencedValidationSource reference, string source, string basis)
    {
        var sourceLength = source.Length;
        if (reference.PredicateAllowEmpty is { } allowEmpty)
        {
            // Excel's IgnoreBlank can skip named scalar criteria even for nonblank
            // input. Encode both blank policies explicitly, with lazy IF evaluation.
            var predicate = "IFERROR(IF(" + source + ";TRUE();FALSE());FALSE())";
            var self = formulas.ValidationSelfReference(basis);
            if (self is null)
            { reference.PendingExpression = null; characters = checked(characters - sourceLength); return; }
            source = "IF(ISBLANK(" + self + ");" + (allowEmpty ? "TRUE()" : "FALSE()") + ";" + predicate + ")";
        }
        Dictionary<string, ReferencedValidationSource>? aliases = null;
        var compiled = formulas.CompileValidationFormula(source, basis, reference.Kind, identifier =>
        {
            // Keep name lookup at the rule's base without moving caller-relative
            // cell references to that sheet. A local alias also permits global fallback.
            aliases ??= new(StringComparer.OrdinalIgnoreCase);
            if (!aliases.TryGetValue(identifier, out var alias))
            {
                alias = CompileReference(identifier, basis, ValidationFormulaKind.CellReference);
                if (alias is null) { return null; }
                alias.Parent = reference;
                aliases.Add(identifier, alias);
            }
            return SourceFormula(alias);
        });
        var expression = compiled?.Expression;
        if (expression is not null) { Retain(expression.Length); }
        reference.UsesNumberCodePoints = compiled?.UsesNumberCodePoints == true;
        reference.Expression = expression; reference.PendingExpression = null;
        characters = checked(characters - sourceLength);
    }

    public void CompleteReferences()
    {
        if (referencesPrepared) { return; }
        referencesPrepared = true;
        if (!references.Any(n => n.PendingExpression is not null)) { return; }
        if (workbook.Names.Count == 0) { context.Invalid("A validation source requires a source worksheet."); }
        // ODF's omitted base is A1 on the first source sheet. Wait until that
        // identity is known, then use the ordinary reference compiler once.
        var basis = "$'" + workbook.Names[0].Replace("'", "''", StringComparison.Ordinal) + "'.$A$1";
        var sheet = context.Sheet; var cell = context.Cell;
        try
        {
            context.Sheet = null; context.Cell = null;
            for (var index = 0; index < references.Count; index++)
            {
                var reference = references[index];
                context.CancellationToken.ThrowIfCancellationRequested();
                if (reference.PendingExpression is not { } source) { continue; }
                CompileExpression(reference, source, basis);
            }
        }
        finally { context.Sheet = sheet; context.Cell = cell; }
    }

    public string OperandFormula(ValidationOperand operand, string caller)
        => operand switch
        {
            InlineValidationOperand inline => inline.Value,
            LocalValidationOperand local => local.Offset.Formula(caller),
            ClockValidationOperand clock => clock.Clock + clock.Operator + clock.Offset.Formula(caller),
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
            if (!reference.Used && reference.Parent?.Used != true) { continue; }
            var expression = reference.Expression;
            if (expression is null) { context.Invalid("A bound validation source was not compiled."); }
            int? scope = null;
            if (reference.Scoped)
            {
                var basis = reference.Basis ?? workbook.Names[0];
                var index = workbook.IndexOfSheet(basis);
                if (index < 0) { context.Invalid("A validation's base worksheet does not exist."); }
                scope = index;
                if (formulas.HasName(index, expression))
                { expression = "'" + basis.Replace("'", "''", StringComparison.Ordinal) + "'!" + expression; }
            }
            yield return new(reference.Name, scope, expression);
        }
    }
}

internal sealed partial class OpenFormula
{
    public CellFormula? TranslateValidationFormula(string source, string basis, ValidationFormulaKind kind, Func<string, string?> resolveName)
    {
        validationRange = true;
        validationScalar = kind != ValidationFormulaKind.ListReference;
        validationName = kind == ValidationFormulaKind.ScalarExpression ? resolveName : null;
        try
        {
            var expression = Translate(source, Namespace, 0, true, basis);
            if (expression is null) { return null; }
            var (start, end) = Unwrap((0, tokens.Count));
            if (validationName is not null && end == start + 1 && tokens[start].Text.StartsWith('"'))
            { return Unsupported("Standalone text validation bounds have no qualified numeric or time mapping."); }
            return expression;
        }
        finally { validationRange = false; validationScalar = false; validationName = null; }
    }

    private bool ReducesArea()
    {
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var function = frames[index].Mapped?.Name;
            if (function is "SUMPRODUCT" or "MULTINOMIAL") { return true; }
            if (function is Ifs or Switch or XLookup or XMatch || function is not null &&
                (IsBitwiseOperation(function) || IsMappedScalarFunction(function))) { break; }
        }
        var consumer = frames.FindLastIndex(static frame => frame.Function);
        return consumer >= 0 && (frames[consumer].Mapped is { } aggregate
            && (IsSequenceAggregate(aggregate.Name) || IsPairedStatistic(aggregate.Name) || IsStatisticDataArgument(aggregate)
                || IsCriteriaFunction(aggregate.Name)
                || aggregate.Name == "ISREF"
                || aggregate.Name == "INDEX" && aggregate.Arguments.Count == 0
                || aggregate.Name == "SUBTOTAL" && aggregate.Arguments.Count != 0
                || aggregate.Name == TextJoin && aggregate.Arguments.Count != 1 || aggregate.Name == Concat || IsExtendedLookupVector(aggregate))
            || tokens[frames[consumer].Opening].Text is "SUM(" or "AVERAGE(" or "MIN(" or "MAX(" or "COUNT(" or "COUNTA(" or "COUNTBLANK(" or "PRODUCT(" or "SUMSQ("
            or "ROWS(" or "COLUMNS(" or "MATCH(" or "VLOOKUP(" or "HLOOKUP(");
    }

    private bool SupportedValidationRange(ReferenceEnd first, ReferenceEnd last)
    {
        if (validationScalar && !ReducesArea() && (first.Shape != 0 || last.Shape != 0 || first.Column != last.Column || first.Row != last.Row))
        { context.Unsupported("A bracketed comparison operand must identify one cell; area operands require a qualified scalar expression."); return false; }
        if (!string.Equals(first.Sheet, last.Sheet, StringComparison.OrdinalIgnoreCase))
        { context.Unsupported("A validation reference spanning worksheets is outside the implemented profile; this rule is omitted."); return false; }
        return true;
    }

    public bool TryValidationBase(string? source, out string? sheet)
    {
        var valid = ReadValidationBase(source, out var parsed); sheet = parsed?.Sheet; return valid;
    }

    public LocalValidationOffset? ReadLocalValidationOffset(string source, string? basis, out string? baseSheet)
    {
        baseSheet = null;
        if (!ReadValidationBase(basis, out var origin) || Endpoint(source) is not { } endpoint) { return null; }
        baseSheet = origin?.Sheet;
        if (endpoint.Shape != 0) { return UnsupportedOffset(); }
        return new(endpoint.FixedRow ? endpoint.Row : endpoint.Row - (origin?.Row ?? 1),
            endpoint.FixedColumn ? endpoint.Column : endpoint.Column - (origin?.Column ?? 1), endpoint.FixedRow, endpoint.FixedColumn);

        LocalValidationOffset? UnsupportedOffset()
        { context.Unsupported("A local validation operand must identify one cell."); return null; }
    }

    public string? ValidationSelfReference(string basis)
        => ReadValidationBase(basis, out var parsed) ? "[." + (parsed?.Address.Replace("$", "", StringComparison.Ordinal) ?? "A1") + "]" : null;

    private bool ReadValidationBase(string? source, out ReferenceEnd? parsed)
    {
        parsed = null;
        if (source is null) { return true; }
        if (source.Length > 8192) { Limit("A validation base exceeds the native formula bound."); }
        parsed = Endpoint(source);
        if (parsed is null) { return false; }
        if (parsed.Value.Shape != 0 || parsed.Value.Sheet is null)
        { context.Invalid("A validation base must identify one cell and its worksheet."); }
        sheets.Reference(parsed.Value.Sheet); return true;
    }
}
