namespace Lokad.OdsOox;

internal enum NumberFormatKind { Number, Date, Time, ElapsedTime, Percentage, Currency, Text, Literal }
internal readonly record struct NumberStyleKey(StyleScope Scope, string Name);
internal readonly record struct NumberStyleReference(bool StylesDocument, string Name);
internal readonly record struct NumberFormatSpec(int Id, NumberFormatKind Kind, bool UsesMinguoEra);
internal readonly record struct NumberFormatPicture(string StandardCode, string? ExtendedCode);
internal readonly record struct NumberStyleDefinition(NumberFormatPicture Picture, NumberFormatKind Kind, bool UsesMinguoEra);

internal sealed class SpreadsheetNumberFormats : IDisposable
{
    // Excel's custom format capacity varies by language version.
    private const int MaxCustomFormats = 200;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly Dictionary<NumberStyleKey, NumberStyleDefinition> definitions = [];
    private readonly List<NumberFormatPicture> pictures = [];
    private readonly Dictionary<NumberFormatPicture, int> ids = [];
    private long strings;
    private int capacity;
    private bool frozen;
    public IReadOnlyList<NumberFormatPicture> Pictures => pictures;

    public SpreadsheetNumberFormats(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        // Includes the current bounded format compiler's tokens, text and string-builder overlap.
        reservation = context.Reserve(budget, 24 * 1024);
    }

    public void Add(NumberStyleKey key, NumberFormatPicture picture, NumberFormatKind kind, bool usesMinguoEra)
    {
        if (frozen) { context.Invalid("Number styles must precede the spreadsheet body."); }
        Admit(checked(key.Name.Length + PictureCharacters(picture)));
        if (!definitions.TryAdd(key, new(picture, kind, usesMinguoEra))) { context.Invalid("A number-style name is duplicated in its scope."); }
    }

    public void Freeze() => frozen = true;

    public NumberFormatSpec Resolve(NumberStyleReference reference)
    {
        var definition = Find(reference);
        return Intern(definition.Picture, definition.Kind, definition.UsesMinguoEra);
    }

    public void ValidateReference(NumberStyleReference reference) => _ = Find(reference);

    private NumberStyleDefinition Find(NumberStyleReference reference)
    {
        if (FindDefinition(reference) is { } definition) { return definition; }
        context.Invalid("A referenced number style is missing from its document scope.");
        return default;
    }

    public NumberStyleDefinition? FindDefinition(NumberStyleReference reference)
    {
        var key = new NumberStyleKey(reference.StylesDocument ? StyleScope.StylesAutomatic : StyleScope.ContentAutomatic, reference.Name);
        return definitions.TryGetValue(key, out var definition)
            || definitions.TryGetValue(key with { Scope = StyleScope.Named }, out definition) ? definition : null;
    }

    public NumberFormatSpec Intern(NumberFormatPicture picture, NumberFormatKind kind, bool usesMinguoEra)
    {
        if (picture == new NumberFormatPicture("General", null)) { return new(0, kind, usesMinguoEra); }
        if (!ids.TryGetValue(picture, out var id))
        {
            if (picture.StandardCode.Length > 255 || picture.ExtendedCode?.Length > 255)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "A number format exceeds the supported 255-character bound.");
            }
            if (pictures.Count >= MaxCustomFormats)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    $"The workbook exceeds the supported limit of {MaxCustomFormats} distinct custom number formats.");
            }
            Admit(PictureCharacters(picture));
            id = pictures.Count + 164;
            pictures.Add(picture);
            ids.Add(picture, id);
        }
        return new(id, kind, usesMinguoEra);
    }

    private void Admit(int characters)
    {
        strings = checked(strings + characters * 4L);
        var count = checked(definitions.Count + pictures.Count + 1);
        if (count > capacity) { capacity = Math.Max(8, checked(capacity * 2)); }
        context.Grow(reservation, checked(24 * 1024 + strings + capacity * 512L));
    }

    private static int PictureCharacters(NumberFormatPicture picture)
        => checked(picture.StandardCode.Length + (picture.ExtendedCode?.Length ?? 0));

    public void Dispose() => reservation.Dispose();
}
