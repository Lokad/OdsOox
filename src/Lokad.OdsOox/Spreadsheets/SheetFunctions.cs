namespace Lokad.OdsOox;

[Flags]
internal enum WorksheetFormulaFeatures { None = 0, WorkbookCount = 1, SheetIndices = 2 }

internal sealed partial class OpenFormula
{
    internal const string GeneratedSheetCountName = "_OdsOox.GeneratedSheetCount";
    internal const string GeneratedSheetIndicesName = "_OdsOox.GeneratedSheetIndices";

    private static bool IsSheetFunction(string? name) => name is "SHEET" or "SHEETS";
    private bool InSheetFunction() => frames.Exists(static frame => IsSheetFunction(frame.Mapped?.Name));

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
            for (var tokenIndex = first; tokenIndex < last; tokenIndex++)
            {
                var candidate = tokens[tokenIndex];
                if (candidate.MayReturnReference && (candidate.Text.StartsWith("IFERROR(", StringComparison.Ordinal)
                    || candidate.Text.StartsWith("_xlfn.IFNA(", StringComparison.Ordinal)))
                { return UnsupportedReference(call.Name + " has no qualified mapping for references selected by IFERROR or IFNA."); }
            }
            if (GeneratedLetOperand(argument) is { } selection)
            {
                // Lift the selector's existing bindings, while leaving its
                // reference-producing result in the native functions' arguments.
                foreach (var declaration in selection.Program.Declarations)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    scope.BindName(declaration.Name, declaration.Value);
                }
                var reference = selection.Result;
                return Finish($"IFERROR({UnboundReference(reference)},{ReferenceError(reference)})");
            }

            if (operand.Contains(LetOpen, StringComparison.Ordinal))
            {
                var fallback = scope.Bind("fallback", operand);
                var error = scope.Finish(ReferenceError(fallback), logical: false, out _);
                var unbound = $"IFERROR({UnboundReference(operand)},{error})";
                CheckNesting(unbound, call.Name);
                return unbound;
            }
            var nativeValue = scope.Bind("result", nativeCall);
            string result;
            if (count)
            {
                var firstSheet = scope.Bind("first", $"IF({nativeValue}=1,1,_xlfn.SHEET({operand}))");
                result = $"IF({nativeValue}=1,1,{AuthoredSpan(firstSheet, nativeValue)})";
            }
            else { result = ExcludeGeneratedSheet(nativeValue); }
            return Finish($"IFERROR({result},{ReferenceError(operand)})");
        }

        var value = scope.Bind("value", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var scalar = "#VALUE!";
        if (!count)
        {
            var index = scope.Bind("index", $"IF(ISTEXT({value}),IFERROR({native}({value}),#VALUE!),#VALUE!)");
            scalar = ExcludeGeneratedSheet(index);
        }
        return Finish($"IF(ISERROR({value}),{value},{scalar})");

        string Finish(string result)
        {
            var formula = scope.Finish(call, result);
            CheckNesting(formula, call.Name);
            return formula;
        }

        string ExcludeGeneratedSheet(string index)
            => $"IF(ISNUMBER(MATCH({index},{GeneratedSheetIndicesName},0)),#VALUE!,{AuthoredIndex(index)})";

        static string ReferenceError(string value) => $"IF(ISERROR({value}),{value},#VALUE!)";

        string UnboundReference(string reference)
        {
            var value = $"{native}({reference})";
            if (!count) { return ExcludeGeneratedSheet(value); }
            var firstSheet = $"_xlfn.SHEET({reference})";
            return $"IF({value}=1,1,{AuthoredSpan(firstSheet, value)})";
        }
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
