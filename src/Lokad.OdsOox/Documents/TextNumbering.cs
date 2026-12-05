using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal enum ListLevelPositioning { Unspecified, WidthAndPosition, LabelAlignment }

internal sealed record ListLevelLayout(int Left, int FirstLine, int? Tab, string Suffix, string Alignment)
{
    public ListLevelPositioning Positioning { get; init; }
    public bool LegacyPositioning => Positioning == ListLevelPositioning.WidthAndPosition;
    public int LegacyIndent => Left + FirstLine;
    public int MinimumLabelDistance { get; init; }

    public int LegacyFirstLine(bool rightToLeft, int offset, ConversionContext context)
    {
        // Writer confines left-to-right labels to the paragraph's leading edge.
        // The authored paragraph first-line offset is applied independently.
        var result = (!rightToLeft && LegacyIndent < 0 ? -(long)Left : FirstLine) + offset;
        if (result is < int.MinValue or > int.MaxValue)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The combined list indentation exceeds native Word units."); }
        return (int)result;
    }
}
internal enum ListLabelKind { Legacy, Named, Inline }
internal readonly record struct ListPictureBullet(PackageImage Image, int Width, int Height);
internal sealed record ListLevelSpec(string Format, string Prefix, string Suffix, int DisplayLevels, int Start,
    ListLevelLayout Layout, WordRunFormat Font, TextFontAliases FontAliases, TextStyleReference? CharacterStyle, bool StylesDocument)
{
    public string? LabelFormatName { get; init; }
    public ListLabelPart[]? LabelFormat { get; init; }
    public ListLabelKind LabelKind { get; init; }
    public ListPictureBullet? Picture { get; init; }
}
internal readonly record struct ListLabelPart(string Text, int Level);
internal sealed record ListStyleDefinition(TextStyleScope Scope, string Name, string DisplayName, ListLevelSpec?[] Levels, bool StylesDocument, string Part)
{
    public bool Outline { get; init; }
}
internal sealed record WordListLevel(int Start, string Format, string Text, ListLevelLayout Layout, WordRunFormat Font,
    string Prefix, string Suffix, int DisplayLevels)
{
    public ListLabelKind LabelKind { get; init; }
    public int? PictureId { get; init; }
    public bool CustomLabel => LabelKind != ListLabelKind.Legacy;
}

internal sealed class WordListPattern(string name, WordListLevel[] levels) : IEquatable<WordListPattern>
{
    internal const int MaximumNameLength = 253;

    public string Name { get; } = name;
    public IReadOnlyList<WordListLevel> Levels { get; } = levels;
    public int Id { get; set; }
    public string OutputName
    {
        get
        {
            if (Name.Length <= MaximumNameLength) { return Name; }
            var length = char.IsHighSurrogate(Name[MaximumNameLength - 1]) ? MaximumNameLength - 1 : MaximumNameLength;
            return Name[..length];
        }
    }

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
    private int leftToRightLevels, rightToLeftLevels;
    public int Id { get; } = id;
    public int AbstractId { get; } = abstractId;
    public WordListPattern Pattern { get; } = pattern;
    public IReadOnlyList<int> Starts { get; } = starts;
    public IReadOnlyList<int?> Ancestors { get; } = ancestors;
    public IReadOnlyList<WordListLevel?> Overrides { get; } = overrides;
    public int?[] Values { get; } = new int?[9];

    public WordListLevel Level(int index) => Overrides[index] ?? Pattern.Levels[index];

    public bool ObserveLabelDirection(int index, bool rightToLeft)
    {
        var bit = 1 << index;
        var wasMixed = (leftToRightLevels & rightToLeftLevels & bit) != 0;
        if (rightToLeft) { rightToLeftLevels |= bit; }
        else { leftToRightLevels |= bit; }
        return !wasMixed && (leftToRightLevels & rightToLeftLevels & bit) != 0;
    }

    public WordListLevel? OutputOverride(int index)
    {
        if (!IsRightToLeft(index)) { return Overrides[index]; }
        var level = Level(index);
        var layout = level.Layout;
        if (layout.Alignment != "center" && (!layout.LegacyPositioning || layout.FirstLine != 0))
        { layout = layout with { Alignment = layout.Alignment == "left" ? "right" : "left" }; }
        return level with { Start = Starts[index], Layout = layout };
    }

    public bool IsRightToLeft(int index) => ((rightToLeftLevels & ~leftToRightLevels) & (1 << index)) != 0;
}

internal sealed class ListCounter(int value, ListCounterDomain domain)
{
    public int Value { get; set; } = value;
    public bool HasNumber { get; set; }
    public ListCounterDomain Domain { get; } = domain;
}
internal sealed class ListCounterDomain { public WordNumberingInstance? Current { get; set; } }
internal sealed record SourceListState(ListStyleDefinition? Style, ListCounter Counter);
internal sealed record WordListParagraph(int? NumberingId, int Level, ListLevelLayout Layout)
{
    public int? IndentTab { get; init; }
    public int? SourceTabIndent { get; init; }
    public bool VisibleLabel { get; init; }
    public bool BodyTabMayUseSkippedIndent { get; init; }
}

internal sealed class TextNumbering : IDisposable
{
    private static ListLevelSpec DefaultLevel { get; } = new("none", "", "", 1, 1, new(0, 0, null, "nothing", "left"), new(), default, null, false);
    private readonly IMemoryReservation reservation;
    private readonly IMemoryReservation scratch;
    private readonly ConversionContext context;
    private readonly TextStyles styles;
    private readonly Dictionary<(TextStyleScope Scope, string Name), ListStyleDefinition> definitions = [];
    private readonly Dictionary<(TextStyleScope Scope, string Name), ListLabelPart[]> labelFormats = [];
    private readonly Dictionary<WordListPattern, WordListPattern> patterns = [];
    private readonly List<WordNumberingInstance> instances = [];
    private Dictionary<(string Part, int Width, int Height), (int Id, ListPictureBullet Picture)>? pictureBullets;
    private Dictionary<string, PackageImage>? pictureImages;
    private readonly Dictionary<string, SourceListState> identities = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, TextStyleReference> hints = [];
    private long retained;
    private bool labelAlignmentIgnoresDirection;
    private bool tabAtListIndent;
    private bool allowsNumberingBreaks;
    public bool ShowsEmptyListSuffix { get; private set; }
    public bool UseOldNumbering { get; private set; }
    public bool UsesExplicitListTabs { get; private set; }
    public string? LaterListTabPart { get; private set; }
    public IReadOnlyCollection<WordListPattern> Patterns => patterns.Values;
    public IReadOnlyList<WordNumberingInstance> Instances => instances;
    public IEnumerable<(int Id, ListPictureBullet Picture)> PictureBullets => pictureBullets is { } bullets ? bullets.Values : [];
    public IEnumerable<PackageImage> PictureImages => pictureImages is { } images ? images.Values : [];
    public bool HasPictureBullets => pictureBullets is not null;
    public WordNumberingInstance? HistoricalContinuation { get; private set; }
    public bool HasParts => patterns.Count != 0;

    public WordListLevel? VisibleLevel(WordListParagraph? paragraph)
    {
        if (paragraph?.NumberingId is not { } id) { return null; }
        var level = instances[id - 1].Level(paragraph.Level);
        return level.Text.Length == 0 ? null : level;
    }

    public void ObserveLabelDirection(WordListParagraph paragraph, ParagraphDirection? direction)
    {
        if (paragraph.NumberingId is not { } id || !paragraph.VisibleLabel) { return; }
        var layout = paragraph.Layout;
        var physical = layout.Alignment != "center" && (layout.LegacyPositioning && layout.FirstLine < 0
            || labelAlignmentIgnoresDirection && layout.Positioning == ListLevelPositioning.LabelAlignment);
        if (!physical && !(layout.LegacyPositioning && layout.LegacyIndent < 0)) { return; }
        var instance = instances[id - 1];
        if (instance.ObserveLabelDirection(paragraph.Level, direction == ParagraphDirection.RightToLeft) && physical)
        {
            context.Unsupported("A list level with physical label alignment uses both paragraph directions. The editable list keeps Word's direction-relative alignment.");
        }
    }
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
        long tokens = 0;
        foreach (var level in definition.Levels)
        {
            if (level is null) { continue; }
            characters = checked(characters + level.Prefix.Length + level.Suffix.Length + level.FontAliases.Characters
                + level.Font.Characters + (level.CharacterStyle?.Name.Length ?? 0) + (level.LabelFormatName?.Length ?? 0));
            if (level.LabelKind == ListLabelKind.Inline && level.LabelFormat is { } parts)
            { tokens = checked(tokens + parts.Length); foreach (var part in parts) { characters = checked(characters + part.Text.Length); } }
        }
        Admit(checked(8192 + characters * 4 + tokens * 64));
        if (!definitions.TryAdd((definition.Scope, definition.Name), definition)) { context.Invalid("A list style identity is duplicated."); }
        if (definition.Outline)
        {
            if (Outline is not null) { context.Invalid("The document outline style is duplicated."); }
            Outline = definition;
        }
        if (definition.DisplayName.Length > WordListPattern.MaximumNameLength)
        { context.Unsupported("A numbering definition name exceeds 253 UTF-16 code units and is shortened for Word."); }
    }

    public void AddLabelFormat(TextStyleScope scope, string name, ListLabelPart[] parts, long characters)
    {
        Admit(checked(1024 + parts.Length * 64L + (name.Length + characters) * 4));
        if (!labelFormats.TryAdd((scope, name), parts)) { context.Invalid("A list-label format name is duplicated in its scope."); }
    }

    public ListStyleDefinition? Find(TextStyleReference? reference)
    {
        if (reference is null || reference.Name.Length == 0) { return null; }
        if (definitions.TryGetValue((reference.StylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, reference.Name), out var value)
            || definitions.TryGetValue((TextStyleScope.Named, reference.Name), out value)) { return value; }
        context.Invalid("A referenced list style is missing.");
        return null;
    }

    public void Prepare(bool showsEmptyListSuffix, bool useOldNumbering, bool ignoreLabelDirection, bool tabAtIndent, bool allowsNumberingBreaks)
    {
        ShowsEmptyListSuffix = showsEmptyListSuffix;
        UseOldNumbering = useOldNumbering;
        labelAlignmentIgnoresDirection = ignoreLabelDirection;
        tabAtListIndent = tabAtIndent;
        this.allowsNumberingBreaks = allowsNumberingBreaks;
        var part = context.Part;
        foreach (var definition in definitions.Values)
        {
            context.Part = definition.Part;
            for (var index = 0; index < definition.Levels.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (definition.Levels[index] is not { } level) { continue; }
                var font = styles.ResolveFonts(level.Font, level.FontAliases, level.StylesDocument);
                if (level.CharacterStyle is { } reference)
                {
                    var style = styles.Find(false, reference.Name, reference.StylesDocument);
                    if (style is not null) { font = styles.Format(style).Run.Overlay(font); }
                }
                var labelFormat = level.LabelFormat;
                if (level.LabelFormatName is { } name
                    && !labelFormats.TryGetValue((level.StylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, name), out labelFormat)
                    && !labelFormats.TryGetValue((TextStyleScope.Named, name), out labelFormat))
                { context.Invalid("A list level references a missing label format in its document scope."); }
                UsesExplicitListTabs |= level.Layout.Tab is not null
                    && (showsEmptyListSuffix || level.Format != "none" || level.LabelKind != ListLabelKind.Legacy);
                definition.Levels[index] = level with { Font = font, FontAliases = default, LabelFormat = labelFormat };
            }
        }
        foreach (var definition in definitions.Values)
        { context.Part = definition.Part; Pattern(definition.DisplayName, ResolveLevels(definition, null, 0)); }
        context.Part = part;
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
        foreach (var level in levels)
        {
            characters = checked(characters + level.Prefix.Length + (long)level.Suffix.Length);
            if (level.LabelFormat is { } parts)
            { foreach (var part in parts) { characters = checked(characters + part.Text.Length + 2L); } }
        }
        AdmitScratch(checked(64 * 1024 + characters * 8));
        var compiled = new WordListLevel[9];
        for (var index = 0; index < compiled.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var level = levels[index];
            var text = level.LabelFormat is { } parts ? CustomText(parts, index, levels, level.LabelKind) : "";
            compiled[index] = new(level.Start, level.Format, text, level.Layout, level.Font, level.Prefix, level.Suffix, level.DisplayLevels)
            { LabelKind = level.LabelKind, PictureId = level.Picture is { } picture ? PictureId(picture) : null };
        }
        for (var index = 0; index < compiled.Length; index++)
        {
            var level = compiled[index];
            compiled[index] = WithLabel(level, level.CustomLabel ? level.Text : LegacyText(index, compiled, null));
        }
        var pattern = new WordListPattern(name, compiled);
        if (patterns.TryGetValue(pattern, out var existing)) { ResetScratch(); return existing; }
        foreach (var level in compiled)
        {
            if (WordLabelWarning(level.Text, checkLineFeed: true) is not { } warning) { continue; }
            context.Unsupported(warning);
            break;
        }
        Admit(8192 + characters * 4);
        pattern.Id = patterns.Count;
        patterns.Add(pattern, pattern);
        ResetScratch();
        return pattern;
    }

    private int PictureId(ListPictureBullet picture)
    {
        var key = (picture.Image.Part, picture.Width, picture.Height);
        if (pictureBullets?.TryGetValue(key, out var existing) == true) { return existing.Id; }
        Admit(1024);
        var bullets = pictureBullets ??= [];
        var id = bullets.Count;
        bullets.Add(key, (id, picture));
        (pictureImages ??= []).TryAdd(picture.Image.Relationship, picture.Image);
        return id;
    }

    public int CurrentTopLevelValue(int id)
        => instances[id - 1].Values[0] ?? throw new InvalidOperationException("The numbered paragraph has no assigned counter value.");

    public int HistoricalRestart(int liveId, int start, bool continues)
    {
        var current = instances[liveId - 1];
        Admit(4096);
        var starts = current.Starts.ToArray();
        starts[0] = start;
        var historical = AddInstance(current.Pattern, starts, [], new WordListLevel?[9]);
        if (continues) { HistoricalContinuation = historical; }
        return historical.Id;
    }

    public int BindUnusedOutline(WordListPattern pattern)
    {
        Admit(1024);
        return AddInstance(pattern, [], [], []).Id;
    }

    private WordNumberingInstance AddInstance(WordListPattern pattern, int[] starts, int?[] ancestors, WordListLevel?[] overrides)
    {
        var instance = new WordNumberingInstance(instances.Count + 1, pattern.Id, pattern, starts, ancestors, overrides);
        instances.Add(instance);
        return instance;
    }

    public WordListParagraph Numbering(WordListPattern pattern, IReadOnlyList<ListCounter> counters,
        bool bindUncountedAncestors, bool historicalItemRestart)
    {
        var level = counters.Count - 1;
        var counter = counters[level];
        var instance = counter.Domain.Current;
        var reusable = !historicalItemRestart && instance is not null && instance.Pattern.Equals(pattern);
        if (instance is not null)
        {
            for (var index = 0; index < level && reusable; index++)
            {
                if (index < instance.Ancestors.Count)
                {
                    reusable &= instance.Ancestors[index] == AncestorValue(index);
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
                if (AncestorValue(index) is { } value)
                { literalCharacters = checked(literalCharacters + LiteralLength(value, pattern.Levels[index].Format)); }
            }
            long characters = 0;
            foreach (var definition in pattern.Levels) { characters = checked(characters + definition.Text.Length); }
            long expandedCharacters = 0;
            foreach (var definition in pattern.Levels)
            {
                for (var index = 0; index + 1 < definition.Text.Length; index++)
                {
                    if (definition.Text[index] != '%' || definition.Text[index + 1] is < '1' or > '9') { continue; }
                    var ancestor = definition.Text[++index] - '1';
                    if (ancestor < level && AncestorValue(ancestor) is { } value)
                    { expandedCharacters = checked(expandedCharacters + LiteralLength(value, pattern.Levels[ancestor].Format)); }
                }
            }
            // Custom templates may repeat ancestors. Charge every expanded occurrence and
            // builder/copy overlap before materializing either symbols or override strings.
            AdmitScratch(checked(65536 + characters * 12 + literalCharacters * 8 + expandedCharacters * 8));
            var ancestors = new int?[level];
            var literals = new string?[level];
            for (var index = 0; index < level; index++)
            {
                ancestors[index] = AncestorValue(index);
                if (ancestors[index] is { } value)
                { literals[index] = Literal(value, pattern.Levels[index].Format, uncounted: !counters[index].HasNumber); }
            }
            var overrides = new WordListLevel?[9];
            string? labelWarning = null;
            for (var index = level; index < overrides.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var definition = pattern.Levels[index];
                if (level == 0 || !definition.CustomLabel && definition.Format is "bullet" or "none") { continue; }
                var value = definition.CustomLabel ? BindCustomText(definition.Text, literals) : LegacyText(index, pattern.Levels, literals);
                if (value != definition.Text)
                {
                    overrides[index] = WithLabel(definition, value) with { Start = index == level ? counter.Value : definition.Start };
                    // Binding inserts numerals and cannot introduce a line feed.
                    labelWarning ??= WordLabelWarning(value, checkLineFeed: false);
                }
            }
            if (labelWarning is not null) { context.Unsupported(labelWarning); }
            // Writer needs the complete level along with the start override in restored note stories.
            if (historicalItemRestart)
            { overrides[level] = (overrides[level] ?? pattern.Levels[level]) with { Start = counter.Value }; }
            long retainedText = 0;
            foreach (var definition in overrides) { retainedText = checked(retainedText + (definition?.Text.Length ?? 0)); }
            Admit(checked(4096 + retainedText * 4));
            var starts = pattern.Levels.Select(l => l.Start).ToArray();
            for (var index = 0; index < level; index++) { if (ancestors[index] is { } value) { starts[index] = value; } }
            if (counter.HasNumber) { starts[level] = counter.Value; }
            instance = AddInstance(pattern, starts, ancestors, overrides);
            counter.Domain.Current = instance;
            ResetScratch();
        }
        instance.Values[level] = counter.Value;
        for (var index = level + 1; index < 9; index++) { instance.Values[index] = null; }
        var effective = instance.Level(level);
        var layout = effective.Layout;
        if (allowsNumberingBreaks && CanBreakLabel(effective, level, counter.Value))
        { context.Unsupported("Word keeps numeric list labels together. The source allows this label to wrap and its editable numbering is retained."); }
        return new(instance.Id, level, layout) { VisibleLabel = effective.Text.Length != 0 };

        int? AncestorValue(int index)
        {
            var ancestor = counters[index];
            if (ancestor.HasNumber) { return ancestor.Value; }
            return bindUncountedAncestors ? pattern.Levels[index].Start - 1 : null;
        }
    }

    private static bool CanBreakLabel(WordListLevel level, int index, int counter)
    {
        var label = level.Text;
        if (label.Length == 0 || level.Format == "bullet") { return false; }
        if (label.Length == 2 && label[0] == '%' && label[1] == '1' + index)
        {
            return level.Format switch
            {
                "decimal" => counter is < 0 or > 9,
                "lowerLetter" or "upperLetter" => counter is < 1 or > 26,
                "lowerRoman" or "upperRoman" => counter is not (1 or 5 or 10 or 50 or 100 or 500 or 1000),
                _ => true
            };
        }
        return label.Length > 1 && !(label.Length == 2 && char.IsSurrogatePair(label, 0));
    }

    public WordListParagraph ApplyIndentTab(WordListParagraph list, WordParagraphFormat paragraph, bool relative)
    {
        var firstLine = paragraph.FirstLine ?? list.Layout.FirstLine;
        if (!UsesExplicitListTabs || list.NumberingId is null || list.Layout.Suffix != "tab"
            || firstLine >= 0) { return list; }

        var indent = paragraph.LeadingIndent(list, false, context);
        if (list.Layout.Tab == indent) { return list; }
        if (!tabAtListIndent && list.Layout.Tab is { } authored && authored > indent)
        {
            // Writer keeps the indent as a fallback if an ordinary stop already
            // lies between that indent and the additional list stop.
            var beforeIndent = false;
            if (paragraph.Tabs is { } stops)
            {
                foreach (var stop in stops)
                {
                    var position = stop.Position + (relative ? (long)indent : 0);
                    if (position >= indent && position < authored) { return list with { IndentTab = indent }; }
                    beforeIndent |= position > (long)indent + firstLine && position < indent;
                }
            }
            LaterListTabPart ??= context.Part ?? "content.xml";
            // Word can use an implicit indent stop for a body tab after the early stop.
            return beforeIndent ? list with { BodyTabMayUseSkippedIndent = true } : list;
        }
        return list with { IndentTab = indent };
    }

    private WordListLevel WithLabel(WordListLevel level, string text)
    {
        // An invisible list label contributes neither its separator nor its additional tab stop.
        if (!ShowsEmptyListSuffix && level.Format == "none" && text.Length == 0 && level.Layout.Suffix != "nothing")
        { return level with { Text = text, Layout = level.Layout with { Suffix = "nothing", Tab = null } }; }
        return text == level.Text ? level : level with { Text = text };
    }

    private static string? WordLabelWarning(string text, bool checkLineFeed)
    {
        // Word stores each numeric placeholder in one UTF-16 position before rendering its value.
        var positions = 0;
        var placeholders = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (checkLineFeed && text[index] == '\n')
            { return "Word can drop a line feed in a list label. The DOCX retains the complete pattern."; }
            if (text[index] == '%' && index + 1 < text.Length && text[index + 1] is >= '1' and <= '9')
            {
                if (++placeholders > 9)
                { return "Word can display numeric list label placeholders after the ninth as literal text. The DOCX retains the complete pattern."; }
                index++;
            }
            if (++positions > 31)
            { return "Word can truncate a list label pattern longer than 31 UTF-16 positions. The DOCX retains the complete pattern."; }
        }
        return null;
    }

    private string LegacyText(int index, IReadOnlyList<WordListLevel> levels, IReadOnlyList<string?>? literals)
    {
        var definition = levels[index];
        var text = new StringBuilder(definition.Prefix);
        if (definition.Format == "bullet") { return text.Append(definition.Suffix).ToString(); }
        if (definition.Format == "none") { return text.ToString(); }
        var emitted = false;
        for (var ancestor = Math.Max(0, index + 1 - definition.DisplayLevels); ancestor <= index; ancestor++)
        {
            if (levels[ancestor].Format is "none" or "bullet" || literals is not null && ancestor < literals.Count && literals[ancestor] is null) { continue; }
            if (emitted) { text.Append('.'); }
            text.Append('%').Append(ancestor + 1);
            emitted = true;
        }
        text.Append(definition.Suffix);
        return BindCustomText(text.ToString(), literals);
    }

    private string CustomText(ListLabelPart[] parts, int index, ListLevelSpec[] levels, ListLabelKind kind)
    {
        var text = new StringBuilder();
        var literal = new StringBuilder();
        if (kind == ListLabelKind.Inline && levels[index].Format == "none")
        {
            // The producer's disabled-counter path displays only the inferred outer affixes.
            foreach (var part in parts) { context.CancellationToken.ThrowIfCancellationRequested(); literal.Append(part.Text); }
            var value = literal.ToString(); literal.Clear();
            var first = value.IndexOf('%');
            while (first >= 0 && first < value.Length - 1 && value[first + 1] is not (>= '1' and <= '9'))
            { first = value.IndexOf('%', first + 1); }
            var last = first < 0 ? -1 : value.LastIndexOf('%');
            while (last > 0 && value[last - 1] is not (>= '0' and <= '9')) { last = value.LastIndexOf('%', last - 1); }
            if (last < first) { last = first; } else { last++; }
            if (first > 0) { literal.Append(value.AsSpan(0, first)); }
            if (last >= 0 && last < value.Length) { literal.Append(value.AsSpan(last)); }
            return LabelLiteral(literal.ToString());
        }
        var omitSeparator = false;
        foreach (var part in parts)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (part.Level == 0)
            {
                var start = 0;
                if (omitSeparator)
                {
                    start = part.Text.IndexOf('%');
                    if (start < 0) { continue; }
                    omitSeparator = false;
                }
                literal.Append(part.Text.AsSpan(start)); continue;
            }
            omitSeparator = false;
            var referenced = part.Level - 1;
            if (referenced > index)
            { if (kind == ListLabelKind.Inline) { literal.Append(part.Text); } continue; }
            if (levels[referenced].Format == "none")
            { omitSeparator = kind == ListLabelKind.Inline; continue; }
            if (levels[referenced].Format == "bullet")
            { context.Unsupported("A numeric label placeholder for a bullet level has no qualified mapping and is omitted."); continue; }
            text.Append(LabelLiteral(literal.ToString())); literal.Clear();
            text.Append('%').Append(part.Level);
        }
        if (omitSeparator) { context.Unsupported("A trailing suppressed inline label placeholder has no qualified producer meaning; it and its trailing separator are omitted."); }
        return text.Append(LabelLiteral(literal.ToString())).ToString();
    }

    // Bound ancestors become literal text, including adjacent literal percent signs. Validate
    // after binding so an authored '%' cannot accidentally turn a bound number into a placeholder.
    private string BindCustomText(string template, IReadOnlyList<string?>? literals)
    {
        var text = new StringBuilder();
        var literal = new StringBuilder();
        for (var index = 0; index < template.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (template[index] == '%' && index + 1 < template.Length && template[index + 1] is >= '1' and <= '9')
            {
                var level = template[++index] - '1';
                if (literals is not null && level < literals.Count) { literal.Append(literals[level]); }
                else
                {
                    text.Append(LabelLiteral(literal.ToString())); literal.Clear();
                    text.Append('%').Append(level + 1);
                }
            }
            else { literal.Append(template[index]); }
        }
        return text.Append(LabelLiteral(literal.ToString())).ToString();
    }

    public string LabelLiteral(string value)
    {
        for (var index = 0; index + 1 < value.Length; index++)
        {
            if (value[index] == '%' && char.IsAsciiDigit(value[index + 1]))
            { context.Unsupported("Literal percent-number label text has no native DOCX escape and is omitted."); return ""; }
        }
        return value;
    }

    private static long LiteralLength(int value, string format) => format switch
    {
        "lowerLetter" or "upperLetter" => value <= 0 ? 1 : (value - 1L) / 26 + 1,
        "lowerRoman" or "upperRoman" => value / 1000L + 16,
        _ => 16
    };

    private string Literal(int value, string format, bool uncounted)
    {
        if (format == "none" || format == "bullet") { return ""; }
        if (format == "decimal") { return value.ToString(CultureInfo.InvariantCulture); }
        if (value == 0)
        {
            if (!uncounted) { context.Unsupported("A zero ancestor counter has no alphabetic or Roman symbol; its prefix uses decimal zero."); }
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
