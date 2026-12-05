namespace Lokad.OdsOox;

internal sealed record WriterHeadingDefaults(string Parent, string Next, WordListPattern Outline, int NumberingId)
{
    public const int LevelCount = 9;
    public static string HeadingName(int level) => "heading " + (char)('1' + level);
    public static string HeadingId(int level) => "Heading" + (char)('1' + level);

    public static WriterHeadingDefaults? TryBind(TextStyles styles, TextNumbering numbering)
    {
        if (styles.LookupNamed(true, "Heading") is not { StylesDocument: true, Parent: WriterBodyTextStyle.StandardName } heading
            || styles.WordName(heading) != "Heading"
            || styles.NextParagraphStyle(heading) is not { StylesDocument: true } next
            || styles.WordName(next) != WriterBodyTextStyle.NativeName
            || numbering.Outline is not { DisplayName: "Outline" }
            || numbering.Instances.Count != 0 || numbering.Patterns.Count != 1
            || numbering.Patterns.Single() is not { Name: "Outline" } outline
            || !outline.Levels.All(IsUnnumbered)
            || styles.Definitions.Any(definition => IsBuiltIn(definition.Key.Name) || IsBuiltIn(styles.WordName(definition))))
        { return null; }

        return new(heading.Id, next.Id, outline, numbering.BindUnusedOutline(outline));

        static bool IsUnnumbered(WordListLevel level)
            => level is { Format: "none", Text: "", Start: 1, PictureId: null,
                Layout: { Left: 0, FirstLine: 0, Tab: null, Suffix: "nothing", Alignment: "left" } };

        static bool IsBuiltIn(string name)
            => name.Equals("Title", StringComparison.OrdinalIgnoreCase) || name.Equals("Subtitle", StringComparison.OrdinalIgnoreCase)
                || name.Length == 9 && name[^1] is >= '1' and <= '9' && name.StartsWith("Heading ", StringComparison.OrdinalIgnoreCase)
                || name.Length == 8 && name[^1] is >= '1' and <= '9' && name.StartsWith("Heading", StringComparison.OrdinalIgnoreCase);
    }
}
