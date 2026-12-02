using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record CellCondition(string Operator, string First, string? Second);
internal sealed record ConditionalRule(CellCondition Condition, int Format);
internal sealed record DifferentialFormat(FontPatch Font, string? Fill, BorderSide? Left, BorderSide? Right,
    BorderSide? Top, BorderSide? Bottom, NumberFormatSpec? NumberFormat, CellProtection? Protection, DiagonalBorderSpec? Diagonal);

// A source style keeps its own ordered mapping identity even when its fixed XF is shared.
internal sealed class SpreadsheetConditions(SpreadsheetStyles styles, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly Dictionary<StyleKey, Source> sources = [];
    private readonly List<IReadOnlyList<ConditionalRule>> groups = [];
    private readonly Dictionary<IReadOnlyList<ConditionalRule>, int> groupIds = new(new RuleComparer());
    private readonly List<DifferentialFormat> formats = [];
    private readonly Dictionary<DifferentialFormat, int> formatIds = [];
    private IMemoryReservation? reservation;
    private long characters;
    private int entries;
    public IReadOnlyList<DifferentialFormat> Formats => formats;
    public IReadOnlyList<ConditionalRule> Rules(int group) => groups[group - 1];
    public bool HasMaps(StyleKey key) => sources.ContainsKey(key);

    public bool NeedsBasis(StyleKey key)
    {
        if (!sources.TryGetValue(key, out var source) || !source.Supported) { return false; }
        if (source.NeedsBasis is { } known) { return known; }
        foreach (var map in source.Maps)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var patch = styles.ConditionalPatch(map.Target); var font = patch.Font;
            var underline = font.UnderlineStyle is not null || font.UnderlineType is not null;
            var completeUnderline = font.UnderlineStyle is not null && font.UnderlineType is not null
                || font.UnderlineStyle == "none" || font.UnderlineType == "none";
            var temporal = patch.DataStyle is { } number && styles.Numbers.Resolve(number, differential: true).Kind
                is NumberFormatKind.Date or NumberFormatKind.Time or NumberFormatKind.ElapsedTime;
            // A partial color/policy pair needs the base's dormant RGB or automatic flag.
            if (font.Latin.Name is not null || font.Latin.Alias is not null || font.Latin.Size is not null || underline && !completeUnderline
                || styles.HasScriptFonts && (font.Latin.Bold is not null || font.Latin.Italic is not null || font.HasScriptProfiles)
                || font.Color is not null && font.AutomaticColor is null || font.AutomaticColor == false && font.Color is null
                || patch.Horizontal is not null || patch.ValueTypeAlignment is not null || patch.Vertical is not null || patch.Wrap is not null || patch.Shrink is not null || patch.Rotation is not null || patch.Indent is not null
                || (patch.DiagonalUp is null) != (patch.DiagonalDown is null)
                || temporal || Thick(patch.Left) || Thick(patch.Right) || Thick(patch.Top) || Thick(patch.Bottom))
            { source.NeedsBasis = true; return true; }
        }
        source.NeedsBasis = false; return false;

        static bool Thick(BorderSide? side) => side?.Style is "medium" or "thick" or "double" or "mediumDashed" or "mediumDashDot" or "mediumDashDotDot";
    }

    public async Task ReadMapAsync(XmlPart xml, StyleKey key)
    {
        var text = xml.Reader.GetAttribute("condition", OdsStyleReader.Style);
        var target = xml.Reader.GetAttribute("apply-style-name", OdsStyleReader.Style);
        if (text is null || string.IsNullOrEmpty(target)) { context.Invalid("A conditional style map requires a condition and a target style."); }
        using var scratch = context.Reserve(budget, checked(65536 + (text.Length + (long)target.Length) * 8));
        var condition = Compile(text, xml.Reader);
        var mapped = xml.CheckAttributes((OdsStyleReader.Style, "condition"), (OdsStyleReader.Style, "apply-style-name"), (OdsStyleReader.Style, "base-cell-address"));
        if (!sources.TryGetValue(key, out var source))
        { Retain(key.Name.Length); source = new(); sources.Add(key, source); }
        Retain(target.Length + (long)(condition?.First.Length ?? 0) + (condition?.Second?.Length ?? 0));
        source.Maps.Add(new(condition, target));
        source.Supported &= mapped && condition is not null;
        if (!xml.Reader.IsEmptyElement)
        {
            var depth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid("A conditional style map must be empty."); }
            }
        }
    }

    public int Resolve(StyleKey key, int basis)
    {
        if (!sources.TryGetValue(key, out var source)) { return 0; }
        // Validate every target, including a map whose predicate cannot be compiled.
        if (!source.TargetsChecked)
        {
            foreach (var map in source.Maps)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                _ = styles.ConditionalPatch(map.Target);
                if (sources.ContainsKey(new(StyleFamily.Cell, StyleScope.Named, map.Target)))
                { context.Unsupported("A conditional target has its own style maps; the complete source mapping is omitted without weakening rule precedence."); source.Supported = false; }
            }
            source.TargetsChecked = true;
        }
        basis = NeedsBasis(key) ? basis : 0;
        if (source.Groups.TryGetValue(basis, out var existing)) { return existing; }
        if (!source.Supported) { Retain(0); source.Groups.Add(basis, 0); return 0; }
        using var scratch = context.Reserve(budget, checked(65536 + source.Maps.Count * 96L));
        var rules = new List<ConditionalRule>(source.Maps.Count);
        foreach (var map in source.Maps)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var patch = styles.ConditionalPatch(map.Target);
            var format = styles.ConditionalFormat(basis, patch);
            if (!formatIds.TryGetValue(format, out var id))
            { Retain(0); id = formats.Count; formats.Add(format); formatIds.Add(format, id); }
            rules.Add(new(map.Condition ?? throw new InvalidOperationException("Compile supported maps before use."), id));
        }
        if (!groupIds.TryGetValue(rules, out var group))
        { Retain(source.Maps.Count * 32L); group = groups.Count + 1; groups.Add(rules); groupIds.Add(rules, group); }
        Retain(0); source.Groups.Add(basis, group); return group;
    }

    public void ValidateTargets()
    {
        foreach (var source in sources.Values)
        {
            foreach (var map in source.Maps)
            { context.CancellationToken.ThrowIfCancellationRequested(); _ = styles.ConditionalPatch(map.Target); }
        }
    }

    private CellCondition? Compile(string source, XmlReader reader)
    {
        var expression = source.AsSpan().Trim();
        var colon = expression.IndexOf(':');
        if (colon >= 0)
        {
            if (reader.LookupNamespace(expression[..colon].ToString()) != OpenFormula.Namespace) { return Unsupported(); }
            expression = expression[(colon + 1)..].TrimStart();
        }
        string op;
        if (Take(ref expression, "cell-content-is-not-between(")) { op = "notBetween"; }
        else if (Take(ref expression, "cell-content-is-between(")) { op = "between"; }
        else
        {
            if (!Take(ref expression, "cell-content()")) { return Unsupported(); }
            if (Take(ref expression, ">=")) { op = "greaterThanOrEqual"; }
            else if (Take(ref expression, "<=")) { op = "lessThanOrEqual"; }
            else if (Take(ref expression, "!=")) { op = "notEqual"; }
            else if (Take(ref expression, ">")) { op = "greaterThan"; }
            else if (Take(ref expression, "<")) { op = "lessThan"; }
            else if (Take(ref expression, "=")) { op = "equal"; }
            else { return Unsupported(); }
            return Number(expression) ? new(op, expression.ToString(), null) : Unsupported();
        }
        var comma = expression.IndexOf(',');
        if (comma < 0 || !expression.EndsWith(")", StringComparison.Ordinal)) { return Unsupported(); }
        var first = expression[..comma].Trim(); var second = expression[(comma + 1)..^1].Trim();
        if (!Number(first) || !Number(second)) { return Unsupported(); }
        // ODF's between interval is independent of endpoint order. Emit lower/upper
        // explicitly, comparing decimal spellings without a binary floating-point round trip.
        return Compare(first, second) <= 0 ? new(op, first.ToString(), second.ToString()) : new(op, second.ToString(), first.ToString());

        CellCondition? Unsupported()
        {
            context.Unsupported("Only literal decimal cell comparisons and between/not-between conditions are mapped; the complete conditional style mapping is omitted.");
            return null;
        }
    }

    private bool Number(ReadOnlySpan<char> value)
    {
        if (OdfLexical.SignedDecimal(value, context.CancellationToken) != DecimalSyntax.Valid) { return false; }
        if (value.Length > 8192 || !double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A conditional operand exceeds the native finite-number or formula bound."); }
        return true;
    }

    private static bool Take(ref ReadOnlySpan<char> source, string token)
    {
        if (!source.StartsWith(token, StringComparison.Ordinal)) { return false; }
        source = source[token.Length..].TrimStart(); return true;
    }
    private int Compare(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        var leftNegative = left[0] == '-'; var rightNegative = right[0] == '-';
        if (left[0] is '+' or '-') { left = left[1..]; }
        if (right[0] is '+' or '-') { right = right[1..]; }
        var point = left.IndexOf('.'); var leftWhole = (point < 0 ? left : left[..point]).TrimStart('0');
        var leftFraction = point < 0 ? [] : left[(point + 1)..];
        point = right.IndexOf('.'); var rightWhole = (point < 0 ? right : right[..point]).TrimStart('0');
        var rightFraction = point < 0 ? [] : right[(point + 1)..];
        if (leftWhole.IsEmpty && leftFraction.IndexOfAnyExcept('0') < 0) { leftNegative = false; }
        if (rightWhole.IsEmpty && rightFraction.IndexOfAnyExcept('0') < 0) { rightNegative = false; }
        if (leftNegative != rightNegative) { return leftNegative ? -1 : 1; }
        var order = leftWhole.Length.CompareTo(rightWhole.Length);
        if (order == 0) { order = leftWhole.SequenceCompareTo(rightWhole); }
        for (var i = 0; order == 0 && i < Math.Max(leftFraction.Length, rightFraction.Length); i++)
        {
            if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            var a = i < leftFraction.Length ? leftFraction[i] : '0'; var b = i < rightFraction.Length ? rightFraction[i] : '0';
            order = a.CompareTo(b);
        }
        return leftNegative ? -order : order;
    }
    private void Retain(long count)
    {
        characters = checked(characters + count); entries = checked(entries + 1);
        var bytes = checked(65536 + characters * 4 + entries * 4096L);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
    }
    public void Dispose() => reservation?.Dispose();
    private sealed class Source
    {
        public List<Map> Maps { get; } = [];
        public bool Supported { get; set; } = true;
        public Dictionary<int, int> Groups { get; } = [];
        public bool TargetsChecked { get; set; }
        public bool? NeedsBasis { get; set; }
    }
    private sealed record Map(CellCondition? Condition, string Target);
    private sealed class RuleComparer : IEqualityComparer<IReadOnlyList<ConditionalRule>>
    {
        public bool Equals(IReadOnlyList<ConditionalRule>? left, IReadOnlyList<ConditionalRule>? right)
            => ReferenceEquals(left, right) || left is not null && right is not null && left.SequenceEqual(right);
        public int GetHashCode(IReadOnlyList<ConditionalRule> rules)
        { var hash = new HashCode(); foreach (var rule in rules) { hash.Add(rule); } return hash.ToHashCode(); }
    }
}
