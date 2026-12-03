namespace Lokad.OdsOox;

[Flags]
internal enum WorksheetFormulaFeatures { None = 0, WorkbookCount = 1, SheetIndices = 2, SheetAddresses = 4, DynamicArrays = 8 }

internal sealed partial class OpenFormula
{
    internal const string GeneratedSheetCountName = "_OdsOox.GeneratedSheetCount";
    internal const string GeneratedSheetIndicesName = "_OdsOox.GeneratedSheetIndices";

    private static bool IsReferenceQuery(string? name) => name is "SHEET" or "SHEETS" or "AREAS";
    private bool InReferenceQuery() => frames.Exists(static frame => IsReferenceQuery(frame.Mapped?.Name));

    private sealed record SheetSelection(LetProgram? Program);

    private bool InReferenceQueryBranch() => ReferenceQueryConsumer(throughIndex: false) is not null;

    private MappedCall? ReferenceQueryConsumer(bool throughIndex)
        => ReferenceQueryConsumer(throughIndex, includeFrequency: false);

    private MappedCall? ReferenceQueryConsumer(bool throughIndex, bool includeFrequency)
    {
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var frame = frames[index];
            if (!frame.Function) { continue; }
            var name = frame.Mapped?.Name;
            if (IsReferenceQuery(name) || includeFrequency && name == "FREQUENCY") { return frame.Mapped; }
            if (name is "IFERROR" or "IFNA" || name is "IF" or "CHOOSE" && frame.Separators > 0) { continue; }
            // INDEX consumes a reference in its first argument. Selection
            // positions may use scalar names independently of that reference.
            if (throughIndex && tokens[frame.Opening].Text == "INDEX(" && frame.Separators == 0) { continue; }
            return null;
        }
        return null;
    }

    private void TrackReferenceOperators(MappedCall? consumer, bool concatenation, int change)
    {
        if (change == 0) { return; }
        if (consumer is not null && IsReferenceQuery(consumer.Name)) { consumer.ExplicitReferenceOperators += change; }
        else if (ReferenceQueryConsumer(throughIndex: false) is { } query) { query.NestedReferenceOperators += change; }
        else if (concatenation && consumer?.Name != "FREQUENCY"
            && ReferenceQueryConsumer(throughIndex: true, includeFrequency: true) is { Name: "AREAS" or "FREQUENCY" } listQuery)
        { listQuery.NestedReferenceOperators += change; }
    }

    private (SheetSelection? Selection, bool Scalar, bool SingleSheet) CompileSheetSelection(MappedCall call)
    {
        if (call.Name is not ("IF" or "CHOOSE" or "IFERROR" or "IFNA") || !InReferenceQuery())
        { return default; }

        var errorSelector = call.Name is "IFERROR" or "IFNA";
        var arguments = call.Arguments;
        var primary = arguments[0];
        var scalarPrimary = IsScalar(primary);
        var scalar = scalarPrimary && arguments.Skip(1).All(IsScalar);
        var eligible = call.Name switch
        {
            "IF" => arguments.Count is 2 or 3,
            "CHOOSE" => arguments.Count >= 2,
            _ => arguments.Count == 2
        };
        var array = InArrayCalculation();
        var singleSheet = eligible && primary.Start != primary.End && !array && scalarPrimary
            && (scalar || arguments.Skip(1).All(IsSingleSheet));
        if (!InReferenceQueryBranch()) { return (null, scalar, singleSheet); }
        var projected = arguments.Select(SheetOperand).ToArray();
        if (!errorSelector && projected.All(selection => selection is null)) { return (null, scalar, singleSheet); }
        if (!eligible || primary.Start == primary.End || !scalarPrimary || array
            || projected.Any(selection => selection is { Program: null })
            || errorSelector && arguments[1].Start == arguments[1].End)
        { return (new(null), scalar, singleSheet); }

        var operands = arguments.Select((argument, index) => projected[index]?.Program is { } program
            ? new LetOperand(program, false) : GeneratedLetOperand(argument)).ToArray();
        var optionalBindings = MaxLetBindings - 1 - operands.Sum(operand => operand?.Program.Declarations.Count ?? 0);
        if (optionalBindings < 0) { return (new(null), scalar, singleSheet); }

        // Native IFERROR and IFNA lose the selected reference in Excel. Bind
        // the test, leaving its actual branches in reference-producing positions.
        var selector = CalendarPrefix(call, "_xlpm.sh.", true) + "pick";
        List<LetDeclaration> bindings = [];
        var test = Read(0, null);
        var condition = call.Name switch
        {
            "IFERROR" => $"--ISERROR({test})",
            "IFNA" => $"--ISNA({test})",
            "IF" => $"IF({test},1,0)",
            _ => $"TRUNC({test})"
        };
        bindings.Add(new(selector, condition));
        string result;
        if (call.Name == "CHOOSE")
        {
            var choices = new string[arguments.Count - 1];
            for (var i = 1; i < arguments.Count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                choices[i - 1] = Read(i, i);
            }
            result = $"CHOOSE({selector},{string.Join(',', choices)})";
        }
        else
        {
            var selected = Read(1, 1);
            var alternate = errorSelector ? test : arguments.Count == 3 ? Read(2, 0) : "FALSE()";
            result = $"IF({selector},{selected},{alternate})";
        }
        return (new(new(bindings, result)), scalar, singleSheet);

        string Read(int index, int? position)
        {
            var argument = arguments[index];
            if (operands[index] is not { } operand) { return Argument(argument); }
            if (position is not { } branch)
            {
                bindings.AddRange(operand.Program.Declarations);
                return operand.Result;
            }
            var suffix = Dimension(branch);
            var condition = $"IFERROR({selector}={suffix},FALSE())";
            if (optionalBindings == 0)
            {
                AppendGuardedBindings(bindings, operand.Program, condition);
                return operand.Result;
            }
            var guard = selector + "g" + suffix;
            bindings.Add(new(guard, condition));
            optionalBindings--;
            AppendGuardedBindings(bindings, operand.Program, guard, guardIsBinding: true);
            return BindRepeatedSheetValue(bindings, argument, operand.Result, guard, selector + "v" + suffix, ref optionalBindings);
        }

        bool IsScalar((int Start, int End) argument)
        {
            if (argument.Start == argument.End) { return true; }
            var (first, last) = Unwrap(argument);
            return last == first + 1 && tokens[first].ScalarSheetSelector || IsScalarTest(argument);
        }

        bool IsSingleSheet((int Start, int End) argument)
        {
            var (first, last) = Unwrap(argument);
            if (last == first + 1 && (tokens[first].SingleSheetSelector
                || tokens[first].Area is { } area && SameWorksheet(area))) { return true; }
            return IsScalar(argument);
        }
    }

    private string BindRepeatedSheetValue(List<LetDeclaration> bindings, (int Start, int End) argument,
        string value, string guard, string name, ref int optionalBindings)
    {
        // The sheet query uses the selected expression for both lookup and
        // error handling. A value branch can share that work through a binding.
        if (optionalBindings == 0) { return value; }
        var (first, last) = Unwrap(argument);
        if (last != first + 1 || tokens[first] is not { MayReturnReference: false, Numeric: true })
        { return value; }

        var guarded = $"IF({guard},{value},0)";
        var declarationLength = name.Length + guarded.Length + 2;
        if (declarationLength + name.Length * 2 >= value.Length * 2) { return value; }
        bindings.Add(new(name, guarded) { GuardBinding = guard });
        optionalBindings--;
        return name;
    }

    private SheetSelection? SheetOperand((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 ? tokens[first].SheetSelection : null;
    }

    private string CompileSheetIfNa(MappedCall call)
    {
        RequireArguments(call, 2);
        return NativeCall("_xlfn.IFNA", call.Arguments.Select(Argument));
    }

    private string CompileSheetChoice(MappedCall call)
    {
        var original = TokenText((call.Opening, tokens.Count)) + ")";
        if (call.Arguments.Count < 2) { return original; }
        var selector = GeneratedLetOperand(call.Arguments[0]) ?? GeneratedLetArithmetic(call.Arguments[0]);
        if (selector is { } index && index.Program.Declarations.Count < MaxLetBindings)
        {
            // The selector is scalar. Leave every choice as a reference-producing
            // argument so that the selected branch keeps its native reference type.
            var position = CalendarPrefix(call, "_xlpm.sh.", true) + "choice";
            var alternatives = string.Join(',', call.Arguments.Skip(1).Select(Argument));
            call.GeneratedLet = new([.. index.Program.Declarations, new(position, index.Result)], $"CHOOSE({position},{alternatives})");
        }
        return original;
    }

    private string? CompileSheetFunction(MappedCall call)
    {
        var count = call.Name == "SHEETS";
        if (call.HasExplicitReferenceOperator || count && call.Arguments.Count > 1)
        { return CompileSheetSpanQuery(call, count); }
        var native = "_xlfn." + call.Name;
        var omitted = call.Arguments is [{ Start: var start, End: var end }] && start == end;
        if (count && omitted)
        {
            worksheetFeatures |= WorksheetFormulaFeatures.WorkbookCount;
            return $"({native}()-{GeneratedSheetCountName})";
        }
        var scope = CalendarScope(call, "Sheet");
        if (omitted) { return Finish(AuthoredIndex(scope.Bind("index", native + "()"))); }

        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        var (first, last) = Unwrap(argument);
        var token = tokens[first];
        var operand = Argument(argument);
        var nativeCall = $"{native}({operand})";
        if (last == first + 1)
        {
            if (token.Text == ReferenceErrorFormula) { return ReferenceErrorFormula; }
            if (token.ResolvedReferenceError || !count && token.AbsentWorksheetError) { return token.Text; }
            if (token.Text == "#REF!") { return count ? ReferenceErrorFormula : InvalidReferenceArgumentFormula; }
            if (IsError(token.Text)) { return nativeCall; }
            if (token.Area is not null || token.ScalarCell)
            {
                if (!count) { return Finish(AuthoredIndex(scope.Bind("index", nativeCall))); }
                if (token.Area is not { } area || SameWorksheet(area)) { return nativeCall; }
                var size = scope.Bind("size", nativeCall);
                var firstSheet = scope.Bind("first", $"_xlfn.SHEET({operand})");
                return Finish(AuthoredSpan(firstSheet, size));
            }
            if (count && token.Text.StartsWith('"')) { return "#VALUE!"; }
        }

        if (token.MayReturnReference)
        {
            // Calc can dereference a computed reference when assigning a LET variable.
            // Try the native call on the original operand and classify errors only on failure.
            if (HasUnqualifiedSheetSelection(first, last)) { return UnqualifiedSheetSelection(call); }
            if (GeneratedSheetOperand(argument) is { } projected)
            {
                // Lift the selector's existing bindings, while leaving its
                // reference-producing result in the native functions' arguments.
                var reference = LiftSheetReference(scope, projected);
                if (token.SheetSelection is not null || projected.Program.Declarations.Count <= MaxLetBindings - (count ? 3 : 2))
                { return BoundReference(reference, shareError: true); }
                return Finish($"IFERROR({UnboundReference(reference)},{ReferenceError(reference, "#VALUE!")})");
            }

            if (operand.Contains(LetOpen, StringComparison.Ordinal))
            {
                var fallback = scope.Bind("fallback", operand);
                var error = scope.Finish(ReferenceError(fallback, "#VALUE!"), logical: false, out _);
                var unbound = $"IFERROR({UnboundReference(operand)},{error})";
                CheckNesting(unbound, call.Name);
                return unbound;
            }
            return BoundReference(operand, shareError: false);
        }

        var value = scope.Bind("value", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var scalar = "#VALUE!";
        if (!count)
        {
            var index = scope.Bind("index", $"IF(ISTEXT({value}),IFERROR({native}({value}),#VALUE!),#VALUE!)");
            scalar = ExcludeGeneratedSheet(index);
        }
        return Finish($"IF(ISERROR({value}),{value},{scalar})");

        string BoundReference(string reference, bool shareError)
        {
            var nativeValue = scope.Bind("result", $"{native}({reference})");
            var result = count ? AuthoredCount(scope, "first", reference, nativeValue, includeZero: false) : ExcludeGeneratedSheet(nativeValue);
            // Only the native call needs a reference. The error path examines
            // the selected value, so it can share a binding after lookup fails.
            var error = shareError ? scope.Bind("fallback", $"IF(ISERROR({nativeValue}),{reference},0)") : reference;
            return Finish($"IFERROR({result},{ReferenceError(error, "#VALUE!")})");
        }

        string Finish(string result)
        {
            var formula = scope.Finish(call, result);
            CheckNesting(formula, call.Name);
            return formula;
        }

        string ExcludeGeneratedSheet(string index)
            => $"IF(ISNUMBER(MATCH({index},{GeneratedSheetIndicesName},0)),#VALUE!,{AuthoredIndex(index)})";

        string UnboundReference(string reference)
        {
            var value = $"{native}({reference})";
            if (!count) { return ExcludeGeneratedSheet(value); }
            var firstSheet = $"_xlfn.SHEET({reference})";
            return $"IF({value}=1,1,{AuthoredSpan(firstSheet, value)})";
        }
    }

    private string? CompileAreaCount(MappedCall call)
    {
        RequireArguments(call, 1);
        if (call.HasNestedReferenceOperator)
        { return UnsupportedReference("AREAS requires reference operators to occupy its complete argument."); }
        var scope = CalendarScope(call, "Areas");
        var argument = call.Arguments[0];
        if (ResolvedReferenceError(argument) is { } error) { return error; }
        if (IsSavedReferenceError(argument)) { return InvalidReferenceArgumentFormula; }
        if (call.HasExplicitReferenceOperator)
        {
            var intersects = tokens.FindIndex(argument.Start, argument.End - argument.Start,
                static token => token.ReferenceIntersectionOperator) >= 0;
            var sequence = 0;
            var result = CompileReferenceOperators(scope, argument, ReferenceQuery.AreaCount, intersects, preserveAreas: true, ref sequence);
            return result is null ? UnsupportedReference("AREAS requires complete reference expressions with live grid bounds for intersections.")
                : Finish(result);
        }

        var (first, last) = Unwrap(argument);
        var token = tokens[first];
        if (last == first + 1 && (token.ConstantArray || token.NumericLiteral || token.Text.StartsWith('"'))) { return "#VALUE!"; }
        if (HasUnqualifiedSheetSelection(first, last)) { return UnqualifiedSheetSelection(call); }
        if (!IsSheetRangeEndpoint(first, last) || !(token.MayReturnReference || token.Area is not null || token.ScalarCell))
        {
            var value = scope.Bind("value", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
            return Finish(IsScalarTest(argument) ? ReferenceError(value, "#VALUE!") : ValueError(value));
        }

        var reference = ReadSheetReference(scope, first, last);
        var formula = reference.Formula;
        // A qualified selector produces at most one area, including a native 3-D reference.
        var sheets = $"_xlfn.SHEETS({formula})";
        if (reference.Direct) { return Finish($"IF({sheets}>0,1,#VALUE!)"); }
        var valid = scope.Bind("valid", $"IFERROR({sheets}>0,FALSE())");
        var fallback = scope.Bind("value", $"IF({valid},0,{formula})");
        return Finish($"IF({valid},1,{ValueError(fallback)})");

        string ValueError(string value)
        {
            // Array values fail as a single argument, regardless of cell errors in their elements.
            var scalar = scope.Bind("scalar", $"IF(IFERROR(ROWS({value})+COLUMNS({value})=2,TRUE()),{value},0)");
            return ReferenceError(scalar, "#VALUE!");
        }

        string Finish(string result)
        {
            var output = scope.Count == 0 ? result : scope.Finish(call, result);
            CheckNesting(output, call.Name);
            return output;
        }
    }

    private bool HasUnqualifiedSheetSelection(int first, int last)
    {
        for (var index = first; index < last; index++)
        {
            var token = tokens[index];
            if (token.SheetSelection is { } selection ? last != first + 1 || selection.Program is null
                : token.MayReturnReference && (token.Text.StartsWith("IFERROR(", StringComparison.Ordinal)
                    || token.Text.StartsWith("_xlfn.IFNA(", StringComparison.Ordinal)))
            { return true; }
        }
        return false;
    }

    private string? UnqualifiedSheetSelection(MappedCall call)
        => UnsupportedReference(call.Name + " has no qualified mapping for this IFERROR or IFNA reference selection.");

    private LetOperand? GeneratedSheetOperand((int Start, int End) argument)
        => SheetOperand(argument)?.Program is { } program ? new(program, false) : GeneratedLetOperand(argument);

    private string LiftSheetReference(LetScope scope, LetOperand operand)
    {
        foreach (var declaration in operand.Program.Declarations)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            scope.BindName(declaration.Name, declaration.Value);
        }
        return operand.Result;
    }

    private static string ReferenceError(string value, string invalid) => $"IF(ISERROR({value}),{value},{invalid})";

    private string AuthoredCount(LetScope scope, string stem, string reference, string size, bool includeZero)
    {
        var small = includeZero ? $"{size}<=1" : $"{size}=1";
        var first = scope.Bind(stem, $"IF({small},1,_xlfn.SHEET({reference}))");
        return $"IF({small},{(includeZero ? size : "1")},{AuthoredSpan(first, size)})";
    }

    private string AuthoredIndex(string index)
    {
        worksheetFeatures |= WorksheetFormulaFeatures.SheetIndices;
        // With no helper sheets the defined name is zero. The positive bound
        // treats that sentinel as an empty set of physical worksheet positions.
        return $"({index}-SUMPRODUCT(--({GeneratedSheetIndicesName}>0),--({GeneratedSheetIndicesName}<{index})))";
    }

    private string AuthoredSpan(string first, string size)
    {
        worksheetFeatures |= WorksheetFormulaFeatures.SheetIndices;
        return $"({size}-SUMPRODUCT(--({GeneratedSheetIndicesName}>={first}),--({GeneratedSheetIndicesName}<{first}+{size})))";
    }
}
