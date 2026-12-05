namespace Lokad.OdsOox;

internal sealed class DocumentHeadings(TextNumbering numbering, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    // Headings share document-wide counters, independently of ordinary list instances.
    // Selected styles change their formats; sparse outline levels do not inherit formats.
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<ListStyleDefinition, Format> formats = [];
    private readonly Format unformatted = new();
    private readonly ListCounterDomain domain = new();
    private readonly List<ListCounter> counters = [];

    public (int Level, WordListParagraph? Numbering) Read(XmlPart xml, TextStyleReference? reference, WordListParagraph? enclosing, OdtListStyleReader values)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var level = ReadLevel(xml, context);
        var restart = xml.Reader.GetAttribute("restart-numbering", OdfPackage.Text) is { } reset && values.Boolean(reset);
        var header = xml.Reader.GetAttribute("is-list-header", OdfPackage.Text) is { } unnumbered && values.Boolean(unnumbered);
        var start = xml.Reader.GetAttribute("start-value", OdfPackage.Text) is { } initial ? values.Integer(initial, 0, int.MaxValue) : (int?)null;
        if (enclosing is not null)
        {
            // The ordinary list reader applies item-local suppression/restarts before
            // passing its native numbering context; document heading counters stay put.
            return (level, enclosing);
        }
        if (header) { return (level, null); }
        var definition = reference is { Name.Length: > 0 } ? numbering.Find(reference) : numbering.Outline;
        var format = unformatted;
        if (definition is not null && !formats.TryGetValue(definition, out format))
        {
            context.Grow(memory, checked(((formats.Count + 1L) * 4096 + 65535) / 65536 * 65536));
            format = new();
            formats.Add(definition, format);
        }
        var levels = format.Levels ??= numbering.ResolveLevels(definition, null, 0);
        while (counters.Count <= level) { counters.Add(new(0, domain)); }
        if (!numbering.UseOldNumbering)
        {
            for (var ancestor = 0; ancestor < level; ancestor++)
            {
                if (counters[ancestor].HasNumber) { continue; }
                counters[ancestor].Value = levels[ancestor].Start;
                counters[ancestor].HasNumber = true;
            }
        }
        var counter = counters[level];
        if (restart)
        {
            // The pinned source renderer uses zero for an enabled restart without a value;
            // a start-value without the enabling flag does not restart the sequence.
            counter.Value = start ?? 0;
        }
        else if (!counter.HasNumber) { counter.Value = levels[level].Start; }
        else
        {
            if (counter.Value == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The heading counter exceeds the native DOCX integer bound."); }
            counter.Value++;
        }
        counter.HasNumber = true;
        for (var deeper = level + 1; deeper < counters.Count; deeper++) { counters[deeper].HasNumber = false; }
        var selected = levels[level];
        if (definition is null || selected.Format == "none" && selected.LabelFormat is null
            && selected.Layout.Left == 0 && selected.Layout.FirstLine == 0
            && (!numbering.ShowsEmptyListSuffix || selected.Layout.Suffix == "nothing")) { return (level, null); }
        var pattern = format.Pattern ??= numbering.Pattern(definition.DisplayName, levels);
        // Only the active prefix participates; deeper retained slots are reset and reused.
        var active = new List<ListCounter>(level + 1);
        for (var index = 0; index <= level; index++)
        {
            active.Add(counters[index]);
        }
        return (level, numbering.Numbering(pattern, active, bindUncountedAncestors: numbering.UseOldNumbering,
            historicalItemRestart: false));
    }

    public void Dispose() => memory.Dispose();

    public static int ReadLevel(XmlPart xml, ConversionContext context)
        => OdtListStyleReader.ReadInteger(xml.Reader.GetAttribute("outline-level", OdfPackage.Text) ?? "1", 1, 9, context) - 1;

    private sealed class Format
    {
        public ListLevelSpec[]? Levels { get; set; }
        public WordListPattern? Pattern { get; set; }
    }
}
