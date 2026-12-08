using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct DefinedFormula(string Name, int? Sheet, string Expression);

internal sealed partial class SpreadsheetFormulas(SheetNames sheets, SpreadsheetFilters filters, LookupRangeNames lookupNames,
    bool calcProducer, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly OpenFormula compiler = new(sheets, filters, lookupNames, calcProducer, context);
    private readonly List<DefinedFormula> definitions = [];
    private readonly Dictionary<(int? Sheet, string Name), AuthoredName> names = [];
    private Dictionary<int, ValidationListRange>? relativeNameRanges;
    private Dictionary<int, PendingNameAlias>? nameAliases;
    private readonly HashSet<string> bases = new(StringComparer.OrdinalIgnoreCase);
    private IMemoryReservation? reservation;
    private long strings;
    private bool earlyCalendar;
    private bool validationValues;
    public IReadOnlyList<DefinedFormula> Definitions => definitions;
    public IEnumerable<WorkbookRangeAlias> WorkbookRangeAliases => lookupNames.WorkbookRanges;
    public bool HasName(int sheet, string name) => names.ContainsKey((sheet, name.ToUpperInvariant()));

    public string? ValidationSelfReference(string basis) => compiler.ValidationSelfReference(basis);
    public string BindProjectedListSelector(string template, Func<int, string> resolve) => compiler.BindProjectedListSelector(template, resolve);
    public bool HasCells { get; private set; }
    public bool DateCalendarSupported => compiler.DateCalendarSupported;
    public bool Date1904 { get; private set; }
    public bool NeedsUnicodeTextPositions => compiler.NeedsUnicodeTextPositions;
    public bool UsesR1C1StringReferences => compiler.StringReferences == StringReferenceSyntax.ExcelR1C1;
    public bool UsesNumberCodePoints { get; private set; }
    public WorksheetFormulaFeatures WorksheetFeatures { get; private set; }

    public void SetStringReferenceSyntax(StringReferenceSyntax syntax) => compiler.StringReferences = syntax;

    public async Task ReadCalculationSettingsAsync(XmlPart xml)
    {
        const string table = OdfPackage.Table;
        ConfigureNullYear();
        var regular = Flag("use-regular-expressions") ?? true;
        var wildcards = Flag("use-wildcards") ?? false;
        var sensitive = Flag("case-sensitive"); var displayed = Flag("precision-as-shown"); var whole = Flag("search-criteria-must-apply-to-whole-cell");
        _ = Flag("automatic-find-labels"); // Quoted label syntax is excluded independently by the formula grammar.
        if (regular && wildcards) { context.Invalid("Regular-expression and wildcard calculation modes are mutually exclusive."); }
        compiler.MatchingSyntax = wildcards ? FormulaMatchSyntax.Wildcard : regular ? FormulaMatchSyntax.RegularExpression : FormulaMatchSyntax.Literal;
        compiler.CaseSensitive = sensitive;
        if (displayed == true) { Unmapped("Calculation using displayed precision has no qualified mapping; full stored precision remains and matching formulas are omitted."); }
        compiler.PartialCellMatching = whole == false;
        if (compiler.PartialCellMatching)
        { context.Unsupported("XLSX cannot retain the workbook partial-cell matching setting. Only qualified partial-cell criteria remain editable."); }
        if (!xml.CheckAttributes((table, "null-year"), (table, "use-regular-expressions"), (table, "use-wildcards"),
            (table, "case-sensitive"), (table, "precision-as-shown"), (table, "search-criteria-must-apply-to-whole-cell"), (table, "automatic-find-labels")))
        { compiler.MatchingEnabled = false; }
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth; var date = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(table, "null-date"))
            {
                if (date) { context.Invalid("The calculation epoch is duplicated."); }
                date = true;
                var source = xml.Reader.GetAttribute("date-value", table);
                if (source is not null)
                {
                    var epoch = source.AsSpan().Trim(" \t\r\n");
                    if (!epoch.SequenceEqual("1899-12-30"))
                    {
                        compiler.DateCalendarSupported = false;
                        if (filters.CanPreserveDate1904 && epoch.SequenceEqual("1904-01-01"))
                        {
                            Date1904 = true;
                            compiler.MatchingEnabled = false;
                        }
                        else
                        {
                            Unmapped("This calculation epoch has no date-system-aware mapping; dependent date and matching formulas are omitted.");
                        }
                    }
                }
                if (xml.Reader.GetAttribute("value-type", table) is { } type && type != "date") { context.Invalid("The calculation epoch must have date type."); }
                if (!xml.CheckAttributes((table, "date-value"), (table, "value-type")))
                { compiler.DateCalendarSupported = false; compiler.MatchingEnabled = false; }
                if (!xml.Reader.IsEmptyElement)
                {
                    var epochDepth = xml.Reader.Depth;
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == epochDepth) { break; }
                        if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA)
                        { context.Invalid("A calculation epoch must be empty."); }
                    }
                }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { xml.Unsupported("This calculation property group has no qualified mapping; dependent matching formulas are omitted."); compiler.MatchingEnabled = false; await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in calculation settings."); }
        }

        void ConfigureNullYear()
        {
            var raw = xml.Reader.GetAttribute("null-year", table);
            if (raw is null) { return; }
            var value = raw.AsSpan().Trim(" \t\r\n");
            if (value.StartsWith("+")) { value = value[1..]; }
            if (value.IsEmpty || value.IndexOfAnyExceptInRange('0', '9') >= 0 || value.IndexOfAnyExcept('0') < 0)
            { context.Invalid("The calculation null year must be a positive integer."); }
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year <= 9999) { compiler.NullYear = year; }
            else
            {
                compiler.DateCalendarSupported = false;
                Unmapped("The calculation null year exceeds the qualified DATE window; dependent date and matching formulas are omitted.");
            }
        }
        bool? Flag(string name)
        {
            if (xml.Reader.GetAttribute(name, table) is not { } text) { return null; }
            if (!OdfLexical.TryBoolean(text.AsSpan().Trim(" \t\r\n"), out var value)) { context.Invalid("A calculation settings flag is invalid: " + name + "."); }
            return value;
        }
        void Unmapped(string message) { compiler.MatchingEnabled = false; context.Unsupported(message); }
    }

    public CompiledValidationFormula? CompileValidationFormula(string source, string basis, ValidationFormulaKind kind,
        Func<string?, string, string?> resolveName, Func<string, string>? defineOffsetGeometry = null)
    {
        if (!TryValidationBase(basis, out _)) { return null; }
        var expression = compiler.TranslateValidationFormula(source, basis, kind, resolveName, defineOffsetGeometry);
        if (expression is not null && compiler.RelativeBaseSheet is { } sheet) { RequireBase(sheet); }
        return expression;
    }

    public string? CompileInlineValidationFormula(string source)
    {
        Admit();
        return compiler.Translate(source, OpenFormula.Namespace, 0, false, null, matrix: null)?.Expression;
    }

    public OpenFormula.LocalValidationOffset? ReadLocalValidationOffset(string source, string? basis,
        out OpenFormula.LocalValidationBase? origin)
    {
        Admit();
        var offset = compiler.ReadLocalValidationOffset(source, basis, out origin);
        if (origin is { } location) { RequireBase(location.Sheet); }
        return offset;
    }

    public bool BindSortedValidationCell(string name, string? sheet, out bool worksheetLocal)
        => lookupNames.BindSortedValidationCell(name, sheet, out worksheetLocal);

    public bool IsUnshadowedFixedValidationVector(string name, string? caller)
        => lookupNames.IsUnshadowedFixedValidationVector(name, caller);

    public NamedValidationRange? FixedValidationRange(string name, string? sheet, int workbookAliasDepth,
        bool allowForeignVector)
        => lookupNames.FixedValidationRange(name, sheet, workbookAliasDepth, allowForeignVector);

    public string? ValidationSourceSheet(string name) => lookupNames.CanonicalWorksheetName(name);

    public bool IsValidationReferenceName(string name, string? basis)
        => OpenFormula.IsName(name) || lookupNames.HasCalcName(name, basis is null ? null : OpenFormula.ReadNameAliasBasis(basis));

    public void UseFixedValidationAlias(NamedValidationRange rectangle)
        => lookupNames.UseFixedValidationAlias(rectangle);

    public bool TryValidationBase(string? source, out string? sheet)
    {
        Admit();
        if (!compiler.TryValidationBase(source, out sheet)) { return false; }
        if (sheet is not null) { RequireBase(sheet); }
        return true;
    }

    private void RequireBase(string sheet)
    {
        if (bases.Contains(sheet)) { return; }
        strings = checked(strings + sheet.Length * 4L + 256); Admit(); bases.Add(sheet);
    }

    public CellFormula? ReadCell(XmlPart xml, string? source, MatrixExtent? matrix)
    {
        if (source is null) { return null; }
        Admit();
        if (Translate(xml, source, matrix) is not { } parsed) { return null; }
        if (earlyCalendar) { CalendarConflict(); }
        HasCells = true;
        UsesNumberCodePoints |= parsed.UsesNumberCodePoints;
        WorksheetFeatures |= parsed.WorksheetFeatures;
        return parsed with { Matrix = matrix };
    }

    public void RecordCalendar(string canonical)
    {
        if (string.CompareOrdinal(canonical, "1900-03-01") >= 0) { return; }
        if (HasCells || validationValues) { CalendarConflict(); }
        earlyCalendar = true;
    }

    public void UseValidationValues()
    {
        if (earlyCalendar) { CalendarConflict(); }
        validationValues = true;
    }

    public void AddDatabaseRange(string name, string expression)
    {
        if (!OpenFormula.IsName(name))
        { context.Unsupported("The database-range name has no native defined-name mapping; its name is omitted."); return; }
        strings = checked(strings + (name.Length + (long)expression.Length) * 4);
        Admit();
        if (!names.TryAdd((null, name.ToUpperInvariant()), new(names.Count, definitions.Count)))
        { context.Unsupported("A database-range name collides with a native defined name; the database alias is omitted."); return; }
        definitions.Add(new(name, null, expression));
    }

    private void CalendarConflict() => context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent,
        "Cell formulas or validation criteria together with pre-March-1900 calendar values require date-system-aware dependency translation, which is not implemented.");

    public async Task ReadNamesAsync(XmlPart xml, int? sheet)
    {
        const string table = OdfPackage.Table;
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.Depth == depth + 1
                && (xml.Is(table, "named-expression") || xml.Is(table, "named-range")))
            {
                Admit();
                var name = xml.Reader.GetAttribute("name", table);
                if (string.IsNullOrEmpty(name)) { context.Invalid("A named expression/range requires a name."); }
                strings = checked(strings + name.Length * 4L);
                Admit();
                var key = (sheet, name.ToUpperInvariant());
                var order = names.Count;
                if (!names.TryAdd(key, new(order, null))) { context.Invalid("A named expression/range is duplicated in its scope."); }
                var range = xml.Is(table, "named-range");
                var expression = xml.Reader.GetAttribute(range ? "cell-range-address" : "expression", table);
                if (string.IsNullOrEmpty(expression)) { context.Invalid("A named expression/range requires an expression/address."); }
                CellFormula? formula = null;
                var referenceSelector = !range && lookupNames.IsReferenceSelector(name, context.Sheet);
                using var positionMemory = referenceSelector ? context.Reserve(budget, 0) : null;
                var baseAddress = xml.Reader.GetAttribute("base-cell-address", table);
                if (referenceSelector && baseAddress is null && (context.Sheet ?? lookupNames.FirstWorksheet) is { } implicitSheet)
                { baseAddress = "$" + OpenFormula.QuoteSheet(implicitSheet) + ".$A$1"; }
                if (!lookupNames.AcceptsDeclaredName(name)) { context.Unsupported("A defined name cannot retain its identity in the supported XLSX name profile."); }
                else if (range)
                {
                    if (expression.Length > 8192)
                    {
                        context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A named range exceeds the XLSX formula-length bound.");
                    }
                    formula = compiler.Translate("of:=[" + expression + "]", OpenFormula.Namespace, 3, true, baseAddress, matrix: null);
                }
                else
                {
                    var (uri, start) = OpenFormula.NamedFormulaHeader(expression, xml.Reader, context.CancellationToken);
                    formula = positionMemory is not null
                        ? compiler.TranslateNamedReferenceSelector(name, expression, uri, start, baseAddress, positionMemory)
                        : compiler.Translate(expression, uri, start, definition: true, baseAddress, matrix: null);
                }
                xml.CheckAttributes((table, "name"), (table, range ? "cell-range-address" : "expression"), (table, "base-cell-address"));
                if (formula is { } compiled && RetainOffsetReferences(compiler.DefinedOffsetAnchors ?? [],
                    compiler.DefinedOffsetRanges ?? [], compiler.NamedSelectorBindings ?? [], baseAddress, sheet, order, referenceSelector))
                {
                    UsesNumberCodePoints |= compiled.UsesNumberCodePoints;
                    WorksheetFeatures |= compiled.WorksheetFeatures;
                    if (compiler.RelativeBaseSheet is { } basis) { RequireBase(basis); }
                    strings = checked(strings + compiled.Expression.Length * 4L);
                    var relativeRange = compiler.RelativeDefinitionRange;
                    var nameAlias = compiler.SimpleDefinitionAlias;
                    if (relativeRange is { } callerRange)
                    {
                        strings = checked(strings + 128 + (callerRange.Sheet?.Length ?? 0) * 4L);
                    }
                    if (nameAlias is { } alias)
                    { strings = checked(strings + 160 + (alias.Name.Length + (long)(alias.Sheet?.Length ?? 0) + (baseAddress?.Length ?? 0)) * 4); }
                    Admit();
                    if (relativeRange is { } rangeToRetain) { (relativeNameRanges ??= []).Add(definitions.Count, rangeToRetain); }
                    if (nameAlias is { } aliasToRetain) { (nameAliases ??= []).Add(definitions.Count, new(aliasToRetain, baseAddress, order)); }
                    names[key] = new(order, definitions.Count);
                    definitions.Add(new(name, sheet, compiled.Expression));
                }
                await RequireEmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("This defined-name feature has no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in named expressions."); }
        }
    }

    public void Complete()
    {
        foreach (var basis in bases)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!sheets.ContainsSheet(basis))
            { context.Invalid("A formula or validation uses a base worksheet that does not exist: " + basis + "."); }
        }
    }

    private CellFormula? Translate(XmlPart xml, string source, MatrixExtent? matrix)
    {
        var colon = source.IndexOf(':');
        return compiler.Translate(source, colon <= 0 ? null : xml.Reader.LookupNamespace(source[..colon]), colon + 1, false, null, matrix);
    }

    private async Task RequireEmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element || xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                context.Invalid("A named expression/range cannot have child content.");
            }
        }
    }

    private void Admit()
    {
        // Lazily owned parser scratch covers bounded tokens/frames, growth overlap and output.
        // Retained definitions and both identity/output tables remain charged through finalization.
        var required = checked(2 * 1024 * 1024L + strings + (names.Count + 1) * 512L);
        var bytes = checked((required + 65535) / 65536 * 65536);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
    }

    public void Dispose() => reservation?.Dispose();
}
