using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed record ListLevelLayout(int Left, int FirstLine, int? Tab, string Suffix, string Alignment);
internal sealed record ListLevelSpec(string Format, string Prefix, string Suffix, int DisplayLevels, int Start,
    ListLevelLayout Layout, WordRunFormat Font, string? FontAlias, TextStyleReference? CharacterStyle, bool StylesDocument);
internal sealed record ListStyleDefinition(TextStyleScope Scope, string Name, string DisplayName, ListLevelSpec?[] Levels, bool StylesDocument, string Part)
{
    public bool Outline { get; init; }
}
internal sealed record WordListLevel(int Start, string Format, string Text, ListLevelLayout Layout, WordRunFormat Font,
    string Prefix, string Suffix, int DisplayLevels);

internal sealed class WordListPattern(string name, WordListLevel[] levels) : IEquatable<WordListPattern>
{
    public string Name { get; } = name;
    public IReadOnlyList<WordListLevel> Levels { get; } = levels;
    public int Id { get; set; }
    public bool Equals(WordListPattern? other)
    {
        if (other is null || Name != other.Name) { return false; }
        for (var index = 0; index < levels.Length; index++) { if (levels[index] != other.Levels[index]) { return false; } }
        return true;
    }
    public override bool Equals(object? other) => other is WordListPattern value && Equals(value);
    public override int GetHashCode()
    {
        var result = new HashCode();
        result.Add(Name);
        foreach (var level in levels) { result.Add(level); }
        return result.ToHashCode();
    }
}

internal sealed class WordNumberingInstance(int id, int abstractId, WordListPattern pattern, int[] starts, int?[] ancestors, WordListLevel?[] overrides)
{
    public int Id { get; } = id;
    public int AbstractId { get; } = abstractId;
    public WordListPattern Pattern { get; } = pattern;
    public IReadOnlyList<int> Starts { get; } = starts;
    public IReadOnlyList<int?> Ancestors { get; } = ancestors;
    public IReadOnlyList<WordListLevel?> Overrides { get; } = overrides;
    public int?[] Values { get; } = new int?[9];
}

internal sealed class ListCounter(int value, ListCounterDomain domain)
{
    public int Value { get; set; } = value;
    public bool HasNumber { get; set; }
    public ListCounterDomain Domain { get; } = domain;
}
internal sealed class ListCounterDomain { public WordNumberingInstance? Current { get; set; } }
internal sealed record SourceListState(ListStyleDefinition? Style, ListCounter Counter);
internal sealed record WordListParagraph(int? NumberingId, int Level, ListLevelLayout Layout);

internal sealed class TextNumbering : IDisposable
{
    private static ListLevelSpec DefaultLevel { get; } = new("none", "", "", 1, 1, new(0, 0, null, "nothing", "left"), new(), null, null, false);
    private readonly IMemoryReservation reservation;
    private readonly IMemoryReservation scratch;
    private readonly ConversionContext context;
    private readonly TextStyles styles;
    private readonly Dictionary<(TextStyleScope Scope, string Name), ListStyleDefinition> definitions = [];
    private readonly Dictionary<WordListPattern, WordListPattern> patterns = [];
    private readonly List<WordNumberingInstance> instances = [];
    private readonly Dictionary<string, SourceListState> identities = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, TextStyleReference> hints = [];
    private long retained;
    public IEnumerable<WordListPattern> Patterns => patterns.Values;
    public IReadOnlyList<WordNumberingInstance> Instances => instances;
    public bool HasParts => patterns.Count != 0;
    public ListStyleDefinition? Outline { get; private set; }

    public TextNumbering(TextStyles styles, IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        this.styles = styles;
        reservation = context.Reserve(budget, 0);
        scratch = context.Reserve(budget, 0);
    }

    public void Add(ListStyleDefinition definition)
    {
        long characters = definition.Name.Length + (long)definition.DisplayName.Length;
        foreach (var level in definition.Levels)
        {
            if (level is null) { continue; }
            characters = checked(characters + level.Prefix.Length + level.Suffix.Length + (level.FontAlias?.Length ?? 0)
                + (level.Font.Font?.Length ?? 0) + (level.CharacterStyle?.Name.Length ?? 0));
        }
        Admit(8192 + characters * 4);
        if (!definitions.TryAdd((definition.Scope, definition.Name), definition)) { context.Invalid("A list style identity is duplicated."); }
        if (definition.Outline)
        {
            if (Outline is not null) { context.Invalid("The document outline style is duplicated."); }
            Outline = definition;
        }
    }

    public ListStyleDefinition? Find(TextStyleReference? reference)
    {
        if (reference is null || reference.Name.Length == 0) { return null; }
        if (definitions.TryGetValue((reference.StylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, reference.Name), out var value)
            || definitions.TryGetValue((TextStyleScope.Named, reference.Name), out value)) { return value; }
        context.Invalid("A referenced list style is missing.");
        return null;
    }

    public void Prepare()
    {
        var part = context.Part;
        foreach (var definition in definitions.Values)
        {
            context.Part = definition.Part;
            for (var index = 0; index < definition.Levels.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (definition.Levels[index] is not { } level) { continue; }
                var font = level.Font;
                if (level.FontAlias is { } alias) { font = font with { Font = styles.FontName(level.StylesDocument, alias) }; }
                if (level.CharacterStyle is { } reference)
                {
                    var style = styles.Find(false, reference.Name, reference.StylesDocument);
                    if (style is not null) { font = styles.Format(style).Run.Overlay(font); }
                }
                definition.Levels[index] = level with { Font = font, FontAlias = null };
            }
        }
        context.Part = part;
        foreach (var definition in definitions.Values) { Pattern(definition.DisplayName, ResolveLevels(definition, null, 0)); }
    }

    public void Hint(XmlSourcePosition ordinal, TextStyleReference reference)
    {
        if (hints.ContainsKey(ordinal)) { return; }
        Admit(512);
        hints.Add(ordinal, reference);
    }

    public TextStyleReference? Hint(XmlSourcePosition ordinal) => hints.GetValueOrDefault(ordinal);

    public void Identify(string? id, SourceListState state)
    {
        if (id is null) { return; }
        if (id.Length == 0) { context.Invalid("A list identity is empty."); }
        Admit(1024 + id.Length * 4L);
        if (!identities.TryAdd(id, state)) { context.Invalid("A list identity is duplicated."); }
    }

    public SourceListState Continued(string id)
    {
        if (!identities.TryGetValue(id, out var value)) { context.Invalid("The list to be continued is missing or does not precede this list."); }
        return value;
    }

    public void AdmitScratch(long bytes) => context.Grow(scratch, checked((bytes + 65535) / 65536 * 65536));
    public void ResetScratch() { if (scratch.Bytes > 65536) { scratch.TryResize(65536); } }

    public ListLevelSpec[] ResolveLevels(ListStyleDefinition? definition, ListLevelSpec[]? parent, int currentLevel)
    {
        AdmitScratch(64 * 1024);
        var result = new ListLevelSpec[9];
        ListLevelSpec? previous = null;
        for (var index = 0; index < 9; index++)
        {
            var own = definition?.Levels[index];
            result[index] = index < currentLevel && parent is not null ? parent[index] : own ?? parent?[index] ?? (definition?.Outline == true ? DefaultLevel : previous ?? DefaultLevel);
            previous = own ?? previous;
        }
        return result;
    }

    public WordListPattern Pattern(string name, ListLevelSpec[] levels)
    {
        long characters = 0;
        foreach (var level in levels) { characters = checked(characters + level.Prefix.Length + (long)level.Suffix.Length); }
        AdmitScratch(checked(64 * 1024 + characters * 8));
        var compiled = new WordListLevel[9];
        for (var index = 0; index < compiled.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var level = levels[index];
            var text = new StringBuilder();
            text.Append(level.Prefix);
            if (level.Format == "bullet") { text.Append(level.Suffix); }
            else if (level.Format != "none")
            {
                var first = Math.Max(0, index + 1 - level.DisplayLevels);
                var emitted = false;
                for (var ancestor = first; ancestor <= index; ancestor++)
                {
                    if (levels[ancestor].Format is "none" or "bullet") { continue; }
                    if (emitted) { text.Append('.'); }
                    text.Append('%').Append(ancestor + 1);
                    emitted = true;
                }
                text.Append(level.Suffix);
            }
            compiled[index] = new(level.Start, level.Format, text.ToString(), level.Layout, level.Font, level.Prefix, level.Suffix, level.DisplayLevels);
        }
        var pattern = new WordListPattern(name, compiled);
        if (patterns.TryGetValue(pattern, out var existing)) { ResetScratch(); return existing; }
        Admit(8192 + characters * 4);
        pattern.Id = patterns.Count;
        patterns.Add(pattern, pattern);
        ResetScratch();
        return pattern;
    }

    public int Numbering(WordListPattern pattern, IReadOnlyList<ListCounter> counters)
    {
        var level = counters.Count - 1;
        var counter = counters[level];
        var instance = counter.Domain.Current;
        var reusable = instance is not null && instance.Pattern.Equals(pattern);
        if (instance is not null)
        {
            for (var index = 0; index < level && reusable; index++)
            {
                if (index < instance.Ancestors.Count)
                {
                    reusable &= instance.Ancestors[index] == (counters[index].HasNumber ? counters[index].Value : null);
                }
                else { reusable &= instance.Values[index] is { } value && counters[index].HasNumber && value == counters[index].Value; }
            }
            reusable &= (instance.Values[level] is { } previous ? previous + 1L : instance.Starts[level]) == counter.Value;
        }
        if (!reusable || instance is null)
        {
            long literalCharacters = 0;
            for (var index = 0; index < level; index++)
            {
                if (counters[index].HasNumber) { literalCharacters = checked(literalCharacters + LiteralLength(counters[index].Value, pattern.Levels[index].Format)); }
            }
            long characters = 0;
            foreach (var definition in pattern.Levels) { characters = checked(characters + definition.Text.Length); }
            // A bound ancestor can appear in up to eight retained override templates;
            // include all copies and the builders before materializing any large labels.
            AdmitScratch(checked(65536 + characters * 12 + literalCharacters * 64));
            var ancestors = counters.Take(level).Select(c => c.HasNumber ? (int?)c.Value : null).ToArray();
            var literals = new string?[level];
            for (var index = 0; index < level; index++)
            {
                if (ancestors[index] is { } value) { literals[index] = Literal(value, pattern.Levels[index].Format); }
            }
            var overrides = new WordListLevel?[9];
            for (var index = level; index < overrides.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var definition = pattern.Levels[index];
                if (definition.Format is "bullet" or "none" || level == 0) { continue; }
                var text = new StringBuilder(definition.Prefix);
                var emitted = false;
                for (var ancestor = Math.Max(0, index + 1 - definition.DisplayLevels); ancestor <= index; ancestor++)
                {
                    if (pattern.Levels[ancestor].Format is "none" or "bullet" || ancestor < level && literals[ancestor] is null) { continue; }
                    if (emitted) { text.Append('.'); }
                    if (ancestor < level) { text.Append(literals[ancestor]); }
                    else { text.Append('%').Append(ancestor + 1); }
                    emitted = true;
                }
                text.Append(definition.Suffix);
                var value = text.ToString();
                if (value != definition.Text) { overrides[index] = definition with { Text = value, Start = index == level ? counter.Value : definition.Start }; }
            }
            long retainedText = 0;
            foreach (var definition in overrides) { retainedText = checked(retainedText + (definition?.Text.Length ?? 0)); }
            Admit(checked(4096 + retainedText * 4));
            var starts = pattern.Levels.Select(l => l.Start).ToArray();
            for (var index = 0; index < counters.Count; index++) { if (counters[index].HasNumber) { starts[index] = counters[index].Value; } }
            instance = new(instances.Count + 1, pattern.Id, pattern, starts, ancestors, overrides);
            instances.Add(instance);
            counter.Domain.Current = instance;
            ResetScratch();
        }
        instance.Values[level] = counter.Value;
        for (var index = level + 1; index < 9; index++) { instance.Values[index] = null; }
        return instance.Id;
    }

    private static long LiteralLength(int value, string format) => format switch
    {
        "lowerLetter" or "upperLetter" => value <= 0 ? 1 : (value - 1L) / 26 + 1,
        "lowerRoman" or "upperRoman" => value / 1000L + 16,
        _ => 16
    };

    private string Literal(int value, string format)
    {
        if (format == "none" || format == "bullet") { return ""; }
        if (format == "decimal") { return value.ToString(CultureInfo.InvariantCulture); }
        if (value == 0)
        {
            context.Unsupported("A zero ancestor counter has no alphabetic or Roman symbol; its prefix uses decimal zero.");
            return "0";
        }
        if (format is "upperLetter" or "lowerLetter")
        {
            return new string((char)((format == "upperLetter" ? 'A' : 'a') + (value - 1) % 26), (value - 1) / 26 + 1);
        }
        var result = new StringBuilder();
        foreach (var (number, text) in new[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
        {
            while (value >= number) { context.CancellationToken.ThrowIfCancellationRequested(); result.Append(text); value -= number; }
        }
        return format == "upperRoman" ? result.ToString() : result.ToString().ToLowerInvariant();
    }

    private void Admit(long bytes)
    {
        retained = checked(retained + bytes);
        context.Grow(reservation, checked((retained + 65535) / 65536 * 65536));
    }

    public void Dispose() { scratch.Dispose(); reservation.Dispose(); }
}
