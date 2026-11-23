using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DateValueBindingPrefix = "_xlpm.j";
    private const string DateValueCalcName = "_xlpm.jc";
    private const string DateValueClockName = "_xlpm.jt";
    private const string DateValueShortYearName = "_xlpm.jy";
    private const string DateValueIsoName = "_xlpm.ji";
    private const string DateValueIso = @"\A([+-]?[0-9]{3,})-([0-9]{1,2})-([0-9]{1,2})";
    private const string DateValueClock = @"(?i)(?:\A| )(?:[+-]?[0-9]+:[0-9.:,]* *(?:AM|PM)?|[+-]?[0-9]+ *(?:AM|PM))\z";
    private const string DateValueShortYear = @"\A(?:[0-9]{1,2}[./-][0-9]{1,2}[./-][0-9]{1,2}"
        + @"|[\p{L}\p{M}]+\.? [0-9]{1,2},? [0-9]{1,2}"
        + @"|[0-9]{1,2}\.? [\p{L}\p{M}]+\.?,? [0-9]{1,2}"
        + @"|[0-9]{1,2} [0-9]{1,2} [\p{L}\p{M}]+\.?)\z";
    private const string DateValueYearZero = @"(?<![0-9])00(?![0-9])";
    private int deferredDateValueCharacters;

    private string? CompileDateValue(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!DateCalendarSupported)
        { return UnsupportedReference("DATEVALUE requires a qualified null year and the default 1899-12-30 epoch; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }

        var prefix = DateValueBindingPrefix + call.Sequence.ToString(CultureInfo.InvariantCulture);
        var scope = new LetScope(prefix, nested: true);
        var argument = call.Arguments[0];
        var raw = scope.Bind("x", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        if (IsNumericOperand(argument))
        {
            // A known numeric expression can still fail with an authored error.
            var numeric = scope.Finish(call, $"IF(ISERROR({raw}),{raw},DATEVALUE(\"\"))");
            CheckNesting(numeric, call.Name);
            return numeric;
        }
        var cutoff = NullYear.ToString(CultureInfo.InvariantCulture);
        scope.BindName(DateValueCalcName, CalcRegexAvailable);
        scope.BindName(DateValueClockName, $"\"{DateValueClock}\"");
        scope.BindName(DateValueShortYearName, $"\"{DateValueShortYear}\"");
        scope.BindName(DateValueIsoName, $"\"{DateValueIso}\"");
        var text = scope.Bind("s", $"TRIM(SUBSTITUTE({raw},_xlfn.UNICHAR(160),\" \"))");
        var isoTime = scope.Bind("i", $"_xlfn.REGEXTEST({text},{DateValueIsoName}&\"T\",1)");
        var isoSeparator = scope.Bind("p", $"FIND(\"T\",UPPER({text}))");
        var suffix = scope.Bind("t", $"IFERROR(IF({DateValueCalcName},{CalcRegex(text, DateValueClockName)},_xlfn.REGEXEXTRACT({text},{DateValueClockName},0,1)),\"\")");
        var date = scope.Bind("d", $"IF(IF({DateValueCalcName},FALSE(),{isoTime}),LEFT({text},{isoSeparator}-1),TRIM(LEFT({text},LEN({text})-LEN({suffix}))))");
        var shortYear = scope.Bind("l", $"IF({DateValueCalcName},{CalcRegex(date, DateValueShortYearName, "!")}=\"!\",_xlfn.REGEXTEST({date},{DateValueShortYearName},1))");
        // Neither an explicit day nor month can be zero. Parse the leap-year spelling
        // in 2000 before validating the date in the authored 100-year window.
        var zero = $"\"{DateValueYearZero}\"";
        var safe = scope.Bind("e", $"IF({shortYear},IF({DateValueCalcName},{CalcRegex(date, zero, "2000")},_xlfn.REGEXREPLACE({date},{zero},\"2000\")),{date})");
        var native = scope.Bind("o", $"IF({DateValueCalcName},DATEVALUE({safe}),{ExcelLocalDate(safe)})");
        var fields = scope.Bind("gg", $"_xlfn.REGEXEXTRACT({date},{DateValueIsoName}&\"\\z\",2,1)");
        var isoYear = scope.Bind("ry", CapturedTimeField(fields, 1) + "*1");
        var isIso = scope.Bind("ii", $"IF({DateValueCalcName},FALSE(),IFERROR(ISNUMBER({isoYear}),FALSE()))");
        var year = scope.Bind("y", $"IF({isIso},{isoYear},{cutoff}+MOD(YEAR({native})-{cutoff},100))");
        var month = scope.Bind("dm", $"IF({isIso},{CapturedTimeField(fields, 2)}*1,MONTH({native}))");
        var day = scope.Bind("dd", $"IF({isIso},{CapturedTimeField(fields, 3)}*1,DAY({native}))");
        var (civilSerial, valid) = BindCivilDate(scope, year, month, day, "");
        var excelSerial = $"IF(OR({native}=0,{native}=60),#VALUE!,{native}+IF({native}<60,1,0))";
        var serial = scope.Bind("dt", $"IF(OR({isIso},{shortYear}),IF({valid},{civilSerial},#VALUE!),{excelSerial})");
        var clock = scope.Bind("c", $"IF({isoTime},MID({text},{isoSeparator}+1,LEN({text})),TRIM({suffix}))");
        var (total, validClock) = BindTextDateTime(scope, clock, date, isoTime, serial, ClockParse.Date);
        var parsed = $"IF({date}=\"\",#VALUE!,IF({clock}=\"\",IF({isoTime},#VALUE!,{serial}),IF({validClock},{ApproximateDateFloor(total)},#VALUE!)))";
        // Validate the local spelling and use its original time with the expanded year.
        // A full year avoids Calc's formula-group parser discarding the workbook window.
        var iso = $"TEXT({year},\"0000\")&\"-\"&{month}&\"-\"&{day}";
        var calc = $"IF({shortYear},IFERROR(DATEVALUE({iso}&{suffix})+0*DATEVALUE({safe}&{suffix}),DATEVALUE(\"\")),DATEVALUE({raw}))";
        var result = $"IF(ISERROR({raw}),{raw},IF({DateValueCalcName},{calc},IF(ISTEXT({raw}),IFERROR({parsed},#VALUE!),#VALUE!)))";
        var formula = scope.Finish(call, result);
        CheckNesting(formula, call.Name);
        return formula;
    }

    private static string CalcRegex(string text, string pattern) => $"_xlfn.ORG.LIBREOFFICE.REGEX({text},{pattern})";

    private static string CalcRegex(string text, string pattern, string replacement) => $"_xlfn.ORG.LIBREOFFICE.REGEX({text},{pattern},\"{replacement}\")";

    private static bool IsSharedDateValueBinding(LetDeclaration declaration)
        => declaration.Name is DateValueCalcName or DateValueClockName or DateValueShortYearName or DateValueIsoName;

    private static bool IsDerivedDateValueBinding(LetDeclaration declaration)
        => declaration.Name.StartsWith(DateValueBindingPrefix, StringComparison.Ordinal) && !declaration.Name.EndsWith('x');

    private static bool KeepDateValueBinding(LetDeclaration declaration, ref HashSet<string>? declared)
        => !IsSharedDateValueBinding(declaration) || (declared ??= new(StringComparer.Ordinal)).Add(declaration.Name);

    private static int DeferredDateValueLength(string expression, LetProgram? program)
    {
        if (program is null || !expression.Contains(DateValueBindingPrefix, StringComparison.Ordinal)) { return 0; }
        var length = 0;
        foreach (var declaration in program.Declarations)
        {
            if (IsSharedDateValueBinding(declaration))
            { length += expression.AsSpan().Count(declaration.Value.AsSpan()) * declaration.Value.Length; }
        }
        return length;
    }
}
