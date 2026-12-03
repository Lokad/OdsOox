using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal readonly record struct DefinedOffsetAnchor(string Name, string? Sheet);
internal readonly record struct DefinedOffsetRange(ValidationListRange Range, string Expression, bool CallerIndirect);

internal sealed partial class OpenFormula
{
    // XML input cannot contain these delimiters. The owner replaces them before writing XML.
    private const char OffsetReferenceStart = '\u0001';
    private const char OffsetReferenceEnd = '\u0002';
    private const string IndirectR1C1Suffix = ",FALSE())";
    private List<DefinedOffsetAnchor>? definedOffsetAnchors;
    private List<DefinedOffsetRange>? definedOffsetRanges;
    public IReadOnlyList<DefinedOffsetAnchor>? DefinedOffsetAnchors => definedOffsetAnchors;
    public IReadOnlyList<DefinedOffsetRange>? DefinedOffsetRanges => definedOffsetRanges;

    private string? CompileOffset(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 3 or > 5 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var array = authoredArray || frames.Exists(static frame => frame.Mapped?.Name == "SUMPRODUCT");
        if (validationRange && !validationOffsetList || InAuthoredArrayCalculation() && !array)
        { return UnsupportedReference("This array or validation context has no qualified OFFSET mapping."); }

        var (first, last) = Unwrap(arguments[0]);
        var sourceError = FailedReferenceSourceError(arguments[0]);
        var missingCell = ReadAbsentWorksheetCell(arguments[0]) == MissingCell;
        var brokenAnchor = IsSavedReferenceError(arguments[0]);
        if ((sourceError is ReferenceErrorFormula or "#NAME?" || brokenAnchor || missingCell && IsDirectAbsentOffsetCell(arguments[0]))
            && TryCompileFailedOffsetChoice(call, remaining, sourceError, missingCell, out var selectedError))
        { return selectedError; }
        if (sourceError is not null)
        {
            string? positionError = null;
            var invalidDimension = false;
            for (var index = 1; index < arguments.Count; index++)
            {
                var argument = Unwrap(arguments[index]);
                if (argument.Start == argument.End) { continue; }
                if (TrySignedNumericLiteral(argument, out var value) && value == Math.Truncate(value))
                {
                    invalidDimension |= index >= 3 && value < 1;
                    continue;
                }
                if (ReferencePositionError(argument) is not { } error)
                { return UnsupportedReference("OFFSET on a failed reference requires fixed positions and dimensions or qualified scalar IF geometry."); }
                positionError ??= error;
            }
            if (!InspectsReferenceOperandError(out _)) { return sourceError; }
            if (positionError is not null) { return positionError; }
            // Calc displays the failed reference but an inspector observes OFFSET's
            // illegal argument, or illegal geometry when either dimension is nonpositive.
            return sourceError is ReferenceErrorFormula or "#NAME?"
                ? (invalidDimension ? InvalidIndexAreaFormula : InvalidReferenceArgumentFormula)
                : sourceError;
        }
        var name = last == first + 1 && tokens[first].DefinedName;
        var databaseOperand = InnermostMappedCall() is { } consumer && IsDatabaseFunction(consumer.Name)
            || ReferenceOperand() == ReferenceOperandRole.Database;
        var boundName = databaseOperand && name && (!namedDefinition || tokens[first].Text.Contains('!'))
            ? lookupNames.BindMatchingRange(tokens[first].Text, context.Sheet,
                bindWorkbookScope: true, qualifyLocal: namedDefinition, allowComputedReference: true) : null;
        if (missingCell)
        {
            for (var index = 1; index < arguments.Count; index++)
            {
                var argument = arguments[index];
                if (argument.Start == argument.End) { continue; }
                var bound = index is 1 or 3 ? 1048576 : 16384;
                if (!TrySignedNumericLiteral(argument, out var value) || value != Math.Truncate(value)
                    || value < (index <= 2 ? -bound : 1) || value > bound)
                { return UnsupportedReference("OFFSET on an absent worksheet requires fixed, in-bounds positions and positive dimensions or qualified scalar IF geometry."); }
            }
            return ReferenceErrorFormula;
        }
        var possible = brokenAnchor ? new OffsetOperand(InvalidReferenceArgument, null)
            : name ? new OffsetOperand(boundName?.Reference ?? Argument(arguments[0]), null)
                : ReadOffsetReference(arguments[0], allowList: false, databaseOperand ? ReferenceOperandRole.Database : ReferenceOperandRole.Offset);
        if (possible is not { } anchor || validationOffsetList && !(last == first + 1 && (name || tokens[first].Area is not null || tokens[first].OffsetReference)))
        { return UnsupportedReference("OFFSET requires a contiguous worksheet reference, a defined name or a reference-form INDEX, IF, CHOOSE or OFFSET anchor."); }
        if (validationOffsetList && frames.Count == 1 && !KnownOne(3) && !KnownOne(4))
        { return UnsupportedReference("An OFFSET list must return one row or column; the rule is omitted."); }
        call.VectorListReference = validationBareSelector && (KnownOne(3) || KnownOne(4)
            || arguments.Skip(3).All(static argument => argument.Start == argument.End) && IsVectorListReference(arguments[0]));

        var translated = new string[arguments.Count];
        // CELL TYPE checks both the address and contents of the result. Share
        // the scalar geometry while keeping the native OFFSET as a reference.
        var inputs = !array && anchor.Choice is null && ReferenceOperand() == ReferenceOperandRole.Cell
            && frames.Exists(frame => frame.Mapped is { Name: "CELL", Arguments: [var property] }
                && ReadCellProperty(property) == CellProperty.Type)
            ? new LetOperand?[translated.Length] : null;
        if (name && namedDefinition && !validationOffsetList && boundName is null)
        { anchor = new(DeferDefinedOffsetAnchor(tokens[first].Text), null); }
        List<string> laterErrors = [];
        for (var index = translated.Length - 1; index > 0; index--)
        {
            var argument = arguments[index];
            if (HasCalcArrayArgument(argument))
            { return UnsupportedReference("OFFSET positions and dimensions require scalar operands."); }
            if (CompilePosition(argument, index) is not { } position) { return null; }
            translated[index] = position;
        }
        if (brokenAnchor)
        {
            // Illegal dimensions take precedence over the saved reference error.
            // The evaluated geometry can still supply an earlier error.
            if (arguments.Skip(1).All(argument => argument.Start == argument.End || TrySignedNumericLiteral(argument, out _)))
            {
                return arguments.Skip(3).Any(argument => TrySignedNumericLiteral(argument, out var value) && value <= 0)
                    ? InvalidIndexAreaFormula : InvalidReferenceArgumentFormula;
            }
            var scope = CalendarScope(call, "Offset");
            var geometry = scope.Bind("geometry", string.Join("+", translated.Skip(1).Where(static position => position.Length > 0)
                .Select(static position => "(" + position + ")")));
            var failure = scope.Finish(call, $"IF(ISERROR({geometry}),{geometry},{InvalidReferenceArgumentFormula})");
            CheckNesting(failure, call.Name);
            return failure;
        }

        var changesGeometry = translated[1] != "0" || translated[2] != "0"
            || translated.Length >= 4 && translated[3].Length != 0 || translated.Length == 5 && translated[4].Length != 0;
        var checkGeometry = array && changesGeometry;
        var computedReference = last == first + 1 && (tokens[first].OffsetReference
            || boundName is { Bounds: null }
            || databaseOperand && namedDefinition && name && lookupNames.IsComputedReference(tokens[first].Text, context.Sheet));
        if ((array || databaseOperand) && !changesGeometry && computedReference)
        {
            // Zero displacement and inherited size preserve a computed reference.
            // A second reference operation can change a selector's error on import.
            call.OffsetChoice = tokens[first].OffsetChoice;
            return name ? anchor.Formula : Argument(arguments[0]);
        }
        var expression = WriteOffsetReference(call, anchor, reference =>
        {
            translated[0] = reference;
            var native = NativeCall(call.Name, translated);
            if (!checkGeometry) { return native; }
            // Inspect reference identity before interpreting an error as invalid
            // geometry. OFFSET can address cells that themselves contain errors.
            var errors = laterErrors.Count == 0 ? "" : $",NOT({NativeCall("OR", laterErrors)})";
            if (computedReference)
            {
                // An evaluated selector error precedes geometry coercion in Calc.
                // Return it before another OFFSET can replace it with a type error.
                var invalid = $"NOT(ISREF({native}))";
                if (errors.Length != 0) { invalid = $"AND({invalid}{errors})"; }
                return $"IF(ISREF({reference}),IF({invalid},#VALUE!,{native}),{reference})";
            }
            return $"IF(AND(ISREF({reference}),NOT(ISREF({native})){errors}),#VALUE!,{native})";
        });
        if (inputs is not null && inputs.Any(input => input.HasValue)) { call.ReferenceCall = new(call.Name, translated, inputs); }
        CheckNesting(expression, call.Name);
        return expression;

        bool KnownOne(int slot)
        {
            if (arguments.Count > slot && arguments[slot].Start != arguments[slot].End)
            { return TrySignedNumericLiteral(arguments[slot], out var literal) && literal == 1; }
            if (tokens[first].Area is not { } rectangle) { return false; }
            var a = rectangle.First;
            var b = rectangle.Last;
            return slot == 3 ? a.Row != 0 && a.Row == b.Row && a.FixedRow == b.FixedRow
                : a.Column != 0 && a.Column == b.Column && a.FixedColumn == b.FixedColumn;
        }

        string? CompilePosition((int Start, int End) argument, int index)
        {
            var dimension = index > 2;
            if (argument.Start == argument.End) { return dimension ? "" : "0"; }
            if (TrySignedNumericLiteral(argument, out var literal) && literal == Math.Truncate(literal))
            { return dimension && literal < 0 ? "0" : Argument(argument); }

            var text = Argument(argument);
            var operand = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
            var bound = index is 1 or 3 ? "1048577" : "16385";
            if (operand is null && !text.Contains(LetOpen, StringComparison.Ordinal))
            {
                var (start, end) = Unwrap(argument);
                var deferred = end == start + 1 && (tokens[start].Area is not null || tokens[start].Text.StartsWith('"'));
                var knownNumeric = IsNumericOperand(argument);
                var numeric = knownNumeric ? $"({text})" : $"1*({text})";
                var position = OffsetPosition(numeric, dimension, bound, null);
                var coercion = numeric;
                if (!knownNumeric)
                {
                    position = OffsetLogicals(text, position);
                    coercion = OffsetLogicals(text, numeric);
                }
                var error = $"ISERROR({coercion})";
                if (deferred)
                {
                    // Calc reads errors from reference and text operands in
                    // reverse argument order, after evaluating expressions.
                    // Defer this error unless a later operand has priority.
                    var fallback = laterErrors.Count == 0 ? text
                        : $"IF({NativeCall("OR", laterErrors)},{(dimension ? "1" : "0")},{text})";
                    position = $"IF({error},{fallback},{position})";
                }
                laterErrors.Add(error);
                if (inputs is not null) { inputs[index] = new(new([], position), false); }
                return position;
            }

            // Keep OFFSET outside LET so its consumers receive a reference.
            var scope = new LetScope(CalendarPrefix(call, "_xlpm.of." + Dimension(index) + ".", nested: true), inputs is not null);
            var raw = BindOffsetInput(scope, operand, text);
            var value = scope.Bind("v", OffsetLogicals(raw, $"1*({raw})"));
            var result = OffsetPosition(value, dimension, bound, scope);
            var formula = scope.Finish(result, logical: false, out var program);
            if (validationOffsetList && !validationOffsetSelector)
            {
                if (NameValidationOffsetGeometry(formula) is not { } helper) { return null; }
                laterErrors.Add($"ISERROR({helper})");
                return helper;
            }
            if (inputs is not null && program is not null) { inputs[index] = new(program, false); }
            else { usesOffsetArgumentScope = true; }
            laterErrors.Add(operand?.Program.OffsetErrorProbe ?? $"ISERROR({formula})");
            return formula;
        }
    }

    private bool IsCompleteOffset((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first].OffsetReference;
    }

    private string CompileOffsetArraySum(MappedCall call)
    {
        // Calc counts Boolean cells in authored arrays. Use the same coercion
        // as SUMPRODUCT and bind each source once before inspecting its values.
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.oa.", nested: true), InLetComposition());
        var operands = new string[call.Arguments.Count];
        for (var index = 0; index < operands.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            var text = TokenText(argument);
            operands[index] = IsCompleteOffset(argument)
                ? CoerceSumProductOperand(scope.Bind("a" + Dimension(index), text)) : text;
        }
        var expression = scope.Finish(call, NativeCall(call.Name, operands));
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string BindOffsetInput(LetScope scope, LetOperand? operand, string text)
    {
        if (operand is { } generated)
        {
            foreach (var declaration in generated.Program.Declarations)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                scope.BindName(declaration.Name, declaration.Value);
            }
        }
        return scope.Bind("raw", operand?.Result ?? text);
    }

    private string DeferDefinedOffsetAnchor(string text)
    {
        var position = 0;
        var sheet = text[0] == '\'' ? Quoted(text, ref position) : null;
        var name = sheet is null ? text : text[(position + 1)..];
        definedOffsetAnchors ??= [];
        var marker = OffsetReferenceMarker(definedOffsetAnchors.Count);
        definedOffsetAnchors.Add(new(name, sheet));
        return marker;
    }

    private string DeferDefinedOffsetRange(ValidationListRange range, string expression, bool callerIndirect)
    {
        definedOffsetRanges ??= [];
        var marker = OffsetReferenceMarker(~definedOffsetRanges.Count);
        definedOffsetRanges.Add(new(range, expression, callerIndirect));
        return marker;
    }

    internal static string BindNamedOffsetRange(DefinedOffsetRange reference, bool referenceSelector, bool compact, bool r1c1)
    {
        if (!reference.CallerIndirect) { return reference.Expression; }
        var range = reference.Range;
        if (referenceSelector && (Displacement(range.First) != default || Displacement(range.Last) != default))
        {
            // OFFSET checks each displacement against the grid without evaluating ROW or COLUMN in a reference-valued name.
            var firstEndpoint = ShiftedEndpoint(range.First);
            var native = range.UsesRangeSyntax ? firstEndpoint + ":" + ShiftedEndpoint(range.Last) : firstEndpoint;
            // The reference test preserves errors in the referenced cells. Both readers report #REF for the empty address.
            return $"IF(ISREF({native}),{native},INDIRECT(\"\"))";
        }
        if (!compact) { return reference.Expression; }
        if (r1c1 || range.HasRelativeAxes || range.First.Row == 0 || range.First.Column == 0 || range.Last.Row == 0 || range.Last.Column == 0)
        {
            // Preserve R1C1 when the address encodes a caller displacement or a whole axis.
            return string.Concat(reference.Expression.AsSpan(0, reference.Expression.Length - IndirectR1C1Suffix.Length), ",0)");
        }
        var first = range.First.AbsoluteAddress();
        var address = range.UsesRangeSyntax ? first + ":" + range.Last.AbsoluteAddress() : first;
        return $"INDIRECT(\"{address}\")";

        string ShiftedEndpoint(LocalValidationOffset offset)
        {
            var (rows, columns) = Displacement(offset);
            var anchor = offset with { Row = offset.FixedRow ? offset.Row : 0, Column = offset.FixedColumn ? offset.Column : 0 };
            var caller = $"INDIRECT(\"{anchor.R1C1()}\"{(compact ? ",0)" : IndirectR1C1Suffix)}";
            return (rows, columns) == default ? caller : $"OFFSET({caller},{Dimension(rows)},{Dimension(columns)})";
        }

        static (int Rows, int Columns) Displacement(LocalValidationOffset offset)
            => (offset.FixedRow ? 0 : offset.Row, offset.FixedColumn ? 0 : offset.Column);
    }

    private static string OffsetReferenceMarker(int index)
        => OffsetReferenceStart + index.ToString(CultureInfo.InvariantCulture) + OffsetReferenceEnd;

    internal static string? ReplaceOffsetReferences(string expression, ConversionContext context, string limitMessage,
        Func<int, string?> resolve)
        => ReplaceOffsetReferences(expression, context, limitMessage, resolve, null);

    internal static string? ReplaceOffsetReferences(string expression, ConversionContext context, string limitMessage,
        Func<int, string?> resolve, Func<int, string?>? resolveCompact)
    {
        var firstMarker = expression.IndexOf(OffsetReferenceStart);
        if (firstMarker < 0) { return expression; }
        var formula = new StringBuilder(expression.Length);
        var (result, exceedsLimit) = Bind(resolve);
        if (exceedsLimit && resolveCompact is not null)
        {
            formula.Clear();
            (result, exceedsLimit) = Bind(resolveCompact);
        }
        if (exceedsLimit) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, limitMessage); }
        return result;

        (string? Expression, bool ExceedsLimit) Bind(Func<int, string?> reference)
        {
            var marker = firstMarker;
            var start = 0;
            while (marker >= 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var end = expression.IndexOf(OffsetReferenceEnd, marker + 1);
                var index = int.Parse(expression.AsSpan(marker + 1, end - marker - 1), CultureInfo.InvariantCulture);
                if (reference(index) is not { } address) { return (null, false); }
                if (formula.Length + (long)(marker - start) + address.Length > MaxFormulaLength) { return (null, true); }
                formula.Append(expression.AsSpan(start, marker - start)).Append(address);
                start = end + 1;
                marker = expression.IndexOf(OffsetReferenceStart, start);
            }
            if (formula.Length + (long)expression.Length - start > MaxFormulaLength) { return (null, true); }
            formula.Append(expression.AsSpan(start));
            return (formula.ToString(), false);
        }
    }

    // Inspect logical spellings without catching an error from an earlier
    // geometry argument while Calc evaluates a later argument.
    private static string OffsetLogicals(string raw, string numeric)
        => $"IF(TRIM({raw})=\"TRUE\",1,IF(TRIM({raw})=\"FALSE\",0,{numeric}))";

    private static string OffsetPosition(string number, bool dimension, string bound, LetScope? scope)
    {
        // Cap unusable magnitudes before scaling. A zero dimension makes
        // native OFFSET reject backwards ranges.
        var magnitude = Bind("m", dimension ? $"MAX(0,MIN({bound},{number}))" : $"MIN({bound},ABS({number}))");
        var nearest = Bind("n", $"ROUND({magnitude},0)");
        var below = $"SIGN(STANDARDIZE({magnitude},{nearest},1))<0";
        var scale = Bind("scale", $"POWER(10,14-INT(LOG10(MAX(0.1,{nearest}-1))))");
        var crosses = RoundAcrossInteger(magnitude, $"({nearest}-1)", scale);
        // In the worksheet range, only these exponent transitions can make
        // Calc round upward before the ordinary decimal half-step.
        // The offsets are five, six and nine binary steps below their decade.
        var decadeOffset = $"IF({nearest}=1000,5*POWER(2,-43),IF({nearest}=100000,6*POWER(2,-36),IF({nearest}=1000000,9*POWER(2,-33),0)))";
        var crossesDecade = $"SIGN(STANDARDIZE({magnitude},{nearest}-({decadeOffset}),1))>=0";
        var whole = $"({nearest}-IF({below},--NOT(OR({crosses},{crossesDecade})),0))";
        return dimension ? whole : $"SIGN({number})*{whole}";

        string Bind(string name, string value) => scope?.Bind(name, value) ?? value;
    }

    private bool HasMultipleOffsetScopes(string expression)
    {
        // Calc can leave bindings unresolved after the first imported LET.
        var found = false;
        for (var index = 0; index < expression.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (expression[index] is '"' or '\'')
            {
                SkipQuoted(expression, ref index);
                continue;
            }
            if (expression.AsSpan(index).StartsWith(LetOpen, StringComparison.Ordinal))
            {
                if (found) { return true; }
                found = true;
                index += LetOpen.Length;
                continue;
            }
            index++;
        }
        return false;
    }
}
