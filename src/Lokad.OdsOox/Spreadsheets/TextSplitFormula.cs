using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string TextSplit = "COM.MICROSOFT.TEXTSPLIT";
    private const string NativeChooseRows = "_xlfn.CHOOSEROWS";
    private const string NativeVerticalStack = "_xlfn.VSTACK";
    private const string NativeArrayFilter = "_xlfn._xlws.FILTER";
    private const string TextSplitBindingPrefix = "_xlpm.x";
    private int textSplitBindings;
    private int compactTextSplitBindings;

    private string? CompileTextSplit(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 6 || arguments[0].Start == arguments[0].End) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference("TEXTSPLIT requires worksheet operands outside defined expressions and validation rules."); }

        var arrayContext = InAuthoredArrayCalculation();
        for (var index = 0; index < arguments.Count; index++)
        {
            if (index is 1 or 2 || !Present(index)) { continue; }
            if (HasCalcArrayArgument(arguments[index]) && !(ArrayControlHasBareRange(call, index) && !arrayContext))
            { return UnsupportedReference("TEXTSPLIT requires scalar text, mode and padding operands."); }
        }
        if (ArrayControlReachesGridEdge(call, 1) || ArrayControlReachesGridEdge(call, 2))
        { return UnsupportedReference("TEXTSPLIT delimiter ranges that reach the grid edge have no qualified used-area mapping."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(TextSplitBindingPrefix, nested: true,
            () => TextSplitBindingPrefix + XlsxWriter.ColumnName(++textSplitBindings));
        var eager = new List<string>(6);
        var failure = 0;
        string? fault = null;
        while (failure < arguments.Count && (fault = LiteralError(arguments[failure])) is null) { failure++; }
        if (fault is not null)
        {
            for (var index = 0; index < failure; index++)
            {
                if (!Present(index) || DelimiterLiteralLength(arguments[index]) is not null || TrySortLiteral(arguments[index], out _)) { continue; }
                if (index is 1 or 2)
                {
                    var raw = BindArrayOperand(scope, "raw", arguments[index]);
                    BindArrayOperandScalarState(scope, "operand", arguments[index], raw, eager);
                }
                else { ReadScalar(index, "operand"); }
            }
            if (eager.Count == 0) { return fault; }
            eager.Add(fault);
            return scope.Finish(call, FirstExpressionError(eager));
        }
        var text = ReadScalarText(0, "text");
        var columns = ReadDelimiters(1, "columns");
        var rows = ReadDelimiters(2, "rows");
        var skip = ReadFlag(3, "skip");
        var fold = ReadFlag(4, "fold");
        var pad = Present(5) ? ReadScalarText(5, "pad") : arguments.Count == 6 ? "\"\"" : "NA()";
        var length = scope.Bind("length", $"LEN({text})");
        var result = rows.Length == 0 && columns.Length == 0 ? PreserveSingletonMatrix(text) : Split();
        result = $"IF({length}=0,{InvalidSort},{result})";
        if (eager.Count > 0)
        {
            var error = scope.Bind("error", FirstExpressionError(eager));
            result = $"IF(ISERROR({error}),{error},{result})";
        }
        var formula = scope.Finish(call, result, CompactTextSplitBindings);
        CheckNesting(formula, "TEXTSPLIT");
        return formula;

        string Split()
        {
            var haystack = fold == "FALSE()" ? text : scope.Bind("haystack", $"IF({fold},LOWER({text}),{text})");
            var positions = scope.Bind("positions", $"{NativeSequence}({length}+1)");
            var unit = scope.Bind("unit", $"{length}+2");
            var textBound = TextSplitMaximumLength(arguments[0]);
            var bits = textBound is { } known ? System.Numerics.BitOperations.Log2((uint)Math.Max(1, known)) + 1 : DelimiterSearchBits;

            if (rows.Length == 0 || columns.Length == 0)
            {
                var vertical = rows.Length != 0;
                var cuts = CutPositions(vertical ? rows : columns, null, null);
                var fields = Fields(cuts);
                var keep = Keep(fields.Start, fields.End);
                var fallback = vertical ? "NA()" : pad;
                var filtered = scope.Bind("values", $"{NativeArrayFilter}(MID({text},{fields.Start},IF({keep},{fields.End}-{fields.Start}+1,0)),{keep},0)");
                var nonempty = vertical ? filtered : $"TRANSPOSE({filtered})";
                return $"IF(SUM({keep})=0,{PreserveSingletonMatrix(fallback)},{PreserveSingletonMatrix(nonempty)})";
            }

            // A column delimiter is legal only when all of it lies inside one row.
            var rowCuts = CutPositions(rows, null, null);
            var rowFields = Fields(rowCuts);
            var rowEndAtPosition = scope.Bind("rowEndAtPosition", $"{NativeChooseRows}({rowFields.End},MATCH({positions},{rowFields.Start},1))");
            var columnCuts = CutPositions(columns, rowEndAtPosition, rowCuts);
            var fieldsInGrid = Fields(columnCuts);
            var keepRows = Keep(rowFields.Start, rowFields.End);
            var rowCount = scope.Bind("rowCount", $"SUM({keepRows})");
            var keptRows = scope.Bind("keptRows", $"{NativeArrayFilter}({rowFields.Start},{keepRows},1)");
            var owningRow = scope.Bind("owningRow", $"MATCH({fieldsInGrid.Start},{rowFields.Start},1)");
            var first = scope.Bind("first", $"{NativeChooseRows}({rowFields.Start},{owningRow})");
            var last = scope.Bind("last", $"{NativeChooseRows}({rowFields.End},{owningRow})");
            var size = scope.Bind("size", $"{fieldsInGrid.End}-{fieldsInGrid.Start}+1");
            // An authored empty row has one empty field. A trailing column delimiter
            // does not create another field when it ends at the row boundary.
            var keepFields = scope.Bind("keepFields", $"{Keep(fieldsInGrid.Start, fieldsInGrid.End)}"
                + $"*((({fieldsInGrid.Start}<={last})+(({first}>{last})*({fieldsInGrid.Start}={first})))>0)");
            var keptStart = scope.Bind("keptStart", $"{NativeArrayFilter}({fieldsInGrid.Start},{keepFields},0)");
            var keptSize = scope.Bind("keptSize", $"{NativeArrayFilter}({size},{keepFields},0)");
            var ids = scope.Bind("ids", $"IF({keptStart}>0,MATCH({keptStart},{keptRows},1),0)");
            var rank = scope.Bind("rank", $"{NativeSequence}(IFERROR(ROWS({ids}),1))-IFERROR(MATCH({ids}-.5,{ids},1),0)");
            var columnCount = scope.Bind("columnCount", $"MAX(1,IF({ids}>0,{rank},0))");
            var occupied = scope.Bind("occupied", $"({ids}-1)*{columnCount}+{rank}");
            var rectangle = scope.Bind("rectangle", $"{NativeSequence}(MAX(1,{rowCount}*{columnCount}))");
            var sourceIndex = scope.Bind("sourceIndex", $"IFERROR(MATCH({rectangle},{occupied},1),1)");
            var pieces = scope.Bind("pieces", $"IF({NativeChooseRows}({occupied},{sourceIndex})={rectangle},"
                + $"MID({text},{NativeChooseRows}({keptStart},{sourceIndex}),{NativeChooseRows}({keptSize},{sourceIndex})),{pad})");
            return $"IF({rowCount}=0,NA(),_xlfn.WRAPROWS({PreserveSingletonMatrix(pieces)},{columnCount}))";

            (string Start, string End) CutPositions((string Pattern, int? Length, bool MayHaveSeveral) delimiter, string? rowLimit,
                (string Start, string End)? preceding)
            {
                var (delimiters, searchable) = BindDelimiterPatterns(scope, delimiter.Pattern, fold);
                var widths = scope.Bind("widths", $"LEN({delimiters})");
                var priority = scope.Bind("priority", $"{NativeSequence}(1,COLUMNS({delimiters}))");
                var stride = scope.Bind("stride", $"COLUMNS({delimiters})+1");
                var end = scope.Bind("end", $"{positions}+{widths}-1");
                var match = DelimiterMatch(haystack, positions, widths, searchable);
                if (rowLimit is not null) { match += $"*({end}<={rowLimit})"; }
                var terminal = $"({length}+1)*{stride}*{unit}+{length}+1";
                var order = delimiter.Length == 1 ? "1" : priority;
                var key = $"({positions}*{stride}+{order})*{unit}+{end}";
                var candidates = scope.Bind("candidates", $"_xlfn.TOCOL(IF({positions}>{length},IF({priority}=1,{terminal},NA()),IF({match},{key},NA())),2)");
                if (delimiter.Length == 1 && delimiter.MayHaveSeveral)
                { candidates = scope.Bind("distinct", $"_xlfn.UNIQUE({candidates})"); }
                if (preceding is { } bounds)
                {
                    var barriers = $"IF({bounds.Start}<={length},{bounds.Start}*{stride}*{unit}+{bounds.End},NA())";
                    candidates = scope.Bind("aligned", $"_xlfn._xlws.SORT(_xlfn.TOCOL({NativeVerticalStack}({candidates},{barriers}),2))");
                }
                // Single-character literals cannot overlap themselves or a row delimiter.
                var selected = delimiter.Length == 1 ? candidates : FollowCuts(candidates, stride);
                return (scope.Bind("start", $"QUOTIENT(QUOTIENT({selected},{unit}),{stride})"), scope.Bind("end", $"MOD({selected},{unit})"));
            }

            string FollowCuts(string candidates, string stride)
            {
                var count = scope.Bind("count", $"ROWS({candidates})");
                var ends = scope.Bind("ends", $"MOD({candidates},{unit})");
                var next = scope.Bind("next", $"IF({ends}>{length},{count},MATCH(({ends}+1)*{stride}*{unit}-1,{candidates},1)+1)");
                // Keep the selected prefix before the successor table. Each round
                // appends the next prefix and doubles every table entry's distance.
                var state = scope.Bind("path", $"{NativeVerticalStack}(1,{next})");
                for (var bit = 0; bit < bits; bit++)
                {
                    var prefix = Dimension(1 << bit);
                    var doubled = $"{NativeVerticalStack}(_xlfn.TAKE({state},{prefix}),{NativeChooseRows}({state},{state}+{prefix}))";
                    state = scope.Bind("path", bit < 3 || textBound is not null ? doubled : $"IF({length}>={prefix},{doubled},{state})");
                }
                return scope.Bind("selected", $"{NativeChooseRows}({candidates},_xlfn.TAKE({state},ROWS({state})-{count}))");
            }

            (string Start, string End) Fields((string Start, string End) cuts)
                => (scope.Bind("fieldStart", $"{NativeVerticalStack}(1,{cuts.End}+1)"),
                    scope.Bind("fieldEnd", $"{NativeVerticalStack}({cuts.Start}-1,{length})"));

            string Keep(string start, string end)
                => scope.Bind("keep", skip switch
                {
                    "FALSE()" => $"--({start}<={length})",
                    "TRUE()" => $"({start}<={length})*({end}>={start})",
                    _ => $"({start}<={length})*IF({skip},{end}>={start},1)"
                });
        }

        (string Pattern, int? Length, bool MayHaveSeveral) ReadDelimiters(int index, string stem)
        {
            if (!Present(index)) { return ("\"\"", 0, false); }
            var argument = arguments[index];
            var literal = DelimiterLiteralLength(argument);
            var raw = BindArrayOperand(scope, stem, argument);
            if (literal is not null) { return (raw, literal, false); }
            var scalar = BindArrayOperandScalarState(scope, stem, argument, raw, eager);
            if (SplitDelimiterIsText(argument)) { return (raw, TextSplitMaximumLength(argument), !IsScalarOrSingletonArray(argument)); }
            var fromCells = $"IF(ISTEXT({raw}),{raw},\"\")";
            if (scalar == "FALSE()") { return (scope.Bind(stem, fromCells), null, true); }
            var textValue = BindDelimiterText(scope, stem, raw);
            return (scalar == "TRUE()" ? textValue : scope.Bind(stem, $"IF({scalar},{textValue},{fromCells})"), null, true);
        }

        string ReadScalarText(int index, string stem)
        {
            var argument = arguments[index];
            if (TrySortLiteral(argument, out var value) && Math.Abs(value) < 1E15 && value == Math.Truncate(value))
            { return "\"" + (value == 0 ? "0" : value.ToString("0", CultureInfo.InvariantCulture)) + "\""; }
            var provenText = DelimiterOperandIsText(argument);
            var raw = ReadScalar(index, stem);
            if (DelimiterLiteralLength(argument) is not null) { return raw; }
            var textValue = provenText ? raw : BindDelimiterText(scope, stem, raw);
            // Reading an error-valued cell as text supplies Calc's numeric zero.
            return scope.Bind(stem + "text", $"IFERROR({textValue},\"0\")");
        }

        string ReadFlag(int index, string stem)
        {
            if (!Present(index)) { return "FALSE()"; }
            if (TrySortLiteral(arguments[index], out var value)) { return value == 0 ? "FALSE()" : "TRUE()"; }
            var raw = ReadScalar(index, stem);
            var number = BindCalcScalarCoercion(scope, stem, raw);
            return scope.Bind(stem, $"IFERROR(IF(ISBLANK({raw}),FALSE(),{number}<>0),FALSE())");
        }

        string ReadScalar(int index, string stem)
        {
            if (!arrayContext && ArrayAreaToken(call, index) is { ScalarCell: false } area)
            { return BindWorksheetCellIntersection(scope, stem, area).Value; }
            var argument = arguments[index];
            var raw = BindCalcScalarOperand(scope, stem, argument);
            if (DelimiterLiteralLength(argument) is null) { BindArrayOperandScalarState(scope, stem, argument, raw, eager); }
            return raw;
        }

        bool Present(int index) => index < arguments.Count && arguments[index].Start != arguments[index].End;

        string? LiteralError((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && IsError(tokens[start].Text)) { return tokens[start].Text; }
            return end == start + 2 && tokens[start].Text == "NA(" && tokens[start + 1].Text == ")" ? "NA()" : null;
        }
    }

    private bool SplitDelimiterIsText((int Start, int End) argument)
        => DelimiterOperandIsText(argument) || SortConstant(argument) is { } array
            && ReadSortConstant(array).All(element => array[element.Start] == '"');

    private int? TextSplitMaximumLength((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1) { return null; }
        if (SortConstant(argument) is { } array)
        {
            var elements = ReadSortConstant(array).ToArray();
            return elements.All(element => array[element.Start] == '"') ? elements.Max(element => element.Length - 2) : null;
        }
        return tokens[start].TextSplitLengthBound ?? DelimiterLiteralLength(argument);
    }

    private LetProgram CompactTextSplitBindings(LetProgram program)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in program.Declarations)
        {
            var name = binding.Name;
            if (!name.StartsWith(TextSplitBindingPrefix, StringComparison.Ordinal)
                || name.AsSpan(TextSplitBindingPrefix.Length).ContainsAnyExceptInRange('A', 'Z') || names.ContainsKey(name)) { continue; }
            // One Unicode letter per binding leaves room for the two live delimiter scans.
            names.Add(name, LetParameterPrefix + (char)(0x4E00 + compactTextSplitBindings++));
        }
        return RenameLetBindings(program, names);
    }
}
