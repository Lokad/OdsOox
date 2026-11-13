using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

// A temporary, admitted predicate builder. Frames are iterative; only a conjunction
// of independently representable column criteria becomes native AutoFilter criteria.
internal sealed class OdsFilterReader(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Table = OdfPackage.Table;
    private readonly List<FilterTerm> terms = [];
    private readonly List<Frame> frames = [];
    private IMemoryReservation? scratch;
    private long characters;
    private int entries;
    private sealed class Frame(int depth, bool and)
    {
        public int Depth { get; } = depth;
        public bool And { get; } = and;
        public int Children { get; set; }
        public bool Mapped { get; set; } = true;
        public Dictionary<int, FilterColumn>? Columns { get; set; }
    }

    public async Task<IReadOnlyList<FilterColumn>> ReadAsync(XmlPart xml, int width)
    {
        var source = xml.Reader.GetAttribute("condition-source", Table)?.Trim();
        if (source is not (null or "self" or "cell-range")) { context.Invalid("The filter condition-source is invalid."); }
        var mapped = true;
        if (source == "cell-range" || xml.Reader.GetAttribute("condition-source-range-address", Table) is not null
            || xml.Reader.GetAttribute("target-range-address", Table) is not null)
        { context.Unsupported("Advanced or copied-output filtering has no worksheet AutoFilter mapping; the complete predicate is omitted."); mapped = false; }
        var duplicates = Boolean(xml.Reader.GetAttribute("display-duplicates", Table), true);
        if (!duplicates) { context.Unsupported("Duplicate suppression has no worksheet AutoFilter mapping; the complete predicate is omitted."); mapped = false; }
        xml.CheckAttributes((Table, "condition-source"), (Table, "condition-source-range-address"),
            (Table, "target-range-address"), (Table, "display-duplicates"));
        if (xml.Reader.IsEmptyElement) { context.Invalid("A filter requires one condition expression."); }
        var depth = xml.Reader.Depth;
        Admit(0); frames.Add(new(depth, true) { Mapped = mapped });
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == frames[^1].Depth)
            {
                var frame = frames[^1]; frames.RemoveAt(frames.Count - 1);
                if (frame.Children == 0 || frame.Depth == depth && frame.Children != 1) { context.Invalid("A filter expression has invalid child cardinality."); }
                var columns = frame.Mapped ? frame.Columns : null;
                if (frames.Count == 0)
                {
                    if (columns is null) { return []; }
                    Admit(columns.Count);
                    return columns.Values.OrderBy(c => c.Field).ToArray();
                }
                Add(columns);
            }
            else if (r.NodeType == XmlNodeType.Element)
            {
                if (xml.Is(Table, "filter-and") || xml.Is(Table, "filter-or"))
                {
                    xml.CheckAttributes();
                    if (r.IsEmptyElement) { context.Invalid("A filter logical group must contain a condition."); }
                    Admit(1); frames.Add(new(r.Depth, xml.Is(Table, "filter-and")));
                }
                else if (xml.Is(Table, "filter-condition"))
                { Add(await ReadTermAsync(xml, width).ConfigureAwait(false)); }
                else
                {
                    context.Unsupported("This filter expression has no native mapping; the complete predicate is omitted.");
                    frames[^1].Mapped = false; frames[^1].Children++; await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a filter expression."); }
        }
        context.Invalid("The filter expression is incomplete."); return [];
    }

    private async Task<Dictionary<int, FilterColumn>?> ReadTermAsync(XmlPart xml, int width)
    {
        var r = xml.Reader;
        var fieldSource = r.GetAttribute("field-number", Table);
        if (!int.TryParse(fieldSource.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var field) || field < 0 || field >= width)
        { context.Invalid("A filter field-number is outside its database range."); }
        var value = r.GetAttribute("value", Table); var op = r.GetAttribute("operator", Table);
        if (value is null || op is null) { context.Invalid("A filter condition requires an operator and value."); }
        var sourceOperator = op;
        var type = r.GetAttribute("data-type", Table)?.Trim() ?? "text";
        if (type is not ("number" or "text")) { context.Invalid("The filter comparison data type is invalid."); }
        var sensitive = Boolean(r.GetAttribute("case-sensitive", Table), false);
        characters = checked(characters + value.Length + op.Length); Admit(1);
        var items = new List<string>();
        xml.CheckAttributes((Table, "field-number"), (Table, "value"), (Table, "operator"), (Table, "data-type"), (Table, "case-sensitive"));
        var depth = r.Depth; var mapped = true;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Table, "filter-set-item") && r.Depth == depth + 1)
                {
                    var item = r.GetAttribute("value", Table);
                    if (item is null) { context.Invalid("A filter set item requires a value."); }
                    characters = checked(characters + item.Length); entries++; Admit(items.Count + 1);
                    xml.CheckAttributes((Table, "value")); items.Add(item);
                    await EmptyAsync(xml).ConfigureAwait(false);
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("This filter condition content is unmapped; the complete predicate is omitted."); mapped = false; await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a filter condition."); }
            }
        }
        var kind = type == "number" ? FilterValueKind.Number : FilterValueKind.Text;
        if (items.Count != 0) { kind = FilterValueKind.Text; op = "="; }
        else if (op is "empty" or "!empty") { kind = FilterValueKind.Empty; }
        else if (op is not ("=" or "!=" or "<" or ">" or "<=" or ">=" or "begins" or "!begins" or "contains" or "!contains" or "ends" or "!ends")
            || kind == FilterValueKind.Number && op is "begins" or "!begins" or "contains" or "!contains" or "ends" or "!ends")
        { context.Unsupported("Regular-expression, ranking or other unmapped filter operators omit the complete predicate."); mapped = false; }
        if (kind == FilterValueKind.Text && sensitive)
        { context.Unsupported("Case-sensitive filtering has no worksheet AutoFilter mapping; the complete predicate is omitted."); mapped = false; }
        if (kind == FilterValueKind.Number) { Number(value); }
        var term = new FilterTerm(field, op, value, kind, items, sourceOperator);
        // Retain the authored terms until compilation ends, including ignored set-item
        // attributes. The reservation describes live builder storage, not processed work.
        terms.Add(term);
        if (!mapped) { return null; }
        var column = new FilterColumn(field);
        if (items.Count != 0) { column.Values = new(items, StringComparer.Ordinal); }
        else { column.Terms.Add(term); }
        return new() { [field] = column };
    }

    private void Add(Dictionary<int, FilterColumn>? operand)
    {
        var frame = frames[^1]; frame.Children++;
        if (operand is null) { frame.Mapped = false; return; }
        if (!frame.Mapped) { return; }
        if (frame.Columns is null) { frame.Columns = operand; return; }
        var target = frame.Columns;
        if (!frame.And && (target.Count != 1 || operand.Count != 1 || target.Keys.First() != operand.Keys.First()))
        { Unsupported(); return; }
        if (target.Count < operand.Count) { (target, operand) = (operand, target); frame.Columns = target; }
        foreach (var (field, column) in operand)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!target.TryGetValue(field, out var current)) { target.Add(field, column); continue; }
            if (!Combine(current, column, frame.And)) { Unsupported(); return; }
        }
        void Unsupported()
        {
            context.Unsupported("Cross-column OR or a column expression beyond native selection/two-comparison filters omits the complete predicate.");
            frame.Mapped = false;
        }
    }

    private static bool Combine(FilterColumn left, FilterColumn right, bool and)
    {
        if (!and && CanSelect(left) && CanSelect(right))
        {
            Select(left); Select(right);
            left.Values ??= new(StringComparer.Ordinal);
            if (right.Values is { } values)
            {
                if (left.Values.Count < values.Count) { (left.Values, right.Values) = (values, left.Values); }
                left.Values.UnionWith(right.Values ?? []);
            }
            left.Blank |= right.Blank;
            return true;
        }
        if (left.Values is not null || right.Values is not null || left.Terms.Count != 1 || right.Terms.Count != 1
            || left.Kind != right.Kind) { return false; }
        left.Terms.Add(right.Terms[0]); left.And = and; return true;

        static bool CanSelect(FilterColumn column) => column.Values is not null || column.Terms.Count == 1
            && (column.Terms[0].Kind == FilterValueKind.Text && column.Terms[0].Operator == "="
                || column.Terms[0].Kind == FilterValueKind.Empty && column.Terms[0].Operator == "empty");

        static void Select(FilterColumn column)
        {
            if (column.Values is not null) { return; }
            var term = column.Terms[0];
            if (term.Kind == FilterValueKind.Text && term.Operator == "=")
            { column.Values = new(StringComparer.Ordinal) { term.Value }; column.Terms.Clear(); }
            else { column.Values = new(StringComparer.Ordinal); column.Blank = true; column.Terms.Clear(); }
        }
    }

    private bool Boolean(string? value, bool fallback)
    {
        if (value is null) { return fallback; }
        value = value.Trim();
        if (value is not ("true" or "false" or "1" or "0")) { context.Invalid("A filter boolean is invalid."); }
        return value is "true" or "1";
    }

    private void Number(string source)
    {
        var value = source.AsSpan().Trim();
        if (value is "INF" or "-INF" or "NaN") { Limit(); }
        if (value.Length == 0 || value.IndexOfAnyExcept("0123456789+-.eE") >= 0
            || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        { context.Invalid("A numeric filter condition requires an XML double value."); }
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !double.IsFinite(number)) { Limit(); }
        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A non-finite numeric filter operand has no native numeric mapping.");
    }

    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A filter set item must be empty."); }
        }
    }

    private void Admit(int extra)
    {
        // Authored terms/set entries, iterative frames, dictionaries/selection indexes,
        // output wildcard escapes and old/new capacity overlap are simultaneously live.
        var required = checked(65536 + characters * 8 + (terms.Count + entries + frames.Count + (long)extra + 1) * 2048);
        var bytes = checked((required + 65535) / 65536 * 65536);
        if (scratch is null) { scratch = context.Reserve(budget, bytes); }
        else { context.Grow(scratch, bytes); }
    }

    public void Dispose() => scratch?.Dispose();
}
