namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DatabaseBindingPrefix = "_xlpm.ds.";

    private static bool IsDatabaseFunction(string name) => name == "DSUM" || IsDatabaseCount(name);
    private static bool IsDatabaseCount(string name) => name is "DCOUNT" or "DCOUNTA";

    private string? CompileDatabaseFunction(MappedCall call)
    {
        var sum = call.Name == "DSUM";
        if (call.Arguments.Count != 3 || Empty(0) || Empty(2) || sum && Empty(1)) { Invalid(); }
        if (MatchingSyntax == FormulaMatchSyntax.RegularExpression)
        { return UnsupportedReference(call.Name + " with regular-expression criteria has no qualified mapping between Calc and Excel."); }
        if (StaticArea(call.Arguments[0]) is not { } database || StaticArea(call.Arguments[2]) is not { } criteria) { return null; }
        var bounds = CriteriaBounds(criteria.Area);
        if (bounds.Top == bounds.Bottom)
        { return UnsupportedReference(call.Name + " criteria require a header row and at least one condition row."); }
        if ((long)(bounds.Right - bounds.Left + 1) * (bounds.Bottom - bounds.Top) > SheetGeometry.MaxColumns)
        { return UnsupportedReference("The " + call.Name + " criteria exceed the XLSX array column bound."); }
        var fieldArgument = call.Arguments[1];
        var (fieldStart, fieldEnd) = Unwrap(fieldArgument);
        var directField = fieldEnd == fieldStart + 1 ? tokens[fieldStart].Area : null;
        double literalField = 0;
        var numericField = !sum && TrySignedNumericLiteral(fieldArgument, out literalField);
        var fixedIndex = numericField ? ApproximateDatabaseField(literalField) : 0;
        // Calc's legacy field argument can repeat the entire database reference.
        var omitted = !sum && (Empty(1) || numericField && fixedIndex == 0
            || directField is { } area && !IsSingleCell(area)
            && tokens[fieldStart].Text == database.Text);
        if (!omitted && !ScalarArgument(call, fieldArgument)) { return null; }
        var field = omitted ? null : Argument(fieldArgument);

        var wildcard = MatchingSyntax == FormulaMatchSyntax.Wildcard;
        var textField = fieldEnd == fieldStart + 1 && (tokens[fieldStart].AuthoredLiteral ?? tokens[fieldStart].Text).StartsWith('"');
        var explicitField = !omitted && (directField is not null || numericField || textField);
        var nativeCalc = wildcard && (sum || explicitField);
        var scope = new LetScope("", nested: !nativeCalc, NextCompactDistributionBinding);
        var table = scope.BindName(CalendarPrefix(call, DatabaseBindingPrefix, nested: true) + "db", Capture(database.Text));
        var headers = scope.Bind("headers", $"_xlfn.TAKE({table},1)&\"\"");
        var rows = scope.Bind("records", $"IF(ROWS({table})>1,_xlfn.DROP({table},1),{headers})");
        (string? Selector, string Index, string Position, string Column, string? Missing)? output = field is null ? null : BindField(field);
        var calcMode = wildcard && !nativeCalc ? scope.Bind("calc", CalcRegexAvailable) : null;

        var search = scope.Bind("criteria", $"IFERROR({Capture(criteria.Text)},\"\")");
        var searchHeaders = scope.Bind("criteriaHeaders", $"_xlfn.TAKE({search},1)&\"\"");
        var fieldIndexes = scope.Bind("criteriaFields", $"_xlfn.XMATCH({searchHeaders},{headers},0)");
        var conditions = scope.Bind("conditions", $"_xlfn.DROP({search},1)");
        var keys = scope.Bind("keys", $"TRANSPOSE(_xlfn.TOCOL({conditions},0,FALSE()))");
        var positions = scope.Bind("positions", $"_xlfn.SEQUENCE(1,COLUMNS({keys}),0)");
        var columns = scope.Bind("columns", $"MOD({positions},COLUMNS({conditions}))+1");
        var groupIds = scope.Bind("groupIds", $"INT({positions}/COLUMNS({conditions}))+1");
        var sourceColumns = scope.Bind("sourceColumns", $"IFERROR(_xlfn.CHOOSECOLS({fieldIndexes},{columns}),1)");
        var values = scope.Bind("comparisonValues", $"_xlfn.CHOOSECOLS({rows},{sourceColumns})");
        var blankRows = $"IF(ROWS({table})>1,_xlfn.DROP(ISBLANK({database.Text}),1),ISBLANK({headers}))";
        var physicalBlanks = scope.Bind("blankFields", $"_xlfn.CHOOSECOLS({blankRows},{sourceColumns})");
        var blank = scope.Bind("blankCriteria", $"{keys}=\"\"");
        var matches = BindDatabaseCriterionMatches(scope, keys, values, physicalBlanks, blank, wildcard, calcMode);

        // Columns in matches correspond to individual criteria. Count the failed
        // predicates within each criteria row, then union the populated rows.
        var groups = scope.Bind("groups", $"--(TRANSPOSE({groupIds})=_xlfn.SEQUENCE(1,ROWS({conditions})))");
        var active = scope.Bind("activeRows", $"TRANSPOSE(--(MMULT(--NOT({blank}),{groups})>0))");
        var conjunctions = scope.Bind("matchesRow", $"MMULT(1-{matches},{groups})=0");
        var selected = scope.Bind("selected", $"IF(SUM({active})=0,1,MMULT(--{conjunctions},{active})>0)");
        var invalid = nativeCalc ? "#VALUE!" : $"IF({calcMode ?? CalcRegexAvailable},MATCH(0,{{1,2;3,4}},0),#VALUE!)";
        var unknownHeader = $"SUMPRODUCT(--ISNA({fieldIndexes}))>0";
        var result = output is { } projection ? ReduceField(projection) : CountRecords();
        requiresSingleCellArray |= !namedDefinition;
        var formula = scope.Finish(call, result);
        // Calc imports XLSX with wildcard matching. Its native database function
        // preserves source criteria without the Excel array translation.
        if (nativeCalc) { formula = $"IF({CalcRegexAvailable},{call.Name}({database.Text},{field},{criteria.Text}),{formula})"; }
        else if (namedDefinition) { formula = $"SUMPRODUCT({formula})"; }
        CheckNesting(formula, call.Name);
        return formula;

        static string Capture(string area) => $"IF(ISBLANK({area}),\"\",{area})";

        bool Empty(int index) => call.Arguments[index].Start == call.Arguments[index].End;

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
                    var referenceTest = ReferenceSelectionTest(fieldArgument, includeAreas: true);
                    var reference = referenceTest is "TRUE()" or "FALSE()" ? referenceTest
                        : scope.Bind("isReference", $"IFERROR({referenceTest},FALSE())");
                    var number = scope.Bind("fieldNumber", $"IFERROR({selector}*1,0)");
                    var magnitude = scope.Bind("boundedField", $"MAX(0,MIN({number},{Dimension(SheetGeometry.MaxColumns + 1)}))");
                    var truncated = BindNonnegativeFloor(scope, "field", magnitude);
                    var approximate = reference == "TRUE()" ? truncated
                        : BindApproximateFloorOfBoundedMagnitude(scope, "field", magnitude, truncated);
                    var ordinal = reference == "TRUE()" ? truncated : reference == "FALSE()" ? approximate : $"IF({reference},{truncated},{approximate})";
                    index = scope.Bind("fieldIndex", $"IF(ISTEXT({selector}),{headerIndex},IF(SIGN({number})<0,-1,{ordinal}))");
                    if (reference != "TRUE()")
                    { missing = $"AND(NOT({reference}),NOT(ISTEXT({selector})),{index}=0)"; }
                }
            }
            var position = $"IFERROR(IF(({index}>0)*({index}<=COLUMNS({table})),{index},1),1)";
            return (selector, index, position, scope.Bind("values", $"_xlfn.CHOOSECOLS({rows},{position})"), missing);
        }

        string CountRecords()
            => $"IF({unknownHeader},{invalid},IF(ROWS({table})=1,0,IF(SUM({active})=0,ROWS({table})-1,SUMPRODUCT(--{selected}))))";

        string ReduceField((string? Selector, string Index, string Position, string Column, string? Missing) projection)
        {
            var (selector, index, position, column, missing) = projection;
            var reduction = sum ? $"IF(ISTEXT({column}),0,{column}*1)" : CountField(column, position);
            var total = $"SUMPRODUCT(IF({selected},{reduction},0))";
            var validity = $"IF(OR({unknownHeader},ISNA({index}),IFERROR({index}<1,TRUE())),{invalid},IF({index}>COLUMNS({table}),#VALUE!,IF(ROWS({table})=1,0,{total})))";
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

    private static string BindDatabaseCriterionMatches(LetScope scope, string keys, string values, string physicalBlanks, string blank, bool wildcard, string? calcMode)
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
            var source = RegexWorkbookString(pattern);
            var calcReplacement = RegexWorkbookString(replacement.Replace(@"\x{5C}", @"\\", StringComparison.Ordinal));
            var excelReplacement = RegexWorkbookString(replacement);
            return scope.Bind("wildcardPart", $"IF({calcMode},_xlfn.ORG.LIBREOFFICE.REGEX({value},{source},{calcReplacement},\"g\"),_xlfn.REGEXREPLACE({value},{source},{excelReplacement}))");
        }
    }
}
