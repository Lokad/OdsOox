namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DatabaseBindingPrefix = "_xlpm.ds.";

    private static bool IsDatabaseFunction(string name) => name is "DSUM" or "DGET" || IsDatabaseCount(name) || IsDatabaseReduction(name);
    private static bool IsDatabaseCount(string name) => name is "DCOUNT" or "DCOUNTA";
    private static bool IsDatabaseReduction(string name) => name is "DAVERAGE" or "DMAX" or "DMIN" or "DPRODUCT" || IsDatabaseDispersion(name);
    private static bool IsDatabaseDispersion(string name) => name is "DVAR" or "DVARP" or "DSTDEV" or "DSTDEVP";

    private string? CompileDatabaseFunction(MappedCall call)
    {
        var sum = call.Name == "DSUM";
        var count = IsDatabaseCount(call.Name);
        var reduction = IsDatabaseReduction(call.Name);
        var retrieve = call.Name == "DGET";
        var typedProjection = reduction || retrieve;
        if (call.Arguments.Count != 3 || Empty(0) || Empty(2) || !count && Empty(1)) { Invalid(); }
        if (MatchingSyntax == FormulaMatchSyntax.RegularExpression)
        { return UnsupportedReference(call.Name + " with regular-expression criteria has no qualified mapping between Calc and Excel."); }
        if (ReadMatchingRange(call.Arguments[0], call.Name, unbounded: null) is not { } database
            || ReadMatchingRange(call.Arguments[2], call.Name, unbounded: null) is not { } criteria) { return null; }
        var bounds = criteria.Bounds;
        if (bounds is { } extent && (long)extent.Columns * (extent.Rows - 1) > SheetGeometry.MaxColumns)
        { return UnsupportedReference("The " + call.Name + " criteria exceed the XLSX array column bound."); }
        var fieldArgument = call.Arguments[1];
        var (fieldStart, fieldEnd) = Unwrap(fieldArgument);
        var directField = fieldEnd == fieldStart + 1 ? tokens[fieldStart].Area : null;
        double literalField = 0;
        var numericField = !sum && TrySignedNumericLiteral(fieldArgument, out literalField);
        var fixedIndex = numericField ? ApproximateDatabaseField(literalField) : 0;
        var (databaseStart, _) = Unwrap(call.Arguments[0]);
        var fieldName = fieldEnd == fieldStart + 1 && tokens[fieldStart].DefinedName ? tokens[fieldStart].Text : null;
        // Calc's legacy field argument can repeat the entire database reference.
        var sameNamedRange = database.Direct is null && string.Equals(fieldName, tokens[databaseStart].Text, StringComparison.OrdinalIgnoreCase);
        var repeatsNamedRange = sameNamedRange && database.Bounds is { } databaseBounds
            && (databaseBounds.Rows != 1 || databaseBounds.Columns != 1);
        var omitted = count && (Empty(1) || numericField && fixedIndex == 0 || repeatsNamedRange
            || directField is { } area && !IsSingleCell(area) && tokens[fieldStart].Text == database.Text);
        if (!omitted && !ScalarArgument(call, fieldArgument)) { return null; }
        var boundField = omitted || fieldName is null ? null : lookupNames.BindMatchingRange(fieldName, context.Sheet,
            bindWorkbookScope: true, qualifyLocal: namedDefinition, allowComputedReference: true);
        var field = omitted ? null : boundField?.Reference ?? Argument(fieldArgument);

        var wildcard = MatchingSyntax == FormulaMatchSyntax.Wildcard;
        var textField = fieldEnd == fieldStart + 1 && (tokens[fieldStart].AuthoredLiteral ?? tokens[fieldStart].Text).StartsWith('"');
        var explicitField = !omitted && (directField is not null || numericField || textField);
        var computedField = boundField is { Bounds: null } || !omitted && IsCompleteOffset(fieldArgument);
        var computed = database.Bounds is null || criteria.Bounds is null || computedField;
        // Calc can overflow when importing a native database call with expanded OFFSET names.
        var nativeCalc = wildcard && !computed && (sum || count && explicitField);
        var namedRecord = retrieve && namedDefinition;
        var scope = new LetScope("", nested: !nativeCalc && !namedRecord && !computed, NextCompactDistributionBinding);
        var (databaseReference, databaseChoice) = BindChoice(call.Arguments[0], database.Text);
        var (criteriaReference, criteriaChoice) = BindChoice(call.Arguments[2], criteria.Text);
        var boundChoice = databaseChoice || criteriaChoice;
        var bindingPrefix = CalendarPrefix(call, DatabaseBindingPrefix, nested: true);
        // Calc expands computed names in each use. Share the capture and blank mask,
        // while the outer guard still checks the original reference.
        var sourceRange = database.Bounds is not null ? databaseReference
            : IsCompleteOffset(call.Arguments[0]) ? scope.Bind("databaseRange", databaseReference)
            : scope.BindName(bindingPrefix + "ref", databaseReference);
        var table = scope.BindName(bindingPrefix + "db", Capture(sourceRange));
        var headers = scope.Bind("headers", $"_xlfn.TAKE({table},1)&\"\"");
        var rows = scope.Bind("records", $"IF(ROWS({table})>1,_xlfn.DROP({table},1),{headers})");
        (string? Selector, string Index, string Position, string Column, string? Missing)? output = field is null ? null : BindField(field);
        var calcMode = wildcard && !nativeCalc ? scope.Bind("calc", CalcRegexAvailable) : null;

        var searchRange = IsCompleteOffset(call.Arguments[2]) ? scope.Bind("criteriaRange", criteriaReference) : criteriaReference;
        var search = scope.Bind("criteria", $"IFERROR({Capture(searchRange)},\"\")");
        if (bounds is null or { Rows: 1 })
        {
            // A header-only query matches every record. Pad it with one empty condition row.
            var padded = $"_xlfn.VSTACK({search},IF(_xlfn.SEQUENCE(1,COLUMNS({search})),\"\",\"\"))";
            search = scope.Bind("criteriaRows", bounds.HasValue ? padded : $"IF(ROWS({search})=1,{padded},{search})");
        }
        var searchHeaders = scope.Bind("criteriaHeaders", $"_xlfn.TAKE({search},1)&\"\"");
        var fieldIndexes = scope.Bind("criteriaFields", $"_xlfn.XMATCH({searchHeaders},{headers},0)");
        var blankRows = $"IF(ROWS({table})>1,_xlfn.DROP(ISBLANK({sourceRange}),1),ISBLANK({headers}))";
        if (typedProjection) { blankRows = scope.Bind("blankRows", blankRows); }
        var singleCriterion = typedProjection && criteria.Direct is not null && bounds is { Columns: 1, Rows: 2 };
        var (selected, active) = BindSelection();
        var invalid = nativeCalc ? "#VALUE!" : $"IF({calcMode ?? CalcRegexAvailable},MATCH(0,{{1,2;3,4}},0),#VALUE!)";
        var unknownHeader = $"SUMPRODUCT(--ISNA({fieldIndexes}))>0";
        var result = output is { } projection ? ReduceField(projection) : CountRecords();
        if (field is { } fieldValue && (boundField is not null || computedField))
        {
            // Retargeting a name can switch between a scalar selector and a range.
            var sameComputedField = database.Bounds is null && sameNamedRange;
            var reference = sameComputedField ? table : fieldValue;
            var scalar = $"IFERROR(AND(ROWS({reference})=1,COLUMNS({reference})=1),TRUE())";
            var multi = invalid;
            if (count)
            {
                var matchingRecords = CountRecords();
                multi = sameComputedField ? matchingRecords : $"IF({SameRectangle(databaseReference, reference)},{matchingRecords},{invalid})";
            }
            result = $"IF({scalar},{result},{multi})";
        }
        requiresSingleCellArray |= !namedDefinition;
        if (boundChoice) { result = Guard(result); }
        var formula = scope.Finish(call, result);
        // These selectors read only ranges or constants. The enclosing IF can
        // evaluate the bindings together and choose between the results.
        var pureSelector = numericField || retrieve && (directField is not null || textField);
        if (typedProjection && pureSelector && call.GeneratedLet is { } program)
        { call.GeneratedLet = program with { CanEvaluateUnselected = true }; }
        // Calc imports XLSX with wildcard matching. Its native database function
        // preserves source criteria without the Excel array translation.
        if (nativeCalc) { formula = $"IF({CalcRegexAvailable},{call.Name}({database.Text},{field},{criteria.Text}),{formula})"; }
        if (!boundChoice) { formula = Guard(formula); }
        // A named formula needs explicit array context. The one-element result
        // vector keeps the selected value's type and lets LOOKUP return errors.
        if (!nativeCalc && namedDefinition) { formula = namedRecord ? $"LOOKUP(1,{{1}},_xlfn.VSTACK({formula}))" : $"SUMPRODUCT({formula})"; }
        CheckNesting(formula, call.Name);
        return formula;

        (string Reference, bool Choice) BindChoice((int Start, int End) argument, string reference)
        {
            var (start, end) = Unwrap(argument);
            if (end != start + 1) { return (reference, false); }
            var token = tokens[start];
            if (token.OffsetChoice is { } choice) { return (RenderOffsetChoice(choice, null, null, BindSelector), true); }
            if (token.ReferenceCall is { } nativeReference) { return (RenderReferenceCall(nativeReference, BindSelector), true); }
            return (reference, false);
        }

        string BindSelector(string expression, LetOperand? input)
        {
            if (input is { Negative: false, Program.LiteralComparison: { } literal })
            {
                var comparison = new LetScope("", true, NextCompactDistributionBinding);
                var body = BindLiteralComparison(comparison, literal);
                expression = comparison.Finish(body, logical: true, out var program);
                return scope.Bind("selector", expression, program is null ? null : new LetOperand(program, false));
            }
            if (input is { } operand)
            {
                var names = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var declaration in operand.Program.Declarations)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (!names.ContainsKey(declaration.Name)) { names.Add(declaration.Name, NextCompactDistributionBinding()); }
                }
                input = operand with { Program = RenameLetBindings(operand.Program, names) };
                var compact = RenderProgram(input.Value.Program);
                if (operand.Negative) { compact = "-(" + compact + ")"; }
                if (compact.Length < expression.Length) { expression = compact; }
            }
            return scope.Bind("selector", expression, input);
        }

        string Guard(string body)
        {
            if (criteria.Bounds is null)
            {
                var cells = $"(ROWS({criteriaReference})-1)*COLUMNS({criteriaReference})";
                var valid = $"IFERROR({cells}<={Dimension(SheetGeometry.MaxColumns)},FALSE())";
                body = $"IF(ISREF({criteriaReference}),IF({valid},{body},#VALUE!),{criteriaReference})";
            }
            return database.Bounds is null ? $"IF(ISREF({databaseReference}),{body},{databaseReference})" : body;
        }

        static string Capture(string area) => $"IF(ISBLANK({area}),\"\",{area})";

        static string SameRectangle(string first, string second)
        {
            var a = $"INDEX({first},1,1)";
            var b = $"INDEX({second},1,1)";
            return $"IFERROR(AND(ROWS({first})=ROWS({second}),COLUMNS({first})=COLUMNS({second})," +
                $"_xlfn.SHEET({first})=_xlfn.SHEET({second}),ROW({a})=ROW({b}),COLUMN({a})=COLUMN({b})),FALSE())";
        }

        bool Empty(int index) => call.Arguments[index].Start == call.Arguments[index].End;

        (string Selected, string? Active) BindSelection()
        {
            if (singleCriterion)
            {
                // Inserting a worksheet row can expand this range after conversion.
                // Keep one column per condition so the rows continue to combine by OR.
                var keysByRow = scope.Bind("keys", $"TRANSPOSE(_xlfn.DROP({search},1))");
                var sourceColumn = scope.Bind("sourceColumn", $"IFERROR({fieldIndexes},1)");
                var (rowMatches, blankConditions) = BindMatches(keysByRow, sourceColumn);
                return (scope.Bind("selected", $"IF(AND({blankConditions}),1,MMULT({rowMatches},--TRANSPOSE(NOT({blankConditions})))>0)"), null);
            }

            var conditions = scope.Bind("conditions", $"_xlfn.DROP({search},1)");
            var keys = scope.Bind("keys", $"TRANSPOSE(_xlfn.TOCOL({conditions},0,FALSE()))");
            var positions = scope.Bind("positions", $"_xlfn.SEQUENCE(1,COLUMNS({keys}),0)");
            var columns = scope.Bind("columns", $"MOD({positions},COLUMNS({conditions}))+1");
            var groupIds = scope.Bind("groupIds", $"INT({positions}/COLUMNS({conditions}))+1");
            var sourceColumns = scope.Bind("sourceColumns", $"IFERROR(_xlfn.CHOOSECOLS({fieldIndexes},{columns}),1)");
            var (matches, blank) = BindMatches(keys, sourceColumns);

            // Columns in matches correspond to individual criteria. Count the failed
            // predicates within each criteria row, then union the populated rows.
            var groups = scope.Bind("groups", $"--(TRANSPOSE({groupIds})=_xlfn.SEQUENCE(1,ROWS({conditions})))");
            var activeRows = scope.Bind("activeRows", $"TRANSPOSE(--(MMULT(--NOT({blank}),{groups})>0))");
            var conjunctions = scope.Bind("matchesRow", $"MMULT(1-{matches},{groups})=0");
            return (scope.Bind("selected", $"IF(SUM({activeRows})=0,1,MMULT(--{conjunctions},{activeRows})>0)"), activeRows);
        }

        (string Matches, string Blank) BindMatches(string keys, string sourceColumns)
        {
            var values = scope.Bind("comparisonValues", $"_xlfn.CHOOSECOLS({rows},{sourceColumns})");
            var physicalBlanks = scope.Bind("blankFields", $"_xlfn.CHOOSECOLS({blankRows},{sourceColumns})");
            var blank = scope.Bind("blankCriteria", $"{keys}=\"\"");
            return (BindDatabaseCriterionMatches(scope, keys, values, physicalBlanks, blank, wildcard, calcMode, typedProjection), blank);
        }

        (string? Selector, string Index, string Position, string Column, string? Missing) BindField(string operand)
        {
            var generated = sum ? null : GeneratedLetOperand(fieldArgument) ?? GeneratedLetArithmetic(fieldArgument);
            var selector = numericField ? null : scope.Bind("selector", operand, generated);
            string? missing = null;
            string index;
            if (selector is null) { index = Dimension(fixedIndex); }
            else
            {
                var headerIndex = $"_xlfn.XMATCH({selector}&\"\",{headers},0)";
                if (sum || textField)
                { index = scope.Bind("fieldIndex", $"IF(ISTEXT({selector}),{headerIndex},TRUNC(IFERROR({selector}*1,0)))"); }
                else
                {
                    // A reference uses exact truncation. Calc rounds a scalar
                    // expression's magnitude to its expected integer precision.
                    var referenceTest = boundField is { } named ? $"ISREF({named.Reference})" : ReferenceSelectionTest(fieldArgument, includeAreas: true);
                    var reference = referenceTest is "TRUE()" or "FALSE()" ? referenceTest
                        : scope.Bind("isReference", $"IFERROR({referenceTest},FALSE())");
                    var number = scope.Bind("fieldNumber", $"IFERROR({selector}*1,0)");
                    var magnitude = scope.Bind("boundedField", $"MAX(0,MIN({number},{Dimension(SheetGeometry.MaxColumns + 1)}))");
                    var truncated = BindExactFloor(scope, "field", magnitude);
                    var approximate = reference == "TRUE()" ? truncated
                        : BindApproximateFloorOfBoundedMagnitude(scope, "field", magnitude, truncated);
                    var ordinal = reference == "TRUE()" ? truncated : reference == "FALSE()" ? approximate : $"IF({reference},{truncated},{approximate})";
                    index = scope.Bind("fieldIndex", $"IF(ISTEXT({selector}),{headerIndex},IF(SIGN({number})<0,-1,{ordinal}))");
                    if (count && reference != "TRUE()")
                    { missing = $"AND(NOT({reference}),NOT(ISTEXT({selector})),{index}=0)"; }
                }
            }
            var position = typedProjection && numericField
                ? (fixedIndex <= 1 ? "1" : $"IF({index}<=COLUMNS({table}),{index},1)")
                : $"IFERROR(IF(({index}>0)*({index}<=COLUMNS({table})),{index},1),1)";
            if (typedProjection && !numericField) { position = scope.Bind("fieldPosition", position); }
            return (selector, index, position, scope.Bind("values", $"_xlfn.CHOOSECOLS({rows},{position})"), missing);
        }

        string CountRecords()
            => $"IF({unknownHeader},{invalid},IF(ROWS({table})=1,0,IF(SUM({active})=0,ROWS({table})-1,SUMPRODUCT(--{selected}))))";

        string ReduceField((string? Selector, string Index, string Position, string Column, string? Missing) projection)
        {
            var (selector, index, position, column, missing) = projection;
            var fieldValues = sum ? $"IF(ISTEXT({column}),0,{column}*1)" : count ? CountField(column, position) : null;
            var blanks = $"_xlfn.CHOOSECOLS({blankRows},{position})";
            var total = fieldValues is not null ? $"SUMPRODUCT(IF({selected},{fieldValues},0))"
                : retrieve ? BindDatabaseRecord(scope, selected, column, blanks)
                : BindDatabaseReduction(scope, call.Name, selected, column, blanks);
            var empty = retrieve ? "#VALUE!" : call.Name == "DAVERAGE" || IsDatabaseDispersion(call.Name) ? "#DIV/0!" : "0";
            var invalidField = typedProjection && numericField && fixedIndex > 0
                ? unknownHeader : $"OR({unknownHeader},ISNA({index}),IFERROR({index}<1,TRUE()))";
            var validity = $"IF({invalidField},{invalid},IF({index}>COLUMNS({table}),#VALUE!,IF(ROWS({table})=1,{empty},{total})))";
            // A zero-valued scalar expression is Calc's legacy omitted field.
            // A cell reference containing zero is an invalid field index.
            if (missing is not null) { validity = $"IF({missing},{CountRecords()},{validity})"; }
            return selector is null ? validity : $"IF(ISERROR({selector}),{selector},{validity})";
        }

        string CountField(string column, string position)
        {
            var counted = call.Name == "DCOUNT" ? $"--((ISNUMBER({column})+ISLOGICAL({column}))>0)"
                : $"--NOT(_xlfn.CHOOSECOLS({blankRows},{position}))";
            return $"IF(ISERROR({column}),{column},{counted})";
        }
    }

    private static string BindDatabaseRecord(LetScope scope, string selected, string column, string blanks)
    {
        // An empty criteria area can produce a scalar true mask. Broadcast it to
        // the record rows so match cardinality is independent of the field values.
        var mask = scope.Bind("matches", $"--IF({selected},_xlfn.SEQUENCE(ROWS({column}))>0,FALSE())");
        var count = scope.Bind("recordCount", $"SUMPRODUCT({mask})");
        var row = scope.Bind("record", $"IFERROR(_xlfn.XMATCH(1,{mask},0),1)");
        return $"IF({count}=0,#VALUE!,IF({count}>1,#NUM!,IF(INDEX({blanks},{row},1),#VALUE!,INDEX({column},{row},1))))";
    }

    private static int ApproximateDatabaseField(double value)
    {
        if (value < 0) { return -1; }
        const int beyondColumns = SheetGeometry.MaxColumns + 1;
        if (value >= beyondColumns) { return beyondColumns; }
        var floor = (int)value;
        var dyadic = (value - floor) * 2048;
        if (dyadic == Math.Truncate(dyadic)) { return floor; }
        var scale = Math.Pow(10, 14 - (int)Math.Floor(Math.Log10(Math.Max(0.1, floor))));
        return value * scale >= (floor + 1) * scale - 0.5 ? floor + 1 : floor;
    }

    private static string BindDatabaseCriterionMatches(LetScope scope, string keys, string values, string physicalBlanks,
        string blank, bool wildcard, string? calcMode, bool compact)
    {
        var text = scope.Bind("criteriaText", $"{keys}&\"\"");
        var first = scope.Bind("initial", $"LEFT({text},1)");
        var pair = scope.Bind("prefix", $"LEFT({text},2)");
        var op = scope.Bind("comparison", $"IF(({pair}=\"<=\")+({pair}=\">=\")+({pair}=\"<>\"),{pair},IF(({first}=\"=\")+({first}=\"<\")+({first}=\">\"),{first},\"\"))");
        var operand = scope.Bind("operand", $"MID({text},LEN({op})+1,LEN({text}))");
        var parsed = $"IF({operand}=\"TRUE\",1,IF({operand}=\"FALSE\",0,IFERROR(VALUE({operand}),\"\")))";
        var number = scope.Bind("criterionNumber", $"IF(ISNUMBER({keys})+ISLOGICAL({keys}),{keys}*1,{parsed})");
        var numericValues = scope.Bind("numericFields", $"(ISNUMBER({values})+ISLOGICAL({values}))>0");
        var numeric = scope.Bind("numbers", $"IF({numericValues},{values}*1,0)");
        var printable = scope.Bind("textFields", $"IFERROR(IF(ISLOGICAL({values}),IF({values},\"TRUE\",\"FALSE\"),{values})&\"\",\"\")");
        var empty = scope.Bind("emptyFields", $"IFERROR({values}=\"\",FALSE())");
        var exact = scope.Bind("exact", $"EXACT({LookupUppercase(printable)},{LookupUppercase(operand)})");
        var textual = exact;
        if (wildcard)
        {
            var pattern = scope.Bind("pattern", calcMode is null ? WildcardRegexPattern(operand) : WildcardRegexPattern(operand, ReplaceCompatible));
            var excelMatch = $"_xlfn.REGEXTEST({printable},{pattern},1)";
            var match = calcMode is null ? excelMatch
                : $"IF({calcMode},EXACT({CalcRegex(printable, "\"(?i)\"&" + pattern)},{printable}),{excelMatch})";
            textual = $"IFERROR({match},FALSE())";
        }
        var equal = scope.Bind("equal", $"IF(ISNUMBER({number}),{numericValues}*({numeric}={number})+ISTEXT({keys})*ISTEXT({values})*{exact},IF({operand}=\"\",{empty},NOT({empty})*{textual}))");
        var less = scope.Bind("less", Ordered("<"));
        var more = scope.Bind("greater", Ordered(">"));
        var lessOrEqual = scope.Bind("lessOrEqual", Ordered("<="));
        var moreOrEqual = scope.Bind("greaterOrEqual", Ordered(">="));
        return scope.Bind("individualMatches", $"IF({blank},1,IF({op}=\"<>\",1-{equal},IF({op}=\"<\",{less},IF({op}=\">\",{more},IF({op}=\"<=\",{lessOrEqual},IF({op}=\">=\",{moreOrEqual},{equal}))))))");

        string Ordered(string comparison)
            => $"IF(ISNUMBER({number}),{numericValues}*({numeric}{comparison}{number}),NOT({physicalBlanks})*ISTEXT({values})*({printable}{comparison}{operand}))";

        string ReplaceCompatible(string value, string pattern, string replacement)
        {
            var source = WorkbookFormulaString(pattern);
            var excelReplacement = WorkbookFormulaString(replacement);
            var calcReplacement = WorkbookFormulaString(replacement.Replace(@"\x{5C}", @"\\", StringComparison.Ordinal));
            if (compact && source.Length > 26) { source = scope.Bind("wildcardPattern", source); }
            return scope.Bind("wildcardPart", $"IF({calcMode},_xlfn.ORG.LIBREOFFICE.REGEX({value},{source},{calcReplacement},\"g\"),_xlfn.REGEXREPLACE({value},{source},{excelReplacement}))");
        }
    }
}
