namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileAuthoredAggregate(MappedCall call)
    {
        if (call.Arguments.Count < 3)
        { return UnsupportedReference("AGGREGATE requires a function code, an option and data."); }
        if (!TrySignedNumericLiteral(call.Arguments[0], out var function) || function is not (2 or 3 or 9))
        { return UnsupportedReference("AGGREGATE requires a literal COUNT (2), COUNTA (3), or SUM (9) function code."); }
        if (!TrySignedNumericLiteral(call.Arguments[1], out var option) || option is < 0 or > 7 || option != Math.Truncate(option))
        { return UnsupportedReference("AGGREGATE requires a literal integer option from 0 to 7."); }
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation())
        { return UnsupportedReference("AGGREGATE requires a scalar worksheet formula."); }
        if (call.Arguments.Count != 3)
        { return UnsupportedReference("AGGREGATE requires exactly one explicit same-sheet data rectangle."); }

        var (start, end) = Unwrap(call.Arguments[2]);
        if (end != start + 1 || tokens[start] is not { ExplicitRange: true, Area: { } area }
            || !SameWorksheet(area)
            || !string.Equals(area.First.Sheet ?? context.Sheet, context.Sheet, StringComparison.OrdinalIgnoreCase)
            || area.First.Shape != 0 || area.First.Row > area.Last.Row || area.First.Column > area.Last.Column)
        { return UnsupportedReference("AGGREGATE requires one explicit ordered rectangle on the formula worksheet."); }
        var height = area.Last.Row - area.First.Row + 1;
        var width = area.Last.Column - area.First.Column + 1;
        if ((long)height * width > SheetGeometry.MaxRows)
        { return UnsupportedReference("AGGREGATE cannot project this data rectangle within the XLSX vector height."); }

        var reference = tokens[start].Text;
        var code = Dimension((int)function);
        var mode = Dimension((int)option);
        const string prefix = "_xlpm.agg";
        var extent = new LetScope(prefix, nested: false);
        var rows = extent.Bind("rows", $"ROWS({reference})");
        var size = extent.Bind("size", $"{rows}*COLUMNS({reference})");
        var position = prefix + "position";
        var coordinate = new LetScope(prefix, nested: false);
        var row = coordinate.Bind("row", $"MOD({position},{rows})+1");
        var column = coordinate.Bind("column", $"INT({position}/{rows})+1");

        // A 1 by 1 area keeps row visibility and nested-aggregate eligibility.
        // Passing the cell value or a single reference can lose that metadata.
        var value = $"INDEX({reference},{row},{column})";
        var eligible = $"_xlfn.AGGREGATE(3,{mode},{value}:{value})";
        var keepErrors = function == 9 && ((int)option & 2) == 0;
        var item = function == 3 ? eligible :
            $"IF({eligible}>0,IF(ISNUMBER({value})+ISLOGICAL({value}),{(function == 9 ? value + "*1" : "1")},"
            + (keepErrors ? $"IF(ISERROR({value}),{value},0)" : "0") + "),0)";
        var project = FutureCall("LAMBDA", [position, coordinate.Finish(item, logical: false, out _)]);
        var reduction = new LetScope(prefix, nested: false);
        var data = reduction.Bind("data", FutureCall("MAP", [$"_xlfn.SEQUENCE({size},1,0)", project]));
        var result = $"SUM({data})";
        if (keepErrors)
        {
            var errors = new LetScope(prefix, nested: false);
            var first = errors.Bind("first", $"MATCH(1,--ISERROR({data}),0)");
            result = errors.Finish($"IF(ISNA({first}),{result},INDEX({data},{first}))", logical: false, out _);
        }

        // Keep the MAP branch lazy in Calc. Editing the referenced area can
        // change its dimensions, so check the vector bound again in Excel.
        var projected = reduction.Finish(result, logical: false, out _);
        var guarded = extent.Finish($"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,{projected})",
            logical: false, out _);
        // Calc can save equal literal endpoints as a scalar reference.
        // Construct the area explicitly so a one-cell range stays an area on reopen.
        var calcArea = $"INDEX({reference},1,1):INDEX({reference},ROWS({reference}),COLUMNS({reference}))";
        var native = $"_xlfn.AGGREGATE({code},{mode},{calcArea})";
        var expression = $"IF({NativeBaseSupportsWideValues},{native},{guarded})";
        CheckNesting(expression, "AGGREGATE");
        return expression;
    }
}
