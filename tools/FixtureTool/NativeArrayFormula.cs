using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace Lokad.OdsOox.FixtureTool;

internal readonly record struct FormulaScalar(double? Number, string? Text, bool? Logical, string? Error)
{
    public static FormulaScalar Numeric(double value) => new(value, null, null, null);
    public static FormulaScalar String(string value) => new(null, value, null, null);
    public static FormulaScalar Boolean(bool value) => new(null, null, value, null);
    public static FormulaScalar Failure(string value) => new(null, null, null, value);
    public bool Blank => Number is null && Text is null && Logical is null && Error is null;
}

// Development-only expression reader for bounded, authored array-calculation probes.
// It has no source-formula compiler dependency and accepts equivalent native arithmetic.
internal sealed class NativeArrayFormula(string source, string sheet, bool date1904, bool unicodePositions,
    IReadOnlyDictionary<string, NativeArrayFormula.Node>? namedLookups)
{
    public NativeArrayFormula(string source, string sheet, bool date1904, bool unicodePositions)
        : this(source, sheet, date1904, unicodePositions, null) { }

    private const string UnicodeScalar = "(?:[\\uD800-\\uDBFF][\\uDC00-\\uDFFF]|[^\\uD800-\\uDFFF])";
    internal sealed record Area(string Sheet, int Top, int Left, int Bottom, int Right);
    internal abstract record Node;
    private sealed record Constant(FormulaScalar Value) : Node;
    private sealed record Omitted : Node;
    private sealed record Matrix(Node[][] Rows) : Node;
    private sealed record Reference(Area Bounds) : Node;
    private sealed record ReferenceUnion(Reference[] Members) : Node;
    private sealed record Binary(string Operator, Node Left, Node Right) : Node;
    private sealed record Call(string Name, Node[] Arguments) : Node;
    private sealed record Variable(string Name) : Node;
    private sealed record Binding(string Name, Func<int, int, FormulaScalar> Evaluate, IReadOnlyList<Area> References, (int Rows, int Columns)? Size,
        bool IsReferenceUnion, Area? ReferenceAddress, Binding? Parent)
    {
        public Dictionary<Call, ScanPrefix>? ScanPrefixes { get; set; }
    }

    private sealed record ScanPrefix(int Rows, List<FormulaScalar> Values);
    private static bool IsQuantile(string name) => name is "PERCENTILE" or "QUARTILE"
        or "_XLFN.PERCENTILE.INC" or "_XLFN.PERCENTILE.EXC" or "_XLFN.QUARTILE.INC" or "_XLFN.QUARTILE.EXC";
    private static bool IsRank(string name) => name is "RANK" or "_XLFN.RANK.EQ" or "_XLFN.RANK.AVG";
    private static bool IsSequenceStatistic(string name) => name is "MEDIAN" or "STDEV" or "STDEVP" or "VAR" or "VARP"
        or "AVEDEV" or "DEVSQ" or "SKEW" or "_XLFN.SKEW.P" or "KURT" || IsTypedStatistic(name);
    private static bool IsTypedStatistic(string name) => name is "AVERAGEA" or "MINA" or "MAXA" or "STDEVA" or "STDEVPA" or "VARA" or "VARPA";
    private static bool IsPairedStatistic(string name) => name is "CORREL" or "PEARSON" or "COVAR"
        or "SLOPE" or "INTERCEPT" or "RSQ" or "FORECAST" or "STEYX";
    private static bool IsExtendedLookup(string name) => name is "_XLFN.XMATCH" or "_XLFN.XLOOKUP";
    private int position;
    private int depth;
    public List<Area> References { get; } = [];

    public Node Parse()
    {
        var node = Expression(); Space();
        if (position != source.Length) { throw new FormatException("Unexpected native expression text."); }
        return node;
    }

    private static Call CreateCall(string name, Node[] arguments)
    {
        if (name.Equals("_xlfn.LET", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Length < 3 || arguments.Length % 2 != 1) { throw new FormatException("Invalid native LET bindings."); }
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < arguments.Length - 1; i += 2)
            {
                if (arguments[i] is not Variable parameter) { throw new FormatException("A LET parameter is not an identifier."); }
                if (!names.Add(parameter.Name)) { throw new FormatException("A LET parameter is duplicated."); }
            }
        }
        return new Call(name, arguments);
    }

    internal Node FromResolvedExpression(NameValue value)
    {
        if (value.Area is { } address)
        {
            var area = new Area(address.Sheet, address.Top, address.Left, address.Bottom, address.Right);
            References.Add(area);
            return new Reference(area);
        }
        if (value.Number is { } number) { return new Constant(FormulaScalar.Numeric(number)); }
        if (value.Boolean is { } logical) { return new Constant(FormulaScalar.Boolean(logical)); }
        if (value.Error is { } error) { return new Constant(FormulaScalar.Failure(error)); }
        if (value.Computation is not { } computation) { throw new FormatException("Missing resolved expression."); }
        if (computation.Literal is { } literal)
        {
            return computation.Operator switch
            {
                "parameter" => new Variable(literal),
                "text" => new Constant(FormulaScalar.String(literal)),
                "number" => new Constant(FormulaScalar.Numeric(double.Parse(literal, CultureInfo.InvariantCulture))),
                _ => throw new FormatException("Unexpected resolved literal.")
            };
        }
        var arguments = computation.Arguments.Select(FromResolvedExpression).ToArray();
        if (computation.Operator is "+" or "-" or "*" or "/" or "^" or "=" or "<>" or "<" or "<=" or ">" or ">=")
        {
            if (arguments is not [var left, var right]) { throw new FormatException("Invalid resolved binary expression."); }
            return new Binary(computation.Operator, left, right);
        }
        return CreateCall(computation.Operator, arguments);
    }

    public Node ParseLookup()
    {
        var lookup = Parse();
        return lookup is Reference or Constant ? lookup
            : throw new FormatException("A bound lookup name must refer to one worksheet area or scalar literal.");
    }

    public FormulaScalar Calculate(Node node, Func<Area, int, int, FormulaScalar> cell, Func<Area, bool> containsFormula,
        ((int Row, int Column) Origin, IReadOnlyDictionary<string, int> SheetNumbers)? location)
    {
        Binding? bindings = null;
        Dictionary<Call, ScanPrefix>? rootScanPrefixes = null;
        return Evaluate(node, 0, 0);

        FormulaScalar ExtendedLookup(Call call, int row, int column)
        {
            var arguments = call.Arguments;
            var lookup = call.Name == "_XLFN.XLOOKUP";
            if (lookup ? arguments.Length is < 3 or > 6 : arguments.Length is < 2 or > 4)
            { throw new FormatException("An extended lookup has the wrong number of arguments."); }
            var search = arguments[1];
            if (Shape(search) is not { } size
                || size.Rows != 1 && size.Columns != 1 || lookup && Shape(arguments[2]) != size)
            { throw new FormatException("The fixture requires bounded search and return vectors of equal shape."); }
            var key = arguments[0] is Omitted && lookup ? default : Evaluate(arguments[0], row, column);
            if (key.Error is not null) { return key; }
            var match = Mode(lookup ? 4 : 2, 0);
            var order = Mode(lookup ? 5 : 3, 1);
            if (match is not (-1 or 0 or 1) || order is not (-2 or -1 or 1 or 2))
            { throw new FormatException("An extended lookup has an unexpected match or search mode."); }
            var length = Math.Max(size.Rows, size.Columns);
            if (Math.Abs(order) == 2)
            {
                for (var i = 1; i < length; i++)
                {
                    if (Compare(Item(i - 1), Item(i)) * Math.Sign(order) > 0)
                    { throw new FormatException("A binary lookup vector has the wrong sort order."); }
                }
            }
            var step = order < 0 ? -1 : 1;
            int? closest = null;
            for (var i = step == 1 ? 0 : length - 1; i >= 0 && i < length; i += step)
            {
                var candidate = Item(i);
                if (candidate.Error is not null) { continue; }
                if (candidate.Blank || key.Blank)
                {
                    if (candidate.Blank && key.Blank) { return Found(i); }
                    continue;
                }
                var compared = Compare(candidate, key);
                if (compared == 0) { return Found(i); }
                if (Math.Sign(compared) == match
                    && (closest is not { } previous || Compare(candidate, Item(previous)) * match < 0))
                { closest = i; }
            }
            if (closest is { } index) { return Found(index); }
            if (!lookup || arguments.Length == 3 || arguments[3] is Omitted) { return FormulaScalar.Failure("#N/A"); }
            var fallback = Evaluate(arguments[3], row, column);
            return fallback.Blank ? FormulaScalar.Numeric(0) : fallback;

            double Mode(int index, double fallback) => index >= arguments.Length || arguments[index] is Omitted
                ? fallback : Evaluate(arguments[index], row, column).Number ?? double.NaN;

            FormulaScalar Item(int index) => From(search, index);
            FormulaScalar From(Node vector, int index) =>
                Evaluate(vector, size.Columns == 1 ? index : 0, size.Rows == 1 ? index : 0);

            FormulaScalar Found(int index)
            {
                if (!lookup) { return FormulaScalar.Numeric(index + 1); }
                var selected = From(arguments[2], index);
                return selected.Blank ? FormulaScalar.Numeric(0) : selected;
            }
        }

        (int[] Order, bool ColumnVector) VectorOrder(Call call)
        {
            if (call.Arguments is not [var input, var selector, var third] || Shape(input) is not { } size
                || size.Rows != 1 && size.Columns != 1 || Shape(selector) != size)
            { throw new FormatException("The fixture requires a bounded vector and an aligned selection vector."); }
            var column = size.Columns == 1;
            var length = Math.Max(size.Rows, size.Columns);
            var indexes = Enumerable.Range(0, length);
            if (call.Name == "_XLFN._XLWS.FILTER")
            {
                return (indexes.Where(index => Number(At(index), out var selected) ? selected != 0
                    : throw new FormatException("The vector filter requires a numeric or logical mask.")).ToArray(), column);
            }
            var direction = Evaluate(third, 0, 0).Number;
            if (direction is not (-1 or 1)) { throw new FormatException("The fixture requires an explicit vector sort direction."); }
            var comparer = Comparer<FormulaScalar>.Create(Compare);
            var sorted = direction == 1 ? indexes.OrderBy(At, comparer) : indexes.OrderByDescending(At, comparer);
            return (sorted.ToArray(), column);

            FormulaScalar At(int index) => Evaluate(selector, column ? index : 0, column ? 0 : index);
        }

        FormulaScalar TextJoin(Node[] arguments)
        {
            List<string> delimiters = [];
            foreach (var value in TextValues(arguments[0]))
            {
                if (value.Error is not null) { return value; }
                delimiters.Add(Text(value));
            }
            var flag = Evaluate(arguments[1], 0, 0);
            if (flag.Error is not null) { return flag; }
            if (!Number(flag, out var skip))
            {
                if (!bool.TryParse(flag.Text, out var logical)) { return FormulaScalar.Failure("#VALUE!"); }
                skip = logical ? 1 : 0;
            }
            return JoinText(arguments.Skip(2), delimiters, skip != 0);
        }

        FormulaScalar JoinText(IEnumerable<Node> inputs, IReadOnlyList<string> delimiters, bool skipEmpty)
        {
            var text = new StringBuilder();
            var joined = 0;
            foreach (var argument in inputs)
            {
                foreach (var value in TextValues(argument))
                {
                    if (value.Error is not null) { return value; }
                    var entry = Text(value);
                    if (skipEmpty && entry.Length == 0) { continue; }
                    var delimiter = joined == 0 ? "" : delimiters[(joined - 1) % delimiters.Count];
                    if ((long)text.Length + delimiter.Length + entry.Length > 32767) { return FormulaScalar.Failure("#VALUE!"); }
                    text.Append(delimiter).Append(entry);
                    joined++;
                }
            }
            return FormulaScalar.String(text.ToString());
        }

        IEnumerable<FormulaScalar> TextValues(Node argument)
        {
            var size = Shape(argument) ?? throw new FormatException("A native text-joining argument must have rectangular dimensions.");
            for (var y = 0; y < size.Rows; y++)
            {
                for (var x = 0; x < size.Columns; x++) { yield return Evaluate(argument, y, x); }
            }
        }

        FormulaScalar AggregateArray(Node[] expressions, bool average)
        {
            if (expressions.Length == 0) { throw new FormatException("An array aggregate needs at least one argument."); }
            var dimensions = expressions.Select(Shape).ToArray();
            if (dimensions[0] is not { } size || dimensions.Any(d => d != size))
            { return FormulaScalar.Failure("#VALUE!"); }
            double sum = 0; List<double> numbers = [];
            for (var row = 0; row < size.Rows; row++)
            {
                for (var column = 0; column < size.Columns; column++)
                {
                    var product = 1d;
                    foreach (var expression in expressions)
                    {
                        var value = Evaluate(expression, row, column);
                        if (value.Error is not null) { return value; }
                        if (average) { if (value.Number is { } number) { numbers.Add(number); } }
                        else { product *= value.Number ?? 0; }
                    }
                    if (!average) { sum += product; if (!double.IsFinite(product) || !double.IsFinite(sum)) { return FormulaScalar.Failure("#NUM!"); } }
                }
            }
            if (!average) { return FormulaScalar.Numeric(sum); }
            if (numbers.Count == 0) { return FormulaScalar.Failure("#DIV/0!"); }
            var scale = numbers.Max(Math.Abs);
            return FormulaScalar.Numeric(scale == 0 ? 0 : numbers.Sum(number => number / scale) / numbers.Count * scale);
        }

        (int Rows, int Columns)? Shape(Node expression)
        {
            if (expression is Constant) { return (1, 1); }
            if (expression is Matrix matrix) { return (matrix.Rows.Length, matrix.Rows[0].Length); }
            if (expression is Reference reference) { return Extent(reference.Bounds); }
            if (expression is ReferenceUnion) { return null; }
            if (expression is Variable variable) { return Resolve(variable.Name).Size; }
            if (expression is Binary binary) { return Merge([Shape(binary.Left), Shape(binary.Right)]); }
            var call = (Call)expression;
            if (call.Name == "N" && call.Arguments is [var operand] && IsReferenceValue(operand)) { return (1, 1); }
            if (call.Name == "INDEX")
            {
                return IndexInput(call) is { } array && Shape(array) is { } extent && IndexSelection(call, extent, out _) is { } selected
                    ? (selected.Rows, selected.Columns) : (1, 1);
            }
            if (IsSequenceStatistic(call.Name) || IsPairedStatistic(call.Name) || IsQuantile(call.Name) || IsRank(call.Name)
                || call.Name is "SUMPRODUCT" or "AVERAGE" or "SUM" or "SUMSQ" or "PRODUCT" or "MIN" or "MAX"
                or "SMALL" or "LARGE" or "_XLFN.AGGREGATE" or "TRIMMEAN" or "MATCH" or "ROWS" or "COLUMNS" or "ISREF"
                or "T" or "TYPE" or "ERROR.TYPE" or "NETWORKDAYS.INTL" or "WORKDAY.INTL" or "_XLFN.TEXTJOIN" or "_XLFN.CONCAT" or "_XLFN.SHEET"
                || call.Name == "_XLFN.LAMBDA" || IsExtendedLookup(call.Name)) { return (1, 1); }
            if (call.Name == "_XLFN.LET") { return InBindings(call, Shape); }
            if (call.Name is "_XLFN._XLWS.FILTER" or "_XLFN.SORTBY")
            {
                var (order, column) = VectorOrder(call);
                var length = Math.Max(order.Length, 1);
                return column ? (length, 1) : (1, length);
            }
            if (call.Name == "_XLFN.MAP" && call.Arguments is [var mapped, _]) { return Shape(mapped); }
            if (call.Name == "_XLFN.SCAN" && call.Arguments is [_, var scanned, _]) { return Shape(scanned); }
            if (call.Name == "_XLFN.REGEXEXTRACT" && call.Arguments is [_, Constant { Value.Text: { } pattern }, Constant { Value.Number: 2 }, _])
            { return (1, new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).GetGroupNumbers().Length - 1); }
            if (call.Name == "IF" && call.Arguments is [var test, var whenTrue, var whenFalse] && Shape(test) == (1, 1))
            {
                // A scalar condition selects a branch with its original dimensions.
                return Number(Evaluate(test, 0, 0), out var flag) ? Shape(flag == 0 ? whenFalse : whenTrue) : (1, 1);
            }
            if (call.Name == "_XLFN.SEQUENCE")
            {
                var sequence = ReadSequence(call);
                return sequence.Failure is null ? (sequence.Rows, sequence.Columns) : (1, 1);
            }
            if (call.Name == "_XLFN.TOCOL" && call.Arguments.Length == 1)
            {
                return Shape(call.Arguments[0]) is { } size ? (checked(size.Rows * size.Columns), 1) : null;
            }
            if (call.Name is "_XLFN.TAKE" or "_XLFN.DROP")
            {
                return ArraySlice(call) is { } slice ? (slice.Rows, slice.Columns) : null;
            }
            if (call.Name == "TRANSPOSE" && call.Arguments is [var original] && Shape(original) is { } transposed)
            { return (transposed.Columns, transposed.Rows); }
            if (call.Name == "MMULT")
            { return MatrixProductShape(call) is { } product ? (product.Rows, product.Columns) : (1, 1); }
            if (call.Name == "_XLFN.WRAPROWS")
            { return WrapRowsShape(call) is { } wrapped ? (wrapped.Rows, wrapped.Columns) : (1, 1); }
            if (call.Name == "_XLFN.EXPAND")
            { return ExpandShape(call) is { } expanded ? (expanded.Rows, expanded.Columns) : (1, 1); }
            if (call.Name == "_XLFN.CHOOSECOLS" && call.Arguments.Length > 1 && Shape(call.Arguments[0]) is { } source)
            { return (source.Rows, call.Arguments.Length - 1); }
            if (call.Name is "_XLFN.VSTACK" or "_XLFN.HSTACK") { return StackExtent(call); }
            return Merge(call.Arguments.Select(Shape));

            static (int Rows, int Columns)? Extent(Area area) => (area.Bottom - area.Top + 1, area.Right - area.Left + 1);
            static (int Rows, int Columns)? Merge(IEnumerable<(int Rows, int Columns)?> values)
            {
                var rows = 1; var columns = 1;
                foreach (var value in values)
                {
                    if (value is not { } size) { return null; }
                    rows = Math.Max(rows, size.Rows); columns = Math.Max(columns, size.Columns);
                }
                return (rows, columns);
            }
        }

        (int Top, int Left, int Rows, int Columns)? ArraySlice(Call call)
        {
            if (call.Arguments.Length is not (2 or 3) || Shape(call.Arguments[0]) is not { } size)
            { return null; }
            var drop = call.Name == "_XLFN.DROP";
            if (!SliceAxis(1, size.Rows, out var top, out var height) || !SliceAxis(2, size.Columns, out var left, out var width))
            { return null; }
            return (top, left, height, width);

            bool SliceAxis(int index, int extent, out int origin, out int count)
            {
                origin = 0;
                count = extent;
                if (index == call.Arguments.Length || call.Arguments[index] is Omitted) { return true; }
                if (!Number(Evaluate(call.Arguments[index], 0, 0), out var requested) || Math.Abs(requested) < 1) { return false; }
                var selected = (int)Math.Min(Math.Abs(requested), extent);
                origin = drop ? (requested > 0 ? selected : 0) : (requested < 0 ? extent - selected : 0);
                count = drop ? extent - selected : selected;
                return count > 0;
            }
        }

        (int Rows, int Inner, int Columns)? MatrixProductShape(Call call)
            => call.Arguments is [var left, var right] && Shape(left) is { } a && Shape(right) is { } b && a.Columns == b.Rows
                ? (a.Rows, a.Columns, b.Columns) : null;

        (int Rows, int Columns, int SourceColumns, int Count)? WrapRowsShape(Call call)
        {
            if (call.Arguments is not [var vector, var width] || Shape(vector) is not { } size || size.Rows > 1 && size.Columns > 1
                || !Number(Evaluate(width, 0, 0), out var requested) || requested is < 1 or > 16_384)
            { return null; }
            var count = checked(size.Rows * size.Columns);
            var columns = (int)requested;
            return (1 + (count - 1) / columns, columns, size.Columns, count);
        }

        (int Rows, int Columns, int SourceRows, int SourceColumns)? ExpandShape(Call call)
        {
            if (call.Arguments is not [var operand, var height, var width, _] || Shape(operand) is not { } source
                || !Number(Evaluate(height, 0, 0), out var rows) || rows > 1_048_576 || rows < source.Rows
                || !Number(Evaluate(width, 0, 0), out var columns) || columns > 16_384 || columns < source.Columns)
            { return null; }
            return ((int)rows, (int)columns, source.Rows, source.Columns);
        }

        (int Rows, int Columns)? StackExtent(Call call)
        {
            var vertical = call.Name == "_XLFN.VSTACK";
            var rows = 0;
            var columns = 0;
            foreach (var item in call.Arguments)
            {
                if (Shape(item) is not { } size) { return null; }
                rows = vertical ? checked(rows + size.Rows) : Math.Max(rows, size.Rows);
                columns = vertical ? Math.Max(columns, size.Columns) : checked(columns + size.Columns);
            }
            return (rows, columns);
        }

        Binding Resolve(string name)
        {
            for (var bound = bindings; bound is not null; bound = bound.Parent)
            { if (bound.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { return bound; } }
            throw new FormatException("An identifier is not bound by the native LET expression.");
        }

        bool IsReferenceUnion(Node expression)
            => expression is ReferenceUnion || expression is Variable variable && Resolve(variable.Name).IsReferenceUnion;

        bool IsReferenceValue(Node expression)
            => IsReferenceUnion(expression) || ReferenceAddress(expression) is not null;

        static Node? IndexInput(Call call) => call.Name == "INDEX" && call.Arguments.Length is 2 or 3 ? call.Arguments[0] : null;

        Area? ReferenceAddress(Node expression) => expression switch
        {
            Reference direct => direct.Bounds,
            Variable variable => Resolve(variable.Name).ReferenceAddress,
            Call index when IndexInput(index) is { } input && ReferenceAddress(input) is { } table => IndexedArea(index, table, out _),
            Call { Name: "IF", Arguments: [var condition, var whenTrue, var whenFalse] }
                when Number(Evaluate(condition, 0, 0), out var flag) => ReferenceAddress(flag == 0 ? whenFalse : whenTrue),
            _ => null
        };

        Area? IndexedArea(Call call, Area area, out FormulaScalar failure)
        {
            var size = (area.Bottom - area.Top + 1, area.Right - area.Left + 1);
            if (IndexSelection(call, size, out failure) is not { } selected) { return null; }
            var top = area.Top + selected.Row;
            var left = area.Left + selected.Column;
            return new(area.Sheet, top, left, top + selected.Rows - 1, left + selected.Columns - 1);
        }

        (int Row, int Column, int Rows, int Columns)? IndexSelection(Call call, (int Rows, int Columns) size, out FormulaScalar failure)
        {
            var row = Evaluate(call.Arguments[1], 0, 0);
            var column = call.Arguments.Length == 3 ? Evaluate(call.Arguments[2], 0, 0) : FormulaScalar.Numeric(0);
            if (call.Arguments.Length == 2 && size.Rows == 1) { (row, column) = (column, row); }
            if (row.Error is not null) { failure = row; return null; }
            if (column.Error is not null) { failure = column; return null; }
            if (row.Number is not { } y || column.Number is not { } x || y != 0 && y < 1 || x != 0 && x < 1)
            { failure = FormulaScalar.Failure("#VALUE!"); return null; }
            if (y > size.Rows || x > size.Columns)
            { failure = FormulaScalar.Failure("#REF!"); return null; }
            failure = default;
            return (y == 0 ? 0 : (int)y - 1, x == 0 ? 0 : (int)x - 1, y == 0 ? size.Rows : 1, x == 0 ? size.Columns : 1);
        }

        FormulaScalar EvaluateIndex(Call call, Reference table, int row, int column, bool preserveBlank)
        {
            if (IndexedArea(call, table.Bounds, out var failure) is not { } address) { return failure; }
            var selected = ReadReference(address, row, column);
            return !preserveBlank && selected.Blank ? FormulaScalar.Numeric(0) : selected;
        }

        FormulaScalar ReadReference(Area area, int row, int column)
        {
            var y = area.Top == area.Bottom ? 0 : row;
            var x = area.Left == area.Right ? 0 : column;
            return y <= area.Bottom - area.Top && x <= area.Right - area.Left
                ? cell(area, y, x) : FormulaScalar.Failure("#N/A");
        }

        T InBindings<T>(Call call, Func<Node, T> body)
        {
            var caller = bindings;
            try
            {
                for (var index = 0; index < call.Arguments.Length - 1; index += 2)
                {
                    var parameter = (Variable)call.Arguments[index];
                    var expression = call.Arguments[index + 1]; var areas = BoundAreas(expression).Distinct().ToArray();
                    var size = Shape(expression); var environment = bindings;
                    Dictionary<(int Row, int Column), FormulaScalar> values = [];
                    bindings = new Binding(parameter.Name, (r, c) =>
                    {
                        if (size is { } extent) { r = extent.Rows == 1 ? 0 : r; c = extent.Columns == 1 ? 0 : c; }
                        if (values.TryGetValue((r, c), out var cached)) { return cached; }
                        var saved = bindings; bindings = environment;
                        try
                        {
                            var result = expression is Call index && IndexInput(index) is Reference table
                                ? EvaluateIndex(index, table, r, c, preserveBlank: true) : Evaluate(expression, r, c);
                            values.Add((r, c), result);
                            return result;
                        }
                        finally { bindings = saved; }
                    }, areas, size, IsReferenceUnion(expression), ReferenceAddress(expression), environment);
                }
                return body(call.Arguments[^1]);
            }
            finally { bindings = caller; }
        }

        IEnumerable<Area> BoundAreas(Node expression)
        {
            if (expression is Variable variable) { foreach (var area in Resolve(variable.Name).References) { yield return area; } }
            else if (expression is Reference reference) { yield return reference.Bounds; }
            else if (expression is ReferenceUnion group) { foreach (var member in group.Members) { yield return member.Bounds; } }
            else if (expression is Binary binary)
            {
                foreach (var area in BoundAreas(binary.Left)) { yield return area; }
                foreach (var area in BoundAreas(binary.Right)) { yield return area; }
            }
            else if (expression is Call call)
            {
                if (call.Name == "_XLFN.LET")
                { foreach (var area in Areas(call)) { yield return area; } }
                else if (call.Name == "_XLFN.LAMBDA")
                { foreach (var area in LambdaAreas(call)) { yield return area; } }
                else { foreach (var argument in call.Arguments) { foreach (var area in BoundAreas(argument)) { yield return area; } } }
            }
        }

        Area[] LambdaAreas(Call call)
        {
            if (call.Arguments.Length == 0) { throw new FormatException("A native LAMBDA needs a body."); }
            var outer = bindings;
            try
            {
                foreach (var argument in call.Arguments.AsSpan()[..^1])
                {
                    if (argument is not Variable parameter) { throw new FormatException("A LAMBDA parameter is not an identifier."); }
                    bindings = new Binding(parameter.Name, (_, _) => default, [], (1, 1), false, null, bindings);
                }
                return BoundAreas(call.Arguments[^1]).ToArray();
            }
            finally { bindings = outer; }
        }

        FormulaScalar? CollectNumbers(IEnumerable<Node> arguments, int row, int column, List<double> numbers, bool includeTextAndLogicals)
        {
            foreach (var item in arguments)
            {
                if (item is ReferenceUnion group)
                {
                    if (CollectNumbers(group.Members, row, column, numbers, includeTextAndLogicals) is { } error) { return error; }
                }
                else if (Shape(item) is { } size && (item is Reference or Matrix || size != (1, 1)))
                {
                    for (var y = 0; y < size.Rows; y++)
                    {
                        for (var x = 0; x < size.Columns; x++)
                        {
                            var scalar = Evaluate(item, y, x);
                            if (scalar.Error is not null) { return scalar; }
                            if (scalar.Number is { } number) { numbers.Add(number); }
                            else if (includeTextAndLogicals && !scalar.Blank) { numbers.Add(scalar.Logical is true ? 1 : 0); }
                        }
                    }
                }
                else
                {
                    var scalar = Evaluate(item, row, column);
                    if (scalar.Error is not null) { return scalar; }
                    if (includeTextAndLogicals)
                    {
                        if (!scalar.Blank) { numbers.Add(scalar.Number ?? (scalar.Logical is true ? 1 : 0)); }
                    }
                    else
                    {
                        if (!Number(scalar, out var number)) { return FormulaScalar.Failure("#VALUE!"); }
                        numbers.Add(number);
                    }
                }
            }
            return null;
        }

        (int Rows, int Columns, double First, double Step, FormulaScalar? Failure) ReadSequence(Call call)
        {
            if (call.Arguments.Length is not (1 or 4))
            { throw new FormatException("The native calculation oracle expects one or four sequence arguments."); }
            var arguments = call.Arguments.Select(argument => Evaluate(argument, 0, 0)).ToArray();
            foreach (var argument in arguments)
            {
                if (argument.Error is not null) { return (0, 0, 0, 0, argument); }
            }
            if (!Number(arguments[0], out var rows) || rows < 1 || rows > 1_048_576)
            { return (0, 0, 0, 0, FormulaScalar.Failure("#NUM!")); }
            if (arguments.Length == 1) { return ((int)rows, 1, 1, 1, null); }
            if (!Number(arguments[1], out var columns) || columns < 1 || columns > 16_384
                || !Number(arguments[2], out var first) || !Number(arguments[3], out var step))
            { throw new FormatException("The native sequence needs bounded dimensions, start and step."); }
            return ((int)rows, (int)columns, first, step, null);
        }

        FormulaScalar ApplyBinary(string operation, FormulaScalar left, FormulaScalar right)
        {
            if (left.Error is not null) { return left; }
            if (right.Error is not null) { return right; }
            if (operation == "&") { return FormulaScalar.String(Text(left) + Text(right)); }
            if (operation is "+" or "-" or "*" or "/" or "^")
            {
                if (!Number(left, out var a) || !Number(right, out var b)) { return FormulaScalar.Failure("#VALUE!"); }
                if (operation == "/" && b == 0) { return FormulaScalar.Failure("#DIV/0!"); }
                if (operation == "^") { return PowerValue(a, b); }
                var result = operation switch { "+" => a + b, "-" => a - b, "*" => a * b, _ => a / b };
                return double.IsFinite(result) ? FormulaScalar.Numeric(result) : FormulaScalar.Failure("#NUM!");
            }
            var comparison = Compare(left, right);
            return FormulaScalar.Boolean(operation switch
            { "=" => comparison == 0, "<>" => comparison != 0, ">" => comparison > 0, "<" => comparison < 0, ">=" => comparison >= 0, "<=" => comparison <= 0, _ => throw new FormatException() });
        }

        FormulaScalar Evaluate(Node value, int row, int column) => EvaluateCore(value, row, column, preserveComparisonBlank: false);

        FormulaScalar EvaluateCore(Node value, int row, int column, bool preserveComparisonBlank)
        {
            if (value is Constant constant) { return constant.Value; }
            if (value is Matrix matrix)
            {
                var y = matrix.Rows.Length == 1 ? 0 : row;
                var x = matrix.Rows[0].Length == 1 ? 0 : column;
                return y < matrix.Rows.Length && x < matrix.Rows[0].Length
                    ? Evaluate(matrix.Rows[y][x], 0, 0) : FormulaScalar.Failure("#N/A");
            }
            if (value is Variable variable)
            { return Resolve(variable.Name).Evaluate(row, column); }
            if (value is Reference reference) { return ReadReference(reference.Bounds, row, column); }
            if (value is ReferenceUnion) { throw new FormatException("A reference union requires a numeric sequence argument."); }
            if (value is Binary { Operator: "*", Left: Binary { Operator: "*" } })
            {
                // Iterate long products in their original left-associative order.
                Stack<Node> factors = new();
                while (value is Binary { Operator: "*" } product)
                { factors.Push(product.Right); value = product.Left; }
                var result = Evaluate(value, row, column);
                while (factors.TryPop(out var factor)) { result = ApplyBinary("*", result, Evaluate(factor, row, column)); }
                return result;
            }
            if (value is Binary binary)
            {
                var comparison = binary.Operator is "=" or "<>" or "<" or "<=" or ">" or ">=";
                return ApplyBinary(binary.Operator, EvaluateCore(binary.Left, row, column, comparison),
                    EvaluateCore(binary.Right, row, column, comparison));
            }
            var call = (Call)value;
            if (call.Name == "_XLFN.MAP" && call.Arguments is [var mapped, Call { Name: "_XLFN.LAMBDA", Arguments: [Variable parameter, var body] }])
            {
                var item = Evaluate(mapped, row, column);
                var previous = bindings;
                bindings = new Binding(parameter.Name, (_, _) => item, [], (1, 1), false, null, previous);
                try { return Evaluate(body, 0, 0); }
                finally { bindings = previous; }
            }
            if (call.Name == "_XLFN.SCAN" && call.Arguments is
                [var scanInitial, var scanInput, Call { Name: "_XLFN.LAMBDA", Arguments: [Variable scanAccumulator, Variable scanParameter, var scanBody] }])
            {
                var previous = bindings;
                // A lambda or LET invocation can evaluate the same call with different operands.
                // Keep prefixes with the current binding instance and discard them with this calculation.
                var scans = previous is null
                    ? rootScanPrefixes ??= new(ReferenceEqualityComparer.Instance)
                    : previous.ScanPrefixes ??= new(ReferenceEqualityComparer.Instance);
                if (!scans.TryGetValue(call, out var scan))
                {
                    if (Shape(scanInput) is not { Columns: 1 } shape || row >= shape.Rows || column != 0)
                    { throw new FormatException("The native SCAN fixture requires a column vector."); }
                    scan = new ScanPrefix(shape.Rows, [Evaluate(scanInitial, 0, 0)]);
                    scans.Add(call, scan);
                }
                else if (row >= scan.Rows || column != 0)
                { throw new FormatException("The native SCAN fixture requires a column vector."); }
                // Index zero holds the seed. Extend only as far as the requested output.
                while (scan.Values.Count <= row + 1)
                {
                    var item = Evaluate(scanInput, scan.Values.Count - 1, 0);
                    var accumulated = scan.Values[^1];
                    bindings = new Binding(scanAccumulator.Name, (_, _) => accumulated, [], (1, 1), false, null, previous);
                    bindings = new Binding(scanParameter.Name, (_, _) => item, [], (1, 1), false, null, bindings);
                    try { scan.Values.Add(Evaluate(scanBody, 0, 0)); }
                    finally { bindings = previous; }
                }
                return scan.Values[row + 1];
            }
            if (call.Name == "_XLFN.TEXTJOIN" && call.Arguments.Length is >= 3 and <= 254)
            { return TextJoin(call.Arguments); }
            if (call.Name == "_XLFN.CONCAT" && call.Arguments.Length is >= 1 and <= 253)
            { return JoinText(call.Arguments, [""], false); }
            if (call.Name == "CONCATENATE" && call.Arguments.Length is >= 1 and <= 255)
            {
                if (call.Arguments.Any(argument => Shape(argument) is not (1, 1)))
                { throw new FormatException("The CONCATENATE fixture requires scalar arguments."); }
                return JoinText(call.Arguments, [""], false);
            }
            if (call.Name is "NETWORKDAYS.INTL" or "WORKDAY.INTL")
            {
                if (call.Arguments.Length is < 3 or > 4) { throw new FormatException("Unexpected workday count arity."); }
                var start = Evaluate(call.Arguments[0], 0, 0);
                var second = Evaluate(call.Arguments[1], 0, 0);
                var weekend = Evaluate(call.Arguments[2], 0, 0);
                if (start.Error is not null) { return start; }
                if (second.Error is not null) { return second; }
                if (weekend.Error is not null) { return weekend; }
                if (!Number(start, out var startDay) || !Number(second, out var endOrOffset)) { return FormulaScalar.Failure("#VALUE!"); }
                List<double> holidays = [];
                if (call.Arguments.Length == 4)
                {
                    if (Shape(call.Arguments[3]) is not { } size) { return FormulaScalar.Failure("#VALUE!"); }
                    for (var y = 0; y < size.Rows; y++)
                    {
                        for (var x = 0; x < size.Columns; x++)
                        {
                            var holiday = Evaluate(call.Arguments[3], y, x);
                            if (holiday.Error is not null) { return holiday; }
                            if (holiday.Number is { } day) { holidays.Add(day); }
                        }
                    }
                }
                return call.Name == "WORKDAY.INTL"
                    ? NativeCalendarValues.MoveWorkdays(startDay, endOrOffset, weekend, holidays, date1904)
                    : NativeCalendarValues.CountWorkdays(startDay, endOrOffset, weekend, holidays, date1904);
            }
            if (IsPairedStatistic(call.Name))
            {
                var offset = call.Name == "FORECAST" ? 1 : 0;
                if (call.Arguments.Length != offset + 2) { throw new FormatException("Unexpected paired statistic arity."); }
                var left = call.Arguments[offset]; var right = call.Arguments[offset + 1];
                if (Shape(left) is not { } size || Shape(right) != size) { return FormulaScalar.Failure("#N/A"); }
                var point = 0.0;
                if (offset == 1)
                {
                    var forecastPoint = Evaluate(call.Arguments[0], row, column);
                    if (forecastPoint.Error is not null) { return forecastPoint; }
                    if (!Number(forecastPoint, out point)) { return FormulaScalar.Failure("#VALUE!"); }
                }
                List<double> y = [], x = [];
                for (var rowIndex = 0; rowIndex < size.Rows; rowIndex++)
                {
                    for (var columnIndex = 0; columnIndex < size.Columns; columnIndex++)
                    {
                        var first = Evaluate(left, rowIndex, columnIndex);
                        var second = Evaluate(right, rowIndex, columnIndex);
                        if (first.Error is not null) { return first; }
                        if (second.Error is not null) { return second; }
                        if (first.Number is { } a && second.Number is { } b) { y.Add(a); x.Add(b); }
                    }
                }
                return PairedStatistic(call.Name, y, x, point);
            }
            if (call.Name is "ROWS" or "COLUMNS" && call.Arguments.Length == 1)
            {
                if (Shape(call.Arguments[0]) is not { } extent) { return FormulaScalar.Failure("#VALUE!"); }
                return FormulaScalar.Numeric(call.Name == "ROWS" ? extent.Rows : extent.Columns);
            }
            if (call.Name is "ROW" or "COLUMN" && call.Arguments.Length <= 1)
            {
                if (call.Arguments is [var input])
                {
                    return ReferenceAddress(input) is { } address
                        ? FormulaScalar.Numeric(call.Name == "ROW" ? address.Top + row : address.Left + column)
                        : FormulaScalar.Failure("#VALUE!");
                }
                var origin = location?.Origin ?? throw new FormatException("The native calculation has no worksheet position.");
                return FormulaScalar.Numeric(call.Name == "ROW" ? origin.Row : origin.Column);
            }
            if (call.Name == "_XLFN.SHEET" && call.Arguments.Length <= 1)
            {
                var sheets = location?.SheetNumbers ?? throw new FormatException("The native calculation needs workbook sheet ordering.");
                var target = call.Arguments is [var input] ? ReferenceAddress(input)?.Sheet : sheet;
                return target is not null && sheets.TryGetValue(target, out var number)
                    ? FormulaScalar.Numeric(number) : FormulaScalar.Failure("#REF!");
            }
            if (call.Name == "ISREF" && call.Arguments.Length == 1)
            { return FormulaScalar.Boolean(IsReferenceValue(call.Arguments[0])); }
            if (call.Name == "TYPE" && call.Arguments is [var typed])
            {
                if (typed is Matrix || !IsReferenceValue(typed) && Shape(typed) is { } size && size != (1, 1))
                { return FormulaScalar.Numeric(64); }
                var typedValue = Evaluate(typed, row, column);
                return FormulaScalar.Numeric(typedValue.Error is not null ? 16 : typedValue.Logical is not null ? 4 : typedValue.Text is not null ? 2 : 1);
            }
            if (call.Name == "ERROR.TYPE" && call.Arguments.Length == 1)
            {
                return Evaluate(call.Arguments[0], row, column).Error switch
                {
                    "#NULL!" => FormulaScalar.Numeric(1),
                    "#DIV/0!" => FormulaScalar.Numeric(2),
                    "#VALUE!" => FormulaScalar.Numeric(3),
                    "#REF!" => FormulaScalar.Numeric(4),
                    "#NAME?" => FormulaScalar.Numeric(5),
                    "#NUM!" => FormulaScalar.Numeric(6),
                    "#N/A" => FormulaScalar.Numeric(7),
                    _ => FormulaScalar.Failure("#N/A")
                };
            }
            if (call.Name is "_XLFN.BITAND" or "_XLFN.BITOR" or "_XLFN.BITXOR" && call.Arguments.Length == 2)
            {
                var left = Evaluate(call.Arguments[0], row, column);
                var right = Evaluate(call.Arguments[1], row, column);
                if (left.Error is not null) { return left; }
                if (right.Error is not null) { return right; }
                if (left.Number is not { } a || right.Number is not { } b)
                { return FormulaScalar.Failure("#VALUE!"); }
                if (a < 0 || a >= (1L << 48) || b < 0 || b >= (1L << 48))
                { return FormulaScalar.Failure("#NUM!"); }
                var first = (ulong)a;
                var second = (ulong)b;
                return FormulaScalar.Numeric(call.Name switch
                {
                    "_XLFN.BITAND" => first & second,
                    "_XLFN.BITOR" => first | second,
                    _ => first ^ second
                });
            }
            if (call.Name == "_XLFN.ISFORMULA" && call.Arguments.Length == 1)
            {
                if (ReferenceAddress(call.Arguments[0]) is not { } area) { return FormulaScalar.Failure("#VALUE!"); }
                var y = area.Top == area.Bottom ? area.Top : area.Top + row;
                var x = area.Left == area.Right ? area.Left : area.Left + column;
                return y <= area.Bottom && x <= area.Right ? FormulaScalar.Boolean(containsFormula(new Area(area.Sheet, y, x, y, x)))
                    : FormulaScalar.Failure("#N/A");
            }
            if (call.Name == "_XLFN.TOCOL" && call.Arguments.Length == 1 && Shape(call.Arguments[0]) is { } matrixSize)
            { return Evaluate(call.Arguments[0], row / matrixSize.Columns, row % matrixSize.Columns); }
            if (call.Name is "_XLFN._XLWS.FILTER" or "_XLFN.SORTBY")
            {
                var (order, columnVector) = VectorOrder(call);
                if (order.Length == 0) { return Evaluate(call.Arguments[2], 0, 0); }
                var offset = columnVector ? row : column;
                if (offset >= order.Length) { return FormulaScalar.Failure("#N/A"); }
                var index = order[offset];
                return Evaluate(call.Arguments[0], columnVector ? index : 0, columnVector ? 0 : index);
            }
            if (call.Name is "_XLFN.TAKE" or "_XLFN.DROP")
            {
                if (ArraySlice(call) is not { } slice) { return FormulaScalar.Failure("#VALUE!"); }
                var y = slice.Rows == 1 ? 0 : row;
                var x = slice.Columns == 1 ? 0 : column;
                return y < slice.Rows && x < slice.Columns
                    ? Evaluate(call.Arguments[0], slice.Top + y, slice.Left + x) : FormulaScalar.Failure("#N/A");
            }
            if (call.Name == "TRANSPOSE" && call.Arguments is [var transposed])
            { return Evaluate(transposed, column, row); }
            if (call.Name == "MMULT")
            {
                if (MatrixProductShape(call) is not { } product) { return FormulaScalar.Failure("#VALUE!"); }
                var y = product.Rows == 1 ? 0 : row;
                var x = product.Columns == 1 ? 0 : column;
                if (y >= product.Rows || x >= product.Columns) { return FormulaScalar.Failure("#N/A"); }
                var sum = 0.0;
                for (var inner = 0; inner < product.Inner; inner++)
                {
                    var a = Evaluate(call.Arguments[0], y, inner);
                    var b = Evaluate(call.Arguments[1], inner, x);
                    if (a.Error is not null) { return a; }
                    if (b.Error is not null) { return b; }
                    if (a.Number is not { } factor || b.Number is not { } other) { return FormulaScalar.Failure("#VALUE!"); }
                    sum += factor * other;
                }
                return double.IsFinite(sum) ? FormulaScalar.Numeric(sum) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name == "_XLFN.WRAPROWS")
            {
                if (WrapRowsShape(call) is not { } wrapped) { return FormulaScalar.Failure("#VALUE!"); }
                var offset = checked((wrapped.Rows == 1 ? 0 : row) * wrapped.Columns + (wrapped.Columns == 1 ? 0 : column));
                return offset < wrapped.Count
                    ? Evaluate(call.Arguments[0], offset / wrapped.SourceColumns, offset % wrapped.SourceColumns)
                    : FormulaScalar.Failure("#N/A");
            }
            if (call.Name == "_XLFN.EXPAND")
            {
                if (ExpandShape(call) is not { } expanded) { return FormulaScalar.Failure("#VALUE!"); }
                var y = expanded.Rows == 1 ? 0 : row;
                var x = expanded.Columns == 1 ? 0 : column;
                if (y >= expanded.Rows || x >= expanded.Columns) { return FormulaScalar.Failure("#N/A"); }
                return y < expanded.SourceRows && x < expanded.SourceColumns
                    ? Evaluate(call.Arguments[0], y, x) : Evaluate(call.Arguments[3], 0, 0);
            }
            if (call.Name == "_XLFN.CHOOSECOLS" && call.Arguments.Length > 1 && Shape(call.Arguments[0]) is { } chosen)
            {
                var selectionIndex = call.Arguments.Length == 2 ? 1 : column + 1;
                if (selectionIndex >= call.Arguments.Length) { return FormulaScalar.Failure("#N/A"); }
                var selection = Evaluate(call.Arguments[selectionIndex], 0, 0);
                if (selection.Error is not null) { return selection; }
                if (!Number(selection, out var chosenColumn) || Math.Abs(chosenColumn) < 1 || Math.Abs(chosenColumn) > chosen.Columns)
                { return FormulaScalar.Failure("#VALUE!"); }
                var x = chosenColumn < 0 ? chosen.Columns + (int)chosenColumn : (int)chosenColumn - 1;
                return Evaluate(call.Arguments[0], row, x);
            }
            if (call.Name is "_XLFN.VSTACK" or "_XLFN.HSTACK")
            {
                var vertical = call.Name == "_XLFN.VSTACK";
                var position = vertical ? row : column;
                foreach (var item in call.Arguments)
                {
                    if (Shape(item) is not { } size) { return FormulaScalar.Failure("#VALUE!"); }
                    var length = vertical ? size.Rows : size.Columns;
                    if (position < length)
                    {
                        var y = vertical ? position : row;
                        var x = vertical ? column : position;
                        return y < size.Rows && x < size.Columns ? Evaluate(item, y, x) : FormulaScalar.Failure("#N/A");
                    }
                    position -= length;
                }
                return FormulaScalar.Failure("#REF!");
            }
            if (call.Name == "SUMPRODUCT" || call.Name == "AVERAGE" && call.Arguments.Length == 1)
            { return AggregateArray(call.Arguments, call.Name == "AVERAGE"); }
            if (call.Name == "_XLFN.SEQUENCE")
            {
                var sequence = ReadSequence(call);
                var index = (sequence.Rows == 1 ? 0L : row) * sequence.Columns + (sequence.Columns == 1 ? 0 : column);
                return sequence.Failure ?? FormulaScalar.Numeric(sequence.First + index * sequence.Step);
            }
            if (call.Name is "SUM" or "SUMSQ" or "PRODUCT")
            {
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments, row, column, numbers, includeTextAndLogicals: false) is { } error) { return error; }
                var total = call.Name switch
                {
                    "SUMSQ" => numbers.Sum(number => number * number),
                    "PRODUCT" => numbers.Count == 0 ? 0 : numbers.Aggregate(1.0, (product, factor) => product * factor),
                    _ => numbers.Sum()
                };
                return double.IsFinite(total) ? FormulaScalar.Numeric(total) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name is "TRUE" or "FALSE" && call.Arguments.Length == 0)
            { return FormulaScalar.Boolean(call.Name == "TRUE"); }
            if (call.Name == "_XLFN.LET")
            { return InBindings(call, result => EvaluateCore(result, row, column, preserveComparisonBlank)); }
            if (call.Name == "DATE" && call.Arguments.Length == 3)
            {
                var arguments = call.Arguments.Select(a => Evaluate(a, row, column)).ToArray();
                foreach (var parameterValue in arguments) { if (parameterValue.Error is not null) { return parameterValue; } }
                if (!Number(arguments[0], out var year) || !Number(arguments[1], out var month) || !Number(arguments[2], out var day)) { return FormulaScalar.Failure("#VALUE!"); }
                year = Math.Truncate(year); month = Math.Truncate(month); day = Math.Truncate(day);
                if (year < 0 || year > 9999 || month < int.MinValue || month > int.MaxValue || day < int.MinValue || day > int.MaxValue) { return FormulaScalar.Failure("#NUM!"); }
                if (year < 1900) { year += 1900; }
                try
                {
                    var first = new DateTime((int)year, 1, 1).AddMonths(checked((int)month - 1));
                    var serial = date1904 ? (first - new DateTime(1904, 1, 1)).TotalDays + day - 1
                        : (first - new DateTime(1899, 12, 31)).TotalDays + (first >= new DateTime(1900, 3, 1) ? 1 : 0) + day - 1;
                    return serial is >= 0 and <= 2958465 ? FormulaScalar.Numeric(serial) : FormulaScalar.Failure("#NUM!");
                }
                catch (Exception error) when (error is ArgumentOutOfRangeException or OverflowException) { return FormulaScalar.Failure("#NUM!"); }
            }
            if (call.Name == "DATEVALUE" && call.Arguments.Length == 1)
            {
                var operandValue = Evaluate(call.Arguments[0], row, column);
                if (operandValue.Error is not null) { return operandValue; }
                return NativeCalendarValues.Parse(Text(operandValue), date1904);
            }
            if (call.Name is "YEAR" or "MONTH" or "DAY" && call.Arguments.Length == 1)
            {
                var operandValue = Evaluate(call.Arguments[0], row, column);
                if (operandValue.Error is not null) { return operandValue; }
                return Number(operandValue, out var serial) ? NativeCalendarValues.Part(serial, call.Name, date1904) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name is "EDATE" or "EOMONTH" && call.Arguments.Length == 2)
            {
                var start = Evaluate(call.Arguments[0], row, column);
                if (start.Error is not null) { return start; }
                var offset = Evaluate(call.Arguments[1], row, column);
                if (offset.Error is not null) { return offset; }
                return Number(start, out var day) && Number(offset, out var months)
                    ? NativeCalendarValues.MonthOffset(day, months, call.Name == "EOMONTH", date1904) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name == "_XLFN.AGGREGATE")
            {
                if (call.Arguments is not [Constant { Value.Number: 14 or 15 } operation, Constant { Value.Number: 6 }, var data, Constant { Value.Number: 1 }]
                    || Shape(data) is not { } size)
                { throw new FormatException("The fixture supports the first LARGE or SMALL value with errors ignored."); }
                double? result = null;
                for (var y = 0; y < size.Rows; y++)
                {
                    for (var x = 0; x < size.Columns; x++)
                    {
                        if (Evaluate(data, y, x).Number is not { } candidate) { continue; }
                        result = result is { } prior
                            ? operation.Value.Number == 14 ? Math.Max(prior, candidate) : Math.Min(prior, candidate)
                            : candidate;
                    }
                }
                return result is { } extreme ? FormulaScalar.Numeric(extreme) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name is "SMALL" or "LARGE")
            {
                if (call.Arguments.Length != 2) { throw new FormatException("An order statistic requires data and one rank."); }
                var rank = Evaluate(call.Arguments[1], row, column);
                if (rank.Error is not null) { return rank; }
                if (!Number(rank, out var k)) { return FormulaScalar.Failure("#VALUE!"); }
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments.Take(1), row, column, numbers, includeTextAndLogicals: false) is { } error) { return error; }
                // Native bounds precede fractional rank rounding; the source compiler must
                // make the source rounding explicit before this call is reached.
                if (k < 1 || k > numbers.Count) { return FormulaScalar.Failure("#NUM!"); }
                numbers.Sort();
                var index = call.Name == "SMALL" ? (int)Math.Floor(k) - 1 : numbers.Count - (int)Math.Ceiling(k);
                return FormulaScalar.Numeric(numbers[index]);
            }
            if (IsRank(call.Name))
            {
                if (call.Arguments.Length is < 2 or > 3) { throw new FormatException("RANK requires a value, data and an optional sort order."); }
                var needle = Evaluate(call.Arguments[0], row, column);
                if (needle.Error is not null) { return needle; }
                var order = call.Arguments.Length == 3 ? Evaluate(call.Arguments[2], row, column) : default;
                if (order.Error is not null) { return order; }
                if (!Number(needle, out var sought) || !Number(order, out var direction)) { return FormulaScalar.Failure("#VALUE!"); }
                if (call.Arguments[1] is Constant { Value.Text: not null }) { return FormulaScalar.Failure("#VALUE!"); }
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments.Skip(1).Take(1), row, column, numbers, includeTextAndLogicals: false) is { } error) { return error; }
                return Rank(call.Name, numbers, sought, direction != 0);
            }
            if (call.Name == "TRIMMEAN")
            {
                if (call.Arguments.Length != 2) { throw new FormatException("TRIMMEAN requires a sample and a cutoff."); }
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments.Take(1), row, column, numbers, includeTextAndLogicals: false) is { } error) { return error; }
                var fraction = Evaluate(call.Arguments[1], row, column);
                if (fraction.Error is not null) { return fraction; }
                if (!Number(fraction, out var cutoff)) { return FormulaScalar.Failure("#VALUE!"); }
                if (numbers.Count == 0 || cutoff is < 0 or >= 1) { return FormulaScalar.Failure("#NUM!"); }
                numbers.Sort();
                var trim = (int)Math.Floor(numbers.Count * cutoff / 2);
                var length = numbers.Count - 2 * trim;
                var sum = numbers.Skip(trim).Take(length).Sum();
                return double.IsFinite(sum) ? FormulaScalar.Numeric(sum / length) : FormulaScalar.Failure("#NUM!");
            }
            if (IsQuantile(call.Name))
            {
                if (call.Arguments.Length != 2) { throw new FormatException("A quantile requires data and a selector."); }
                var selector = Evaluate(call.Arguments[1], row, column);
                if (selector.Error is not null) { return selector; }
                if (!Number(selector, out var fraction)) { return FormulaScalar.Failure("#VALUE!"); }
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments.Take(1), row, column, numbers, includeTextAndLogicals: false) is { } error) { return error; }
                return Quantile(call.Name, numbers, fraction);
            }
            if (IsSequenceStatistic(call.Name))
            {
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments, row, column, numbers, IsTypedStatistic(call.Name)) is { } error) { return error; }
                if (call.Name is "MINA" or "MAXA")
                { return FormulaScalar.Numeric(numbers.Count == 0 ? 0 : call.Name == "MINA" ? numbers.Min() : numbers.Max()); }
                if (call.Name == "AVERAGEA")
                { return numbers.Count == 0 ? FormulaScalar.Failure("#DIV/0!") : FormulaScalar.Numeric(numbers.Average()); }
                if (call.Name is "SKEW" or "_XLFN.SKEW.P" or "KURT") { return DistributionShape(call.Name, numbers); }
                if (call.Name != "MEDIAN")
                {
                    var divisor = numbers.Count - (call.Name is "STDEV" or "STDEVA" or "VAR" or "VARA" ? 1 : 0);
                    if (numbers.Count == 0 || divisor == 0) { return FormulaScalar.Failure("#DIV/0!"); }
                    // Center before scaling to retain close large values without overflowing
                    // the differences or squaring huge magnitudes. The runtime only translates.
                    var origin = numbers.Min() / 2 + numbers.Max() / 2;
                    var offsets = numbers.Select(number => number - origin).ToArray();
                    var scale = offsets.Max(Math.Abs);
                    if (scale == 0) { return FormulaScalar.Numeric(0); }
                    var mean = offsets.Sum(offset => offset / scale / offsets.Length);
                    double statistic;
                    if (call.Name == "AVEDEV")
                    {
                        statistic = scale * offsets.Average(offset => Math.Abs(offset / scale - mean));
                    }
                    else
                    {
                        var squares = offsets.Sum(offset => Math.Pow(offset / scale - mean, 2));
                        statistic = call.Name switch
                        {
                            "DEVSQ" => scale * (scale * squares),
                            "VAR" or "VARP" or "VARA" or "VARPA" => scale * (scale * (squares / divisor)),
                            _ => scale * Math.Sqrt(squares / divisor)
                        };
                    }
                    return double.IsFinite(statistic) ? FormulaScalar.Numeric(statistic) : FormulaScalar.Failure("#NUM!");
                }
                if (numbers.Count == 0) { return FormulaScalar.Failure("#NUM!"); }
                numbers.Sort(); var middle = numbers.Count / 2;
                if ((numbers.Count & 1) != 0) { return FormulaScalar.Numeric(numbers[middle]); }
                var lower = numbers[middle - 1]; var upper = numbers[middle];
                return FormulaScalar.Numeric(lower == upper ? lower : lower / 2 + upper / 2);
            }
            if (call.Name is "MIN" or "MAX")
            {
                List<double> numbers = [];
                if (CollectNumbers(call.Arguments, row, column, numbers, includeTextAndLogicals: false) is { } error) { return error; }
                return FormulaScalar.Numeric(numbers.Count == 0 ? 0 : call.Name == "MIN" ? numbers.Min() : numbers.Max());
            }
            if (call.Name is "AND" or "OR")
            {
                var result = call.Name == "AND";
                foreach (var item in call.Arguments)
                {
                    var operandValue = Evaluate(item, row, column); if (operandValue.Error is not null) { return operandValue; }
                    if (!Number(operandValue, out var flag)) { return FormulaScalar.Failure("#VALUE!"); }
                    result = call.Name == "AND" ? result && flag != 0 : result || flag != 0;
                }
                return FormulaScalar.Boolean(result);
            }
            if (call.Name is "ISEVEN" or "ISODD" or "EVEN" or "ODD" && call.Arguments.Length == 1)
            {
                var input = Evaluate(call.Arguments[0], row, column);
                if (input.Error is not null) { return input; }
                if (input.Number is not { } number) { return FormulaScalar.Failure("#VALUE!"); }
                if (call.Name == "EVEN") { return FormulaScalar.Numeric(Math.CopySign(2 * Math.Ceiling(Math.Abs(number) / 2), number)); }
                if (call.Name == "ODD")
                {
                    var rounded = Math.Ceiling(Math.Abs(number));
                    if (rounded % 2 == 0) { rounded++; }
                    return FormulaScalar.Numeric(number < 0 ? -rounded : rounded);
                }
                var even = Math.Truncate(number) % 2 == 0;
                return FormulaScalar.Boolean(even == (call.Name == "ISEVEN"));
            }
            if (call.Name is "MOD" or "QUOTIENT" && call.Arguments.Length == 2)
            {
                var a = Evaluate(call.Arguments[0], row, column); var b = Evaluate(call.Arguments[1], row, column);
                if (a.Error is not null) { return a; } if (b.Error is not null) { return b; }
                if (!Number(a, out var number) || !Number(b, out var divisor)) { return FormulaScalar.Failure("#VALUE!"); }
                if (divisor == 0) { return FormulaScalar.Failure("#DIV/0!"); }
                if (call.Name == "QUOTIENT")
                {
                    var quotient = number / divisor;
                    return double.IsFinite(quotient) ? FormulaScalar.Numeric(Math.Truncate(quotient)) : FormulaScalar.Failure("#NUM!");
                }
                var remainder = number - divisor * Math.Floor(number / divisor);
                return double.IsFinite(remainder) ? FormulaScalar.Numeric(remainder) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name == "STANDARDIZE" && call.Arguments.Length == 3)
            {
                var sample = Evaluate(call.Arguments[0], row, column);
                var mean = Evaluate(call.Arguments[1], row, column);
                var deviation = Evaluate(call.Arguments[2], row, column);
                if (sample.Error is not null) { return sample; }
                if (mean.Error is not null) { return mean; }
                if (deviation.Error is not null) { return deviation; }
                if (!Number(sample, out var number) || !Number(mean, out var center) || !Number(deviation, out var scale))
                { return FormulaScalar.Failure("#VALUE!"); }
                return scale > 0 ? FormulaScalar.Numeric((number - center) / scale) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name is "LOG" or "POWER" or "DELTA" or "GESTEP" && call.Arguments.Length == 2)
            {
                var a = Evaluate(call.Arguments[0], row, column); var b = Evaluate(call.Arguments[1], row, column);
                if (a.Error is not null) { return a; } if (b.Error is not null) { return b; }
                if (!Number(a, out var number) || !Number(b, out var second)) { return FormulaScalar.Failure("#VALUE!"); }
                if (call.Name == "POWER") { return PowerValue(number, second); }
                var result = call.Name switch
                {
                    "LOG" => Math.Log(number, second),
                    "DELTA" => number == second ? 1 : 0,
                    _ => number >= second ? 1 : 0
                };
                return double.IsFinite(result) ? FormulaScalar.Numeric(result) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name == "NA" && call.Arguments.Length == 0) { return FormulaScalar.Failure("#N/A"); }
            if (call.Name == "CHOOSE" && call.Arguments.Length >= 2)
            {
                var index = Evaluate(call.Arguments[0], row, column);
                if (index.Error is not null) { return index; }
                if (!Number(index, out var ordinal) || ordinal < 1 || Math.Truncate(ordinal) >= call.Arguments.Length)
                { return FormulaScalar.Failure("#VALUE!"); }
                return Evaluate(call.Arguments[(int)ordinal], row, column);
            }
            if (call.Name == "MATCH" && call.Arguments.Length == 3)
            {
                var key = Evaluate(call.Arguments[0], 0, 0);
                if (key.Error is not null) { return key; }
                var mode = Evaluate(call.Arguments[2], 0, 0);
                if (mode.Number == 1 && key.Number is { } lookupValue && call.Arguments[1] is Reference { Bounds: var vector }
                    && vector.Left == vector.Right)
                {
                    var low = 0;
                    var high = vector.Bottom - vector.Top + 1;
                    while (low < high)
                    {
                        var middle = low + (high - low) / 2;
                        var candidate = cell(vector, middle, 0);
                        if (candidate.Number is not { } cutoff) { throw new FormatException("A sorted numeric lookup has a nonnumeric entry."); }
                        if (cutoff > lookupValue) { high = middle; }
                        else { low = middle + 1; }
                    }
                    return low == 0 ? FormulaScalar.Failure("#N/A") : FormulaScalar.Numeric(low);
                }
                if (mode.Number != 0) { throw new FormatException("This native matching mode is outside the fixture grammar."); }
                var areas = Areas(call.Arguments[1]).ToArray();
                if (areas.Length == 0) { throw new FormatException("The lookup mask has no live operands."); }
                var first = areas[0];
                var rows = first.Bottom - first.Top + 1;
                var columns = first.Right - first.Left + 1;
                if (rows == 1 && columns == 1 && call.Arguments[1] is not Reference)
                { return FormulaScalar.Failure("#N/A"); }
                if (rows != 1 && columns != 1 || areas.Any(a => a.Bottom - a.Top + 1 != rows || a.Right - a.Left + 1 != columns))
                { return FormulaScalar.Failure("#N/A"); }
                for (var index = 0; index < Math.Max(rows, columns); index++)
                {
                    var candidate = Evaluate(call.Arguments[1], columns == 1 ? index : 0, rows == 1 ? index : 0);
                    if (candidate.Error is not null) { return candidate; }
                    if (candidate == key) { return FormulaScalar.Numeric(index + 1); }
                }
                return FormulaScalar.Failure("#N/A");
            }
            if (IsExtendedLookup(call.Name)) { return ExtendedLookup(call, row, column); }
            if (IndexInput(call) is { } array)
            {
                if (array is Reference table) { return EvaluateIndex(call, table, row, column, preserveComparisonBlank); }
                if (Shape(array) is not { } extent) { return FormulaScalar.Failure("#VALUE!"); }
                if (IndexSelection(call, extent, out var failure) is not { } selected) { return failure; }
                var y = selected.Rows == 1 ? 0 : row;
                var x = selected.Columns == 1 ? 0 : column;
                return y < selected.Rows && x < selected.Columns
                    ? Evaluate(array, selected.Row + y, selected.Column + x) : FormulaScalar.Failure("#N/A");
            }
            if (call.Name == "IF" && call.Arguments.Length == 3)
            {
                var condition = Evaluate(call.Arguments[0], row, column);
                if (condition.Error is not null) { return condition; }
                if (!Number(condition, out var flag)) { return FormulaScalar.Failure("#VALUE!"); }
                var selected = EvaluateCore(call.Arguments[flag == 0 ? 2 : 1], row, column, preserveComparisonBlank);
                // In a comparison the selected reference can still be blank.
                return selected.Blank && !preserveComparisonBlank ? FormulaScalar.Numeric(0) : selected;
            }
            if (call.Name == "_XLFN.IFS" && call.Arguments.Length is >= 2 and <= 254 && call.Arguments.Length % 2 == 0)
            {
                for (var index = 0; index < call.Arguments.Length; index += 2)
                {
                    var condition = Evaluate(call.Arguments[index], row, column);
                    if (condition.Error is not null) { return condition; }
                    if (!Number(condition, out var flag)) { return FormulaScalar.Failure("#VALUE!"); }
                    if (flag != 0) { return Evaluate(call.Arguments[index + 1], row, column); }
                }
                return FormulaScalar.Failure("#N/A");
            }
            if (call.Name == "_XLFN.SWITCH" && call.Arguments.Length is >= 3 and <= 254)
            {
                var key = Evaluate(call.Arguments[0], row, column);
                if (key.Error is not null) { return key; }
                for (var index = 1; index + 1 < call.Arguments.Length; index += 2)
                {
                    var candidate = Evaluate(call.Arguments[index], row, column);
                    if (candidate.Error is not null) { throw new FormatException("An error-valued SWITCH candidate is outside the fixture profile."); }
                    if (Compare(key, candidate) == 0) { return Evaluate(call.Arguments[index + 1], row, column); }
                }
                return call.Arguments.Length % 2 == 0 ? Evaluate(call.Arguments[^1], row, column) : FormulaScalar.Failure("#N/A");
            }
            if (call.Name is "IFERROR" or "_XLFN.IFNA" && call.Arguments.Length == 2)
            {
                var result = Evaluate(call.Arguments[0], row, column);
                return result.Error is not null && (call.Name == "IFERROR" || result.Error == "#N/A")
                    ? Evaluate(call.Arguments[1], row, column) : result;
            }
            if (call.Name is "LOWER" or "UPPER" && call.Arguments is [var casedText])
            {
                var operandValue = Evaluate(casedText, row, column);
                if (operandValue.Error is not null) { return operandValue; }
                var text = Text(operandValue);
                return FormulaScalar.String(call.Name == "LOWER" ? text.ToLowerInvariant() : text.ToUpperInvariant());
            }
            if (call.Name == "EXACT" && call.Arguments is [var leftText, var rightText])
            {
                var left = Evaluate(leftText, row, column);
                if (left.Error is not null) { return left; }
                var right = Evaluate(rightText, row, column);
                if (right.Error is not null) { return right; }
                return FormulaScalar.Boolean(string.Equals(Text(left), Text(right), StringComparison.Ordinal));
            }
            if (call.Name == "_XLFN.REGEXTEST" && call.Arguments.Length == 3)
            {
                var text = Evaluate(call.Arguments[0], row, column); var pattern = Evaluate(call.Arguments[1], row, column); var mode = Evaluate(call.Arguments[2], row, column);
                if (text.Error is not null) { return text; } if (pattern.Error is not null) { return pattern; } if (mode.Error is not null) { return mode; }
                if (pattern.Text is null || mode.Number is not (0 or 1)) { return FormulaScalar.Failure("#VALUE!"); }
                var expression = NativeRegex(pattern.Text);
                var options = RegexOptions.CultureInvariant | (mode.Number == 1 ? RegexOptions.IgnoreCase : RegexOptions.None);
                return FormulaScalar.Boolean(Regex.IsMatch(Text(text), expression, options, TimeSpan.FromSeconds(1)));
            }
            if (call.Name == "_XLFN.REGEXEXTRACT" && call.Arguments is [var regexInput, var patternNode, var modeNode, var caseNode])
            {
                var text = Evaluate(regexInput, row, column);
                var pattern = Evaluate(patternNode, row, column);
                var mode = Evaluate(modeNode, row, column);
                var casing = Evaluate(caseNode, row, column);
                if (text.Error is not null) { return text; }
                if (pattern.Text is not { } regex || mode.Number is not (0 or 2) || casing.Number is not (0 or 1))
                { throw new FormatException("Unsupported regex extraction in the fixture reader."); }
                var options = RegexOptions.CultureInvariant | (casing.Number == 1 ? RegexOptions.IgnoreCase : RegexOptions.None);
                var match = Regex.Match(Text(text), NativeRegex(regex), options, TimeSpan.FromSeconds(1));
                if (!match.Success) { return FormulaScalar.Failure("#N/A"); }
                return FormulaScalar.String(mode.Number == 0 ? match.Value : match.Groups[column + 1].Value);
            }
            if (call.Name is "_XLFN.REGEXREPLACE" or "_XLFN.ORG.LIBREOFFICE.REGEX")
            {
                var args = call.Arguments.Select(argument => Evaluate(argument, row, column)).ToArray();
                foreach (var item in args) { if (item.Error is not null) { return item; } }
                if (call.Name == "_XLFN.ORG.LIBREOFFICE.REGEX" && args is [{ Text: "0" }, { Text: "0" }, { Text: "x" }])
                { return FormulaScalar.Failure("#NAME?"); }
                if (call.Name == "_XLFN.REGEXREPLACE" && args.Length == 3 && args[0].Text == "x" && args[1].Text == "x"
                    && args[2].Text is { } replacement && replacement.StartsWith(@"\x{", StringComparison.Ordinal) && replacement.EndsWith('}')
                    && int.TryParse(replacement.AsSpan(3, replacement.Length - 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var scalar))
                { return Rune.IsValid(scalar) ? FormulaScalar.String(char.ConvertFromUtf32(scalar)) : FormulaScalar.Failure("#VALUE!"); }
                if (call.Name == "_XLFN.REGEXREPLACE" && args.Length is 3 or 5 && args[1].Text is { } pattern && args[2].Text is { } replace
                    && pattern != @"[\p{Cc}\p{Cn}]" && (args.Length == 3 || args[3].Number == 0 && args[4].Number is 0 or 1))
                {
                    var options = RegexOptions.CultureInvariant | (args.Length == 5 && args[4].Number == 1 ? RegexOptions.IgnoreCase : RegexOptions.None);
                    return FormulaScalar.String(Regex.Replace(Text(args[0]), pattern, replace.Replace(@"\x{5C}", "\\", StringComparison.Ordinal),
                        options, TimeSpan.FromSeconds(1)));
                }
                if (args.Length != (call.Name == "_XLFN.REGEXREPLACE" ? 3 : 4)
                    || args[1].Text != @"[\p{Cc}\p{Cn}]" || args[2].Text != "" || args.Length == 4 && args[3].Text != "g")
                { throw new FormatException("Unsupported regex replacement in the fixture reader."); }
                var output = new StringBuilder();
                foreach (var rune in Text(args[0]).EnumerateRunes())
                {
                    if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.OtherNotAssigned))
                    { output.Append(rune.ToString()); }
                }
                return FormulaScalar.String(output.ToString());
            }
            if (call.Name is "_XLFN.TEXTBEFORE" or "_XLFN.TEXTAFTER" && call.Arguments is [var splitText, var delimiter])
            {
                var text = Evaluate(splitText, row, column);
                var separator = Evaluate(delimiter, row, column);
                if (text.Error is not null) { return text; }
                if (separator.Error is not null) { return separator; }
                var content = Text(text);
                var marker = Text(separator);
                var index = content.IndexOf(marker, StringComparison.Ordinal);
                if (index < 0) { return FormulaScalar.Failure("#N/A"); }
                return FormulaScalar.String(call.Name == "_XLFN.TEXTBEFORE" ? content[..index] : content[(index + marker.Length)..]);
            }
            if (call.Name == "VALUE" && call.Arguments is [var valueInput])
            {
                var item = Evaluate(valueInput, row, column);
                if (item.Error is not null) { return item; }
                var text = Text(item).Trim();
                var percentage = text.EndsWith('%');
                if (percentage) { text = text[..^1]; }
                if (text.StartsWith('(') && text.EndsWith(')')) { text = "-" + text[1..^1].Trim(); }
                return double.TryParse(text, NumberStyles.Currency | NumberStyles.AllowExponent, CultureInfo.GetCultureInfo("en-US"), out var number)
                    && double.IsFinite(number) ? FormulaScalar.Numeric(percentage ? number / 100 : number) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name == "_XLFN.NUMBERVALUE" && call.Arguments is [var formatted, var decimalMark, var groupMark])
            {
                var input = Evaluate(formatted, row, column);
                if (input.Error is not null) { return input; }
                if (Evaluate(decimalMark, row, column).Text != "." || Evaluate(groupMark, row, column).Text != ",")
                { throw new FormatException("Unexpected separators in the fixture number parser."); }
                var text = Text(input);
                var percentage = text.EndsWith('%');
                if (percentage) { text = text[..^1]; }
                return double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var number)
                    && double.IsFinite(number)
                    ? FormulaScalar.Numeric(percentage ? number / 100 : number) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name == "TEXT" && call.Arguments.Length == 2)
            {
                var operand = Evaluate(call.Arguments[0], row, column); var format = Evaluate(call.Arguments[1], row, column);
                if (operand.Error is not null) { return operand; } if (format.Error is not null) { return format; }
                if (!Number(operand, out var number)) { return FormulaScalar.Failure("#VALUE!"); }
                if (format.Text is not ("0" or "0.0" or "00000000" or "0.##############E+000"))
                { throw new FormatException("Unsupported numeric text format in the fixture reader."); }
                return FormulaScalar.String(number.ToString(format.Text, CultureInfo.InvariantCulture));
            }
            if (call.Name == "CHAR" && call.Arguments is [var characterCode])
            {
                var operand = Evaluate(characterCode, row, column);
                if (operand.Error is not null) { return operand; }
                return Number(operand, out var character) && character is >= 1 and < 128
                    ? FormulaScalar.String(((char)character).ToString()) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name == "_XLFN.BASE" && call.Arguments.Length is 2 or 3)
            {
                var args = call.Arguments.Select(argument => Evaluate(argument, row, column)).ToArray();
                foreach (var item in args) { if (item.Error is not null) { return item; } }
                var minimum = 0.0;
                if (!Number(args[0], out var amount) || !Number(args[1], out var suppliedRadix)
                    || args.Length == 3 && !Number(args[2], out minimum))
                { return FormulaScalar.Failure("#VALUE!"); }
                if (amount is < 0 or >= 9_007_199_254_740_992 || suppliedRadix is < 2 or >= 37 || minimum is < 0 or >= 256)
                { return FormulaScalar.Failure("#NUM!"); }
                var integer = (ulong)amount;
                var integerRadix = (uint)suppliedRadix;
                Span<char> buffer = stackalloc char[53];
                var end = buffer.Length;
                do
                {
                    buffer[--end] = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"[(int)(integer % integerRadix)];
                    integer /= integerRadix;
                } while (integer > 0);
                return FormulaScalar.String(new string(buffer[end..]).PadLeft((int)minimum, '0'));
            }
            if (call.Name == "REPT" && call.Arguments is [var repeated, var repetitions])
            {
                var pattern = Evaluate(repeated, row, column);
                if (pattern.Error is not null) { return pattern; }
                var howMany = Evaluate(repetitions, row, column);
                if (howMany.Error is not null) { return howMany; }
                var characters = Text(pattern);
                if (!Number(howMany, out var times) || times is < 0 or > 32_767 || (int)times * characters.Length > 32_767)
                { return FormulaScalar.Failure("#VALUE!"); }
                return FormulaScalar.String(string.Concat(Enumerable.Repeat(characters, (int)times)));
            }
            if (call.Name == "_XLFN.DECIMAL" && call.Arguments is [var numeral, var radix])
            {
                var operand = Evaluate(numeral, row, column);
                if (operand.Error is not null) { return operand; }
                var basis = Evaluate(radix, row, column);
                if (basis.Error is not null) { return basis; }
                if (!Number(basis, out var size) || size is < 2 or > 36 || Text(operand) is not { Length: >= 1 and <= 255 } digits)
                { return FormulaScalar.Failure("#VALUE!"); }
                var converted = 0.0;
                foreach (var symbol in digits)
                {
                    var digit = symbol switch
                    {
                        >= '0' and <= '9' => symbol - '0',
                        >= 'A' and <= 'Z' => symbol - 'A' + 10,
                        >= 'a' and <= 'z' => symbol - 'a' + 10,
                        _ => int.MaxValue,
                    };
                    if (digit >= (int)size) { return FormulaScalar.Failure("#NUM!"); }
                    converted = converted * (int)size + digit;
                }
                return double.IsFinite(converted) ? FormulaScalar.Numeric(converted) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name is "LEN" or "TRIM" or "LEFT" or "RIGHT" or "MID" or "MIDB" or "FIND" or "SEARCH" or "SUBSTITUTE")
            {
                var arguments = call.Arguments.Select(a => Evaluate(a, row, column)).ToArray();
                foreach (var item in arguments) { if (item.Error is not null) { return item; } }
                var text = Text(arguments[0]);
                if (call.Name == "LEN" && arguments.Length == 1)
                { return FormulaScalar.Numeric(unicodePositions ? ScalarLength(text) : text.Length); }
                if (call.Name == "TRIM" && arguments.Length == 1) { return FormulaScalar.String(string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries))); }
                if (call.Name is "LEFT" or "RIGHT" && arguments.Length == 2 && Number(arguments[1], out var take) && take >= 0)
                {
                    var length = (int)Math.Min(Math.Truncate(take), text.Length);
                    return FormulaScalar.String(call.Name == "LEFT" ? text[..length] : text[^length..]);
                }
                if (call.Name is "MID" or "MIDB" && arguments.Length == 3 && Number(arguments[1], out var first) && first >= 1 && Number(arguments[2], out var count) && count >= 0)
                {
                    var start = (int)Math.Min(Math.Truncate(first) - 1, text.Length);
                    var length = (int)Math.Min(Math.Truncate(count), text.Length);
                    if (unicodePositions && call.Name == "MID")
                    {
                        var begin = ScalarBoundary(text, start);
                        var end = ScalarBoundary(text, start + length);
                        return FormulaScalar.String(text[begin..end]);
                    }
                    return FormulaScalar.String(text.Substring(start, Math.Min(length, text.Length - start)));
                }
                if (call.Name == "SUBSTITUTE" && arguments.Length == 3)
                {
                    var old = Text(arguments[1]);
                    return FormulaScalar.String(old.Length == 0 ? text : text.Replace(old, Text(arguments[2]), StringComparison.Ordinal));
                }
                if (call.Name == "SEARCH" && arguments.Length is 2 or 3)
                {
                    var from = 1.0;
                    if (arguments.Length == 3 && !Number(arguments[2], out from)) { return FormulaScalar.Failure("#VALUE!"); }
                    return SearchText(text, Text(arguments[1]), Math.Truncate(from));
                }
                if (call.Name == "FIND" && arguments.Length is 2 or 3)
                {
                    var target = Text(arguments[1]); var from = 1.0;
                    if (arguments.Length == 3 && !Number(arguments[2], out from) || from < 1 || from > target.Length + 1) { return FormulaScalar.Failure("#VALUE!"); }
                    var found = target.IndexOf(text, (int)Math.Truncate(from) - 1, StringComparison.Ordinal);
                    return found < 0 ? FormulaScalar.Failure("#VALUE!") : FormulaScalar.Numeric(found + 1);
                }
                return FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name is "ROUND" or "ROUNDDOWN" or "ROUNDUP")
            {
                if (call.Arguments.Length != 2) { throw new FormatException("A rounding call requires two arguments."); }
                var operand = Evaluate(call.Arguments[0], row, column); var digits = Evaluate(call.Arguments[1], row, column);
                if (operand.Error is not null) { return operand; } if (digits.Error is not null) { return digits; }
                if (!Number(operand, out var number) || !Number(digits, out var places)) { return FormulaScalar.Failure("#VALUE!"); }
                if (call.Name == "ROUNDUP")
                {
                    if (places != 0) { throw new FormatException("The fixture reader qualifies ROUNDUP only to an integer."); }
                    return FormulaScalar.Numeric(number < 0 ? Math.Floor(number) : Math.Ceiling(number));
                }
                var scale = Math.Pow(10, Math.Truncate(places));
                var scaled = number * scale;
                var result = (call.Name == "ROUNDDOWN" ? Math.Truncate(scaled) : Math.Round(scaled, MidpointRounding.AwayFromZero)) / scale;
                return double.IsFinite(result) ? FormulaScalar.Numeric(result) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name == "ROMAN" && call.Arguments is [var romanNumber, var romanMode])
            {
                var number = Evaluate(romanNumber, row, column);
                var mode = Evaluate(romanMode, row, column);
                if (number.Error is not null) { return number; }
                if (mode.Error is not null) { return mode; }
                if (!Number(number, out var magnitude) || !Number(mode, out var form)) { return FormulaScalar.Failure("#VALUE!"); }
                var integer = Math.Truncate(magnitude);
                var style = mode.Logical is { } flag ? (flag ? 0 : 4) : Math.Truncate(form);
                return integer is >= 0 and < 4000 && style is >= 0 and <= 4
                    ? FormulaScalar.String(RomanNumeral((int)integer, (int)style)) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name == "PI" && call.Arguments.Length == 0) { return FormulaScalar.Numeric(Math.PI); }
            if (call.Arguments.Length != 1) { throw new FormatException("Unexpected native function arity."); }
            if (call.Name is "N" or "T")
            {
                // Excel reads the first cell of a reference in N, but maps N over array values.
                var input = call.Arguments[0];
                var pointwise = call.Name == "N" && !IsReferenceValue(input);
                var operand = pointwise ? Evaluate(input, row, column) : Evaluate(input, 0, 0);
                if (operand.Error is not null) { return operand; }
                return call.Name == "N" ? FormulaScalar.Numeric(operand.Number ?? (operand.Logical == true ? 1 : 0))
                    : FormulaScalar.String(operand.Text ?? "");
            }
            var argument = EvaluateCore(call.Arguments[0], row, column, preserveComparisonBlank: call.Name == "ISBLANK");
            if (call.Name == "DEC2HEX")
            {
                if (argument.Error is not null) { return argument; }
                if (!Number(argument, out var number)) { return FormulaScalar.Failure("#VALUE!"); }
                var integer = Math.Truncate(number);
                if (integer < -549755813888 || integer > 549755813887) { return FormulaScalar.Failure("#NUM!"); }
                return FormulaScalar.String(((long)integer & 0xffffffffffL).ToString("X", CultureInfo.InvariantCulture));
            }
            if (call.Name == "_XLFN.UNICHAR")
            {
                if (argument.Error is not null) { return argument; }
                if (!Number(argument, out var number) || number < 1 || number >= 0x110000) { return FormulaScalar.Failure("#VALUE!"); }
                var code = (int)number;
                // Exercise the emitted Excel fallback as well as the ordinary native path.
                if (!Rune.IsValid(code) || code is >= 0xfdd0 and <= 0xfdef || (code & 0xffff) >= 0xfffe)
                { return FormulaScalar.Failure("#N/A"); }
                return FormulaScalar.String(char.ConvertFromUtf32(code));
            }
            if (call.Name is "FACT" or "FACTDOUBLE")
            {
                if (argument.Error is not null) { return argument; }
                if (!Number(argument, out var number)) { return FormulaScalar.Failure("#VALUE!"); }
                var integer = Math.Truncate(number);
                var doubleFactorial = call.Name == "FACTDOUBLE";
                if (integer < 0 || integer > (doubleFactorial ? 300 : 170)) { return FormulaScalar.Failure("#NUM!"); }
                var product = 1.0;
                var step = doubleFactorial ? 2 : 1;
                for (var factor = (int)integer; factor > 1; factor -= step) { product *= factor; }
                return FormulaScalar.Numeric(product);
            }
            if (call.Name == "_XLFN.UNICODE")
            {
                if (argument.Error is not null) { return argument; }
                var text = Text(argument);
                if (text.Length > 0 && char.IsLowSurrogate(text[0])) { return FormulaScalar.Numeric(text[0]); }
                return text.Length > 0 && Rune.TryGetRuneAt(text, 0, out var first)
                    ? FormulaScalar.Numeric(first.Value) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name is "SQRT" or "LOG10" or "LN" or "EXP" or "SIN" or "COS" or "TAN" or "ASIN" or "ACOS"
                or "SINH" or "COSH" or "TANH" or "ASINH" or "ACOSH" or "ATANH"
                or "_XLFN.ACOT" or "_XLFN.ACOTH" or "DEGREES" or "RADIANS")
            {
                if (argument.Error is not null) { return argument; }
                if (!Number(argument, out var number)) { return FormulaScalar.Failure("#VALUE!"); }
                var result = call.Name switch
                {
                    "SQRT" => Math.Sqrt(number),
                    "LOG10" => Math.Log10(number),
                    "LN" => Math.Log(number),
                    "SIN" => Math.Sin(number),
                    "COS" => Math.Cos(number),
                    "TAN" => Math.Tan(number),
                    "ASIN" => Math.Asin(number),
                    "ACOS" => Math.Acos(number),
                    "SINH" => Math.Sinh(number),
                    "COSH" => Math.Cosh(number),
                    "TANH" => Math.Tanh(number),
                    "ASINH" => Math.Asinh(number),
                    "ACOSH" => Math.Acosh(number),
                    "ATANH" => Math.Atanh(number),
                    "_XLFN.ACOT" => Math.PI / 2 - Math.Atan(number),
                    "_XLFN.ACOTH" => Math.Abs(number) > 1 ? 0.5 * Math.Log((number + 1) / (number - 1)) : double.NaN,
                    "DEGREES" => number * (180 / Math.PI),
                    "RADIANS" => number * (Math.PI / 180),
                    _ => Math.Exp(number)
                };
                return double.IsFinite(result) ? FormulaScalar.Numeric(result) : FormulaScalar.Failure("#NUM!");
            }
            if (call.Name is "SIGN" or "ABS")
            {
                if (argument.Error is not null) { return argument; }
                return Number(argument, out var number) ? FormulaScalar.Numeric(call.Name == "SIGN" ? Math.Sign(number) : Math.Abs(number)) : FormulaScalar.Failure("#VALUE!");
            }
            if (call.Name is "TRUNC" or "INT")
            {
                if (argument.Error is not null) { return argument; }
                if (!Number(argument, out var number)) { return FormulaScalar.Failure("#VALUE!"); }
                return FormulaScalar.Numeric(call.Name == "TRUNC" ? Math.Truncate(number) : Math.Floor(number));
            }
            if (call.Name == "NOT")
            {
                if (argument.Error is not null) { return argument; }
                return Number(argument, out var flag) ? FormulaScalar.Boolean(flag == 0) : FormulaScalar.Failure("#VALUE!");
            }
            // A pointwise predicate yields a result only within its operand's rectangle.
            if (Shape(call.Arguments[0]) is { } predicateBounds
                && (predicateBounds.Rows != 1 && row >= predicateBounds.Rows
                    || predicateBounds.Columns != 1 && column >= predicateBounds.Columns))
            { return FormulaScalar.Failure("#N/A"); }
            return FormulaScalar.Boolean(call.Name switch
            {
                "ISNUMBER" => argument.Number is not null,
                "ISLOGICAL" => argument.Logical is not null,
                "ISTEXT" => argument.Text is not null,
                "ISERROR" => argument.Error is not null,
                "ISERR" => argument.Error is not null and not "#N/A",
                "ISNA" => argument.Error == "#N/A",
                "ISBLANK" => argument.Blank,
                _ => throw new FormatException("Unexpected native calculation function.")
            });
        }
        static string Text(FormulaScalar value) => value.Text ?? (value.Logical is { } logical ? logical ? "TRUE" : "FALSE"
            : value.Number is { } number ? NumberText(number) : "");

        static string NumberText(double number)
        {
            var text = number.ToString("G15", CultureInfo.InvariantCulture);
            // Native concatenation can keep small ordinary decimals in fixed notation.
            return Math.Abs(number) is >= 1E-14 and < 1 && text.Contains('E')
                ? decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
                : text;
        }
    }

    private static string NativeRegex(string pattern)
    {
        // Excel regex dots consume scalars. Adapt the wildcard dot-all forms
        // for the UTF-16 fixture reader.
        var expression = pattern.Replace("(?s:.)", UnicodeScalar, StringComparison.Ordinal)
            .Replace("(?s:.*)", UnicodeScalar + "*", StringComparison.Ordinal);
        return Regex.Replace(expression, @"(?<!\\)\\x\{([0-9a-fA-F]{1,4})\}",
            static match => @"\u" + match.Groups[1].Value.PadLeft(4, '0'), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    private static int ScalarLength(string text)
    {
        var length = 0;
        foreach (var rune in text.EnumerateRunes()) { length++; }
        return length;
    }

    private static int ScalarBoundary(string text, int index)
    {
        var offset = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (index-- == 0) { break; }
            offset += rune.Utf16SequenceLength;
        }
        return offset;
    }

    private FormulaScalar SearchText(string pattern, string text, double start)
    {
        if (start < 1 || start > text.Length) { return FormulaScalar.Failure("#VALUE!"); }
        var offset = unicodePositions ? ScalarBoundary(text, (int)start - 1) : (int)start - 1;
        if (offset >= text.Length) { return FormulaScalar.Failure("#VALUE!"); }
        var regex = new StringBuilder();
        var atom = unicodePositions ? UnicodeScalar : ".";
        for (var index = 0; index < pattern.Length; index++)
        {
            var c = pattern[index];
            if (c == '~' && index + 1 < pattern.Length && pattern[index + 1] is '~' or '*' or '?')
            { regex.Append(Regex.Escape(pattern[++index].ToString())); }
            else if (c == '?' || c == '*') { regex.Append(atom); if (c == '*') { regex.Append('*'); } }
            else { regex.Append(Regex.Escape(c.ToString())); }
        }
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking;
        var match = new Regex(regex.ToString(), options, TimeSpan.FromSeconds(1)).Match(text, offset);
        if (!match.Success) { return FormulaScalar.Failure("#VALUE!"); }
        if (!unicodePositions) { return FormulaScalar.Numeric(match.Index + 1); }
        var position = 1;
        foreach (var rune in text.AsSpan(0, match.Index).EnumerateRunes()) { position++; }
        return FormulaScalar.Numeric(position);
    }

    private static FormulaScalar Rank(string function, List<double> numbers, double sought, bool ascending)
    {
        var ahead = 0;
        var ties = 0;
        foreach (var sample in numbers)
        {
            if (sample == sought) { ties++; }
            else if (ascending ? sample < sought : sample > sought) { ahead++; }
        }
        if (ties == 0) { return FormulaScalar.Failure("#N/A"); }
        return FormulaScalar.Numeric(ahead + 1 + (function == "_XLFN.RANK.AVG" ? (ties - 1) / 2d : 0));
    }

    private static FormulaScalar Quantile(string function, List<double> numbers, double fraction)
    {
        if (function.Contains("QUARTILE", StringComparison.Ordinal)) { fraction = Math.Truncate(fraction) / 4; }
        if (numbers.Count == 0 || fraction < 0 || fraction > 1) { return FormulaScalar.Failure("#NUM!"); }
        var rank = function.EndsWith(".EXC", StringComparison.Ordinal)
            ? (numbers.Count + 1d) * fraction - 1
            : (numbers.Count - 1d) * fraction;
        if (rank < 0 || rank > numbers.Count - 1) { return FormulaScalar.Failure("#NUM!"); }
        numbers.Sort();
        var low = (int)rank;
        var weight = rank - low;
        return FormulaScalar.Numeric(weight == 0 ? numbers[low] : (1 - weight) * numbers[low] + weight * numbers[low + 1]);
    }

    private static FormulaScalar DistributionShape(string function, IReadOnlyList<double> numbers)
    {
        var kurtosis = function == "KURT";
        if (numbers.Count < (kurtosis ? 4 : 3)) { return FormulaScalar.Failure("#DIV/0!"); }
        if (numbers.Any(value => !double.IsFinite(value))) { return FormulaScalar.Failure("#NUM!"); }

        // Use one binary scale and integer-centered moments. Kurtosis subtracts nearly
        // equal quantities, so doing the subtraction after rounding can erase the result.
        var values = IntegerCenters(numbers, out _, out _);
        BigInteger count = values.Length;
        BigInteger squares = 0, higher = 0;
        foreach (var centered in values)
        {
            var square = centered * centered;
            squares += square;
            higher += kurtosis ? square * square : square * centered;
        }
        if (squares.IsZero) { return FormulaScalar.Failure("#DIV/0!"); }

        var squaresSquared = squares * squares;
        if (kurtosis)
        {
            var numerator = (count - 1) * ((count + 1) * count * higher - 3 * (count - 1) * squaresSquared);
            var denominator = (count - 2) * (count - 3) * squaresSquared;
            return FormulaScalar.Numeric(ScaledRatio(numerator, denominator, false, 0));
        }

        var top = count * higher * higher;
        var bottom = squaresSquared * squares;
        if (function == "SKEW")
        {
            top *= count * (count - 1);
            bottom *= (count - 2) * (count - 2);
        }
        return FormulaScalar.Numeric(higher.Sign * ScaledRatio(top, bottom, true, 0));
    }

    private static FormulaScalar PairedStatistic(string function, IReadOnlyList<double> y, IReadOnlyList<double> x, double point)
    {
        if (x.Count == 0) { return FormulaScalar.Failure(function is "CORREL" or "COVAR" or "STEYX" ? "#DIV/0!" : "#N/A"); }
        if (!double.IsFinite(point) || x.Any(value => !double.IsFinite(value)) || y.Any(value => !double.IsFinite(value)))
        { return FormulaScalar.Failure("#NUM!"); }
        var left = IntegerCenters(y, out var leftExponent, out var yTotal);
        var right = IntegerCenters(x, out var rightExponent, out var xTotal);
        BigInteger count = left.Length;
        BigInteger cross = 0, leftSquares = 0, rightSquares = 0;
        for (var index = 0; index < left.Length; index++)
        {
            var a = left[index]; var b = right[index];
            cross += a * b;
            leftSquares += a * a;
            rightSquares += b * b;
        }
        if (function == "COVAR")
        {
            return Finite(ScaledRatio(cross, BigInteger.Pow(count, 3), false, leftExponent + rightExponent));
        }
        if (rightSquares.IsZero || (function is "CORREL" or "PEARSON" or "RSQ") && leftSquares.IsZero
            || function == "STEYX" && count < 3) { return FormulaScalar.Failure("#DIV/0!"); }
        var squaredCross = cross * cross;
        var productOfSquares = leftSquares * rightSquares;
        return function switch
        {
            "SLOPE" => Finite(ScaledRatio(cross, rightSquares, false, leftExponent - rightExponent)),
            "INTERCEPT" or "FORECAST" => Fit(),
            "STEYX" => Finite(ScaledRatio(productOfSquares - squaredCross, rightSquares * count * count * (count - 2), true, leftExponent)),
            "RSQ" => FormulaScalar.Numeric(ScaledRatio(squaredCross, productOfSquares, false, 0)),
            _ => FormulaScalar.Numeric(cross.Sign * ScaledRatio(squaredCross, productOfSquares, true, 0))
        };

        FormulaScalar Fit()
        {
            var intercept = yTotal * rightSquares - cross * xTotal;
            var denominator = count * rightSquares;
            if (point == 0) { return Finite(ScaledRatio(intercept, denominator, false, leftExponent)); }
            // Keep the intercept and the predicted offset on one binary scale until division.
            var (coefficient, power) = BinaryParts(point);
            var relativeExponent = power - 1075 - rightExponent;
            var scale = Math.Min(relativeExponent, 0);
            var offset = cross * count * coefficient;
            var numerator = (intercept << -scale) + (offset << (relativeExponent - scale));
            return Finite(ScaledRatio(numerator, denominator, false, leftExponent + scale));
        }

        static FormulaScalar Finite(double number)
            => double.IsFinite(number) ? FormulaScalar.Numeric(number) : FormulaScalar.Failure("#NUM!");
    }

    private static BigInteger[] IntegerCenters(IReadOnlyList<double> numbers, out int exponent, out BigInteger total)
    {
        var parts = numbers.Select(BinaryParts).ToArray();
        var common = parts.Where(part => part.Coefficient != 0).Select(part => part.Exponent).DefaultIfEmpty(0).Min();
        exponent = common - 1075;
        var values = parts.Select(part => (BigInteger)part.Coefficient << Math.Max(0, part.Exponent - common)).ToArray();
        var sum = values.Aggregate(BigInteger.Zero, (total, value) => total + value);
        for (var index = 0; index < values.Length; index++) { values[index] = values.Length * values[index] - sum; }
        total = sum;
        return values;
    }

    private static (long Coefficient, int Exponent) BinaryParts(double number)
    {
        var bits = BitConverter.DoubleToInt64Bits(number);
        var biasedExponent = (int)((bits >> 52) & 0x7FF);
        var coefficient = bits & 0xFFFFFFFFFFFFF;
        if (biasedExponent != 0) { coefficient |= 1L << 52; }
        return (bits < 0 ? -coefficient : coefficient, Math.Max(1, biasedExponent));
    }

    private static double ScaledRatio(BigInteger numerator, BigInteger denominator, bool squareRoot, int exponent)
    {
        if (numerator.IsZero) { return 0; }
        var magnitude = BigInteger.Abs(numerator);
        var shift = (int)(64 + denominator.GetBitLength() - magnitude.GetBitLength());
        if (squareRoot) { shift &= ~1; }
        // Covariance may have a large unscaled integer quotient. Scale either
        // side before division to keep the leading 64 bits for binary rounding.
        var quotient = shift >= 0 ? (magnitude << shift) / denominator : magnitude / (denominator << -shift);
        var scaled = (double)quotient;
        return numerator.Sign * (squareRoot ? Math.ScaleB(Math.Sqrt(scaled), exponent - shift / 2) : Math.ScaleB(scaled, exponent - shift));
    }

    private static IEnumerable<Area> Areas(Node node)
    {
        if (node is Reference reference) { yield return reference.Bounds; }
        if (node is Binary binary)
        {
            foreach (var area in Areas(binary.Left)) { yield return area; }
            foreach (var area in Areas(binary.Right)) { yield return area; }
        }
        if (node is Call call)
        {
            foreach (var argument in call.Arguments)
            { foreach (var area in Areas(argument)) { yield return area; } }
        }
    }

    private Node Expression()
    {
        var node = Concatenation();
        foreach (var op in new[] { "<=", ">=", "<>", "=", "<", ">" })
        { if (Take(op)) { return new Binary(op, node, Concatenation()); } }
        return node;
    }

    private Node Concatenation()
    {
        var node = Additive();
        while (Take("&")) { node = new Binary("&", node, Additive()); }
        return node;
    }

    private Node Additive()
    {
        var node = Product();
        while (true)
        {
            if (Take("+")) { node = new Binary("+", node, Product()); }
            else if (Take("-")) { node = new Binary("-", node, Product()); }
            else { return node; }
        }
    }

    private Node Product()
    {
        var node = Power();
        while (true)
        {
            if (Take("*")) { node = new Binary("*", node, Power()); }
            else if (Take("/")) { node = new Binary("/", node, Power()); }
            else { return node; }
        }
    }

    private static string RomanNumeral(int value, int style)
    {
        ReadOnlySpan<int> denominations = [1000, 500, 100, 50, 10, 5, 1];
        const string symbols = "MDCLXVI";
        var result = new StringBuilder();
        for (var index = 0; index < denominations.Length; index += 2)
        {
            var place = denominations[index];
            var digit = value / place;
            if (digit is 4 or 9)
            {
                var larger = index - (digit == 4 ? 1 : 2);
                var smaller = Math.Min(index + style, denominations.Length - 1);
                while (denominations[larger] - denominations[smaller] > value) { smaller--; }
                result.Append(symbols[smaller]).Append(symbols[larger]);
                value -= denominations[larger] - denominations[smaller];
            }
            else
            {
                if (digit >= 5) { result.Append(symbols[index - 1]); }
                result.Append(symbols[index], digit % 5);
                value %= place;
            }
        }
        return result.ToString();
    }

    private static FormulaScalar PowerValue(double basis, double exponent)
    {
        var result = basis == 0 && exponent == 0 ? double.NaN : Math.Pow(basis, exponent);
        return double.IsFinite(result) ? FormulaScalar.Numeric(result) : FormulaScalar.Failure("#NUM!");
    }

    private Node Power()
    {
        var node = Percentage();
        while (Take("^")) { node = new Binary("^", node, Percentage()); }
        return node;
    }

    private Node Percentage()
    {
        var node = Primary();
        while (Take("%")) { node = new Binary("/", node, new Constant(FormulaScalar.Numeric(100))); }
        return node;
    }

    private Node Primary()
    {
        if (++depth > 128) { throw new FormatException("The fixture expression is too deep."); }
        try
        {
            Space();
            if (Take("+")) { return Primary(); }
            if (Take("-")) { return new Binary("-", new Constant(FormulaScalar.Numeric(0)), Primary()); }
            if (Take("{"))
            {
                List<Node[]> rows = [];
                do
                {
                    List<Node> cells = [];
                    do { cells.Add(Primary()); } while (Take(","));
                    if (rows.Count != 0 && rows[0].Length != cells.Count) { throw new FormatException("A literal matrix is ragged."); }
                    rows.Add(cells.ToArray());
                } while (Take(";"));
                Need("}");
                return new Matrix(rows.ToArray());
            }
            if (Take("("))
            {
                var result = Expression();
                if (!Take(",")) { Need(")"); return result; }
                List<Reference> members = [];
                Add(result);
                do { Add(Expression()); } while (Take(","));
                Need(")");
                return new ReferenceUnion(members.ToArray());

                void Add(Node item)
                {
                    if (item is Reference reference) { members.Add(reference); }
                    else if (item is ReferenceUnion group) { members.AddRange(group.Members); }
                    else { throw new FormatException("A union member is not a reference."); }
                }
            }
            if (Take("\""))
            {
                var text = new StringBuilder();
                while (position < source.Length)
                {
                    var c = source[position++];
                    if (c != '"') { text.Append(c); continue; }
                    if (position < source.Length && source[position] == '"') { position++; text.Append('"'); continue; }
                    return new Constant(FormulaScalar.String(text.ToString()));
                }
                throw new FormatException("Unterminated native string.");
            }
            foreach (var error in new[] { "#DIV/0!", "#N/A", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#NULL!" })
            { if (Take(error)) { return new Constant(FormulaScalar.Failure(error)); } }
            if (TryReference(out var reference)) { return ReadIntersection(reference); }
            var start = position;
            while (position < source.Length && (char.IsAsciiDigit(source[position]) || source[position] == '.')) { position++; }
            if (position > start)
            {
                if (position < source.Length && source[position] is 'e' or 'E')
                {
                    position++; if (position < source.Length && source[position] is '+' or '-') { position++; }
                    while (position < source.Length && char.IsAsciiDigit(source[position])) { position++; }
                }
                return new Constant(FormulaScalar.Numeric(double.Parse(source.AsSpan(start, position - start), NumberStyles.Float, CultureInfo.InvariantCulture)));
            }
            var word = Word();
            if (word.Length == 0) { throw new FormatException("Missing native operand."); }
            if (!Take("("))
            {
                if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { return new Constant(FormulaScalar.Boolean(true)); }
                if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { return new Constant(FormulaScalar.Boolean(false)); }
                if (namedLookups?.TryGetValue(word, out var lookup) == true)
                {
                    if (lookup is Reference namedReference) { References.Add(namedReference.Bounds); }
                    return lookup;
                }
                return new Variable(word);
            }
            var name = word.ToUpperInvariant();
            var arguments = new List<Node>();
            if (!Take(")"))
            {
                do
                {
                    Space();
                    var acceptsOmitted = IsExtendedLookup(name) || name is "_XLFN.TAKE" or "_XLFN.DROP";
                    arguments.Add(acceptsOmitted && position < source.Length && source[position] is ',' or ')'
                        ? new Omitted() : Expression());
                } while (Take(","));
                Need(")");
            }
            return CreateCall(name, arguments.ToArray());
        }
        finally { depth--; }
    }

    private Node ReadIntersection(Area first)
    {
        References.Add(first);
        Area? overlap = first;
        while (position < source.Length && source[position] == ' ')
        {
            var saved = position;
            if (!TryReference(out var next)) { position = saved; break; }
            References.Add(next);
            if (overlap is null || !string.Equals(overlap.Sheet, next.Sheet, StringComparison.OrdinalIgnoreCase))
            { overlap = null; continue; }
            var top = Math.Max(overlap.Top, next.Top);
            var left = Math.Max(overlap.Left, next.Left);
            var bottom = Math.Min(overlap.Bottom, next.Bottom);
            var right = Math.Min(overlap.Right, next.Right);
            overlap = top <= bottom && left <= right ? new(overlap.Sheet, top, left, bottom, right) : null;
        }
        return overlap is null ? new Constant(FormulaScalar.Failure("#NULL!")) : new Reference(overlap);
    }

    private bool TryReference(out Area area)
    {
        var saved = position; var target = sheet;
        area = new("", 0, 0, 0, 0);
        if (Take("'"))
        {
            var text = new StringBuilder(); var closed = false;
            while (position < source.Length)
            {
                var c = source[position++];
                if (c != '\'') { text.Append(c); continue; }
                if (position < source.Length && source[position] == '\'') { position++; text.Append('\''); continue; }
                closed = true; break;
            }
            if (!closed) { throw new FormatException(); }
            Need("!"); target = text.ToString();
        }
        else
        {
            var name = Word(); if (Take("!")) { target = name; } else { position = saved; }
        }
        if (!Coordinate(out var row, out var column)) { position = saved; return false; }
        // A coordinate-shaped prefix is not a reference in a name such as DEC2HEX.
        if (position < source.Length && IsWordCharacter(source[position]))
        { position = saved; return false; }
        // A function such as LOG10 also has the spelling of an A1 coordinate.
        var afterCoordinate = position;
        if (Take("(")) { position = saved; return false; }
        position = afterCoordinate;
        var bottom = row; var right = column;
        if (Take(":")) { if (!Coordinate(out bottom, out right)) { throw new FormatException(); } }
        else { position = afterCoordinate; }
        area = new(target, Math.Min(row, bottom), Math.Min(column, right), Math.Max(row, bottom), Math.Max(column, right));
        return true;
    }

    private bool Coordinate(out int row, out int column)
    {
        var saved = position; row = column = 0; Take("$");
        while (position < source.Length && char.IsAsciiLetter(source[position]))
        { column = column <= 16384 ? column * 26 + char.ToUpperInvariant(source[position]) - 'A' + 1 : 16385; position++; }
        if (column == 0) { position = saved; return false; }
        Take("$"); var start = position;
        while (position < source.Length && char.IsAsciiDigit(source[position])) { row = checked(row * 10 + source[position++] - '0'); }
        if (position == start || row == 0 || row > 1048576 || column > 16384) { position = saved; return false; }
        return true;
    }

    private string Word()
    {
        Space(); var start = position;
        while (position < source.Length && IsWordCharacter(source[position])) { position++; }
        return source[start..position];
    }
    private static bool IsWordCharacter(char value) => char.IsLetterOrDigit(value) || value is '_' or '.';
    private bool Take(string value) { Space(); if (!source.AsSpan(position).StartsWith(value, StringComparison.Ordinal)) { return false; } position += value.Length; return true; }
    private void Need(string value) { if (!Take(value)) { throw new FormatException("Unexpected native token."); } }
    private void Space() { while (position < source.Length && char.IsWhiteSpace(source[position])) { position++; } }

    private bool Number(FormulaScalar value, out double result)
    {
        if (value.Number is { } n) { result = n; return true; }
        if (value.Logical is { } b) { result = b ? 1 : 0; return true; }
        if (value.Blank) { result = 0; return true; }
        if (double.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        { return double.IsFinite(result) && Math.Abs(result) <= 9.99999999999999e307; }
        // Finite authored ISO clock grammar; optional locale extensions are not modeled.
        var text = value.Text?.Trim(); if (text is null) { return false; }
        var days = 0;
        if (text.Length > 11 && text[10] == ' '
            && DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            var epoch = date1904 ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 31);
            if (date < epoch) { return false; }
            days = date.DayNumber - epoch.DayNumber + (!date1904 && date >= new DateOnly(1900, 3, 1) ? 1 : 0);
            text = text[11..];
        }
        var parts = text.Split(':');
        if (parts.Length is 2 or 3 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours) && hours >= 0
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes is >= 0 and < 60
            && double.TryParse(parts.Length == 3 ? parts[2] : "0", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and < 60)
        { result = days + hours / 24.0 + minutes / 1440.0 + seconds / 86400.0; return true; }
        return false;
    }

    private static int Compare(FormulaScalar left, FormulaScalar right)
    {
        if (left.Blank) { left = right.Text is not null ? FormulaScalar.String("") : FormulaScalar.Numeric(0); }
        if (right.Blank) { right = left.Text is not null ? FormulaScalar.String("") : FormulaScalar.Numeric(0); }
        if (left.Number is { } a && right.Number is { } b) { return a.CompareTo(b); }
        if (left.Text is { } x && right.Text is { } y) { return StringComparer.OrdinalIgnoreCase.Compare(x, y); }
        if (left.Logical is { } p && right.Logical is { } q) { return p.CompareTo(q); }
        return Rank(left).CompareTo(Rank(right));
        static int Rank(FormulaScalar value) => value.Number is not null ? 0 : value.Text is not null ? 1 : 2;
    }
}
