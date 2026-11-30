namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DatabaseSumBindingPrefix = "_xlpm.ds.";

    private string? CompileDatabaseSum(MappedCall call)
    {
        if (call.Arguments.Count != 3 || call.Arguments.Any(static arg => arg.Start == arg.End)) { Invalid(); }
        if (MatchingSyntax == FormulaMatchSyntax.RegularExpression)
        { return UnsupportedReference("DSUM with regular-expression criteria has no qualified mapping between Calc and Excel."); }
        if (StaticArea(call.Arguments[0]) is not { } database || StaticArea(call.Arguments[2]) is not { } criteria) { return null; }
        var bounds = CriteriaBounds(criteria.Area);
        if (bounds.Top == bounds.Bottom)
        { return UnsupportedReference("DSUM criteria require a header row and at least one condition row."); }
        if ((long)(bounds.Right - bounds.Left + 1) * (bounds.Bottom - bounds.Top) > SheetGeometry.MaxColumns)
        { return UnsupportedReference("The DSUM criteria exceed the XLSX array column bound."); }
        var fieldArgument = call.Arguments[1];
        if (!ScalarArgument(call, fieldArgument)) { return null; }
        var field = Argument(fieldArgument);

        var wildcard = MatchingSyntax == FormulaMatchSyntax.Wildcard;
        var scope = new LetScope("", nested: !wildcard, NextCompactDistributionBinding);
        var table = scope.BindName(CalendarPrefix(call, DatabaseSumBindingPrefix, nested: true) + "db", Capture(database.Text));
        var headers = scope.Bind("headers", $"_xlfn.TAKE({table},1)&\"\"");
        var rows = scope.Bind("records", $"IF(ROWS({table})>1,_xlfn.DROP({table},1),{headers})");
        var selector = scope.Bind("selector", field);
        var fieldIndex = scope.Bind("fieldIndex", $"IF(ISTEXT({selector}),_xlfn.XMATCH({selector}&\"\",{headers},0),TRUNC(IFERROR({selector}*1,0)))");
        var resultColumn = scope.Bind("values", $"_xlfn.CHOOSECOLS({rows},IFERROR(IF(({fieldIndex}>0)*({fieldIndex}<=COLUMNS({table})),{fieldIndex},1),1))");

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
        var physicalBlanks = scope.Bind("blankFields", $"_xlfn.CHOOSECOLS(IF(ROWS({table})>1,_xlfn.DROP(ISBLANK({database.Text}),1),ISBLANK({headers})),{sourceColumns})");
        var blank = scope.Bind("blankCriteria", $"{keys}=\"\"");
        var matches = BindDatabaseCriterionMatches(scope, keys, values, physicalBlanks, blank, wildcard);

        // Columns in matches correspond to individual criteria. Count the failed
        // predicates within each criteria row, then union the populated rows.
        var groups = scope.Bind("groups", $"--(TRANSPOSE({groupIds})=_xlfn.SEQUENCE(1,ROWS({conditions})))");
        var active = scope.Bind("activeRows", $"TRANSPOSE(--(MMULT(--NOT({blank}),{groups})>0))");
        var conjunctions = scope.Bind("matchesRow", $"MMULT(1-{matches},{groups})=0");
        var selected = scope.Bind("selected", $"IF(SUM({active})=0,1,MMULT(--{conjunctions},{active})>0)");
        var invalid = wildcard ? "#VALUE!" : $"IF({CalcRegexAvailable},MATCH(0,{{1,2;3,4}},0),#VALUE!)";
        var sum = $"SUMPRODUCT(IF({selected},IF(ISTEXT({resultColumn}),0,{resultColumn}*1),0))";
        var result = $"IF(ISERROR({selector}),{selector},IF(OR(SUMPRODUCT(--ISNA({fieldIndexes}))>0,ISNA({fieldIndex}),IFERROR({fieldIndex}<1,TRUE())),{invalid},IF({fieldIndex}>COLUMNS({table}),#VALUE!,IF(ROWS({table})=1,0,{sum}))))";
        requiresSingleCellArray |= !namedDefinition;
        var formula = scope.Finish(call, result);
        // Calc imports XLSX with wildcard matching. Its native database function
        // preserves source criteria without the Excel array translation.
        if (wildcard) { formula = $"IF({CalcRegexAvailable},DSUM({database.Text},{field},{criteria.Text}),{formula})"; }
        else if (namedDefinition) { formula = $"SUMPRODUCT({formula})"; }
        CheckNesting(formula, call.Name);
        return formula;

        static string Capture(string area) => $"IF(ISBLANK({area}),\"\",{area})";
    }

    private static string BindDatabaseCriterionMatches(LetScope scope, string keys, string values, string physicalBlanks, string blank, bool wildcard)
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
            var pattern = scope.Bind("pattern", WildcardRegexPattern(operand));
            textual = $"IFERROR(_xlfn.REGEXTEST({printable},{pattern},1),FALSE())";
        }
        var equal = scope.Bind("equal", $"IF(ISNUMBER({number}),{numericValues}*({numeric}={number})+ISTEXT({keys})*ISTEXT({values})*{exact},IF({operand}=\"\",{empty},NOT({empty})*{textual}))");
        var less = scope.Bind("less", Ordered("<"));
        var more = scope.Bind("greater", Ordered(">"));
        var lessOrEqual = scope.Bind("lessOrEqual", Ordered("<="));
        var moreOrEqual = scope.Bind("greaterOrEqual", Ordered(">="));
        return scope.Bind("individualMatches", $"IF({blank},1,IF({op}=\"<>\",1-{equal},IF({op}=\"<\",{less},IF({op}=\">\",{more},IF({op}=\"<=\",{lessOrEqual},IF({op}=\">=\",{moreOrEqual},{equal}))))))");

        string Ordered(string comparison)
            => $"IF(ISNUMBER({number}),{numericValues}*({numeric}{comparison}{number}),NOT({physicalBlanks})*ISTEXT({values})*({printable}{comparison}{operand}))";
    }
}
