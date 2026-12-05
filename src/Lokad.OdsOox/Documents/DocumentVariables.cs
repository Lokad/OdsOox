using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal enum VariableKind { Simple, User, Sequence }
internal sealed class DocumentVariable(VariableKind kind, string name, string type, string value, bool mapped)
{
    public VariableKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string Type { get; } = type;
    public string Value { get; } = value;
    public bool Mapped { get; set; } = mapped;
    public bool Warned { get; set; }
    public string NativeName { get; set; } = "";
    public string Instruction { get; set; } = "";
    public string? CurrentAssignment { get; set; }
}

// Retains declarations, static user values and sequence destinations. Assignment
// occurrences only replace the current native name; they do not accumulate storage.
internal sealed class DocumentVariables(DocumentLinks links, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly Dictionary<(VariableKind Kind, string Name), DocumentVariable> definitions = [];
    private readonly Dictionary<string, (DocumentVariable Definition, bool Eligible, DocumentBookmark? Bookmark)> targets = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, (string[] Names, bool NeedsBookmarks, bool NeedsComment)> historicalGetters = [];
    private long bytes;
    public bool HasUserValues => definitions.Values.Any(v => v.Kind == VariableKind.User && v.Mapped);
    public static bool IsContainer(XmlPart xml) => xml.Reader.NamespaceURI == OdfPackage.Text && xml.Reader.LocalName is "variable-decls" or "user-field-decls" or "sequence-decls";
    public static bool IsField(XmlPart xml) => xml.Reader.NamespaceURI == OdfPackage.Text && xml.Reader.LocalName is "variable-set" or "variable-get" or "variable-input" or "user-field-get" or "user-field-input" or "sequence" or "sequence-ref";

    public async Task ScanAsync(XmlPart xml, bool story, DocumentComments? comments)
    {
        var rootDepth = xml.Reader.Depth; if (xml.Reader.IsEmptyElement) { return; }
        using var memory = context.Reserve(budget, 65536);
        var frames = new List<(int Depth, Kind Kind)> { (rootDepth, Kind.Block) };
        var prelude = !story;
        HashSet<string>? pendingHistoricalNames = null;
        HashSet<string>? deletedGetters = null;
        long frameBytes = 65536;
        long pendingBytes = 0;
        long deletedGetterBytes = 0;
        int? deletedNoteDepth = null;
        XmlSourcePosition deletedParagraphPosition = default;
        var eligibleDeletedParagraph = false;
        var styledDeletedParagraph = false;
        var hasDeletedBookmarks = false;
        var hasDeletedComment = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType == XmlNodeType.EndElement)
            {
                if (r.Depth == rootDepth) { break; }
                if (r.Depth == deletedNoteDepth) { deletedNoteDepth = null; }
                if (frames[^1].Depth != r.Depth) { continue; }
                if (frames[^1].Kind == Kind.DeletedParagraph && eligibleDeletedParagraph && deletedGetters is { Count: > 0 }
                    && (!styledDeletedParagraph || !hasDeletedBookmarks && !hasDeletedComment))
                {
                    var size = 256 + deletedGetters.Count * 8L;
                    foreach (var name in deletedGetters)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        size = checked(size + name.Length * 8L);
                    }
                    AdmitBytes(size);
                    historicalGetters.Add(deletedParagraphPosition, ([.. deletedGetters], hasDeletedBookmarks, hasDeletedComment));
                }
                frames.RemoveAt(frames.Count - 1);
            }
            else if (r.NodeType == XmlNodeType.Element)
            {
                var parent = frames[^1].Kind;
                var declaration = IsContainer(xml);
                var history = prelude && parent == Kind.Block && r.Depth == rootDepth + 1
                    && xml.Is(OdfPackage.Text, "tracked-changes");
                if (prelude && r.Depth == rootDepth + 1 && !declaration && !history && !xml.Is(OdfPackage.Office, "forms"))
                {
                    ValidateHistoricalNames();
                    prelude = false;
                }
                if (declaration)
                {
                    if (r.Depth != rootDepth + 1) { context.Invalid("Variable declarations must precede story content at its root."); }
                    await ReadDeclarationsAsync(xml).ConfigureAwait(false); continue;
                }
                var namedDeletedSpan = parent == Kind.DeletedParagraph && DocumentRevisions.IsNamedTextSpan(xml);
                var kind = history ? Kind.TrackedChanges : namedDeletedSpan ? Kind.DeletedSpan : Child(parent, r.NamespaceURI, r.LocalName);
                if (kind == Kind.DeletedParagraph)
                {
                    eligibleDeletedParagraph = true;
                    styledDeletedParagraph = false;
                    hasDeletedBookmarks = hasDeletedComment = false;
                    deletedGetters?.Clear();
                    deletedParagraphPosition = xml.ParagraphPosition;
                }
                var deletedText = parent is Kind.DeletedParagraph or Kind.DeletedSpan;
                var ordinaryDeletedGetter = deletedText && IsOrdinaryUserGetter(xml);
                if (deletedText && !r.IsEmptyElement && xml.Is(OdfPackage.Text, "note")) { deletedNoteDepth = r.Depth; }
                var historicalNoteGetter = deletedNoteDepth is not null && xml.Is(OdfPackage.Text, "user-field-get");
                if (ordinaryDeletedGetter || historicalNoteGetter)
                {
                    var name = r.GetAttribute("name", OdfPackage.Text);
                    if (name is null) { context.Invalid("A variable use requires its preceding declaration."); }
                    // This historical snapshot precedes the declarations in the ODF story prelude.
                    // It does not participate in live field ordering or mutate any variable.
                    if (pendingHistoricalNames is null || !pendingHistoricalNames.TryGetValue(name, out var canonicalName))
                    {
                        pendingBytes = checked(pendingBytes + 256 + name.Length * 8L);
                        context.Grow(memory, checked(frameBytes + pendingBytes + deletedGetterBytes));
                        (pendingHistoricalNames ??= new(StringComparer.Ordinal)).Add(name);
                        canonicalName = name;
                    }
                    if (ordinaryDeletedGetter && eligibleDeletedParagraph && (deletedGetters is null || !deletedGetters.Contains(canonicalName)))
                    {
                        var required = 128 + 64L * ((deletedGetters?.Count ?? 0) + 1L);
                        if (required > deletedGetterBytes)
                        {
                            context.Grow(memory, checked(frameBytes + pendingBytes + required));
                            deletedGetterBytes = required;
                        }
                        (deletedGetters ??= new(StringComparer.Ordinal)).Add(canonicalName);
                    }
                }
                else if (IsField(xml) && r.LocalName != "sequence-ref")
                {
                    var definition = Find(r.LocalName == "sequence" ? VariableKind.Sequence : r.LocalName.StartsWith("user-", StringComparison.Ordinal) ? VariableKind.User : VariableKind.Simple, r.GetAttribute("name", OdfPackage.Text));
                    if (r.LocalName == "user-field-input") { definition.Mapped = false; }
                    if (r.LocalName is "variable-set" or "variable-input" or "sequence")
                    {
                        if (story || frames.Any(f => f.Kind is Kind.Note or Kind.Omitted) || parent is not (Kind.Paragraph or Kind.Inline)) { definition.Mapped = false; }
                        if (r.LocalName == "variable-input" || r.LocalName == "variable-set" && !VariableFieldSyntax.Literal(r, false, context.CancellationToken, out _)
                            || r.LocalName == "sequence" && !VariableFieldSyntax.Sequence(r, definition.Name, out _, out _)) { definition.Mapped = false; }
                        if (r.LocalName == "sequence")
                        {
                            var format = r.GetAttribute("num-format", OdtStyleReader.Style);
                            if (format is not (null or "" or "1" or "i" or "I" or "a" or "A")) { definition.Mapped = false; }
                            if (r.GetAttribute("num-letter-sync", OdtStyleReader.Style) is { } sync && DocumentTemporalStyles.Boolean(sync, context) && format is "a" or "A") { definition.Mapped = false; }
                        }
                    }
                    if (r.LocalName == "sequence" && r.GetAttribute("ref-name", OdfPackage.Text) is { } reference)
                    {
                        Admit(reference.Length + 256L);
                        if (!targets.TryAdd(reference, (definition, !story && parent is Kind.Paragraph or Kind.Inline, null))) { context.Invalid("A sequence reference name is duplicated."); }
                    }
                }
                if (deletedText && !ordinaryDeletedGetter && !xml.Is(OdfPackage.Text, "s"))
                {
                    if (namedDeletedSpan) { styledDeletedParagraph = true; }
                    else if (parent == Kind.DeletedParagraph && DocumentLinks.IsBookmarkToken(xml)) { hasDeletedBookmarks = true; }
                    else if (parent == Kind.DeletedParagraph && xml.Is(OdfPackage.Office, "annotation")
                        && comments?.IsHistoricalPointWithGetter(deletedParagraphPosition, xml.AnnotationPosition) == true)
                    { hasDeletedComment = true; }
                    else { eligibleDeletedParagraph = false; }
                }
                if (!r.IsEmptyElement)
                {
                    if (frames.Count == frames.Capacity)
                    {
                        var capacity = checked(frames.Capacity * 2);
                        frameBytes = checked(65536 + capacity * 256L);
                        context.Grow(memory, checked(frameBytes + pendingBytes + deletedGetterBytes));
                        frames.Capacity = capacity;
                    }
                    frames.Add((r.Depth, kind));
                }
            }
        }
        ValidateHistoricalNames();

        void ValidateHistoricalNames()
        {
            if (pendingHistoricalNames is null) { return; }
            foreach (var name in pendingHistoricalNames) { _ = Find(VariableKind.User, name); }
            pendingHistoricalNames = null;
        }
    }

    public bool HasHistoricalGetters(XmlSourcePosition paragraph, out bool needsBookmarks, out bool needsComment)
    {
        needsBookmarks = needsComment = false;
        if (!historicalGetters.TryGetValue(paragraph, out var binding)) { return false; }
        foreach (var name in binding.Names)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!Find(VariableKind.User, name).Mapped) { return false; }
        }
        needsBookmarks = binding.NeedsBookmarks;
        needsComment = binding.NeedsComment;
        return true;
    }

    public static bool IsOrdinaryUserGetter(XmlPart xml) => xml.Is(OdfPackage.Text, "user-field-get")
        && xml.Reader.GetAttribute("display", OdfPackage.Text) is null or "value";

    private async Task ReadDeclarationsAsync(XmlPart xml)
    {
        var kind = xml.Reader.LocalName switch { "variable-decls" => VariableKind.Simple, "user-field-decls" => VariableKind.User, _ => VariableKind.Sequence };
        var child = kind switch { VariableKind.Simple => "variable-decl", VariableKind.User => "user-field-decl", _ => "sequence-decl" };
        xml.CheckAttributes(); var depth = xml.Reader.Depth; if (xml.Reader.IsEmptyElement) { return; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                if (!xml.Is(OdfPackage.Text, child)) { context.Invalid("This variable declaration container has an invalid member."); }
                var name = xml.Reader.GetAttribute("name", OdfPackage.Text); if (name is null) { context.Invalid("A variable declaration requires a name."); }
                var type = kind == VariableKind.Sequence ? "float" : xml.Reader.GetAttribute("value-type", OdfPackage.Office);
                if (type is not ("string" or "float" or "percentage" or "currency" or "boolean" or "date" or "time")) { context.Invalid("A variable declaration has an invalid value type."); }
                var value = kind == VariableKind.User ? xml.Reader.GetAttribute("string-value", OdfPackage.Office) ?? "" : "";
                var mapped = kind == VariableKind.Sequence || type == "string";
                using var formulaMemory = context.Reserve(budget, kind == VariableKind.User ? checked(65536 + (xml.Reader.GetAttribute("formula", OdfPackage.Text)?.Length ?? 0) * 32L) : 0);
                if (kind == VariableKind.Sequence)
                {
                    if (xml.Reader.GetAttribute("display-outline-level", OdfPackage.Text) is { } level)
                    { if (!DocumentProperties.Nonnegative(level)) { context.Invalid("A sequence outline level must be nonnegative."); } if (level.AsSpan().Trim().TrimStart('+').IndexOfAnyExcept('0') >= 0) { mapped = false; } }
                    if (xml.Reader.GetAttribute("separation-character", OdfPackage.Text) is { Length: > 0 }) { mapped = false; }
                    xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "display-outline-level"), (OdfPackage.Text, "separation-character"));
                }
                else if (kind == VariableKind.User)
                {
                    VariableFieldSyntax.ValidateValues(xml.Reader, type, context);
                    if (!VariableFieldSyntax.Literal(xml.Reader, true, context.CancellationToken, out var formula)) { mapped = false; } else if (formula is not null) { value = formula; }
                    xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "formula"), (OdfPackage.Office, "value-type"), (OdfPackage.Office, "string-value"),
                        (OdfPackage.Office, "value"), (OdfPackage.Office, "boolean-value"), (OdfPackage.Office, "date-value"), (OdfPackage.Office, "time-value"), (OdfPackage.Office, "currency"));
                }
                else { xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Office, "value-type")); }
                Admit(name.Length + (long)value.Length + 256);
                var definition = new DocumentVariable(kind, name, type, value, mapped);
                if (!definitions.TryAdd((kind, name), definition)) { context.Invalid("A variable name is duplicated in its declaration family."); }
                if (!mapped) { Unsupported(definition); }
                await EmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Variable declarations require declaration elements."); }
        }
    }

    public void Prepare()
    {
        using var scratch = context.Reserve(budget, checked(65536 + definitions.Count * 2048L + targets.Count * 256L));
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in definitions.Values.Where(v => v.Kind != VariableKind.Simple))
        { counts[definition.Name] = counts.TryGetValue(definition.Name, out var count) ? checked(count + 1) : 1; links.ReserveFieldName(definition.Name); }
        foreach (var definition in definitions.Values.Where(v => v.Kind != VariableKind.Simple))
        {
            var safe = definition.Kind == VariableKind.User ? definition.Name.Length != 0 : VariableFieldSyntax.Identifier(definition.Name);
            definition.NativeName = safe && counts[definition.Name] == 1 ? definition.Name : links.NextFieldName();
            Admit(definition.NativeName.Length * 8L + 256);
            if (definition.Kind == VariableKind.User) { definition.Instruction = "DOCVARIABLE " + VariableFieldSyntax.Argument(definition.NativeName) + " \\* MERGEFORMAT"; }
        }
        foreach (var name in targets.Keys.ToArray())
        {
            var item = targets[name];
            if (item.Eligible && item.Definition.Mapped) { targets[name] = (item.Definition, true, links.FieldBookmark()); }
        }
    }

    public DocumentVariable Find(VariableKind kind, string? name)
    {
        if (name is null) { context.Invalid("A variable use requires its preceding declaration."); }
        if (!definitions.TryGetValue((kind, name), out var definition)) { context.Invalid("A variable use requires its preceding declaration."); }
        return definition;
    }
    public bool Supported(DocumentVariable definition)
    { if (definition.Mapped) { return true; } Unsupported(definition); return false; }
    private void Unsupported(DocumentVariable definition)
    {
        if (definition.Warned) { return; }
        context.Unsupported("This variable type, expression, chapter numbering or cross-story update has no qualified native mapping; its cached displays are retained."); definition.Warned = true;
    }
    public DocumentBookmark? Target(string? name, bool required)
    {
        if (name is not null && targets.TryGetValue(name, out var target) && target.Definition.Mapped && target.Bookmark is not null) { return target.Bookmark; }
        if (required) { context.Unsupported("The sequence reference has no mapped destination; its cached display is retained."); } return null;
    }
    public async Task WriteSettingsAsync(XmlWriter writer)
    {
        if (!HasUserValues) { return; }
        await DocxWriter.Start(writer, "docVars").ConfigureAwait(false);
        foreach (var definition in definitions.Values.Where(v => v.Kind == VariableKind.User && v.Mapped))
        {
            context.CancellationToken.ThrowIfCancellationRequested(); await DocxWriter.Start(writer, "docVar").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "name", definition.NativeName).ConfigureAwait(false); await DocxWriter.Attribute(writer, "val", definition.Value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; } var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        { if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; } if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A variable declaration must be empty."); } }
    }
    private void Admit(long characters) => AdmitBytes(checked(8192 + characters * 8));
    private void AdmitBytes(long amount) { bytes = checked(bytes + amount); context.Grow(retained, Math.Max(65536, bytes)); }
    public void Dispose() => retained.Dispose();
    private enum Kind { Block, Index, Paragraph, Inline, List, Item, Table, Row, Cell, Note, TrackedChanges, ChangedRegion, Deletion, DeletedParagraph, DeletedSpan, Omitted }
    private static Kind Child(Kind parent, string ns, string name) => parent switch
    {
        Kind.TrackedChanges when ns == OdfPackage.Text && name == "changed-region" => Kind.ChangedRegion,
        Kind.ChangedRegion when ns == OdfPackage.Text && name == "deletion" => Kind.Deletion,
        Kind.Deletion when ns == OdfPackage.Text && name == "p" => Kind.DeletedParagraph,
        Kind.Block or Kind.Cell when ns == OdfPackage.Text && name == "table-of-content" => Kind.Index,
        Kind.Index when ns == OdfPackage.Text && name == "index-body" => Kind.Block,
        Kind.Block or Kind.Cell when ns == OdfPackage.Text && name == "index-title" => Kind.Block,
        Kind.Block or Kind.Cell or Kind.Item when ns == OdfPackage.Text && name is "p" or "h" => Kind.Paragraph,
        Kind.Block or Kind.Cell or Kind.Item when ns == OdfPackage.Text && name == "list" => Kind.List,
        Kind.List when ns == OdfPackage.Text && name is "list-header" or "list-item" => Kind.Item,
        Kind.Block or Kind.Cell or Kind.Item when ns == OdfPackage.Table && name == "table" => Kind.Table,
        Kind.Table when ns == OdfPackage.Table && name is "table-rows" or "table-header-rows" or "table-row-group" => Kind.Table,
        Kind.Table when ns == OdfPackage.Table && name == "table-row" => Kind.Row,
        Kind.Row when ns == OdfPackage.Table && name == "table-cell" => Kind.Cell,
        Kind.Block or Kind.Cell when ns == OdfPackage.Text && name == "section" => Kind.Block,
        Kind.Paragraph or Kind.Inline when ns == OdfPackage.Text && name is "span" or "a" => Kind.Inline,
        Kind.Paragraph or Kind.Inline when ns == "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" && name == "a" => Kind.Inline,
        Kind.Paragraph or Kind.Inline when ns == OdfPackage.Text && name == "note" => Kind.Note,
        Kind.Note when ns == OdfPackage.Text && name == "note-body" => Kind.Block,
        _ => Kind.Omitted
    };
}
