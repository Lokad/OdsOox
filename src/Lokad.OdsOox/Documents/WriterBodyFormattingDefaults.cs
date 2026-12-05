namespace Lokad.OdsOox;

internal static class WriterBodyFormattingDefaults
{
    internal const string BodyIndentSourceKey = "Text_20_body_20_indent";
    internal const string BodyIndentSourceName = "Text body indent";

    internal readonly record struct Style(string Id, string Name, string ParentId, WordParagraphFormat Format);

    private static readonly WordParagraphFormat Quotations = new()
    { Before = 0, After = 283, Left = 567, Right = 567, FirstLine = 0 };

    private static readonly WordParagraphFormat FirstLine = new() { Left = 0, FirstLine = 283 };
    private static readonly WordParagraphFormat LeadingIndent = new() { Left = 283, FirstLine = 0 };

    public static bool KeepsAbsoluteHangingTab(TextStyles styles, TextStyleDefinition? definition, WordStyleFormat format)
        => !styles.RelativeTabs
            && definition is { Key: { Scope: TextStyleScope.Named, Paragraph: true, Name: "Hanging_20_indent" },
                StylesDocument: true, DisplayName: "Hanging indent", Parent: WriterBodyTextStyle.SourceKey }
            && styles.LookupNamed(true, WriterBodyTextStyle.SourceKey) is { StylesDocument: true } owner
            && styles.WordName(owner) == WriterBodyTextStyle.NativeName
            && format is { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Left: 567, FirstLine: -283, Right: null or 0, Alignment: null or "left" or "start",
                    Direction: not ParagraphDirection.RightToLeft, Borders: null,
                    Tabs: [{ Alignment: "left", Leader: "none", Position: > 567 }] } }
            && ReferenceEquals(format.Paragraph.Tabs, definition.Patch.Paragraph.Tabs);

    public static IEnumerable<Style> Select(TextStyles styles, CancellationToken cancellationToken)
    {
        var overlaps = (Quote: false, FirstLine: false, BodyIndent: false);
        foreach (var existing in styles.Definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Observe(existing.Key.Name);
            Observe(styles.WordName(existing));
        }

        if (!overlaps.Quote && styles.LookupNamed(true, WriterBodyTextStyle.StandardName) is { StylesDocument: true } normal
            && styles.WordName(normal) == WriterBodyTextStyle.NormalName
            && OrdinaryDirection(styles.ParagraphFormat(normal)))
        { yield return new("WriterQuotations", "Quotations", normal.Id, Quotations); }

        if (styles.LookupNamed(true, WriterBodyTextStyle.SourceKey) is not
                { StylesDocument: true, Parent: WriterBodyTextStyle.StandardName } body
            || styles.WordName(body) != WriterBodyTextStyle.NativeName)
        { yield break; }
        var format = styles.ParagraphFormat(body);
        if (!OrdinaryDirection(format)) { yield break; }
        if (!overlaps.FirstLine)
        { yield return new("BodyTextFirstIndent", "Body Text First Indent", body.Id, FirstLine); }

        if (!overlaps.BodyIndent)
        { yield return new("BodyTextIndent", "Body Text Indent", body.Id, LeadingIndent); }

        void Observe(string name)
        {
            if (Matches(name, "Quotations") || Matches(name, "Block Quotation") || Matches(name, "Block Text"))
            { overlaps.Quote = true; }
            if (Matches(name, "First line indent") || Matches(name, "First_20_line_20_indent") || Matches(name, "Body Text First Indent"))
            { overlaps.FirstLine = true; }
            if (Matches(name, BodyIndentSourceName) || Matches(name, BodyIndentSourceKey) || Matches(name, "Body Text Indent"))
            { overlaps.BodyIndent = true; }
        }

        static bool Matches(string name, string role) => name.Equals(role, StringComparison.OrdinalIgnoreCase);
        static bool OrdinaryDirection(WordStyleFormat format)
            => format is { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Direction: not ParagraphDirection.RightToLeft, Borders: null } };
    }
}
