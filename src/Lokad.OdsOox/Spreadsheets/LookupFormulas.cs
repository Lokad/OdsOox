using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct LookupSearchChoice(string Carrier, string Condition, int Forward);

    private bool InLookupSearchChoice()
        => frames.Count == 2 && frames[1].Mapped is { Opening: 0, Name: XMatch or XLookup } lookup
            && lookup.Arguments.Count == (lookup.Name == XLookup ? 5 : 3) && IsCalcWorksheetFormula();

    private LookupSearchChoice? ReadLookupSearchChoice(MappedCall call, string rendered)
    {
        if (!InLookupSearchChoice() || call.Arguments is not [var condition, var yes, var no]
            || !IsDirectLocalFormulaCell(condition) || !TrySignedNumericLiteral(yes, out var first)
            || first is not (-1 or 1) || !TrySignedNumericLiteral(no, out var second) || second != -first)
        { return null; }

        return new(rendered, Argument(condition), (int)first);
    }

    private string? CompileExtendedLookup(MappedCall call, ReadOnlySpan<char> remaining, LookupSearchChoice? searchChoice)
    {
        var lookup = call.Name == XLookup;
        var count = call.Arguments.Count;
        if ((lookup ? count is < 3 or > 6 : count is < 2 or > 4)
            || Empty(1) || (lookup ? Empty(2) : Empty(0))) { Invalid(); }
        if (namedDefinition)
        { return UnsupportedReference("Extended lookups currently require a worksheet cell formula."); }

        var firstMode = lookup ? 4 : 2;
        if (!LiteralMode(firstMode, 0, out var match) || match is not (-1 or 0 or 1 or 2 or 3))
        { return UnsupportedReference("Extended lookup match mode requires a literal -1, 0, 1, 2 or 3."); }
        if (!LiteralMode(firstMode + 1, 1, out var search) || search is not (-2 or -1 or 1 or 2))
        {
            if (match == 0 && !Empty(firstMode) && call.Opening == 0 && remaining.TrimStart().IsEmpty
                && searchChoice is { } choice && CompileExtendedLookupDirection(call, choice) is { } live)
            { return live; }
            return UnsupportedReference("Extended lookup search mode requires a literal -2, -1, 1 or 2.");
        }
        var pattern = match > 1;
        if (pattern && Math.Abs(search) == 2)
        { return UnsupportedReference("Wildcard and regular expression lookups require a linear search."); }
        var numericMatch = pattern ? 0 : (int)match;

        var keys = Extent(1, vector: true, out var namedKeys);
        if (keys is null) { return null; }
        var resultExtent = keys.Value;
        var namedResults = false;
        if (lookup)
        {
            var results = Extent(2, vector: !authoredArray, out namedResults);
            if (results is null) { return null; }
            resultExtent = results.Value;
            // Calc treats a single search cell as a column. Only an authored
            // array declares where the extra return values belong.
            var aligned = keys.Value.Columns == 1 ? keys.Value.Rows == results.Value.Rows : keys.Value.Columns == results.Value.Columns;
            if (keys != results && (!authoredArray || !aligned))
            {
                return UnsupportedReference(authoredArray ? "An XLOOKUP array requires matching lookup-axis lengths."
                    : "XLOOKUP requires search and return vectors with the same dimensions.");
            }
            call.LookupArrayResult = authoredArray && (keys != results || namedKeys || namedResults);
            call.ScalarLookupResult = !authoredArray && keys == results && ScalarFallback();
        }
        var (keyStart, keyEnd) = Unwrap(call.Arguments[0]);
        var name = lookup ? "XLOOKUP" : "XMATCH";
        var arguments = call.Arguments.Select(Argument).ToArray();
        var key = arguments[0];
        var vector = arguments[1];
        var reference = keyEnd == keyStart + 1 && tokens[keyStart] is { ScalarCell: true } or { DefinedName: true };
        var fallback = lookup && count > 3 && !Empty(3) ? arguments[3] : null;
        var numericLiteral = TrySignedNumericLiteral(call.Arguments[0], out _) || key is "TRUE()" or "FALSE()";
        var opening = keyStart < keyEnd ? tokens[keyStart].Text : "";
        var textLiteral = keyEnd == keyStart + 1 && opening.StartsWith('"');
        var reduction = IsLookupReduction(keyStart, keyEnd);
        LookupRegex? regex = null;
        if (match == 3 && key.Length != 0 && !numericLiteral && !reduction)
        {
            regex = ReadLookupRegex(call.Arguments[0]);
            if (regex is null) { return null; }
        }
        var computedWildcard = match == 2 && key.Length != 0 && !reference && !numericLiteral && !textLiteral && !reduction;
        if (computedWildcard && (HasCalcArrayArgument(call.Arguments[0]) || HasThreeDimensionalMatrixOperand(call.Arguments[0])))
        { return UnsupportedReference("Wildcard lookup requires a scalar key."); }
        var computedPattern = computedWildcard || regex is { Source.Literal: false };
        if (reference)
        {
            // An explicit blank key searches for empty text. An omitted key
            // remains a native search for physically blank cells.
            arguments[0] = $"IF(ISBLANK({key}),\"\",{key})";
        }
        var nativeLookup = FutureCall(name, arguments);
        var native = nativeLookup;
        string? errorHit = null;
        if (reference && fallback is not null)
        {
            // Calc uses zero to decide whether a referenced error is a
            // miss. The native lookup supplies the error on a hit.
            var test = NumericComparisonPredicate(vector, "0", LookupComparison(numericMatch));
            if (numericMatch != 0 && search is (-1 or 1)) { test += $"+ISBLANK({vector})"; }
            var hit = $"ISNUMBER({LookupExtreme(true, $"1/({test})")})";
            var error = $"ISERROR({key})";
            native = $"IF(IF({error},NOT({hit}),FALSE()),{fallback},{native})";
            errorHit = hit;
        }
        var expression = native;
        if (reference || numericLiteral || textLiteral || reduction || regex is not null || computedWildcard)
        {
            var sequence = $"_xlfn.SEQUENCE(ROWS({vector}),COLUMNS({vector}),1,1)";
            var scope = authoredArray || textLiteral || regex is not null || computedWildcard ? null
                : new LetScope(CalendarPrefix(call, "_xlpm.lookup.", true), false);
            var patternScope = computedPattern ? new LetScope(CalendarPrefix(call, "_xlpm.lookup.", true), nested: !lookup) : null;
            var operand = patternScope?.Bind("key", key) ?? key;
            var choice = patternScope is null ? "1" : BindLookupRegexChoice(patternScope, regex, operand);
            var boundKey = reduction ? scope?.Bind("key", key) : null;
            var number = boundKey ?? $"({key})*1";
            var position = Position(lookup);
            // A computed key is bound inside the position argument. XLOOKUP
            // can still return a reference, including a reference to a blank.
            if (boundKey is not null) { position = $"IF(ISERROR({number}),{number},{position})"; }
            var ordinal = scope is { Count: > 0 } ? scope.Finish(position, logical: false, out _) : position;
            var useNumeric = reference ? $"OR(ISNUMBER({key}),ISLOGICAL({key}))" : null;
            if (useNumeric is not null) { ordinal = $"IF({useNumeric},{ordinal},{TextPosition(lookup)})"; }
            expression = lookup ? Project(ordinal, fallback) : ordinal;
            if (reference) { expression = $"IF(ISERROR({key}),{native},{expression})"; }
            if (reduction && authoredArray) { expression = $"IF(ISERROR({key}),{(lookup ? native : key)},{expression})"; }
            var excelProjection = expression;
            if (patternScope is not null)
            {
                if (lookup)
                {
                    var excel = patternScope.Finish(expression, logical: false, out _);
                    expression = $"IF({CalcRegexAvailable},{nativeLookup},{excel})";
                }
                else
                {
                    var calc = $"IF(ISERROR({operand}),{operand},_xlfn.XMATCH({operand},{vector},{Dimension((int)match)},{search.ToString(CultureInfo.InvariantCulture)}))";
                    expression = patternScope.Finish(call, $"IF({CalcRegexAvailable},{calc},{expression})");
                }
            }
            if (patternScope is not null && call.LookupArrayResult)
            {
                // Calc materializes the native slice at the authored array
                // boundary. Apply the logical coercion only on Excel's path.
                var values = patternScope.Bind("values", excelProjection);
                var materialized = patternScope.Finish(NumericLogicals(values), logical: false, out _);
                call.LookupArrayMaterialization = $"IF({CalcRegexAvailable},{nativeLookup},{materialized})";
            }
            // The native coordinate query handles errors from computed keys.
            var coordinate = InnermostMappedCall()?.Name;
            if (lookup && !reduction && coordinate is "ROW" or "COLUMN")
            {
                // Calc needs each coordinate query to receive the selected
                // reference directly. Handle a miss before querying.
                var miss = "NA()";
                if (fallback is not null)
                {
                    var (start, end) = Unwrap(call.Arguments[3]);
                    // Excel expects a reference operand even when the
                    // fallback evaluates to a scalar.
                    var fallbackOperand = end == start + 1 && tokens[start] is { ScalarCell: true } or { DefinedName: true }
                        ? fallback : $"IF(TRUE(),{fallback},INDEX({arguments[2]},1,1))";
                    miss = $"{coordinate}({fallbackOperand})";
                }
                string selection;
                if (scope is null)
                {
                    // ROW and COLUMN need the geometry of the selected cell
                    // or slice. Derive it from the ordinal before handling a miss.
                    var index = Position(lookup: false);
                    selection = Coordinate(index);
                }
                else
                {
                    var selected = scope.Bind("ordinal", position);
                    var result = $"IF({selected}=0,{miss},{coordinate}({Project(selected, null)}))";
                    selection = scope.Finish(result, logical: false, out _);
                }
                if (useNumeric is not null)
                {
                    var failedKey = $"({key})*1";
                    if (errorHit is not null)
                    { failedKey = $"IF({errorHit},{failedKey},{miss})"; }
                    selection = $"IF(ISERROR({key}),{failedKey},IF({useNumeric},{selection},{Coordinate(TextPosition(lookup: false))}))";
                }
                call.LookupQuery = patternScope is null ? selection
                    : $"IF({CalcRegexAvailable},{coordinate}({nativeLookup}),{patternScope.Finish(selection, logical: false, out _)})";

                string Coordinate(string index)
                {
                    var result = ArrayCoordinates(coordinate, index, keys.Value.Columns == 1, resultExtent);
                    return fallback is null ? result : $"_xlfn.IFNA({result},{miss})";
                }
            }
            if (patternScope is not null && call.ScalarLookupResult && coordinate == "TYPE")
            {
                var selected = patternScope.Bind("ordinal", ordinal);
                var result = Project(selected, fallback);
                // Calc classifies a successful reference to a formula cell as 8.
                var excel = $"IF(ISERROR({result}),16,IF(IFERROR(_xlfn.ISFORMULA({result}),FALSE()),8,TYPE({result})))";
                call.LookupQuery = $"IF({CalcRegexAvailable},TYPE({nativeLookup}),{patternScope.Finish(excel, logical: false, out _)})";
            }

            string Position(bool lookup)
            {
                if (computedWildcard)
                {
                    var numeric = NumericLookupPosition(null, operand + "*1", vector, sequence, 0, (int)search, lookup);
                    var text = TextPosition(lookup);
                    return ComputedError($"IF(OR(ISNUMBER({operand}),ISLOGICAL({operand})),{numeric},{text})");
                }
                if (!textLiteral && regex is null) { return NumericLookupPosition(scope, number, vector, sequence, numericMatch, (int)search, lookup); }
                var selected = TextPosition(lookup);
                return computedPattern ? ComputedError(selected) : selected;
            }

            string ComputedError(string value) => $"IF(ISERROR({operand}),{(lookup ? "#VALUE!" : operand)},{value})";

            string TextPosition(bool lookup)
            {
                var text = reference || computedWildcard ? $"({operand})&\"\"" : operand;
                return pattern ? PatternLookupPosition(text, vector, sequence, (int)match, (int)search, lookup, regex, choice, excelOnly: computedPattern)
                    : TextLookupPosition(text, vector, sequence, numericMatch, (int)search, lookup);
            }

            string Project(string selected, string? onMiss) => onMiss is null ? FutureCall(name, [selected, sequence, arguments[2]])
                : FutureCall(name, [selected, sequence, arguments[2], onMiss]);
        }
        CheckNesting(expression, name);
        return expression;

        string ArrayCoordinates(string coordinate, string index, bool columnVector, (int Rows, int Columns) extent)
        {
            var source = arguments[2];
            var first = $"{coordinate}(INDEX({source},1,1))";
            var vertical = $"COLUMNS({vector})=1";
            var rows = coordinate == "ROW";
            var step = rows ? $"({vertical})" : $"NOT({vertical})";
            var size = rows ? (columnVector ? 1 : extent.Rows) : (columnVector ? extent.Columns : 1);
            if (size != 1 || namedKeys || namedResults)
            {
                var height = rows ? $"IF({vertical},1,ROWS({source}))" : "1";
                var width = rows ? "1" : $"IF({vertical},COLUMNS({source}),1)";
                first = $"_xlfn.SEQUENCE({height},{width},{first},1)";
            }
            return $"{first}+({index}-1)*{step}";
        }

        bool Empty(int index) => call.Arguments[index].Start == call.Arguments[index].End;

        bool ScalarFallback()
        {
            if (count < 4 || Empty(3) || IsCalcScalarArgument(call.Arguments[3])) { return true; }
            var (start, end) = Unwrap(call.Arguments[3]);
            return end == start + 1 && tokens[start].DefinedName && lookupNames.Resolve(tokens[start].Text, context.Sheet) is (1, 1);
        }

        bool LiteralMode(int index, int fallback, out double value)
        {
            value = fallback;
            return index >= count || Empty(index) || TryNumericLiteral(call.Arguments[index], out value);
        }

        (int Rows, int Columns)? Extent(int index, bool vector, out bool named)
        {
            var (start, end) = Unwrap(call.Arguments[index]);
            named = end == start + 1 && tokens[start].DefinedName;
            (int Rows, int Columns)? extent = null;
            if (named)
            {
                extent = lookupNames.Resolve(tokens[start].Text, context.Sheet);
                if (extent is null)
                {
                    UnsupportedReference("An extended lookup name requires a fixed cell range in its visible scope.");
                    return null;
                }
            }
            else if (end == start + 1 && tokens[start].Area is { First.Shape: 0, Last.Shape: 0 } area && SameWorksheet(area))
            { extent = (Math.Abs(area.Last.Row - area.First.Row) + 1, Math.Abs(area.Last.Column - area.First.Column) + 1); }
            if (extent is null || vector && extent.Value.Rows != 1 && extent.Value.Columns != 1)
            {
                UnsupportedReference(vector ? "Extended lookup ranges require one bounded worksheet row or column."
                    : "XLOOKUP returns require a bounded worksheet cell area.");
                return null;
            }
            return extent;
        }
    }

    private string? CompileExtendedLookupDirection(MappedCall call, LookupSearchChoice choice)
    {
        var lookup = call.Name == XLookup;
        var (start, end) = Unwrap(call.Arguments[^1]);
        if (end != start + 1 || !ReferenceEquals(tokens[start].Text, choice.Carrier)
            || !IsDirectLocalFormulaCell(call.Arguments[0])
            || DirectionVector(call.Arguments[1]) is not { } source)
        { return null; }

        if (lookup && (DirectionVector(call.Arguments[2]) != source
            || !IsDirectLocalFormulaCell(call.Arguments[3])))
        { return null; }

        var key = Argument(call.Arguments[0]);
        var keys = Argument(call.Arguments[1]);
        var mode = choice.Carrier;
        var name = lookup ? "XLOOKUP" : "XMATCH";
        var returns = lookup ? Argument(call.Arguments[2]) : "";
        var fallback = lookup ? Argument(call.Arguments[3]) : "";
        var native = lookup ? FutureCall(name, [key, keys, returns, fallback, "0", mode])
            : FutureCall(name, [key, keys, "0", mode]);
        var references = lookup ? $"AND(ISREF({keys}),ISREF({returns}))" : $"ISREF({keys})";
        var calc = $"IF(ISERROR({mode}),{mode},{GuardReferences(native)})";

        var scope = new LetScope("_xlpm.lookup.", nested: false);
        var branches = choice.Forward == 1 ? "1,-1" : "-1,1";
        var direction = scope.Bind("direction", $"IF({choice.Condition}*1,{branches})");
        var function = $"IF({direction}=1,15,14)";
        var sequence = $"_xlfn.SEQUENCE(ROWS({keys}),COLUMNS({keys}),1,1)";
        var includes = $"NOT(ISBLANK({keys}))*NOT(ISERROR({keys}))";
        var filteredKeys = Filter(keys);
        var filteredPositions = Filter(sequence);
        var text = ExactTextLookupDivision($"({key})&\"\"", filteredKeys, filteredPositions);
        var numbers = $"({NumericComparisonPredicate(keys, key + "*1", "=")})";
        var search = new LetScope(scope.Prefix, nested: false);
        var ordinal = search.Bind("ordinal", $"IF(OR(ISNUMBER({key}),ISLOGICAL({key})),"
            + $"IFERROR({LookupExtreme(function, $"{sequence}/{numbers}")},0),IFERROR({LookupExtreme(function, text)},0))");
        var body = $"IF({ordinal}=0,NA(),{ordinal})";
        var failedKey = key;
        if (lookup)
        {
            var values = new LetScope(scope.Prefix, nested: false);
            var indices = source.Horizontal ? $"1,{ordinal}" : $"{ordinal},1";
            var selected = values.Bind("selected", $"IF({ordinal}=0,{fallback},INDEX({returns},{indices}))");
            body = values.Finish(NumericLogicals(selected), logical: false, out _);
            // Calc checks for an exact numeric zero before returning an
            // error-valued key or the fallback.
            var zero = LookupExtreme(maximum: true, $"1/({NumericComparisonPredicate(keys, "0", "=")})");
            failedKey = $"IF(ISNUMBER({zero}),{key},{fallback})";
        }

        var excel = $"IF(ISERROR({key}),{failedKey},{search.Finish(body, logical: false, out _)})";
        if (lookup)
        {
            var dimension = source.Horizontal ? "COLUMNS" : "ROWS";
            excel = $$"""IF({{dimension}}({{keys}})={{dimension}}({{returns}}),{{excel}},VALUE("lookup size"))""";
        }
        excel = scope.Finish($"IF(ISERROR({direction}),{direction},{GuardReferences(excel)})", logical: false, out _);
        var expression = $"IF({CalcRegexAvailable},{calc},{excel})";
        if (expression.Length > MaxFormulaLength || !FitsNesting(expression)) { return null; }
        context.Unsupported($"The XLSX {name} keeps the direction cell editable. Calc has distinct invalid direction and edited range errors. XLSX uses #VALUE! for an invalid direction or unequal ranges and #REF! for removed key or result ranges.");
        arrayFormula = true;
        return expression;

        (int Length, bool Horizontal)? DirectionVector((int Start, int End) argument)
        {
            var (first, last) = Unwrap(argument);
            if (last != first + 1 || tokens[first] is not
                {
                    AuthoredReference: true, ContainsAbsentWorksheet: false,
                    Area: { First: { Sheet: null, Shape: 0 }, Last: { Sheet: null, Shape: 0 } } area
                })
            { return null; }

            var rows = area.Last.Row - area.First.Row;
            var columns = area.Last.Column - area.First.Column;
            return (rows, columns) switch
            {
                (> 0, 0) => (rows + 1, false),
                (0, > 0) => (columns + 1, true),
                _ => null
            };
        }

        string Filter(string value) => $"_xlfn._xlws.FILTER({value},{includes},0)";
        string GuardReferences(string value) => $"IF(IFERROR({references},FALSE()),{value},{ReferenceErrorFormula})";
    }

    private string CompileLookupPositionQuery(MappedCall call)
    {
        var expression = TokenText((call.Opening, tokens.Count)) + ")";
        if (call.Arguments.Count != 1) { return expression; }
        return LookupQuery(call) ?? expression;
    }

    private string? LookupQuery(MappedCall call)
    {
        var (start, end) = Unwrap(call.Arguments[0]);
        if (end != start + 1 || tokens[start].LookupQuery is not { } query) { return null; }
        CheckNesting(query, call.Name);
        return query;
    }

    private bool IsLookupReduction(int start, int end)
        => start < end && tokens[start].Text is { } opening && opening.EndsWith('(')
            && IsNativeReductionFunction(opening[..^1]) && IsCompleteNativeCall(start, end);

    private static string NumericLookupPosition(LetScope? scope, string number, string vector, string sequence,
        int match, int search, bool lookup)
    {
        var binary = Math.Abs(search) == 2;
        var reverse = (search < 0) ^ (binary && match < 0);
        var missing = lookup ? "0" : "NA()";
        if (match == 0) { return IfMissing(Exact(), missing); }

        var eligible = NumericComparisonPredicate(vector, number, LookupComparison(match));
        var best = LookupExtreme(match < 0, $"({vector}*1)/({eligible})");
        if (binary)
        {
            var selected = Select(reverse, NumericComparisonPredicate(vector, best, "="));
            if (match < 0)
            {
                // With a lower value before the equal run, Calc starts at
                // the first exact position. Otherwise it uses the last fit.
                var lower = NumericComparisonPredicate(vector, number, "<");
                var hasLower = $"ISNUMBER({LookupExtreme(true, $"1/({lower})")})";
                var firstEqual = Select(search < 0, NumericComparisonPredicate(vector, number, "="));
                selected = IfMissing($"IF({hasLower},{firstEqual},NA())", selected);
            }
            return IfMissing(selected, missing);
        }

        var blanks = $"ISBLANK({vector})";
        if (scope is null)
        {
            // The authored output can bind the lookup itself. An inline
            // position keeps its expressions out of a nested LET initializer.
            var selected = Select(reverse, NumericComparisonPredicate(vector, best, "="));
            selected = ExactOrLaterBlank(Exact(), selected, Select(!reverse, blanks), reverse);
            return IfMissing(selected, missing);
        }

        var nearest = scope.Bind("nearest", IfMissing(best, "\"\""));
        var tied = NumericComparisonPredicate(vector, nearest, "=");
        var position = scope.Bind("position", $"IF(ISNUMBER({nearest}),{IfMissing(Select(reverse, tied), "0")},0)");
        // A later blank takes precedence over a nearest number. An exact
        // numeric match still wins in either traversal direction.
        var lastBlank = scope.Bind("blank", IfMissing(Select(!reverse, blanks), "0"));
        var after = reverse ? "<" : ">";
        position = scope.Bind("selected", $"IF(AND({lastBlank}>0,{nearest}<>({number}),OR({position}=0,{lastBlank}{after}{position})),{lastBlank},{position})");
        return lookup ? position : $"IF({position}=0,{missing},{position})";

        string Exact() => Select(reverse, NumericComparisonPredicate(vector, number, "="));
        string Select(bool last, string test) => LookupExtreme(last, $"{sequence}/({test})");
        static string IfMissing(string expression, string fallback) => $"IFERROR({expression},{fallback})";
    }

    private static string TextLookupPosition(string key, string vector, string sequence, int match, int search, bool lookup)
    {
        var reverse = search < 0;
        var binary = Math.Abs(search) == 2;
        var include = match == 0 ? $"NOT(ISBLANK({vector}))*NOT(ISERROR({vector}))" : $"ISTEXT({vector})";
        var keys = $"_xlfn._xlws.FILTER({vector},{include},0)";
        var positions = $"_xlfn._xlws.FILTER({sequence},{include},0)";
        var hasKeys = match == 0 ? $"SUMPRODUCT(--({include}))>0" : $"SUMPRODUCT(--{include})>0";
        var missing = lookup ? "0" : "NA()";
        if (match == 0 || binary)
        {
            // The filtered array keeps the whole predicate in a scalar formula.
            var exact = LookupExtreme(reverse, ExactTextLookupDivision(key, keys, positions));
            if (match == 0)
            {
                // Editors that coerce logicals to digits in text functions
                // still retain their input strings in a native range search.
                var native = $"_xlfn.XMATCH({key},{vector},0,{(reverse ? "-1" : "1")})";
                var selectedExact = $"IF(EXACT(UPPER(TRUE()),\"1\"),{native},IF({hasKeys},{exact},NA()))";
                return $"IFERROR({selectedExact},{missing})";
            }
            if (match < 0)
            {
                // Calc uses the last equal item if no smaller text precedes the equal run.
                var hasLower = $"SUMPRODUCT(--({keys}<({key})))>0";
                exact = $"IF({hasLower},{exact},NA())";
            }
            var nearest = NativePosition(match.ToString(CultureInfo.InvariantCulture), reverse ^ (match < 0));
            return $"IF({hasKeys},IFERROR({exact},IFERROR({nearest},{missing})),{missing})";
        }

        var blank = LookupExtreme(!reverse, $"{sequence}/ISBLANK({vector})");
        var selected = ExactOrLaterBlank(LinearPosition("0"), LinearPosition(match.ToString(CultureInfo.InvariantCulture)), blank, reverse);
        return $"IFERROR({selected},{missing})";

        string LinearPosition(string mode) => $"IF({hasKeys},{NativePosition(mode, reverse)},NA())";

        string NativePosition(string mode, bool backwards)
        {
            var orderedKeys = keys;
            var orderedPositions = positions;
            // Reorder the filtered keys and their paired ordinals together.
            // A forward scan then sees equal candidates in traversal order.
            if (backwards)
            {
                orderedKeys = $"_xlfn.SORTBY({keys},{positions},-1)";
                orderedPositions = $"_xlfn.SORTBY({positions},{positions},-1)";
            }
            return $"_xlfn.XLOOKUP({key},{orderedKeys},{orderedPositions},,{mode},1)";
        }

    }

    private static string ExactTextLookupDivision(string key, string keys, string positions)
        => $"{positions}/EXACT({LookupUppercase(keys)},{LookupUppercase(key)})";

    private static string LookupUppercase(string value)
    {
        // Preserve Calc's sharp S and expand Latin ligatures before casing.
        ReadOnlySpan<(char Lower, string Upper)> substitutions =
            [('ß', "ẞ"), ('ﬀ', "FF"), ('ﬁ', "FI"), ('ﬂ', "FL"), ('ﬃ', "FFI"), ('ﬄ', "FFL"), ('ﬅ', "ST"), ('ﬆ', "ST")];
        foreach (var (lower, upper) in substitutions) { value = $"SUBSTITUTE({value},\"{lower}\",\"{upper}\")"; }
        return $"UPPER({value})";
    }

    private static string ExactOrLaterBlank(string exact, string nearest, string blank, bool reverse)
        => $"IFERROR({exact},{LookupExtreme(!reverse, $"CHOOSE({{1,2}},{nearest},{blank})")})";

    private static string LookupComparison(int mode) => mode switch { -1 => "<=", 1 => ">=", _ => "=" };

    private static string LookupExtreme(bool maximum, string operand)
        => LookupExtreme(maximum ? "14" : "15", operand);

    private static string LookupExtreme(string function, string operand)
        => $"_xlfn.AGGREGATE({function},6,{operand},1)";

    private bool ReturnsLookupArray((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].LookupArrayResult;
    }

    private static bool IsExtendedLookupVector(MappedCall call) => call.Name switch
    {
        XMatch => call.Arguments.Count == 1,
        XLookup => call.Arguments.Count is 1 or 2,
        _ => false
    };

    private bool InExtendedLookupScalarArgument() => ExtendedLookupCall() is { } call && !IsExtendedLookupVector(call);

    private MappedCall? ExtendedLookupCall()
    {
        if (mappedFunctions == 0) { return null; }
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            if (frames[index].Mapped is { Name: XMatch or XLookup } call) { return call; }
        }
        return null;
    }

    private string? CompileLookup(MappedCall call)
    {
        var match = call.Name == "MATCH";
        var count = match ? 3 : 4;
        if (call.Arguments.Count < count - 1 || call.Arguments.Count > count
            || call.Arguments.Take(count - 1).Any(argument => argument.Start == argument.End)) { Invalid(); }
        int? direction = 1;
        if (call.Arguments.Count == count)
        {
            var mode = Argument(call.Arguments[^1]);
            if (mode is "" or "FALSE()") { direction = 0; }
            else if (mode != "TRUE()")
            {
                if (TrySignedNumericLiteral(call.Arguments[^1], out var modeValue))
                {
                    var sorted = match ? Math.Truncate(modeValue) : modeValue == 0 ? 0 : 1;
                    if (sorted is < -1 or > 1)
                    { return UnsupportedReference("MATCH mode must truncate to -1, 0 or 1."); }
                    direction = (int)sorted;
                }
                else { direction = null; }
            }
        }
        if (namedDefinition)
        { return UnsupportedReference("Array lookup expressions in named definitions have no implemented mapping."); }
        var source = ReadMatchingRange(call.Arguments[1], call.Name, "Lookup arrays currently require bounded cell rectangles.");
        if (source is not { } searchRange || searchRange.Bounds is not { } bounds) { return null; }
        var (table, _, area) = searchRange;
        if (match && bounds.Rows != 1 && bounds.Columns != 1)
        { return UnsupportedReference("MATCH requires one row or column."); }
        var horizontal = match ? bounds.Rows == 1 : call.Name == "HLOOKUP";
        var vector = match ? table : area is { } directArea ? LegacyLookupEdge(directArea, horizontal, lastEdge: false)
            : horizontal ? $"INDEX({table},1,0)" : $"INDEX({table},0,1)";
        var extent = horizontal ? bounds.Rows : bounds.Columns;
        if (direction != 0 || area is null)
        { return CompileLiveLegacyLookup(call, table, vector, horizontal, extent, direction, namedTable: area is null); }
        var key = Argument(call.Arguments[0]);
        string predicate; var predicateDepth = 2;
        if (key is "TRUE()" or "FALSE()" || TryNumericLiteral(call.Arguments[0], out _))
        {
            if (key is "TRUE()" or "FALSE()") { key = key == "TRUE()" ? "1" : "0"; }
            predicate = NumericPredicate(vector, key, "=");
        }
        else
        {
            var text = FormulaStringLiteral(call.Arguments[0]);
            if (text is null || MatchingSyntax == FormulaMatchSyntax.RegularExpression
                && (text.Length == 0 || NeedsRegularExpressionLookup(text)))
            { return CompileLiveLegacyLookup(call, table, vector, horizontal, extent, 0, namedTable: false); }
            var textPredicate = MatchingPredicate(vector, text, true, out predicateDepth);
            if (textPredicate is null) { return null; }
            predicate = textPredicate;
        }
        // Excel does not treat a computed scalar as MATCH's lookup array.
        var single = horizontal ? bounds.Columns == 1 : bounds.Rows == 1;
        var position = single ? "IF(" + predicate + ",1,NA())" : "MATCH(1," + predicate + ",0)";
        var depth = predicateDepth + (match ? 1 : 2);
        if (functions + depth > 64) { Limit("A translated lookup exceeds the XLSX 64-function nesting bound."); }
        arrayFormula = true;
        if (match) { return position; }
        var index = Argument(call.Arguments[2]);
        if (int.TryParse(index, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ordinal) && ordinal >= 1 && ordinal <= extent)
        { return Select(index); }
        var literal = TryNumericLiteral(call.Arguments[2], out var number);
        if (literal && (number < 1 || Math.Floor(number) > extent))
        { return UnsupportedReference("A literal lookup result index is outside the table."); }
        var (indexStart, indexEnd) = Unwrap(call.Arguments[2]);
        var direct = indexEnd == indexStart + 1 && tokens[indexStart].Area is { } indexArea && IsSingleCell(indexArea);
        var prefix = "_xlpm.lookup" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
        var value = prefix + "index";
        var input = prefix + "input";
        var size = (horizontal ? "ROWS(" : "COLUMNS(") + table + ")";
        const string invalidIndex = "CHOOSE(0,1)";
        // Check bounds before the match. INDEX with zero can return a whole axis.
        var scalar = literal || direct;
        var selector = scalar ? index : input;
        var binding = scalar ? "" : $"{input},{index},";
        // Some consumers reject scalar arguments to dimension queries.
        var dimensions = scalar ? "" : $"IFERROR(ROWS({input}),1)=1,IFERROR(COLUMNS({input}),1)=1,";
        var selection = $"IF(AND({dimensions}{value}>=1,{value}<={size}),{Select(value)},{invalidIndex})";
        var expression = $"_xlfn.LET({binding}{value},INT({selector}),{selection})";
        CheckNesting(expression, call.Name);
        return expression;

        string Select(string index) => horizontal ? $"INDEX({table},{index},{position})" : $"INDEX({table},{position},{index})";
    }

    private static string LegacyLookupEdge(FormulaArea area, bool horizontal, bool lastEdge)
    {
        var left = area.First.Column <= area.Last.Column ? area.First : area.Last;
        var right = area.First.Column <= area.Last.Column ? area.Last : area.First;
        var top = area.First.Row <= area.Last.Row ? area.First : area.Last;
        var bottom = area.First.Row <= area.Last.Row ? area.Last : area.First;
        var prefix = area.First.Sheet is { } sheet ? QuoteSheet(sheet) + "!" : "";
        if (horizontal)
        {
            var row = lastEdge ? bottom : top;
            return prefix + Address(left, row) + ":" + Address(right, row);
        }
        var column = lastEdge ? right : left;
        return prefix + Address(column, top) + ":" + Address(column, bottom);

        static string Address(ReferenceEnd column, ReferenceEnd row)
            => (column.FixedColumn ? "$" : "") + XlsxWriter.ColumnName(column.Column) + (row.FixedRow ? "$" : "")
                + row.Row.ToString(CultureInfo.InvariantCulture);
    }
}
