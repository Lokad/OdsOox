using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class OdtReader(OdfPackage package, TextStyles styles, TextNumbering numbering, DocumentTableStyles tables, DocumentGraphicStyles graphics, DocumentPageStyles pages, DocumentFonts fonts, PackageImages images, DocumentLinks links, DocumentProperties properties, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private OdtListReader lists = new(styles, numbering, tables, graphics, pages, false, context);
    private DocumentHeadings headings = new(numbering, budget, context);
    private readonly DocumentLayouts layouts = new(pages, styles, tables, budget, context);
    private readonly DocumentTemporalStyles temporal = new(budget, context);
    private NumberedRestart? numberedRestart;

    private readonly DocumentIndexes indexes = new(styles, numbering, properties.Generator, budget, context);
    private readonly TextCombinationIds combinationIds = new(context);
    private readonly DocumentPlanningNeeds contentNeeds = new();
    private readonly DocumentPlanningNeeds storyNeeds = new();
    private DocumentConnectorPlacements? connectorPlacements;
    private readonly IMemoryReservation sectionMemory = context.Reserve(budget, 0);
    private readonly Queue<WordDrawingFrame> pendingImages = [];
    private WordStyleFormat inherited = WordStyleFormat.Empty;
    private bool suppressIdentities;
    private bool lastBlockIsParagraph;
    private bool bodyBlockSeen;
    private int cellDepth;
    private int sectionDepth;
    private bool stylesDocument;
    private bool formModeDeclared;
    private bool ignoreNumberedFirstLineIndent;
    private bool applyParagraphMarkFormatToNumbering;
    private bool useBreakFontForTerminalLine;
    private bool useMarkFontForTerminalLine;
    private bool hiddenMarkPerLineProperties;
    private bool noGapAfterNoteNumber;
    private bool footnotesAtPageEnd;
    private bool separateEndnotePages;
    private bool keepPageStorySpacing;
    private bool expandTextFramesForMultipleParagraphs;
    private bool checkDrawingLayoutForJustification;
    private int? pageStoryWidth;
    private int? namedMinimumStoryDepth;
    private bool pageStoryIsFooter;
    private int textBoxBlockCount;
    private bool textBoxHasTable;
    private bool textBoxHasLineBreak;
    private XmlSourcePosition? finalPageStoryParagraph;
    private bool retainFieldCaches;
    private bool emptyDatabaseFieldsHideParagraphs;
    private bool checkFrameOffsets;
    private bool? considerWrapOnObjectPosition;
    private bool hasUnqualifiedWrapPosition;
    private bool forceTopAlignmentInCell;
    private bool hasVerticallyAlignedCell;
    private bool hasUnboundedThroughDrawing;
    private bool hasUnqualifiedNativeCellAnchor;
    private bool needsTopAlignmentForThroughDrawing;
    private bool needsTopAlignmentForWrappedDrawing;
    private TableCellLayout cellLayout;
    private bool useFormerObjectPositioning;
    private bool checkFormerTextWrapping;
    private bool hasUnqualifiedFormerTextWrapping;
    private DrawingPolicies unqualifiedDrawingPolicies;
    private bool checkFloatingPictureClipping;
    private bool noClippingWithWrapPolygon;
    private bool hasDrawingBehindText;
    private bool hasBodyDrawingBehindText;
    private bool readingReferencedPageStory;
    private bool hasReferencedPageStoryContent;
    private bool hasParagraphOrCellShading;
    private string? tableOrRowFillPart;
    private bool hasUnqualifiedFloatingPictureClipping;
    private bool? tableRowKeep;
    private bool hasUnqualifiedTableRowKeep;
    private bool? rowHeightIncludesBorders;
    private bool hasUnqualifiedRowHeightPolicy;
    private bool checkWhitespaceLineHeight;
    private bool hasUnqualifiedWhitespaceLineHeight;
    private bool? ignoreHiddenTextLineHeight;
    private bool hasUnqualifiedHiddenTextLineHeight;
    private TabPlacementPolicy tabPlacement;
    private TabPlacementPolicy unqualifiedTabPlacement;
    private RowKeepCell? rowKeepCell;
    private bool hasFormerParagraphOrigin;
    private bool? doNotCaptureDrawingsOnPage;
    private bool disableOffPagePositioning;
    private PageCaptureNeeds pageCaptureNeeds;
    private bool hasTable;
    private byte floatingDrawings;
    private bool hasWrappingDrawing;
    private bool hasTextRelativeDrawing;
    private bool hasParagraphRelativeThroughDrawing;
    private bool hasSquareWrappedFrame;
    private bool hasNegativeWrappedParagraphOffset;
    private bool hasInlineDrawingWithVariableLineHeight;
    private HiddenMarkJoin? pendingHiddenMark;
    public DocumentNotes Notes { get; } = new(budget, context, properties.Generator);
    public DocumentComments Comments { get; } = new(budget, context);
    public DocumentRevisions Revisions { get; } = new(budget, context, null);
    private DocumentRevisions? pageRevisions;
    private bool revisionProtectionEnablesTracking;
    private DocumentRevisions CurrentRevisions => pageRevisions ?? Revisions;
    private DocumentRevisions? ParagraphRevisions => commentBody || textBoxStory ? null : stylesDocument ? pageRevisions : Revisions;
    public DocumentVariables Variables { get; } = new(links, budget, context);
    public bool HasProtectedSections => layouts.HasProtectedSections;
    public bool HasNativeTextCombinations => combinationIds.Any;
    public bool HasWriterBuiltInStyleProfile => properties.Generator?.StartsWith("LibreOffice/26.8.", StringComparison.Ordinal) == true;
    public bool SupportsNewNoteGeometry => layouts.SingleSection && layouts.Final?.Page.LinePitch is null
        && !pages.HasUnmappedPageWritingMode;
    public bool SupportsNewNoteMinimumLine => SupportsNewNoteGeometry && !layouts.MultipleColumns;
    public IReadOnlyList<DocumentIndexEntryStyle?> IndexEntryStyles => indexes.EntryStyles;
    public bool PageWideFootnotes { get; private set; }
    private DocumentNote? noteBody;
    private int noteChangeMarkerDepth;
    private DocumentComment? currentComment;
    private bool commentBody => currentComment is not null;
    private bool textBoxStory;
    private (int Depth, TextBoxLineInheritance Mode)? namedLineTextBox;
    private LinkedTextFrames? linkedFrames;
    private TextFrameBindings? frameBindings;
    private bool noteMarkerPending;
    private bool historicalNoteLists;
    private bool canKeepResolvedCommentThread;
    private bool canKeepLegacyMixedRange;
    private bool hasInlineEquation;
    private RevisionSource? deletionBody;
    private ParagraphContinuation? previousParagraph;
    public async Task ReadStylesAsync(DocumentSettings settings)
    {
        revisionProtectionEnablesTracking = settings.ProtectionEnablesTracking;
        footnotesAtPageEnd = settings.FootnotesAtPageEnd;
        separateEndnotePages = settings.SeparateEndnotePages;
        styles.AutomaticIndentIgnoresLineSpacing = settings.AutomaticIndentIgnoresLineSpacing;
        styles.InvertParagraphBorderSpacing = settings.InvertBorderSpacing == true;
        formModeDeclared = settings.HasFormProtectionMode;
        ignoreNumberedFirstLineIndent = settings.IgnoreNumberedFirstLineIndent;
        applyParagraphMarkFormatToNumbering = settings.ApplyParagraphMarkFormatToNumbering;
        useBreakFontForTerminalLine = settings.UseBreakFontForTerminalLine;
        useMarkFontForTerminalLine = settings.UseMarkFontForTerminalLine;
        hiddenMarkPerLineProperties = settings.HiddenParagraphMarkPerLineProperties;
        noGapAfterNoteNumber = settings.NoGapAfterNoteNumber;
        keepPageStorySpacing = settings.HeaderSpacingBelowLastParagraph;
        expandTextFramesForMultipleParagraphs = settings.FrameAutowidthWithMoreParagraphs;
        checkDrawingLayoutForJustification = settings.ShrinkJustifiedLines == true;
        checkFrameOffsets = settings.AddFrameOffsets.HasValue || settings.AddVerticalFrameOffsets.HasValue;
        considerWrapOnObjectPosition = settings.ConsiderWrapOnObjectPosition;
        forceTopAlignmentInCell = settings.ForceTopAlignmentInCellWithFloatingAnchor && considerWrapOnObjectPosition == true;
        useFormerObjectPositioning = settings.UsesFormerObjectPositioning;
        checkFormerTextWrapping = settings.UseFormerTextWrapping.HasValue;
        checkFloatingPictureClipping = settings.HasFloatingPictureClippingPolicy;
        noClippingWithWrapPolygon = settings.NoClippingWithWrapPolygon;
        tableRowKeep = settings.TableRowKeep;
        rowHeightIncludesBorders = settings.RowHeightIncludesBorders;
        checkWhitespaceLineHeight = settings.HasWhitespaceLineHeightPolicy;
        ignoreHiddenTextLineHeight = settings.IgnoreHiddenCharsForLineCalculation;
        tabPlacement = settings.TabPlacement;
        doNotCaptureDrawingsOnPage = settings.DoNotCaptureDrawingsOnPage(properties.Generator);
        disableOffPagePositioning = settings.DisableOffPagePositioning;
        emptyDatabaseFieldsHideParagraphs = settings.EmptyDatabaseFieldsHideParagraphs;
        contentNeeds.CheckFieldRefresh = storyNeeds.CheckFieldRefresh = settings.FieldAutoUpdate.HasValue;
        contentNeeds.CheckHiddenTextPrinting = storyNeeds.CheckHiddenTextPrinting = settings.PrintHiddenText;
        contentNeeds.CheckFormControlPrinting = storyNeeds.CheckFormControlPrinting = settings.SkipFormControls;
        contentNeeds.CheckPlaceholderPrinting = storyNeeds.CheckPlaceholderPrinting = settings.PrintTextPlaceholders;
        using var drawingPolicies = settings.DrawingPolicies != DrawingPolicies.None
            ? new DocumentDrawingPolicies(settings.DrawingPolicies, graphics, budget, context) : null;
        var checkInlineMath = settings.HasMathBaselineAlignment && !package.HasEquationParts;
        var writer = properties.Generator?.StartsWith("LibreOffice/", StringComparison.Ordinal) == true;
        var styleReader = StyleReader();
        var hasMasterStyles = package.Contains("styles.xml")
            && await ReadStylePartAsync("styles.xml", true, writer, styleReader, drawingPolicies, checkInlineMath).ConfigureAwait(false);
        await ReadStylePartAsync("content.xml", false, writer, styleReader, drawingPolicies, checkInlineMath).ConfigureAwait(false);
        styles.ReleasePlainSystemFontFaces();
        Comments.PrepareHistoricalAnchors(links);
        Comments.PrepareReplies();
        styleReader.CheckDefaultHyphenationLimits();
        if (separateEndnotePages && Notes.HasBodies(true)) { ReportSeparateEndnotePages(); }
        if (settings.PrintHiddenText && (styleReader.HasHiddenText || contentNeeds.HasHiddenText || storyNeeds.HasHiddenText))
        { UnsupportedSetting("PrintHiddenText=true can print hidden content and has no per-document Word mapping. Lossy conversion retains supported hidden content and uses Word's print preference."); }
        if (settings.HasAnnotationPrintPolicy && Comments.HasSourceAnnotations)
        { UnsupportedSetting("PrintAnnotationMode sets comment inclusion and placement for Writer printing. Lossy conversion retains supported comments and uses Word's print markup settings."); }
        if (contentNeeds.HasFormControls || storyNeeds.HasFormControls)
        { UnsupportedSetting("PrintControls=false can suppress form controls in Writer printing. Form controls and their print behavior have no qualified mapping."); }
        if (contentNeeds.HasTextPlaceholders || storyNeeds.HasTextPlaceholders)
        { UnsupportedSetting("PrintTextPlaceholder=true includes placeholder text in Writer printing. Text placeholders and their print behavior have no qualified mapping."); }
        if (settings.HasUrlHyphenationPolicy && styles.AutomaticHyphenation)
        {
            var part = context.Part; context.Part = "settings.xml";
            try { context.Unsupported("HyphenateURLs can change URL breaks when paragraph styles enable automatic hyphenation. Lossy conversion retains the text, links and native Word hyphenation."); }
            finally { context.Part = part; }
        }
        if (settings.InvertBorderSpacing.HasValue && styleReader.HasParagraphBorderSpacing)
        {
            var part = context.Part; context.Part = "settings.xml";
            try { context.Unsupported("InvertBorderSpacing can change the text inset of paragraphs with borders, padding or shadows. Lossy conversion omits the unmapped paragraph layout."); }
            finally { context.Part = part; }
        }
        if (settings.HasMathBaselineAlignment && (package.HasEquationParts || hasInlineEquation))
        {
            var part = context.Part; context.Part = "settings.xml";
            try { context.Unsupported("MathBaselineAlignment has no qualified Word editing policy for documents with equations. Lossy conversion uses native Word math alignment."); }
            finally { context.Part = part; }
        }
        if (settings.FieldAutoUpdate is { } automatic) { ApplyFieldRefreshPolicy(automatic); }
        var stylePart = context.Part;
        await fonts.PrepareAsync().ConfigureAwait(false);
        context.Part = stylePart;
        Revisions.Prepare();
        if (writer && Revisions.HasMoveCandidates)
        { await package.ReadNestedPartAsync("content.xml", Revisions.PlanParagraphMoveAsync).ConfigureAwait(false); }
        styles.Prepare(settings.TabsRelativeToIndent, hasMasterStyles);
        pages.LineNumbering?.Prepare(styles, HasWriterBuiltInStyleProfile, context);
        styles.PrepareWordNames(budget);
        Notes.Prepare(styles);
        numbering.Prepare(settings.ShowsEmptyListSuffix, settings.UseOldNumbering,
            settings.ListLabelAlignmentIgnoresDirection(properties.Generator), settings.TabAtListIndent,
            settings.UnbreakableNumberings == false);
        // Certify the layout before writing the comment anchors.
        // A body table alone does not require legacy drawing layout for the mode-15 profile.
        var canKeepThreadLayout = !settings.KeepsPageStartSpacing && !styles.HasPositiveHyphenationZoneDeclaration
            && (settings.TabAtListIndent || !numbering.UsesExplicitListTabs)
            && !contentNeeds.HasDrawing && !storyNeeds.HasTableOrDrawing;
        canKeepResolvedCommentThread = canKeepThreadLayout && settings.ShrinkJustifiedLines == true && !settings.RequiresLegacyLeading;
        canKeepLegacyMixedRange = canKeepThreadLayout && settings.ShrinkJustifiedLines == false && settings.RequiresLegacyLeading
            && !(settings.FootnotesAtPageEnd && Notes.HasBodies(false)) && !contentNeeds.HasTableOrDrawing && !contentNeeds.Lists
            && !contentNeeds.Regions && !contentNeeds.PageSequence;
        tables.Prepare();
        graphics.Prepare();
        unqualifiedDrawingPolicies = drawingPolicies?.ApplicablePolicies() ?? DrawingPolicies.None;
        var writerParagraphBackground = settings.HasPageBackgroundPrintPolicy || writer
            ? styles.Default.Paragraph.Background?.Color : null;
        pages.Prepare(contentNeeds.PageSequence, writerParagraphBackground);
        if (styleReader.HasWriterHeadingTenStyle)
        {
            // Validate actual uses before streaming a package with the bounded style fallback.
            var part = context.Part;
            try
            {
                context.Part = "content.xml";
                await using (var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false))
                await using (var xml = new XmlPart(stream, budget, context))
                { await CheckHeadingTenUseAsync(xml, false).ConfigureAwait(false); }
                await VisitStoriesAsync((xml, _) => CheckHeadingTenUseAsync(xml, true)).ConfigureAwait(false);
            }
            finally { context.Part = part; }
        }
        links.Prepare();
        if (contentNeeds.PageSequence) { await PlanLayoutsAsync().ConfigureAwait(false); }
        if (contentNeeds.TextBoxChains || storyNeeds.TextBoxChains)
        {
            linkedFrames = new(budget, context);
            if (contentNeeds.TextBoxChains)
            {
                context.Part = "content.xml";
                await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
                await using var xml = new XmlPart(stream, budget, context);
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (xml.Is(OdfPackage.Office, "body") && xml.Reader.Depth == 1)
                    {
                        int? explicitPageCount = contentNeeds.PageSequence ? layouts.ExplicitPages.Count : null;
                        await linkedFrames.PlanAsync(xml, "document", true, explicitPageCount, graphics).ConfigureAwait(false);
                        break;
                    }
                    if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.Depth == 1) { await xml.SkipElementAsync().ConfigureAwait(false); }
                }
            }
            if (storyNeeds.TextBoxChains)
            { await VisitStoriesAsync((xml, story) => linkedFrames.PlanAsync(xml, story.Part, false, null, graphics)).ConfigureAwait(false); }
        }
        if (links.HasIndexes)
        {
            context.Part = "content.xml";
            await using (var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false))
            await using (var xml = new XmlPart(stream, budget, context))
            { await indexes.PlanAsync(xml, false, contentNeeds.NamedIndexSources, contentNeeds.MixedIndexSources, contentNeeds.IndexEntryTemplates).ConfigureAwait(false); }
            await VisitStoriesAsync((xml, _) => indexes.PlanAsync(xml, true, contentNeeds.NamedIndexSources,
                contentNeeds.MixedIndexSources, contentNeeds.IndexEntryTemplates)).ConfigureAwait(false);
            indexes.PrepareFields();
        }
        if (contentNeeds.Variables)
        {
            context.Part = "content.xml";
            await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
            await using var xml = new XmlPart(stream, budget, context);
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Is(OdfPackage.Office, "text") && xml.Reader.Depth == 2)
                {
                    await Variables.ScanAsync(xml, false, Comments).ConfigureAwait(false);
                    break;
                }
                if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
            }
        }
        if (storyNeeds.Variables) { await VisitStoriesAsync((xml, _) => Variables.ScanAsync(xml, true, null)).ConfigureAwait(false); }
        if (contentNeeds.Variables || storyNeeds.Variables) { Variables.Prepare(); }
        if (!contentNeeds.PageSequence && (pages.HasPageSettings || styles.HasLayoutControls || tables.HasLayoutControls || contentNeeds.Regions
            || connectorPlacements is not null))
        { await PlanLayoutsAsync().ConfigureAwait(false); }
        styles.AllowNamedPageBreaks = layouts.PlainParagraphPageFlow && !pages.Stories.Any && !Revisions.HasDeclarations
            && !contentNeeds.NonBodyParagraphs && !contentNeeds.Lists && !contentNeeds.TextBoxes;
        if (settings.SkipEmptyPages && (pages.HasNumberedPageRestarts || pages.HasLeftOrRightPageLayouts))
        { UnsupportedSetting("PrintEmptyPages=false can suppress inserted blank pages and has no per-document Word mapping. Lossy conversion uses Word's native printing."); }
        if (settings.HasPageBackgroundPrintPolicy && pages.HasSelectedPagePaint)
        { UnsupportedSetting("PrintPageBackground controls source page paint and has no per-document Word mapping. Lossy conversion uses Word's background print preference."); }
        formModeDeclared |= layouts.HasProtectedSections;
        Notes.Separator = pages.FootnoteSeparator;
        styles.MultipleColumns = layouts.MultipleColumns;
        pages.LineNumbering?.PrepareDormant(styles, layouts.SingleSection && layouts.Final is not null
            && !layouts.MultipleColumns && !layouts.HasProtectedSections && !contentNeeds.Regions && !contentNeeds.PageSequence
            && !contentNeeds.NonBodyParagraphs && !contentNeeds.HasTableOrDrawing && !contentNeeds.Lists && !pages.Stories.Any,
            HasWriterBuiltInStyleProfile, context);
        styles.PreserveNamedWidowControl = HasWriterBuiltInStyleProfile && hasMasterStyles
            && layouts.SingleSection && !layouts.HasProtectedSections && layouts.Final?.Page.LinePitch is null
            && !pages.HasUnmappedPageWritingMode && !Revisions.HasDeclarations
            && !contentNeeds.NonBodyParagraphs && !contentNeeds.Lists && !contentNeeds.Regions && !contentNeeds.HasTableOrDrawing
            && !pages.Stories.Any && !Notes.HasBodies(false) && !Notes.HasBodies(true)
            && pages.LineNumbering?.Enabled != true;
        styles.PrepareWidowContextualGroups(!layouts.HasSnappedLineSpacing);
        if (settings.FootnotesAtPageEnd && Notes.HasBodies(false) && layouts.HasLocalColumns)
        {
            if (layouts.HasMultiColumnPages)
            {
                var part = context.Part; context.Part = "settings.xml";
                try { context.Unsupported("FootnoteInColumnToPageEnd on pages with multiple columns and local column layouts has no qualified mapping. Lossy conversion retains native footnotes in text columns."); }
                finally { context.Part = part; }
            }
            else { PageWideFootnotes = true; }
        }
        if (styles.HasListReferences && contentNeeds.Lists)
        {
            context.Part = "content.xml";
            await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
            await using var xml = new XmlPart(stream, budget, context);
            await lists.ReadHintsAsync(xml, false, contentNeeds.TextBoxes).ConfigureAwait(false);
        }
        if (styles.HasListReferences && storyNeeds.Lists)
        {
            var hints = new OdtListReader(styles, numbering, tables, graphics, pages, true, context);
            await VisitStoriesAsync(async (xml, _) => await hints.ReadHintsAsync(xml, true, storyNeeds.TextBoxes).ConfigureAwait(false)).ConfigureAwait(false);
        }

        void UnsupportedSetting(string message)
        {
            var part = context.Part; context.Part = "settings.xml";
            try { context.Unsupported(message); }
            finally { context.Part = part; }
        }

        async Task PlanLayoutsAsync()
        {
            context.Part = "content.xml";
            await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
            await using var xml = new XmlPart(stream, budget, context);
            await layouts.PlanAsync(xml, contentNeeds.PageSequence, settings.SingleColumnBreakAsPageBreak, connectorPlacements).ConfigureAwait(false);
        }
    }

    private void ApplyFieldRefreshPolicy(bool automatic)
    {
        var needs = contentNeeds.FieldRefresh | storyNeeds.FieldRefresh;
        if ((needs & (FieldRefreshNeeds.ManualCache | FieldRefreshNeeds.Unqualified)) == FieldRefreshNeeds.None) { return; }
        // A dirty live field can refresh otherwise clean REF/SET/SEQ fields on open.
        retainFieldCaches = !automatic && needs == FieldRefreshNeeds.ManualCache;
        if (retainFieldCaches) { return; }
        var part = context.Part;
        context.Part = "settings.xml";
        try
        {
            context.Unsupported(automatic
                ? "FieldAutoUpdate=true requests automatic field refresh during editing, which has no qualified Word mapping. Lossy conversion retains the original field caches with the usual Word refresh behavior."
                : "FieldAutoUpdate=false has no qualified manual refresh mapping for this combination of fields and stories. Lossy conversion retains the original field caches with the usual Word refresh behavior.");
        }
        finally { context.Part = part; }
    }

    private async Task<bool> ReadStylePartAsync(string part, bool document, bool writer, OdtStyleReader styleReader, DocumentDrawingPolicies? drawingPolicies, bool checkInlineMath)
    {
        await using var stream = await package.OpenPartAsync(part).ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var root = false;
        var body = false;
        var floatingConnectorParagraph = default(XmlSourcePosition);
        var containers = new HashSet<string>(StringComparer.Ordinal);
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && !root)
            {
                if (!xml.Is(OdfPackage.Office, document ? "document-styles" : "document-content")) { context.Invalid("The text document XML root is invalid."); }
                root = true;
                OdfPackage.CheckVersion(reader.GetAttribute("version", OdfPackage.Office), context);
                xml.CheckAttributes((OdfPackage.Office, "version"));
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1)
            {
                if (reader.NamespaceURI == OdfPackage.Office && reader.LocalName is "font-face-decls" or "automatic-styles" or "styles")
                {
                    if (!containers.Add(reader.LocalName)) { context.Invalid("A document style container is duplicated."); }
                    if (!document && reader.LocalName == "styles") { context.Invalid("Named document styles belong in styles.xml."); }
                    await styleReader.ReadContainerAsync(xml, package, document, writer, HasWriterBuiltInStyleProfile,
                        fonts, images, Notes.ReadConfigurationAsync, temporal.ReadAsync).ConfigureAwait(false);
                }
                else if (document && xml.Is(OdfPackage.Office, "master-styles"))
                {
                    if (!containers.Add("master-styles")) { context.Invalid("Master styles are duplicated."); }
                    await styleReader.Pages().ReadMastersAsync(xml, (source, story) => links.ReadBookmarksAsync(source, story, Observe, _ => { }, Comments, Revisions, null, writer)).ConfigureAwait(false);
                }
                else if (!document && xml.Is(OdfPackage.Office, "scripts"))
                {
                    if (body || !containers.Add("scripts")) { context.Invalid("One script registry may precede the document body."); }
                    await OdfScripts.ReadAsync(xml, context).ConfigureAwait(false);
                }
                else if (!document && xml.Is(OdfPackage.Office, "body"))
                {
                    if (body) { context.Invalid("The text document body is duplicated."); }
                    body = true;
                    await links.ReadBookmarksAsync(xml, null, Observe, Notes.Observe, Comments, Revisions, tables, writer).ConfigureAwait(false);
                }
                else
                {
                    context.Unsupported("This document-level content or layout has no preservation mapping and is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside the document body."); }
        }
        if (!root || !document && !body) { context.Invalid("The text document root or body is missing."); }
        return containers.Contains("master-styles");

        void Observe(XmlPart source, bool bodyStory, bool groupMember)
        {
            (document ? storyNeeds : contentNeeds).Observe(source, bodyStory);
            if (!document && HasWriterBuiltInStyleProfile && source.Reader.Depth == 3 && source.Is(OdfPackage.Text, "p"))
            {
                styles.ObserveWidowControlStyles(source.Reader.GetAttribute("style-name", OdfPackage.Text),
                    !source.Reader.IsEmptyElement, source.Reader.GetAttribute("marker-style-name", OdfPackage.LibreOfficeExtension) is not null);
            }
            drawingPolicies?.Observe(source, document, bodyStory, groupMember);
            if (context.AllowsLossy && !document)
            {
                if (source.Reader.Depth == 3)
                {
                    floatingConnectorParagraph = source.Is(OdfPackage.Text, "p") || source.Is(OdfPackage.Text, "h")
                        ? source.Position : default;
                }
                else if (source.Reader.Depth == 4 && floatingConnectorParagraph != default && bodyStory && !groupMember
                    && source.Is(OdtGraphicStyleReader.Draw, "connector") && DocumentConnectorPlacements.HasAttachments(source.Reader))
                { (connectorPlacements ??= new(graphics, budget, context)).Schedule(floatingConnectorParagraph); }
            }
            if (checkInlineMath && !hasInlineEquation) { hasInlineEquation = WordEquation.IsMathRoot(source); }
        }
    }

    private async Task CheckHeadingTenUseAsync(XmlPart xml, bool inStyles)
    {
        if (inStyles && xml.Reader.IsEmptyElement) { return; }
        var storyDepth = inStyles ? xml.Reader.Depth : 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (inStyles && reader.NodeType == XmlNodeType.EndElement && reader.Depth == storyDepth) { return; }
            if (!inStyles && reader.Depth == 1 && reader.NodeType == XmlNodeType.Element && !xml.Is(OdfPackage.Office, "body"))
            { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
            if (xml.Is(OdfPackage.Text, "h")) { DocumentHeadings.ReadLevel(xml, context); }
            if ((xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h"))
                && styles.Find(true, reader.GetAttribute("style-name", OdfPackage.Text), inStyles) is { } definition
                && styles.ParagraphFormat(definition).DefaultOutline == 10)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An active paragraph style's outline level exceeds the native DOCX bound."); }
        }
    }

    public async Task WriteBodyAsync(XmlWriter writer)
    {
        frameBindings = linkedFrames?.At("document");
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var textSeen = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1)
            {
                if (!xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                xml.CheckAttributes();
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == 2)
            {
                if (!xml.Is(OdfPackage.Office, "text")) { context.Invalid("The ODT body must contain a text document."); }
                if (textSeen) { context.Invalid("The ODT text body is duplicated."); }
                textSeen = true;
                if (reader.GetAttribute("global", OdfPackage.Text) is { } global)
                {
                    if (!OdfLexical.TryBoolean(global.AsSpan().Trim(" \t\r\n"), out var master))
                    { context.Invalid("The deprecated text:global master-document flag is invalid."); }
                    if (master) { context.Unsupported("Master-document editing and the SaveGlobalDocumentLinks policy have no native mapping. The saved document content is retained."); }
                }
                xml.CheckAttributes((OdfPackage.Text, "global"));
                await WriteTextAsync(xml, writer).ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a document paragraph."); }
        }
        if (!textSeen) { context.Invalid("The ODT text body is missing."); }
        pendingHiddenMark = null;
        Comments.FinishBody();
        Revisions.FinishStory();
        if (pendingImages.Count != 0)
        {
            await WriteImageCarrierAsync(writer).ConfigureAwait(false);
        }
        frameBindings?.Verify();
        if (layouts.Final is { } final)
        {
            await WordSectionWriter.WriteAsync(writer, final, Notes, pages.LineNumbering, pages.MirrorMargins, formModeDeclared,
                PageWideFootnotes, layouts.SingleSection && !pages.EvenAndOddHeaders, context).ConfigureAwait(false);
        }
        else if (Notes.HasSectionProperties || formModeDeclared)
        {
            await DocxWriter.Start(writer, "sectPr").ConfigureAwait(false);
            await Notes.WritePropertiesAsync(writer).ConfigureAwait(false);
            if (formModeDeclared) { await DocxWriter.Value(writer, "formProt", "0").ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    public async Task VisitStoriesAsync(Func<XmlPart, DocumentStory, Task> visit)
    {
        if (!pages.Stories.Any) { return; }
        await using var stream = await package.OpenPartAsync("styles.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        while (true)
        {
            context.Part = "styles.xml";
            if (!await xml.ReadAsync().ConfigureAwait(false)) { break; }
            if (xml.Reader.NodeType != XmlNodeType.Element) { continue; }
            if (pages.Stories.At(xml.Position) is { } story) { await visit(xml, story).ConfigureAwait(false); }
            else if (xml.Reader.Depth == 1 && !xml.Is(OdfPackage.Office, "master-styles") || xml.Reader.Depth == 3)
            { await xml.SkipElementAsync().ConfigureAwait(false); }
        }
    }

    public async Task WriteStoryAsync(XmlPart xml, XmlWriter writer, DocumentStory story)
    {
        var previousLists = lists;
        var previousHeadings = headings;
        var previousBlock = lastBlockIsParagraph;
        var previousBody = bodyBlockSeen;
        var previousStylesDocument = stylesDocument;
        var previousFrameBindings = frameBindings;
        var previousCellDepth = cellDepth;
        var savedParagraph = previousParagraph;
        var storyLists = new OdtListReader(styles, numbering, tables, graphics, pages, true, context);
        using var storyHeadings = new DocumentHeadings(numbering, budget, context);
        try
        {
            stylesDocument = true;
            pageRevisions = story.Revisions;
            readingReferencedPageStory = story.Referenced;
            finalPageStoryParagraph = story.Referenced ? story.FinalParagraph : null;
            frameBindings = linkedFrames?.At(story.Part);
            lists = storyLists;
            headings = storyHeadings;
            cellDepth = 1;
            lastBlockIsParagraph = false;
            bodyBlockSeen = false;
            pendingHiddenMark = null;
            previousParagraph = null;
            context.Part = "styles.xml";
            var page = pages.Master(story.Master);
            var storyLayout = story.Footer ? page.FooterLayout : page.HeaderLayout;
            namedMinimumStoryDepth = story is { Kind: "header" or "footer", Referenced: true }
                && page.LinePitch is null && storyLayout is { Exact: false, Gap: 0 }
                ? xml.Reader.Depth + 1 : null;
            pageStoryIsFooter = story.Footer;
            pageStoryWidth = WordHeaderFooterWriter.StoryWidth(page, story.Footer);
            var gap = await WordHeaderFooterWriter.StartBoxAsync(writer, page, story.Footer, context).ConfigureAwait(false);
            await WriteTextAsync(xml, writer).ConfigureAwait(false);
            if (!lastBlockIsParagraph) { await WriteCarrierAsync(writer, null).ConfigureAwait(false); }
            await WordHeaderFooterWriter.EndBoxAsync(writer, story.Footer, gap).ConfigureAwait(false);
            // Word readers require a paragraph following a header/footer table. Admit an
            // explicit one-twip carrier instead of an implicit ordinary-height paragraph.
            await WriteCarrierAsync(writer, null).ConfigureAwait(false);
            frameBindings?.Verify();
            pageRevisions?.FinishStory();
            pageRevisions?.Finish();
        }
        finally
        {
            headings = previousHeadings;
            lists = previousLists;
            stylesDocument = previousStylesDocument;
            pageRevisions?.Dispose();
            story.Revisions = null;
            pageRevisions = null;
            readingReferencedPageStory = false;
            finalPageStoryParagraph = null;
            namedMinimumStoryDepth = null;
            pageStoryIsFooter = false;
            pageStoryWidth = null;
            frameBindings = previousFrameBindings;
            cellDepth = previousCellDepth;
            lastBlockIsParagraph = previousBlock;
            bodyBlockSeen = previousBody;
            previousParagraph = savedParagraph;
            pendingHiddenMark = null;
        }
    }

    private Task WriteTextAsync(XmlPart xml, XmlWriter writer) => WriteTextAsync(xml, writer, null);

    private async Task WriteTextAsync(XmlPart xml, XmlWriter writer, FrameRelativePictures? pictures)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (textBoxStory && xml.Is(OdtGraphicStyleReader.Draw, "frame"))
            {
                if (await ReadDrawingAsync(xml, styles.Default.Paragraph, null, null, true, false, pictures).ConfigureAwait(false) is { } picture)
                {
                    if (pictures is not null && picture is ImageFrame { Anchor: "frame" } member)
                    {
                        pictures.Add(member);
                        continue;
                    }
                    await WriteCarrierAsync(writer, null, null, null, picture).ConfigureAwait(false);
                    if (cellDepth == 0)
                    {
                        bodyBlockSeen = true;
                        if (textBoxBlockCount < 2) { textBoxBlockCount++; }
                    }
                    lastBlockIsParagraph = true;
                }
            }
            else if (textBoxStory && xml.Reader.NodeType == XmlNodeType.Element
                && !(xml.Reader.NamespaceURI == OdfPackage.Text && xml.Reader.LocalName is "p" or "h" or "list")
                && !xml.Is(OdfPackage.Table, "table"))
            {
                xml.Unsupported("This text frame block and its content have no qualified textbox-story mapping and are omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Is(OdfPackage.Text, "tracked-changes"))
            {
                if (stylesDocument && pageRevisions is null || commentBody || noteBody is not null)
                { context.Unsupported("Tracked-change declarations in this secondary story have no qualified mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else
                {
                    await CurrentRevisions.ReadDefinitionsAsync(xml, styles, links).ConfigureAwait(false);
                    if (pageRevisions is not null && pageRevisions.TrackChanges != (revisionProtectionEnablesTracking || Revisions.TrackChanges == true))
                    {
                        context.Unsupported("The page story has a different future change recording policy. Word keeps the document-wide recording setting and preserves the mapped history.");
                    }
                }
            }
            else if (IsChangeMarker(xml))
            { await ReadChangeMarkerAsync(xml, writer, null, null, false, WrappedLinkDeletion.None).ConfigureAwait(false); }
            else if (depth == 2 && !stylesDocument && !textBoxStory && !commentBody && noteBody is null
                && xml.Reader.Depth == depth + 1 && layouts.ExplicitPages.Count != 0 && xml.Is(OdfPackage.Text, "page-sequence"))
            {
                await xml.SkipElementAsync().ConfigureAwait(false);
                await WriteExplicitPagesAsync(xml, writer, depth).ConfigureAwait(false);
                return;
            }
            else if (commentBody && xml.Reader.Depth == depth + 1 && DocumentComments.IsMetadata(xml))
            { await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (commentBody && xml.Reader.Depth == depth + 1 && xml.Reader.NodeType == XmlNodeType.Element
                && !xml.Is(OdfPackage.Text, "p") && !xml.Is(OdfPackage.Text, "list"))
            { context.Unsupported("This annotation block has no qualified comment mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h"))
            {
                if (cellDepth == 0) { bodyBlockSeen = true; }
                await WriteParagraphAsync(xml, writer, null).ConfigureAwait(false);
            }
            else if (xml.Is(OdfPackage.Text, "list"))
            {
                if (cellDepth == 0) { bodyBlockSeen = true; }
                await lists.WriteAsync(xml, writer, WriteListParagraphAsync, WriteTableAsync, suppressIdentities,
                    historicalNote: noteBody?.Historical == true).ConfigureAwait(false);
            }
            else if (xml.Is(OdfPackage.Table, "table"))
            {
                if (!textBoxStory && noteMarkerPending) { await WriteNoteCarrierAsync(writer).ConfigureAwait(false); }
                if (cellDepth == 0) { bodyBlockSeen = true; }
                await WriteTableAsync(xml, writer).ConfigureAwait(false);
            }
            else if (xml.Is(OdfPackage.Text, "section")) { await WriteSectionAsync(xml, writer).ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Text, "table-of-content")) { await WriteIndexAsync(xml, writer).ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Text, "index-title")) { await WriteSectionAsync(xml, writer).ConfigureAwait(false); }
            else if (DocumentVariables.IsContainer(xml)) { await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (OdtShapeReader.IsDrawing(xml.Reader))
            {
                if (cellDepth != 0 || bodyBlockSeen)
                {
                    context.Unsupported("A standalone page frame must precede body blocks in the implemented profile; the frame is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                var image = await ReadDrawingAsync(xml, styles.Default.Paragraph, 1, null, false, false).ConfigureAwait(false);
                if (image is not null) { pendingImages.Enqueue(image); }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("This document block and its content have no preservation mapping and are omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Text document character data requires a paragraph."); }
        }
    }

    private async Task WriteTableAsync(XmlPart xml, XmlWriter writer)
    {
        if (textBoxStory && cellDepth == 0) { textBoxHasTable = true; }
        hasReferencedPageStoryContent |= readingReferencedPageStory;
        if (checkFrameOffsets && deletionBody is null) { hasTable = true; }
        // A leading nested table occupies the first Writer layout block of its cell.
        if (rowKeepCell is { } cell && cell.Depth == cellDepth) { rowKeepCell = cell with { Qualified = false }; }
        pendingHiddenMark = null;
        var end = cellDepth == 0 && !textBoxStory ? layouts.EndAt(xml.Position, true) : null;
        if (cellDepth != 0 || stylesDocument || textBoxStory)
        {
            var nested = tables.Find(DocumentTableFamily.Table, xml.Reader.GetAttribute("style-name", OdfPackage.Table), stylesDocument).Text;
            if (nested.MasterPage is not null || nested.Paragraph.BreakBefore is "page" or "column" || nested.Paragraph.BreakAfter is "page" or "column")
            { context.Unsupported("Page/master controls on a nested table have no native cell mapping and are omitted."); }
        }
        // A first-page object must be anchored before a potentially paginated table.
        if (!textBoxStory && pendingImages.Count != 0) { await WriteImageCarrierAsync(writer).ConfigureAwait(false); }
        // Source tables can nest arbitrarily. Break synchronous continuation chains at
        // this structural boundary; memory admission, rather than a depth quota, governs it.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        var bodyCellGeometry = considerWrapOnObjectPosition == true && cellDepth == 0 && !stylesDocument && !textBoxStory && !commentBody
            && noteBody is null && !layouts.MultipleColumns;
        var drawingCellGeometry = bodyCellGeometry
            || !textBoxStory && (contentNeeds.TextBoxes || storyNeeds.TextBoxes) && !layouts.MultipleColumns;
        var ordinaryBodyTable = IsMainStoryTable && !stylesDocument && !commentBody && noteBody is null;
        var namedIndentGeometry = ordinaryBodyTable && !layouts.MultipleColumns;
        var width = drawingCellGeometry || namedIndentGeometry ? ContainerWidth() : 0;
        var rowRevisions = ordinaryBodyTable ? Revisions : null;
        var table = new OdtTableReader(tables, stylesDocument, drawingCellGeometry ? width : 0, namedIndentGeometry ? width : 0, rowRevisions,
            hasUnqualifiedRowHeightPolicy ? null : rowHeightIncludesBorders, budget, context);
        await table.WriteAsync(xml, writer, WriteCellAsync, WriteEmptyTableCellAsync, suppressIdentities).ConfigureAwait(false);
        hasUnqualifiedRowHeightPolicy |= table.HasUnqualifiedRowHeightPolicy;
        if (!textBoxStory && !commentBody && deletionBody is null)
        {
            hasParagraphOrCellShading |= table.HasCellShading;
            if (table.HasTableOrRowFillInCells) { tableOrRowFillPart ??= context.Part; }
        }
        lastBlockIsParagraph = false;
        if (end is not null) { await WriteCarrierAsync(writer, end).ConfigureAwait(false); }
    }

    private async Task WriteCellAsync(XmlPart xml, XmlWriter writer, WordStyleFormat cell, TableCellLayout layout, bool repeatedCopy, bool firstCell)
    {
        var previousInherited = inherited;
        var previousSuppression = suppressIdentities;
        var previousBlock = lastBlockIsParagraph;
        var previousCellDepth = cellDepth;
        var previousRowKeepCell = rowKeepCell;
        var previousCellLayout = cellLayout;
        try
        {
            inherited = cell;
            suppressIdentities |= repeatedCopy;
            lastBlockIsParagraph = false;
            pendingHiddenMark = null;
            rowKeepCell = firstCell && tableRowKeep.HasValue && !hasUnqualifiedTableRowKeep
                ? new(cellDepth + 1, sectionDepth, IsMainStoryTable) : null;
            cellLayout = layout;
            hasVerticallyAlignedCell |= forceTopAlignmentInCell && layout.VerticallyAligned && !xml.Reader.IsEmptyElement && IsVisibleDrawingStory;
            cellDepth++;
            await WriteTextAsync(xml, writer).ConfigureAwait(false);
            if (!lastBlockIsParagraph)
            {
                var format = styles.Default.Overlay(cell);
                ObserveFirstTableParagraph(format.Paragraph);
                await WriteEmptyParagraphAsync(writer, format).ConfigureAwait(false);
            }
        }
        finally
        {
            cellDepth = previousCellDepth;
            inherited = previousInherited;
            suppressIdentities = previousSuppression;
            lastBlockIsParagraph = previousBlock;
            rowKeepCell = previousRowKeepCell;
            cellLayout = previousCellLayout;
            pendingHiddenMark = null;
        }
    }

    private bool IsMainStoryTable => cellDepth == 0 && !textBoxStory && deletionBody is null;

    private Task WriteEmptyTableCellAsync(XmlWriter writer, WordStyleFormat cell, bool firstCell, bool verticalContinuation)
    {
        var format = styles.Default.Overlay(cell);
        if (firstCell) { ObserveTableKeep(format.Paragraph, !verticalContinuation && IsMainStoryTable); }
        return WriteEmptyParagraphAsync(writer, format);
    }

    private void ObserveFirstTableParagraph(WordParagraphFormat format)
    {
        if (rowKeepCell is not { } cell || cell.Depth != cellDepth) { return; }
        rowKeepCell = null;
        ObserveTableKeep(format, cell.Qualified && cell.SectionDepth == sectionDepth);
    }

    private void ObserveTableKeep(WordParagraphFormat format, bool qualified)
    {
        // Word can promote the paragraph keep to the row even where Writer ignores it.
        if (tableRowKeep is { } enabled && format.KeepNext == true && (!enabled || !qualified))
        { hasUnqualifiedTableRowKeep = true; }
    }

    private readonly record struct RowKeepCell(int Depth, int SectionDepth, bool Qualified);

    private async Task WriteEmptyParagraphAsync(XmlWriter writer, WordStyleFormat format)
    {
        ObserveParagraphShading(format.Paragraph);
        format.ValidateTabDelimiters(context);
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        await DocxWriter.WriteParagraphPropertiesAsync(writer, null, format.Paragraph, null,
            styles.Default.Paragraph, styles.RelativeTabs, format.Run, null, null, context).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private Task WriteParagraphAsync(XmlPart xml, XmlWriter writer, WordListParagraph? list)
        => WriteParagraphAsync(xml, writer, list, null);

    private Task WriteListParagraphAsync(XmlPart xml, XmlWriter writer, WordListParagraph? list, string? deletionListStyle)
        => WriteParagraphAsync(xml, writer, list, null, deletionListStyle);

    private async Task WriteParagraphAsync(XmlPart xml, XmlWriter writer, WordListParagraph? list, DeletedParagraphEnd? historicalEnd,
        string? deletionListStyle = null)
    {
        if (textBoxStory && cellDepth == 0 && textBoxBlockCount < 2) { textBoxBlockCount++; }
        hasReferencedPageStoryContent |= readingReferencedPageStory;
        var indexStart = deletionBody is null && !stylesDocument && !textBoxStory && noteBody is null && cellDepth == 0 ? indexes.Start(xml.Position) : null;
        var indexEnd = deletionBody is null && !stylesDocument && !textBoxStory && noteBody is null && cellDepth == 0 ? indexes.End(xml.Position) : null;
        var sourceStyle = xml.Reader.GetAttribute("style-name", OdfPackage.Text);
        // A note's default-style-name is an insertion default, not formatting for
        // existing paragraphs (ODF 19.800). Resolve their own style normally.
        var definition = styles.Find(true, sourceStyle, stylesDocument);
        var format = styles.ParagraphFormat(definition, inherited);
        var sourceHasHangingIndent = noteMarkerPending && format.Paragraph.FirstLine is < 0;
        if (textBoxStory && format.ControlsLayout)
        { context.Unsupported("Main-story page layout controls on text frame paragraphs have no qualified mapping and are omitted."); }
        else if (!stylesDocument && !commentBody && Revisions.ActiveCount != 0 && format.ControlsLayout)
        { context.Unsupported("Layout changes belonging to an inserted paragraph have no qualified revision history; the current layout is retained."); }
        var plannedLayout = deletionBody is null && cellDepth == 0 && !stylesDocument && !textBoxStory;
        var end = plannedLayout ? layouts.EndAt(xml.Position, false) : null;
        var columnBreak = plannedLayout && layouts.ColumnBreakAt(xml.Position);
        var pageBreak = plannedLayout && layouts.PageBreakAt(xml.Position);
        if (deletionBody is null) { (format, list) = ReadParagraphStructure(xml, definition, format, list); }
        else
        {
            if (format.ControlsLayout || xml.Is(OdfPackage.Text, "h")) { context.Unsupported("Deleted layout/heading structure has no qualified editing mapping; its text and paragraph formatting are retained."); }
            xml.CheckAttributes((OdfPackage.Text, "style-name"), (OdfPackage.Text, "outline-level"), (OdfPackage.Text, "restart-numbering"), (OdfPackage.Text, "start-value"), (OdfPackage.Text, "is-list-header"));
        }
        // ODF requires both paragraphs to enable contextual spacing and compares
        // automatic styles by their common parent. Separate native style identities
        // for enabled paragraphs preserve that conjunction without a paragraph prepass.
        var contextual = format.Paragraph.ContextualSpacing == true;
        // A named style that owns its contextual flag can carry the paragraph directly
        // when no other paragraph or next-style binding needs the shared contextual alias.
        var namedWidowBody = plannedLayout && xml.Reader.Depth == 3 && xml.Is(OdfPackage.Text, "p")
            && inherited == WordStyleFormat.Empty && !format.ControlsLayout
            && end is null && !columnBreak && !pageBreak && list is null && deletionBody is null;
        var directMarginParent = !contextual && namedWidowBody ? styles.NamedDirectMarginParent(definition) : null;
        var nativeDefinition = contextual ? styles.CommonParagraphStyle(definition) : directMarginParent ?? definition;
        var sharedContextualStyle = contextual && namedWidowBody && styles.UsesSharedWidowContextualSpacing(definition, nativeDefinition);
        var useContextualAlias = contextual && !sharedContextualStyle
            && definition is not { UsesIndependentAuthoredContextualSpacing: true }
            && !styles.UsesAuthoredWidowContextualSpacing(definition);
        var nativeStyle = useContextualAlias ? DocxWriter.ContextualStyleId(nativeDefinition?.Id) : nativeDefinition?.Id;
        var nativeFormat = nativeDefinition is null ? styles.Default : styles.ParagraphFormat(nativeDefinition);
        var nativeBase = nativeFormat.Paragraph;
        var automaticIndent = styles.AutomaticIndentCharacters(format);
        if (automaticIndent is not null && (list is not null || noteMarkerPending))
        {
            context.Unsupported("Automatic first-line indentation combined with list or note numbering has no qualified native mapping. Lossy conversion retains the numbered layout.");
            automaticIndent = null;
        }
        var firstLineCharacters = TextStyles.AutomaticIndentOverride(automaticIndent, styles.AutomaticIndentCharacters(nativeFormat), false);
        var margins = DirectMargins(format.Paragraph, nativeStyle is not null, nativeBase, definition, nativeDefinition);
        format.ValidateTabDelimiters(context);
        var directMark = inherited != WordStyleFormat.Empty
            || contextual && !sharedContextualStyle && definition?.Key.Scope is TextStyleScope.ContentAutomatic or TextStyleScope.StylesAutomatic;
        var paragraphFont = styles.ParagraphSourceFont(definition, inherited.Run);
        if (finalPageStoryParagraph == xml.ParagraphPosition)
        { margins.After = PageStorySpacingAfter(format.Paragraph, paragraphFont.Size, margins.After); }
        WordParagraphMark? markFont = directMark ? new(styles.Default.Run.Overlay(paragraphFont).WithoutGlyphEffects(), false) : null;
        if (deletionBody is null) { markFont = ReadParagraphMark(xml, list, format.Run, markFont); }
        var ordinaryBlock = !contextual && !commentBody && !Revisions.HasDeclarations && historicalEnd is null
            && !format.ControlsLayout && end is null && !columnBreak && !pageBreak && !layouts.HasSnappedLineSpacing;
        var ordinaryParagraph = ordinaryBlock && list is null && xml.Is(OdfPackage.Text, "p");
        var ordinaryStory = ordinaryParagraph && noteBody is null && inherited == WordStyleFormat.Empty;
        var ordinaryBody = ordinaryStory && plannedLayout && xml.Reader.Depth == 3;
        var ordinaryCell = ordinaryStory && cellLayout.SupportsNamedIndents && cellDepth == 1 && xml.Reader.Depth == 6
            && !stylesDocument && !textBoxStory && deletionBody is null;
        // A direct copy of the named style's geometry can block later style edits.
        var ordinaryTextBox = ordinaryParagraph && noteBody is null && cellDepth == 0 && xml.Reader.Depth == namedLineTextBox?.Depth;
        var ordinaryPageStory = ordinaryStory && !textBoxStory && cellDepth == 1
            && xml.Reader.Depth == namedMinimumStoryDepth && !CurrentRevisions.HasDeclarations;
        var ordinaryNoteContinuation = ordinaryParagraph && noteBody is not null && !noteMarkerPending
            && !textBoxStory && cellDepth == 1 && xml.Reader.Depth + 1 == noteChangeMarkerDepth
            && inherited == WordStyleFormat.Empty && layouts.SingleSection && deletionBody is null;
        var inheritsNamedMinimum = (ordinaryBody || ordinaryPageStory)
            && format.Paragraph.LineSpacing is { Rule: WordLineSpacingRule.AtLeast, HasCompetingLeading: false } minimum
            && definition is { Key.Scope: TextStyleScope.Named }
            && (ordinaryBody && definition.Patch.Paragraph.LineSpacing == minimum
                || definition.InheritsNamedLine && nativeBase.LineSpacing == minimum)
            && markFont is null && layouts.SingleSection && layouts.Final?.Page.LinePitch is null
            && TextStyles.SupportsNamedLineGeometry(format);
        var hasNamedCellMargins = definition is { Key.Scope: TextStyleScope.Named, PlainNamedLineChild: true,
            InheritsNamedLine: true, Patch.Paragraph: { Before: > 0, After: 0, ContextualSpacing: false } }
            && definition == nativeDefinition && margins is (null, null);
        var inheritsNamedCellLine = ordinaryCell && !pages.HasUnmappedPageWritingMode && markFont is null
            && layouts.SingleSection && layouts.Final?.Page.LinePitch is null
            && format.Paragraph.LineSpacing is { Rule: WordLineSpacingRule.Exact, HasCompetingLeading: false } cellLine
            && nativeBase.LineSpacing == cellLine && definition is { Key.Scope: TextStyleScope.Named, HasNamedFixedLineChain: true }
            && (definition.Patch.Paragraph.LineSpacing == cellLine
                || definition.InheritsNamedLine && (definition.Patch == WordStyleFormat.Empty || hasNamedCellMargins));
        var inheritsNamedNoteMargins = false;
        var inheritsNamedLine = inheritsNamedMinimum || inheritsNamedCellLine
            || ordinaryNoteContinuation && !pages.HasUnmappedPageWritingMode && markFont is null && layouts.Final?.Page.LinePitch is null
                && nativeBase.LineSpacing == format.Paragraph.LineSpacing && styles.UseNamedNoteLine(definition, format, out inheritsNamedNoteMargins)
            || (ordinaryBody || ordinaryTextBox) && format.Paragraph.LineSpacing is { } namedLine
            && (ordinaryBody || namedLine.Rule == WordLineSpacingRule.Exact)
            && (definition is { AuthorsInheritableLineHeight: true } && definition.Patch.Paragraph.LineSpacing == namedLine
                    && (ordinaryBody || namedLineTextBox?.Mode == TextBoxLineInheritance.Floating)
                || namedLine.Rule != WordLineSpacingRule.AtLeast
                    && definition is { InheritsNamedLine: true } && nativeBase.LineSpacing == namedLine
                    && (ordinaryBody || definition.AuthorsPairedMarginsWithContextualReset)
                || ordinaryBody && namedLine is { Value: 240, Rule: WordLineSpacingRule.Auto }
                    && styles.InheritsWriterStandardSingleSpacing(definition) && nativeBase.LineSpacing == namedLine);
        var namedKeeps = ordinaryBody ? styles.UseNamedKeeps(definition, format, nativeBase.KeepNext == true,
            !pages.HasUnmappedPageWritingMode && nativeBase.KeepLines == true) : default;
        var usesNamedAutomaticIndentSize = ordinaryBody && markFont is null && definition is not null
            && nativeDefinition == definition && styles.UseNamedAutomaticIndentLatinSize(definition, paragraphFont, automaticIndent,
                supportsSideIndents: !pages.HasUnmappedPageWritingMode);
        var usesStyleIndents = (usesNamedAutomaticIndentSize && automaticIndent is null
            || definition is { UsesNamedKeepPathIndents: true } && namedKeeps is (true, true)
            || definition is { UseStyleIndents: true }
                && (ordinaryBody || ordinaryCell
                    && (definition.IndentOwnership == StyleIndentOwnership.NamedChild || definition.HasIsolatedVerticalMargins)))
            && (format.Paragraph.Left, format.Paragraph.Right, format.Paragraph.FirstLine)
                == (nativeBase.Left, nativeBase.Right, nativeBase.FirstLine);
        var namedAlignment = ordinaryBody && !pages.HasUnmappedPageWritingMode
            && nativeBase.Alignment == format.Paragraph.Alignment
            ? styles.UseNamedAlignment(definition, format)
            : NamedAlignmentUse.None;
        var inheritsAlignmentIndents = namedAlignment is NamedAlignmentUse.AlignmentAndIndents or NamedAlignmentUse.AlignmentIndentsAndDirection;
        var tabLimit = cellLayout.NamedTabWidth - format.Paragraph.Right.GetValueOrDefault();
        var fitsNamedCellTabs = ordinaryCell && cellLayout.NamedTabWidth > 0
            && format.Paragraph.Tabs is { Count: 1 or 2 } cellTabs
            && cellTabs[0].Position < tabLimit && cellTabs[^1].Position < tabLimit;
        var noteTextWidth = ordinaryNoteContinuation && !layouts.MultipleColumns
            && layouts.Final is { Columns.Count: 1, Page: { Mirrored: false, Borders: null, Gutter: 0 } notePage }
            ? notePage.Width - notePage.Left - notePage.Right : 0;
        var qualifyLocalNoteLine = ordinaryNoteContinuation && markFont is null && layouts.Final?.Page.LinePitch is null
            && nativeBase.LineSpacing == format.Paragraph.LineSpacing;
        var usesLocalNoteLine = false;
        var usesNamedTabs = !pages.HasUnmappedPageWritingMode
            && (ordinaryBody && format.Paragraph.Tabs is { Count: > 0 } && styles.UseNamedTabs(definition, format)
                || ordinaryPageStory && HasWriterBuiltInStyleProfile
                    && markFont is null && pageStoryWidth is { } storyWidth && definition == nativeDefinition
                    && ReferenceEquals(format.Paragraph.Tabs, nativeBase.Tabs)
                    && styles.UsesWriterStoryTabs(definition, format, storyWidth, pageStoryIsFooter)
                || (ordinaryNoteContinuation || fitsNamedCellTabs)
                    && styles.UseNamedBridgedTabs(definition, format,
                        ordinaryNoteContinuation ? NamedBridgedTabUse.ExistingNote : NamedBridgedTabUse.Cell,
                        noteTextWidth, qualifyLocalNoteLine, out usesLocalNoteLine));
        var inheritsTabIndents = usesNamedTabs && format.Paragraph.Left is > 0;
        var inheritsNamedGridMargins = false;
        var usesNamedGridSnap = ordinaryBody && layouts.SingleSection && !layouts.MultipleColumns
            && layouts.Final?.Page.LinePitch is not null && !pages.HasUnqualifiedLineGrid
            && !pages.HasUnmappedPageWritingMode && styles.UseNamedGridSnap(definition, format, out inheritsNamedGridMargins);
        // Contextual spacing has its own native alias, based on the same named style.
        var (widowOwner, widowPathIndents, _) = (nativeDefinition == definition || sharedContextualStyle || directMarginParent is not null)
            && nativeDefinition is not null && namedWidowBody && markFont is null
                ? styles.NamedWidowControlOwner(nativeDefinition) : default;
        // Writer can copy the predecessor's direct indent to the next paragraph and
        // materialize a direct contextual flag as fixed margins when resaving.
        var usesNamedContextualNext = namedWidowBody && !commentBody && historicalEnd is null
            && !layouts.HasSnappedLineSpacing && markFont is null && definition == nativeDefinition
            && definition is { Key.Scope: TextStyleScope.Named, UsesNamedContextualNextGeometry: true }
            && (format.Paragraph.Left, format.Paragraph.Right, format.Paragraph.FirstLine)
                == (nativeBase.Left, nativeBase.Right, nativeBase.FirstLine);
        var usesNamedContextualDestination = usesNamedContextualNext && contextual
            && !useContextualAlias && format.Paragraph.ContextualSpacing == nativeBase.ContextualSpacing
            && format.Paragraph.LineSpacing == nativeBase.LineSpacing && margins is (null, null);
        var inheritsNamedWidowControl = widowOwner is not null && paragraphFont.Size == widowOwner.Patch.Run.Size;
        // A direct left or first-line value can make Writer materialize the whole indent group,
        // including the right side. Keep the complete group with its named owners.
        var inheritsWidowPathIndents = inheritsNamedWidowControl && widowPathIndents
            && (format.Paragraph.Left, format.Paragraph.Right, format.Paragraph.FirstLine)
                == (nativeBase.Left, nativeBase.Right, nativeBase.FirstLine);
        var inheritsWidowPathLine = inheritsNamedWidowControl
            && TextStyles.UsesLiveWidowPathLineSpacing(widowOwner)
            && format.Paragraph.LineSpacing == nativeBase.LineSpacing;
        var continuation = new ParagraphContinuation(xml.ParagraphPosition, format, nativeStyle, list, nativeBase, margins, firstLineCharacters, styles.RelativeTabs,
            markFont, pageBreak && !styles.FollowsNamedPageBreak(definition),
            inheritsNamedLine || usesLocalNoteLine || inheritsWidowPathLine || usesNamedContextualDestination,
            usesStyleIndents || inheritsAlignmentIndents || inheritsTabIndents || inheritsWidowPathIndents
                || usesNamedContextualNext && (!contextual || usesNamedContextualDestination),
            end is null ? null : w => WordSectionWriter.WriteAsync(w, end, Notes, pages.LineNumbering, pages.MirrorMargins, formModeDeclared, PageWideFootnotes, false, context),
            xml.Is(OdfPackage.Text, "h"))
        {
            OrdinaryBody = ordinaryBody,
            UsesNamedKeepNext = namedKeeps.KeepNext,
            UsesNamedKeepLines = namedKeeps.KeepLines,
            InheritsNamedWidowControl = inheritsNamedWidowControl,
            NamedAlignment = namedAlignment,
            UsesNamedGridSnap = usesNamedGridSnap,
            UsesNamedTabs = usesNamedTabs || ordinaryBody && !pages.HasUnmappedPageWritingMode && HasWriterBuiltInStyleProfile
                && WriterBodyFormattingDefaults.KeepsAbsoluteHangingTab(styles, definition, format),
            InheritsNamedContextualSpacing = inheritsNamedNoteMargins || inheritsNamedGridMargins
                || usesNamedContextualDestination || inheritsNamedCellLine && hasNamedCellMargins
                || inheritsNamedWidowControl && !useContextualAlias && definition?.Patch.Paragraph is
                    { KeepLines: true, Before: >= 0, After: >= 0, ContextualSpacing: not null },
            HasLocalGlyphAlignment = nativeDefinition != definition && definition?.Patch.Paragraph.GlyphAlignment is not null,
            ExtendedCommentId = currentComment is { } comment && comment.ExtendedParagraph == xml.ParagraphPosition ? comment.Id : null
        };
        if (deletionListStyle is not null && list is not null && deletionBody is null && plannedLayout && !commentBody
            && Revisions.ActiveCount == 0 && !format.ControlsLayout && end is null && !columnBreak && !pageBreak
            && indexStart is null && indexEnd is null && markFont is not { Authored: true }
            && Revisions.BindNumberedDeletion(continuation.Position, deletionListStyle, sourceStyle) is { } numberedDeletion)
        {
            var deletedList = list;
            if (numberedDeletion.Deletion?.NumberedItem?.Restart is { } start)
            {
                var currentId = list.NumberingId.GetValueOrDefault();
                var (count, continues) = currentId != 0 && format.Paragraph.Direction != ParagraphDirection.RightToLeft
                    ? Revisions.HistoricalRestartSuffix(continuation.Position, start, numbering.CurrentTopLevelValue(currentId)) : default;
                if (count != 0)
                {
                    context.Unsupported("The explicit restart of a deleted numbered list item requires loss permission because Word exposes the numbering formatting as a separate review decision. Lossy conversion retains the historical restart.");
                    var historicalId = numbering.HistoricalRestart(currentId, start, continues);
                    numberedRestart = new(numberedDeletion, currentId, historicalId, count);
                    deletedList = list with { NumberingId = historicalId };
                }
                else
                {
                    context.Unsupported("The explicit restart of a deleted numbered list item has no qualified native history mapping. Lossy conversion retains the editable deleted paragraph with its surrounding list's numbering.");
                }
            }
            await WriteDeletedNumberedItemAsync(numberedDeletion, deletedList, writer).ConfigureAwait(false);
        }
        if (deletionBody is null && numberedRestart is { } history && list?.NumberingId == history.LiveId)
        {
            continuation = continuation with { NumberingHistory = new(Revisions.Next(history.Source), history.HistoricalId) };
            numberedRestart = history.Remaining == 1 ? null : history with { Remaining = history.Remaining - 1 };
        }
        var revision = historicalEnd is { } ending ? ending.Revision
            : deletionBody is not null ? CurrentRevisions.Next(deletionBody) : ParagraphRevisions?.ParagraphMark(continuation.Position);
        if (historicalEnd?.Properties is { } current)
        {
            if (continuation.Format != current.Format || continuation.Style != current.Style || continuation.Margins != current.Margins
                || current.List is not null || current.MarkFont is { Authored: true } || continuation.Heading != current.Heading)
            { context.Unsupported("Historical formatting at this terminal deletion has no qualified native mapping; current paragraph properties are retained."); }
            continuation = current;
        }
        var noteStyle = noteBody is not null && !commentBody && !textBoxStory && !stylesDocument && !suppressIdentities
            && deletionBody is null && cellDepth == 1 && xml.Reader.Depth + 1 == noteChangeMarkerDepth
            && !continuation.Heading && list is null && markFont is null && revision is null && !format.ControlsLayout
            && inherited == WordStyleFormat.Empty && !contextual && nativeDefinition == definition
            && definition is { Key.Scope: TextStyleScope.Named }
            && CurrentRevisions.HasStandaloneNoteBookmark(continuation.Position)
            ? styles.UseNamedNoteParagraphPaint(definition, paragraphFont,
                firstLineCharacters is null && format.Paragraph is { Borders: null, Direction: not ParagraphDirection.RightToLeft }
                && nativeBase.Borders is null && (format.Paragraph.Left, format.Paragraph.Right, format.Paragraph.FirstLine)
                    == (nativeBase.Left, nativeBase.Right, nativeBase.FirstLine),
                format.Paragraph.AutomaticFirstLineIndent != true)
            : default;
        if (noteStyle.UseStyleIndents) { continuation = continuation with { UseStyleIndents = true }; }
        if (deletionBody is null) { ObserveHiddenMarkJoin(continuation); }
        ObserveParagraphShading(continuation.Format.Paragraph);
        ObserveFirstTableParagraph(continuation.Format.Paragraph);
        styles.ObserveHyphenation(continuation.Format.Paragraph);
        styles.ObserveJustification(continuation.Format.Paragraph);
        if (tabPlacement != TabPlacementPolicy.None)
        {
            // A retained custom stop can become active when an editor inserts a tab.
            var listTab = continuation.List is { NumberingId: not null, Layout.Suffix: "tab" };
            var customStop = HasCustomTabStop(continuation.Format.Paragraph, listTab ? continuation.List : null);
            if (indexStart is not null || customStop || listTab) { ObserveTabPlacement(customStop || indexStart is not null); }
        }
        var moveFrom = deletionBody is null ? ParagraphRevisions?.MoveFromFence(continuation.Position) : null;
        var moveTo = deletionBody is null ? ParagraphRevisions?.MoveToFence(continuation.Position) : null;
        if ((moveFrom ?? moveTo) is { } fence) { await fence.StartMoveRangeAsync(writer).ConfigureAwait(false); }
        await continuation.StartAsync(writer, revision, first: true, columnBreak, context).ConfigureAwait(false);
        using var paragraph = new WordParagraph(writer, paragraphFont, styles.Default.Run, styles.TextDefault, styles.NeedsScriptTracking, !commentBody, ParagraphRevisions, deletionBody, links, combinationIds, budget, context);
        if (ordinaryNoteContinuation && usesNamedTabs && markFont is null && styles.UseNamedNoteEmphasis(definition, format.Run))
        { paragraph.UseNamedEmphasis(); }
        if (usesNamedAutomaticIndentSize || inheritsNamedWidowControl)
        { paragraph.UseNamedLatinSize(inheritLineBreakSize: inheritsNamedWidowControl); }
        else if (ordinaryBody && markFont is null && HasWriterBuiltInStyleProfile)
        {
            if (styles.UseWriterStandardFace(definition, format, out var usesStandardAsianFace,
                out var usesStandardComplexSize, out var usesStandardKerning)
                || styles.InheritsWriterCaptionFace(definition, format))
            {
                paragraph.UseNamedParagraphFace(usesStandardAsianFace, usesStandardComplexSize, usesStandardKerning,
                    definition?.UsesInheritedWriterQuotationSize == true);
            }
            else if (styles.UseWriterHeadingFace(definition, format, title: true))
            { paragraph.UseNamedParagraphFace(false, false, false, false); }
            else if (styles.InheritsWriterBodyFace(definition, format) || styles.InheritsWriterPreformattedFace(definition, format)
                || styles.InheritsWriterListFace(definition, format))
            { paragraph.UseNamedBodyFace(); }
            else if (definition is not null && nativeDefinition == definition
                && (styles.UseWriterContextualDefaultLatinSize(definition, paragraphFont)
                    || usesStyleIndents && namedKeeps is (true, true) && styles.UseNamedPaginationLatinSize(definition, paragraphFont)))
            { paragraph.UseNamedLatinSize(inheritLineBreakSize: false); }
        }
        else if (ordinaryBlock && plannedLayout && noteBody is null && xml.Reader.Depth == 5 && xml.Is(OdfPackage.Text, "p")
            && list is { VisibleLabel: true, Level: 0, Layout: { LegacyPositioning: false, Suffix: "tab" } }
            && markFont is null && HasWriterBuiltInStyleProfile
            && numbering.VisibleLevel(list) is { Format: "decimal", Text: "%1.", Font.Font: null, PictureId: null }
            && styles.UseWriterNumberedListFace(definition, format))
        { paragraph.UseNamedBodyFace(); }
        else if (ordinaryBlock && plannedLayout && noteBody is null && xml.Reader.Depth == 3 && xml.Is(OdfPackage.Text, "h")
            && (list is null || list is { VisibleLabel: false, Layout: { Left: 0, FirstLine: 0, Tab: null } })
            && markFont is null && HasWriterBuiltInStyleProfile && styles.UseWriterHeadingFace(definition, format, title: false))
        { paragraph.UseNamedParagraphFace(false, false, false, false); }
        TrackLineHeightSettings(paragraph, continuation.Format.Run, continuation.MarkFont?.Font,
            continuation.List?.VisibleLabel == true || continuation.HasHiddenMark || revision is not null);
        if (!textBoxStory)
        {
            if (noteMarkerPending)
            {
                await WriteNoteMarkerAsync(paragraph).ConfigureAwait(false);
                var noteFormat = continuation.Format.Paragraph;
                if (!noGapAfterNoteNumber && (sourceHasHangingIndent || (noteFormat.FirstLine ?? continuation.List?.Layout.FirstLine) is < 0))
                {
                    var markerAtStart = noteFormat.Alignment switch
                    {
                        null or "start" or "both" => true,
                        "left" => noteFormat.Direction is null or ParagraphDirection.LeftToRight,
                        "right" => noteFormat.Direction == ParagraphDirection.RightToLeft,
                        _ => false
                    };
                    paragraph.CheckNoteNumberGap(markerAtStart && !continuation.HasHiddenMark && continuation.List?.VisibleLabel != true);
                }
            }
            await WritePendingImagesAsync(paragraph).ConfigureAwait(false);
        }
        if (indexStart is not null) { await paragraph.BeginIndexAsync(indexStart).ConfigureAwait(false); }
        if (automaticIndent is not null) { paragraph.TrackAutomaticIndent(); }
        if (noteStyle.Paint is { } paint) { paragraph.UseNamedNoteParagraphPaint(paint); }
        await WriteParagraphContentAsync(xml, writer, paragraph, format.Paragraph, format.Paragraph.LeadingIndent(list, true, context),
            continuation with { MoveFrom = moveFrom }, false).ConfigureAwait(false);
        await paragraph.FinishAsync().ConfigureAwait(false);
        paragraph.CheckTerminalLine(continuation.Format.Paragraph.LineSpacing, paragraphFont, continuation.MarkFont?.Font,
            useBreakFontForTerminalLine, useMarkFontForTerminalLine, continuation.HasHiddenMark);
        ObserveLineHeightSettings(paragraph);
        if (indexEnd is not null) { await paragraph.EndFieldAsync(indexEnd).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (moveTo is { } destination) { await destination.EndMoveRangeAsync(writer).ConfigureAwait(false); }
        lastBlockIsParagraph = true;
        if (deletionBody is null && ParagraphRevisions is { } revisions)
        { previousParagraph = revisions.NeedsTerminalProperties(continuation.Position) ? continuation : null; }
    }

    private void TrackLineHeightSettings(WordParagraph paragraph, WordRunFormat baseline, WordRunFormat? mark, bool specialLineMetrics)
    {
        if (checkWhitespaceLineHeight && !hasUnqualifiedWhitespaceLineHeight)
        { paragraph.TrackWhitespaceLineHeight(baseline, mark, specialLineMetrics); }
        if (ignoreHiddenTextLineHeight is { } ignore && !hasUnqualifiedHiddenTextLineHeight)
        { paragraph.TrackHiddenTextLineHeight(ignore, baseline, mark, specialLineMetrics); }
    }

    private void ObserveLineHeightSettings(WordParagraph paragraph)
    {
        hasUnqualifiedWhitespaceLineHeight |= paragraph.HasUnqualifiedWhitespaceLineHeight;
        hasUnqualifiedHiddenTextLineHeight |= paragraph.HasUnqualifiedHiddenTextLineHeight;
    }

    private static bool HasCustomTabStop(WordParagraphFormat format, WordListParagraph? list)
        => format.Tabs is { Count: > 0 } || list?.Layout.Tab is not null || list?.IndentTab is not null;

    private void ObserveTabPlacement(bool customStop)
    {
        // Overflow needs a custom stop to start. Margin and spacing also affect automatic tabs.
        var applicable = TabPlacementPolicy.OverMargin | TabPlacementPolicy.OverSpacing;
        if (customStop) { applicable |= TabPlacementPolicy.Overflow; }
        unqualifiedTabPlacement |= tabPlacement & applicable;
    }

    private WordParagraphMark? ReadParagraphMark(XmlPart xml, WordListParagraph? list, WordRunFormat paragraphFont, WordParagraphMark? inheritedMark)
    {
        var name = xml.Reader.GetAttribute("marker-style-name", OdfPackage.LibreOfficeExtension);
        if (styles.Find(false, name, stylesDocument) is not { } definition) { return inheritedMark; }
        var source = styles.Format(definition).Run;
        if (source.HasAsianFormatting)
        {
            source = source with
            {
                AsianSize = source.AsianSize == source.Size ? null : source.AsianSize,
                AsianBold = source.AsianBold == source.Bold ? null : source.AsianBold,
                AsianItalic = source.AsianItalic == source.Italic ? null : source.AsianItalic
            };
        }
        var label = numbering.VisibleLevel(list);
        if (label is not null && !applyParagraphMarkFormatToNumbering)
        {
            // Word applies direct mark properties wherever the list level leaves them open.
            var levelDefinesColor = label.Font.Color is not null || label.Font.AutomaticColor is not null;
            var protectedMark = new WordRunFormat
            {
                Hidden = source.Hidden, Underline = source.Underline, SmallCaps = source.SmallCaps,
                Bold = label.Font.Bold is not null ? source.Bold : null,
                Color = levelDefinesColor ? source.Color : null,
                AutomaticColor = levelDefinesColor ? source.AutomaticColor : null
            };
            if (source != protectedMark)
            {
                context.Unsupported("Word applies paragraph-mark formatting to numbering even when the Writer flag is off. Conflicting mark properties are omitted and the label is retained.");
            }
            return Combine(protectedMark);
        }
        var native = new WordRunFormat
        {
            Font = source.Font, AsianFont = source.AsianFont, ComplexFont = source.ComplexFont,
            Size = source.Size, ComplexSize = source.ComplexSize,
            Bold = source.Bold, ComplexBold = source.ComplexBold, Italic = source.Italic, ComplexItalic = source.ComplexItalic,
            Hidden = source.Hidden,
            Color = source.Color, AutomaticColor = source.AutomaticColor, CharacterSpacing = source.CharacterSpacing,
            Underline = source.Underline, SmallCaps = source.SmallCaps, Strike = source.Strike,
            Background = label is null ? source.Background : null, Position = label is null ? source.Position : null,
            TextTransform = source.TextTransform is OdtTextTransform.Uppercase ? source.TextTransform : null,
            LatinLanguage = source.LatinLanguage, AsianLanguage = source.AsianLanguage, ComplexLanguage = source.ComplexLanguage
        };
        // An explicit no-op needs no native switch when the mark has no inherited transform.
        if (source.TextTransform == OdtTextTransform.None) { source = source with { TextTransform = null }; }
        if (source != native)
        { context.Unsupported("Some paragraph-mark text properties have no qualified native mapping. The supported properties are retained."); }
        if (label is { Format: "bullet", Text.Length: 1 }
            && (native.Bold == true && label.Font.Bold is null || native.Italic == true && label.Font.Italic is null
                || native.ComplexBold == true && label.Font.ComplexBold is null || native.ComplexItalic == true && label.Font.ComplexItalic is null))
        { context.Unsupported("Word ignores paragraph-mark weight and posture on native bullets. The mark formatting is retained for editing."); }
        var strike = native.Strike;
        if (label?.Layout.Suffix == "tab" && label.Font.Strike == default && strike is not { Pattern: OdfLinePattern.None } and not { Type: OdfLineType.None }
            && (strike.Pattern is not null || strike.Type is not null))
        { context.Unsupported("Word does not strike the automatic numbering tab. The paragraph mark retains strikethrough on the label."); }
        return Combine(label is null ? native : native.ForTextCase(label.Text, context));

        WordParagraphMark? Combine(WordRunFormat mark)
        {
            if (mark == WordStyleFormat.Empty.Run) { return inheritedMark; }
            mark.ValidateLanguages(context);
            var font = inheritedMark?.Font.Overlay(mark) ?? mark;
            if (font.Position is { NeedsFont: true } && font.Size is null)
            { font = font with { Size = paragraphFont.Size, ComplexSize = font.ComplexSize ?? paragraphFont.ComplexSize }; }
            return new(font, true);
        }
    }

    private void ObserveHiddenMarkJoin(ParagraphContinuation paragraph)
    {
        var format = paragraph.Format.Paragraph;
        if (pendingHiddenMark is { } previous)
        {
            if (previous.SectionBoundary)
            { context.Unsupported("Word can join text across a source section boundary at a hidden paragraph mark. The authored paragraphs and marks are retained."); }
            else if (previous.List != paragraph.List || !SameParagraphLayout(previous.Format, format) ||
                     format.ContextualSpacing == true && !string.Equals(previous.Style, paragraph.Style, StringComparison.Ordinal))
            {
                var layout = hiddenMarkPerLineProperties ? "Writer's per-line properties" : "the source paragraph properties";
                context.Unsupported("Word can select different layout at a hidden paragraph mark with " + layout + ". The authored paragraphs and marks are retained.");
            }
        }
        pendingHiddenMark = paragraph.HasHiddenMark ? new(format, paragraph.Style, paragraph.List, false) : null;

        static bool SameParagraphLayout(WordParagraphFormat previous, WordParagraphFormat current) =>
            previous == current || previous with { Tabs = current.Tabs } == current &&
            (previous.Tabs ?? []).SequenceEqual(current.Tabs ?? []);
    }

    private void CrossHiddenMarkSectionBoundary()
    {
        if (pendingHiddenMark is { } previous) { pendingHiddenMark = previous with { SectionBoundary = true }; }
    }

    private readonly record struct HiddenMarkJoin(WordParagraphFormat Format, string? Style, WordListParagraph? List, bool SectionBoundary);

    private int? PageStorySpacingAfter(WordParagraphFormat format, OdtFontSize? fontSize, int? directAfter)
    {
        if (!keepPageStorySpacing) { return format.After is null or 0 ? directAfter : 0; }
        if (format.LineSpacing is not { Rule: WordLineSpacingRule.Auto, RoundedPercent: > 100 } line) { return directAfter; }
        // This is the authored paragraph font, independent of run overrides and the final line's glyphs.
        if (fontSize is { Relative: false } size && line.RoundedPercent <= short.MaxValue)
        {
            var twips = decimal.Round(size.Value * 10m, 0, MidpointRounding.AwayFromZero);
            var extra = decimal.Truncate(twips * (line.RoundedPercent - 100) * 0.0115m);
            if (extra <= ushort.MaxValue && (format.After ?? 0) + extra <= int.MaxValue)
            { return extra == 0 ? directAfter : (format.After ?? 0) + (int)extra; }
        }
        context.Unsupported("HeaderSpacingBelowLastPara cannot preserve proportional trailing space without a resolved paragraph font size and representable spacing. Lossy conversion keeps the paragraph margin and line height.");
        return directAfter;
    }

    private (int? Before, int? After) DirectMargins(WordParagraphFormat effective, bool hasStyle, WordParagraphFormat nativeBase,
        TextStyleDefinition? definition, TextStyleDefinition? nativeDefinition)
    {
        if (!hasStyle) { return (effective.Before, effective.After); }

        // A local automatic margin stays on the paragraph, including when it
        // happens to equal a value supplied by its contextual group or parent.
        var automatic = definition is not null && (definition != nativeDefinition || definition.UsesDirectMargins)
            ? definition.Patch.Paragraph : null;
        var cell = inherited.Paragraph;
        var source = definition is not null && (cell.Before is not null || cell.After is not null)
            ? styles.Format(definition).Paragraph : null;
        return (Margin(effective.Before, nativeBase.Before, automatic?.Before, cell.Before, source?.Before),
            Margin(effective.After, nativeBase.After, automatic?.After, cell.After, source?.After));

        static int? Margin(int? value, int? native, int? automatic, int? cell, int? source)
            => value == native && automatic is null && (cell is null || source is not null) ? null : value;
    }

    private (WordStyleFormat Format, WordListParagraph? List) ReadParagraphStructure(XmlPart xml, TextStyleDefinition? definition, WordStyleFormat format, WordListParagraph? list)
    {
        if (!textBoxStory && (cellDepth != 0 || stylesDocument) && (format.Paragraph.BreakBefore is "page" or "column" || format.Paragraph.BreakAfter is "page" or "column"))
        { context.Unsupported("Page/column breaks inside table cells or headers/footers have no qualified mapping and are omitted; text is retained."); }
        if (xml.Is(OdfPackage.Text, "h"))
        {
            var heading = headings.Read(xml, format.ListStyle, list, new OdtListStyleReader(StyleReader(), numbering, context));
            list = heading.Numbering;
            format = format with { Paragraph = format.Paragraph with { OutlineLevel = heading.Level } };
            xml.CheckAttributes((OdfPackage.Text, "style-name"), (OdfPackage.Text, "outline-level"), (OdfPackage.Text, "restart-numbering"), (OdfPackage.Text, "start-value"), (OdfPackage.Text, "is-list-header"), (OdfPackage.LibreOfficeExtension, "marker-style-name"));
        }
        else
        {
            // A style's default outline level governs a future style-assignment action,
            // not the meaning of an existing text:p that happens to use that style.
            if (format.DefaultOutline is not null) { format = format with { Paragraph = format.Paragraph with { OutlineLevel = 9 } }; }
            xml.CheckAttributes((OdfPackage.Text, "style-name"), (OdfPackage.LibreOfficeExtension, "marker-style-name"));
        }
        if (list is not null)
        {
            numbering.ObserveLabelDirection(list, format.Paragraph.Direction);
            if (list.NumberingId is not null && list.Layout.LegacyPositioning)
            {
                var paragraph = format.Paragraph;
                var sourceLeft = paragraph.Left.GetValueOrDefault();
                var offset = ignoreNumberedFirstLineIndent ? 0 : paragraph.FirstLine.GetValueOrDefault();
                if (list.VisibleLabel && offset != 0 && (list.Layout.FirstLine != 0 || list.Layout.MinimumLabelDistance != 0))
                {
                    context.Unsupported("A legacy label width combined with a first-line offset has no qualified body-position mapping. The label and continuation indent are retained.");
                }
                format = format with { Paragraph = paragraph with
                {
                    Left = ListIndent((long)list.Layout.Left + sourceLeft),
                    FirstLine = list.VisibleLabel
                        ? list.Layout.LegacyFirstLine(paragraph.Direction == ParagraphDirection.RightToLeft, offset, context)
                        : ListIndent((long)list.Layout.FirstLine + offset)
                } };
                return (format, list with { SourceTabIndent = sourceLeft });
            }
            // List alignment precedes paragraph defaults; explicit paragraph style properties
            // override the matching list properties independently (ODF 17.20).
            var explicitProperties = definition is null ? WordStyleFormat.Empty.Paragraph : styles.Format(definition).Paragraph;
            format = format with { Paragraph = format.Paragraph with
            {
                Left = explicitProperties.Left ?? (list.NumberingId is null ? list.Layout.Left : null),
                FirstLine = ignoreNumberedFirstLineIndent && list.NumberingId is not null && explicitProperties.FirstLine is not null
                    ? 0 : explicitProperties.FirstLine ?? (list.NumberingId is null ? 0 : null)
            } };
            list = numbering.ApplyIndentTab(list, format.Paragraph, styles.RelativeTabs);
        }
        return (format, list);

        int ListIndent(long value)
        {
            if (value is < int.MinValue or > int.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The combined list indentation exceeds native Word units."); }
            return (int)value;
        }
    }

    private Task WriteParagraphContentAsync(XmlPart xml, XmlWriter writer, WordParagraph paragraph, WordParagraphFormat format, int leadingIndent, ParagraphContinuation? continuation, bool shapeLabel)
        => WriteInlineAsync(xml, writer, paragraph, format, leadingIndent, continuation, shapeLabel, xml.Reader.Depth,
            false, false, InlineHistoryPaint.None);

    private enum InlineHistoryPaint { None, NoteBookmark, CellHistory }

    private async Task<bool> WriteInlineAsync(XmlPart xml, XmlWriter writer, WordParagraph paragraph, WordParagraphFormat format,
        int leadingIndent, ParagraphContinuation? continuation, bool shapeLabel, int depth, bool current, bool rubyFallback,
        InlineHistoryPaint historyPaint, int? anchorDepth = null, bool checkedTabGrid = false)
    {
        using var nestedRubies = rubyFallback ? new RubyFallbackFrames(this, budget, context) : null;
        var firstChild = true;
        var wrappedDeletion = WrappedLinkDeletion.None;
        if (current || !xml.Reader.IsEmptyElement)
        {
            while (current || await xml.ReadAsync().ConfigureAwait(false))
            {
                current = false;
                var leading = firstChild && xml.Reader.Depth == depth + 1;
                firstChild = false;
                if (nestedRubies is not null && await nestedRubies.HandleAsync(xml).ConfigureAwait(false)) { continue; }
                var reader = xml.Reader;
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.Depth == depth) { break; }
                    if (reader.Depth == anchorDepth)
                    {
                        if (wrappedDeletion != WrappedLinkDeletion.EntireLink) { await paragraph.EndLinkAsync().ConfigureAwait(false); }
                        anchorDepth = null;
                        wrappedDeletion = WrappedLinkDeletion.None;
                    }
                    paragraph.Exit(reader.Depth);
                }
                else if (shapeLabel && reader.NodeType == XmlNodeType.Element && (reader.NamespaceURI != OdfPackage.Text
                    || reader.LocalName is not ("span" or "s" or "a" or "tab" or "line-break" or "ruby")))
                {
                    xml.Unsupported("This shape label element and its content have no qualified native mapping and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (textBoxStory && reader.NodeType == XmlNodeType.Element
                    && (IsChangeMarker(xml) || reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "bookmark" or "bookmark-start" or "bookmark-end" or "note" or "note-ref"
                        || reader.NamespaceURI == OdfPackage.Office && reader.LocalName is "annotation" or "annotation-end"
                        || DocumentVariables.IsField(xml) || OdtShapeReader.IsShape(reader)))
                {
                    xml.Unsupported("This text frame inline element and its content have no qualified textbox-story mapping and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (IsChangeMarker(xml))
                { await ReadChangeMarkerAsync(xml, writer, paragraph, continuation, leading, wrappedDeletion).ConfigureAwait(false); }
                else if (xml.Is(OdfPackage.Text, "span"))
                {
                    var (run, id) = ReadInlineStyle(xml, historyPaint, out var namedPaintOpacity);
                    paragraph.Enter(reader.Depth, run, id, namedPaintOpacity);
                    if (reader.IsEmptyElement) { paragraph.Exit(reader.Depth); }
                }
                else if (xml.Is(OdfPackage.Text, "s"))
                {
                    await paragraph.SpacesAsync(ReadInlineSpaces(xml)).ConfigureAwait(false);
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "ruby"))
                {
                    checkedTabGrid = await WriteRubyAsync(xml, writer, paragraph, format, leadingIndent, continuation, shapeLabel,
                        anchorDepth, checkedTabGrid).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "a") || xml.Is(OdtGraphicStyleReader.Draw, "a"))
                {
                    if (anchorDepth is not null) { context.Invalid("Nested source hyperlinks are not valid paragraph markup."); }
                    wrappedDeletion = deletionBody is null && continuation is { Heading: false, List: null, Format.ControlsLayout: false }
                        && !stylesDocument && !textBoxStory && !suppressIdentities
                        && (noteBody is null ? reader.Depth == 4 && cellDepth == 0
                            : reader.Depth == noteChangeMarkerDepth && cellDepth == 1)
                        ? CurrentRevisions.WrappedDeletionAt(xml.Position) : WrappedLinkDeletion.None;
                    if (wrappedDeletion != WrappedLinkDeletion.EntireLink)
                    { BeginParagraphLink(xml, paragraph, continuation is { OrdinaryBody: true }); }
                    anchorDepth = reader.Depth;
                    if (reader.IsEmptyElement)
                    {
                        await paragraph.EndLinkAsync().ConfigureAwait(false);
                        paragraph.Exit(reader.Depth);
                        anchorDepth = null;
                    }
                }
                else if (DocumentLinks.IsBookmarkToken(xml))
                {
                    if (paragraph.CrossingComments is { } crossing
                        && crossing.ForHelper(reader.GetAttribute("name", OdfPackage.Text)) is { } crossingId)
                    {
                        await paragraph.CrossingCommentStartAsync(crossingId).ConfigureAwait(false);
                        await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                        continue;
                    }
                    if (deletionBody is not null && paragraph.GroupedDeletionParagraph is { } historicalParagraph
                        && Comments.IsStaleWriterHelper(historicalParagraph, reader.GetAttribute("name", OdfPackage.Text)))
                    {
                        await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                        continue;
                    }
                    var bookmark = deletionBody is null ? links.Bookmark(xml, suppressIdentities)
                        : paragraph.GroupedDeletion ? links.DeletedBookmark(xml) : null;
                    if (deletionBody is not null && bookmark is null)
                    { context.Unsupported("Bookmark identities in deleted content have no qualified history binding and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                    var token = reader.LocalName;
                    xml.CheckAttributes((OdfPackage.Text, "name"));
                    if (bookmark is not null)
                    {
                        if (token != "bookmark-end") { await paragraph.BookmarkAsync(bookmark, false).ConfigureAwait(false); }
                        if (token != "bookmark-start") { await paragraph.BookmarkAsync(bookmark, true).ConfigureAwait(false); }
                    }
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "note"))
                {
                    await WriteParagraphNoteAsync(xml, paragraph).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Office, "annotation"))
                {
                    // Reading an earlier comment body can advance the XML cursor to a nested paragraph.
                    var historicalStart = deletionBody is not null && paragraph.GroupedDeletionParagraph is { } deletedParagraph
                        && (Comments.IsHistoricalStart(deletedParagraph, xml.AnnotationPosition)
                            || paragraph.CrossingComments?.InteriorPoints.Contains(xml.AnnotationPosition) == true);
                    if ((deletionBody is not null && !historicalStart) || commentBody || stylesDocument || noteBody is not null)
                    {
                        context.Unsupported(deletionBody is not null
                            ? "This annotation in deleted content has no qualified native comment anchor and is omitted."
                            : "Annotations in comments, notes or headers/footers have no qualified native anchor and are omitted.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        var liveDirectAnchor = reader.Depth == depth + 1 && !suppressIdentities && !historicalStart
                            && CurrentRevisions.ActiveCount == 0;
                        var allowResolved = liveDirectAnchor && depth == 3 && cellDepth == 0;
                        var allowThread = allowResolved || liveDirectAnchor && cellDepth == 1;
                        var allowResolvedThread = canKeepResolvedCommentThread && styles.HasJustifiedParagraphs
                            && (cellDepth == 1 || !contentNeeds.HasTableOrDrawing);
                        var allowLegacyMixedThread = canKeepLegacyMixedRange && cellDepth == 0 && styles.HasJustifiedParagraphs;
                        var comment = await Comments.ReadAsync(xml, suppressIdentities, historicalStart, allowResolved, allowThread,
                            allowResolvedThread, allowLegacyMixedThread).ConfigureAwait(false);
                        if (comment is { StartsInDeletion: false }) { await paragraph.CommentAsync(comment, false).ConfigureAwait(false); }
                    }
                }
                else if (xml.Is(OdfPackage.Office, "annotation-end"))
                {
                    xml.CheckAttributes((OdfPackage.Office, "name"));
                    if (!commentBody && !stylesDocument && noteBody is null && Comments.End(xml, paragraph.GroupedDeletion) is { } comment)
                    { await paragraph.CommentAsync(comment, true).ConfigureAwait(false); }
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (DocumentVariables.IsField(xml))
                {
                    if (deletionBody is not null && !(paragraph.GroupedDeletion && DocumentVariables.IsOrdinaryUserGetter(xml)
                        && (reader.Depth == depth + 1 || paragraph.GroupedDeletionAllowsStyledGetters && reader.Depth == depth + 2)))
                    { context.Unsupported("Deleted variable bindings have no qualified history mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else { await new OdtVariableFieldReader(Variables, links, budget, context).WriteAsync(xml, paragraph, stylesDocument || noteBody is not null || commentBody, suppressIdentities, retainFieldCaches).ConfigureAwait(false); }
                }
                else if (OdtFieldReader.IsField(xml))
                {
                    await new OdtFieldReader(links, temporal, properties, stylesDocument, emptyDatabaseFieldsHideParagraphs, context)
                        .WriteAsync(xml, paragraph, retainFieldCaches, noteBody?.Historical == true).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "tab") || xml.Is(OdfPackage.Text, "line-break"))
                {
                    textBoxHasLineBreak |= textBoxStory && xml.Reader.LocalName == "line-break";
                    var token = reader.LocalName == "tab" ? "tab" : "br";
                    if (token == "tab" && !checkedTabGrid)
                    {
                        CheckInlineTabGrid(format, leadingIndent, continuation?.List);
                        checkedTabGrid = true;
                    }
                    xml.CheckAttributes();
                    await paragraph.TokenAsync(token, true).ConfigureAwait(false);
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (OdtShapeReader.IsDrawing(reader))
                {
                    var note = noteBody is not null && !textBoxStory;
                    var rectangle = note && xml.Is(OdtGraphicStyleReader.Draw, "rect")
                        && reader.GetAttribute("transform", OdtGraphicStyleReader.Draw) is null;
                    if (await ReadDrawingAsync(xml, format, null, shapeLabel || deletionBody is not null ? null : paragraph,
                            false, continuation is { OrdinaryBody: true })
                        .ConfigureAwait(false) is { } drawing)
                    {
                        if (note)
                        { await paragraph.NoteDrawingAsync(drawing, images, rectangle).ConfigureAwait(false); }
                        else { await paragraph.DrawingAsync(drawing).ConfigureAwait(false); }
                    }
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("This inline document element and its content have no preservation mapping and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        await paragraph.CharactersAsync(new string(xml.TextChunk(count))).ConfigureAwait(false);
                    }
                }
            }
        }
        return checkedTabGrid;
    }

    private void CheckInlineTabGrid(WordParagraphFormat format, int leadingIndent, WordListParagraph? list)
    {
        if (tabPlacement != TabPlacementPolicy.None) { ObserveTabPlacement(HasCustomTabStop(format, list)); }
        styles.CheckAutomaticTabGrid(leadingIndent);
        if (list?.BodyTabMayUseSkippedIndent == true)
        { context.Unsupported("Word can use the hanging indent for a body tab between an early ordinary stop and a later list stop. The authored tabs are retained."); }
    }

    private (WordRunFormat Run, string? Style) ReadInlineStyle(XmlPart xml)
        => ReadInlineStyle(xml, InlineHistoryPaint.None, out _);

    private (WordRunFormat Run, string? Style) ReadInlineStyle(XmlPart xml, InlineHistoryPaint historyPaint,
        out int? namedPaintOpacity)
    {
        var style = styles.Find(false, xml.Reader.GetAttribute("style-name", OdfPackage.Text), stylesDocument);
        xml.CheckAttributes((OdfPackage.Text, "style-name"));
        namedPaintOpacity = null;
        if (style is { Key.Scope: TextStyleScope.Named, Parent: null, Patch.Run.Color: not null })
        {
            var paint = style.Patch.Run;
            if (historyPaint == InlineHistoryPaint.NoteBookmark) { namedPaintOpacity = paint.Opacity ?? 100000; }
            else if (historyPaint == InlineHistoryPaint.CellHistory && paint is
                { Opacity: null or 100000, AutomaticColor: not true, Outline: not true, Relief: null or WordFontRelief.None, Shadow: null })
            {
                namedPaintOpacity = 100000;
                // A fixed opaque textFill shadows native edits to the style's color after review.
                style.UsesPlainOpaqueCharacterPaint = true;
            }
        }
        return (style is null ? WordStyleFormat.Empty.Run : styles.Format(style).Run, style?.Id);
    }

    private long ReadInlineSpaces(XmlPart xml)
    {
        var count = xml.Reader.GetAttribute("c", OdfPackage.Text);
        var spaces = count is null ? 1L : SpaceCount(count);
        xml.CheckAttributes((OdfPackage.Text, "c"));
        return spaces;
    }

    private void BeginParagraphLink(XmlPart xml, WordParagraph paragraph, bool ordinaryBody)
    {
        var reader = xml.Reader;
        var hyperlink = links.ReadHyperlink(xml, paragraph.GroupedDeletionAllowsLinkFields);
        var style = styles.Find(false, reader.GetAttribute("style-name", OdfPackage.Text), stylesDocument);
        if (reader.GetAttribute("visited-style-name", OdfPackage.Text) is { } visited && visited != reader.GetAttribute("style-name", OdfPackage.Text))
        { context.Unsupported("A separate visited-link style has no native run mapping; the ordinary link style is retained."); }
        xml.CheckAttributes((DocumentLinks.Xlink, "href"), (DocumentLinks.Xlink, "type"), (DocumentLinks.Xlink, "actuate"), (DocumentLinks.Xlink, "show"),
            (OdfPackage.Office, "title"), (OdfPackage.Office, "target-frame-name"), (OdfPackage.Text, "style-name"), (OdfPackage.Text, "visited-style-name"));
        var format = style is null ? WordStyleFormat.Empty.Run : styles.Format(style).Run;
        if (ordinaryBody && HasWriterBuiltInStyleProfile && style is not null
            && hyperlink is { Relationship: not null, Anchor: null, HistoricalField: null }
            && styles.UseWriterHyperlinkStyle(style, format))
        { hyperlink.PaintStyle = style; }
        paragraph.EnterLink(reader.Depth, format, style?.Id, hyperlink);
    }

    private static bool IsChangeMarker(XmlPart xml) => xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == OdfPackage.Text && xml.Reader.LocalName is "change" or "change-start" or "change-end";

    private async Task ReadChangeMarkerAsync(XmlPart xml, XmlWriter writer, WordParagraph? paragraph, ParagraphContinuation? continuation,
        bool leading, WrappedLinkDeletion wrappedDeletion)
    {
        xml.CheckAttributes((OdfPackage.Text, "change-id"));
        if (commentBody && Revisions.HasDeclarations)
        { context.Unsupported("Change tracking inside native comments has no qualified editing behavior; current comment text is retained."); }
        if (deletionBody is not null) { context.Unsupported("Nested change history in deleted content has no qualified reconstruction mapping and is omitted."); }
        else if ((!stylesDocument || pageRevisions is not null) && !commentBody && CurrentRevisions.Marker(xml) is { } source)
        {
            if (source.Kind == "deletion" && !CurrentRevisions.OmittedDeletion(xml.Position))
            {
                if (source.Deletion is not { Count: > 0 } body) { context.Unsupported("This deletion contains no reconstructible paragraph history and is omitted."); }
                else if (paragraph is null)
                {
                    if (source.PriorInsertion is not null) { OmitPriorInsertion(); }
                    if (source.PriorFormatting is not null) { OmitPriorFormatting(); }
                    await WriteDeletedBlocksAsync(source, body, writer, CurrentRevisions.TerminalAt(xml.Position)).ConfigureAwait(false);
                }
                else if (continuation is { } current)
                {
                    var position = xml.Position;
                    var ordinaryFragment = body.Count == 1 && !current.Heading && current.List is null
                        && !stylesDocument && !textBoxStory && !suppressIdentities;
                    var plainHistoricalFragment = ordinaryFragment && xml.Reader.Depth == 4 && noteBody is null && cellDepth == 0;
                    // The live annotation can be read before a deletion queued behind pending whitespace.
                    var positions = body.Source.Positions.Paragraphs;
                    var crossing = plainHistoricalFragment && source.PointUses == 1 && CurrentRevisions.ActiveCount == 0
                        && positions is [var deletedParagraph, ..] && links.CrossingHelpers(deletedParagraph) is { } helpers
                        // Comment bodies have separate paragraph positions in the same spool.
                        && (positions.Count == 1 || helpers.InteriorPoints.First.HasValue)
                        ? Comments.StartCrossings(position, helpers, current.Position, CurrentRevisions, links) : null;
                    var interior = leading && xml.Reader.Depth == 4 && body.StyledInterior is { } styled
                        && source.PointUses == 1 && CurrentRevisions.ActiveCount == 0 && CurrentRevisions.HasSingleDeletionAnchor(current.Position)
                        && !stylesDocument && noteBody is null && !textBoxStory && cellDepth == 0 && !suppressIdentities
                        ? StyledDeletionContinuations(styled, current) : default;
                    var ordinaryNoteFragment = ordinaryFragment && noteBody is not null
                        && xml.Reader.Depth == noteChangeMarkerDepth && cellDepth == 1;
                    var priorInsertion = source.PriorInsertion;
                    if (priorInsertion is not null)
                    {
                        var ordinaryCellFragment = ordinaryFragment && source.DirectCellPriorInsertion
                            && noteBody is null && cellDepth == 1 && xml.Reader.Depth == 7;
                        if ((!plainHistoricalFragment && !ordinaryNoteFragment && !ordinaryCellFragment && wrappedDeletion == WrappedLinkDeletion.None) || source.PointUses != 1
                            || CurrentRevisions.ActiveCount != 0 || current.Format.ControlsLayout)
                        {
                            OmitPriorInsertion();
                            priorInsertion = null;
                        }
                    }
                    if (wrappedDeletion != WrappedLinkDeletion.None
                        && source.WrappedBody is InlineDeletionSupport.MixedLinkRuns or InlineDeletionSupport.LinkWithInlineControl)
                    {
                        context.Unsupported("Writer can drop part of the restored destination or flatten historical styles in a linked deletion. Word can review the earlier insertion in separate fragments. Lossy conversion retains both attributions and the deleted hyperlink with its text runs in the DOCX.");
                    }
                    else if (wrappedDeletion != WrappedLinkDeletion.None && source.WrappedBody == InlineDeletionSupport.TwoNamedSpans)
                    {
                        context.Unsupported("Writer can drop part of the restored destination or flatten the historical styles in a footnote. Word can review the earlier insertion in separate fragments. Lossy conversion retains both attributions and both historical runs in the DOCX.");
                    }
                    else if (wrappedDeletion == WrappedLinkDeletion.EntireLink)
                    {
                        context.Unsupported("Writer can extend a linked deletion's destination to following text after accepting it. Word can review the earlier insertion in separate fragments. Lossy conversion retains both attributions and the deleted hyperlink.");
                    }
                    else if (wrappedDeletion == WrappedLinkDeletion.Interior)
                    {
                        context.Unsupported("Word reviews the earlier insertion in separate fragments. Writer can drop part of the hyperlink when reopening a converted footnote. Lossy conversion retains both attributions and the surviving and deleted linked text.");
                    }
                    var priorFormatting = source.PriorFormatting;
                    if (priorFormatting is not null && (!plainHistoricalFragment || CurrentRevisions.ActiveCount != 0 || current.Format.ControlsLayout))
                    {
                        OmitPriorFormatting();
                        priorFormatting = null;
                    }
                    var historicalNotes = plainHistoricalFragment && source.PointUses == 1 && !source.Moved
                        && source.PriorInsertion is null && source.PriorFormatting is null && CurrentRevisions.ActiveCount == 0
                        && !current.Format.ControlsLayout ? body.HistoricalNotes : HistoricalNoteKinds.None;
                    var noteBookmark = ordinaryNoteFragment && source.StandaloneNoteBookmark != InlineDeletionSupport.None && !leading
                        && source.PointUses == 1 && CurrentRevisions.ActiveCount == 0 && !current.Format.ControlsLayout
                        && CurrentRevisions.HasSingleDeletionAnchor(current.Position);
                    if (noteBookmark && source.StandaloneNoteBookmark == InlineDeletionSupport.TouchingNoteBookmarks)
                    {
                        context.Unsupported("Word and Writer attach text inserted at a shared note bookmark boundary to different ranges. The authored bookmark ranges are retained.");
                    }
                    await paragraph.DeletedAsync(source, inheritHyperlink: wrappedDeletion == WrappedLinkDeletion.None, inheritParagraphPaint: noteBookmark, history => WriteDeletedInlineAsync(source, body, writer, history, current, position,
                        plainHistoricalFragment, noteBookmark, crossing, interior, priorInsertion, priorFormatting, historicalNotes)).ConfigureAwait(false);
                }
            }
            else if ((source.Kind == "insertion" || source.PreviousFormatting is not null) && paragraph is not null)
            { await paragraph.RevisionAsync(source, xml.Reader.LocalName == "change-end").ConfigureAwait(false); }
        }
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A change marker must be empty."); }
        }
    }

    private void OmitPriorInsertion() =>
        context.Unsupported("Earlier insertion history on this deletion has no qualified native attachment and is omitted.");

    private void OmitPriorFormatting() =>
        context.Unsupported("Earlier formatting on this deletion has no qualified native attachment and is omitted.");

    private async Task WriteDeletedNumberedItemAsync(RevisionSource source, WordListParagraph list, XmlWriter writer)
    {
        var body = source.Deletion ?? throw new InvalidOperationException("The numbered deletion has no retained body.");
        var previous = deletionBody; deletionBody = source;
        try
        {
            await using var xml = new XmlPart(body.Source.Open(), budget, context, body.Source.Positions);
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Is(OdfPackage.Text, "p"))
                {
                    // The final empty numbered paragraph is the join sentinel,
                    // while the first is a real historical item in the live list.
                    await WriteParagraphAsync(xml, writer, list).ConfigureAwait(false);
                    return;
                }
            }
            throw new InvalidOperationException("The retained numbered deletion has no paragraph.");
        }
        finally { deletionBody = previous; }
    }

    private async Task WriteDeletedBlocksAsync(RevisionSource source, DeletedParagraphs body, XmlWriter writer, TerminalDeletion? terminal)
    {
        var previous = deletionBody; deletionBody = source;
        try
        {
            await using var xml = new XmlPart(body.Source.Open(), budget, context, body.Source.Positions);
            await xml.ReadAsync().ConfigureAwait(false); var depth = xml.Reader.Depth; var index = 0;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h"))
                {
                    index++; DeletedParagraphEnd? end = null;
                    if (index == body.Count && terminal is not null)
                    {
                        var current = previousParagraph is { } prior && prior.Position == terminal.Previous ? prior
                            : throw new InvalidOperationException("A terminal deletion lost its preceding paragraph properties.");
                        end = new(terminal.Next is null ? current : null, terminal.Next is null ? null : CurrentRevisions.Next(terminal.Next));
                    }
                    await WriteParagraphAsync(xml, writer, null, end).ConfigureAwait(false);
                }
            }
        }
        finally { deletionBody = previous; }
    }

    private (ParagraphContinuation? First, ParagraphContinuation? Second, bool FollowsNamedSideIndents) StyledDeletionContinuations(
        StyledDeletionInterior styled, ParagraphContinuation current)
    {
        if (current.Style != styled.Join.Id || current.Heading || current.List is not null
            || current.Format.ControlsLayout || current.Format.Paragraph.ContextualSpacing == true || current.MarkFont is not null
            || current.PageBreak || current.Ending is not null || inherited != WordStyleFormat.Empty)
        { return default; }
        if (styled.ExtendedSideIndents)
        { return (null, null, styles.ParagraphFormat(styled.Join) == current.Format); }

        var first = StyledDeletionContinuation(styled.Paragraph, current);
        if (styled.SecondParagraph is not { } secondStyle) { return (first, null, false); }
        var second = StyledDeletionContinuation(secondStyle, current);
        return first is { UseStyleIndents: true } && second is { UseStyleIndents: true } && first.Value.Style != second.Value.Style
            ? (first, second, false) : default;
    }

    private ParagraphContinuation? StyledDeletionContinuation(TextStyleDefinition style, ParagraphContinuation current)
    {
        if (current.Style == style.Id) { return null; }
        var historical = styles.ParagraphFormat(style);
        var live = current.Format.Paragraph;
        var paragraph = historical.Paragraph;
        // Deleted text keeps the survivor's run defaults and revision owner.
        var keepsNamedTrailingIndent = StyledDeletionInterior.KeepsNamedTrailingIndent(style, historical, current.Format);
        if (!keepsNamedTrailingIndent
            && historical with { Paragraph = paragraph with { Alignment = live.Alignment, Left = live.Left, Before = live.Before } } != current.Format)
        { return null; }

        return WithHistoricalParagraphStyle(style, historical, current, keepsNamedTrailingIndent);
    }

    private ParagraphContinuation WithHistoricalParagraphStyle(TextStyleDefinition style, WordStyleFormat historical,
        ParagraphContinuation current, bool useNamedIndents)
    {
        var paragraph = historical.Paragraph;
        return current with
        {
            Format = historical,
            Style = style.Id,
            NativeBase = paragraph,
            Margins = DirectMargins(paragraph, true, paragraph, style, style),
            UseStyleIndents = useNamedIndents
        };
    }

    private async Task WriteDeletedInlineAsync(RevisionSource source, DeletedParagraphs body, XmlWriter writer, WordParagraph history,
        ParagraphContinuation current, XmlSourcePosition position, bool plainHistoricalFragment, bool noteBookmark, CrossingCommentStarts? crossingComments,
        (ParagraphContinuation? First, ParagraphContinuation? Second, bool FollowsNamedSideIndents) interior, RevisionAttribution? priorInsertion, RevisionSource? priorFormatting, HistoricalNoteKinds historicalNotes)
    {
        var previous = deletionBody; deletionBody = source;
        try
        {
            await using var xml = new XmlPart(body.Source.Open(), budget, context, body.Source.Positions);
            await xml.ReadAsync().ConfigureAwait(false); var depth = xml.Reader.Depth; var index = 0;
            WordRevision? deferredMark = null;
            if (priorInsertion is not null)
            { await CurrentRevisions.NextInsertion(priorInsertion).StartAsync(writer).ConfigureAwait(false); }
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h"))
                {
                    if (index == 0 && current.Heading != xml.Is(OdfPackage.Text, "h"))
                    { context.Unsupported("This deletion starts with a different paragraph/heading kind; the current kind is retained."); }
                    var properties = PropertiesAt(index);
                    if (index != 0)
                    {
                        var definition = styles.Find(true, xml.Reader.GetAttribute("style-name", OdfPackage.Text), stylesDocument);
                        var format = styles.ParagraphFormat(definition, inherited);
                        if (interior.FollowsNamedSideIndents)
                        {
                            if (definition is { } named && named.Id != current.Style)
                            { properties = WithHistoricalParagraphStyle(named, format, current, useNamedIndents: true); }
                            await properties.StartAsync(writer, deferredMark, first: false, columnBreak: false, context).ConfigureAwait(false);
                        }
                        if (format != properties.Format || current.Heading != xml.Is(OdfPackage.Text, "h"))
                        { context.Unsupported("Historical paragraph formatting across this deletion has no qualified revision mapping; current formatting is retained."); }
                    }
                    xml.CheckAttributes((OdfPackage.Text, "style-name"), (OdfPackage.Text, "outline-level"), (OdfPackage.Text, "restart-numbering"), (OdfPackage.Text, "start-value"), (OdfPackage.Text, "is-list-header"));
                    var leading = properties.Format.Paragraph.LeadingIndent(properties.List, true, context);
                    if (priorInsertion is not null || priorFormatting is not null)
                    {
                        await history.BeginGroupedDeletionAsync(xml.ParagraphPosition, null, allowsStyledGetters: false, allowsNotes: false, allowsLinkFields: priorInsertion is not null).ConfigureAwait(false);
                        if (priorFormatting is not null) { await history.RevisionAsync(priorFormatting, false).ConfigureAwait(false); }
                    }
                    else if (historicalNotes != HistoricalNoteKinds.None)
                    {
                        historicalNoteLists |= (historicalNotes & HistoricalNoteKinds.List) != 0;
                        if ((historicalNotes & HistoricalNoteKinds.Automatic) != 0)
                        {
                            context.Unsupported(body.Source.Positions.Notes.Count == 1
                                ? "Word can count a pending deleted note when numbering later notes. Lossy conversion retains the note and its body in the deletion."
                                : "Word can count pending deleted notes when numbering later notes. Lossy conversion retains the notes and their bodies in the deletion.");
                        }
                        if ((historicalNotes & HistoricalNoteKinds.Custom) != 0)
                        {
                            context.Unsupported("Writer can lose custom note labels when reopening ODT deletion history and can retain labels separately in DOCX text. Lossy conversion keeps the marks and note bodies in the deletion.");
                        }
                        await history.BeginGroupedDeletionAsync(xml.ParagraphPosition, null, allowsStyledGetters: false, allowsNotes: true, allowsLinkFields: false).ConfigureAwait(false);
                    }
                    else if (noteBookmark)
                    {
                        await history.BeginGroupedDeletionAsync(xml.ParagraphPosition, null, allowsStyledGetters: false, allowsNotes: false, allowsLinkFields: false).ConfigureAwait(false);
                    }
                    else if (plainHistoricalFragment)
                    {
                        var getters = Variables.HasHistoricalGetters(xml.ParagraphPosition, out var needsBookmarks, out var needsComment);
                        var bookmarks = links.HasDeletedBookmarks(xml.ParagraphPosition, out var needsGetters) && source.PointUses == 1;
                        var needsGetter = false;
                        var historicalStyle = DocumentComments.HistoricalStyle.Plain;
                        var comment = source.PointUses == 1 && Comments.HasHistoricalAnchor(xml.ParagraphPosition, out needsGetter, out historicalStyle);
                        if (historicalStyle == DocumentComments.HistoricalStyle.StyledPoint)
                        {
                            context.Unsupported("Writer can split a styled deletion containing a point comment into separate review actions. "
                                + "Accepting one action in Writer can leave the comment and some text pending. "
                                + "Lossy conversion retains the point and the styled text in one native deletion.");
                        }
                        if (historicalStyle == DocumentComments.HistoricalStyle.StyledRange
                            && (revisionProtectionEnablesTracking || CurrentRevisions.TrackChanges == true))
                        {
                            context.Unsupported("With change recording enabled, removing a pending styled range comment can recreate it as a point "
                                + "on Writer save and reopen. Writer can then split the converted deletion into separate review actions. "
                                + "Lossy conversion retains the full comment range and styled deletion.");
                        }
                        var pointWithGetter = comment && needsGetter && getters && needsComment;
                        if (pointWithGetter)
                        {
                            context.Unsupported("Word can keep a deleted field's cached value after a variable edit and rejection. "
                                + "Writer can split the native deletion into separate review actions. Lossy conversion retains the point comment and shared field binding.");
                        }
                        var standaloneGetters = getters && !needsBookmarks && !needsComment;
                        if (crossingComments.HasValue || pointWithGetter || comment && !needsGetter
                            || standaloneGetters || bookmarks && (!needsGetters || getters))
                        { await history.BeginGroupedDeletionAsync(xml.ParagraphPosition, crossingComments, standaloneGetters, allowsNotes: false, allowsLinkFields: false).ConfigureAwait(false); }
                    }
                    var historyPaint = noteBookmark ? InlineHistoryPaint.NoteBookmark
                        : priorInsertion is not null && source.KeepsCellHistoryPaint ? InlineHistoryPaint.CellHistory : InlineHistoryPaint.None;
                    await WriteInlineAsync(xml, writer, history, properties.Format.Paragraph, leading, null, false,
                        xml.Reader.Depth, false, false, historyPaint).ConfigureAwait(false);
                    index++;
                    if (index != body.Count)
                    {
                        await history.NextDeletedParagraphAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
                        if (current.MoveFrom is { } origin) { await origin.EndMoveRangeAsync(writer).ConfigureAwait(false); }
                        var mark = index < body.Count - 1 ? CurrentRevisions.Next(source) : CurrentRevisions.ContinuationMark(position, current.Position);
                        // An extended deletion's styles were checked in the source snapshot.
                        // Open its next output paragraph once the corresponding source style is known.
                        if (interior.FollowsNamedSideIndents) { deferredMark = mark; }
                        else { await PropertiesAt(index).StartAsync(writer, mark, first: false, columnBreak: false, context).ConfigureAwait(false); }
                    }
                }
            }
            await history.FinishDeletedFragmentAsync().ConfigureAwait(false);
            if (priorInsertion is not null) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
        }
        finally { deletionBody = previous; }

        ParagraphContinuation PropertiesAt(int index) => index switch
        {
            1 => interior.First ?? current,
            2 => interior.Second ?? current,
            _ => current
        };
    }

    private readonly record struct ParagraphContinuation(XmlSourcePosition Position, WordStyleFormat Format, string? Style, WordListParagraph? List,
        WordParagraphFormat NativeBase, (int? Before, int? After) Margins, int? FirstLineCharacters, bool RelativeTabs, WordParagraphMark? MarkFont, bool PageBreak,
        bool InheritsNamedLine, bool UseStyleIndents, Func<XmlWriter, Task>? Ending, bool Heading)
    {
        public WordParagraphNumberingHistory? NumberingHistory { get; init; }
        public WordRevision? MoveFrom { get; init; }
        public bool OrdinaryBody { get; init; }
        public bool UsesNamedKeepNext { get; init; }
        public bool UsesNamedKeepLines { get; init; }
        public bool InheritsNamedWidowControl { get; init; }
        public bool UsesNamedGridSnap { get; init; }
        public NamedAlignmentUse NamedAlignment { get; init; }
        public bool UsesNamedTabs { get; init; }
        public bool InheritsNamedContextualSpacing { get; init; }
        public bool HasLocalGlyphAlignment { get; init; }
        public int? ExtendedCommentId { get; init; }
        public bool HasHiddenMark => MarkFont is { Authored: true, Font.Hidden: true };

        public async Task StartAsync(XmlWriter writer, WordRevision? revision, bool first, bool columnBreak, ConversionContext context)
        {
            await DocxWriter.Start(writer, "p").ConfigureAwait(false);
            if (first && ExtendedCommentId is { } commentId)
            { await DocxWriter.WriteCommentParagraphIdAsync(writer, commentId).ConfigureAwait(false); }
            var paragraph = InheritsNamedLine ? Format.Paragraph with { LineSpacing = null } : Format.Paragraph;
            // Writer imports a direct contextual reset as direct vertical margins.
            if (InheritsNamedContextualSpacing) { paragraph = paragraph with { ContextualSpacing = null }; }
            if (UseStyleIndents) { paragraph = paragraph with { Left = null, Right = null, FirstLine = null }; }
            if (UsesNamedKeepNext) { paragraph = paragraph with { KeepNext = null }; }
            if (UsesNamedKeepLines) { paragraph = paragraph with { KeepLines = null }; }
            if (InheritsNamedWidowControl) { paragraph = paragraph with { Widows = null, Orphans = null }; }
            if (UsesNamedGridSnap) { paragraph = paragraph with { SnapToGrid = null }; }
            if (NamedAlignment != NamedAlignmentUse.None)
            {
                paragraph = paragraph with
                {
                    Alignment = null,
                    ContextualSpacing = NamedAlignment == NamedAlignmentUse.AlignmentAndContextualSpacing
                        ? null : paragraph.ContextualSpacing,
                    Direction = NamedAlignment == NamedAlignmentUse.AlignmentIndentsAndDirection
                        || NamedAlignment != NamedAlignmentUse.AlignmentWithLocalDirection && paragraph.HasLogicalAlignment
                        ? null : paragraph.Direction
                };
            }
            if (UsesNamedTabs) { paragraph = paragraph with { Tabs = null }; }
            if (!HasLocalGlyphAlignment && paragraph.GlyphAlignment is not null && paragraph.GlyphAlignment == NativeBase.GlyphAlignment)
            { paragraph = paragraph with { GlyphAlignment = null }; }
            await DocxWriter.WriteParagraphPropertiesAsync(writer, Style, paragraph, List, NativeBase, RelativeTabs, MarkFont,
                first && PageBreak ? true : null, revision?.Deletion == true ? null : Ending, revision, Margins,
                FirstLineCharacters, NumberingHistory, context).ConfigureAwait(false);
            if (columnBreak)
            {
                await DocxWriter.Start(writer, "r").ConfigureAwait(false);
                await DocxWriter.Start(writer, "br").ConfigureAwait(false);
                await DocxWriter.Attribute(writer, "type", "column").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
    }
    private readonly record struct NumberedRestart(RevisionSource Source, int LiveId, int HistoricalId, int Remaining);

    private readonly record struct DeletedParagraphEnd(ParagraphContinuation? Properties, WordRevision? Revision);

    private async Task WriteParagraphNoteAsync(XmlPart xml, WordParagraph paragraph)
    {
        var historical = deletionBody is not null && paragraph.GroupedDeletionAllowsNotes;
        var secondary = stylesDocument || noteBody is not null || commentBody;
        if (secondary || deletionBody is not null && !historical)
        {
            context.Unsupported(secondary
                ? "Notes inside headers/footers, comments or other notes have no qualified mapping and are omitted."
                : "This tracked deletion cannot retain the note and its body. The note is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false);
        }
        else
        {
            if (historical)
            {
                var endnote = xml.Reader.GetAttribute("note-class", OdfPackage.Text) == "endnote";
                if (!Notes.HasBodies(endnote))
                {
                    if (endnote && separateEndnotePages) { ReportSeparateEndnotePages(); }
                    if (!endnote && footnotesAtPageEnd && layouts.HasLocalColumns)
                    {
                        var part = context.Part; context.Part = "settings.xml";
                        try { context.Unsupported("FootnoteInColumnToPageEnd has no qualified page-wide mapping when the only footnotes are in deletion history. Lossy conversion keeps the notes in native text columns."); }
                        finally { context.Part = part; }
                    }
                }
            }
            var target = historical ? null : links.NoteBookmark(xml, suppressIdentities);
            var note = await Notes.ReadAsync(xml, suppressIdentities, historical).ConfigureAwait(false);
            var reference = styles.FindNamed(false, Notes.Settings(note.Endnote).ReferenceStyle);
            if (target is not null) { await paragraph.BookmarkAsync(target, false).ConfigureAwait(false); }
            await paragraph.NoteAsync(note, reference is null ? new() : styles.Format(reference).Run, reference?.Id, false).ConfigureAwait(false);
            if (target is not null) { await paragraph.BookmarkAsync(target, true).ConfigureAwait(false); }
        }
    }

    private void ReportSeparateEndnotePages()
    {
        var part = context.Part; context.Part = "settings.xml";
        try { context.Unsupported("ContinuousEndnotes=false starts endnotes on a separate page in Writer. Lossy conversion keeps editable notes at the end of the document in Word's native flow."); }
        finally { context.Part = part; }
    }

    private long SpaceCount(string value)
    {
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0 || digits.IndexOfAnyExcept('0') < 0)
        {
            context.Invalid("The explicit space count must be a positive integer.");
        }
        if (!ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > uint.MaxValue)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                "The explicit spaces alone exceed the ZIP32 part size bound.");
        }
        return (long)count;
    }

    private OdtStyleReader StyleReader() => new(styles, numbering, tables, graphics, pages, context);

    private void ObserveParagraphShading(WordParagraphFormat format)
    {
        if (!textBoxStory && !commentBody && deletionBody is null && format.Background is { Color: not null })
        { hasParagraphOrCellShading = true; }
    }

    private async Task<WordDrawingFrame?> ReadDrawingAsync(XmlPart xml, WordParagraphFormat format, int? pageLimit,
        WordParagraph? equationParagraph, bool textBoxBlock, bool ordinaryInlineOwner, FrameRelativePictures? pictures = null)
    {
        var boxWidth = default(TextBoxWidth);
        if (!textBoxStory && deletionBody is null && (contentNeeds.TextBoxes || storyNeeds.TextBoxes))
        {
            const long EmusPerTwip = 635;
            var available = ContainerWidth() - Math.Max(0, format.Left ?? 0L) - Math.Max(0, format.Right ?? 0L);
            boxWidth = new((int)Math.Clamp(available * EmusPerTwip, 1, int.MaxValue),
                !stylesDocument && !commentBody && noteBody is null && cellDepth == 0 && !layouts.MultipleColumns && pageLimit is null,
                expandTextFramesForMultipleParagraphs);
        }
        var canPlaceTextBoxPictures = !textBoxStory && !stylesDocument && !commentBody && noteBody is null
            && deletionBody is null && cellDepth == 0 && pageLimit is null;
        var frames = new OdtFrameReader(package, images, graphics, StyleReader(), stylesDocument, textBoxStory,
            textBoxStory || deletionBody is not null ? null : WriteTextBoxAsync, boxWidth,
            ordinaryInlineOwner, canPlaceTextBoxPictures, pictures,
            commentBody || noteBody is not null || textBoxStory || deletionBody is not null ? null : frameBindings,
            suppressIdentities, checkFloatingPictureClipping && !hasUnqualifiedFloatingPictureClipping, noClippingWithWrapPolygon, budget, context);
        var isFrame = xml.Is(OdtGraphicStyleReader.Draw, "frame");
        var targets = !isFrame && canPlaceTextBoxPictures && xml.Is(OdtGraphicStyleReader.Draw, "connector")
            ? connectorPlacements?.At(xml.Position) : null;
        var drawing = isFrame ? await frames.ReadAsync(xml, format, pageLimit, equationParagraph, textBoxBlock).ConfigureAwait(false)
            : await new OdtShapeReader(images, graphics, frames, stylesDocument, budget, context)
                .ReadAsync(xml, format, pageLimit, targets, WriteShapeLabelAsync).ConfigureAwait(false);
        hasUnqualifiedFloatingPictureClipping |= frames.HasPossiblePictureClipping;
        if (pictures is not null && drawing is ImageFrame { Anchor: "frame" }) { return drawing; }
        if (checkDrawingLayoutForJustification && drawing is { Inline: true } && format.LineSpacing?.Rule != WordLineSpacingRule.Exact)
        { hasInlineDrawingWithVariableLineHeight = true; }
        if (deletionBody is not null || drawing is not { Inline: false }) { return drawing; }
        if (checkFormerTextWrapping && drawing.Format.Wrap != "run-through") { hasUnqualifiedFormerTextWrapping = true; }
        var offPageOverride = disableOffPagePositioning && drawing.Format.Wrap == "run-through";
        if (noteBody is not null)
        {
            if (offPageOverride) { pageCaptureNeeds |= PageCaptureNeeds.OffPageOverride; }
            return drawing;
        }
        var hasDetachedPictures = drawing is WordShapeFrame { DetachedPictures.Count: > 0 };
        if (!textBoxStory && !commentBody && (drawing.BehindText || hasDetachedPictures))
        {
            hasDrawingBehindText = true;
            hasBodyDrawingBehindText |= !stylesDocument;
        }
        if (checkFrameOffsets)
        {
            if (hasDetachedPictures) { floatingDrawings = 2; }
            else if (floatingDrawings < 2) { floatingDrawings++; }
            hasWrappingDrawing |= drawing.Format.Wrap != "run-through";
            if (drawing.Anchor is "paragraph" or "char")
            {
                hasTextRelativeDrawing |= drawing.HorizontalRelative is "column" or "character"
                    || drawing.Format.HorizontalRelative is null;
                hasParagraphRelativeThroughDrawing |= drawing.VerticalRelative == "paragraph" && drawing.Format.Wrap == "run-through";
                hasSquareWrappedFrame |= isFrame && drawing.Format.Wrap is null or "parallel";
            }
        }
        var unboundedPlacement = doNotCaptureDrawingsOnPage == true;
        if (drawing.Anchor is "paragraph" or "char")
        {
            hasFormerParagraphOrigin |= useFormerObjectPositioning && drawing.VerticalRelative == "paragraph"
                && drawing.Format.Vertical != "bottom";
            if (checkFrameOffsets || doNotCaptureDrawingsOnPage == true || checkDrawingLayoutForJustification)
            {
                hasNegativeWrappedParagraphOffset |= drawing.VerticalRelative == "paragraph"
                    && drawing.Format.Vertical is null or "from-top" && drawing.Format.Wrap != "run-through" && drawing.Y < 0;
            }
            var canApplyOverride = offPageOverride && IsVisibleDrawingStory && !stylesDocument && drawing.Format.FlowWithText != true;
            unboundedPlacement |= canApplyOverride;
            var overrideMayDiffer = offPageOverride && !canApplyOverride;
            if (doNotCaptureDrawingsOnPage.HasValue || overrideMayDiffer)
            { ObservePageCapture(drawing, unboundedPlacement, overrideMayDiffer); }
        }
        else if (offPageOverride && drawing is ImageFrame or WordShapeFrame { Drawing.Content: WordPrimitive { TextBoxSizing: not null } })
        {
            pageCaptureNeeds |= PageCaptureNeeds.OffPageOverride;
        }
        if (considerWrapOnObjectPosition is { } considerWrap)
        {
            var needsTopAlignment = considerWrap && ObserveFloatingCellAlignment(drawing, format);
            hasUnqualifiedWrapPosition |= !needsTopAlignment && !PreservesWrapPosition(drawing, considerWrap, unboundedPlacement);
        }
        return drawing;
    }

    private int ContainerWidth()
    {
        if (cellDepth > 0 && cellLayout.Width > 0) { return (int)cellLayout.Width; }
        if ((pageStoryWidth ?? pages.MinimumBodyWidth) is { } width) { return width; }
        var page = pages.DefaultPage;
        return page.Width - page.Left - page.Right;
    }

    private bool PreservesWrapPosition(WordDrawingFrame drawing, bool considerWrap, bool unboundedPlacement)
    {
        var format = drawing.Format;
        var wraps = format.Wrap != "run-through";
        if (!wraps && (drawing.Anchor == "page" || unboundedPlacement && format.FlowWithText != true))
        { return true; }

        // Native cell-relative offsets retain the authored cell alignment when
        // Writer does not use wrapping to reposition a drawing or its anchor text.
        return (!wraps || !considerWrap) && IsCellRelativeDrawing(drawing);
    }

    private bool IsCellRelativeDrawing(WordDrawingFrame drawing)
    {
        var format = drawing.Format;
        return format.FlowWithText == true && cellDepth == 1 && !stylesDocument && !textBoxStory && !commentBody
            && drawing.HorizontalRelative == "column" && drawing.VerticalRelative == "paragraph"
            && format.Horizontal is null or "from-left" && format.Vertical is null or "from-top";
    }

    private bool IsVisibleDrawingStory => !textBoxStory && !commentBody && noteBody is null && deletionBody is null
        && (!stylesDocument || readingReferencedPageStory);

    private bool ObserveFloatingCellAlignment(WordDrawingFrame drawing, WordParagraphFormat paragraph)
    {
        if (!IsVisibleDrawingStory) { return false; }
        var through = drawing.Format.Wrap == "run-through";
        const long EmusPerTwip = 635;
        var width = cellLayout.Width - Math.Max(0, paragraph.Left ?? 0) - Math.Max(0, paragraph.Right ?? 0) - Math.Max(0, paragraph.FirstLine ?? 0);
        var height = cellLayout.Height - Math.Max(0, paragraph.Before ?? 0);
        var fits = !(styles.AutomaticIndentIgnoresLineSpacing && paragraph.AutomaticFirstLineIndent == true)
            && IsCellRelativeDrawing(drawing) && drawing is not (ImageFrame { Rotation: not 0 }
                or WordShapeFrame { Drawing.Content: WordGroup or WordPrimitive { TextBoxSizing: not (null or WordTextBoxSizing.Fixed) } })
            && paragraph.Direction is not ParagraphDirection.RightToLeft && paragraph.Left is null or >= 0 && paragraph.FirstLine is null or >= 0
            && drawing.X >= 0 && drawing.Y >= 0 && drawing.Width > 0 && drawing.Height > 0
            && (long)drawing.X + drawing.Width <= width * EmusPerTwip
            && (long)drawing.Y + drawing.Height <= height * EmusPerTwip;
        var wrapped = !through && drawing.Format.Wrap == "parallel" && drawing.Format.WrapContour != true;
        if (fits && cellLayout.VerticallyAligned && (wrapped || through && forceTopAlignmentInCell))
        {
            needsTopAlignmentForThroughDrawing |= through;
            needsTopAlignmentForWrappedDrawing |= wrapped;
            return true;
        }
        hasUnboundedThroughDrawing |= forceTopAlignmentInCell && through && !fits;
        // The compatibility flag affects all native floating anchors in aligned cells.
        hasUnqualifiedNativeCellAnchor |= cellLayout.VerticallyAligned && drawing.LayoutInCell;
        return false;
    }

    private void ObservePageCapture(WordDrawingFrame drawing, bool unbounded, bool overrideMayDiffer)
    {
        if (overrideMayDiffer) { pageCaptureNeeds |= PageCaptureNeeds.OffPageOverride; }
        if (drawing.Format.FlowWithText == true)
        {
            if (!overrideMayDiffer && (drawing.HorizontalRelative is "page" or "margin" || drawing.VerticalRelative is "page" or "margin"))
            { pageCaptureNeeds |= PageCaptureNeeds.FlowConstraint; }
            return;
        }
        if (!unbounded)
        {
            if (!overrideMayDiffer) { pageCaptureNeeds |= PageCaptureNeeds.PageBounds; }
            return;
        }
        if (drawing.HorizontalRelative == "character") { pageCaptureNeeds |= PageCaptureNeeds.CharacterOrigin; }
        // A comment reserves a depth for its outer story without writing a cell.
        var storyDepth = !textBoxStory && commentBody ? 1 : 0;
        if (cellDepth <= storyDepth) { return; }
        pageCaptureNeeds |= PageCaptureNeeds.TableAnchor;
        // Writer's omitted flow constraint behaves like false in these cells.
        drawing.PositionOutsideCell = true;
    }

    private bool CanAlignFloatingCellsAtTop => !hasUnqualifiedNativeCellAnchor
        && (needsTopAlignmentForThroughDrawing || needsTopAlignmentForWrappedDrawing);

    private bool HasInteractingDrawings => floatingDrawings > 1 && hasWrappingDrawing;

    public bool RequiresLegacyDrawingLayout(DocumentSettings settings)
        => CanAlignFloatingCellsAtTop || hasInlineDrawingWithVariableLineHeight || hasNegativeWrappedParagraphOffset
            || (pageCaptureNeeds & PageCaptureNeeds.TableAnchor) != 0
            || HasInteractingDrawings && settings.AddFrameOffsets == true
                && (hasTextRelativeDrawing || hasParagraphRelativeThroughDrawing && settings.AddVerticalFrameOffsets == true);

    public void ReportNewNoteTabPlacement()
    {
        var additional = tabPlacement & ~unqualifiedTabPlacement;
        if (additional == TabPlacementPolicy.None) { return; }
        var part = context.Part;
        context.Part = package.Contains("settings.xml") ? "settings.xml" : "content.xml";
        try { ReportTabPlacement(additional); }
        finally { context.Part = part; }
    }

    private void ReportTabPlacement(TabPlacementPolicy policy)
    {
        if ((policy & TabPlacementPolicy.Overflow) != 0)
        {
            context.Unsupported("TabOverflow can change line breaks at custom tab stops. Lossy conversion retains the tabs and uses native Word layout.");
        }
        if ((policy & TabPlacementPolicy.OverMargin) != 0)
        {
            context.Unsupported("TabOverMargin can change how tabs lay out at the page margin. Lossy conversion retains the tabs and uses native Word layout.");
        }
        if ((policy & TabPlacementPolicy.OverSpacing) != 0)
        {
            context.Unsupported("TabOverSpacing can change how tabs lay out inside a paragraph's end indent. Lossy conversion retains the tabs and uses native Word layout.");
        }
    }

    public bool FinishLayoutSettings(DocumentSettings settings, bool modernLayout)
    {
        var alignFloatingCellsAtTop = !modernLayout && CanAlignFloatingCellsAtTop;
        var cellAlignmentMayDiffer = forceTopAlignmentInCell && hasUnboundedThroughDrawing && hasVerticallyAlignedCell
            || needsTopAlignmentForThroughDrawing && !alignFloatingCellsAtTop;
        hasUnqualifiedWrapPosition |= needsTopAlignmentForWrappedDrawing && !alignFloatingCellsAtTop;
        var headerFooterMayBeCovered = hasBodyDrawingBehindText && hasReferencedPageStoryContent;
        var paintOrderMayDiffer = !settings.BackgroundParaOverDrawings && hasParagraphOrCellShading && hasDrawingBehindText;
        if (hasDrawingBehindText && tableOrRowFillPart is { } tablePart)
        {
            var sourcePart = context.Part;
            context.Part = tablePart;
            try { context.Unsupported("Word uses cell shading to display table or row fills, which can cover a drawing placed behind text. Lossy conversion retains the drawing and the fill with Word's paint order."); }
            finally { context.Part = sourcePart; }
        }
        if (!checkFrameOffsets && !doNotCaptureDrawingsOnPage.HasValue && pageCaptureNeeds == PageCaptureNeeds.None && !hasFormerParagraphOrigin
            && !hasUnqualifiedWrapPosition && !hasUnqualifiedFormerTextWrapping && !hasUnqualifiedFloatingPictureClipping
            && !hasUnqualifiedTableRowKeep && !hasUnqualifiedRowHeightPolicy && !hasUnqualifiedWhitespaceLineHeight && !hasUnqualifiedHiddenTextLineHeight
            && unqualifiedTabPlacement == TabPlacementPolicy.None
            && unqualifiedDrawingPolicies == DrawingPolicies.None && !paintOrderMayDiffer && !headerFooterMayBeCovered
            && !cellAlignmentMayDiffer) { return alignFloatingCellsAtTop; }
        var part = context.Part;
        context.Part = package.Contains("settings.xml") ? "settings.xml" : "content.xml";
        try
        {
            if (hasUnqualifiedHiddenTextLineHeight)
            {
                context.Unsupported("IgnoreHiddenCharsForLineCalculation has no qualified mapping for these hidden text metrics. Lossy conversion retains the hidden text and formatting with native Word layout.");
            }
            if (hasUnqualifiedWhitespaceLineHeight)
            {
                context.Unsupported("IgnoreTabsAndBlanksForLineCalculation can change line metrics. Lossy conversion retains the authored text, whitespace and formatting with native Word line height.");
            }
            ReportTabPlacement(unqualifiedTabPlacement);
            if (hasUnqualifiedTableRowKeep)
            {
                context.Unsupported(tableRowKeep == false
                    ? "TableRowKeep=false disables row keeps based on paragraph formatting in Writer. Lossy conversion retains the paragraph keeps and native Word pagination."
                    : "TableRowKeep=true has no qualified row-keep mapping for this table structure. Lossy conversion retains the paragraph keeps and native Word pagination.");
            }
            if (hasUnqualifiedRowHeightPolicy)
            {
                context.Unsupported(rowHeightIncludesBorders == false
                    ? "MinRowHeightInclBorder=false has no qualified mapping for row heights affected by cell padding or borders. Lossy conversion retains the authored heights, padding and borders with Word's native layout."
                    : "MinRowHeightInclBorder=true has no qualified row-height mapping for these adjacent borders. Lossy conversion retains the authored heights and borders with Word's native layout.");
            }
            if (hasUnqualifiedFormerTextWrapping)
            {
                context.Unsupported("UseFormerTextWrapping can change how text wraps around floating drawings. Lossy conversion uses native Word wrapping.");
            }
            if ((unqualifiedDrawingPolicies & DrawingPolicies.MinimumHeight) != 0)
            {
                context.Unsupported("MsWordCompMinLineHeightByFly can change the height of lines with inline drawings. Lossy conversion uses native Word line height.");
            }
            if ((unqualifiedDrawingPolicies & DrawingPolicies.ClipFrames) != 0)
            {
                context.Unsupported("ClipAsCharacterAnchoredWriterFlyFrames=true can shrink an inline frame to its anchor's text area. Lossy conversion keeps the frame's authored width with native Word layout.");
            }
            if ((unqualifiedDrawingPolicies & DrawingPolicies.FramePaint) != 0)
            {
                context.Unsupported("SubtractFlysAnchoredAtFlys can change how Writer clips backgrounds and borders around frames. Lossy conversion retains supported frames with Word's paint order.");
            }
            if (hasUnqualifiedFloatingPictureClipping)
            {
                context.Unsupported("ClippedPictures selects cropping or scaling for eligible floating animations and image placeholders. Lossy conversion retains supported picture data and uses native Word layout.");
            }
            if (paintOrderMayDiffer)
            {
                context.Unsupported("BackgroundParaOverDrawings=false keeps background drawings visible above overlapping paragraph or cell shading. Lossy conversion retains the drawings and shading with Word's paint order.");
            }
            if (headerFooterMayBeCovered)
            {
                context.Unsupported("PaintHellOverHeaderFooter has no qualified mapping when body drawings behind text can overlap a header or footer. Lossy conversion retains both and uses Word's paint order.");
            }
            if (hasUnqualifiedWrapPosition)
            {
                context.Unsupported("ConsiderTextWrapOnObjPos has no qualified equivalent for the drawing's wrapping and anchor. Lossy conversion retains the drawing and text with native Word layout.");
            }
            if (cellAlignmentMayDiffer)
            {
                context.Unsupported("ForceTopAlignmentInCellWithFloatingAnchor has no qualified mapping for these drawing overlaps or Word compatibility mode. Lossy conversion retains the drawings and authored cell alignment.");
            }
            if ((pageCaptureNeeds & PageCaptureNeeds.FlowConstraint) != 0)
            {
                context.Unsupported("DoNotCaptureDrawObjsOnPage cannot preserve Writer's page-relative placement of a drawing constrained to the text flow. Lossy conversion retains the native Word drawing.");
            }
            if ((pageCaptureNeeds & PageCaptureNeeds.PageBounds) != 0)
            {
                context.Unsupported("DoNotCaptureDrawObjsOnPage=false keeps eligible drawings inside the page, including after edits. Lossy conversion retains editable drawings at their authored coordinates with native Word placement.");
            }
            if ((pageCaptureNeeds & PageCaptureNeeds.OffPageOverride) != 0)
            {
                context.Unsupported("DisableOffPagePositioning=true has no qualified native mapping for these drawing anchors or flow constraints. Lossy conversion retains the editable drawings at their authored offsets with native Word placement.");
            }
            var unboundedSetting = doNotCaptureDrawingsOnPage == true ? "DoNotCaptureDrawObjsOnPage" : "DisableOffPagePositioning";
            if ((pageCaptureNeeds & PageCaptureNeeds.CharacterOrigin) != 0)
            {
                context.Unsupported($"{unboundedSetting}=true has no qualified mapping for the unconstrained character-relative origin. Lossy conversion retains the native Word anchor and offset.");
            }
            if (modernLayout && (pageCaptureNeeds & PageCaptureNeeds.TableAnchor) != 0)
            {
                context.Unsupported($"{unboundedSetting}=true cannot preserve unconstrained drawings anchored in table cells in Word layout mode 15. Lossy conversion retains the drawing and its native anchor.");
            }
            if (modernLayout && hasNegativeWrappedParagraphOffset)
            {
                context.Unsupported("Word layout mode 15 can clamp the negative paragraph-relative offset of a wrapped drawing. Lossy conversion retains the authored position and wrapping with native Word layout.");
            }
            if (checkFrameOffsets) { ReportFrameOffsets(settings, modernLayout); }
            if (hasFormerParagraphOrigin)
            {
                context.Unsupported("UseFormerObjectPositioning can exclude preceding paragraph spacing from a drawing's vertical origin, including after edits. Lossy conversion retains the editable drawing with native Word placement.");
            }
        }
        finally { context.Part = part; }
        return alignFloatingCellsAtTop;
    }

    private void ReportFrameOffsets(DocumentSettings settings, bool modernLayout)
    {
        // Word's legacy modes shift the anchor. Mode 15 uses the unshifted origin.
        var nativeOffsets = !modernLayout;
        var horizontal = settings.AddFrameOffsets == true;
        var vertical = horizontal && settings.AddVerticalFrameOffsets == true;
        if (HasInteractingDrawings && hasTextRelativeDrawing && horizontal != nativeOffsets)
        {
            context.Unsupported("AddFrameOffsets can change the horizontal origin of interacting drawings. Lossy conversion retains the geometry and wrapping in the Word layout mode selected for the document.");
        }
        else if (HasInteractingDrawings && hasParagraphRelativeThroughDrawing && vertical != nativeOffsets)
        {
            context.Unsupported("AddVerticalFrameOffsets can change the vertical origin of interacting wrap-through drawings. Lossy conversion retains the geometry and wrapping in the Word layout mode selected for the document.");
        }
        if (hasTable && hasSquareWrappedFrame)
        {
            context.Unsupported("AddVerticalFrameOffsets can affect the placement of tables beside square-wrapped floating frames. Lossy conversion retains the tables and frames with native Word wrapping.");
        }
    }

    [Flags]
    private enum PageCaptureNeeds { None = 0, PageBounds = 1, FlowConstraint = 2, CharacterOrigin = 4, TableAnchor = 8, OffPageOverride = 16 }

    private async Task<TextBoxBlocks> WriteTextBoxAsync(XmlPart xml, XmlWriter writer, WordStyleFormat textStyle,
        FrameRelativePictures? pictures, TextBoxLineInheritance lineInheritance)
    {
        var previousLists = lists;
        var previousHeadings = headings;
        var previousInherited = inherited;
        var previousCellDepth = cellDepth;
        var previousBlock = lastBlockIsParagraph;
        var previousBody = bodyBlockSeen;
        var previousHiddenMark = pendingHiddenMark;
        try
        {
            textBoxStory = true;
            namedLineTextBox = lineInheritance == TextBoxLineInheritance.None ? null : (xml.Reader.Depth + 1, lineInheritance);
            textBoxBlockCount = 0;
            textBoxHasTable = false;
            textBoxHasLineBreak = false;
            lists = new(styles, numbering, tables, graphics, pages, stylesDocument, context);
            headings = new(numbering, budget, context);
            inherited = textStyle;
            cellDepth = 0;
            lastBlockIsParagraph = false;
            bodyBlockSeen = false;
            pendingHiddenMark = null;
            await WriteTextAsync(xml, writer, pictures).ConfigureAwait(false);
            if (!bodyBlockSeen) { await WriteEmptyParagraphAsync(writer, styles.Default.Overlay(textStyle)).ConfigureAwait(false); }
            return new(textBoxBlockCount > 1, textBoxHasTable, textBoxHasLineBreak);
        }
        finally
        {
            textBoxStory = false;
            namedLineTextBox = null;
            lists = previousLists;
            headings = previousHeadings;
            inherited = previousInherited;
            cellDepth = previousCellDepth;
            lastBlockIsParagraph = previousBlock;
            bodyBlockSeen = previousBody;
            pendingHiddenMark = previousHiddenMark;
        }
    }

    private async Task WriteShapeLabelAsync(XmlPart xml, XmlWriter writer, WordStyleFormat inheritedLabel, string? defaultStyle)
    {
        var sourceStyle = xml.Reader.GetAttribute("style-name", OdfPackage.Text) ?? defaultStyle;
        xml.CheckAttributes((OdfPackage.Text, "style-name"));
        var definition = styles.Find(true, sourceStyle, stylesDocument);
        var format = styles.ParagraphFormat(definition, inheritedLabel);
        styles.ObserveJustification(format.Paragraph);
        var paragraphFont = styles.ParagraphSourceFont(definition, inheritedLabel.Run);
        if (format.ControlsLayout || format.ListStyle is not null)
        { context.Unsupported("A drawing label paragraph has layout or numbering that has no qualified native mapping."); }
        if (styles.AutomaticIndentCharacters(format) is not null)
        { context.Unsupported("Automatic first-line indentation in a drawing label has no qualified native mapping. Lossy conversion retains explicit offsets."); }
        var baseFormat = definition is null ? styles.Default : styles.ParagraphFormat(definition);
        var resetIndent = TextStyles.AutomaticIndentOverride(null, styles.AutomaticIndentCharacters(baseFormat), false);
        format.ValidateTabDelimiters(context);
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        await DocxWriter.WriteParagraphPropertiesAsync(writer, definition?.Id, format.Paragraph, null, baseFormat.Paragraph, styles.RelativeTabs, format.Run,
            resetIndent, null, context).ConfigureAwait(false);
        using var paragraph = new WordParagraph(writer, paragraphFont, styles.Default.Run,
            styles.TextDefault, styles.NeedsScriptTracking, !commentBody, null, null, links, combinationIds, budget, context);
        TrackLineHeightSettings(paragraph, format.Run, null, false);
        await WriteParagraphContentAsync(xml, writer, paragraph, format.Paragraph, format.Paragraph.LeadingIndent(null, true, context), null, true).ConfigureAwait(false);
        await paragraph.FinishAsync().ConfigureAwait(false);
        paragraph.CheckTerminalLine(format.Paragraph.LineSpacing, paragraphFont, format.Run, useBreakFontForTerminalLine, useMarkFontForTerminalLine);
        ObserveLineHeightSettings(paragraph);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
    private async Task WriteExplicitPagesAsync(XmlPart xml, XmlWriter writer, int bodyDepth)
    {
        var sections = layouts.ExplicitPages;
        using var placementMemory = context.Reserve(budget, 4096);
        var byPage = new Dictionary<int, Queue<WordDrawingFrame>>();
        long count = 0;
        try
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == bodyDepth) { break; }
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid("Text document character data requires a paragraph."); }
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (xml.Is(OdfPackage.Text, "page-sequence") ||
                    DocumentLinks.Child(DocumentLinks.Grammar.Block, reader.NamespaceURI, reader.LocalName) != DocumentLinks.Grammar.Omitted)
                { context.Invalid("An explicit page sequence cannot be repeated or mixed with flowing body blocks."); }
                if (OdtShapeReader.IsDrawing(reader))
                {
                    if (await ReadDrawingAsync(xml, styles.Default.Paragraph, sections.Count, null, false, false).ConfigureAwait(false) is not { } drawing) { continue; }
                    try
                    {
                        context.Grow(placementMemory, checked(4096 + ++count * 512));
                        var page = drawing.PhysicalPage ?? throw new InvalidOperationException("A page drawing must have a physical page number.");
                        if (!byPage.TryGetValue(page, out var drawings)) { drawings = new(); byPage.Add(page, drawings); }
                        drawings.Enqueue(drawing);
                    }
                    catch { drawing.Dispose(); throw; }
                }
                else
                {
                    xml.Unsupported("This explicit page-sequence drawing or block has no preservation mapping and is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
            for (var index = 0; index < sections.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var section = index + 1 < sections.Count ? sections[index] : null;
                await WriteCarrierAsync(writer, section, null, byPage.GetValueOrDefault(index + 1)).ConfigureAwait(false);
            }
        }
        finally
        {
            foreach (var drawings in byPage.Values)
            {
                while (drawings.TryDequeue(out var drawing)) { drawing.Dispose(); }
            }
        }
    }

    private Task WritePendingImagesAsync(WordParagraph paragraph) => WriteDrawingsAsync(paragraph, pendingImages);

    private static async Task WriteDrawingsAsync(WordParagraph paragraph, Queue<WordDrawingFrame>? drawings)
    {
        while (drawings is not null && drawings.TryDequeue(out var drawing)) { await paragraph.DrawingAsync(drawing).ConfigureAwait(false); }
    }
    private async Task WriteImageCarrierAsync(XmlWriter writer)
        => await WriteCarrierAsync(writer, null).ConfigureAwait(false);

    private Task WriteCarrierAsync(XmlWriter writer, NativeSection? section) => WriteCarrierAsync(writer, section, null);
    private Task WriteCarrierAsync(XmlWriter writer, NativeSection? section, WordField? index)
        => WriteCarrierAsync(writer, section, index, pendingImages);

    private Task WriteCarrierAsync(XmlWriter writer, NativeSection? section, WordField? index, Queue<WordDrawingFrame>? drawings)
        => WriteCarrierAsync(writer, section, index, drawings, null);

    private async Task WriteCarrierAsync(XmlWriter writer, NativeSection? section, WordField? index, Queue<WordDrawingFrame>? drawings,
        WordDrawingFrame? textBoxPicture)
    {
        try
        {
            pendingHiddenMark = null;
            ObserveFirstTableParagraph(styles.Default.Paragraph);
            await DocxWriter.Start(writer, "p").ConfigureAwait(false);
            await DocxWriter.Start(writer, "pPr").ConfigureAwait(false);
            await DocxWriter.Start(writer, "spacing").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "before", "0").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "after", "0").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "line", textBoxPicture is null ? "1" : "240").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "lineRule", textBoxPicture is null ? "exact" : "auto").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (section is not null) { await WordSectionWriter.WriteAsync(writer, section, Notes, pages.LineNumbering, pages.MirrorMargins, formModeDeclared, PageWideFootnotes, false, context).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            using var paragraph = new WordParagraph(writer, styles.Default.Run, styles.Default.Run, styles.TextDefault, styles.NeedsScriptTracking, !commentBody, stylesDocument || commentBody || textBoxStory ? null : Revisions, deletionBody, links, combinationIds, budget, context);
            await WriteDrawingsAsync(paragraph, drawings).ConfigureAwait(false);
            if (textBoxPicture is { } picture)
            {
                textBoxPicture = null;
                await paragraph.DrawingAsync(picture).ConfigureAwait(false);
            }
            if (index is not null) { await paragraph.BeginIndexAsync(index).ConfigureAwait(false); }
            await paragraph.FinishAsync().ConfigureAwait(false);
            if (index is not null) { await paragraph.EndFieldAsync(index).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        finally { textBoxPicture?.Dispose(); }
    }
    private Task WriteSectionAsync(XmlPart xml, XmlWriter writer) => WriteSectionAsync(xml, writer, WriteTextAsync);
    private async Task WriteSectionAsync(XmlPart xml, XmlWriter writer, Func<XmlPart, XmlWriter, Task> write)
    {
        context.Grow(sectionMemory, checked(65536 + (sectionDepth + 1L) * 2048));
        var bookmark = links.Section(xml, suppressIdentities);
        var columns = pages.Section(xml.Reader.GetAttribute("style-name", OdfPackage.Text), stylesDocument);
        if ((cellDepth != 0 || stylesDocument) && columns.Count != 1) { context.Unsupported("Column sections inside cells or headers/footers have no native mapping; their text and names are retained without the columns."); }
        var display = xml.Reader.GetAttribute("display", OdfPackage.Text);
        if (display is not (null or "true" or "none" or "condition")) { context.Invalid("The section display value is invalid."); }
        if (display is not (null or "true")) { context.Unsupported("Conditional/hidden section display has no mapping; section text is retained visibly."); }
        if (DocumentLayouts.ReadProtection(xml.Reader, context) && (cellDepth != 0 || stylesDocument || noteBody is not null || commentBody || deletionBody is not null))
        { context.Unsupported("Section protection inside cells or secondary/historical stories has no native editing mapping and is omitted."); }
        xml.CheckAttributes((OdfPackage.Text, "name"), (OdfPackage.Text, "style-name"), (OdfPackage.Text, "display"), (OdfPackage.Text, "protected"));
        CrossHiddenMarkSectionBoundary();
        if (bookmark is not null) { await DocumentLinks.WriteBookmarkAsync(writer, bookmark, false).ConfigureAwait(false); }
        var previousSectionDepth = sectionDepth;
        try
        {
            sectionDepth++;
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            await write(xml, writer).ConfigureAwait(false);
        }
        finally { sectionDepth = previousSectionDepth; }
        CrossHiddenMarkSectionBoundary();
        if (bookmark is not null) { await DocumentLinks.WriteBookmarkAsync(writer, bookmark, true).ConfigureAwait(false); }
    }

    private async Task WriteIndexAsync(XmlPart xml, XmlWriter writer)
    {
        if (cellDepth == 0) { bodyBlockSeen = true; }
        var index = indexes.Find(xml);
        await WriteSectionAsync(xml, writer, async (source, target) =>
        {
            var depth = source.Reader.Depth;
            if (source.Reader.IsEmptyElement) { return; }
            while (await source.ReadAsync().ConfigureAwait(false))
            {
                if (source.Reader.NodeType == XmlNodeType.EndElement && source.Reader.Depth == depth) { break; }
                if (source.Is(OdfPackage.Text, "table-of-content-source")) { await source.SkipElementAsync().ConfigureAwait(false); }
                else if (source.Is(OdfPackage.Text, "index-body"))
                {
                    source.CheckAttributes();
                    await WriteTextAsync(source, target).ConfigureAwait(false);
                    if (index.First is null && index.Field is { } empty)
                    {
                        await WriteCarrierAsync(target, null, empty).ConfigureAwait(false);
                        lastBlockIsParagraph = true;
                    }
                }
                else if (source.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("This index block and its content have no preservation mapping and are omitted.");
                    await source.SkipElementAsync().ConfigureAwait(false);
                }
                else if (source.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a table of contents."); }
            }
        }).ConfigureAwait(false);
    }
    public Task VisitNotesAsync(bool endnote, Func<XmlPart, DocumentNote, Task> visit, bool respectReferenceOrder)
        => respectReferenceOrder && historicalNoteLists
            ? VisitNotesInReferenceOrderAsync(endnote, visit)
            : ScanNotePositionsAsync(endnote, async (xml, found) =>
            {
                if (found.Count == 1) { await VisitNoteBodyAsync(xml, found[0], visit).ConfigureAwait(false); }
                else
                {
                    using var snapshot = new OdtSourceSnapshot(budget, context);
                    await snapshot.CaptureAsync(xml).ConfigureAwait(false);
                    foreach (var note in found) { await ReplayNoteAsync(snapshot, note, visit).ConfigureAwait(false); }
                }
            });

    private async Task ScanNotePositionsAsync(bool endnote, Func<XmlPart, IReadOnlyList<DocumentNote>, Task> visit)
    {
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        while (true)
        {
            context.Part = "content.xml";
            if (!await xml.ReadAsync().ConfigureAwait(false)) { break; }
            if (xml.Reader.NodeType != XmlNodeType.Element) { continue; }
            if (xml.Reader.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Text, "note"))
            {
                var found = Notes.At(xml.NotePosition);
                if (found.Count == 0 || found[0].Endnote != endnote) { await xml.SkipElementAsync().ConfigureAwait(false); }
                else { await visit(xml, found).ConfigureAwait(false); }
            }
        }
    }

    private async Task VisitNotesInReferenceOrderAsync(bool endnote, Func<XmlPart, DocumentNote, Task> visit)
    {
        // Writer may apply a historical list to a live note if its entry appears
        // before that live note in the DOCX story. Stream in reference order and
        // retain only source elements that arrive before their turn.
        using var deferredMemory = context.Reserve(budget, Notes.Count * 112L);
        using var order = Notes.ReferenceOrder(endnote).GetEnumerator();
        var deferred = new Dictionary<XmlSourcePosition, (OdtSourceSnapshot Snapshot, int Remaining)>();
        var hasNext = order.MoveNext();
        try
        {
            await ScanNotePositionsAsync(endnote, async (xml, found) =>
            {
                if (hasNext && found.Count == 1 && found[0].Id == order.Current.Id)
                {
                    await VisitNoteBodyAsync(xml, found[0], visit).ConfigureAwait(false);
                    hasNext = order.MoveNext();
                }
                else
                {
                    var snapshot = new OdtSourceSnapshot(budget, context);
                    try
                    {
                        await snapshot.CaptureAsync(xml).ConfigureAwait(false);
                        deferred.Add(found[0].Position, (snapshot, found.Count));
                    }
                    catch
                    {
                        snapshot.Dispose();
                        throw;
                    }
                }
                while (hasNext && deferred.TryGetValue(order.Current.Position, out var item))
                {
                    var note = order.Current;
                    await ReplayNoteAsync(item.Snapshot, note, visit).ConfigureAwait(false);
                    if (item.Remaining == 1)
                    {
                        deferred.Remove(note.Position);
                        item.Snapshot.Dispose();
                    }
                    else { deferred[note.Position] = (item.Snapshot, item.Remaining - 1); }
                    hasNext = order.MoveNext();
                }
            }).ConfigureAwait(false);
            if (hasNext) { context.Invalid("The note body could not be replayed in reference order."); }
        }
        finally
        {
            foreach (var item in deferred.Values) { item.Snapshot.Dispose(); }
        }
    }

    private async Task ReplayNoteAsync(OdtSourceSnapshot snapshot, DocumentNote note, Func<XmlPart, DocumentNote, Task> visit)
    {
        context.Part = "content.xml";
        await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
        await replay.ReadAsync().ConfigureAwait(false);
        await VisitNoteBodyAsync(replay, note, visit).ConfigureAwait(false);
    }

    private static async Task VisitNoteBodyAsync(XmlPart source, DocumentNote note, Func<XmlPart, DocumentNote, Task> visit)
    {
        var depth = source.Reader.Depth;
        while (await source.ReadAsync().ConfigureAwait(false))
        {
            if (source.Reader.NodeType == XmlNodeType.EndElement && source.Reader.Depth == depth) { break; }
            if (source.Is(OdfPackage.Text, "note-body")) { await visit(source, note).ConfigureAwait(false); }
            else if (source.Reader.NodeType == XmlNodeType.Element) { await source.SkipElementAsync().ConfigureAwait(false); }
        }
    }

    public async Task VisitCommentsAsync(Func<XmlPart, DocumentComment, Task> visit)
    {
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        while (true)
        {
            context.Part = "content.xml";
            if (!await xml.ReadAsync().ConfigureAwait(false)) { break; }
            if (xml.Reader.NodeType != XmlNodeType.Element) { continue; }
            if (xml.Reader.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Office, "annotation"))
            {
                var found = Comments.At(xml.AnnotationPosition);
                if (found.Count == 0) { await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (found.Count == 1) { await visit(xml, found[0]).ConfigureAwait(false); }
                else
                {
                    using var snapshot = new OdtSourceSnapshot(budget, context);
                    await snapshot.CaptureAsync(xml).ConfigureAwait(false);
                    foreach (var comment in found)
                    {
                        context.Part = "content.xml";
                        await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
                        await replay.ReadAsync().ConfigureAwait(false);
                        await visit(replay, comment).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    public Task WriteNoteBodyAsync(XmlPart xml, XmlWriter writer, DocumentNote note)
        => WriteSecondaryBodyAsync(xml, writer, note, null, note.SuppressIdentities);

    public Task WriteCommentBodyAsync(XmlPart xml, XmlWriter writer, DocumentComment comment)
        => WriteSecondaryBodyAsync(xml, writer, null, comment, comment.SuppressIdentities);

    private async Task WriteSecondaryBodyAsync(XmlPart xml, XmlWriter writer, DocumentNote? note, DocumentComment? comment, bool suppress)
    {
        var previousLists = lists;
        var previousHeadings = headings;
        var previousInherited = inherited;
        var previousSuppression = suppressIdentities;
        var previousBlock = lastBlockIsParagraph;
        var previousNote = noteBody;
        var previousNoteChangeDepth = noteChangeMarkerDepth;
        var previousComment = currentComment;
        var previousMarker = noteMarkerPending;
        var previousCellDepth = cellDepth;
        var noteLists = new OdtListReader(styles, numbering, tables, graphics, pages, false, context);
        using var noteHeadings = new DocumentHeadings(numbering, budget, context);
        try
        {
            lists = noteLists;
            headings = noteHeadings;
            noteBody = note;
            // The point must be a direct child of a paragraph under the note body.
            noteChangeMarkerDepth = xml.Reader.Depth + 2;
            currentComment = comment;
            noteMarkerPending = note is not null;
            cellDepth = 1;
            inherited = WordStyleFormat.Empty;
            suppressIdentities = suppress;
            lastBlockIsParagraph = false;
            pendingHiddenMark = null;
            context.Part = "content.xml";
            await WriteTextAsync(xml, writer).ConfigureAwait(false);
            if (noteMarkerPending) { await WriteNoteCarrierAsync(writer).ConfigureAwait(false); }
            else if (comment is not null && !lastBlockIsParagraph)
            { await DocxWriter.Start(writer, "p").ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false); }
            if (comment is null) { Revisions.FinishStory(); }
        }
        finally
        {
            headings = previousHeadings;
            lists = previousLists;
            inherited = previousInherited;
            suppressIdentities = previousSuppression;
            noteBody = previousNote;
            noteChangeMarkerDepth = previousNoteChangeDepth;
            currentComment = previousComment;
            noteMarkerPending = previousMarker;
            cellDepth = previousCellDepth;
            lastBlockIsParagraph = previousBlock;
            pendingHiddenMark = null;
        }
    }
    public Task ReadNoteHintsAsync(XmlPart xml) => lists.ReadHintsAsync(xml, true, contentNeeds.TextBoxes);
    public bool HasListHints => styles.HasListReferences;
    private async Task WriteNoteCarrierAsync(XmlWriter writer)
    {
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        using var paragraph = new WordParagraph(writer, styles.Default.Run, styles.Default.Run, styles.TextDefault, styles.NeedsScriptTracking, !commentBody, stylesDocument || commentBody ? null : Revisions, deletionBody, links, combinationIds, budget, context);
        await WriteNoteMarkerAsync(paragraph).ConfigureAwait(false);
        await paragraph.FinishAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        lastBlockIsParagraph = true;
    }
    private async Task WriteNoteMarkerAsync(WordParagraph paragraph)
    {
        if (noteBody is not { } note) { return; }
        var citation = styles.FindNamed(false, Notes.Settings(note.Endnote).CitationStyle);
        await paragraph.NoteAsync(note, citation is null ? new() : styles.Format(citation).Run, citation?.Id, true).ConfigureAwait(false);
        noteMarkerPending = false;
    }
    public void Dispose()
    {
        foreach (var image in pendingImages) { image.Dispose(); }
        linkedFrames?.Dispose();
        connectorPlacements?.Dispose();
        indexes.Dispose();
        Variables.Dispose();
        Comments.Dispose();
        Revisions.Dispose();
        temporal.Dispose();
        Notes.Dispose();
        headings.Dispose();
        layouts.Dispose();
        sectionMemory.Dispose();
    }
}
