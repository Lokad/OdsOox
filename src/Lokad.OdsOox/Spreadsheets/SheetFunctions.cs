namespace Lokad.OdsOox;

[Flags]
internal enum WorksheetFormulaFeatures { None = 0, WorkbookCount = 1, NameLookup = 2 }

internal sealed partial class OpenFormula
{
    internal const string GeneratedSheetCountName = "_OdsOox.GeneratedSheetCount";
    internal const string GeneratedSheetIndicesName = "_OdsOox.GeneratedSheetIndices";

    private static bool IsSheetFunction(string? name) => name is "SHEET" or "SHEETS";

    private string? CompileSheetFunction(MappedCall call)
    {
        var count = call.Name == "SHEETS";
        var native = "_xlfn." + call.Name;
        if (call.Arguments is [{ Start: var start, End: var end }] && start == end)
        {
            if (!count) { return native + "()"; }
            worksheetFeatures |= WorksheetFormulaFeatures.WorkbookCount;
            return $"({native}()-{GeneratedSheetCountName})";
        }

        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        var (first, last) = Unwrap(argument);
        var token = tokens[first];
        var operand = Argument(argument);
        if (last == first + 1)
        {
            if (token.Area is not null || token.ScalarCell || IsError(token.Text)) { return $"{native}({operand})"; }
            if (count && token.Text.StartsWith('"')) { return "#VALUE!"; }
        }

        var scope = CalendarScope(call, "Sheet");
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
            var valueOnFailure = scope.Bind("fallback", operand);
            var error = scope.Finish($"IF(ISERROR({valueOnFailure}),{valueOnFailure},#VALUE!)", logical: false, out _);
            var index = $"{native}({operand})";
            var formula = $"IFERROR({ExcludeGeneratedSheet(index)},{error})";
            CheckNesting(formula, call.Name);
            return formula;
        }

        var value = scope.Bind("value", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var scalar = "#VALUE!";
        if (!count)
        {
            var index = scope.Bind("index", $"IF(ISTEXT({value}),IFERROR({native}({value}),#VALUE!),#VALUE!)");
            scalar = ExcludeGeneratedSheet(index);
        }
        var result = scope.Finish(call, $"IF(ISERROR({value}),{value},{scalar})");
        CheckNesting(result, call.Name);
        return result;

        string ExcludeGeneratedSheet(string index)
        {
            if (count) { return index; }
            worksheetFeatures |= WorksheetFormulaFeatures.NameLookup;
            return $"IF(ISNUMBER(MATCH({index},{GeneratedSheetIndicesName},0)),#VALUE!,{index})";
        }
    }
}
