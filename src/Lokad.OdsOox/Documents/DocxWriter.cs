using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct WordParagraphNumberingHistory(WordRevision Revision, int PriorId);

internal sealed class DocxWriter(StreamingZipWriter archive, TextStyles styles, TextNumbering numbering, DocumentTableStyles tables, DocumentPageStyles pages, DocumentNotes notes, DocumentComments comments, DocumentRevisions revisions, DocumentVariables variables, DocumentFonts fonts, PackageImages images, DocumentLinks links, DocumentProperties properties, PackageRdf rdf, DocumentSettings settings, bool pageWideFootnotes, IMemoryBudget budget, ConversionContext context)
{
    public const string Main = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    public const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string Word2010 = "http://schemas.microsoft.com/office/word/2010/wordml";
    internal const string Word2013 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    internal const int MaximumBaselineHalfPoints = 3168;
    private WordHyphenationBoundary? boundaryHyphenation;
    private bool HasFontTable => styles.HasFontFaces || fonts.HasParts;
    private bool? TrackChanges => settings.ProtectionEnablesTracking ? true : revisions.TrackChanges;
    private bool HasSettings => pages.MirrorMargins || pages.BackgroundColor is not null || pages.EvenAndOddHeaders || notes.Any || variables.HasUserValues || settings.Any || numbering.UsesExplicitListTabs
        || styles.DefaultTabStop is not null || styles.AutomaticHyphenation || styles.ConsecutiveHyphenLimit is not null
        || styles.DoNotHyphenateCaps is not null || styles.HyphenationZone is not null || boundaryHyphenation is not null || styles.HasTextOpacity || TrackChanges is not null;

    public Task WriteDocumentAsync(OdtReader reader) => WritePartAsync("word/document.xml", async writer =>
    {
        await Start(writer, "document").ConfigureAwait(false);
        if (pageWideFootnotes)
        {
            await writer.WriteAttributeStringAsync("xmlns", "w15", null, Word2013).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("mc", "Ignorable", MarkupCompatibility, "w15").ConfigureAwait(false);
        }
        if (pages.BackgroundColor is { } color)
        {
            await Start(writer, "background").ConfigureAwait(false);
            await Attribute(writer, "color", color).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await Start(writer, "body").ConfigureAwait(false);
        await links.WriteTopAsync(writer).ConfigureAwait(false);
        await reader.WriteBodyAsync(writer).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    });

    public async Task WriteStoriesAsync(OdtReader reader)
    {
        if (!pages.Stories.Any) { return; }
        foreach (var footer in new[] { false, true })
        {
            await WritePartAsync(footer ? "word/footer0.xml" : "word/header0.xml", async writer =>
            {
                await Start(writer, footer ? "ftr" : "hdr").ConfigureAwait(false); await Start(writer, "p").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        await reader.VisitStoriesAsync(async (xml, story) =>
        {
            links.SelectPart(story.Part);
            await WritePartAsync("word/" + story.Part, async writer =>
            {
                await Start(writer, story.Footer ? "ftr" : "hdr").ConfigureAwait(false);
                await reader.WriteStoryAsync(xml, writer, story).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            await WriteStoryRelationshipsAsync(story.Part).ConfigureAwait(false);
        }).ConfigureAwait(false);
        links.SelectPart("document");
    }

    public async Task FinishPartsAsync(OdtReader source)
    {
        var hasNativeTextCombinations = source.HasNativeTextCombinations;
        var modernFootnotes = pageWideFootnotes;
        var legacyParagraphLayout = styles.HyphenationZone is > 0 || settings.RequiresLegacyLeading || settings.KeepsPageStartSpacing;
        if (modernFootnotes && legacyParagraphLayout)
        {
            // Only the completed paragraph and story scan knows whether a positive zone is in use.
            var part = context.Part; context.Part = "settings.xml";
            try { context.Unsupported("FootnoteInColumnToPageEnd requires Word mode 15, which cannot preserve positive hyphenation zones, disabled external leading or enabled page-start spacing. Lossy conversion keeps those layout policies and leaves footnotes in the text columns."); }
            finally { context.Part = part; }
            modernFootnotes = false;
        }
        await images.WriteReferencedThumbnailAsync(archive, "word").ConfigureAwait(false);
        await images.WriteGeneratedRectanglesAsync(archive, "word").ConfigureAwait(false);
        boundaryHyphenation = styles.PrepareHyphenationBoundary(settings.RequiresLegacyLeading, settings.KeepsPageStartSpacing);
        var modernLayout = modernFootnotes || boundaryHyphenation is { Allow: false };
        if (settings.ShrinkJustifiedLines is { } shrink && styles.HasJustifiedParagraphs && shrink != modernLayout)
        {
            if (shrink && !legacyParagraphLayout && numbering.LaterListTabPart is null && !source.RequiresLegacyDrawingLayout(settings))
            {
                modernLayout = true;
            }
            else
            {
                var part = context.Part; context.Part = "settings.xml";
                try
                {
                    context.Unsupported(shrink
                        ? "JustifyLinesWithShrinking=true requires Word mode 15, which conflicts with an existing layout policy. Lossy conversion keeps the authored paragraph alignment in the existing layout mode."
                        : "JustifyLinesWithShrinking=false conflicts with the Word mode 15 required by page-wide footnotes or boundary hyphenation. Lossy conversion keeps the authored paragraph alignment and allows native line shrinking.");
                }
                finally { context.Part = part; }
            }
        }
        var alignFloatingCellsAtTop = source.FinishLayoutSettings(settings, modernLayout);
        if (modernLayout && numbering.LaterListTabPart is { } listTabPart)
        {
            var part = context.Part; context.Part = listTabPart;
            try { context.Unsupported("Word compatibility mode 15 cannot retain the authored list tab beyond the hanging indent. Lossy conversion keeps the mode required by page-wide footnotes or boundary hyphenation."); }
            finally { context.Part = part; }
        }
        foreach (var part in properties.Parts)
        { await WritePartAsync("docProps/" + part.Name + ".xml", writer => properties.WriteAsync(writer, part.Name)).ConfigureAwait(false); }
        tables.PrepareWordNames(budget);
        var writerStyleDefaults = settings.KeepsWriterBuiltInStyleDefaults && source.HasWriterBuiltInStyleProfile;
        var writerHeadings = writerStyleDefaults ? WriterHeadingDefaults.TryBind(styles, numbering) : null;
        await WritePartAsync("word/styles.xml", async writer =>
        {
            var sourcePart = context.Part; context.Part = styles.DefaultSourcePart;
            var defaults = styles.Default;
            defaults.ValidateTabDelimiters(context);
            await Start(writer, "styles").ConfigureAwait(false);
            await Start(writer, "docDefaults").ConfigureAwait(false);
            await Start(writer, "rPrDefault").ConfigureAwait(false);
            // Resolve glyph effects and case on each run so native style inheritance cannot revive a source reset.
            await WriteStyleRunPropertiesAsync(writer, defaults.Run).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await Start(writer, "pPrDefault").ConfigureAwait(false);
            // Enabling the document switch must not enable unselected source paragraphs.
            var paragraphDefault = defaults.Paragraph;
            if (styles.AutomaticHyphenation && paragraphDefault.Hyphenation.Enabled is null)
            { paragraphDefault = paragraphDefault with { Hyphenation = paragraphDefault.Hyphenation with { Enabled = false } }; }
            await WriteParagraphPropertiesAsync(writer, null, paragraphDefault, null, null, styles.RelativeTabs, null,
                styles.AutomaticIndentCharacters(defaults), null, context).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (styles.HasAsianFormatting) { await AsianStyleAsync(null, styles.WordAsianName(null), styles.Default.Run).ConfigureAwait(false); }
            if (styles.HasContextualSpacing) { await ContextualStyleAsync(null, styles.WordContextualName(null), null).ConfigureAwait(false); }
            const string footnoteId = "FootnoteText", endnoteId = "EndnoteText";
            const string footnoteName = "footnote text", endnoteName = "endnote text";
            var footnoteCreation = notes.FootnoteCreation;
            var endnoteCreation = notes.EndnoteCreation;
            if (footnoteCreation is not null || endnoteCreation is not null)
            {
                foreach (var definition in styles.Definitions)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    CheckNoteStyleCollision(definition.Id, styles.WordName(definition), definition);
                }
                foreach (var table in tables.Instances)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    CheckNoteStyleCollision(table.Id, table.Name, null);
                }
            }
            var footnoteRunContinuation = OrdinaryNoteContinuation(footnoteCreation);
            var endnoteRunContinuation = OrdinaryNoteContinuation(endnoteCreation);
            if (source.SupportsNewNoteGeometry)
            {
                var footnoteTabs = KeepNoteContinuationTabs(footnoteRunContinuation);
                var endnoteTabs = KeepNoteContinuationTabs(endnoteRunContinuation);
                if (footnoteTabs || endnoteTabs) { source.ReportNewNoteTabPlacement(); }
            }
            if (source.SupportsNewNoteMinimumLine)
            {
                KeepNoteContinuationMinimumLine(footnoteRunContinuation);
                KeepNoteContinuationMinimumLine(endnoteRunContinuation);
            }
            var lineNumbers = pages.LineNumbering;
            foreach (var definition in styles.Definitions)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                context.Part = definition.Part;
                var name = styles.EmittedWordName(definition);
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", definition.Key.Paragraph ? "paragraph" : "character").ConfigureAwait(false);
                await Attribute(writer, "styleId", definition.Id).ConfigureAwait(false);
                await Value(writer, "name", name).ConfigureAwait(false);
                var format = definition.Key.Paragraph ? styles.ParagraphFormat(definition) : styles.Format(definition);
                var next = definition.Key.Paragraph ? styles.NextParagraphStyle(definition) : null;
                var (widowOwner, widowPathIndents, _) = definition.Key.Paragraph
                    ? styles.NamedWidowControlOwner(definition) : default;
                var inheritsNamedWidowControl = widowOwner is not null;
                var inheritsNamedLatinSize = definition.UsesInheritedNamedLatinSize || inheritsNamedWidowControl;
                if (definition.Key.Paragraph)
                {
                    format.ValidateTabDelimiters(context);
                    var parent = styles.FindNamed(true, definition.Parent);
                    var inherited = parent is null ? styles.Default : styles.ParagraphFormat(parent);
                    if (parent is not null)
                    {
                        var parentId = lineNumbers?.UsesDormantBase(definition) == true ? DocumentLineNumbering.DormantBaseId : parent.Id;
                        await Value(writer, "basedOn", parentId).ConfigureAwait(false);
                    }
                    await WriteNextStyleAsync(next).ConfigureAwait(false);
                    var outline = format.NativeOutlineLevel;
                    var paragraph = outline == format.Paragraph.OutlineLevel ? format.Paragraph : format.Paragraph with { OutlineLevel = outline };
                    if (lineNumbers?.DormantNormal == definition) { paragraph = paragraph with { SuppressLineNumbers = true }; }
                    if (parent is not null)
                    {
                        var local = definition.Patch.Paragraph;
                        // A child applied later can own local indents and spacing while following its parent's pagination.
                        var hasLocalSpacing = local is { Before: >= 0, After: >= 0, ContextualSpacing: not null };
                        var inheritsParentKeeps = definition.Key.Scope == TextStyleScope.Named
                            && parent is { UsesInheritedNamedKeep: true, UsesInheritedNamedKeepLines: true }
                            && (definition.Patch == WordStyleFormat.Empty
                                || parent.UsesNamedKeepPathIndents
                                    && local.AutomaticFirstLineIndent != true
                                    && (local.AutomaticFirstLineIndent is null || local.FirstLine is not null)
                                    && (local.LineSpacing is null
                                            or { Rule: WordLineSpacingRule.Exact or WordLineSpacingRule.AtLeast, Value: > 0, HasCompetingLeading: false }
                                        || local.LineSpacing is { Rule: WordLineSpacingRule.Auto, HasCompetingLeading: false } proportional
                                            && (proportional.RoundedPercent > 100 || definition.AuthorsHalfToSingleLineHeight))
                                    && (local.Left is not null || local.Right is not null || local.FirstLine is not null
                                        || hasLocalSpacing || local.LineSpacing is not null)
                                    && (hasLocalSpacing || local is { Before: null, After: null, ContextualSpacing: null })
                                    && definition.Patch == WordStyleFormat.Empty with
                                    {
                                        Paragraph = new()
                                        {
                                            Left = local.Left, Right = local.Right, FirstLine = local.FirstLine,
                                            AutomaticFirstLineIndent = local.AutomaticFirstLineIndent,
                                            Before = local.Before, After = local.After, ContextualSpacing = local.ContextualSpacing,
                                            LineSpacing = local.LineSpacing
                                        }
                                    });
                        inheritsNamedLatinSize |= inheritsParentKeeps && parent.UsesInheritedNamedLatinSize;
                        var alignment = styles.StyleNamedAlignment(definition, format);
                        var useStyleIndents = widowPathIndents || definition.UseStyleIndents || definition.UsesNamedKeepPathIndents
                            || definition.UsesInheritedNoteParagraphIndents
                            || inheritsParentKeeps && parent.UsesNamedKeepPathIndents
                            || alignment is NamedAlignmentUse.AlignmentAndIndents or NamedAlignmentUse.AlignmentIndentsAndDirection
                            || styles.StyleUsesNamedTabIndents(definition, paragraph);
                        paragraph = paragraph with
                        {
                            Before = definition.UsesDirectMargins ? null : local.Before,
                            After = definition.UsesDirectMargins ? null : local.After,
                            GlyphAlignment = local.GlyphAlignment,
                            KeepNext = definition.UsesInheritedNamedKeep || inheritsParentKeeps ? null : paragraph.KeepNext,
                            KeepLines = definition.UsesInheritedNamedKeepLines || inheritsParentKeeps ? null : paragraph.KeepLines,
                            Widows = inheritsNamedWidowControl ? null : paragraph.Widows,
                            Orphans = inheritsNamedWidowControl ? null : paragraph.Orphans,
                            SnapToGrid = definition.UsesInheritedNamedGridSnap ? null : paragraph.SnapToGrid,
                            Tabs = styles.StyleInheritsNamedTabs(definition) ? null : paragraph.Tabs,
                            Alignment = alignment != NamedAlignmentUse.None ? null : paragraph.Alignment,
                            Direction = alignment == NamedAlignmentUse.AlignmentIndentsAndDirection
                                || alignment is not (NamedAlignmentUse.None or NamedAlignmentUse.AlignmentWithLocalDirection) && paragraph.HasLogicalAlignment
                                ? null : paragraph.Direction,
                            LineSpacing = definition.InheritsNamedLine ? null
                                : TextStyles.UsesLiveWidowPathLineSpacing(widowOwner)
                                    ? local.LineSpacing : paragraph.LineSpacing,
                            Left = useStyleIndents ? local.Left : paragraph.Left,
                            Right = useStyleIndents ? local.Right : paragraph.Right,
                            FirstLine = useStyleIndents ? local.FirstLine : paragraph.FirstLine
                        };
                    }
                    var indent = TextStyles.AutomaticIndentOverride(styles.AutomaticIndentCharacters(format),
                        styles.AutomaticIndentCharacters(inherited), definition.Patch.Paragraph.AutomaticFirstLineIndent == true);
                    await WriteParagraphPropertiesAsync(writer, null, paragraph, null, inherited.Paragraph, styles.RelativeTabs, null,
                        indent, styles.StylePageBreakBefore(definition), context).ConfigureAwait(false);
                }
                var noteRunChild = definition == footnoteCreation || definition == endnoteCreation
                    || definition == footnoteRunContinuation || definition == endnoteRunContinuation;
                var styleRun = noteRunChild ? NoteRunOverride(definition, format) : null;
                if (styleRun != WordStyleFormat.Empty.Run)
                {
                    styleRun ??= definition.Key.Paragraph ? format.Run : format.Run.ForStyle();
                    if (source.HasWriterBuiltInStyleProfile
                        && (definition.UsesInheritedWriterStandardFace || definition.UsesInheritedWriterHeadingFace
                            || styles.InheritsWriterBodyFace(definition, format)
                            || styles.InheritsWriterCaptionFace(definition, format)
                            || definition.UsesInheritedWriterListFace || styles.InheritsWriterListFace(definition, format)))
                    {
                        styleRun = styleRun with { Font = null };
                        if (definition.UsesInheritedWriterQuotationSize)
                        { styleRun = styleRun with { Size = null }; }
                        if (definition.UsesInheritedWriterStandardComplexSize)
                        { styleRun = styleRun with { ComplexSize = null }; }
                        if (definition.UsesInheritedWriterStandardKerning)
                        { styleRun = styleRun with { Kerning = null }; }
                    }
                    if (inheritsNamedLatinSize && lineNumbers?.UsesDormantBase(definition) != true)
                    { styleRun = styleRun with { Size = null }; }
                    if (definition.UsesInheritedNoteParagraphPaint)
                    { styleRun = styleRun with { Color = null, AutomaticColor = null, Opacity = null }; }
                    if (definition.UsesPlainOpaqueCharacterPaint)
                    { styleRun = styleRun with { Opacity = null }; }
                    await WriteStyleRunPropertiesAsync(writer, styleRun).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                if (styles.HasAsianFormatting) { await AsianStyleAsync(definition.Id, styles.WordAsianName(definition), format.Run).ConfigureAwait(false); }
                if (styles.HasContextualVariant(definition))
                { await ContextualStyleAsync(definition.Id, styles.WordContextualName(definition), next).ConfigureAwait(false); }
            }
            if (writerHeadings is { } headings) { await WriteWriterHeadingsAsync(writer, headings).ConfigureAwait(false); }
            if (writerStyleDefaults)
            {
                foreach (var style in WriterBodyFormattingDefaults.Select(styles, context.CancellationToken))
                {
                    await StartWriterEditingStyleAsync(writer, style.Id, style.Name, style.ParentId, null).ConfigureAwait(false);
                    await WriteParagraphPropertiesAsync(writer, null, style.Format, null, null, styles.RelativeTabs, context).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
            }
            for (var level = 0; level < source.IndexEntryStyles.Count; level++)
            {
                if (source.IndexEntryStyles[level] is not { } entry) { continue; }
                context.Part = entry.Base?.Part ?? styles.DefaultSourcePart;
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "paragraph").ConfigureAwait(false);
                await Attribute(writer, "styleId", "TOC" + (char)('1' + level)).ConfigureAwait(false);
                await Value(writer, "name", DocumentIndexes.EntryStyleName(level)).ConfigureAwait(false);
                var inherited = entry.Inherited(styles);
                var format = entry.Apply(inherited);
                if (format.Paragraph.Tabs is { Count: > 0 })
                {
                    // Even a native clear suppresses Word's generated leader. Keep the resolved
                    // entry formatting in the TOC style, whose right-edge tab is generated by Word.
                    var paragraph = format.Paragraph with { Tabs = null };
                    await WriteParagraphPropertiesAsync(writer, null, paragraph, null, null,
                        styles.RelativeTabs, null, styles.AutomaticIndentCharacters(format), null, context).ConfigureAwait(false);
                    await WriteStyleRunPropertiesAsync(writer, format.Run).ConfigureAwait(false);
                }
                else
                {
                    if (entry.Base is { } basis) { await Value(writer, "basedOn", basis.Id).ConfigureAwait(false); }
                    if (entry.Paragraph is { } paragraph)
                    {
                        var indent = TextStyles.AutomaticIndentOverride(styles.AutomaticIndentCharacters(format),
                            styles.AutomaticIndentCharacters(inherited), false);
                        await WriteParagraphPropertiesAsync(writer, null, paragraph, null, inherited.Paragraph,
                            styles.RelativeTabs, null, indent, null, context).ConfigureAwait(false);
                    }
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (lineNumbers?.DormantNormal is { } normal)
            {
                // Word removes a child suppression matching its base style. The explicit eligible
                // parent keeps the two authored exclusions independent of Normal's temporary suppression.
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "paragraph").ConfigureAwait(false);
                await Attribute(writer, "customStyle", "1").ConfigureAwait(false);
                await Attribute(writer, "styleId", DocumentLineNumbering.DormantBaseId).ConfigureAwait(false);
                await Value(writer, "name", DocumentLineNumbering.DormantBaseName).ConfigureAwait(false);
                await Value(writer, "basedOn", normal.Id).ConfigureAwait(false);
                await Start(writer, "semiHidden").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await Start(writer, "pPr").ConfigureAwait(false);
                await Value(writer, "suppressLineNumbers", "0").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (lineNumbers?.Font is { } lineFont)
            {
                context.Part = "styles.xml";
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "character").ConfigureAwait(false);
                await Attribute(writer, "styleId", "LineNumber").ConfigureAwait(false);
                await Value(writer, "name", "Line Number").ConfigureAwait(false);
                await WriteRunPropertiesAsync(writer, lineFont, null, context).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            foreach (var table in tables.Instances)
            {
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "table").ConfigureAwait(false);
                await Attribute(writer, "styleId", table.Id).ConfigureAwait(false);
                await Attribute(writer, "customStyle", "1").ConfigureAwait(false);
                await Value(writer, "name", table.Name).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (footnoteCreation is not null)
            { await WriteNoteCreationAsync(footnoteId, footnoteName, "footnote", footnoteCreation).ConfigureAwait(false); }
            if (endnoteCreation is not null)
            { await WriteNoteCreationAsync(endnoteId, endnoteName, "endnote", endnoteCreation).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            context.Part = sourcePart;

            TextStyleDefinition? OrdinaryNoteContinuation(TextStyleDefinition? creation)
            {
                if (creation is null || styles.ParagraphFormat(creation).Paragraph.ContextualSpacing == true
                    || styles.NextParagraphStyle(creation) is not { Next: null } continuation || continuation == creation)
                { return null; }
                return continuation;
            }

            WordRunFormat? NoteRunOverride(TextStyleDefinition child, WordStyleFormat format)
            {
                var empty = WordStyleFormat.Empty.Run;
                if (child.Patch with { Run = empty } != WordStyleFormat.Empty
                    || format is not { ControlsLayout: false, ListStyle: null, DefaultOutline: null }
                    || format.Paragraph.ContextualSpacing == true
                    || styles.FindNamed(true, child.Parent) is not { } owner)
                { return null; }
                var local = owner.Patch.Run;
                // Future typed Latin and East Asian text share the native paragraph
                // size. Leave separate East Asian metrics to the existing-run mapping.
                if (local.Size is not { Relative: false } size || local.AsianSize != size
                    || local.ComplexSize is not { Relative: false }
                    || (local.AsianFont ?? owner.FontAliases.Asian) is null
                    || (local.ComplexFont ?? owner.FontAliases.Complex) is null
                    || local.AsianLanguage.Value is null || local.ComplexLanguage.Value is null
                    || format.Run.NeedsAsianFormatting || format.Run.Position is not null)
                { return null; }

                // Preserve ownership of a single native script field without
                // copying the parent's other editable run properties into the child.
                var run = child.Patch.Run;
                var aliases = child.FontAliases;
                if (run == empty && !aliases.Any) { return empty; }
                if (!aliases.Any && run.ComplexSize is { Relative: false } complexSize
                    && complexSize == format.Run.ComplexSize && run == empty with { ComplexSize = complexSize })
                { return run; }
                if (!aliases.Any && run.AsianLanguage is { Code: not null, Script: null, Country: not null, Tag: null } language
                    && language == format.Run.AsianLanguage && run == empty with { AsianLanguage = language })
                { return run; }
                if (aliases is { Latin: null, Complex: null } && run == empty with { AsianFont = run.AsianFont }
                    && (styles.FontName(child.StylesDocument, aliases.Asian) ?? run.AsianFont) is { } asianFace
                    && asianFace == format.Run.AsianFont)
                { return empty with { AsianFont = asianFace }; }
                if (aliases is { Latin: null, Asian: null } && run == empty with { ComplexFont = run.ComplexFont }
                    && (styles.FontName(child.StylesDocument, aliases.Complex) ?? run.ComplexFont) is { } face
                    && face == format.Run.ComplexFont)
                { return empty with { ComplexFont = face }; }
                return null;
            }

            bool KeepNoteContinuationTabs(TextStyleDefinition? continuation)
            {
                if (continuation is null || continuation == continuation.NamedTabOwner) { return false; }
                return styles.UseNamedBridgedTabs(continuation, styles.ParagraphFormat(continuation), NamedBridgedTabUse.FutureNote,
                    noteTextWidth: 0, qualifyLocalLine: false, out _);
            }

            void KeepNoteContinuationMinimumLine(TextStyleDefinition? continuation)
            {
                if (continuation is null) { return; }
                var format = styles.ParagraphFormat(continuation);
                // Enter can reach a named successor with no existing note paragraph
                // to mark its inherited minimum and its independent local margin.
                if (format.Paragraph.LineSpacing is { Rule: WordLineSpacingRule.AtLeast })
                { styles.UseNamedNoteLine(continuation, format, out _); }
            }

            void CheckNoteStyleCollision(string id, string name, TextStyleDefinition? definition)
            {
                if (footnoteCreation is not null && (string.Equals(id, footnoteId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, footnoteName, StringComparison.OrdinalIgnoreCase)
                    || ClaimsWriterAlias("Footnote", footnoteCreation)))
                { footnoteCreation = null; }
                if (endnoteCreation is not null && (string.Equals(id, endnoteId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, endnoteName, StringComparison.OrdinalIgnoreCase)
                    || ClaimsWriterAlias("Endnote", endnoteCreation)))
                { endnoteCreation = null; }

                // A distinct, canonical Writer paragraph style can coexist with the
                // native insertion role. A style already supplying that role needs no alias.
                bool ClaimsWriterAlias(string alias, TextStyleDefinition creation)
                    => string.Equals(name, alias, StringComparison.OrdinalIgnoreCase)
                        && (name != alias || definition is not { Key: { Paragraph: true, Scope: TextStyleScope.Named } }
                            || definition == creation);
            }

            async Task WriteNoteCreationAsync(string id, string name, string kind, TextStyleDefinition parent)
            {
                context.Part = "styles.xml";
                var creation = styles.ParagraphFormat(parent).Paragraph;
                if (creation.ContextualSpacing == true)
                {
                    context.Unsupported($"Writer can retain direct spacing on previously inserted {kind}s after a later edit to the named creation style.");
                }
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "paragraph").ConfigureAwait(false);
                await Attribute(writer, "styleId", id).ConfigureAwait(false);
                await Value(writer, "name", name).ConfigureAwait(false);
                await Value(writer, "basedOn", parent.Id).ConfigureAwait(false);
                if (styles.NextParagraphStyle(parent) is { } next && next != parent
                    && styles.ParagraphFormat(next) is { ControlsLayout: false, ListStyle: null, DefaultOutline: null } format)
                {
                    if (format.Paragraph.ContextualSpacing != true)
                    {
                        await WriteNextStyleAsync(next).ConfigureAwait(false);
                    }
                    else if (creation.ContextualSpacing != true && !next.UsesDirectMargins
                        && next.Patch.Paragraph is { ContextualSpacing: true, Before: > 0, After: > 0 })
                    {
                        if (next.Next is null)
                        {
                            context.Unsupported($"Writer can retain direct spacing from the second consecutive continuation paragraph of an already saved {kind} after a later edit to its named continuation style.");
                            await Value(writer, "next", next.Id).ConfigureAwait(false);
                        }
                        // Writer adds adjacent margins where Word takes the maximum. At
                        // every step one adjoining margin is zero, and contextual spacing
                        // applies only to the single intermediate paragraph.
                        else if (creation.After.GetValueOrDefault() == 0
                            && styles.NextParagraphStyle(next) is { Next: null, UsesDirectMargins: false } terminal
                            && terminal.Patch.Paragraph is { ContextualSpacing: false, Before: 0, After: > 0 }
                            && styles.ParagraphFormat(terminal) is { ControlsLayout: false, ListStyle: null, DefaultOutline: null })
                        {
                            context.Unsupported($"Writer can retain direct spacing on the last paragraph of a saved {kind} and copy it to a new paragraph after a later edit to the named terminal style.");
                            await Value(writer, "next", next.Id).ConfigureAwait(false);
                        }
                    }
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }

            async Task WriteNextStyleAsync(TextStyleDefinition? next)
            {
                if (next is null) { return; }
                var id = !next.UsesNamedContextualNextGeometry && styles.ParagraphFormat(next).Paragraph.ContextualSpacing == true
                    ? ContextualStyleId(next.Id) : next.Id;
                await Value(writer, "next", id).ConfigureAwait(false);
            }

            async Task ContextualStyleAsync(string? id, string name, TextStyleDefinition? next)
            {
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "paragraph").ConfigureAwait(false);
                await Attribute(writer, "styleId", ContextualStyleId(id)).ConfigureAwait(false);
                await Value(writer, "name", name).ConfigureAwait(false);
                if (id is not null) { await Value(writer, "basedOn", id).ConfigureAwait(false); }
                await WriteNextStyleAsync(next).ConfigureAwait(false);
                // The separate identity controls same-style spacing. Formatting
                // comes from the named style or the document defaults.
                await Start(writer, "pPr").ConfigureAwait(false);
                await Value(writer, "contextualSpacing", "1").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }

            async Task AsianStyleAsync(string? id, string name, WordRunFormat format)
            {
                await Start(writer, "style").ConfigureAwait(false);
                await Attribute(writer, "type", "character").ConfigureAwait(false);
                await Attribute(writer, "styleId", AsianStyleId(id)).ConfigureAwait(false);
                await Value(writer, "name", name).ConfigureAwait(false);
                await WriteStyleRunPropertiesAsync(writer, format.ForAsian().ForStyle()).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        if (HasFontTable)
        {
            await WritePartAsync("word/fontTable.xml", async writer =>
            {
                await Start(writer, "fonts").ConfigureAwait(false);
                foreach (var face in styles.FontFaces)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await Start(writer, "font").ConfigureAwait(false);
                    await Attribute(writer, "name", face.Name).ConfigureAwait(false);
                    if (fonts.Charset(face.Name) is { } charset) { await Value(writer, "charset", charset.ToString("X2", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
                    if (face.Hints.WordFamily is { } family) { await Value(writer, "family", family).ConfigureAwait(false); }
                    if (face.Hints.Pitch is { } pitch) { await Value(writer, "pitch", pitch).ConfigureAwait(false); }
                    await fonts.WriteBindingsAsync(writer, face.Name).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            if (fonts.HasParts)
            {
                await WritePartAsync("word/_rels/fontTable.xml.rels", async writer =>
                {
                    await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
                    foreach (var font in fonts.Parts) { await RelationshipAsync(writer, font.Relationship, "font", font.Part).ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
        }
        if (numbering.HasParts)
        {
            await WritePartAsync("word/numbering.xml", writer => new WordNumberingWriter(numbering, writerHeadings, context).WriteAsync(writer)).ConfigureAwait(false);
            if (numbering.HasPictureBullets)
            {
                await WritePartAsync("word/_rels/numbering.xml.rels", async writer =>
                {
                    await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
                    foreach (var image in numbering.PictureImages)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        await RelationshipAsync(writer, image.Relationship, "image", image.Part).ConfigureAwait(false);
                    }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
        }
        var hasSettings = HasSettings || hasNativeTextCombinations || alignFloatingCellsAtTop || modernLayout;
        if (hasSettings)
        {
            await WritePartAsync("word/settings.xml", async writer =>
            {
                await Start(writer, "settings").ConfigureAwait(false);
                await settings.WritePropertiesAsync(writer, pages.MirrorMargins, pages.BackgroundColor is not null).ConfigureAwait(false);
                await settings.WriteRevisionDisplayAsync(writer).ConfigureAwait(false);
                if (TrackChanges is { } track) { await Value(writer, "trackRevisions", track ? "1" : "0").ConfigureAwait(false); }
                await settings.WriteProtectionAsync(writer).ConfigureAwait(false);
                if (styles.DefaultTabStop is { } interval) { await Value(writer, "defaultTabStop", Invariant(interval)).ConfigureAwait(false); }
                if (styles.AutomaticHyphenation) { await Value(writer, "autoHyphenation", "1").ConfigureAwait(false); }
                if (styles.ConsecutiveHyphenLimit is { } hyphenLimit) { await Value(writer, "consecutiveHyphenLimit", Invariant(hyphenLimit)).ConfigureAwait(false); }
                if (styles.HyphenationZone is { } zone) { await Value(writer, "hyphenationZone", Invariant(zone)).ConfigureAwait(false); }
                if (styles.DoNotHyphenateCaps is { } noCaps) { await Value(writer, "doNotHyphenateCaps", noCaps ? "1" : "0").ConfigureAwait(false); }
                if (pages.EvenAndOddHeaders) { await Value(writer, "evenAndOddHeaders", "1").ConfigureAwait(false); }
                await settings.WriteTypographyAsync(writer).ConfigureAwait(false);
                foreach (var endnote in new[] { false, true })
                {
                    if (endnote ? !notes.Endnotes : !notes.Footnotes) { continue; }
                    var config = notes.Settings(endnote); var kind = endnote ? "endnote" : "footnote";
                    await Start(writer, kind + "Pr").ConfigureAwait(false);
                    await Value(writer, "pos", endnote ? "docEnd" : "pageBottom").ConfigureAwait(false);
                    await Value(writer, "numFmt", config.Format).ConfigureAwait(false);
                    await Value(writer, "numStart", Invariant(config.Start)).ConfigureAwait(false);
                    await Value(writer, "numRestart", config.Restart).ConfigureAwait(false);
                    foreach (var id in new[] { "-1", "0" })
                    { await Start(writer, kind).ConfigureAwait(false); await Attribute(writer, "id", id).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await settings.WriteCompatibilityAsync(writer, styles.HasTextOpacity || hasNativeTextCombinations || comments.UsesLegacyMixedThreadLayout,
                    boundaryHyphenation, modernLayout,
                    numbering.UsesExplicitListTabs && !modernLayout, alignFloatingCellsAtTop).ConfigureAwait(false);
                await variables.WriteSettingsAsync(writer).ConfigureAwait(false);
                await settings.WriteRevisionSessionsAsync(writer).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        await rdf.WritePartsAsync(WritePartAsync).ConfigureAwait(false);
        if (styles.Theme is { } theme) { await WritePartAsync("word/theme/theme1.xml", theme.WriteAsync).ConfigureAwait(false); }
        await WritePartAsync("word/_rels/document.xml.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            await RelationshipAsync(writer, "rId1", "styles", "styles.xml").ConfigureAwait(false);
            await rdf.WriteRelationshipAsync(writer).ConfigureAwait(false);
            if (HasFontTable) { await RelationshipAsync(writer, "fontTable", "fontTable", "fontTable.xml").ConfigureAwait(false); }
            if (styles.Theme is not null) { await DocumentTheme.WriteRelationshipAsync(writer).ConfigureAwait(false); }
            if (numbering.HasParts) { await RelationshipAsync(writer, "rId2", "numbering", "numbering.xml").ConfigureAwait(false); }
            if (hasSettings) { await RelationshipAsync(writer, "settings", "settings", "settings.xml").ConfigureAwait(false); }
            if (notes.Footnotes) { await RelationshipAsync(writer, "footnotes", "footnotes", "footnotes.xml").ConfigureAwait(false); }
            if (notes.Endnotes) { await RelationshipAsync(writer, "endnotes", "endnotes", "endnotes.xml").ConfigureAwait(false); }
            if (comments.Any) { await RelationshipAsync(writer, "comments", "comments", "comments.xml").ConfigureAwait(false); }
            if (comments.AnyExtensions)
            {
                await RelationshipTypeAsync(writer, "commentsExtended", "http://schemas.microsoft.com/office/2011/relationships/commentsExtended",
                    "commentsExtended.xml", false).ConfigureAwait(false);
            }
            if (pages.Stories.Any)
            {
                await RelationshipAsync(writer, "header0", "header", "header0.xml").ConfigureAwait(false);
                await RelationshipAsync(writer, "footer0", "footer", "footer0.xml").ConfigureAwait(false);
                foreach (var story in pages.Stories.Parts) { await RelationshipAsync(writer, story.Relationship, story.Footer ? "footer" : "header", story.Part).ConfigureAwait(false); }
            }
            foreach (var link in links.Relationships)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await RelationshipAsync(writer, link.Value, "hyperlink", link.Key, true).ConfigureAwait(false);
            }
            foreach (var image in images.Parts) { await RelationshipAsync(writer, image.Relationship, "image", image.Part).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("_rels/.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            await RelationshipAsync(writer, "rId1", "officeDocument", "word/document.xml").ConfigureAwait(false);
            foreach (var part in properties.Parts)
            {
                await writer.WriteStartElementAsync(null, "Relationship", PackageRelationships).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Id", null, part.Name).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Type", null, part.Relationship).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Target", null, "docProps/" + part.Name + ".xml").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await images.WriteThumbnailRelationshipAsync(writer).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("[Content_Types].xml", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Types", ContentTypes).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "Default", ContentTypes).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "Extension", null, "rels").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "ContentType", null, "application/vnd.openxmlformats-package.relationships+xml").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await rdf.WriteContentTypesAsync(writer).ConfigureAwait(false);
            if (styles.Theme is not null) { await DocumentTheme.WriteContentTypeAsync(writer, "word").ConfigureAwait(false); }
            foreach (var part in properties.Parts)
            {
                await writer.WriteStartElementAsync(null, "Override", ContentTypes).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/docProps/" + part.Name + ".xml").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, part.ContentType).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            foreach (var (part, type) in new[] { ("document", "document.main"), ("styles", "styles"), ("numbering", "numbering") })
            {
                if (part == "numbering" && !numbering.HasParts) { continue; }
                await writer.WriteStartElementAsync(null, "Override", ContentTypes).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/word/" + part + ".xml").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, "application/vnd.openxmlformats-officedocument.wordprocessingml." + type + "+xml").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await images.WriteThumbnailContentTypeAsync(writer).ConfigureAwait(false);
            foreach (var image in images.Parts.Concat(images.GeneratedParts))
            {
                await writer.WriteStartElementAsync(null, "Override", ContentTypes).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/word/" + image.Part).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, image.Media).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            foreach (var font in fonts.Parts)
            {
                await writer.WriteStartElementAsync(null, "Override", ContentTypes).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/word/" + font.Part).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, "application/x-font-ttf").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (pages.Stories.Any)
            {
                await StoryType("header0.xml", "header").ConfigureAwait(false); await StoryType("footer0.xml", "footer").ConfigureAwait(false);
                foreach (var story in pages.Stories.Parts) { await StoryType(story.Part, story.Footer ? "footer" : "header").ConfigureAwait(false); }
            }
            if (HasFontTable) { await StoryType("fontTable.xml", "fontTable").ConfigureAwait(false); }
            if (hasSettings) { await StoryType("settings.xml", "settings").ConfigureAwait(false); }
            if (notes.Footnotes) { await StoryType("footnotes.xml", "footnotes").ConfigureAwait(false); }
            if (notes.Endnotes) { await StoryType("endnotes.xml", "endnotes").ConfigureAwait(false); }
            if (comments.Any) { await StoryType("comments.xml", "comments").ConfigureAwait(false); }
            if (comments.AnyExtensions) { await StoryType("commentsExtended.xml", "commentsExtended").ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            async Task StoryType(string part, string type)
            {
                await writer.WriteStartElementAsync(null, "Override", ContentTypes).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/word/" + part).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, "application/vnd.openxmlformats-officedocument.wordprocessingml." + type + "+xml").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    public async Task WriteNotesAsync(OdtReader reader)
    {
        var separatorIndent = TextStyles.AutomaticIndentOverride(null, styles.AutomaticIndentCharacters(styles.Default), false);
        foreach (var endnote in new[] { false, true })
        {
            if (endnote ? !notes.Endnotes : !notes.Footnotes) { continue; }
            var kind = endnote ? "endnote" : "footnote"; var part = kind + "s.xml";
            if (notes.HasBodies(endnote) && reader.HasListHints) { await reader.VisitNotesAsync(endnote, (xml, _) => reader.ReadNoteHintsAsync(xml), respectReferenceOrder: false).ConfigureAwait(false); }
            links.SelectPart(part);
            await WritePartAsync("word/" + part, async writer =>
            {
                await Start(writer, kind + "s").ConfigureAwait(false);
                foreach (var separator in new[] { (Id: "-1", Type: "separator"), (Id: "0", Type: "continuationSeparator") })
                {
                    await Start(writer, kind).ConfigureAwait(false); await Attribute(writer, "type", separator.Type).ConfigureAwait(false); await Attribute(writer, "id", separator.Id).ConfigureAwait(false);
                    if (!endnote && notes.Separator is { } authored)
                    {
                        await authored.WriteAsync(writer, separator.Id == "0", separatorIndent, context).ConfigureAwait(false);
                        await writer.WriteEndElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    await Start(writer, "p").ConfigureAwait(false);
                    if (separatorIndent is not null)
                    { await WriteParagraphPropertiesAsync(writer, null, new(), null, null, false, null, separatorIndent, null, context).ConfigureAwait(false); }
                    await Start(writer, "r").ConfigureAwait(false); await Start(writer, separator.Type).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                if (notes.HasBodies(endnote))
                {
                    await reader.VisitNotesAsync(endnote, async (xml, note) =>
                    {
                        await Start(writer, kind).ConfigureAwait(false); await Attribute(writer, "id", Invariant(note.Id)).ConfigureAwait(false);
                        await reader.WriteNoteBodyAsync(xml, writer, note).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
                    }, respectReferenceOrder: true).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            if (notes.HasBodies(endnote)) { await WriteStoryRelationshipsAsync(part).ConfigureAwait(false); }
        }
        links.SelectPart("document");
    }

    public async Task WriteCommentsAsync(OdtReader reader)
    {
        if (!comments.Any) { return; }
        if (reader.HasListHints) { await reader.VisitCommentsAsync((xml, _) => reader.ReadNoteHintsAsync(xml)).ConfigureAwait(false); }
        links.SelectPart("comments.xml");
        await WritePartAsync("word/comments.xml", async writer =>
        {
            await Start(writer, "comments").ConfigureAwait(false);
            if (comments.AnyExtensions)
            {
                await writer.WriteAttributeStringAsync("xmlns", "w14", null, Word2010).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("mc", "Ignorable", MarkupCompatibility, "w14").ConfigureAwait(false);
            }
            await reader.VisitCommentsAsync(async (xml, comment) =>
            {
                await Start(writer, "comment").ConfigureAwait(false);
                await Attribute(writer, "id", Invariant(comment.Id)).ConfigureAwait(false);
                await Attribute(writer, "author", comment.Metadata.Author).ConfigureAwait(false);
                if (comment.Metadata.Initials is { } initials) { await Attribute(writer, "initials", initials).ConfigureAwait(false); }
                if (comment.Metadata.Date is { } date) { await Attribute(writer, "date", date).ConfigureAwait(false); }
                await reader.WriteCommentBodyAsync(xml, writer, comment).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WriteStoryRelationshipsAsync("comments.xml").ConfigureAwait(false);
        if (comments.AnyExtensions)
        {
            await WritePartAsync("word/commentsExtended.xml", async writer =>
            {
                await writer.WriteStartElementAsync("w15", "commentsEx", Word2013).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("mc", "Ignorable", MarkupCompatibility, "w15").ConfigureAwait(false);
                foreach (var comment in comments.Extended)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await writer.WriteStartElementAsync("w15", "commentEx", Word2013).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync("w15", "paraId", Word2013, CommentParagraphId(comment.Id)).ConfigureAwait(false);
                    if (comment.ReplyParentId is { } parentId)
                    { await writer.WriteAttributeStringAsync("w15", "paraIdParent", Word2013, CommentParagraphId(parentId)).ConfigureAwait(false); }
                    if (comment.Metadata.Resolved)
                    { await writer.WriteAttributeStringAsync("w15", "done", Word2013, "1").ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        links.SelectPart("document");
    }

    public static Task WriteCommentParagraphIdAsync(XmlWriter writer, int commentId)
        => writer.WriteAttributeStringAsync("w14", "paraId", Word2010, CommentParagraphId(commentId));

    private static string CommentParagraphId(int commentId)
        => (commentId + 1).ToString("X8", CultureInfo.InvariantCulture);

    private async Task WriteStoryRelationshipsAsync(string part)
    {
        if (!links.Relationships.Any() && !links.Images.Any()) { return; }
        await WritePartAsync("word/_rels/" + part + ".rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            foreach (var link in links.Relationships) { await RelationshipAsync(writer, link.Value, "hyperlink", link.Key, true).ConfigureAwait(false); }
            foreach (var image in links.Images) { await RelationshipAsync(writer, image.Relationship, "image", image.Part).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public static async Task WriteParagraphPropertiesAsync(XmlWriter writer, string? style, WordParagraphFormat format, WordListParagraph? list, WordParagraphFormat? nativeBase, bool relativeTabs, ConversionContext context)
        => await WriteParagraphPropertiesAsync(writer, style, format, list, nativeBase, relativeTabs, null, null, null, context).ConfigureAwait(false);

    public static async Task WriteParagraphPropertiesAsync(XmlWriter writer, string? style, WordParagraphFormat format, WordListParagraph? list,
        WordParagraphFormat? nativeBase, bool relativeTabs, WordRunFormat? markFont, int? firstLineCharacters,
        bool? stylePageBreakBefore, ConversionContext context)
        => await WriteParagraphPropertiesAsync(writer, style, format, list, nativeBase, relativeTabs,
            markFont is null ? null : new WordParagraphMark(markFont.WithoutGlyphEffects(), false), stylePageBreakBefore, null, null,
            (format.Before, format.After), firstLineCharacters, null, context).ConfigureAwait(false);

    public static async Task WriteParagraphPropertiesAsync(XmlWriter writer, string? style, WordParagraphFormat format, WordListParagraph? list,
        WordParagraphFormat? nativeBase, bool relativeTabs, WordParagraphMark? markFont, bool? pageBreakBefore, Func<XmlWriter, Task>? ending,
        WordRevision? revision, (int? Before, int? After) margins, int? firstLineCharacters, WordParagraphNumberingHistory? numberingHistory,
        ConversionContext context)
    {
        var borders = format.Borders;
        var inheritedBorders = nativeBase?.Borders;
        var leftIndent = format.Left;
        var rightIndent = format.Right;
        if (borders is not null || inheritedBorders is not null)
        {
            var leftInset = borders?.LeftInset(format.Direction) ?? 0;
            var inheritedLeftInset = inheritedBorders?.LeftInset(nativeBase?.Direction) ?? 0;
            var rightInset = borders?.RightInset(format.Direction) ?? 0;
            var inheritedRightInset = inheritedBorders?.RightInset(nativeBase?.Direction) ?? 0;
            if (leftIndent is not null || leftInset != inheritedLeftInset || list is not null && leftInset != 0)
            { leftIndent = WordParagraphBorders.AddInset(leftIndent, list?.Layout.Left ?? 0, leftInset, inheritedLeftInset, context); }
            if (rightIndent is not null || rightInset != inheritedRightInset)
            { rightIndent = WordParagraphBorders.AddInset(rightIndent, 0, rightInset, inheritedRightInset, context); }
            margins = (BorderSpacing(margins.Before, format.Before ?? nativeBase?.Before, borders?.TopInset ?? 0, inheritedBorders?.TopInset ?? 0, context),
                BorderSpacing(margins.After, format.After ?? nativeBase?.After, borders?.BottomInset ?? 0, inheritedBorders?.BottomInset ?? 0, context));
        }
        await Start(writer, "pPr").ConfigureAwait(false);
        var indents = (leftIndent, rightIndent);
        var pagination = await WriteBaseAsync(writer, style, format, list, nativeBase, relativeTabs, pageBreakBefore,
            margins, indents, firstLineCharacters, null, reportLayout: true, context).ConfigureAwait(false);
        if (markFont is { } paragraphMark) { await WriteRunPropertiesAsync(writer, paragraphMark.Font, null, 0, false, revision, null, !paragraphMark.Authored, false, null, context).ConfigureAwait(false); }
        else if (revision is { } mark)
        { await Start(writer, "rPr").ConfigureAwait(false); await mark.EmptyAsync(writer).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false); }
        if (ending is not null) { await ending(writer).ConfigureAwait(false); }
        if (numberingHistory is { } history && list is not null)
        {
            await history.Revision.StartAsync(writer, "pPrChange").ConfigureAwait(false);
            await Start(writer, "pPr").ConfigureAwait(false);
            await WriteBaseAsync(writer, style, format, list with { NumberingId = history.PriorId }, nativeBase,
                relativeTabs, pageBreakBefore, margins, indents, firstLineCharacters, pagination, reportLayout: false, context).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        static async ValueTask<bool?> WriteBaseAsync(XmlWriter writer, string? style, WordParagraphFormat format,
            WordListParagraph? binding, WordParagraphFormat? nativeBase, bool relativeTabs, bool? pageBreakBefore,
            (int? Before, int? After) margins, (int? Left, int? Right) indents, int? firstLineCharacters,
            bool? pagination, bool reportLayout, ConversionContext context)
        {
            if (style is not null) { await Value(writer, "pStyle", style).ConfigureAwait(false); }
            if (format.KeepNext is { } keepNext) { await Value(writer, "keepNext", keepNext ? "1" : "0").ConfigureAwait(false); }
            if (format.KeepLines is { } keepLines) { await Value(writer, "keepLines", keepLines ? "1" : "0").ConfigureAwait(false); }
            if (pageBreakBefore is { } pageBreak) { await Value(writer, "pageBreakBefore", pageBreak ? "1" : "0").ConfigureAwait(false); }
            if (reportLayout) { pagination = format.PaginationControl(context); }
            if (pagination is { } widowControl) { await Value(writer, "widowControl", widowControl ? "1" : "0").ConfigureAwait(false); }
            if (binding?.NumberingId is { } number)
            {
                await Start(writer, "numPr").ConfigureAwait(false);
                await Value(writer, "ilvl", Invariant(binding.Level)).ConfigureAwait(false);
                await Value(writer, "numId", Invariant(number)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (format.SuppressLineNumbers is { } suppress) { await Value(writer, "suppressLineNumbers", suppress ? "1" : "0").ConfigureAwait(false); }
            var borders = format.Borders;
            var inheritedBorders = nativeBase?.Borders;
            if (borders is not null || inheritedBorders is not null)
            { await WordParagraphBorders.WriteAsync(writer, borders, inheritedBorders).ConfigureAwait(false); }
            if (format.Background is { } background) { await BackgroundAsync(writer, background).ConfigureAwait(false); }
            await WordParagraphTabsWriter.WriteAsync(writer, format, nativeBase, binding, relativeTabs, reportLayout, context).ConfigureAwait(false);
            if (format.Hyphenation.Enabled is { } hyphenate) { await Value(writer, "suppressAutoHyphens", hyphenate ? "0" : "1").ConfigureAwait(false); }
            if (format.ForbiddenLineBreaks is { } forbidden) { await Value(writer, "kinsoku", forbidden ? "1" : "0").ConfigureAwait(false); }
            if (format.HangingPunctuation is { } hanging) { await Value(writer, "overflowPunct", hanging ? "1" : "0").ConfigureAwait(false); }
            if (format.AutoSpace is { } autoSpace)
            {
                await Value(writer, "autoSpaceDE", autoSpace ? "1" : "0").ConfigureAwait(false);
                await Value(writer, "autoSpaceDN", autoSpace ? "1" : "0").ConfigureAwait(false);
            }
            // Containing layouts in this profile are LTR; keep that source reset
            // distinct from explicit LTR throughout style inheritance.
            if (format.Direction is { } direction) { await Value(writer, "bidi", direction == ParagraphDirection.RightToLeft ? "1" : "0").ConfigureAwait(false); }
            if (format.SnapToGrid is { } snap) { await Value(writer, "snapToGrid", snap ? "1" : "0").ConfigureAwait(false); }
            if (margins.Before is not null || margins.After is not null || format.LineSpacing is not null)
            {
                await Start(writer, "spacing").ConfigureAwait(false);
                if (margins.Before is { } before) { await Attribute(writer, "before", Invariant(before)).ConfigureAwait(false); }
                if (margins.After is { } after) { await Attribute(writer, "after", Invariant(after)).ConfigureAwait(false); }
                if (format.LineSpacing is { } line)
                {
                    await Attribute(writer, "line", Invariant(line.Value)).ConfigureAwait(false);
                    await Attribute(writer, "lineRule", line.Rule switch { WordLineSpacingRule.Auto => "auto", WordLineSpacingRule.Exact => "exact", _ => "atLeast" }).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (indents.Left is not null || indents.Right is not null || format.FirstLine is not null || firstLineCharacters is not null)
            {
                await Start(writer, "ind").ConfigureAwait(false);
                if (indents.Left is { } left) { await Attribute(writer, "left", Invariant(left)).ConfigureAwait(false); }
                if (indents.Right is { } right) { await Attribute(writer, "right", Invariant(right)).ConfigureAwait(false); }
                if (format.FirstLine is { } first) { await Attribute(writer, first < 0 ? "hanging" : "firstLine", Math.Abs((long)first).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); }
                if (firstLineCharacters is { } characters) { await Attribute(writer, "firstLineChars", Invariant(characters)).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (format.ContextualSpacing is { } contextual) { await Value(writer, "contextualSpacing", contextual ? "1" : "0").ConfigureAwait(false); }
            if (format.Alignment is { } alignment)
            {
                // Native left/right justification mirrors with bidi; explicit logical
                // endpoints retain ODF's physical left/right alignment in RTL paragraphs.
                if (format.Direction == ParagraphDirection.RightToLeft) { alignment = alignment switch { "left" => "end", "right" => "start", _ => alignment }; }
                await Value(writer, "jc", alignment).ConfigureAwait(false);
            }
            if (format.GlyphAlignment is { } glyphAlignment) { await Value(writer, "textAlignment", glyphAlignment).ConfigureAwait(false); }
            if (format.OutlineLevel is { } outlineLevel) { await Value(writer, "outlineLvl", Invariant(outlineLevel)).ConfigureAwait(false); }
            return pagination;
        }

        static int? BorderSpacing(int? direct, int? effective, int inset, int inheritedInset, ConversionContext context)
            => direct is null && inset == inheritedInset ? null
                : WordParagraphBorders.AddInset(direct ?? effective, 0, inset, inheritedInset, context);
    }

    private static async Task BackgroundAsync(XmlWriter writer, WordBackground background)
    {
        await Start(writer, "shd").ConfigureAwait(false);
        await Attribute(writer, "val", background.Color is null ? "nil" : "clear").ConfigureAwait(false);
        if (background.Color is { } color) { await Attribute(writer, "fill", color).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public static async Task WriteRunPropertiesAsync(XmlWriter writer, WordRunFormat format, string? style, ConversionContext context)
        => await WriteRunPropertiesAsync(writer, format, style, 0, false, null, false, context).ConfigureAwait(false);

    private async Task WriteWriterHeadingsAsync(XmlWriter writer, WriterHeadingDefaults headings)
    {
        // The ordinary Writer heading pool has local size and spacing; its font still follows Heading.
        for (var level = 0; level < WriterHeadingDefaults.LevelCount; level++)
        {
            var (size, before, after, italic) = level switch
            {
                0 => (36, 240, 120, false),
                1 => (32, 200, 120, false),
                2 => (28, 140, 120, false),
                3 => (26, 120, 120, true),
                4 => (24, 120, 60, false),
                5 => (24, 60, 60, true),
                6 => (20, 60, 60, false),
                7 => (20, 60, 60, true),
                _ => (18, 60, 60, false)
            };
            await WriteStyle(WriterHeadingDefaults.HeadingId(level), WriterHeadingDefaults.HeadingName(level),
                new() { OutlineLevel = level, Before = before, After = after },
                new(headings.NumberingId, level, headings.Outline.Levels[level].Layout), size, true, italic).ConfigureAwait(false);
        }
        await WriteStyle("Title", "Title", new() { Alignment = "center" }, null, 56, true, false).ConfigureAwait(false);
        await WriteStyle("Subtitle", "Subtitle", new() { Alignment = "center", Before = 60, After = 120 },
            null, 36, false, false).ConfigureAwait(false);

        async Task WriteStyle(string id, string name, WordParagraphFormat paragraph, WordListParagraph? list, int size, bool bold, bool italic)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await StartWriterEditingStyleAsync(writer, id, name, headings.Parent, headings.Next).ConfigureAwait(false);
            await WriteParagraphPropertiesAsync(writer, null, paragraph, list, null, styles.RelativeTabs, context).ConfigureAwait(false);
            var fontSize = new OdtFontSize(size, FontSizeKind.Absolute);
            await WriteStyleRunPropertiesAsync(writer, new()
            {
                Size = fontSize, ComplexSize = fontSize, Bold = bold ? true : null, ComplexBold = bold ? true : null,
                Italic = italic ? true : null, ComplexItalic = italic ? true : null
            }).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    private static async Task StartWriterEditingStyleAsync(XmlWriter writer, string id, string name, string parent, string? next)
    {
        await Start(writer, "style").ConfigureAwait(false);
        await Attribute(writer, "type", "paragraph").ConfigureAwait(false);
        await Attribute(writer, "styleId", id).ConfigureAwait(false);
        await Value(writer, "name", name).ConfigureAwait(false);
        await Value(writer, "basedOn", parent).ConfigureAwait(false);
        if (next is not null) { await Value(writer, "next", next).ConfigureAwait(false); }
        await Start(writer, "qFormat").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private Task WriteStyleRunPropertiesAsync(XmlWriter writer, WordRunFormat format)
    {
        // A single strike cannot clear an inherited double strike without writing both
        // native switches. When the source uses double strikes, resolve both on runs.
        if (styles.HasDoubleStrikethrough) { format = format with { Strike = default }; }
        return WriteRunPropertiesAsync(writer, format.WithoutGlyphEffects(), null, 0, false, null, null, true, false, null, context);
    }

    public static Task WriteRunPropertiesAsync(XmlWriter writer, WordRunFormat format, string? style, int baseline, bool superscript,
        WordTextCombination? combination, bool complexScript, ConversionContext context)
        => WriteRunPropertiesAsync(writer, format, style, baseline, superscript, null, combination, false, complexScript, null, context);

    public static Task WriteRunPropertiesAsync(XmlWriter writer, WordRunFormat format, string? style, int baseline, bool superscript,
        WordTextCombination? combination, bool complexScript, WordRunHistory? history, ConversionContext context)
        => WriteRunPropertiesAsync(writer, format, style, baseline, superscript, null, combination, false, complexScript, history, context);

    private static async Task WriteRunPropertiesAsync(XmlWriter writer, WordRunFormat format, string? style, int baseline, bool superscript,
        WordRevision? revision, WordTextCombination? combination, bool styleDefinition, bool complexScript, WordRunHistory? history, ConversionContext context)
    {
        var opacity = format.Opacity;
        if (format.HasUnboundOpacity)
        {
            context.Unsupported("Text opacity without a bound foreground color has no native fill mapping; opacity is omitted.");
            opacity = null;
        }
        var outline = format.Outline == true;
        var relief = format.Relief is WordFontRelief.Embossed or WordFontRelief.Engraved;
        var shadow = format.Shadow?.Resolve(format, context);
        if (relief && opacity is not null)
        {
            context.Unsupported("Word text opacity suppresses native relief; opacity and any outline are retained.");
            relief = false;
        }
        if (relief && outline)
        {
            context.Unsupported("Word cannot combine native text outline and relief on the same run; the relief is retained.");
            outline = false;
        }
        if (relief && shadow is not null)
        {
            context.Unsupported("Word text shadows suppress native relief. The relief is retained and the shadow is omitted.");
            shadow = null;
        }
        var modernOutline = outline && (opacity is not null || shadow is not null);
        baseline = ValidateBaseline((long)baseline + (combination?.Raise ?? 0), context);
        var size = format.Size;
        var complexSize = format.ComplexSize;
        string? vertical = superscript ? "superscript" : null;
        var explicitPosition = format.Position is not null;
        if (format.Position is { } position)
        {
            if (position.Automatic) { vertical = position.Alignment; }
            else if (!position.NeedsFont) { vertical = "baseline"; }
            else if (size is { } basis)
            {
                baseline = ValidateBaseline((long)baseline + position.ResolveOffset(basis, context), context);
                size = position.ResolveHeight(basis, context);
                complexSize = complexSize is { } complex ? position.ResolveHeight(complex, context) : null;
                vertical = "baseline";
            }
            else
            {
                context.Unsupported("Explicit text position or height without a bound font size has no native mapping; inherited placement and size are retained.");
                explicitPosition = false;
            }
        }
        await Start(writer, "rPr").ConfigureAwait(false);
        if (opacity is not null || shadow is not null)
        {
            await writer.WriteAttributeStringAsync("xmlns", "w14", null, Word2010).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("mc", "Ignorable", MarkupCompatibility, "w14").ConfigureAwait(false);
        }
        if (style is not null) { await Value(writer, "rStyle", style).ConfigureAwait(false); }
        // Word needs an explicit East Asian face to break combined CJK text into two lines.
        await WriteRunFontsAsync(writer, format.Font, format.AsianFont ?? (combination is not null ? format.Font : null),
            format.ComplexFont, context).ConfigureAwait(false);
        if (format.Bold is { } bold) { await Value(writer, "b", bold ? "1" : "0").ConfigureAwait(false); }
        if (format.ComplexBold is { } complexBold) { await Value(writer, "bCs", complexBold ? "1" : "0").ConfigureAwait(false); }
        if (format.Italic is { } italic) { await Value(writer, "i", italic ? "1" : "0").ConfigureAwait(false); }
        if (format.ComplexItalic is { } complexItalic) { await Value(writer, "iCs", complexItalic ? "1" : "0").ConfigureAwait(false); }
        // All Caps takes precedence over inherited Small Caps in Word. The two
        // elements are mutually exclusive on the run, even for an explicit reset.
        if (format.TextTransform == OdtTextTransform.Uppercase && format.SmallCaps != true)
        { await Value(writer, "caps", "1").ConfigureAwait(false); }
        else if (format.SmallCaps is { } smallCaps) { await Value(writer, "smallCaps", smallCaps ? "1" : "0").ConfigureAwait(false); }
        if (format.Strike.Resolve(styleDefinition, context) is { } strike)
        {
            var property = strike == OdfLineType.Double ? "dstrike" : "strike";
            await Value(writer, property, strike == OdfLineType.None ? "0" : "1").ConfigureAwait(false);
        }
        if (relief)
        {
            await Value(writer, format.Relief == WordFontRelief.Embossed ? "emboss" : "imprint", "1").ConfigureAwait(false);
        }
        else if (outline && !modernOutline) { await Value(writer, "outline", "1").ConfigureAwait(false); }
        if (format.Hidden is { } hidden) { await Value(writer, "vanish", hidden ? "1" : "0").ConfigureAwait(false); }
        if (format.AutomaticColor == true) { await Value(writer, "color", "auto").ConfigureAwait(false); }
        else if (format.Color is { } color) { await Value(writer, "color", color).ConfigureAwait(false); }
        else if (format.AutomaticColor == false) { await Value(writer, "color", "000000").ConfigureAwait(false); }
        if ((combination?.Tracking ?? format.CharacterSpacing) is { } spacing) { await Value(writer, "spacing", Invariant(spacing)).ConfigureAwait(false); }
        if (combination?.WidthScale is { } scale) { await Value(writer, "w", Invariant(scale)).ConfigureAwait(false); }
        // ODF uses a Boolean; native kerning is a size threshold. Every admitted font
        // is 1–1638 pt, so 1 pt enables it and 1638.5 pt disables it without relying
        // on the reader-specific interpretation of a zero threshold.
        if (format.Kerning is { } kerning) { await Value(writer, "kern", kerning ? "2" : "3277").ConfigureAwait(false); }
        if (baseline != 0 || explicitPosition) { await Value(writer, "position", Invariant(baseline)).ConfigureAwait(false); }
        if (size is { } latinHeight) { await Value(writer, "sz", Invariant(latinHeight.HalfPoints)).ConfigureAwait(false); }
        if (complexSize is { } complexHeight) { await Value(writer, "szCs", Invariant(complexHeight.HalfPoints)).ConfigureAwait(false); }
        var (underline, underlineColor) = format.Underline.Resolve(styleDefinition, context);
        if (underline is not null || underlineColor is not null)
        {
            await Start(writer, "u").ConfigureAwait(false);
            if (underline is not null) { await Attribute(writer, "val", underline).ConfigureAwait(false); }
            if (underlineColor is not null) { await Attribute(writer, "color", underlineColor).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (format.Background is { } background) { await BackgroundAsync(writer, background).ConfigureAwait(false); }
        if (vertical is not null) { await Value(writer, "vertAlign", vertical).ConfigureAwait(false); }
        if (complexScript) { await Value(writer, "cs", "1").ConfigureAwait(false); }
        var emphasis = format.Emphasis ?? (format.AsianEmphasis is not null ? WordEmphasis.None : (WordEmphasis?)null);
        if (emphasis is { } markStyle)
        {
            await Value(writer, "em", markStyle switch
            {
                WordEmphasis.Dot => "dot", WordEmphasis.Circle => "circle", WordEmphasis.Comma => "comma",
                WordEmphasis.UnderDot => "underDot", _ => "none"
            }).ConfigureAwait(false);
        }
        if (format.LatinLanguage.Value is not null || format.AsianLanguage.Value is not null || format.ComplexLanguage.Value is not null)
        {
            await Start(writer, "lang").ConfigureAwait(false);
            if (format.LatinLanguage.Value is { } latin) { await Attribute(writer, "val", latin).ConfigureAwait(false); }
            if (format.AsianLanguage.Value is { } asian) { await Attribute(writer, "eastAsia", asian).ConfigureAwait(false); }
            if (format.ComplexLanguage.Value is { } complex) { await Attribute(writer, "bidi", complex).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (combination is { } group)
        {
            await Start(writer, "eastAsianLayout").ConfigureAwait(false);
            await Attribute(writer, "id", Invariant(group.Id)).ConfigureAwait(false);
            await Attribute(writer, "combine", "1").ConfigureAwait(false);
            if (group.Brackets is { } pair) { await Attribute(writer, "combineBrackets", pair).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (revision is { } mark) { await mark.EmptyAsync(writer).ConfigureAwait(false); }
        if (shadow is { } effect) { await WriteTextShadowAsync(writer, effect).ConfigureAwait(false); }
        if (opacity is not null || modernOutline)
        { await WriteTextPaintAsync(writer, format, opacity ?? 100000, modernOutline).ConfigureAwait(false); }
        if (history is { } prior)
        {
            await prior.Revision.StartAsync(writer, "rPrChange").ConfigureAwait(false);
            if (prior.StyleOnly)
            {
                // Writer can copy direct properties from an inserted run's snapshot into
                // the live run on save. Keep the prior properties in their named style.
                await Start(writer, "rPr").ConfigureAwait(false);
                await Value(writer, "rStyle", prior.Style).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            else { await WriteRunPropertiesAsync(writer, prior.Font, prior.Style, 0, false, null, prior.ComplexScript, context).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WriteTextShadowAsync(XmlWriter writer, WordTextShadow shadow)
    {
        await writer.WriteStartElementAsync("w14", "shadow", Word2010).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "blurRad", Word2010, Invariant(shadow.Blur)).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "dist", Word2010, Invariant(shadow.Distance)).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "dir", Word2010, Invariant(shadow.Direction)).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "sx", Word2010, "100000").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "sy", Word2010, "100000").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "algn", Word2010, "ctr").ConfigureAwait(false);
        await writer.WriteStartElementAsync("w14", "srgbClr", Word2010).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "val", Word2010, shadow.Color).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static Task WriteTextPaintAsync(XmlWriter writer, WordRunFormat format, int opacity, bool outline)
    {
        // LibreOffice's automatic-color sentinel serializes as zero opacity, not invisible text.
        // Word's w14:alpha uses transparency, unlike DrawingML's image opacity multiplier.
        var transparency = format.AutomaticColor == true && opacity == 0 ? 0 : 100000 - opacity;
        return WriteTextPaintAsync(writer, format.Color ?? "000000", transparency, format.AutomaticColor == true, outline);
    }

    internal static async Task WriteRunFontsAsync(XmlWriter writer, string? latin, string? asian, string? complex, ConversionContext context)
    {
        if (latin is null && asian is null && complex is null) { return; }
        // Word limits the individual rFonts attributes to 31 UTF-16 code units.
        if (latin?.Length > 31 || asian?.Length > 31 || complex?.Length > 31)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                "A Word run font name exceeds 31 UTF-16 code units.");
        }
        await Start(writer, "rFonts").ConfigureAwait(false);
        if (latin is not null)
        {
            await Attribute(writer, "ascii", latin).ConfigureAwait(false);
            await Attribute(writer, "hAnsi", latin).ConfigureAwait(false);
        }
        if (asian is not null) { await Attribute(writer, "eastAsia", asian).ConfigureAwait(false); }
        if (complex is not null) { await Attribute(writer, "cs", complex).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    internal static async Task WriteTextPaintAsync(XmlWriter writer, string color, int transparency, bool automatic, bool outline)
    {
        await writer.WriteStartElementAsync("w14", outline ? "textOutline" : "textFill", Word2010).ConfigureAwait(false);
        // The modern stroke uses the same 0.14 pt width as Word's legacy outline.
        if (outline) { await writer.WriteAttributeStringAsync("w14", "w", Word2010, "1778").ConfigureAwait(false); }
        await writer.WriteStartElementAsync("w14", "solidFill", Word2010).ConfigureAwait(false);
        await writer.WriteStartElementAsync("w14", automatic ? "schemeClr" : "srgbClr", Word2010).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("w14", "val", Word2010, automatic ? "phClr" : color).ConfigureAwait(false);
        // The default solid fill is opaque. Leaving the automatic selector untransformed
        // also lets Writer resolve it against the background when Word requests zero transparency.
        if (!automatic || outline || transparency != 0)
        {
            await writer.WriteStartElementAsync("w14", "alpha", Word2010).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("w14", "val", Word2010, Invariant(transparency)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (outline)
        {
            await writer.WriteStartElementAsync("w14", "textFill", Word2010).ConfigureAwait(false);
            await writer.WriteStartElementAsync("w14", "noFill", Word2010).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    public static Task Start(XmlWriter writer, string element) => writer.WriteStartElementAsync("w", element, Main);
    public static int ValidateBaseline(long halfPoints, ConversionContext context)
    {
        if (halfPoints is < -MaximumBaselineHalfPoints or > MaximumBaselineHalfPoints)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The run baseline offset exceeds the 22-inch compatibility profile."); }
        return (int)halfPoints;
    }
    public static string AsianStyleId(string? id) => id is null ? "ADefault" : "A" + id;
    public static string ContextualStyleId(string? id) => id is null ? "CDefault" : "C" + id;
    public static Task Attribute(XmlWriter writer, string name, string value) => writer.WriteAttributeStringAsync("w", name, Main, value);
    public static async Task Value(XmlWriter writer, string name, string value)
    {
        await Start(writer, name).ConfigureAwait(false);
        await Attribute(writer, "val", value).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task RelationshipAsync(XmlWriter writer, string id, string type, string target)
        => await RelationshipAsync(writer, id, type, target, false).ConfigureAwait(false);

    private static Task RelationshipAsync(XmlWriter writer, string id, string type, string target, bool external)
        => RelationshipTypeAsync(writer, id, Relationships + "/" + type, target, external);

    private static async Task RelationshipTypeAsync(XmlWriter writer, string id, string type, string target, bool external)
    {
        await writer.WriteStartElementAsync(null, "Relationship", PackageRelationships).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Id", null, id).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Type", null, type).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Target", null, target).ConfigureAwait(false);
        if (external) { await writer.WriteAttributeStringAsync(null, "TargetMode", null, "External").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private async Task WritePartAsync(string name, Func<XmlWriter, Task> write)
    {
        context.Part = name;
        using var memory = context.Reserve(budget, 192 * 1024);
        await using var stream = await archive.OpenPartAsync(name).ConfigureAwait(false);
        await using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false,
            Indent = false, NewLineHandling = NewLineHandling.Entitize
        });
        await writer.WriteStartDocumentAsync().ConfigureAwait(false);
        await write(writer).ConfigureAwait(false);
        await writer.WriteEndDocumentAsync().ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
