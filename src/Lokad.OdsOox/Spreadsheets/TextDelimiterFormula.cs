namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string TextBefore = "COM.MICROSOFT.TEXTBEFORE";
    private const string TextAfter = "COM.MICROSOFT.TEXTAFTER";
    private const string NativeTextAfter = "_xlfn.TEXTAFTER";
    private const int DelimiterSearchBits = 15; // An XLSX cell holds at most 32,767 characters.

    private bool InTextDelimiter() => frames.Exists(static frame => frame.Mapped?.Name is TextBefore or TextAfter or TextSplit);
    private bool InTextSplit() => frames.Exists(static frame => frame.Mapped?.Name == TextSplit);

    private string EncodeDelimiterArray(string array)
    {
        var escapeClosing = array.Contains(']') && InTextSplit();
        if (!array.Contains('[') && !escapeClosing) { return array; }
        // Calc's XLSX importer can misread bracket literals inside LET.
        // Reconstruct the rectangle from its original element expressions.
        var elements = ReadSortConstant(array).ToArray();
        var rows = elements.GroupBy(static value => value.Row)
            .Select(row => Stack("_xlfn.HSTACK", row.Select(Element).ToArray())).ToArray();
        return elements.Length == 1 ? PreserveSingletonMatrix(rows[0]) : Stack("_xlfn.VSTACK", rows);

        string Element((int Start, int Length, int Row, int Column) value)
        {
            var text = array.Substring(value.Start, value.Length);
            return EscapeFormulaBrackets(text, escapeClosing);
        }

        static string Stack(string function, string[] values)
            => values.Length switch
            {
                1 => values[0],
                > 255 => Stack(function, values.Chunk(255).Select(chunk => Stack(function, chunk)).ToArray()),
                _ => function + "(" + string.Join(',', values) + ")"
            };
    }

    private static string EscapeFormulaBrackets(string literal, bool escapeClosing)
    {
        var escaped = literal.Replace("[", "\"&CHAR(91)&\"", StringComparison.Ordinal);
        return escapeClosing ? escaped.Replace("]", "\"&CHAR(93)&\"", StringComparison.Ordinal) : escaped;
    }

    private string? CompileTextDelimiter(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 6 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var before = call.Name == TextBefore;
        var name = before ? "TEXTBEFORE" : "TEXTAFTER";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires worksheet operands outside defined expressions and validation rules."); }

        var arrayContext = InAuthoredArrayCalculation();
        for (var i = 0; i < arguments.Count; i++)
        {
            if (i == 1 || arguments[i].Start == arguments[i].End) { continue; }
            if (HasCalcArrayArgument(arguments[i]) && !(ArrayControlHasBareRange(call, i) && !arrayContext))
            { return UnsupportedReference(name + " requires scalar text, occurrence, mode and fallback arguments."); }
        }
        if (ArrayControlReachesGridEdge(call, 1))
        { return UnsupportedReference(name + " delimiter ranges that reach the grid edge have no qualified used-area mapping."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var prefix = CalendarPrefix(call, "_xlpm.tb", nested: true);
        var ordinal = 0;
        var scope = new LetScope(prefix, nested: true, () => prefix + Dimension(ordinal++));
        var eager = new List<string>(6);
        var rawText = ReadScalar(0, "text", "\"\"");
        var hasDelimiter = Present(1);
        var delimiter = hasDelimiter ? BindArrayOperand(scope, "delimiter", arguments[1]) : "\"\"";
        var delimiterScalar = hasDelimiter ? BindArrayOperandScalarState(scope, "d", arguments[1], delimiter, eager) : "TRUE()";
        var rawInstance = ReadScalar(2, "instance", "1");
        var rawMode = ReadScalar(3, "mode", "0");
        var rawEnd = ReadScalar(4, "end", "0");
        var rawFallback = ReadScalar(5, "fallback", "\"\"");
        var occurrence = ReadOccurrence();
        var fold = ReadBoolean(3, "fold", rawMode);
        var boundary = ReadBoolean(4, "edge", rawEnd);
        var text = ReadText(0, "t.", rawText);
        var length = scope.Bind("length", $"LEN({text})");
        var fallback = arguments.Count == 6 ? ReadText(5, "f.", rawFallback) : "NA()";
        var pattern = ReadPatterns();
        var useSet = hasDelimiter && !IsScalarOrSingletonArray(arguments[1]);
        var delimiterError = ReadDelimiterError();
        var early = eager.Count == 0 ? "0" : scope.Bind("eager", FirstExpressionError(eager));
        var zero = scope.Bind("zero", $"IF({occurrence}=0,NA(),0)");
        var fault = scope.Bind("fault", FirstExpressionError([early, rawFallback, boundary, fold, occurrence, zero, delimiterError, rawText]));
        var maxLength = LiteralTextLength(0) ?? (1 << DelimiterSearchBits) - 1;
        var bits = 0;
        while (bits < DelimiterSearchBits && (1 << bits) <= maxLength) { bits++; }
        var result = useSet ? SearchSet() : SearchSingle();
        var expression = scope.Finish(call, $"IF(ISERROR({fault}),{fault},IF({length}=0,{InvalidSort},{result}))");
        CheckNesting(expression, name);
        return expression;

        string SearchSingle()
        {
            var normalized = pattern;
            var count = "0";
            if (!LiteralNumber(2, 1, out var index) || index < 0)
            {
                // Both editors find positive instances from the beginning.
                // Count those matches before resolving a negative instance.
                for (var bit = bits - 1; bit >= 0; bit--)
                {
                    var trial = scope.Bind("trial", $"{count}+{Dimension(1 << bit)}");
                    var found = $"NOT(ISNA({NativeTextAfter}({text},{normalized},{trial},--{fold},0)))";
                    count = scope.Bind("count", $"IF(({occurrence}<0)*({trial}<={length})*({normalized}<>\"\"),IF({found},{trial},{count}),{count})");
                }
            }
            var position = scope.Bind("position", $"IF({occurrence}<0,{count}+{occurrence}+1,{occurrence})");
            var extraction = $"_xlfn.{name}({text},{normalized},{position},--{fold},IF({occurrence}>0,--{boundary},0))";
            return $"IF({normalized}=\"\",{AtBoundary("0", occurrence, "-1")},IF({position}<1,{AtBoundary(count, position, "0")},"
                + $"IF({position}>{length}+--{boundary},{fallback},_xlfn.IFNA({extraction},{fallback}))))";
        }

        string SearchSet()
        {
            // Encode position, authored delimiter order and end in each key.
            // Flattening in row order puts the earliest match first.
            var (delims, searchable) = BindDelimiterPatterns(scope, pattern, fold);
            var haystack = scope.Bind("haystack", $"IF({fold},LOWER({text}),{text})");
            var widths = scope.Bind("widths", $"LEN({delims})");
            var positions = scope.Bind("positions", $"{NativeSequence}({length}+1)");
            var priorities = scope.Bind("priorities", $"{NativeSequence}(1,COLUMNS({delims}))");
            var stride = scope.Bind("stride", $"COLUMNS({delims})+1");
            var unit = scope.Bind("unit", $"{length}+2");
            var end = scope.Bind("end", $"{positions}+{widths}-1");
            var key = scope.Bind("key", $"(({positions}*{stride})+{priorities})*{unit}+{end}");
            var terminal = scope.Bind("terminal", $"(({length}+1)*{stride}+1)*{unit}+{length}+1");
            var matches = DelimiterMatch(haystack, positions, widths, searchable);
            var candidates = scope.Bind("candidates", $"IF({positions}>{length},IF({priorities}=1,{terminal},NA()),IF({matches},{key},NA()))");
            var keys = scope.Bind("keys", $"_xlfn.TOCOL({PreserveSingletonMatrix(candidates)},2)");
            var tail = scope.Bind("tail", $"ROWS({keys})");
            var ends = scope.Bind("ends", $"MOD({keys},{unit})");
            var nextKey = scope.Bind("nextkey", $"({ends}+1)*{stride}*{unit}");
            // The search key falls just before every candidate at the
            // requested position. Advance past the last smaller entry.
            var links = scope.Bind("links", $"IF({ends}>{length},{tail},MATCH({nextKey},{keys},1)+1)");

            // Doubling the successor table lets an occurrence skip spans
            // of non-overlapping matches without worksheet lambdas.
            var jumps = new List<string>(bits) { links };
            for (var bit = 1; bit < bits; bit++)
            {
                var previous = jumps[^1];
                jumps.Add(scope.Bind("jump", $"_xlfn.CHOOSEROWS({previous},{previous})"));
            }
            var radix = scope.Bind("radix", $"{tail}+1");
            var state = "1";
            for (var bit = bits - 1; bit >= 0; bit--)
            {
                var next = scope.Bind("next", $"INDEX({jumps[bit]},MOD({state},{radix}),1)");
                state = scope.Bind("state", $"IF({next}<{tail},({Dimension(1 << bit)}+QUOTIENT({state},{radix}))*{radix}+{next},{state})");
            }
            var count = scope.Bind("count", $"IF({tail}=1,0,QUOTIENT({state},{radix})+1)");
            var position = scope.Bind("position", $"IF({occurrence}<0,{count}+{occurrence}+1,{occurrence})");
            var distance = scope.Bind("distance", $"MAX(0,MIN({count},{position})-1)");
            var pick = "1";
            for (var bit = 0; bit < bits; bit++)
            {
                pick = scope.Bind("pick", $"IF(MOD(QUOTIENT({distance},{Dimension(1 << bit)}),2),INDEX({jumps[bit]},{pick},1),{pick})");
            }
            var match = scope.Bind("match", $"INDEX({keys},{pick},1)");
            var cut = before ? $"MID({text},1,QUOTIENT(QUOTIENT({match},{unit}),{stride})-1)" : $"MID({text},MOD({match},{unit})+1,{length})";
            return $"IF(({position}>=1)*({position}<={count}),{cut},{AtBoundary(count, position, "0")})";
        }

        string AtBoundary(string count, string position, string startPosition)
        {
            var end = before ? text : "\"\"";
            var start = before ? "\"\"" : text;
            var atEnd = $"IF({boundary}*({occurrence}>0)*({position}={count}+1),{end},";
            return atEnd + $"IF({boundary}*({occurrence}<0)*({position}={startPosition}),{start},{fallback}))";
        }

        string ReadScalar(int index, string stem, string defaultValue)
        {
            if (!Present(index)) { return defaultValue; }
            if (!arrayContext && ArrayAreaToken(call, index) is { ScalarCell: false } area)
            { return BindWorksheetCellIntersection(scope, stem, area).Value; }
            var argument = arguments[index];
            var raw = BindCalcScalarOperand(scope, stem, argument);
            BindArrayOperandScalarState(scope, stem, argument, raw, eager);
            return raw;
        }

        string ReadPatterns()
        {
            if (!hasDelimiter) { return delimiter; }
            if (LiteralTextLength(1) is not null) { return delimiter; }
            var matrixText = $"IF(ISTEXT({delimiter}),{delimiter},\"\")";
            if (delimiterScalar == "FALSE()") { return scope.Bind("patterns", matrixText); }
            var scalarText = ReadText(1, "d.", delimiter);
            return delimiterScalar == "TRUE()" ? scalarText : scope.Bind("patterns", $"IF({delimiterScalar},{scalarText},{matrixText})");
        }

        string ReadDelimiterError()
        {
            if (!hasDelimiter) { return "0"; }
            if (!useSet) { return delimiter; }
            if (SortConstant(arguments[1]) is { } literal
                && !ReadSortConstant(literal).Any(item => literal[item.Start] == '#'))
            { return "0"; }
            var extent = StaticOperandExtent(arguments[1]);
            var rows = BindOperandExtent(scope, "delimrows", "ROWS", delimiter, extent?.Rows);
            var columns = BindOperandExtent(scope, "delimcols", "COLUMNS", delimiter, extent?.Columns);
            return scope.Bind("delimitererror", BindFirstColumnError(scope, delimiter, rows, columns, "TRUE()", "0"));
        }

        string ReadText(int index, string stem, string raw)
        {
            if (!Present(index) || DelimiterOperandIsText(arguments[index])) { return raw; }
            return BindDelimiterText(scope, stem, raw);
        }

        string ReadOccurrence()
        {
            if (LiteralNumber(2, 1, out var number) && number == Math.Truncate(number) && number is >= int.MinValue and <= int.MaxValue)
            { return Dimension((int)number); }
            var value = Coerce("n.", rawInstance);
            var magnitude = BindApproximateNonnegativeFloor(scope, "n.", value, "2147483649");
            var integer = scope.Bind("integer", $"SIGN({value})*{magnitude}");
            return scope.Bind("occurrence", $"IF(({integer}<-2147483648)+({integer}>2147483647),{InvalidExpansion},{integer})");
        }

        string ReadBoolean(int index, string stem, string raw)
            => LiteralNumber(index, 0, out var number) ? number == 0 ? "FALSE()" : "TRUE()"
                : scope.Bind(stem, $"SIGN({Coerce(stem, raw)})<>0");

        string Coerce(string stem, string raw)
        {
            var coerced = BindCalcScalarCoercion(scope, stem, raw);
            return scope.Bind(stem + "number", $"IF(ISBLANK({raw}),0,{coerced})");
        }

        bool LiteralNumber(int index, int fallback, out double number)
        {
            if (!Present(index)) { number = fallback; return true; }
            return TrySortLiteral(arguments[index], out number);
        }

        int? LiteralTextLength(int index)
        {
            if (!Present(index)) { return null; }
            return DelimiterLiteralLength(arguments[index]);
        }

        bool Present(int index) => index < arguments.Count && arguments[index].Start != arguments[index].End;
    }

    private static (string Delimiters, string Searchable) BindDelimiterPatterns(LetScope scope, string pattern, string fold)
    {
        var delimiters = scope.Bind("delims", $"_xlfn.TOROW({PreserveSingletonMatrix(pattern)},0,TRUE())");
        return (delimiters, scope.Bind("searchable", $"IF({fold},LOWER({delimiters}),{delimiters})"));
    }

    private static string DelimiterMatch(string haystack, string positions, string widths, string searchable)
        => $"EXACT(MID({haystack},{positions},{widths}),{searchable})*({widths}>0)";

    private static string BindDelimiterText(LetScope scope, string stem, string raw)
        => BindCalcText(scope, stem, raw, pointwise: false);

    private static string BindCalcText(LetScope scope, string stem, string raw, bool pointwise)
    {
        var numeric = BindCalcNumberText(scope, stem, raw, pointwise);
        return scope.Bind(stem + "text",
            $"IF(ISBLANK({raw}),\"\",IF(ISLOGICAL({raw}),IF({raw},\"1\",\"0\"),IF(ISNUMBER({raw}),{numeric},{raw}&\"\")))");
    }

    private int? DelimiterLiteralLength((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1) { return null; }
        var token = tokens[start];
        var literal = token.AuthoredLiteral ?? token.Text;
        return literal.StartsWith('"') ? literal.Length - 2 : null;
    }

    private bool DelimiterOperandIsText((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1) { return tokens[start].ReturnsText || tokens[start].Text.StartsWith('"'); }
        var depth = 0;
        var concatenates = false;
        for (var i = start; i < end; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[i].Text;
            if (token.EndsWith('(')) { depth++; }
            else if (token == ")") { depth--; }
            else if (depth == 0 && token == "&") { concatenates = true; }
            else if (depth == 0 && token is "=" or "<>" or "<" or ">" or "<=" or ">=") { return false; }
        }
        return concatenates;
    }
}
