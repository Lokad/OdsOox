using System.Globalization;

namespace Lokad.OdsOox;

internal enum ValidationFormulaKind { ListReference, OffsetList, CellReference, ScalarExpression, DateExpression }
internal readonly record struct ValidationListRange(string? Sheet, OpenFormula.LocalValidationOffset First, OpenFormula.LocalValidationOffset Last)
{
    public bool UsesRangeSyntax => First != Last || First.FixedRow && First.Row == 0 || First.FixedColumn && First.Column == 0;

    public bool IsVector => SameAxis(First.Row, First.FixedRow, Last.Row, Last.FixedRow)
        || SameAxis(First.Column, First.FixedColumn, Last.Column, Last.FixedColumn);
    public bool HasRelativeAxes => !First.FixedRow || !Last.FixedRow || HasRelativeColumns;
    public bool HasRelativeColumns => !First.FixedColumn || !Last.FixedColumn;
    public bool IsCallerRowBand => Sheet is null
        && First is { FixedRow: false, Row: 0, FixedColumn: true, Column: > 0 }
        && Last is { FixedRow: false, Row: 0, FixedColumn: true } && Last.Column > First.Column;
    public bool IsCallerColumnBand => Sheet is null
        && First is { FixedColumn: false, Column: 0, FixedRow: true, Row: > 0 }
        && Last is { FixedColumn: false, Column: 0, FixedRow: true } && Last.Row > First.Row;
    public bool IsCallerBand => IsCallerRowBand || IsCallerColumnBand;

    private static bool SameAxis(int first, bool firstFixed, int last, bool lastFixed)
        => first == last && firstFixed == lastFixed && (!firstFixed || first != 0);

    public bool Fits(ValidationRange binding) => FitsEndpoint(First, binding) && FitsEndpoint(Last, binding);

    public string? Address(string sheet, ValidationRange binding)
    {
        if (!Fits(binding)) { return null; }
        var first = Endpoint(First);
        var last = First == Last ? first : Endpoint(Last);
        var prefix = Sheet is not null && !string.Equals(Sheet, sheet, StringComparison.OrdinalIgnoreCase) ? OpenFormula.QuoteSheet(Sheet) + "!" : "";
        return prefix + (UsesRangeSyntax ? first + ":" + last : first);

        string Endpoint(OpenFormula.LocalValidationOffset offset)
        {
            var row = offset.FixedRow ? offset.Row : binding.FirstRow + offset.Row;
            var column = offset.FixedColumn ? offset.Column : binding.FirstColumn + offset.Column;
            var columnText = column == 0 ? "" : (offset.FixedColumn ? "$" : "") + XlsxWriter.ColumnName(column);
            var rowText = row == 0 ? "" : (offset.FixedRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
            return columnText + rowText;
        }
    }

    private static bool FitsEndpoint(OpenFormula.LocalValidationOffset offset, ValidationRange binding)
        // Excel can wrap a relative A1 reference at a worksheet edge.
        => (offset.FixedRow || binding.FirstRow + offset.Row >= 1 && binding.LastRow + offset.Row <= 1_048_576)
            && (offset.FixedColumn || binding.FirstColumn + offset.Column >= 1 && binding.LastColumn + offset.Column <= 16_384);
}
internal readonly record struct CompiledValidationFormula(string Expression, bool UsesNumberCodePoints,
    WorksheetFormulaFeatures WorksheetFeatures, ValidationListRange? ListRange, IReadOnlyList<ValidationListRange>? OffsetRanges,
    bool ScopedOffsetExpression, ValidationListRange? RectangularList, IReadOnlyList<ValidationListRange>? ProjectedListRanges,
    IReadOnlyList<string>? ProjectedPositions, bool FixedRectangularList);
internal readonly record struct ValidationGeometryName(string Name, string Expression);
internal readonly record struct ValidationNameUse(int Scope, int Recipient, string Name, bool IsList);

internal sealed class ValidationCallerBand(string owner)
{
    public string Owner { get; } = owner;
    public string? NativeFormula { get; set; }
}

internal sealed class ValidationRelativeDate(OpenFormula.RelativeValidationDate owner)
{
    public OpenFormula.RelativeValidationDate Owner { get; } = owner;
    public string? NativeFormula { get; set; }
    public List<ValidationGeometryName>? Anchors { get; set; }
}

internal sealed class ReferencedValidationSource(string name, string? expression, string? basis, bool scoped, ValidationFormulaKind kind, bool? predicateAllowEmpty) : ValidationSource(name)
{
    public string? Expression { get; set; } = expression;
    public string? PendingExpression { get; set; }
    public ValidationListRange? ListRange { get; set; }
    public ValidationCallerBand? HiddenCallerBand { get; set; }
    public ValidationRelativeDate? RelativeDate { get; set; }
    public ValidationListRange? RectangularList { get; set; }
    public bool FixedRectangularList { get; set; }
    public NamedValidationRange? FixedNamedRange { get; set; }
    public IReadOnlyList<ValidationListRange>? ProjectedListRanges { get; set; }
    public bool HasRelativeProjection { get; set; }
    public IReadOnlyList<string>? ProjectedPositions { get; set; }
    public IReadOnlyList<ValidationListRange>? OffsetRanges { get; set; }
    public IReadOnlyList<ValidationGeometryName>? OffsetGeometry { get; set; }
    public HashSet<int>? OffsetScopes { get; set; }
    public bool ScopedOffsetExpression { get; set; }
    public string? Basis { get; set; } = basis;
    public bool Scoped { get; } = scoped;
    public string? DirectNameRecipient { get; set; }
    public ValidationFormulaKind Kind { get; } = kind;
    public bool IsRelativeCellDateValue { get; init; }
    public bool IsDirectSingleCellList => Kind == ValidationFormulaKind.ListReference
        && (ListRange is { UsesRangeSyntax: false }
            || PendingExpression is { } source && OpenFormula.IsSingleDeferredValidationCell(source));
    public bool? PredicateAllowEmpty { get; } = predicateAllowEmpty;
    public ReferencedValidationSource? Parent { get; set; }
    public ReferencedValidationSource? SharedOffsetSource { get; set; }
    public bool UsesNumberCodePoints { get; set; }
    public WorksheetFormulaFeatures WorksheetFeatures { get; set; }
}

internal sealed partial class SpreadsheetValidations
{
    private const string ValidationReferencePrefix = "_OdsOox.ValidationRange";
    private readonly List<ReferencedValidationSource> references = [];
    private Dictionary<(string Expression, string Basis), ReferencedValidationSource>? offsetSources;
    private bool referencesPrepared;
    private List<ValidationGeometryName>? recipientDateNames;
    private int groupedRecipientDateCount;
    private int wideRecipientDateCount;
    private int defaultAdjacentRecipientDateCount;
    private int defaultSingletonRecipientDateCount;
    private int wide1904SingletonRecipientDateCount;
    private int earlierRowRecipientDateCount;
    private int laterRowRecipientDateCount;
    private int singletonRecipientDateCount;
    private int foreignRecipientTimeCount;
    private int singletonForeignRecipientTimeCount;
    private int wideForeignRecipientTimeCount;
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

    private ValidationCondition? CompileSourceList(ReadOnlySpan<char> source, string? basis, bool allowEmpty,
        bool calcHidden, bool standardHiddenChain)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!source.EndsWith(")", StringComparison.Ordinal)) { return Unsupported(); }
        var body = source[..^1].Trim();
        if (ReadFilteredValidationList(body, allowEmpty) is { } filtered)
        {
            return formulas.TryValidationBase(basis, out _)
                ? new("list", "between", filtered, null) : null;
        }
        // A hidden list exposes membership without the captions and order
        // of a visible dropdown. Reuse the direct range and its live projection.
        const string transpose = "TRANSPOSE(";
        if (calcHidden && body.StartsWith(transpose, StringComparison.OrdinalIgnoreCase) && body[^1] == ')')
        {
            Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
            var area = body[transpose.Length..^1].Trim();
            if (IsBracketedValidationReference(area)
                && OpenFormula.FixedLookupRange(area[1..^1].ToString(), out var owner).Bounds is { } bounds
                && (bounds is { Rows: 1, Columns: > 1 } or { Columns: 1, Rows: > 1 }
                    || !allowEmpty && basis is not null && bounds is { Rows: > 1, Columns: > 1 }
                        && FitsFixedProjection(bounds.Columns, bounds.Rows))
                && owner is not null && formulas.ValidationSourceSheet(owner) is not null)
            { body = area; }
        }
        var kind = body.StartsWith("OFFSET(", StringComparison.OrdinalIgnoreCase) || OpenFormula.StartsWithListSelector(body)
            ? ValidationFormulaKind.OffsetList : ValidationFormulaKind.ListReference;
        var reference = CompileReference(body, basis, kind);
        if (reference is null) { return null; }
        if (reference is { Kind: ValidationFormulaKind.ListReference, Scoped: true, Expression: { } identifier })
        {
            var allowBlankChain = allowEmpty && !formulas.UsesR1C1StringReferences && basis is not null
                && OpenFormula.ReadNameAliasBasis(basis) is not null;
            var allowForeignVector = calcHidden && allowBlankChain;
            // Standard ODF can already retain a deeper chain as an ordinary list.
            var workbookAliasDepth = allowForeignVector ? LookupRangeNames.MaximumHiddenValidationAliasHops
                : calcHidden && !allowEmpty || standardHiddenChain && allowBlankChain ? 2 : 1;
            var namedRange = formulas.FixedValidationRange(identifier, reference.Basis, workbookAliasDepth, allowForeignVector);
            reference.FixedNamedRange = standardHiddenChain && namedRange is { ChainedWorkbookAlias: true, Cells: > FixedProjectionReserve }
                ? null : namedRange;
        }
        if (calcHidden && !allowEmpty && reference.ListRange is { IsCallerBand: true }
            && body.StartsWith("[.", StringComparison.Ordinal) && body.IndexOf(':') is var separator
            && separator >= 0 && body[separator + 1] == '.' && basis is not null
            && OpenFormula.ReadNameAliasBasis(basis) is { } sourceSheet && formulas.ValidationSourceSheet(sourceSheet) is { } bandOwner)
        {
            Retain(48 + bandOwner.Length);
            reference.HiddenCallerBand = new(bandOwner);
        }
        return new("list", "between", new ReferencedValidationOperand(reference), null);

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
        var named = predicateAllowEmpty is null && identifier is not null && formulas.IsValidationReferenceName(identifier, basis);
        string? expression; string? baseSheet = null; string? pending = null;
        ValidationListRange? listRange = null, rectangularList = null;
        var fixedRectangularList = false;
        var scoped = named || kind == ValidationFormulaKind.OffsetList;
        if (scoped && !formulas.TryValidationBase(basis, out baseSheet)) { return null; }
        if (named)
        {
            expression = identifier;
        }
        else
        {
            var area = IsBracketedValidationReference(body);
            if (!area && !IsValidationExpression(kind) && kind != ValidationFormulaKind.OffsetList) { return Unsupported(); }
            if (area && kind == ValidationFormulaKind.ScalarExpression && predicateAllowEmpty is null) { kind = ValidationFormulaKind.CellReference; }
            Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
            if (basis is not null && !RequiresExpressionCompilation(kind))
            {
                var compiled = formulas.CompileValidationFormula(body.ToString(), basis, kind, static (_, _) => null);
                expression = compiled?.Expression;
                listRange = compiled?.ListRange;
                rectangularList = compiled?.RectangularList;
                fixedRectangularList = compiled?.FixedRectangularList == true;
            }
            else { pending = body.ToString(); expression = null; }
        }
        if (expression is null && pending is null) { return null; }
        // Dotted native helper identities are outside the supported source name grammar.
        var name = ValidationReferencePrefix + (references.Count + 1).ToString(CultureInfo.InvariantCulture);
        Retain(name.Length + (long)(expression?.Length ?? 0) + (pending?.Length ?? 0) + (baseSheet?.Length ?? 0) + (listRange?.Sheet?.Length ?? 0));
        var reference = new ReferencedValidationSource(name, expression, baseSheet, scoped, kind, predicateAllowEmpty)
        {
            PendingExpression = pending, ListRange = listRange, RectangularList = rectangularList, FixedRectangularList = fixedRectangularList,
            IsRelativeCellDateValue = kind == ValidationFormulaKind.DateExpression && IsRelativeCellDateValue(body)
        };
        references.Add(reference);
        if (basis is not null && pending is not null) { CompilePendingExpression(reference, pending, basis); }
        return reference;

        ReferencedValidationSource? Unsupported()
        {
            context.Unsupported(formulas.Date1904
                ? "This validation operand has no mapping. Lists require a name or internal area. Date bounds accept literals starting at 1 (1904-01-02), single cells, names and supported scalar expressions. The rule is omitted."
                : "This validation operand has no mapping. Lists require a name or internal area. Date bounds accept literals starting at 61 (1900-03-01), single cells, names and supported scalar expressions. The rule is omitted.");
            return null;
        }
    }

    internal static bool IsValidationExpression(ValidationFormulaKind kind)
        => kind is ValidationFormulaKind.ScalarExpression or ValidationFormulaKind.DateExpression;

    internal static bool RequiresExpressionCompilation(ValidationFormulaKind kind)
        => IsValidationExpression(kind) || kind == ValidationFormulaKind.OffsetList;

    private static bool IsBracketedValidationReference(ReadOnlySpan<char> value)
        => value.Length >= 2 && value[0] == '[' && value[^1] == ']' && value[1..^1].IndexOfAny('[', ']') < 0;

    private static bool IsLocalValidationCell(ReadOnlySpan<char> value)
        => value.StartsWith("[.", StringComparison.Ordinal) && IsBracketedValidationReference(value)
            && value[2..^1].IndexOfAny(':', '#') < 0;

    private static bool IsRelativeCellDateValue(ReadOnlySpan<char> value)
    {
        const string prefix = "DATEVALUE(";
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || value[^1] != ')') { return false; }
        var argument = value[prefix.Length..^1].Trim();
        return IsLocalValidationCell(argument) && argument.IndexOf('$') < 0;
    }

    private OpenFormula.LocalValidationOffset? ReadLocalValidationCell(ReadOnlySpan<char> value, string? basis,
        out OpenFormula.LocalValidationBase? origin)
    {
        Bound(value.Length, 8192, "A validation source reference exceeds the native formula bound.");
        return formulas.ReadLocalValidationOffset(value[1..^1].ToString(), basis, out origin);
    }

    private void CompilePendingExpression(ReferencedValidationSource reference, string source, string basis)
    {
        if (reference.Kind == ValidationFormulaKind.OffsetList)
        {
            var key = (source, basis);
            if (offsetSources is not null && offsetSources.TryGetValue(key, out var shared))
            {
                // Keep the original operand's identity for worksheet binding and rule equality.
                reference.SharedOffsetSource = shared;
            }
            else
            {
                var warnings = context.WarningsReported;
                CompileExpression(reference, source, basis);
                // A lossy translation can emit a formula and a warning. Each such rule
                // must compile at its original position and report its own diagnostics.
                if (reference.Expression is not null && context.WarningsReported == warnings)
                {
                    Retain(source.Length + (long)basis.Length + 32);
                    (offsetSources ??= []).Add(key, reference);
                }
            }
        }
        else { CompileExpression(reference, source, basis); }
        reference.PendingExpression = null;
        characters = checked(characters - source.Length);
    }

    private void CompileExpression(ReferencedValidationSource reference, string source, string basis)
    {
        if (reference.PredicateAllowEmpty is { } allowEmpty)
        {
            // Excel's IgnoreBlank can skip named scalar criteria even for nonblank
            // input. Encode both blank policies explicitly, with lazy IF evaluation.
            var predicate = "IFERROR(IF(" + source + ";TRUE();FALSE());FALSE())";
            var self = formulas.ValidationSelfReference(basis);
            if (self is null) { return; }
            source = "IF(ISBLANK(" + self + ");" + (allowEmpty ? "TRUE()" : "FALSE()") + ";" + predicate + ")";
        }
        Dictionary<string, ReferencedValidationSource>? aliases = null;
        List<ValidationGeometryName>? geometry = null;
        var compiled = formulas.CompileValidationFormula(source, basis, reference.Kind, (qualifier, identifier) =>
        {
            // Keep name lookup at the rule's base without moving caller-relative
            // cell references to that sheet. A local alias also permits global fallback.
            aliases ??= new(StringComparer.OrdinalIgnoreCase);
            if (string.Equals(qualifier, reference.Basis, StringComparison.OrdinalIgnoreCase)) { qualifier = null; }
            var key = qualifier is null ? identifier : OpenFormula.QuoteSheet(qualifier) + "!" + identifier;
            if (!aliases.TryGetValue(key, out var alias))
            {
                alias = CompileReference(identifier, basis, ValidationFormulaKind.CellReference);
                if (alias is null) { return null; }
                if (qualifier is not null)
                {
                    Retain(qualifier.Length + (long)key.Length);
                    alias.Basis = qualifier;
                }
                alias.Parent = reference;
                aliases.Add(key, alias);
            }
            return SourceFormula(alias);
        }, reference.Kind == ValidationFormulaKind.OffsetList ? DefineOffsetGeometry : null);
        var expression = compiled?.Expression;
        if (expression is not null)
        {
            Retain(expression.Length + (compiled?.ListRange?.Sheet?.Length ?? 0)
                + RangeBytes(compiled?.OffsetRanges) + RangeBytes(compiled?.ProjectedListRanges)
                + (compiled?.ProjectedPositions?.Sum(position => 32L + position.Length) ?? 0));
        }
        reference.UsesNumberCodePoints = compiled?.UsesNumberCodePoints == true;
        reference.WorksheetFeatures = compiled?.WorksheetFeatures ?? WorksheetFormulaFeatures.None;
        reference.ListRange = compiled?.ListRange;
        reference.RectangularList = compiled?.RectangularList;
        reference.FixedRectangularList = compiled?.FixedRectangularList == true;
        reference.ProjectedListRanges = compiled?.ProjectedListRanges;
        reference.HasRelativeProjection = compiled?.ProjectedListRanges?.Any(range => range.HasRelativeAxes) == true;
        reference.ProjectedPositions = compiled?.ProjectedPositions;
        reference.OffsetRanges = compiled?.OffsetRanges;
        reference.OffsetGeometry = geometry;
        reference.ScopedOffsetExpression = compiled?.ScopedOffsetExpression == true;
        reference.Expression = expression;

        static long RangeBytes(IReadOnlyList<ValidationListRange>? ranges)
            => ranges?.Sum(range => 32L + (range.Sheet?.Length ?? 0)) ?? 0;

        string DefineOffsetGeometry(string expression)
        {
            geometry ??= [];
            var name = reference.Name + ".Geometry" + (geometry.Count + 1).ToString(CultureInfo.InvariantCulture);
            Retain(name.Length + (long)expression.Length + 32);
            geometry.Add(new(name, expression));
            return name;
        }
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
                if (reference.Scoped) { reference.Basis = workbook.Names[0]; }
                CompilePendingExpression(reference, source, basis);
            }
        }
        finally { context.Sheet = sheet; context.Cell = cell; }
    }

    public string OperandFormula(ValidationOperand operand, string? caller, string sheet, ValidationRange binding)
        => operand switch
        {
            InlineValidationOperand inline => inline.Value,
            LocalValidationOperand local => local.Offset.Formula(caller),
            ClockValidationOperand clock => clock.Clock + clock.Operator + clock.Offset.Formula(caller),
            ReferencedValidationOperand reference => BoundSourceFormula(reference.ResolvedSource, sheet, binding),
            _ => throw new InvalidOperationException("Unknown validation operand.")
        };

    public string CurrentValidationCell => formulas.UsesR1C1StringReferences
        ? "INDIRECT(ADDRESS(ROW(),COLUMN(),1,0),0)" : "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";

    public (string Lower, string Upper)? BlankAllowedLaterDateBounds(
        ValidationCondition condition, ValidationRange binding, string sheet)
    {
        if (!condition.UseBlankAllowedLaterRowDate1904 || !hasBoundLaterRowDateInterval || hasOtherBoundDateIntervalRowOffset
            || condition.GroupedTemporalOrigin is not { } origin
            || origin.Row != binding.FirstRow || origin.Row != binding.LastRow
            || origin.Column != binding.FirstColumn || origin.Column != binding.LastColumn
            || !string.Equals(origin.Sheet, sheet, StringComparison.OrdinalIgnoreCase)) { return null; }

        var local = condition.First as LocalValidationOperand ?? condition.Second as LocalValidationOperand;
        var foreign = condition.First as ReferencedValidationOperand ?? condition.Second as ReferencedValidationOperand;
        if (local is null || foreign?.ResolvedSource is not ReferencedValidationSource
            { Kind: ValidationFormulaKind.CellReference, Scoped: false, Expression: { } fixedCell }) { return null; }

        // The rectangle tracks insertions between the anchors. Its column span has
        // no direction, so the authored offset determines the sign.
        var boundColumn = origin.Column + local.Offset.Column;
        var rectangle = OpenFormula.QuoteSheet(origin.Sheet) + "!" + Address(Math.Min(origin.Column, boundColumn), origin.Row)
            + ":" + Address(Math.Max(origin.Column, boundColumn), origin.Row + local.Offset.Row);
        var columnOffset = local.Offset.Column < 0 ? $"1-COLUMNS({rectangle})" : $"COLUMNS({rectangle})-1";
        var relative = $"INDIRECT(\"R[\"&(ROWS({rectangle})-1)&\"]C[\"&({columnOffset})&\"]\",0)";
        var bounds = $"IFERROR(N({relative}),0),IFERROR(N({fixedCell}),0)";
        return bounds.Length + "MIN()".Length <= 255 ? ($"MIN({bounds})", $"MAX({bounds})") : null;

        static string Address(int column, int row)
            => "$" + XlsxWriter.ColumnName(column) + "$" + row.ToString(CultureInfo.InvariantCulture);
    }

    public (string Relative, (string Lower, string Upper)? SortedBounds)? RecipientTemporalOperand(
        ValidationCondition condition, ValidationRange binding, string sheet, string blankBound)
    {
        var time = condition.UseForeignRecipientTime;
        var date = condition.Type == "date"
            && (formulas.Date1904 ? condition.UseRecipientDate1904 : condition.UseDefaultForeignRecipientDate);
        if ((!time && !date) || formulas.UsesR1C1StringReferences
            || condition.GroupedTemporalOrigin is not { Row: > 1, Column: > 1 } origin
            || origin.Row != binding.FirstRow || origin.Column != binding.FirstColumn
            || !string.Equals(origin.Sheet, sheet, StringComparison.OrdinalIgnoreCase)) { return null; }

        var local = condition.First as LocalValidationOperand ?? condition.Second as LocalValidationOperand;
        if (local is not { Offset: { FixedRow: false, FixedColumn: false } }) { return null; }
        var earlierDate = date && formulas.Date1904 && local.Offset.Row < 0;
        var laterDate = date && condition.UseLaterRowDate1904;
        if (!earlierDate && !laterDate && (local.Offset.Row != 0 || local.Offset.Column == 0)) { return null; }
        var boundColumn = origin.Column + local.Offset.Column;
        if (boundColumn < 1 || boundColumn > SheetGeometry.MaxColumns) { return null; }

        var columnSpan = binding.LastColumn - binding.FirstColumn;
        var wide = columnSpan != 0;
        if (wide && (!time || Math.Abs(local.Offset.Column) <= columnSpan
            || boundColumn + columnSpan > SheetGeometry.MaxColumns)) { return null; }

        var grouped = binding.FirstRow != binding.LastRow;
        if (laterDate && (grouped || !hasBoundLaterRowDateInterval || hasOtherBoundDateIntervalRowOffset)) { return null; }
        var adjacent = local.Offset.Column is -1 or 1;
        var adjacentDate1904 = date && !earlierDate && !laterDate && adjacent && formulas.Date1904;
        var nativeNeighbor = adjacentDate1904 && (grouped || !condition.UseSortedAdjacentForeignDate1904);
        var singletonTime = time && !grouped;
        if (singletonTime && (!adjacent || hasUntrackedMixedTimeInterval)
            || date && !grouped && !formulas.Date1904 && hasUntrackedDefaultDateInterval) { return null; }
        // Calc can rebase a legacy 1904 DATE interval after a copy when live singleton rules coexist.
        if (!laterDate && ((!grouped || earlierDate)
                && (singletonTime ? hasPossiblyBoundUntrackedDateIntervalRowOffset : hasUntrackedDateIntervalRowOffset)
            || !adjacent && binding.Rule.AllowEmpty)) { return null; }

        // Keep separate name sequences so adding a new shape preserves existing validation formulas.
        var defaultSingleton = date && !grouped && !formulas.Date1904;
        ref var count = ref (earlierDate ? ref earlierRowRecipientDateCount
            : ref (laterDate ? ref laterRowRecipientDateCount : ref (time ? ref (singletonTime ? ref singletonForeignRecipientTimeCount
                : ref (wide ? ref wideForeignRecipientTimeCount : ref foreignRecipientTimeCount))
            : ref (defaultSingleton ? ref defaultSingletonRecipientDateCount
                : ref (!adjacent ? ref (grouped ? ref wideRecipientDateCount : ref wide1904SingletonRecipientDateCount)
                    : ref (!adjacentDate1904 ? ref defaultAdjacentRecipientDateCount
                        : ref (grouped ? ref groupedRecipientDateCount : ref singletonRecipientDateCount)))))));
        var id = (count + 1).ToString(CultureInfo.InvariantCulture);
        var names = earlierDate ? "_OO.E" : laterDate ? "_OO.Q" : time ? (singletonTime ? "_OO.U" : wide ? "_OO.J" : "_OO.H")
            : defaultSingleton ? "_OO.K"
            : !adjacent ? (grouped ? "_OO.W" : "_OO.L") : !adjacentDate1904 ? "_OO.V" : grouped ? "_OO.M" : "_OO.S";
        var target = names + "B" + id;
        var rowDelta = names + "DR" + id;
        var columnDelta = names + "DC" + id;
        var guardLength = CurrentValidationCell.Length + blankBound.Length
            + (grouped ? "IF(ISBLANK(INDEX(,1,1)),,)".Length : "IF(ISBLANK(),,)".Length);
        var sheetPrefix = OpenFormula.QuoteSheet(origin.Sheet) + "!";
        var destination = sheetPrefix + "$" + XlsxWriter.ColumnName(boundColumn) + "$"
            + (origin.Row + local.Offset.Row).ToString(CultureInfo.InvariantCulture);
        var anchors = new List<ValidationGeometryName>(nativeNeighbor ? 7 : 9) { new(target, destination) };
        string relative;
        (string Lower, string Upper)? sorted = null;
        if (nativeNeighbor)
        {
            relative = $"IF(ISREF({target}),INDEX(INDIRECT(ADDRESS(ROW()+{rowDelta},COLUMN()+{columnDelta},4)),1,1),#REF!)";
            if (relative.Length + guardLength > 255) { return null; }
        }
        else
        {
            var fixedOperand = condition.First is LocalValidationOperand ? condition.Second : condition.First;
            if (fixedOperand is not ReferencedValidationOperand
                { ResolvedSource: ReferencedValidationSource
                    { Kind: ValidationFormulaKind.CellReference, Scoped: false, Expression: not null } fixedCell })
            { return null; }

            // Resolve the tracked relative address at the recipient, where an R1C1 string has its caller context.
            // Short generated names also keep both typed bounds within the native formula limit.
            var address = names + "A" + id;
            var foreign = names + "F" + id;
            relative = $"INDIRECT({address},0)";
            var bounds = SortedTemporalBounds(relative, foreign, GroupValidationCell, condition.Operator, time);
            if (wide && condition.Operator == "notBetween")
            {
                var recipient = names + "V" + id;
                bounds.Upper = LogicalTemporalExclusionUpperBound(relative, foreign, recipient);
                anchors.Add(new(recipient, GroupValidationCell));
            }
            else if (wide && local.Offset.Column < 0 && condition.Operator == "between")
            {
                var recipient = names + "V" + id;
                var upper = BlankRelativeTimeUpperBound(relative, foreign, recipient);
                if (upper.Length + 1 <= 255)
                {
                    bounds.Upper = upper;
                    anchors.Add(new(recipient, GroupValidationCell));
                }
            }
            if (bounds.Lower.Length + guardLength + 1 > 255
                || bounds.Upper.Length + 1 > 255) { return null; }
            sorted = bounds;
            var relativeAddress = $"""
                "R["&{rowDelta}&"]C["&{columnDelta}&"]"
                """;
            anchors.Add(new(address, relativeAddress));
            // Keep the original absolute name as the dependency so it follows native edits and resaves.
            anchors.Add(new(foreign, BoundSourceFormula(fixedCell, sheet, binding)));
        }

        // The target follows cuts. Each origin axis instead follows insertions and
        // deletions, using the surviving prefix if its tail is removed entirely.
        var row = AxisPosition(anchors, sheetPrefix, names, id, true, origin.Row, true);
        var col = AxisPosition(anchors, sheetPrefix, names, id, false, origin.Column, true);
        // Keep the validation operand short. INDEX selects one reference from each
        // axis range so that the coordinate functions do constant work per check.
        anchors.Add(new(rowDelta, $"ROW({target})-{row}"));
        anchors.Add(new(columnDelta, $"COLUMN({target})-{col}"));
        Retain(128 + relative.Length + (sorted is { } sortedBounds ? sortedBounds.Lower.Length + sortedBounds.Upper.Length : 0)
            + anchors.Sum(anchor => 64L + anchor.Name.Length + anchor.Expression.Length));
        (recipientDateNames ??= []).AddRange(anchors);
        count++;
        return (relative, sorted);
    }

    public string? CallerRelativeDateFormula(ReferencedValidationSource reference, ValidationRelativeDate date, string sheet,
        ValidationRange binding, string blankBound)
    {
        var owner = date.Owner;
        var basis = owner.Basis;
        if (basis.Row != binding.FirstRow || basis.Column != binding.FirstColumn
            || !basis.Sheet.Equals(sheet, StringComparison.OrdinalIgnoreCase)) { return null; }
        if (date.NativeFormula is { } cached) { return cached; }

        var id = reference.Name[ValidationReferencePrefix.Length..];
        // The short dotted names keep the native validation formula within its
        // length bound. Dotted source names cannot collide with these aliases.
        const string names = "_OO.";
        var target = names + "B" + id;
        var prefix = OpenFormula.QuoteSheet(basis.Sheet) + "!";
        var destination = prefix + "$" + XlsxWriter.ColumnName(owner.Column) + "$" + owner.Row.ToString(CultureInfo.InvariantCulture);
        var anchors = new List<ValidationGeometryName>(5) { new(target, destination) };
        var rowDelta = owner.FixedRow ? "0" : "ROW()-" + AxisPosition(anchors, prefix, names, id, true, basis.Row, false);
        var columnDelta = owner.FixedColumn ? "0" : "COLUMN()-" + AxisPosition(anchors, prefix, names, id, false, basis.Column, false);
        // An explicitly relative worksheet follows the recipient, but the
        // original worksheet still supplies the tracked target coordinates.
        var row = $"ROW({target})" + (owner.FixedRow ? "" : "+" + rowDelta);
        var column = $"COLUMN({target})" + (owner.FixedColumn ? "" : "+" + columnDelta);
        var formula = owner.FixedSheet ? $"OFFSET({target},{rowDelta},{columnDelta})"
            : formulas.UsesR1C1StringReferences ? $"INDIRECT(ADDRESS({row},{column},1,0),0)" : $"INDIRECT(ADDRESS({row},{column},4))";
        if (formula.Length + CurrentValidationCell.Length + blankBound.Length + "IF(ISBLANK(),,)".Length > 255) { return null; }

        Retain(128 + formula.Length + anchors.Sum(anchor => anchor.Name.Length + anchor.Expression.Length));
        date.Anchors = anchors;
        date.NativeFormula = formula;
        return formula;
    }

    private static string AxisPosition(List<ValidationGeometryName> anchors, string sheetPrefix, string names,
        string id, bool vertical, int index, bool scalar)
    {
        // The tail follows structural edits without following a cut of the
        // authored validation cell.
        var coordinate = vertical ? "ROW" : "COLUMN";
        var last = vertical ? SheetGeometry.MaxRows : SheetGeometry.MaxColumns;
        var tail = names + (vertical ? "R" : "C") + id;
        anchors.Add(new(tail, sheetPrefix + "$" + Axis(index) + ":$" + Axis(last)));
        if (index == 1) { return $"IFERROR({Coordinate(tail)},1)"; }
        var preceding = names + (vertical ? "P" : "Q") + id;
        anchors.Add(new(preceding, sheetPrefix + "$" + Axis(1) + ":$" + Axis(index - 1)));
        var fallback = $"{Coordinate(preceding)}+{coordinate}S({preceding})";
        if (!scalar) { fallback = $"IFERROR({fallback},1)"; }
        return $"IFERROR({Coordinate(tail)},{fallback})";

        string Axis(int value) => vertical ? value.ToString(CultureInfo.InvariantCulture) : XlsxWriter.ColumnName(value);
        string Coordinate(string name) => scalar ? $"{coordinate}(INDEX({name},1,1))" : $"{coordinate}({name})";
    }

    public static bool IsComputedDateInterval(ValidationCondition condition)
        => condition.Type == "date" && condition.Second is not null && (Computed(condition.First) || Computed(condition.Second));

    private static bool Computed(ValidationOperand? operand)
        => operand is ReferencedValidationOperand { Source: ReferencedValidationSource { Kind: ValidationFormulaKind.DateExpression, Scoped: false } };

    public string DateIntervalFormula(ValidationCondition condition, string caller, string sheet, ValidationRange binding)
    {
        if (condition is not { First: { } first, Second: { } second })
        { throw new InvalidOperationException("A date interval requires both bounds."); }
        var firstUsesZero = UsesZeroFallback(first, second);
        var secondUsesZero = UsesZeroFallback(second, first);
        // Calc can retain the original A1 reference when saving a cross-sheet copy.
        // ROW and COLUMN make the predicate evaluate at each actual destination.
        var value = firstUsesZero || secondUsesZero ? CurrentValidationCell : caller;
        // Calc sorts the bounds. MEDIAN tests the inclusive interval with each bound evaluated once.
        var operation = condition.Operator == "between" ? "=" : "<>";
        var lower = NumericBound(first, firstUsesZero);
        var upper = NumericBound(second, secondUsesZero);
        var inRange = "MEDIAN(" + value + "," + lower + "," + upper + ")" + operation + value;
        var blank = binding.Rule.AllowEmpty ? "ISBLANK(" + caller + ")" : "FALSE()";
        var formula = "IF(ISNUMBER(" + value + "),IFERROR(" + inRange + ",FALSE())," + blank + ")";
        Bound(formula.Length, 255, "A computed date interval exceeds the native validation formula bound.");
        return formula;

        // Calc uses zero for a failing DATEVALUE in this interval shape.
        bool UsesZeroFallback(ValidationOperand operand, ValidationOperand other)
            => !binding.Rule.AllowEmpty
                && operand is ReferencedValidationOperand { Source: ReferencedValidationSource { IsRelativeCellDateValue: true } }
                && other is LocalValidationOperand { Offset: { FixedColumn: false, FixedRow: false } };

        string NumericBound(ValidationOperand operand, bool useZeroFallback)
        {
            var expression = operand switch
            {
                LocalValidationOperand local => Indirect(local.Offset),
                ClockValidationOperand clock => clock.Clock + clock.Operator + Indirect(clock.Offset),
                _ => OperandFormula(operand, caller, sheet, binding)
            };
            var numeric = "(" + expression + ")*1";
            return useZeroFallback ? "IFERROR(" + numeric + ",0)" : numeric;
        }

        static string Indirect(OpenFormula.LocalValidationOffset offset) => "INDIRECT(\"" + offset.R1C1() + "\",FALSE())";
    }

    private string BoundSourceFormula(ValidationSource source, string sheet, ValidationRange binding)
    {
        if (source is ReferencedValidationSource { ListRange: { } list } && list.Address(sheet, binding) is { } address)
        { return address; }
        source.Used = true;
        if (source is ReferencedValidationSource offset && (offset.OffsetRanges is not null || offset.OffsetGeometry is not null || offset.ScopedOffsetExpression))
        {
            if (offset.OffsetGeometry is not null || offset.ScopedOffsetExpression)
            {
                var index = workbook.IndexOfSheet(sheet);
                if (index < 0) { context.Invalid("A validation binding's worksheet does not exist."); }
                TrackOffsetScope(offset, index);
            }
            if (offset.ScopedOffsetExpression) { return OpenFormula.QuoteSheet(sheet) + "!" + offset.Name; }
            var expression = offset.Expression ?? throw new InvalidOperationException("A bound OFFSET list was not compiled.");
            return offset.OffsetRanges is { } ranges ? BindOffsetList(expression, ranges, sheet, binding) : expression;
        }
        if (source is ReferencedValidationSource { Scoped: true, Kind: not ValidationFormulaKind.OffsetList } named)
        {
            // Different bound sheets can share one authored lookup base.
            var recipient = named.DirectNameRecipient;
            named.DirectNameRecipient = recipient is null ? sheet
                : string.Equals(recipient, sheet, StringComparison.OrdinalIgnoreCase) ? recipient : "";
        }
        return SourceFormula(source);
    }

    public string CallerBandFormula(ReferencedValidationSource reference, ValidationCallerBand band, ValidationListRange range)
    {
        if (band.NativeFormula is { } cached) { return cached; }
        // Calc tracks structural edits to the fixed axis on the authored worksheet.
        // The receiving worksheet supplies the choices from the caller's row or column.
        var columnBand = range.IsCallerColumnBand;
        var coordinate = columnBand ? "ROW" : "COLUMN";
        var size = columnBand ? "ROWS" : "COLUMNS";
        var first = $"{coordinate}(INDEX({reference.Name},1,1))";
        var last = $"{first}+{size}({reference.Name})-1";
        var start = columnBand ? $"{first},COLUMN()" : $"ROW(),{first}";
        var end = columnBand ? $"{last},COLUMN()" : $"ROW(),{last}";
        var formula = formulas.UsesR1C1StringReferences
            ? $"INDIRECT(ADDRESS({start},1,0)&\":\"&ADDRESS({end},1,0),0)"
            : $"INDIRECT(ADDRESS({start},4)&\":\"&ADDRESS({end},4))";
        Bound(formula.Length, 255, "A hidden caller-relative validation exceeds the native formula-length bound.");
        var lower = columnBand ? range.First.Row.ToString(CultureInfo.InvariantCulture) : XlsxWriter.ColumnName(range.First.Column);
        var upper = columnBand ? range.Last.Row.ToString(CultureInfo.InvariantCulture) : XlsxWriter.ColumnName(range.Last.Column);
        var physical = OpenFormula.QuoteSheet(band.Owner) + "!$" + lower + ":$" + upper;
        Retain(formula.Length + physical.Length);
        reference.Expression = physical;
        reference.Used = true;
        band.NativeFormula = formula;
        return formula;
    }

    public bool CanBind(ValidationCondition condition, ValidationRange binding)
    {
        if (condition.First is ReferencedValidationOperand { Source: ReferencedValidationSource { HiddenCallerBand: { } band } }
            && !string.Equals(band.Owner, context.Sheet, StringComparison.OrdinalIgnoreCase))
        { context.Invalid("The hidden caller-relative validation must be bound on its authored worksheet."); }
        if (condition.First is not ReferencedValidationOperand
            { ResolvedSource: ReferencedValidationSource { HasRelativeProjection: false, OffsetRanges: { } ranges } }) { return true; }
        if (ranges.All(range => range.Fits(binding))) { return true; }
        context.Unsupported("An OFFSET list has a relative reference outside the worksheet grid for this binding.");
        return false;
    }

    private void TrackOffsetScope(ReferencedValidationSource source, int scope)
    {
        if (source.OffsetScopes?.Contains(scope) == true) { return; }
        Retain(32);
        (source.OffsetScopes ??= []).Add(scope);
    }

    private string BindOffsetList(string expression, IReadOnlyList<ValidationListRange> ranges, string sheet, ValidationRange binding)
    {
        var addresses = new string[ranges.Count];
        for (var i = 0; i < addresses.Length; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            addresses[i] = ranges[i].Address(sheet, binding) ?? throw new InvalidOperationException("An OFFSET list has an unvalidated binding.");
        }
        return OpenFormula.ReplaceOffsetReferences(expression, context, OpenFormula.RebasedOffsetListLimit, index => addresses[index])!;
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

    public IEnumerable<(int Scope, string Name)> OffsetListNames()
    {
        foreach (var reference in references)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (reference.Parent is { Used: true, Kind: ValidationFormulaKind.OffsetList } && reference.Expression is { } name)
            { yield return (workbook.IndexOfSheet(reference.Basis ?? workbook.Names[0]), name); }
        }
    }

    public IEnumerable<ValidationNameUse> DirectNameOperands()
    {
        foreach (var reference in references)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (reference is { Used: true, Scoped: true, Kind: not ValidationFormulaKind.OffsetList, Expression: { } name })
            {
                var recipient = reference.DirectNameRecipient;
                yield return new(workbook.IndexOfSheet(reference.Basis ?? workbook.Names[0]),
                    string.IsNullOrEmpty(recipient) ? -1 : workbook.IndexOfSheet(recipient),
                    name, reference.Kind == ValidationFormulaKind.ListReference);
            }
        }
    }

    public IEnumerable<DefinedFormula> NameDefinitions(SheetNames workbook)
    {
        foreach (var definition in TemporalAddressNames()) { yield return definition; }
        foreach (var definition in MixedTimeAxisNameDefinitions()) { yield return definition; }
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
            if (reference.RelativeDate?.Anchors is { } anchors)
            {
                foreach (var anchor in anchors) { yield return new(anchor.Name, null, anchor.Expression); }
            }
            if (!reference.Used && reference.Parent?.Used != true) { continue; }
            if (reference.OffsetScopes is { } scopes)
            {
                foreach (var scopeIndex in scopes)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    foreach (var helper in reference.OffsetGeometry ?? [])
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        yield return new(helper.Name, scopeIndex, helper.Expression);
                    }
                    if (reference.ScopedOffsetExpression)
                    {
                        if (reference.ProjectedListRanges is { } projectedRanges)
                        {
                            var bands = reference.HasRelativeProjection ? [] : projectedSelectors[(reference, scopeIndex)];
                            var positions = reference.ProjectedPositions ?? [];
                            for (var index = 0; index < positions.Count; index++)
                            {
                                context.CancellationToken.ThrowIfCancellationRequested();
                                yield return new(ProjectedPositionName(reference, index), scopeIndex,
                                    ProjectedSelectorFormula(reference, positions[index], projectedRanges, bands, scopeIndex, workbook));
                            }
                            if (!reference.HasRelativeProjection)
                            {
                                yield return new(reference.Name, scopeIndex,
                                    ProjectedSelectorFormula(reference, reference.Expression!, projectedRanges, bands, scopeIndex, workbook));
                            }
                        }
                        else { yield return new(reference.Name, scopeIndex, reference.Expression!); }
                    }
                }
            }
            if (reference.OffsetRanges is not null || reference.OffsetGeometry is not null || reference.ScopedOffsetExpression) { continue; }
            var expression = reference.Expression;
            if (expression is null) { context.Invalid("A bound validation source was not compiled."); }
            int? scope = null;
            if (reference.Scoped)
            {
                var basis = reference.Basis ?? workbook.Names[0];
                var index = workbook.IndexOfSheet(basis);
                if (index < 0) { context.Invalid("A validation's base worksheet does not exist."); }
                scope = index;
                if (reference.Kind != ValidationFormulaKind.OffsetList && formulas.HasName(index, expression))
                { expression = OpenFormula.QuoteSheet(basis) + "!" + expression; }
            }
            yield return new(reference.Name, scope, expression);
        }
        foreach (var binding in relativeProjectionNames.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (binding.Source.Expression is not { } expression || binding.Source.ProjectedListRanges is not { } ranges)
            { throw new InvalidOperationException("A relative projected list selector was not compiled."); }
            yield return new(binding.Name, binding.Scope,
                ProjectedSelectorFormula(binding.Source, expression, ranges, binding.Bands, binding.Scope, workbook));
        }
        foreach (var projected in projectedNames.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            yield return new(projected.Name, projected.Scope, ProjectionReferenceForCopy(projected.Band, projected.Range, projected.Scope, workbook));
        }
        foreach (var lookup in ProjectionLookupNames(workbook)) { yield return lookup; }
        foreach (var lookup in ExtendedProjectionLookupNames(workbook)) { yield return lookup; }
        foreach (var fixedProjection in FixedProjectionNames(workbook)) { yield return fixedProjection; }
        if (recipientDateNames is not null)
        {
            foreach (var anchor in recipientDateNames)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                yield return new(anchor.Name, null, anchor.Expression);
            }
        }
    }
}

internal sealed partial class OpenFormula
{
    internal const string RebasedOffsetListLimit = "A rebased OFFSET list exceeds the XLSX formula-length bound.";
    internal const int ValidationCallerSheetSlot = -1;
    private bool validationDateExpression;
    private bool validationOffsetList;
    private bool validationOffsetSelector;
    private bool validationBareSelector;
    private bool validationOffsetGeometryNamed;
    private List<ValidationListRange>? validationOffsetRanges;
    private Func<string, string>? defineValidationOffsetGeometry;

    public CompiledValidationFormula? TranslateValidationFormula(string source, string basis, ValidationFormulaKind kind,
        Func<string?, string, string?> resolveName, Func<string, string>? defineOffsetGeometry)
    {
        if (kind == ValidationFormulaKind.DateExpression && !DateCalendarSupported)
        {
            context.Unsupported("Date validation expressions require supported date calculation settings; the rule is omitted.");
            return null;
        }
        validationRange = true;
        validationOffsetList = kind == ValidationFormulaKind.OffsetList;
        validationBareSelector = validationOffsetList && StartsWithListSelector(source);
        defineValidationOffsetGeometry = defineOffsetGeometry;
        validationScalar = kind != ValidationFormulaKind.ListReference && !validationOffsetList;
        validationDateExpression = kind == ValidationFormulaKind.DateExpression;
        validationName = SpreadsheetValidations.RequiresExpressionCompilation(kind) ? resolveName : null;
        try
        {
            if (Translate(source, Namespace, 0, true, basis, matrix: null) is not { } expression) { return null; }
            var (start, end) = Unwrap((0, tokens.Count));
            if (validationOffsetList && (end != start + 1 || !tokens[start].OffsetReference))
            {
                context.Unsupported("An OFFSET list must return a direct reference; the rule is omitted.");
                return null;
            }
            var projectedChoice = validationBareSelector ? tokens[start].ProjectedListChoice : null;
            if (validationBareSelector && !tokens[start].VectorListReference && projectedChoice is null)
            {
                context.Unsupported("A computed validation list must return one row or column; the rule is omitted.");
                return null;
            }
            if (validationName is not null && end == start + 1 && tokens[start].Text.StartsWith('"'))
            {
                context.Unsupported("Standalone text validation bounds have no qualified numeric or time mapping.");
                return null;
            }
            var directArea = kind == ValidationFormulaKind.ListReference && end == start + 1 ? tokens[start].Area : null;
            var area = directArea is null ? (ValidationListRange?)null : ListGeometry(directArea);
            var fixedRectangle = area is { IsVector: false } && directArea is
                { First: { Absolute: true, Shape: 0, Sheet: { } sourceSheet }, Last: { Absolute: true, Shape: 0 } }
                && lookupNames.ContainsWorksheet(sourceSheet);
            var formula = expression.Expression;
            List<ValidationListRange>? projectedRanges = null;
            List<string>? projectedPositions = null;
            if (projectedChoice is not null)
            {
                var ranges = new List<ValidationListRange>();
                projectedRanges = ranges;
                formula = RenderOffsetChoice(projectedChoice, range =>
                {
                    var index = ranges.IndexOf(range);
                    if (index < 0) { index = ranges.Count; ranges.Add(range); }
                    // Negative slots defer both projections and position names until binding.
                    return OffsetReferenceMarker(~(2 * index + 1));
                }, position =>
                {
                    projectedPositions ??= [];
                    var index = projectedPositions.IndexOf(position);
                    if (index < 0) { index = projectedPositions.Count; projectedPositions.Add(position); }
                    return OffsetReferenceMarker(~(2 * index + 2));
                }, null);
            }
            if (validationOffsetSelector)
            {
                // Keep the complete list expression in one name. Excel may
                // reject every entry if the selector's scalar is another name.
                if (validationOffsetGeometryNamed || HasMultipleOffsetScopes(formula))
                {
                    context.Unsupported("An OFFSET list selector with multiple formula scopes has no qualified native mapping.");
                    return null;
                }
                if (projectedRanges is null)
                {
                    formula = RebaseValidationOffsetName(formula);
                    CheckNesting(formula, "OFFSET list");
                }
            }
            return new(formula, expression.UsesNumberCodePoints, expression.WorksheetFeatures, area is { IsVector: true } ? area : null,
                validationOffsetRanges, validationOffsetSelector, area is { IsVector: false } ? area : null,
                projectedRanges, projectedPositions, fixedRectangle);
        }
        finally
        {
            validationRange = false; validationScalar = false; validationDateExpression = false;
            validationOffsetList = false; validationOffsetRanges = null; validationName = null;
            validationOffsetSelector = false; validationBareSelector = false; validationOffsetGeometryNamed = false;
            defineValidationOffsetGeometry = null;
        }
    }

    internal static bool StartsWithListSelector(ReadOnlySpan<char> body)
    {
        while (!body.IsEmpty && body[0] == '(') { body = body[1..].TrimStart(); }
        return body.StartsWith("INDEX(", StringComparison.OrdinalIgnoreCase)
            || body.StartsWith("IF(", StringComparison.OrdinalIgnoreCase)
            || body.StartsWith("CHOOSE(", StringComparison.OrdinalIgnoreCase);
    }

    private string? NameValidationOffsetGeometry(string formula)
    {
        if (HasMultipleOffsetScopes(formula))
        { return UnsupportedReference("An OFFSET list argument with multiple LET scopes has no qualified native mapping."); }
        var expression = ReplaceOffsetReferences(formula, context, RebasedOffsetListLimit, index =>
        {
            if (index == ValidationCallerSheetSlot) { return ""; }
            var range = validationOffsetRanges![index];
            return range.Sheet is null ? ValidationIndirect(range) : null;
        });
        if (expression is null)
        { return UnsupportedReference("An OFFSET list requiring LET and relative coordinates on a fixed worksheet has no qualified native mapping."); }
        if (expression.Length > MaxFormulaLength) { Limit("An OFFSET list argument exceeds the XLSX formula-length bound."); }
        CheckNesting(expression, "OFFSET list argument");
        // Excel cannot evaluate LET inside formula1. Names on the binding sheet
        // retain its caller worksheet while the native range formula stays inline.
        validationOffsetGeometryNamed = true;
        return defineValidationOffsetGeometry!(expression);
    }

    private string RebaseValidationOffsetName(string formula)
        => ReplaceOffsetReferences(formula, context, RebasedOffsetListLimit, index =>
        {
            if (index == ValidationCallerSheetSlot) { return ""; }
            var range = validationOffsetRanges![index];
            return RangeWithExplicitCaller(range, range.Sheet);
        })!;

    internal string BindProjectedListSelector(string expression, Func<int, string> resolve)
    {
        var result = ReplaceOffsetReferences(expression, context, RebasedOffsetListLimit, resolve)
            ?? throw new InvalidOperationException("A projected list selector has an unresolved branch.");
        if (result.Length > MaxFormulaLength) { Limit(RebasedOffsetListLimit); }
        CheckNesting(result, "Projected validation list");
        return result;
    }

    internal static string RangeWithExplicitCaller(ValidationListRange range, string? sheet)
    {
        // Calc can evaluate argumentless ROW or COLUMN at the name's
        // origin. An explicit R1C1 reference identifies the validated cell.
        const string rowCaller = "ROW(INDIRECT(\"RC\",FALSE()))";
        const string columnCaller = "COLUMN(INDIRECT(\"RC\",FALSE()))";
        if (sheet is null) { return ValidationIndirect(range, rowCaller, columnCaller); }
        return RangeWithCaller(range, QuoteSheet(sheet) + "!", rowCaller, columnCaller);
    }

    internal static string ListRangeWithQualifiedRowCaller(ValidationListRange range, string sheet)
    {
        var prefix = QuoteSheet(sheet) + "!";
        return RangeWithCaller(range, prefix, $"ROW({prefix}$A1)", $"COLUMN({prefix}A$1)");
    }

    internal static string ListRangeWithQualifiedColumnCaller(ValidationListRange range, string sheet)
    {
        var prefix = QuoteSheet(sheet) + "!";
        var caller = $"COLUMN({prefix}A$1)";
        // The entire source row follows row insertions and still indexes relative columns.
        var row = range.First.Row.ToString(CultureInfo.InvariantCulture);
        var source = $"{prefix}${row}:${row}";
        return Endpoint(range.First) + ":" + Endpoint(range.Last);

        string Endpoint(LocalValidationOffset offset)
            => $"INDEX({source},1,{ReferenceAxis(offset.Column, offset.FixedColumn, caller, SheetGeometry.MaxColumns)})";
    }

    private static string RangeWithCaller(ValidationListRange range, string prefix, string rowCaller, string columnCaller)
    {
        return Endpoint(range.First) + (range.UsesRangeSyntax ? ":" + Endpoint(range.Last) : "");

        string Endpoint(LocalValidationOffset offset)
        {
            var row = ReferenceAxis(offset.Row, offset.FixedRow, rowCaller, 1_048_576);
            var column = ReferenceAxis(offset.Column, offset.FixedColumn, columnCaller, 16_384);
            return $"INDEX({prefix}$A$1:$XFD$1048576,{row},{column})";
        }
    }

    private static string ValidationIndirect(ValidationListRange range, string rowCaller = "ROW()", string columnCaller = "COLUMN()")
    {
        var last = range.UsesRangeSyntax ? range.Last : (LocalValidationOffset?)null;
        var address = range.First.R1C1() + (last is { } end ? ":" + end.R1C1() : "");
        return "INDIRECT(" + BoundNamedOffsetAddress(address, range.First, last, rowCaller, columnCaller) + ",FALSE())";
    }

    private string BindValidationOffsetReference(string? sheet, LocalValidationOffset first, LocalValidationOffset last)
    {
        validationOffsetRanges ??= [];
        var range = new ValidationListRange(sheet, first, last);
        var index = validationOffsetRanges.IndexOf(range);
        if (index < 0) { index = validationOffsetRanges.Count; validationOffsetRanges.Add(range); }
        return OffsetReferenceMarker(index);
    }

    private ValidationListRange ListGeometry(FormulaArea area)
        => new(area.First.FixedSheet ? area.First.Sheet : null, ValidationOffset(area.First, nameBase), ValidationOffset(area.Last, nameBase));

    internal static bool IsSingleDeferredValidationCell(string source)
    {
        // A pending direct list has bracketed reference syntax. Check its geometry without
        // binding the default base before the first source sheet is known.
        var address = source[1..^1];
        if (ReferenceSeparator(address, out var split) != ReferenceProblem.None
            || ParseEndpoint(split < 0 ? address : address[..split]).Address is not { Shape: 0 } first)
        { return false; }
        if (split < 0) { return true; }
        return ParseEndpoint(address[(split + 1)..]).Address is { } last
            && IsSingleCell(first, last with { Sheet = last.Sheet ?? first.Sheet })
            && ValidationOffset(first, null) == ValidationOffset(last, null);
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
                || aggregate.Name == AuthoredAggregate && aggregate.Arguments.Count == 2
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

    internal readonly record struct LocalValidationBase(string Sheet, int Row, int Column);

    public LocalValidationOffset? ReadLocalValidationOffset(string source, string? basis, out LocalValidationBase? origin)
    {
        origin = null;
        if (!ReadValidationBase(basis, out var parsed) || Endpoint(source) is not { } endpoint) { return null; }
        if (parsed is { Sheet: { } sheet } location) { origin = new(sheet, location.Row, location.Column); }
        if (endpoint.Shape != 0) { return UnsupportedOffset(); }
        return ValidationOffset(endpoint, parsed);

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
