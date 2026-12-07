using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private (int Token, ValidationListRange Range)? relativeNamedRange;
    private (int Token, DefinedOffsetAnchor Reference)? namedAlias;
    private string? namedSelectorDefinition;
    private IMemoryReservation? namedSelectorPositionMemory;
    private bool namedReferenceSelector => namedSelectorDefinition is not null;

    public CellFormula? TranslateNamedReferenceSelector(string name, string source, string? namespaceUri, int start, string? basis,
        IMemoryReservation positionMemory)
    {
        namedSelectorDefinition = name;
        namedSelectorPositionMemory = positionMemory;
        try { return Translate(source, namespaceUri, start, definition: true, basis, matrix: null); }
        finally { namedSelectorDefinition = null; namedSelectorPositionMemory = null; }
    }

    public ValidationListRange? RelativeDefinitionRange
    {
        get
        {
            return relativeNamedRange is { } reference && IsSingleDefinitionToken(reference.Token) ? reference.Range : null;
        }
    }

    public DefinedOffsetAnchor? SimpleDefinitionAlias
        => namedAlias is { } alias && IsSingleDefinitionToken(alias.Token) ? alias.Reference : null;

    internal static (string? Namespace, int Start) NamedFormulaHeader(string source, XmlReader reader, CancellationToken cancellationToken)
    {
        // ODF 1.3 §19.639 defaults unprefixed named expressions to OpenFormula.
        // A colon inside a literal or a range operator is not a namespace qualifier.
        var start = 0;
        while (start < source.Length && char.IsWhiteSpace(source[start]))
        { if ((start & 4095) == 0) { cancellationToken.ThrowIfCancellationRequested(); } start++; }
        var end = start;
        while (end < source.Length && source[end] is not (':' or '(' or '[' or ']' or '"' or '\'' or '=' or '$') && !char.IsWhiteSpace(source[end]))
        { if ((end & 4095) == 0) { cancellationToken.ThrowIfCancellationRequested(); } end++; }
        return end + 1 < source.Length && source[end] == ':' && source[end + 1] == '='
            ? (reader.LookupNamespace(source[start..end]), end + 1) : (Namespace, start);
    }

    internal static (LookupRangeDefinition Range, DefinedOffsetAnchor? Alias, bool Selector)
        LookupNamedExpression(string source, int start, bool calcProducer, CancellationToken cancellation)
    {
        var expression = UnwrapNamedExpression(source, start, cancellation);
        if (expression.IsEmpty) { return default; }
        if (expression.Length is >= 3 and <= MaxFormulaLength && expression[0] == '[' && expression[^1] == ']')
        { return (FixedLookupRange(expression[1..^1].ToString(), out _), null, false); }
        var function = CallHead(expression, out var arguments);
        if (function.Length is >= 4 and <= 8 && function[0] is ('D' or 'd' or 'O' or 'o') && arguments.StartsWith('('))
        {
            var name = function.ToString().ToUpperInvariant();
            if ((name == "OFFSET" || IsDatabaseFunction(name)) && WholeGroup(arguments, cancellation))
            { return (name == "OFFSET" ? new() { ComputedReference = true } : new() { ScalarDatabaseResult = true }, null, false); }
        }
        if (source.Length <= MaxFormulaLength && IsReferenceSelector(function) && arguments.StartsWith('('))
        { return (default, null, true); }
        return (default, ReadSimpleNameAlias(expression, calcProducer), false);
    }

    internal static IReadOnlyList<DefinedOffsetAnchor>? NamedReferenceSelector(string source, int start, bool calcProducer, CancellationToken cancellation)
    {
        var expression = UnwrapNamedExpression(source, start, cancellation);
        List<DefinedOffsetAnchor> names = [];
        return Reference(expression, allowList: false, 0) ? names : null;

        bool Reference(ReadOnlySpan<char> text, bool allowList, int depth)
        {
            cancellation.ThrowIfCancellationRequested();
            text = UnwrapReferenceGroup(text, cancellation);
            if (text.IsEmpty || depth > 64) { return false; }
            if (TryReadDirectReferences(text, allowList, cancellation)) { return true; }
            var name = CallHead(text, out var arguments);
            var function = IsReferenceSelector(name);
            var offset = name.Equals("OFFSET", StringComparison.OrdinalIgnoreCase);
            if ((function || offset) && !arguments.IsEmpty && arguments[0] == '(' && WholeGroup(arguments, cancellation))
            {
                if (offset) { return true; } // The OFFSET compiler checks its anchor and geometry.
                var index = name.Equals("INDEX", StringComparison.OrdinalIgnoreCase);
                var conditional = name.Equals("IF", StringComparison.OrdinalIgnoreCase);
                arguments = arguments[1..^1];
                var slot = 0;
                var hasReference = false;
                do
                {
                    var separator = DefinitionSeparator(arguments, ';', cancellation);
                    var argument = (separator < 0 ? arguments : arguments[..separator]).Trim();
                    if (index && slot == 0 || !index && slot != 0)
                    {
                        if (!(conditional && IsReferenceError(argument)))
                        {
                            if (!Reference(argument, allowList: index, depth + 1)) { return false; }
                            hasReference = true;
                        }
                    }
                    if (separator < 0) { break; }
                    arguments = arguments[(separator + 1)..];
                    slot++;
                } while (true);
                return hasReference && (index ? slot <= 3 : conditional ? slot == 2 : slot >= 1);
            }
            if (ReadSimpleNameAlias(text, calcProducer) is not { } target) { return false; }
            if (target.Sheet is null && text[0] != '$' && target.Name.LastIndexOf('.') is var dot && dot > 0
                && ValidSheet(target.Name[..dot]) && IsName(target.Name[(dot + 1)..]))
            { target = new(target.Name[(dot + 1)..], target.Name[..dot]); }
            names.Add(target);
            return true;
        }

        bool IsReferenceError(ReadOnlySpan<char> text)
        {
            text = UnwrapReferenceGroup(text, cancellation);
            var name = CallHead(text, out var arguments);
            return text.SequenceEqual("#N/A") || name.Equals("NA", StringComparison.OrdinalIgnoreCase)
                && WholeGroup(arguments, cancellation) && arguments[1..^1].Trim().IsEmpty;
        }
    }

    private static ReadOnlySpan<char> CallHead(ReadOnlySpan<char> text, out ReadOnlySpan<char> arguments)
    {
        var end = 0;
        while (end < text.Length && end < 9 && char.IsAsciiLetter(text[end])) { end++; }
        arguments = text[end..].TrimStart();
        return text[..end];
    }

    private static ReadOnlySpan<char> UnwrapReferenceGroup(ReadOnlySpan<char> text, CancellationToken cancellation)
    {
        text = text.Trim();
        while (text.StartsWith('(') && WholeGroup(text, cancellation)) { text = text[1..^1].Trim(); }
        return text;
    }

    private static bool IsReferenceSelector(ReadOnlySpan<char> name)
        => name.Equals("IF", StringComparison.OrdinalIgnoreCase) || name.Equals("CHOOSE", StringComparison.OrdinalIgnoreCase)
            || name.Equals("INDEX", StringComparison.OrdinalIgnoreCase);

    private static bool TryReadDirectReferences(ReadOnlySpan<char> text, bool allowList, CancellationToken cancellation)
    {
        // The formula compiler checks coordinate bounds and same-sheet geometry. Here
        // only bracketed references, or a reference operator between them, count as leaves.
        char operation = '\0';
        while (!text.IsEmpty && text[0] == '[')
        {
            var end = DefinitionSeparator(text[1..], ']', cancellation);
            if (end < 0) { return false; }
            text = text[(end + 2)..].TrimStart();
            if (text.IsEmpty) { return true; }
            if (text[0] is not ('!' or ':') && !(allowList && text[0] == '~')
                || operation != '\0' && (operation != text[0] || operation == ':')) { return false; }
            operation = text[0];
            text = text[1..].TrimStart();
        }
        return false;
    }

    private static bool WholeGroup(ReadOnlySpan<char> text, CancellationToken cancellation)
        => text.Length > 1 && text[^1] == ')' && DefinitionSeparator(text[1..], ')', cancellation) == text.Length - 2;

    private static int DefinitionSeparator(ReadOnlySpan<char> text, char separator, CancellationToken cancellation)
    {
        var depth = 0;
        for (var index = 0; index < text.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            var character = text[index];
            if (character is '"' or '\'') { SkipQuoted(text, ref index); continue; }
            if (depth == 0 && character == separator) { return index; }
            if (character is '(' or '[' or '{') { depth++; }
            else if (character is ')' or ']' or '}') { depth--; }
            index++;
        }
        return -1;
    }

    private static DefinedOffsetAnchor? ReadSimpleNameAlias(ReadOnlySpan<char> expression, bool calcProducer)
    {
        if (expression.Length > MaxFormulaLength || !(char.IsLetter(expression[0]) || expression[0] is '_' or '$' or '\'')) { return null; }
        var text = expression.ToString();
        var position = 0;
        string? scope = null;
        if (text[0] == '\'')
        {
            (scope, var problem) = ParseQuoted(text, ref position);
            if (problem != ReferenceProblem.None || position == text.Length || text[position++] != '.') { return null; }
            if (scope is { Length: > 0 } && !ValidSheet(scope)) { return null; }
        }
        var explicitName = text.AsSpan(position).StartsWith("$$", StringComparison.Ordinal);
        if (explicitName) { position += 2; }
        string? name;
        if (explicitName && position < text.Length && text[position] == '\'')
        {
            (name, var problem) = ParseQuoted(text, ref position);
            if (problem != ReferenceProblem.None || position != text.Length) { return null; }
        }
        else { name = text[position..]; }
        return name is not null && IsName(name, calcProducer) ? new(name, scope is { Length: > 0 } ? scope : null) : null;
    }

    internal static string? ReadNameAliasBasis(string source)
        => source.Length <= MaxFormulaLength && ParseEndpoint(source).Address is { Shape: 0 } cell ? cell.Sheet : null;

    internal readonly record struct RelativeValidationDate(LocalValidationBase Basis, int Row, int Column,
        bool FixedRow, bool FixedColumn, bool FixedSheet);

    internal static RelativeValidationDate? RelativeValidationDateAtBase(string source, string basis)
    {
        if (ParseEndpoint(source).Address is not { Shape: 0, Sheet: { } sheet, Absolute: false } endpoint
            || ParseEndpoint(basis).Address is not { Shape: 0, Sheet: { } owner } origin
            || !string.Equals(sheet, owner, StringComparison.OrdinalIgnoreCase)) { return null; }
        return new(new(owner, origin.Row, origin.Column), endpoint.Row, endpoint.Column,
            endpoint.FixedRow, endpoint.FixedColumn, endpoint.FixedSheet);
    }

    // A selector declared at workbook scope still sees names at its definition base.
    // Local definitions use the prior visible name at their base.
    internal static bool PreferLocalName(int? owner, int basis, int definitionOrder, int targetOrder, bool hasGlobal, bool referenceSelector)
        => owner is int local ? basis < local || basis == local && targetOrder < definitionOrder || !hasGlobal : referenceSelector;

    private static ReadOnlySpan<char> UnwrapNamedExpression(string source, int start, CancellationToken cancellationToken)
    {
        var expression = NamedExpressionBody(source, start).TrimEnd();
        while (expression.Length > 1 && expression[0] == '(' && expression[^1] == ')')
        {
            cancellationToken.ThrowIfCancellationRequested();
            expression = expression[1..^1].Trim();
        }
        return expression;
    }

    private static ReadOnlySpan<char> NamedExpressionBody(string source, int start)
    {
        var expression = source.AsSpan(start);
        if (expression.StartsWith("==", StringComparison.Ordinal)) { expression = expression[2..]; }
        else if (expression.StartsWith('=')) { expression = expression[1..]; }
        return expression.TrimStart();
    }

    private bool IsSingleDefinitionToken(int index)
    {
        var (start, end) = Unwrap((0, tokens.Count));
        return start == index && end == start + 1;
    }

    private bool InOffsetDefinition()
        => namedDefinition && (namedReferenceSelector || frames.Exists(static frame => frame.Mapped?.Name == "OFFSET"));

    private readonly record struct ReferenceEnd(string? Sheet, bool FixedSheet, int Column, bool FixedColumn,
        int Row, bool FixedRow, string Address)
    {
        public int Shape => Row == 0 ? 1 : Column == 0 ? 2 : 0;
        public bool Absolute => Sheet is not null && FixedSheet && FixedAxes;
        public bool FixedAxes => (Column == 0 || FixedColumn) && (Row == 0 || FixedRow);
    }

    private enum ReferenceProblem { None, Malformed, External, InvalidSheet, QuotedLength, ColumnLimit, RowLimit, CoordinateLimit }

    private static ReferenceProblem ReferenceSeparator(string source, out int split)
    {
        split = -1;
        var quoted = false;
        for (var index = 0; index < source.Length; index++)
        {
            if (source[index] == '\'')
            {
                if (quoted && index + 1 < source.Length && source[index + 1] == '\'') { index++; continue; }
                quoted = !quoted;
            }
            else if (!quoted && source[index] == '#') { return ReferenceProblem.External; }
            else if (!quoted && source[index] == ':')
            {
                if (split >= 0) { return ReferenceProblem.Malformed; }
                split = index;
            }
        }
        return quoted ? ReferenceProblem.Malformed : ReferenceProblem.None;
    }

    private static (ReferenceEnd? Address, ReferenceProblem Problem) ParseEndpoint(string source)
    {
        var position = 0;
        string? sheet = null;
        var fixedSheet = source.StartsWith('$');
        if (fixedSheet) { position++; }
        if (position < source.Length && source[position] == '\'')
        {
            (sheet, var problem) = ParseQuoted(source, ref position);
            if (problem != ReferenceProblem.None) { return (null, problem); }
            if (position >= source.Length || source[position++] != '.') { return (null, ReferenceProblem.Malformed); }
        }
        else
        {
            var dot = source.IndexOf('.', position);
            if (dot >= 0) { sheet = source[position..dot]; position = dot + 1; }
            else { position = 0; }
        }
        if (sheet?.Length == 0) { sheet = null; }
        if (sheet is not null && !ValidSheet(sheet)) { return (null, ReferenceProblem.InvalidSheet); }
        var start = position;
        var absolute = position < source.Length && source[position] == '$';
        var fixedColumn = absolute;
        if (absolute) { position++; }
        var columnStart = position;
        var column = 0;
        while (position < source.Length && source[position] is >= 'A' and <= 'Z')
        {
            if (column > SheetGeometry.MaxColumns) { return (null, ReferenceProblem.ColumnLimit); }
            column = column * 26 + source[position++] - 'A' + 1;
        }
        var hasColumn = position != columnStart;
        if (hasColumn) { absolute = position < source.Length && source[position] == '$'; if (absolute) { position++; } }
        var rowStart = position;
        var row = 0;
        while (position < source.Length && char.IsAsciiDigit(source[position]))
        {
            if (row > SheetGeometry.MaxRows) { return (null, ReferenceProblem.RowLimit); }
            row = row * 10 + source[position++] - '0';
        }
        var hasRow = position != rowStart;
        if (position != source.Length || !hasRow && !hasColumn || hasRow && source[rowStart] == '0')
        { return (null, ReferenceProblem.Malformed); }
        if (column > SheetGeometry.MaxColumns || row > SheetGeometry.MaxRows) { return (null, ReferenceProblem.CoordinateLimit); }
        return (new(sheet, fixedSheet, column, fixedColumn, row, absolute, source[start..]), ReferenceProblem.None);
    }

    private static (string? Name, ReferenceProblem Problem) ParseQuoted(string source, ref int position)
    {
        var start = ++position;
        while (position < source.Length)
        {
            if (source[position++] != '\'') { continue; }
            if (position < source.Length && source[position] == '\'') { position++; continue; }
            if (position - start > MaxFormulaLength) { return (null, ReferenceProblem.QuotedLength); }
            return (source[start..(position - 1)].Replace("''", "'", StringComparison.Ordinal), ReferenceProblem.None);
        }
        return (null, ReferenceProblem.Malformed);
    }

    internal static LookupRangeDefinition FixedLookupRange(string source, out string? sheet)
    {
        sheet = null;
        if (source.Length > MaxFormulaLength || ReferenceSeparator(source, out var split) != ReferenceProblem.None) { return default; }
        var first = ParseEndpoint(split < 0 ? source : source[..split]).Address;
        var last = split < 0 ? first : ParseEndpoint(source[(split + 1)..]).Address;
        if (first is not { Absolute: true } a || last is not { FixedAxes: true } b || a.Shape != b.Shape
            || b.Sheet is not null && !b.FixedSheet) { return default; }
        if (b.Sheet is not null && !string.Equals(a.Sheet, b.Sheet, StringComparison.OrdinalIgnoreCase))
        { return new(null, SpansWorksheets: true); }
        if (a.Shape != 0) { return default; }
        sheet = a.Sheet;
        return new(new LookupRangeBounds(Math.Abs(a.Row - b.Row) + 1, Math.Abs(a.Column - b.Column) + 1,
            Math.Min(a.Row, b.Row), Math.Min(a.Column, b.Column)), SpansWorksheets: false);
    }

    internal readonly record struct LocalValidationOffset(int Row, int Column, bool FixedRow, bool FixedColumn)
    {
        public string R1C1() => Axis("R", Row, FixedRow) + Axis("C", Column, FixedColumn);

        public string AbsoluteAddress() => "$" + XlsxWriter.ColumnName(Column) + "$" + Row.ToString(CultureInfo.InvariantCulture);

        public string Formula(string? caller) => Formula(caller, null);

        public string Formula(string? caller, string? fixedAxisOwner)
        {
            if (FixedRow && FixedColumn) { return AbsoluteAddress(); }
            // Native rule formulas are relative to the first validated cell. Anchor
            // each axis explicitly so repeated bindings can rebase independently.
            // A missing anchor uses the native validation caller on each axis.
            var row = FixedRow && fixedAxisOwner is not null ? "ROW(" + fixedAxisOwner + ")"
                : ReferenceAxis(Row, FixedRow, "ROW(" + caller + ")", 1_048_576);
            var column = FixedColumn && fixedAxisOwner is not null ? "COLUMN(" + fixedAxisOwner + ")"
                : ReferenceAxis(Column, FixedColumn, "COLUMN(" + caller + ")", 16_384);
            return "INDEX($A$1:$XFD$1048576," + row + "," + column + ")";
        }

        private static string Axis(string axis, int coordinate, bool fixedAxis)
            => fixedAxis ? coordinate == 0 ? "" : axis + coordinate.ToString(CultureInfo.InvariantCulture)
                : coordinate == 0 ? axis : axis + "[" + coordinate.ToString(CultureInfo.InvariantCulture) + "]";
    }

    private string? NamedReference(ReferenceEnd first, ReferenceEnd last, bool range, bool offsetDefinition)
    {
        // These references are offsets from the authored base, evaluated at each name use.
        // A wrapped A1 coordinate can capture an unrelated far-edge cell. INDEX retains a
        // reference result; guarded indices also keep zero from meaning an entire row/column.
        // https://support.microsoft.com/en-us/excel/functions/index-function
        if (!validationDateExpression && !offsetDefinition && first.Sheet is null && last.Sheet is null && first.FixedAxes && last.FixedAxes)
        {
            if (!validationRange) { relativeNamedRange = (tokens.Count, RangeAt(first, last, null)); }
            var localSheet = validationBareSelector ? OffsetReferenceMarker(ValidationCallerSheetSlot) : "";
            return localSheet + "!" + (range ? first.Address + ":" + last.Address : first.Address);
        }
        if (baseAddress is null)
        { context.Invalid("A relative named expression/range requires a base-cell address."); }
        if (nameBase is null)
        {
            var parsed = Endpoint(baseAddress);
            if (parsed is null) { return null; }
            if (parsed.Value.Shape != 0 || parsed.Value.Sheet is null)
            { context.Invalid("A relative name's base must identify one cell and its worksheet."); }
            nameBase = parsed.Value;
            sheets.Reference(parsed.Value.Sheet);
        }
        var origin = nameBase.Value;
        // An omitted end qualifier inherits the first endpoint's sheet and its fixed flag.
        if (range && last.Sheet is null) { last = last with { Sheet = first.Sheet, FixedSheet = first.FixedSheet }; }
        var firstSheet = NameSheet(first, origin);
        if (firstSheet is null) { return null; }
        var lastSheet = range ? NameSheet(last, origin) : firstSheet;
        if (lastSheet is null) { return null; }
        if (!string.Equals(firstSheet, lastSheet, StringComparison.OrdinalIgnoreCase))
        { return UnsupportedReference("Relative named ranges crossing worksheets have no implemented native reference mapping."); }
        var rebased = RangeAt(first, last, origin);
        if (!validationRange) { relativeNamedRange = (tokens.Count, rebased); }
        if (validationOffsetList)
        { return BindValidationOffsetReference(rebased.Sheet, rebased.First, rebased.Last); }
        if ((validationDateExpression || offsetDefinition) && firstSheet == "!")
        {
            if (functions >= 64) { Limit("A rebased named reference exceeds the XLSX 64-function nesting bound."); }
            // Both readers resolve an internal R1C1 address in the caller's
            // sheet. A sheetless A1 reference in the name can use Calc's open sheet.
            var firstOffset = rebased.First;
            var lastOffset = range ? rebased.Last : (LocalValidationOffset?)null;
            var address = firstOffset.R1C1() + (lastOffset is { } end ? ":" + end.R1C1() : "");
            var reference = offsetDefinition ? BoundNamedOffsetAddress(address, firstOffset, lastOffset) : "\"" + address + "\"";
            var expression = $"INDIRECT({reference}{IndirectR1C1Suffix}";
            if (offsetDefinition)
            {
                CheckNesting(expression, "Named OFFSET");
                return DeferDefinedOffsetRange(rebased, expression, callerIndirect: true);
            }
            return expression;
        }
        var useCallerCoordinates = validationDateExpression || offsetDefinition;
        var start = NameEndpoint(first, origin, firstSheet, useCallerCoordinates);
        var native = range ? start + ":" + NameEndpoint(last, origin, lastSheet, useCallerCoordinates) : start;
        return offsetDefinition && !validationRange ? DeferDefinedOffsetRange(rebased, native, callerIndirect: false) : native;

        static ValidationListRange RangeAt(ReferenceEnd start, ReferenceEnd end, ReferenceEnd? basis)
            => new(start.FixedSheet ? start.Sheet : null, ValidationOffset(start, basis), ValidationOffset(end, basis));
    }

    private static string BoundNamedOffsetAddress(string address, LocalValidationOffset first, LocalValidationOffset? last,
        string rowCaller = "ROW()", string columnCaller = "COLUMN()")
    {
        // Prevent a relative R1C1 address outside the grid from wrapping on import.
        List<string> bounds = [];
        AddBounds(first);
        if (last is { } end) { AddBounds(end); }
        var literal = "\"" + address + "\"";
        if (bounds.Count == 0) { return literal; }
        var outside = bounds.Count == 1 ? bounds[0] : NativeCall("OR", bounds);
        return $"IF({outside},\"\",{literal})";

        void AddBounds(LocalValidationOffset offset)
        {
            if (!offset.FixedRow) { AddAxis(offset.Row, rowCaller, 1_048_576); }
            if (!offset.FixedColumn) { AddAxis(offset.Column, columnCaller, 16_384); }
        }

        void AddAxis(int displacement, string caller, int upper)
        {
            if (displacement == 0) { return; }
            var comparison = displacement < 0 ? "<=" : ">";
            var limit = displacement < 0 ? -displacement : upper - displacement;
            var bound = caller + comparison + limit.ToString(CultureInfo.InvariantCulture);
            if (!bounds.Contains(bound)) { bounds.Add(bound); }
        }
    }

    private string? NameSheet(ReferenceEnd endpoint, ReferenceEnd origin)
    {
        if (endpoint.FixedSheet && endpoint.Sheet is { } sheet) { return QuoteSheet(sheet) + "!"; }
        if (endpoint.Sheet is null || string.Equals(endpoint.Sheet, origin.Sheet, StringComparison.OrdinalIgnoreCase)) { return "!"; }
        return UnsupportedReference("A relative named reference shifting worksheet identity has no implemented native mapping.");
    }

    private string NameEndpoint(ReferenceEnd endpoint, ReferenceEnd origin, string sheet, bool useCallerCoordinates)
    {
        // A bare column/row token is meaningful only in an A1 area. When the other
        // endpoint is computed, both whole-axis endpoints must be native references.
        if (endpoint.FixedAxes && endpoint.Shape == 0) { return sheet + endpoint.Address; }
        var depth = 1 + Math.Max(Depth(endpoint.Row, endpoint.FixedRow, origin.Row),
            Depth(endpoint.Column, endpoint.FixedColumn, origin.Column));
        if (functions + depth > 64) { Limit("A rebased named reference exceeds the XLSX 64-function nesting bound."); }
        // An explicit zero-offset reference retains caller context inside a name.
        var fixedRow = endpoint.FixedRow || endpoint.Row == 0;
        var fixedColumn = endpoint.FixedColumn || endpoint.Column == 0;
        var row = ReferenceAxis(fixedRow ? endpoint.Row : endpoint.Row - origin.Row, fixedRow, useCallerCoordinates ? "ROW()" : "ROW(!$A1)", 1_048_576);
        var column = ReferenceAxis(fixedColumn ? endpoint.Column : endpoint.Column - origin.Column, fixedColumn, useCallerCoordinates ? "COLUMN()" : "COLUMN(!A$1)", 16_384);
        return "INDEX(" + sheet + "$A$1:$XFD$1048576," + row + "," + column + ")";

        static int Depth(int coordinate, bool fixedAxis, int origin) => coordinate == 0 || fixedAxis ? 0 : coordinate == origin ? 1 : 2;
    }

    private static string ReferenceAxis(int coordinateOrOffset, bool fixedAxis, string caller, int upper)
    {
        if (fixedAxis) { return coordinateOrOffset.ToString(CultureInfo.InvariantCulture); }
        if (coordinateOrOffset == 0) { return caller; }
        var expression = caller + (coordinateOrOffset > 0 ? "+" : "") + coordinateOrOffset.ToString(CultureInfo.InvariantCulture);
        var outside = coordinateOrOffset > 0 ? ">" + upper.ToString(CultureInfo.InvariantCulture) : "<1";
        return "IF(" + expression + outside + "," + (upper + 1).ToString(CultureInfo.InvariantCulture) + "," + expression + ")";
    }
}
