using System.Globalization;

namespace Lokad.OdsOox;

internal enum ValidationFormulaKind { ListReference, CellReference, ScalarExpression, DateExpression }
internal readonly record struct ValidationListRange(string? Sheet, OpenFormula.LocalValidationOffset First, OpenFormula.LocalValidationOffset Last)
{
    public string? Address(string sheet, ValidationRange binding)
    {
        var first = Endpoint(First);
        var last = First == Last ? first : Endpoint(Last);
        if (first is null || last is null) { return null; }
        var wholeAxis = First.FixedRow && First.Row == 0 || First.FixedColumn && First.Column == 0;
        var prefix = Sheet is not null && !string.Equals(Sheet, sheet, StringComparison.OrdinalIgnoreCase) ? OpenFormula.QuoteSheet(Sheet) + "!" : "";
        return prefix + (First == Last && !wholeAxis ? first : first + ":" + last);

        string? Endpoint(OpenFormula.LocalValidationOffset offset)
        {
            var row = offset.FixedRow ? offset.Row : binding.FirstRow + offset.Row;
            var column = offset.FixedColumn ? offset.Column : binding.FirstColumn + offset.Column;
            // A local A1 area can wrap at the grid edge when Excel rebases the rule.
            // Retain the guarded name if any cell in the binding could hit that edge.
            if (!offset.FixedRow && (row < 1 || binding.LastRow + offset.Row > 1_048_576)
                || !offset.FixedColumn && (column < 1 || binding.LastColumn + offset.Column > 16_384)) { return null; }
            var columnText = column == 0 ? "" : (offset.FixedColumn ? "$" : "") + XlsxWriter.ColumnName(column);
            var rowText = row == 0 ? "" : (offset.FixedRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
            return columnText + rowText;
        }
    }
}
internal readonly record struct CompiledValidationFormula(string Expression, bool UsesNumberCodePoints,
    WorksheetFormulaFeatures WorksheetFeatures, ValidationListRange? ListRange);

internal sealed class ReferencedValidationSource(string name, string? expression, string? basis, bool scoped, ValidationFormulaKind kind, bool? predicateAllowEmpty) : ValidationSource(name)
{
    public string? Expression { get; set; } = expression;
    public string? PendingExpression { get; set; }
    public ValidationListRange? ListRange { get; set; }
    public string? Basis { get; } = basis;
    public bool Scoped { get; } = scoped;
    public ValidationFormulaKind Kind { get; } = kind;
    public bool? PredicateAllowEmpty { get; } = predicateAllowEmpty;
    public ReferencedValidationSource? Parent { get; set; }
    public bool UsesNumberCodePoints { get; set; }
    public WorksheetFormulaFeatures WorksheetFeatures { get; set; }
}

internal sealed partial class SpreadsheetValidations
{
    private readonly List<ReferencedValidationSource> references = [];
    private bool referencesPrepared;
    public bool UsesNumberCodePoints => references.Any(reference => reference.Used && reference.UsesNumberCodePoints);
    public WorksheetFormulaFeatures WorksheetFeatures
    {
        get
        {
            var features = WorksheetFormulaFeatures.None;
            foreach (var reference in references)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (reference.Used) { features |= reference.WorksheetFeatures; }
            }
            return features;
        }
    }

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
        ValidationListRange? listRange = null;
        if (named)
        {
            if (!formulas.TryValidationBase(basis, out baseSheet)) { return null; }
            expression = identifier;
        }
        else
        {
            var area = IsBracketedValidationReference(body);
            if (!area && !IsValidationExpression(kind)) { return Unsupported(); }
            if (area && kind == ValidationFormulaKind.ScalarExpression && predicateAllowEmpty is null) { kind = ValidationFormulaKind.CellReference; }
            Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
            if (basis is not null && !IsValidationExpression(kind))
            {
                var compiled = formulas.CompileValidationFormula(body.ToString(), basis, kind, static _ => null);
                expression = compiled?.Expression;
                listRange = compiled?.ListRange;
            }
            else { pending = body.ToString(); expression = null; }
        }
        if (expression is null && pending is null) { return null; }
        // Dotted native helper identities are outside the supported source name grammar.
        var name = "_OdsOox.ValidationRange" + (references.Count + 1).ToString(CultureInfo.InvariantCulture);
        Retain(name.Length + (long)(expression?.Length ?? 0) + (pending?.Length ?? 0) + (baseSheet?.Length ?? 0) + (listRange?.Sheet?.Length ?? 0));
        var reference = new ReferencedValidationSource(name, expression, baseSheet, named, kind, predicateAllowEmpty)
        { PendingExpression = pending, ListRange = listRange };
        references.Add(reference);
        if (basis is not null && pending is not null) { CompileExpression(reference, pending, basis); }
        return reference;

        ReferencedValidationSource? Unsupported()
        {
            context.Unsupported("This validation operand has no mapping. Lists require a name or internal area. Date bounds accept literals starting at 61 (1900-03-01), single cells, names and supported scalar expressions. The rule is omitted."); return null;
        }
    }

    internal static bool IsValidationExpression(ValidationFormulaKind kind)
        => kind is ValidationFormulaKind.ScalarExpression or ValidationFormulaKind.DateExpression;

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
        if (expression is not null) { Retain(expression.Length + (compiled?.ListRange?.Sheet?.Length ?? 0)); }
        reference.UsesNumberCodePoints = compiled?.UsesNumberCodePoints == true;
        reference.WorksheetFeatures = compiled?.WorksheetFeatures ?? WorksheetFormulaFeatures.None;
        reference.ListRange = compiled?.ListRange;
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

    public string OperandFormula(ValidationOperand operand, string caller, string sheet, ValidationRange binding)
        => operand switch
        {
            InlineValidationOperand inline => inline.Value,
            LocalValidationOperand local => local.Offset.Formula(caller),
            ClockValidationOperand clock => clock.Clock + clock.Operator + clock.Offset.Formula(caller),
            ReferencedValidationOperand reference => BoundSourceFormula(reference.Source, sheet, binding),
            _ => throw new InvalidOperationException("Unknown validation operand.")
        };

    public static bool IsComputedDateInterval(ValidationCondition condition)
        => condition.Type == "date" && condition.Second is not null && (Computed(condition.First) || Computed(condition.Second));

    private static bool Computed(ValidationOperand? operand)
        => operand is ReferencedValidationOperand { Source: ReferencedValidationSource { Kind: ValidationFormulaKind.DateExpression, Scoped: false } };

    public string DateIntervalFormula(ValidationCondition condition, string caller, string sheet, ValidationRange binding)
    {
        // Calc sorts the bounds. MEDIAN tests the inclusive interval with each bound evaluated once.
        var operation = condition.Operator == "between" ? "=" : "<>";
        var inRange = "MEDIAN(" + caller + "," + NumericBound(condition.First!) + "," + NumericBound(condition.Second!) + ")" + operation + caller;
        var blank = binding.Rule.AllowEmpty ? "ISBLANK(" + caller + ")" : "FALSE()";
        var formula = "IF(ISNUMBER(" + caller + "),IFERROR(" + inRange + ",FALSE())," + blank + ")";
        Bound(formula.Length, 255, "A computed date interval exceeds the native validation formula bound.");
        return formula;

        string NumericBound(ValidationOperand operand)
        {
            var expression = operand switch
            {
                LocalValidationOperand local => Indirect(local.Offset),
                ClockValidationOperand clock => clock.Clock + clock.Operator + Indirect(clock.Offset),
                _ => OperandFormula(operand, caller, sheet, binding)
            };
            return "(" + expression + ")*1";
        }

        static string Indirect(OpenFormula.LocalValidationOffset offset) => "INDIRECT(\"" + offset.R1C1() + "\",FALSE())";
    }

    private string BoundSourceFormula(ValidationSource source, string sheet, ValidationRange binding)
    {
        if (source is ReferencedValidationSource { ListRange: { } list } && list.Address(sheet, binding) is { } address)
        { return address; }
        source.Used = true;
        return SourceFormula(source);
    }

    private string SourceFormula(ValidationSource source)
    {
        if (source is not ReferencedValidationSource { Scoped: true } reference) { return source.Name; }
        // ODF resolves the operand's name from the rule's base sheet, even when a
        // binding is on another sheet. A local alias retains that lookup namespace
        // without freezing the referenced name's caller-relative cell coordinates.
        var basis = reference.Basis ?? workbook.Names[0];
        return OpenFormula.QuoteSheet(basis) + "!" + source.Name;
    }

    public IEnumerable<DefinedFormula> NameDefinitions(SheetNames workbook)
    {
        foreach (var list in lists)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!list.Used) { continue; }
            var sheet = OpenFormula.QuoteSheet(workbook.Names[list.Sheet - 1]) + "!$A$";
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
                { expression = OpenFormula.QuoteSheet(basis) + "!" + expression; }
            }
            yield return new(reference.Name, scope, expression);
        }
    }
}

internal sealed partial class OpenFormula
{
    private bool validationDateExpression;

    public CompiledValidationFormula? TranslateValidationFormula(string source, string basis, ValidationFormulaKind kind, Func<string, string?> resolveName)
    {
        if (kind == ValidationFormulaKind.DateExpression && !DateCalendarSupported)
        {
            context.Unsupported("Date validation expressions require supported date calculation settings; the rule is omitted.");
            return null;
        }
        validationRange = true;
        validationScalar = kind != ValidationFormulaKind.ListReference;
        validationDateExpression = kind == ValidationFormulaKind.DateExpression;
        validationName = SpreadsheetValidations.IsValidationExpression(kind) ? resolveName : null;
        try
        {
            if (Translate(source, Namespace, 0, true, basis, authoredArray: false) is not { } expression) { return null; }
            var (start, end) = Unwrap((0, tokens.Count));
            if (validationName is not null && end == start + 1 && tokens[start].Text.StartsWith('"'))
            {
                context.Unsupported("Standalone text validation bounds have no qualified numeric or time mapping.");
                return null;
            }
            var list = kind == ValidationFormulaKind.ListReference && end == start + 1 ? ListRange(tokens[start].Area) : null;
            return new(expression.Expression, expression.UsesNumberCodePoints, expression.WorksheetFeatures, list);
        }
        finally { validationRange = false; validationScalar = false; validationDateExpression = false; validationName = null; }
    }

    private ValidationListRange? ListRange(FormulaArea? area)
    {
        if (area is not { } source) { return null; }
        var first = ValidationOffset(source.First, nameBase);
        var last = ValidationOffset(source.Last, nameBase);
        var sameRow = first.Row == last.Row && first.FixedRow == last.FixedRow;
        var sameColumn = first.Column == last.Column && first.FixedColumn == last.FixedColumn;
        if (source.First.Shape == 1 ? !sameColumn : source.First.Shape == 2 ? !sameRow : !sameRow && !sameColumn) { return null; }
        return new(source.First.FixedSheet ? source.First.Sheet : null, first, last);
    }

    private bool ReducesArea()
    {
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var function = frames[index].Mapped?.Name;
            if (function is "SUMPRODUCT" or "MULTINOMIAL" || HasMatrixOperands(function)) { return true; }
            if (function is Ifs or Switch or XLookup or XMatch || function is not null &&
                (IsBitwiseOperation(function) || IsMappedScalarFunction(function))) { break; }
        }
        var consumer = frames.FindLastIndex(static frame => frame.Function);
        return consumer >= 0 && (frames[consumer].Mapped is { } aggregate
            && (IsSequenceAggregate(aggregate.Name) || IsPairedStatistic(aggregate.Name) || IsStatisticDataArgument(aggregate)
                || IsCriteriaFunction(aggregate.Name)
                || aggregate.Name == "ISREF" || IsReferenceQuery(aggregate.Name)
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
        return ValidationOffset(endpoint, origin);

        LocalValidationOffset? UnsupportedOffset()
        { context.Unsupported("A local validation operand must identify one cell."); return null; }
    }

    private static LocalValidationOffset ValidationOffset(ReferenceEnd endpoint, ReferenceEnd? origin)
    {
        var fixedRow = endpoint.Row == 0 || endpoint.FixedRow;
        var fixedColumn = endpoint.Column == 0 || endpoint.FixedColumn;
        return new(fixedRow ? endpoint.Row : endpoint.Row - (origin?.Row ?? 1),
            fixedColumn ? endpoint.Column : endpoint.Column - (origin?.Column ?? 1), fixedRow, fixedColumn);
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
