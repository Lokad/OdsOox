namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private enum CellProperty { Column, Row, Sheet, Address, Contents, Type }

    private CellProperty? ReadCellProperty((int Start, int End) argument)
        => FormulaStringLiteral(argument)?.ToUpperInvariant() switch
        {
            "COL" => CellProperty.Column,
            "ROW" => CellProperty.Row,
            "SHEET" => CellProperty.Sheet,
            "ADDRESS" => CellProperty.Address,
            "CONTENTS" => CellProperty.Contents,
            "TYPE" => CellProperty.Type,
            _ => null
        };

    private string? CompileCellReference(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 2 || arguments[0].Start == arguments[0].End) { Invalid(); }
        call.CellQuery = ReadCellProperty(arguments[0]);
        if (call.CellQuery is not { } query)
        {
            return UnsupportedReference(string.Equals(FormulaStringLiteral(arguments[0]), "WIDTH", StringComparison.OrdinalIgnoreCase)
                ? "CELL width measurements differ between editors and have no qualified mapping."
                : "This CELL property has no qualified mapping. Use a literal COL, ROW, SHEET, ADDRESS, CONTENTS or TYPE property.");
        }

        if (arguments.Count == 1)
        {
            return query switch
            {
                CellProperty.Column => "COLUMN()",
                CellProperty.Row => "ROW()",
                CellProperty.Sheet => Checked(DirectQuery("", scalar: false)),
                CellProperty.Address => Checked("ADDRESS(ROW(),COLUMN())"),
                CellProperty.Type => "\"v\"",
                _ => UnsupportedReference("CELL CONTENTS requires an explicit reference because the omitted reference is circular.")
            };
        }
        var argument = arguments[1];
        // Calc distinguishes an explicitly empty reference slot from an omitted slot.
        if (argument.Start == argument.End) { return Checked(ReferenceErrorFormula); }
        var (start, end) = Unwrap(argument);
        if (query == CellProperty.Type && end == start + 2 && tokens[start].Text == "NA(" && tokens[start + 1].Text == ")")
        { return "NA()"; }
        if (end != start + 1)
        { return UnsupportedReference("CELL requires a rectangular worksheet reference, fixed range name or qualified reference selector."); }
        var token = tokens[start];
        if (token.Text is ReferenceErrorFormula or "#REF!") { return Checked(ReferenceErrorFormula); }
        if (token.AbsentWorksheetError || token.ResolvedReferenceError) { return token.Text; }
        if (query == CellProperty.Type && token.Text == "#N/A") { return "NA()"; }
        if (ReadOffsetReference(argument, allowList: false, ReferenceOperandRole.Cell) is not { } reference)
        {
            return UnsupportedReference(token.DefinedName ? "CELL requires a defined name with a fixed rectangular worksheet range."
                : "CELL requires a reference on one worksheet.");
        }

        if (reference.Choice is null && reference.ReferenceCall is null)
        {
            var direct = DirectQuery(Formula(reference), reference.ScalarCell);
            if (query == CellProperty.Address && HasMultipleOffsetScopes(direct))
            { return UnsupportedReference("A CELL reference with multiple formula scopes has no qualified mapping."); }
            return Checked(direct);
        }
        return CompileComputedCellReference(call, query, reference);

        string DirectQuery(string operand, bool scalar)
        {
            var direct = CalendarScope(call, query switch { CellProperty.Sheet => "Sheet", CellProperty.Address => "Address", _ => "Cell" });
            var body = CellReferenceQuery(direct, query, operand, scalar);
            return direct.Count == 0 ? body : direct.Finish(call, body);
        }

        string Checked(string expression)
        {
            CheckNesting(expression, call.Name);
            return expression;
        }
    }

    private string? CompileComputedCellReference(MappedCall call, CellProperty query, OffsetOperand reference)
    {

        // Keep the ordinal calculations, guards and value projections in a
        // single scope. Calc can lose parameter bindings across imported LETs.
        var scope = new LetScope("", true, NextCompactDistributionBinding);
        var result = Render(reference, (operand, scalar) => CellReferenceQuery(scope, query, operand, scalar), inspectErrors: false);
        if (scope.Count > MaxLetBindings)
        { Limit("A translated CELL selector exceeds the XLSX LET binding limit."); }
        var formula = scope.Finish(call, result);
        if (HasMultipleOffsetScopes(formula))
        { return UnsupportedReference("A CELL reference with multiple formula scopes has no qualified mapping."); }
        CheckNesting(formula, call.Name);
        return formula;

        string Render(OffsetOperand operand, Func<string, bool, string> project, bool inspectErrors)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (scope.Count >= MaxLetBindings) { Limit("A translated CELL selector exceeds the XLSX LET binding limit."); }
            if (operand.Choice is not { } choice)
            {
                var leaf = Resolve(operand);
                return !inspectErrors && IsCellReferenceError(leaf) ? leaf : project(leaf, operand.ScalarCell);
            }

            var firstBranch = choice.Branches[0];
            var conditional = choice.Function != "CHOOSE";
            string? firstReference = null;
            string selection;
            if (choice.CellErrorPrimary is { } primary)
            {
                var retained = firstBranch == primary;
                if (primary.Choice is null && primary.ReferenceCall is not null)
                {
                    // The predicate and value use the same ordinal evaluation.
                    primary = primary with { Formula = Resolve(primary), ReferenceCall = null };
                }
                var onlyNa = choice.Function == "IFNA";
                if (retained)
                {
                    firstBranch = primary;
                    if (onlyNa && !primary.ScalarCell && primary.Choice is null && !IsCellReferenceError(Formula(primary)))
                    { firstReference = Formula(primary); }
                }
                var probe = Render(primary, (leaf, scalar) => Inspect(leaf, scalar, onlyNa), inspectErrors: true);
                var onError = onlyNa ? $"ISNA({probe})" : "TRUE()";
                selection = $"IF(IFERROR({probe},{onError}),2,1)";
            }
            else
            {
                var selector = BindInput(choice.Selector, choice.SelectorInput);
                selection = conditional ? $"IF({selector},1,2)" : selector;
            }

            var position = scope.Bind("selection", selection);
            var branches = new string[choice.Branches.Length];
            for (var index = 0; index < branches.Length; index++)
            {
                var branch = index == 0 ? firstBranch : choice.Branches[index];
                var guard = $"IFERROR({position}={Dimension(index + 1)},FALSE())";
                branches[index] = scope.WithGuard(guard, () => Render(branch, project, inspectErrors));
                // IFNA can keep a failed INDEX. Pass its own error through
                // before a coordinate function can change the error class.
                if (!inspectErrors && index == 0 && firstReference is { } source)
                { branches[index] = $"IF(ISREF({source}),{branches[index]},{source})"; }
            }
            return conditional ? $"IF({position}=1,{branches[0]},{branches[1]})" : $"CHOOSE({position},{string.Join(',', branches)})";
        }

        string Resolve(OffsetOperand operand)
            => operand.ReferenceCall is { } referenceCall ? RenderReferenceCall(referenceCall, BindInput) : Formula(operand);

        string BindInput(string expression, LetOperand? input)
        {
            if (input is not { } operand) { return scope.Bind("input", expression); }
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var declaration in operand.Program.Declarations)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!names.ContainsKey(declaration.Name)) { names.Add(declaration.Name, NextCompactDistributionBinding()); }
            }
            var program = RenameLetBindings(operand.Program, names);
            foreach (var declaration in program.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
            return scope.Bind("input", new LetOperand(program, operand.Negative).Result);
        }

        string Inspect(string operand, bool scalar, bool onlyNa)
        {
            var inspect = onlyNa ? "ISNA" : "ISERROR";
            var valueTest = $"{inspect}({operand})";
            if (scalar || IsCellReferenceError(operand)) { return valueTest; }

            // Calc inspects the cell where the range intersects the caller.
            // Successful inspection leaves the original rectangle available.
            var valid = scope.Bind("valid", $"ISREF({operand})");
            var intersection = scope.WithGuard(valid, () =>
            {
                var height = scope.Bind("height", $"ROWS({operand})");
                var width = scope.Bind("width", $"COLUMNS({operand})");
                var topLeft = $"INDEX({operand},1,1)";
                var row = scope.Bind("row", $"IF({height}=1,1,ROW()-ROW({topLeft})+1)");
                var offset = scope.Bind("offset", $"COLUMN()-COLUMN({topLeft})+1");
                var column = scope.Bind("column", $"IF({width}=1,1,{offset})");
                var axes = $"OR({height}=1,AND({width}=1,{offset}<>1),_xlfn.SHEET({operand})<>_xlfn.SHEET())";
                var fits = $"AND({axes},{row}>=1,{row}<={height},{column}>=1,{column}<={width})";
                return $"IF({fits},{inspect}(INDEX({operand},{row},{column})),{(onlyNa ? "FALSE()" : "TRUE()")})";
            });
            return $"IF({valid},{intersection},{valueTest})";
        }
    }

    private string CellReferenceQuery(LetScope scope, CellProperty query, string operand, bool scalar)
    {
        if (query == CellProperty.Sheet)
        { return AuthoredIndex(scope.Bind("index", $"_xlfn.SHEET({operand})")); }
        var firstCell = scalar ? operand : $"INDEX({operand},1,1)";
        if (query == CellProperty.Column) { return $"COLUMN({firstCell})"; }
        if (query == CellProperty.Row) { return $"ROW({firstCell})"; }
        if (query == CellProperty.Type)
        {
            // Calc classifies the running formula as a value. Test its coordinates
            // before reading the cell so Excel does not enter a circular calculation.
            var self = $"AND(ROW({firstCell})=ROW(),COLUMN({firstCell})=COLUMN(),_xlfn.SHEET({firstCell})=_xlfn.SHEET())";
            var type = $"IF(ISBLANK({firstCell}),\"b\",IF(ISTEXT({firstCell}),\"l\",\"v\"))";
            return $"IF(ISREF({operand}),IF({self},\"v\",{type}),{operand})";
        }
        if (query == CellProperty.Address)
        {
            worksheetFeatures |= WorksheetFormulaFeatures.SheetAddresses;
            var valid = scope.Bind("valid", $"ISREF({operand})");
            var sheet = scope.Bind("sheet", $"IF({valid},_xlfn.SHEET({operand}),0)");
            var position = $"MATCH({sheet},{SheetAddressLookup.PositionsName},0)";
            var qualifier = $"IF({sheet}=_xlfn.SHEET(),\"\",INDEX({SheetAddressLookup.QualifiersName},{position},1))";
            return $"IF({valid},{qualifier}&ADDRESS(ROW({firstCell}),COLUMN({firstCell})),{operand})";
        }
        var value = scope.Bind("value", firstCell);
        // Calc returns a value here, with empty cells and logicals represented as numbers.
        return $"IF(ISBLANK({value}),0,IF(ISLOGICAL({value}),--{value},IFERROR({value},{value})))";
    }

    private string? CompileCellErrorSelector(MappedCall call)
    {
        RequireArguments(call, 2);
        if (InArrayCalculation())
        { return UnsupportedReference($"A {call.Name} reference for CELL requires scalar evaluation."); }
        if (ReadAbsentWorksheetCell(call.Arguments[0]) == MissingCell) { return ReferenceErrorFormula; }
        if (ReadBranch(call.Arguments[0]) is not { } primary || ReadBranch(call.Arguments[1]) is not { } fallback)
        { return UnsupportedReference($"A {call.Name} reference for CELL requires worksheet references or errors."); }

        var choice = new OffsetChoice(call.Name, "", [primary, fallback]) { CellErrorPrimary = primary };
        call.OffsetChoice = choice;
        var expression = RenderOffsetChoice(choice, null, null, null);
        CheckNesting(expression, call.Name);
        return expression;

        OffsetOperand? ReadBranch((int Start, int End) argument)
        {
            if (ReadOffsetReference(argument, allowList: false, ReferenceOperandRole.Cell) is { } reference) { return reference; }
            var text = Argument(argument);
            return IsCellReferenceError(text) ? new(text, null) : null;
        }
    }

    private static bool IsCellReferenceError(string operand) => operand is "NA()" or ReferenceErrorFormula || IsError(operand);
}
