namespace Lokad.OdsOox;

internal enum NumberFormatKind { Number, Date, Time, ElapsedTime, Percentage, Currency, Text, Literal }
internal readonly record struct NumberStyleKey(StyleScope Scope, string Name);
internal readonly record struct NumberStyleReference(bool StylesDocument, string Name);
internal readonly record struct NumberFormatSpec(int Id, NumberFormatKind Kind, bool UsesMinguoEra);

internal sealed class SpreadsheetNumberFormats : IDisposable
{
    // Excel's custom format capacity varies by language version.
    private const int MaxCustomFormats = 200;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly Dictionary<NumberStyleKey, (string Code, NumberFormatKind Kind, bool UsesMinguoEra)> definitions = [];
    private readonly List<string> codes = [];
    private readonly Dictionary<string, int> ids = new(StringComparer.Ordinal);
    private long strings;
    private int capacity;
    private bool frozen;
    public IReadOnlyList<string> Codes => codes;

    public SpreadsheetNumberFormats(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        // Includes the current bounded format compiler's tokens, text and string-builder overlap.
        reservation = context.Reserve(budget, 24 * 1024);
    }

    public void Add(NumberStyleKey key, string code, NumberFormatKind kind, bool usesMinguoEra)
    {
        if (frozen) { context.Invalid("Number styles must precede the spreadsheet body."); }
        Admit(checked(key.Name.Length + code.Length));
        if (!definitions.TryAdd(key, (code, kind, usesMinguoEra))) { context.Invalid("A number-style name is duplicated in its scope."); }
    }

    public void Freeze() => frozen = true;

    public NumberFormatSpec Resolve(NumberStyleReference reference)
    {
        var definition = Find(reference);
        return Intern(definition.Code, definition.Kind, definition.UsesMinguoEra);
    }

    public void ValidateReference(NumberStyleReference reference) => _ = Find(reference);

    private (string Code, NumberFormatKind Kind, bool UsesMinguoEra) Find(NumberStyleReference reference)
    {
        if (FindDefinition(reference) is { } definition) { return definition; }
        context.Invalid("A referenced number style is missing from its document scope.");
        return default;
    }

    public (string Code, NumberFormatKind Kind, bool UsesMinguoEra)? FindDefinition(NumberStyleReference reference)
    {
        var key = new NumberStyleKey(reference.StylesDocument ? StyleScope.StylesAutomatic : StyleScope.ContentAutomatic, reference.Name);
        return definitions.TryGetValue(key, out var definition)
            || definitions.TryGetValue(key with { Scope = StyleScope.Named }, out definition) ? definition : null;
    }

    public NumberFormatSpec Intern(string code, NumberFormatKind kind, bool usesMinguoEra)
    {
        if (code == "General") { return new(0, kind, usesMinguoEra); }
        if (!ids.TryGetValue(code, out var id))
        {
            if (code.Length > 255)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "A number format exceeds the supported 255-character bound.");
            }
            if (codes.Count >= MaxCustomFormats)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    $"The workbook exceeds the supported limit of {MaxCustomFormats} distinct custom number formats.");
            }
            Admit(code.Length);
            id = codes.Count + 164;
            codes.Add(code);
            ids.Add(code, id);
        }
        return new(id, kind, usesMinguoEra);
    }

    private void Admit(int characters)
    {
        strings = checked(strings + characters * 4L);
        var count = checked(definitions.Count + codes.Count + 1);
        if (count > capacity) { capacity = Math.Max(8, checked(capacity * 2)); }
        context.Grow(reservation, checked(24 * 1024 + strings + capacity * 512L));
    }

    public void Dispose() => reservation.Dispose();
}
