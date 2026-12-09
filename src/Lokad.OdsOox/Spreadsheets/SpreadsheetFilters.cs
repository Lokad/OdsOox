using System.Xml;

namespace Lokad.OdsOox;

internal sealed class SpreadsheetFilters(bool calcProducer, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Office = OdfPackage.Office;
    private const string Table = OdfPackage.Table;
    private const string Drawing = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const int MaxRows = 1_048_576;
    private readonly List<(FilterArea Area, string? Name)> ranges = [];
    private readonly Dictionary<string, SheetFilter> filters = new(StringComparer.Ordinal);
    private readonly HashSet<string> names = new(StringComparer.Ordinal);
    private readonly HashSet<string> targets = new(StringComparer.Ordinal);
    private readonly HashSet<string> matched = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<HiddenRows>> hiddenRows = new(StringComparer.OrdinalIgnoreCase);
    private enum DateValidationUse : byte { Unused, PossibleSingleton, Singleton, Other }

    private Dictionary<string, DateValidationUse>? dateValidationCellReferences;
    private int dateValidationNamesNeeded;
    private IMemoryReservation? dateValidationNamesReservation;
    private IMemoryReservation? retained;
    private long characters;
    private long criteria;
    private long hiddenSpans;
    private bool dateValidationScanComplete;
    public bool MayUseContentFontFaces { get; private set; }
    public bool CanPreserveDate1904 { get; private set; }

    public bool IsUnusedDateValidation(string name)
        => dateValidationScanComplete && dateValidationCellReferences?.TryGetValue(name, out var use) == true
            && use is DateValidationUse.Unused or DateValidationUse.PossibleSingleton;

    public bool IsSingletonDateValidation(string name)
        => dateValidationScanComplete && dateValidationCellReferences?.TryGetValue(name, out var use) == true
            && use == DateValidationUse.Singleton;

    public async Task ReadAsync(OdfPackage package, LookupRangeNames lookupNames, SheetNames sheets,
        ShapeTabIntervals tabIntervals, ShapeUnderlinePlan underlines, ShapeDecorations decorations, NoteStartMarkers noteMarkers)
    {
        context.Part = "content.xml";
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var tabIntervalsDone = false;
        var underlinesDone = false;
        var decorationsDone = false;
        var noteMarkersDone = false;
        var temporalRules = false;
        var temporalNamesDone = false;
        var date1904Done = package.HasUnreadCharts;
        var dateValidationDeclarationsSeen = false;
        var readingDateValidationDeclarations = false;
        xml.ObserveElementsUntil(reader =>
        {
            if (!decorationsDone) { decorationsDone = decorations.Observe(reader); }
            if (!noteMarkersDone) { noteMarkersDone = noteMarkers.Observe(reader); }
            if (!tabIntervalsDone) { tabIntervalsDone = tabIntervals.Observe(reader); }
            if (!underlinesDone)
            {
                underlinesDone = underlines.Observe(reader);
                if (underlines.WaitingForFrameText) { xml.ObserveNextText(underlines.RecordFrameText); }
            }
            if (!temporalNamesDone) { temporalNamesDone = ObserveTemporalNames(reader, sheets, ref temporalRules); }
            if (!date1904Done)
            {
                date1904Done = ObserveDate1904(reader);
                if (calcProducer && CanPreserveDate1904) { ObserveDateValidationUse(reader, readingDateValidationDeclarations); }
            }
            return (MayUseContentFontFaces || ObserveFontFaceUse(reader)) && tabIntervalsDone && underlinesDone
                && decorationsDone && noteMarkersDone && temporalNamesDone && date1904Done;
        });
        var collections = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType != XmlNodeType.Element) { continue; }
            if (r.Depth == 0)
            {
                if (!xml.Is(Office, "document-content")) { context.Invalid("The OpenDocument XML root is invalid."); }
                OdfPackage.CheckVersion(r.GetAttribute("version", Office), context);
            }
            else if (r.Depth == 1 && xml.Is(Office, "body") || r.Depth == 2 && xml.Is(Office, "spreadsheet")) { }
            else if (r.Depth == 3 && xml.Is(Table, "table")) { await ReadSheetPlanAsync(xml, lookupNames).ConfigureAwait(false); }
            else if (r.Depth == 3 && xml.Is(Table, "named-expressions")) { await lookupNames.ReadAsync(xml, null).ConfigureAwait(false); }
            else if (calcProducer && CanPreserveDate1904 && !dateValidationDeclarationsSeen
                && r.Depth == 3 && xml.Is(Table, "content-validations"))
            {
                dateValidationDeclarationsSeen = true;
                readingDateValidationDeclarations = true;
                await xml.SkipElementAsync().ConfigureAwait(false);
                readingDateValidationDeclarations = false;
            }
            else if (r.Depth == 3 && xml.Is(Table, "database-ranges"))
            {
                if (++collections != 1) { context.Invalid("The database-range collection is duplicated."); }
                await ReadRangesAsync(xml).ConfigureAwait(false);
            }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }
        underlines.CompleteContentPlan();
        decorations.CompleteFrame();
        // Authored workbook names take precedence over database-range aliases.
        foreach (var (area, name) in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (name is not null) { lookupNames.RecordDatabaseRange(name, area); }
        }
        lookupNames.ResolveDependencies();
        RetainAmbiguousRows();
        // A still-viable 1904 plan keeps the element observer active through EOF.
        dateValidationScanComplete = calcProducer && CanPreserveDate1904 && !date1904Done;
        if (!dateValidationScanComplete || dateValidationNamesNeeded == 0) { ReleaseDateValidationNames(); }
        context.Sheet = null;
    }

    public void ReleaseDateValidationNames()
    {
        dateValidationCellReferences = null;
        dateValidationNamesNeeded = 0;
        dateValidationNamesReservation?.Dispose();
        dateValidationNamesReservation = null;
    }

    private void ObserveDateValidationUse(XmlReader reader, bool inDeclarations)
    {
        if (reader.NamespaceURI != Table) { return; }
        if (inDeclarations && reader.Depth == 4 && reader.LocalName == "content-validation"
            && reader.GetAttribute("condition", Table) is { } condition
            && condition.Contains("cell-content-is-date()", StringComparison.Ordinal)
            && reader.GetAttribute("name", Table) is { } name && dateValidationCellReferences?.ContainsKey(name) != true)
        {
            var bytes = checked((dateValidationNamesReservation?.Bytes ?? 256) + 128 + name.Length * 2L);
            if (dateValidationNamesReservation is null) { dateValidationNamesReservation = context.Reserve(budget, bytes); }
            else { context.Grow(dateValidationNamesReservation, bytes); }
            // The interval parser checks the blank policy and relative geometry after this usage scan.
            var possibleSingleton = (condition.Contains("cell-content-is-between", StringComparison.Ordinal)
                || reader.GetAttribute("allow-empty-cell", Table)?.Trim() is "false" or "0"
                    && condition.Contains("cell-content-is-not-between", StringComparison.Ordinal))
                && condition.Contains("[.", StringComparison.Ordinal) && condition.Contains("[$", StringComparison.Ordinal);
            var use = possibleSingleton ? DateValidationUse.PossibleSingleton : DateValidationUse.Unused;
            (dateValidationCellReferences ??= new(StringComparer.Ordinal)).Add(name, use);
            dateValidationNamesNeeded++;
        }
        else if (dateValidationCellReferences is { Count: > 0 } names
            && reader.LocalName is "table-cell" or "covered-table-cell"
            && reader.GetAttribute("content-validation-name", Table) is { } used
            && names.TryGetValue(used, out var use) && use != DateValidationUse.Other)
        {
            if (use == DateValidationUse.PossibleSingleton && reader.LocalName == "table-cell"
                && reader.GetAttribute("number-columns-repeated", Table) is null)
            { names[used] = DateValidationUse.Singleton; }
            else
            {
                names[used] = DateValidationUse.Other;
                dateValidationNamesNeeded--;
            }
        }
    }

    private bool ObserveDate1904(XmlReader reader)
    {
        if (!CanPreserveDate1904)
        {
            if (reader.NamespaceURI != Table) { return false; }
            if (reader.Depth == 4 && reader.LocalName == "null-date"
                && reader.GetAttribute("date-value", Table).AsSpan().Trim(" \t\r\n").SequenceEqual("1904-01-01"))
            { CanPreserveDate1904 = true; }
            return reader.Depth == 3 && reader.LocalName == "table";
        }
        // Charts have their own date-axis behavior. Dates before the first
        // native 1904 day retain the existing conversion and diagnostics.
        if (reader is { LocalName: "chart", NamespaceURI: "urn:oasis:names:tc:opendocument:xmlns:chart:1.0" }
            || reader.NamespaceURI == Table && reader.LocalName is "table-cell" or "covered-table-cell"
                && reader.GetAttribute("date-value", Office) is { } date
                && date.AsSpan().Trim().CompareTo("1904-01-01", StringComparison.Ordinal) < 0)
        {
            CanPreserveDate1904 = false;
            return true;
        }
        return false;
    }

    private bool ObserveTemporalNames(XmlReader reader, SheetNames sheets, ref bool temporalRules)
    {
        const string xlink = "http://www.w3.org/1999/xlink";
        if (reader.NamespaceURI == Table)
        {
            switch (reader.LocalName)
            {
                case "table" when reader.Depth == 3:
                    // The reader requires the validation collection before the first sheet.
                    return !temporalRules;
                case "content-validation":
                    var condition = reader.GetAttribute("condition", Table);
                    temporalRules |= condition is not null && condition.Contains("cell-content()", StringComparison.Ordinal)
                        && condition.Contains("[.", StringComparison.Ordinal) && condition.Contains('$')
                        && (condition.Contains("cell-content-is-date()", StringComparison.Ordinal)
                            || condition.Contains("cell-content-is-time()", StringComparison.Ordinal));
                    temporalRules |= SpreadsheetValidations.IsDirectTypedListCondition(condition)
                        && reader.GetAttribute("display-list", Table).AsSpan().Trim().SequenceEqual("no")
                        && reader.GetAttribute("allow-empty-cell", Table).AsSpan().Trim() is not ("false" or "0");
                    Record(condition);
                    Record(reader.GetAttribute("base-cell-address", Table));
                    break;
                case "named-range":
                case "named-expression":
                    Record(reader.GetAttribute(reader.LocalName == "named-range" ? "cell-range-address" : "expression", Table));
                    Record(reader.GetAttribute("base-cell-address", Table));
                    break;
                case "table-cell" or "covered-table-cell" when temporalRules:
                    Record(reader.GetAttribute("formula", Table));
                    break;
            }
        }
        else if (temporalRules && reader.NamespaceURI == OdfPackage.Text && reader.LocalName == "a"
            && reader.GetAttribute("href", xlink) is { Length: > 1 } href && href[0] == '#')
        {
            if (href.Contains('%'))
            {
                using var scratch = context.Reserve(budget, checked(64 + href.Length * 4L));
                Record(OdfHyperlinkTarget.DecodeFragment(href));
            }
            else { Record(href.AsSpan(1)); }
        }
        return false;

        void Record(ReadOnlySpan<char> text)
        {
            // Reserve possible identities even in omitted expressions. The actual
            // parser still owns interpretation and diagnostics in the writing pass.
            const string prefix = SpreadsheetValidations.TemporalSheetPrefix;
            while (!text.IsEmpty)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var position = text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (position < 0) { return; }
                text = text[position..];
                var end = prefix.Length;
                // Auxiliary suffixes are at most ten decimal digits. A longer run
                // cannot equal any generated worksheet name.
                while (end < text.Length && end < prefix.Length + 11 && char.IsAsciiDigit(text[end])) { end++; }
                if (end < prefix.Length + 11) { sheets.Reference(text[..end].ToString()); }
                text = text[end..];
            }
        }
    }

    private bool ObserveFontFaceUse(XmlReader reader)
    {
        const string style = OdsStyleReader.Style;
        switch (reader.NamespaceURI)
        {
            case Drawing when reader.LocalName is "object" or "object-ole" or "applet" or "plugin" or "floating-frame":
                break;
            case style when reader.LocalName is "text-properties" or "list-level-properties":
                // Observe the attribute name without materializing the alias.
                if (!reader.MoveToAttribute("font-name", style) && !reader.MoveToAttribute("font-name-asian", style)
                    && !reader.MoveToAttribute("font-name-complex", style))
                { return false; }
                reader.MoveToElement();
                break;
            default:
                return false;
        }
        MayUseContentFontFaces = true;
        return true;
    }

    private async Task ReadSheetPlanAsync(XmlPart xml, LookupRangeNames lookupNames)
    {
        var sheet = xml.Reader.GetAttribute("name", Table);
        if (sheet is not null) { lookupNames.RecordWorksheet(sheet); }
        if (xml.Reader.IsEmptyElement) { return; }
        context.Sheet = sheet;
        var depth = xml.Reader.Depth;
        var row = 1;
        int? hiddenOutline = null;
        List<HiddenRows>? spans = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Depth == depth) { break; }
                if (reader.Depth == hiddenOutline) { hiddenOutline = null; }
            }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (xml.Is(Table, "table-rows") || xml.Is(Table, "table-header-rows")) { continue; }
            if (xml.Is(Table, "table-row-group"))
            {
                if (!reader.IsEmptyElement && OdsTextTokens.IsCollapsedOutlineGroup(reader, context)) { hiddenOutline ??= reader.Depth; }
                continue;
            }
            if (reader.Depth == depth + 1 && sheet is not null && xml.Is(Table, "named-expressions"))
            { await lookupNames.ReadAsync(xml, sheet).ConfigureAwait(false); continue; }
            if (xml.Is(Table, "table-row"))
            {
                var repeat = OdsTextTokens.Repetitions(reader.GetAttribute("number-rows-repeated", Table), MaxRows, context);
                if (repeat > MaxRows - row + 1)
                { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The sheet exceeds the XLSX row bound."); }
                var visibility = reader.GetAttribute("visibility", Table);
                if (sheet is not null && (visibility is "collapse" or "filter" || hiddenOutline is not null))
                {
                    if (spans is null)
                    {
                        if (!hiddenRows.TryGetValue(sheet, out spans))
                        {
                            characters += sheet.Length;
                            Admit();
                            hiddenRows.Add(sheet, spans = []);
                        }
                    }
                    hiddenSpans++;
                    Admit();
                    spans.Add(new(row, row + repeat - 1, visibility == "filter"));
                }
                row += repeat;
            }
            await xml.SkipElementAsync().ConfigureAwait(false);
        }
        context.Sheet = null;
    }

    private void RetainAmbiguousRows()
    {
        foreach (var (sheet, spans) in hiddenRows)
        {
            filters.TryGetValue(sheet, out var filter);
            var retainedSpans = 0;
            for (var i = 0; i < spans.Count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var span = spans[i];
                if (span.Filtered)
                {
                    // Orphan filter-hidden rows fall back to manually hidden rows in lossy mode.
                    if (filter?.CoversRows(span.First, span.Last - span.First + 1) != true) { spans[retainedSpans++] = span; }
                }
                else if (filter is not null && span.First <= filter.Area.Bottom && span.Last >= filter.Area.Top)
                {
                    // XLSX persists one hidden flag. Importers can read collapsed rows inside an AutoFilter as filtered out, even without criteria.
                    spans[retainedSpans++] = new(Math.Max(span.First, filter.Area.Top), Math.Min(span.Last, filter.Area.Bottom), false);
                }
            }
            spans.RemoveRange(retainedSpans, spans.Count - retainedSpans);
        }
    }

    public bool HasSubtotalVisibilityLoss(string? sheet, int first, int last)
    {
        if (sheet is null) { return hiddenRows.Values.Any(spans => spans.Count != 0); }
        if (!hiddenRows.TryGetValue(sheet, out var rows)) { return false; }
        var low = first == 0 ? 1 : Math.Min(first, last);
        var high = first == 0 ? MaxRows : Math.Max(first, last);
        var left = 0;
        var right = rows.Count;
        while (left < right)
        {
            var middle = left + (right - left) / 2;
            if (rows[middle].Last < low) { left = middle + 1; }
            else { right = middle; }
        }
        return left < rows.Count && rows[left].First <= high;
    }

    private async Task ReadRangesAsync(XmlPart xml)
    {
        xml.CheckAttributes(); if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Table, "database-range") && xml.Reader.Depth == depth + 1) { await ReadRangeAsync(xml).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This database-range definition is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in database ranges."); }
        }
    }

    private async Task ReadRangeAsync(XmlPart xml)
    {
        var r = xml.Reader; var target = r.GetAttribute("target-range-address", Table);
        var name = r.GetAttribute("name", Table);
        if (target is null) { context.Invalid("A database range requires a target address."); }
        using var scratch = context.Reserve(budget, checked(65536 + (target.Length + (long)(name?.Length ?? 0)) * 16));
        var area = ParseArea(target);
        var buttons = Boolean(r.GetAttribute("display-filter-buttons", Table), false);
        var headers = Boolean(r.GetAttribute("contains-header", Table), true);
        var orientation = r.GetAttribute("orientation", Table)?.Trim() ?? "row";
        if (orientation is not ("row" or "column")) { context.Invalid("The database-range orientation is invalid."); }
        var eligible = area is not null && headers && orientation == "row";
        if (!headers || orientation != "row")
        { context.Unsupported("Headerless or column-oriented database filtering has no worksheet AutoFilter mapping; its range identity is retained."); }
        xml.CheckAttributes((Table, "name"), (Table, "target-range-address"), (Table, "display-filter-buttons"),
            (Table, "contains-header"), (Table, "orientation"));
        using var builder = new OdsFilterReader(budget, context);
        IReadOnlyList<FilterColumn> columns = []; var seen = false; var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Table, "filter") && r.Depth == depth + 1)
                {
                    if (seen) { context.Invalid("A database range has more than one filter."); } seen = true;
                    columns = await builder.ReadAsync(xml, area is { } bounds ? bounds.Right - bounds.Left + 1 : 16384).ConfigureAwait(false);
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("Database connections, sorting and subtotal operations are omitted; stored data order and mapped filtering are retained."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a database range."); }
            }
        }
        if (area is not { } rectangle) { context.Sheet = null; return; }
        var native = eligible && (buttons || columns.Count != 0);
        if (native && filters.ContainsKey(rectangle.Sheet))
        { context.Unsupported("Only one worksheet AutoFilter is representable per sheet; subsequent range filtering is omitted."); native = false; }
        characters = checked(characters + rectangle.Sheet.Length + (name?.Length ?? 0));
        foreach (var column in native ? columns : [])
        {
            criteria++;
            foreach (var term in column.Terms) { criteria++; characters = checked(characters + term.Value.Length + term.SourceOperator.Length); }
            if (column.Values is { } values) { criteria += values.Count; foreach (var value in values) { characters = checked(characters + value.Length); } }
        }
        Admit();
        if (name is not null && !names.Add(name)) { context.Invalid("A database-range name is duplicated."); }
        ranges.Add((rectangle, name));
        targets.Add(rectangle.Sheet);
        if (native)
        {
            filters.Add(rectangle.Sheet, new(rectangle, buttons, columns, context));
        }
        context.Sheet = null;
    }

    public SheetFilter? Match(string sheet)
    {
        // Reserve before adding actual sheet identities to the retained match index.
        if (targets.Contains(sheet)) { Admit(); matched.Add(sheet); }
        return filters.TryGetValue(sheet, out var filter) ? filter : null;
    }

    public void Complete(SpreadsheetFormulas formulas)
    {
        foreach (var (area, name) in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); context.Sheet = area.Sheet;
            if (!matched.Contains(area.Sheet)) { context.Invalid("A database range targets an undefined sheet."); }
            if (!string.IsNullOrEmpty(name)) { formulas.AddDatabaseRange(name, area.AbsoluteAddress); }
        }
        context.Sheet = null;
    }

    private FilterArea? ParseArea(string source)
    {
        var value = source.AsSpan().Trim(); var quoted = false; var colon = -1; var dot = -1;
        for (var i = 0; i < value.Length; i++)
        {
            if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            if (value[i] == '\'')
            {
                if (quoted && i + 1 < value.Length && value[i + 1] == '\'') { i++; } else { quoted = !quoted; }
            }
            else if (!quoted && value[i] == ':')
            { if (colon >= 0) { context.Invalid("A database range has multiple range separators."); } colon = i; }
            else if (!quoted && value[i] == '#')
            { context.Unsupported("External database ranges have no native mapping and are omitted."); return null; }
            else if (!quoted && value[i] == '.' && colon < 0) { dot = i; }
        }
        if (quoted || dot <= 0) { context.Invalid("A database range requires a qualified sheet address with balanced quotes."); }
        var token = value[..dot].TrimStart('$'); string sheet;
        if (token.Length > 64) { SheetLimit(); }
        if (token.Length >= 2 && token[0] == '\'' && token[^1] == '\'') { sheet = token[1..^1].ToString().Replace("''", "'", StringComparison.Ordinal); }
        else { sheet = token.ToString(); }
        if (sheet.Length == 0) { context.Invalid("A database-range sheet identity is empty."); }
        if (sheet.Length > 31) { SheetLimit(); }
        context.Sheet = sheet;
        var first = OdfCellAddress.Read(colon < 0 ? value : value[..colon], sheet, context);
        var last = colon < 0 ? first : OdfCellAddress.Read(value[(colon + 1)..], sheet, context);
        if (first is not { } a || last is not { } b) { return null; }
        return new(sheet, Math.Min(a.Column, b.Column), Math.Min(a.Row, b.Row), Math.Max(a.Column, b.Column), Math.Max(a.Row, b.Row));
        void SheetLimit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A database-range sheet identity exceeds the XLSX 31-character bound.");
    }

    private bool Boolean(string? value, bool fallback)
    {
        if (value is null) { return fallback; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var result)) { context.Invalid("A database-range boolean is invalid."); }
        return result;
    }

    private void Admit()
    {
        // Retained strings plus simultaneous wildcard/ST_Xstring builders and copies.
        var required = checked(65536 + characters * 64 + (ranges.Count + matched.Count + 2L + criteria) * 2048 + hiddenSpans * 64);
        var bytes = checked((required + 65535) / 65536 * 65536);
        if (retained is null) { retained = context.Reserve(budget, bytes); }
        else { context.Grow(retained, bytes); }
    }

    public void Dispose()
    {
        ReleaseDateValidationNames();
        retained?.Dispose();
    }

    private readonly record struct HiddenRows(int First, int Last, bool Filtered);
}
