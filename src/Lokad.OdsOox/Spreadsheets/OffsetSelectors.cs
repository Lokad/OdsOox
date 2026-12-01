using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private List<DefinedFormula>? namedSelectorBindings;
    private int namedSelectorBindingSequence;
    public IReadOnlyList<DefinedFormula>? NamedSelectorBindings => namedSelectorBindings;

    private readonly record struct OffsetOperand(string? Formula, OffsetChoice? Choice)
    {
        public NativeReferenceCall? ReferenceCall { get; init; }
        public bool ScalarCell { get; init; }
        public IReadOnlyList<string>? RelativeAreas { get; init; }
        public ValidationListRange? Projection { get; init; }
    }
    private sealed record NativeReferenceCall(string Function, string[] Arguments, LetOperand?[] Inputs);
    private sealed record OffsetChoice(string Function, string Selector, OffsetOperand[] Branches)
    {
        public LetOperand? SelectorInput { get; init; }
        public OffsetOperand? CellErrorPrimary { get; init; }
        public ValidationListRange? IndexProjection { get; init; }
        public bool SelectAlongSingleRow { get; init; }
    }

    private enum ReferenceOperandRole { None, Offset, Validation, Database, Cell }

    private ReferenceOperandRole ReferenceOperand()
    {
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var frame = frames[index];
            if (!frame.Function) { continue; }
            if (frame.Mapped?.Name == "OFFSET") { return frame.Separators == 0 ? ReferenceOperandRole.Offset : ReferenceOperandRole.None; }
            if (frame.Mapped is { } consumer && IsDatabaseFunction(consumer.Name))
            { return frame.Separators is 0 or 2 ? ReferenceOperandRole.Database : ReferenceOperandRole.None; }
            if (frame.Mapped is { Name: "CELL", Arguments: [var property] })
            {
                return ReadCellProperty(property) is not null
                    ? ReferenceOperandRole.Cell : ReferenceOperandRole.None;
            }
            if (frame.Mapped is not { OffsetSelector: true } selector || selector.Name switch
                {
                    "INDEX" => frame.Separators != 0,
                    "IFERROR" or "IFNA" => false,
                    _ => frame.Separators == 0
                }) { return ReferenceOperandRole.None; }
        }
        return validationBareSelector ? ReferenceOperandRole.Validation
            : namedReferenceSelector ? ReferenceOperandRole.Database : ReferenceOperandRole.None;
    }

    private string? CompileOffsetSelector(MappedCall call)
    {
        validationOffsetSelector |= validationOffsetList;
        var arguments = call.Arguments;
        var consumer = ReferenceOperand();
        var database = consumer == ReferenceOperandRole.Database;
        var role = consumer == ReferenceOperandRole.Cell ? "CELL" : namedReferenceSelector ? "a defined reference"
            : database ? "a database function" : validationBareSelector ? "a validation list" : "OFFSET";
        if (call.Name is "IFERROR" or "IFNA") { return CompileCellErrorSelector(call); }
        if (call.Name == "INDEX")
        {
            if (arguments.Count is < 1 or > 4 || arguments[0].Start == arguments[0].End) { Invalid(); }
            if (ReadOffsetReference(arguments[0], allowList: true, consumer) is not { } source)
            { return UnsupportedReference($"An INDEX anchor for {role} requires worksheet references on one sheet."); }
            // Zero positions can preserve an entire rectangle. A positive
            // row or column selects at most one row or column, or errors.
            call.VectorListReference = validationBareSelector && (IsVectorListReference(arguments[0])
                || arguments.Count > 1 && IsPositiveListOrdinal(arguments[1])
                || arguments.Count > 2 && IsPositiveListOrdinal(arguments[2]));
            // A selector inside a reference argument must keep its original
            // worksheet geometry for the operation that consumes it.
            var projectedArea = validationBareSelector && !call.VectorListReference
                && !frames.Any(static frame => frame.Mapped?.Name is "INDEX" or "OFFSET")
                ? DirectListProjection(arguments[0]) : null;
            if (projectedArea is not null && arguments.Count == 4
                && (arguments[3].Start == arguments[3].End || TrySignedNumericLiteral(arguments[3], out var areaNumber)
                    && areaNumber == Math.Truncate(areaNumber) && areaNumber != 1))
            {
                // A single reference has only area 1. Keep the native error
                // without reserving a worksheet column for an unreachable list.
                projectedArea = null;
                call.VectorListReference = true;
            }
            // An explicit zero column selects a row from a rectangle. Retain
            // the two-argument form for the existing row-vector path.
            var positions = new string[arguments.Count == 1 || projectedArea is not null && arguments.Count == 2 ? 3 : arguments.Count];
            var inputs = (database && !namedReferenceSelector || consumer == ReferenceOperandRole.Cell) && source.Choice is null
                ? new LetOperand?[positions.Length] : null;
            for (var index = 1; index < positions.Length; index++)
            {
                if (index >= arguments.Count) { positions[index] = "0"; continue; }
                var operand = arguments[index];
                if (operand.Start == operand.End)
                { positions[index] = index == 3 ? "#VALUE!" : "0"; continue; }
                if (HasCalcArrayArgument(operand))
                { return UnsupportedReference($"An INDEX anchor for {role} requires scalar positions."); }
                if (OffsetSelectorOrdinal(call, operand, index,
                    index == 2 ? short.MaxValue : int.MaxValue, index == 2 ? 16_385 : 1_048_577,
                    projectedArea is not null, inputs is not null)
                    is not { } ordinal) { return null; }
                var (position, input) = ordinal;
                positions[index] = position;
                if (inputs is not null) { inputs[index] = input; }
            }
            if (projectedArea is not null && positions.Skip(1).Any(HasMultipleOffsetScopes))
            { return UnsupportedReference("A projected INDEX position with multiple LET scopes has no qualified native mapping."); }
            if (source.RelativeAreas is { } areas) { return RenderRelativeAreaIndex(call, areas, positions); }
            var formula = WriteOffsetReference(call, source, reference =>
            {
                positions[0] = reference;
                return NativeCall(call.Name, positions);
            });
            if (inputs is not null && inputs.Any(input => input.HasValue)) { call.ReferenceCall = new(call.Name, positions, inputs); }
            if (projectedArea is { } area)
            {
                // INDEX retains a native row, column or cell reference when at
                // least one position is nonzero. Route its full rectangle to
                // the worksheet column used by rectangular IF/CHOOSE branches.
                call.ProjectedListChoice = new(call.Name, positions[0], positions.Skip(1).Select(position => new OffsetOperand(position, null)).ToArray())
                {
                    IndexProjection = area,
                    SelectAlongSingleRow = arguments.Count == 2 && area.First.FixedRow != area.Last.FixedRow
                };
            }
            return formula;
        }

        if (call.Name == "IF" ? arguments.Count > 3 : arguments.Count < 2)
        { Invalid(); }
        if (call.Name == "IF" && arguments.Count < 3 || arguments[0].Start == arguments[0].End || HasCalcArrayArgument(arguments[0]))
        { return UnsupportedReference($"A {call.Name} anchor for {role} requires a scalar selector and complete reference branches."); }
        var selection = call.Name == "CHOOSE"
            ? OffsetSelectorOrdinal(call, arguments[0], 0, int.MaxValue, arguments.Count,
                false, database && !namedReferenceSelector || consumer == ReferenceOperandRole.Cell)
            : (Argument(arguments[0]), database || consumer == ReferenceOperandRole.Cell
                ? GeneratedLetOperand(arguments[0]) ?? GeneratedLetArithmetic(arguments[0]) : null);
        if (selection is not { } selected) { return null; }
        var (selector, selectorInput) = selected;
        var branches = new OffsetOperand[arguments.Count - 1];
        var vector = validationBareSelector;
        for (var index = 1; index < arguments.Count; index++)
        {
            if (ReadOffsetReference(arguments[index], allowList: false, consumer) is { } reference)
            {
                branches[index - 1] = reference;
                vector = vector && IsVectorListReference(arguments[index]);
                continue;
            }
            var branch = Argument(arguments[index]);
            if (call.Name == "IF" && branch is "NA()" or "#N/A")
            { branches[index - 1] = new("NA()", null); continue; }
            var (first, last) = Unwrap(arguments[index]);
            if (consumer == ReferenceOperandRole.Cell && last == first + 1
                && (tokens[first].AbsentWorksheetError || tokens[first].AbsentWorksheetCell == MissingCell))
            { branches[index - 1] = new(branch, null); continue; }
            return UnsupportedReference($"A {call.Name} branch used by {role} must return a contiguous worksheet reference.");
        }
        var hasErrorBranch = call.Name == "IF" && (branches[0].Formula == "NA()" || branches[1].Formula == "NA()");
        if (hasErrorBranch && branches[0].Formula == branches[1].Formula)
        { return UnsupportedReference($"An IF anchor for {role} requires a reference branch."); }
        call.VectorListReference = vector;
        var choice = new OffsetChoice(call.Name, selector, branches) { SelectorInput = selectorInput };
        if (validationBareSelector && !vector)
        { call.ProjectedListChoice = ProjectListBranches(choice, arguments); }
        // Calc can replace a selected NA() with a generic type error when
        // an array-capable condition passes it into a reference argument.
        if (namedDefinition || hasErrorBranch || database || consumer == ReferenceOperandRole.Cell) { call.OffsetChoice = choice; }
        return RenderOffsetChoice(choice, null, null, null);
    }

    private string RenderRelativeAreaIndex(MappedCall call, IReadOnlyList<string> areas, string[] positions)
    {
        // Calc cannot import an INDEX reference list containing caller-relative INDIRECTs.
        // Select among the individual INDEX references and preserve an invalid area's error.
        const string invalidArea = "INDIRECT(\"R0C0\",FALSE())";
        var indexArguments = positions.Length == 4 ? positions[..3] : positions;
        if (positions.Length < 4) { return Index(areas[0]); }
        if (int.TryParse(positions[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var area))
        { return area >= 1 && area <= areas.Count ? Index(areas[area - 1]) : invalidArea; }
        if (areas.Count > 254) { Limit("A relative INDEX selection exceeds the XLSX 255-argument bound."); }
        var ordinal = positions[3];
        var selector = areas.Count <= 126
            ? FutureCall("SWITCH", new[] { ordinal }
                .Concat(Enumerable.Range(1, areas.Count).SelectMany(value => new[] { Dimension(value), Dimension(value) })).Append(invalidArea))
            : $"IF(OR({ordinal}<1,{ordinal}>{Dimension(areas.Count)}),{invalidArea},{ordinal})";
        var branches = new OffsetOperand[areas.Count];
        for (var index = 0; index < branches.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            branches[index] = new(Index(areas[index]), null);
        }
        var choice = new OffsetChoice("CHOOSE", selector, branches);
        call.OffsetChoice = choice;
        var result = RenderOffsetChoice(choice, null, null, null);
        CheckNesting(result, "INDEX");
        return result;

        string Index(string reference)
        {
            if (indexArguments.Length == 3 && indexArguments[1] == "0" && indexArguments[2] == "0") { return reference; }
            indexArguments[0] = reference;
            return NativeCall("INDEX", indexArguments);
        }
    }

    private OffsetChoice? ProjectListBranches(OffsetChoice choice, List<(int Start, int End)> arguments)
    {
        var branches = (OffsetOperand[])choice.Branches.Clone();
        for (var index = 1; index < arguments.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var (first, last) = Unwrap(arguments[index]);
            if (branches[index - 1].Formula == "NA()" || IsVectorListReference(arguments[index])) { continue; }
            if (last != first + 1) { return null; }
            var token = tokens[first];
            if (token.ProjectedListChoice is { } nested) { branches[index - 1] = new(null, nested); }
            else if (DirectListProjection(arguments[index]) is { } area)
            { branches[index - 1] = new() { Projection = area }; }
            else { return null; }
        }
        return choice with { Branches = branches };
    }

    private ValidationListRange? DirectListProjection((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first].Area is { } area ? ListGeometry(area) : null;
    }

    private bool IsVectorListReference((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && (tokens[first].VectorListReference || tokens[first].Area is { } area && ListGeometry(area).IsVector);
    }

    private bool IsPositiveListOrdinal((int Start, int End) argument)
    {
        if (TrySignedNumericLiteral(argument, out var literal)) { return literal >= 1; }
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first].PositiveListOrdinal;
    }

    private string WriteOffsetReference(MappedCall call, OffsetOperand input, Func<string, string> convert)
    {
        if (input.Choice is null) { return convert(Formula(input)); }
        // Excel can return cell values from a selector inside a named reference.
        // Apply the operation in each branch and leave the choice outside it.
        var length = 0L;
        var mapped = Map(input);
        call.OffsetChoice = mapped.Choice;
        return mapped.Choice is { } selection ? RenderOffsetChoice(selection, null, null, null) : Formula(mapped);

        OffsetOperand Map(OffsetOperand operand)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (operand.Choice is not { } choice)
            {
                var formula = Formula(operand);
                var leaf = formula == "NA()" || IsError(formula) ? formula : convert(formula);
                AddLength(leaf.Length);
                return new(leaf, null);
            }
            var expanded = new OffsetOperand[choice.Branches.Length];
            AddLength(choice.Function.Length + choice.Selector.Length + expanded.Length + 2);
            for (var index = 0; index < expanded.Length; index++) { expanded[index] = Map(choice.Branches[index]); }
            return new(null, choice with { Branches = expanded });
        }

        void AddLength(int count)
        {
            length += count;
            if (length > MaxFormulaLength) { Limit("A translated reference selector exceeds the XLSX 8192-character bound."); }
        }
    }

    private string RenderOffsetChoice(OffsetChoice choice, Func<ValidationListRange, string>? project,
        Func<string, string>? namePosition, Func<string, LetOperand?, string>? bindSelector)
    {
        var text = new StringBuilder();
        Append(choice);
        CheckLength();
        return text.ToString();

        void Append(OffsetChoice selection)
        {
            if (selection.IndexProjection is { } area && project is not null && namePosition is not null)
            {
                var row = Position(Formula(selection.Branches[0]), namePosition);
                var column = Position(Formula(selection.Branches[1]), namePosition);
                var areaNumber = selection.Branches.Length == 3 ? Position(Formula(selection.Branches[2]), namePosition) : "1";
                if (areaNumber != "1") { text.Append("IF(").Append(areaNumber).Append("=1,"); }
                var sourceRow = row;
                var sourceColumn = column;
                if (selection.SelectAlongSingleRow)
                {
                    var singleRow = $"ROWS({selection.Selector})=1";
                    sourceRow = $"IF({singleRow},1,{row})";
                    sourceColumn = $"IF({singleRow},{row},0)";
                }
                text.Append("IF(AND(").Append(row).Append("=0,").Append(column).Append("=0),").Append(project(area))
                    .Append(",INDEX(").Append(selection.Selector).Append(',').Append(sourceRow).Append(',').Append(sourceColumn).Append("))");
                if (areaNumber != "1") { text.Append(",NA())"); }
                return;
            }
            var separator = selection.CellErrorPrimary is null;
            text.Append(selection.Function).Append('(');
            if (separator) { text.Append(bindSelector is null ? selection.Selector : bindSelector(selection.Selector, selection.SelectorInput)); }
            foreach (var branch in selection.Branches)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (separator) { text.Append(','); }
                separator = true;
                if (project is not null && branch.Projection is { } range) { text.Append(project(range)); }
                else if (branch.Choice is { } nested) { Append(nested); }
                else if (bindSelector is not null && branch.ReferenceCall is { } reference) { text.Append(RenderReferenceCall(reference, bindSelector)); }
                else { text.Append(Formula(branch)); }
                CheckLength();
            }
            text.Append(')');
        }

        void CheckLength()
        {
            if (text.Length > MaxFormulaLength) { Limit("A translated OFFSET selector exceeds the XLSX 8192-character bound."); }
        }

        static string Position(string expression, Func<string, string> define)
            => int.TryParse(expression, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) || expression == "#VALUE!"
                ? expression : define(expression);
    }

    private static string Formula(OffsetOperand operand)
        => operand.Formula ?? throw new InvalidOperationException("An OFFSET reference has no expression.");

    private static string RenderReferenceCall(NativeReferenceCall reference, Func<string, LetOperand?, string> bind)
    {
        var arguments = (string[])reference.Arguments.Clone();
        for (var position = 1; position < arguments.Length; position++)
        {
            if (reference.Inputs[position] is { } input) { arguments[position] = bind(arguments[position], input); }
        }
        return NativeCall(reference.Function, arguments);
    }

    private (string Expression, LetOperand? Input)? OffsetSelectorOrdinal(MappedCall call, (int Start, int End) argument,
        int slot, int maximum, int bound, bool shareCalculations, bool compose)
    {
        var text = Argument(argument);
        if (TrySignedNumericLiteral(argument, out var literal) && literal == Math.Truncate(literal))
        { return (literal > maximum ? "#VALUE!" : text, null); }

        LetScope? scope = null;
        var nestedScope = text.Contains(LetOpen, StringComparison.Ordinal);
        var nameBindings = namedReferenceSelector && nestedScope;
        if (shareCalculations || nestedScope || compose)
        {
            scope = compose || nameBindings ? new("", true, NextCompactDistributionBinding)
                : new(CalendarPrefix(call, "_xlpm.os." + Dimension(slot) + ".", nested: true), false);
            if (nestedScope)
            {
                text = BindOffsetInput(scope, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument), text);
                usesOffsetArgumentScope |= !nameBindings && !shareCalculations && !compose;
            }
            else { text = scope.Bind("input", text); }
        }
        var knownNumeric = IsNumericOperand(argument);
        var numeric = knownNumeric ? $"({text})" : OffsetLogicals(text, $"({text})*1");
        if (scope is not null) { numeric = scope.Bind("number", numeric); }
        var ordinal = OffsetPosition(numeric, dimension: false, Dimension(bound), scope);
        if (slot != 0)
        {
            // Calc checks the signed ordinal width before the worksheet or area limit.
            var limit = Dimension(maximum);
            var scale = maximum == short.MaxValue ? "10000000000" : "100000";
            var overflow = RoundAcrossInteger($"MIN({limit}+1,ABS({numeric}))", limit, scale);
            ordinal = $"IF({overflow},#VALUE!,{ordinal})";
        }
        if (scope is null) { return (ordinal, null); }
        var expression = scope.Finish(ordinal, logical: false, out var program);
        if (nameBindings)
        {
            if (program is not null && program.Declarations.Count <= CompactVariableBalanceLetters.Length
                && program.Declarations.Any(static declaration => declaration.Name.StartsWith(PowerBindingPrefix, StringComparison.Ordinal))
                && !PositionHasFixedContext(expression))
            {
                // Compact the shared scope after composing the power with the surrounding selector.
                expression = RenderProgram(CompactVariableBalanceBindings(program));
            }
            return NameSelectorPosition(expression, argument) is { } reference ? (reference, null) : null;
        }
        return (expression, program is null ? null : new LetOperand(program, false));
    }

    private string? NameSelectorPosition(string expression, (int Start, int End) argument)
    {
        if (exactZTests.Count != 0) { expression = ApplyExactZTests(expression); }
        var rendered = RenderFormulaReferenceErrors(expression);
        if (!ReferenceEquals(rendered, expression))
        {
            expression = rendered;
            CheckNesting(expression, "reference error", 0);
        }
        if (HasMultipleOffsetScopes(expression))
        { return UnsupportedReference("A named selector position with multiple generated formula scopes has no qualified XLSX mapping."); }
        if (!PositionHasFixedContext(expression))
        {
            // Calc already applies OpenFormula coercion and ordinal rounding in
            // the native selector. Its branch must stay outside the generated LET.
            if (CalcSelectorArgument(Unwrap(argument)) is { } native) { return $"IF({CalcRegexAvailable},{native},{expression})"; }
            return UnsupportedReference("A computed named selector position that depends on its caller has no qualified native mapping.");
        }
        // Calc expands names into the reference operand. A cell evaluates the
        // scalar program independently, so the selector still returns a reference.
        if (expression.Length > MaxFormulaLength) { Limit("A named selector position exceeds the XLSX formula-length bound."); }
        var name = "_OdsOox.Ordinal" + Dimension(checked(++namedSelectorBindingSequence));
        var reservation = namedSelectorPositionMemory ?? throw new InvalidOperationException("A named selector position has no memory reservation.");
        context.Grow(reservation, checked(reservation.Bytes + 128L + (name.Length + (long)expression.Length) * 4));
        (namedSelectorBindings ??= []).Add(new(name, null, expression));
        return name;
    }

    private static bool IsReferenceOrdinal(MappedCall call)
        => call.OffsetSelector && (call.Name == "INDEX" ? call.Arguments.Count > 0 : call.Arguments.Count == 0);

    private bool ReferenceOrdinalContext()
        => namedReferenceSelector && frames.Exists(static frame => frame.Mapped is { } call && IsReferenceOrdinal(call));

    private string? NativeCalcSelector(MappedCall call)
    {
        var (distribution, cumulativeArity) = call.Name switch
        {
            "NORMDIST" or "COM.MICROSOFT.NORM.DIST" => ("_xlfn.NORM.DIST", 4),
            "LEGACY.NORMSDIST" or "COM.MICROSOFT.NORM.S.DIST" => ("_xlfn.NORM.S.DIST", 2),
            "LEGACY.NORMSINV" or "COM.MICROSOFT.NORM.S.INV" => ("_xlfn.NORM.S.INV", 0),
            "EXPONDIST" or "COM.MICROSOFT.EXPON.DIST" => ("_xlfn.EXPON.DIST", 3),
            "WEIBULL" or "COM.MICROSOFT.WEIBULL.DIST" => ("_xlfn.WEIBULL.DIST", 4),
            _ => ((string?)null, 0)
        };
        var inverse = call.Name is "NORMINV" or "COM.MICROSOFT.NORM.INV";
        var normalOrErrorFunction = call.Name is "PHI" or "GAUSS" || IsErrorFunction(call.Name);
        var scalarMath = IsElementaryMath(call.Name) || call.Name is "MOD" or "POWER";
        var composedLogical = call.Name is "AND" or "OR" or "NOT" && call.GeneratedLet is { LogicalResult: true };
        var lognormalArity = call.Name switch
        {
            "LOGNORMDIST" or "COM.MICROSOFT.LOGNORM.DIST" => 4,
            "LOGINV" or "COM.MICROSOFT.LOGNORM.INV" => 3,
            _ => 0
        };
        if (distribution is null && !inverse && lognormalArity == 0 && !normalOrErrorFunction && !scalarMath && !composedLogical && !ComposesNativeArguments(call.Name)
            && call.Name is not ("STANDARDIZE" or "IF" or "IFERROR" or "IFNA")) { return null; }
        var operands = new string[Math.Max(call.Arguments.Count, Math.Max(lognormalArity, cumulativeArity))];
        for (var index = 0; index < call.Arguments.Count; index++)
        {
            if (CalcSelectorArgument(call.Arguments[index]) is not { } argument) { return null; }
            operands[index] = argument;
        }
        if (composedLogical && call.Name is ("AND" or "OR") && !call.LaterLogicalErrorInspector)
        { return CalcOrderedLogicalSelector(call, operands); }
        if (lognormalArity != 0) { return CalcLognormalSelector(operands, call.Arguments.Count); }
        if (normalOrErrorFunction) { return CalcNormalOrErrorSelector(call.Name, operands); }
        if (cumulativeArity != 0)
        {
            // XLSX requires the cumulative argument. OpenFormula also distinguishes an empty slot.
            var cumulative = cumulativeArity - 1;
            if (call.Arguments.Count == cumulative) { operands[cumulative] = "TRUE()"; }
            else if (operands[cumulative].Length == 0) { operands[cumulative] = "FALSE()"; }
        }
        if (distribution is "_xlfn.EXPON.DIST" or "_xlfn.WEIBULL.DIST") { return CalcExponentialOrWeibullSelector(distribution, operands); }
        if (inverse)
        {
            const string inverseFunction = "_xlfn.NORM.INV";
            var native = NativeCall(inverseFunction, operands);
            var mean = operands[1].Length == 0 ? "0" : $"({operands[1]})";
            var deviation = operands[2].Length == 0 ? "0" : $"({operands[2]})";
            var scaled = $"{inverseFunction}({operands[0]},{mean}/{deviation},1)*{deviation}";
            // Scaling can recover a finite quantile after the native product overflows.
            // A deviation above one keeps the scaled mean finite. Keep the native error if scaling also fails.
            return $"IFERROR({native},IFERROR(IF({deviation}*1>1,{scaled},NA()),{native}))";
        }
        var calculation = NativeCall(distribution ?? (call.Name == "IFNA" ? "_xlfn.IFNA" : call.Name), operands);
        if ((call.Name is "MOD" or "LOG" or "POWER") && operands.Length == 2)
        {
            var (start, end) = Unwrap(call.Arguments[0]);
            if (end != start + 1 || tokens[start].Area is null)
            {
                // Calc's XLSX import can pick the right operand error over an eager left operand.
                return PreserveEagerOperandError(call.Arguments[0], operands[0], calculation, null);
            }
        }
        return calculation;
    }

    private string? CalcOrderedLogicalSelector(MappedCall call, string[] operands)
    {
        List<string> native = [];
        List<string> expressions = [];
        for (var index = 0; index < operands.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var (literal, computed, reference) = ClassifyLogicalArgument(call.Arguments[index]);
            if (computed) { return null; }
            (literal || reference ? native : expressions).Add(operands[index]);
        }
        // Calc's XLSX reader takes errors from the logical argument stack, last first.
        // Source evaluation outside an error handler returns expression errors before reading references.
        expressions.Reverse();
        native.AddRange(expressions);
        return NativeCall(call.Name, native);
    }

    private string? CalcSelectorArgument((int Start, int End) argument)
    {
        var output = new StringBuilder();
        for (var index = argument.Start; index < argument.End; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.CalcSelector is { } native) { token = token with { Text = native }; }
            if (token.Text.Length == 0 || !token.Text.StartsWith('"') && token.Text.Contains(LetOpen, StringComparison.Ordinal)) { return null; }
            AppendToken(output, token);
        }
        return output.ToString();
    }

    private bool SelectorReadsFixedName(string expression)
    {
        if (namedSelectorDefinition is not { } definition) { return false; }
        if (!expression.StartsWith(OffsetReferenceStart))
        { return lookupNames.ResolveBounds(expression, context.Sheet) is { Rows: 1, Columns: 1 }; }
        var slot = int.Parse(expression.AsSpan(1, expression.Length - 2), CultureInfo.InvariantCulture);
        return slot >= 0 && definedOffsetAnchors is not null
            && lookupNames.SelectorReadsFixedCell(definition, context.Sheet, definedOffsetAnchors[slot]);
    }

    private bool PositionHasFixedContext(string expression)
    {
        for (var index = 0; index < expression.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var start = index;
            var character = expression[index];
            if (character == OffsetReferenceStart)
            {
                var end = expression.IndexOf(OffsetReferenceEnd, index + 1);
                if (!SelectorReadsFixedName(expression[index..(end + 1)])) { return false; }
                index = end + 1;
            }
            else if (character is '"' or '\'')
            {
                SkipQuoted(expression, ref index);
                if (character != '\'' || index + 1 >= expression.Length || expression[index] != '!') { continue; }
                index++;
                if (expression[index] == '$') { continue; }
                while (index < expression.Length && IdentifierCharacter(expression[index])) { index++; }
                if (!SelectorReadsFixedName(expression[start..index])) { return false; }
            }
            else if (IdentifierCharacter(character))
            {
                while (index < expression.Length && IdentifierCharacter(expression[index])) { index++; }
                if (index >= expression.Length || expression[index] != '(') { continue; }
                var function = expression.AsSpan(start, index - start);
                if (function.SequenceEqual("INDIRECT") || index + 1 < expression.Length && expression[index + 1] == ')'
                    && (function is "ROW" or "COLUMN" or "SHEET" or "_xlfn.SHEET")) { return false; }
            }
            else { index++; }
        }
        return true;
    }

    private OffsetOperand? ReadOffsetReference((int Start, int End) argument, bool allowList, ReferenceOperandRole consumer)
    {
        var (first, last) = Unwrap(argument);
        if (last == first + 1)
        {
            var token = tokens[first];
            if (token.OffsetChoice is { } choice) { return new(null, choice); }
            if (token.DefinedName)
            {
                if (namedReferenceSelector && consumer != ReferenceOperandRole.Cell && !token.Text.Contains('!'))
                { return new(DeferDefinedOffsetAnchor(token.Text), null); }
                if (consumer is ReferenceOperandRole.Database or ReferenceOperandRole.Cell && lookupNames.BindMatchingRange(token.Text, context.Sheet,
                    bindWorkbookScope: true, qualifyLocal: namedDefinition, allowComputedReference: consumer == ReferenceOperandRole.Database) is { } bound)
                { return new(bound.Reference, null); }
            }
            return token.OffsetReference || validationOffsetList && token.DefinedName || token.Area is { } area && SameWorksheet(area)
                ? new OffsetOperand(TokenText((first, last)), null) { ReferenceCall = token.ReferenceCall, ScalarCell = token.ScalarCell } : null;
        }
        // Only explicit same-sheet operands form a portable reference list,
        // range or intersection. A list needs its parentheses inside INDEX.
        string? sheet = null;
        string? operation = null;
        var hasOperand = false;
        var singleCells = true;
        List<string>? areas = namedReferenceSelector && allowList ? [] : null;
        for (var index = first; index < last; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.GroupEnd > index || token.Text == ")") { continue; }
            if (token.Area is { } reference && SameWorksheet(reference))
            {
                var identity = reference.First.Sheet ?? context.Sheet ?? "";
                if (sheet is not null && !string.Equals(sheet, identity, StringComparison.OrdinalIgnoreCase)) { return null; }
                sheet = identity;
                singleCells &= IsSingleCell(reference);
                if (hasOperand) { return null; }
                areas?.Add(token.Text);
                hasOperand = true;
                continue;
            }
            if (!hasOperand || token.Text is not (" " or ":") && !(allowList && token.UnionOperator)
                || operation is not null && (operation != token.Text || operation == ":")) { return null; }
            operation = token.Text;
            hasOperand = false;
        }
        if (!hasOperand || operation is null || operation == ":" && !singleCells) { return null; }
        if (operation == "," && areas?.Any(static reference => reference.StartsWith(OffsetReferenceStart)) == true)
        { return new OffsetOperand(null, null) { RelativeAreas = areas }; }
        return new("(" + TokenText((first, last)) + ")", null);
    }
}
