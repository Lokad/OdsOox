namespace Lokad.OdsOox;

internal enum NumberFormatKind { Number, Date, Time, ElapsedTime, Percentage, Currency, Text, Literal }
internal readonly record struct NumberStyleKey(StyleScope Scope, string Name);
internal readonly record struct NumberStyleReference(bool StylesDocument, string Name);
internal readonly record struct NumberFormatSpec(int Id, NumberFormatKind Kind, bool UsesMinguoEra);
internal readonly record struct NumberFormatPicture(string StandardCode, string? ExtendedCode);
internal readonly record struct NumberStyleDefinition(NumberFormatPicture Picture, NumberFormatKind Kind, bool UsesMinguoEra, NumberSignStyle? Sign);

internal sealed record NumberSignStyle(string Mask, string LocaleId, string? NonnegativeStyle, bool Red, string Part, string? VolatileDiagnostic,
    string? NegativeBody)
{
    public string? Composite { get; set; }
    public NumberSignStyle? VolatilePartner { get; set; }
    public bool IsVolatilePartner { get; set; }
    public bool RetainedInComposite { get; set; }
}

internal sealed class SpreadsheetNumberFormats : IDisposable
{
    public const string UnsupportedFormatProperty = "Conditional, colored or extended number-format properties are not implemented.";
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
    private bool hasSignMappingsOrVolatileStyles;
    private bool hasVolatilePartners;
    public IReadOnlyList<NumberFormatPicture> Pictures => pictures;

    public SpreadsheetNumberFormats(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        // Includes the current bounded format compiler's tokens, text and string-builder overlap.
        reservation = context.Reserve(budget, 24 * 1024);
    }

    public void Add(NumberStyleKey key, NumberFormatPicture picture, NumberFormatKind kind, bool usesMinguoEra, NumberSignStyle? sign)
    {
        if (frozen) { context.Invalid("Number styles must precede the spreadsheet body."); }
        Admit(checked(key.Name.Length + PictureCharacters(picture) + (sign?.Mask.Length ?? 0)
            + (sign?.NonnegativeStyle?.Length ?? 0) + (sign?.VolatileDiagnostic?.Length ?? 0) + (sign?.NegativeBody?.Length ?? 0)));
        if (!definitions.TryAdd(key, new(picture, kind, usesMinguoEra, sign))) { context.Invalid("A number-style name is duplicated in its scope."); }
        hasSignMappingsOrVolatileStyles |= sign?.NonnegativeStyle is not null || sign?.VolatileDiagnostic is not null;
    }

    public void Freeze()
    {
        frozen = true;
        if (!hasSignMappingsOrVolatileStyles) { return; }
        foreach (var definition in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definition.Sign is not { NonnegativeStyle: { } target } sign) { continue; }
            var reference = new NumberStyleReference(sign.Part == "styles.xml", target);
            if (FindDefinition(reference) is not { Sign: { NonnegativeStyle: null } nonnegative } partner
                || partner.Kind != definition.Kind || nonnegative.Mask != sign.Mask || nonnegative.LocaleId != sign.LocaleId) { continue; }
            var unit = definition.Kind == NumberFormatKind.Currency ? "[$$-409]" : "";
            var locale = unit.Length != 0 ? unit : $"[$-{sign.LocaleId}]";
            var body = definition.Kind == NumberFormatKind.Percentage ? sign.Mask + "%" : sign.Mask;
            var color = sign.Red ? "[RED]" : "";
            var composite = sign.NegativeBody is { } negativeBody ? $"{locale}{body};{color}\\({unit}{negativeBody}"
                : $"{locale}{body};{color}\\({unit}{body}\\)";
            if (composite.Length > 255) { continue; }
            Admit(composite.Length);
            sign.Composite = composite;
            if (nonnegative.VolatileDiagnostic is not null)
            {
                sign.VolatilePartner = nonnegative;
                nonnegative.IsVolatilePartner = true;
                hasVolatilePartners = true;
            }
        }
        foreach (var definition in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definition.Sign is not { Composite: null } sign) { continue; }
            if (!sign.IsVolatilePartner && sign.VolatileDiagnostic is { } diagnostic) { Report(sign, diagnostic); }
            if (sign.NonnegativeStyle is null) { continue; }
            if (sign.Red) { Report(sign, UnsupportedFormatProperty); }
            Report(sign, UnsupportedFormatProperty);
        }
    }

    public NumberFormatSpec Resolve(NumberStyleReference reference)
    {
        var definition = Find(reference);
        if (definition.Sign is not { Composite: { } code } sign)
        { return Intern(definition.Picture, definition.Kind, definition.UsesMinguoEra); }
        var format = Intern(new(code, null), definition.Kind, definition.UsesMinguoEra);
        if (sign.VolatilePartner is { } partner) { partner.RetainedInComposite = true; }
        return format;
    }

    public void ValidateReference(NumberStyleReference reference) => _ = Find(reference);

    // A compatible definition pair can remain unused. Wait for streamed cells and other native styles to bind the composite.
    public void ReportUnusedVolatilePartners()
    {
        if (!hasVolatilePartners) { return; }
        foreach (var definition in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definition.Sign is { IsVolatilePartner: true, RetainedInComposite: false, VolatileDiagnostic: { } diagnostic } sign)
            { Report(sign, diagnostic); }
        }
    }

    private void Report(NumberSignStyle sign, string diagnostic)
    {
        var location = (context.Part, context.Sheet, context.Cell);
        (context.Part, context.Sheet, context.Cell) = (sign.Part, null, null);
        try { context.Unsupported(diagnostic); }
        finally { (context.Part, context.Sheet, context.Cell) = location; }
    }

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
