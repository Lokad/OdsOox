namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileType(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        var (first, last) = Unwrap(argument);
        var token = tokens[first];
        var area = last == first + 1 ? token.Area : null;
        if (area is not null && !SameWorksheet(area))
        { return UnsupportedReference("TYPE cannot dereference an area across multiple worksheets."); }

        var scope = CalendarScope(call, "Type");
        var operand = Argument(argument);
        if ((GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument)) is { } generated)
        {
            foreach (var binding in generated.Program.Declarations) { scope.BindName(binding.Name, binding.Value); }
            operand = generated.Result;
        }

        if (last == first + 1 && token.MatrixValue == MatrixValueKind.Inverse)
        {
            // A legacy Excel formula can reduce a LET result before TYPE sees it.
            // A successful inverse has numeric entries, including for a 1-by-1 matrix.
            var matrixType = scope.Finish(call, $"IF(ISERROR(INDEX({operand},1,1)),16,64)");
            CheckNesting(matrixType, call.Name);
            return matrixType;
        }

        var scalarType = ScalarType(operand);
        var classification = $"TYPE({operand})";
        var multipleCells = area is not null && !IsSingleCell(area);
        if (!InArrayCalculation() && (multipleCells || token.MayReturnReference))
        {
            var reference = multipleCells ? null : scope.Bind("reference", $"IFERROR({ReferenceSelectionTest(argument, includeAreas: true)},FALSE())");
            var height = BindExtent("height", "ROWS");
            var width = BindExtent("width", "COLUMNS");
            var (row, column, misses) = BindWorksheetIntersection(scope, "", operand, height, width, "0", "0",
                area?.First.Sheet is not null, named: reference is not null);
            var selected = $"INDEX({operand},{row},{column})";
            var selectedType = $"IF({misses},#VALUE!,TYPE({selected}))";
            var selectedScalarType = ScalarType(selected);
            if (reference is null) { scalarType = selectedScalarType; classification = selectedType; }
            else
            {
                scalarType = $"IF({reference},{selectedScalarType},{scalarType})";
                classification = $"IF({reference},{selectedType},{classification})";
            }

            string BindExtent(string name, string function)
            {
                var dimension = $"{function}({operand})";
                return scope.Bind(name, reference is null ? dimension : $"IF({reference},{dimension},1)");
            }
        }

        // Calc returns 8 for a reference to a formula cell. That reference
        // still supplies its evaluated value to the ordinary type predicates.
        // Inspect the reference directly so Calc retains its logical type.
        var kind = scope.Bind("kind", classification);
        var formula = scope.Finish(call, $"IF({kind}=8,{scalarType},{kind})");
        CheckNesting(formula, call.Name);
        return formula;

        static string ScalarType(string value) => $"IF(ISLOGICAL({value}),4,IF(ISTEXT({value}),2,1))";
    }
}
