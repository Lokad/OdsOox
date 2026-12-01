namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private enum CellProperty { Column, Row, Sheet, Address, Contents }

    private string? CompileCellReference(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 2 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var property = FormulaStringLiteral(arguments[0])?.ToUpperInvariant();
        call.CellQuery = property switch
        {
            "COL" => CellProperty.Column,
            "ROW" => CellProperty.Row,
            "SHEET" => CellProperty.Sheet,
            "ADDRESS" => CellProperty.Address,
            "CONTENTS" => CellProperty.Contents,
            _ => null
        };
        if (call.CellQuery is not { } query)
        {
            return UnsupportedReference(property == "WIDTH"
                ? "CELL width measurements differ between editors and have no qualified mapping."
                : "This CELL property has no qualified mapping. Use a literal COL, ROW, SHEET, ADDRESS or CONTENTS property.");
        }

        if (arguments.Count == 1)
        {
            return query switch
            {
                CellProperty.Column => "COLUMN()",
                CellProperty.Row => "ROW()",
                CellProperty.Sheet => SheetNumber(""),
                CellProperty.Address => Checked("ADDRESS(ROW(),COLUMN())"),
                _ => UnsupportedReference("CELL CONTENTS requires an explicit reference because the omitted reference is circular.")
            };
        }
        var argument = arguments[1];
        // Calc distinguishes an explicitly empty reference slot from an omitted slot.
        if (argument.Start == argument.End) { return Checked("INDEX(0,2,1)"); }
        if (query == CellProperty.Address)
        { return UnsupportedReference("CELL ADDRESS with an explicit reference has no qualified mapping for its sheet qualifier."); }

        var (start, end) = Unwrap(argument);
        if (end != start + 1)
        { return UnsupportedReference("CELL requires one rectangular worksheet reference or a qualified range name."); }
        var token = tokens[start];
        var reference = token.Text;
        if (token.DefinedName)
        {
            if (lookupNames.BindMatchingRange(reference, context.Sheet, bindWorkbookScope: true,
                qualifyLocal: namedDefinition, allowComputedReference: false) is not { } named)
            { return UnsupportedReference("CELL requires a defined name with a fixed rectangular worksheet range."); }
            reference = named.Reference;
        }
        else if (!token.OffsetReference && (token.Area is not { } area || !SameWorksheet(area)))
        { return UnsupportedReference("CELL requires a reference on one worksheet."); }

        if (query == CellProperty.Sheet) { return SheetNumber(reference); }
        var firstCell = token.ScalarCell ? reference : $"INDEX({reference},1,1)";
        if (query == CellProperty.Column) { return Checked($"COLUMN({firstCell})"); }
        if (query == CellProperty.Row) { return Checked($"ROW({firstCell})"); }

        var scope = CalendarScope(call, "Cell");
        var value = scope.Bind("value", firstCell);
        // Calc returns a value here, with empty cells and logicals represented as numbers.
        return Checked(scope.Finish(call, $"IF(ISBLANK({value}),0,IF(ISLOGICAL({value}),--{value},IFERROR({value},{value})))"));

        string SheetNumber(string operand)
        {
            var sheetScope = CalendarScope(call, "Sheet");
            var index = sheetScope.Bind("index", $"_xlfn.SHEET({operand})");
            return Checked(sheetScope.Finish(call, AuthoredIndex(index)));
        }

        string Checked(string expression)
        {
            CheckNesting(expression, call.Name);
            return expression;
        }
    }
}
