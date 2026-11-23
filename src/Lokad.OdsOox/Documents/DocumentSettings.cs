using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

// Fixed document flags; unknown application preferences retain their loss diagnostic.
internal sealed class DocumentSettings(IMemoryBudget budget, ConversionContext context)
{
    private const string Config = OdfSettings.Config;
    private bool? browse, externalLeading, underlineTrailingSpace, manualBreak, tableGridHeight;
    private bool? balanceSpaces, paragraphSpacing, printerMetrics, gutterAtTop;
    private bool? punctuationKerning;
    private bool? showChanges, protectForm;
    private bool? embedFonts, embedSystemFonts;
    private bool? listLabelAlignmentIgnoresDirection;
    private bool configuration;
    private bool recommendReadOnly;
    private string? characterCompression;
    private uint? revisionRoot, revisionSession;
    private Property seen;
    public bool? TabsRelativeToIndent { get; private set; }
    public bool? SingleColumnBreakAsPageBreak { get; private set; }
    public bool FootnotesAtPageEnd { get; private set; }
    public bool ShowsEmptyListSuffix { get; private set; }
    public bool TabAtListIndent { get; private set; }
    public bool UseBreakFontForTerminalLine { get; private set; }
    public bool UseMarkFontForTerminalLine { get; private set; }
    public bool HiddenParagraphMarkPerLineProperties { get; private set; }
    public bool NoGapAfterNoteNumber { get; private set; }
    public bool? UnbreakableNumberings { get; private set; }
    public bool? FieldAutoUpdate { get; private set; }
    public bool? AddFrameOffsets { get; private set; }
    public bool? AddVerticalFrameOffsets { get; private set; }
    public bool UseOldNumbering { get; private set; }
    public bool IgnoreNumberedFirstLineIndent { get; private set; }
    public bool ApplyParagraphMarkFormatToNumbering { get; private set; }
    public bool HasFormProtectionMode => protectForm is not null;
    public bool GutterAtTop => gutterAtTop == true;
    public bool RequiresLegacyLeading => externalLeading == false;
    public bool KeepsPageStartSpacing { get; private set; }
    public bool ProtectionEnablesTracking { get; private set; }
    public bool Any => recommendReadOnly || revisionRoot is not null || revisionSession is not null
        || (seen & ~(Property.ReadOnly | Property.RelativeTabs | Property.CollapseEmptyCells | Property.WordTrailingBlanks
        | Property.PageStartSpacing | Property.ViewArea | Property.Database | Property.ApplyUserData | Property.RedlineProtectionKey
        | Property.SaveVersionOnClose | Property.ProtectBookmarks | Property.ProtectFields | Property.RevisionRoot | Property.RevisionSession
        | Property.FormerLineSpacing | Property.ShrinkFirstLine | Property.LegacySmallCaps
        | Property.TableCellParagraphSpacing | Property.TableCellLineSpacing | Property.AlignTabStopPosition
        | Property.SingleColumnBreakAsPageBreak | Property.UpdateFromTemplate | Property.SaveGlobalDocumentLinks
        | Property.FootnotesAtPageEnd | Property.EmptyListSuffix | Property.LinkUpdateMode | Property.LabelDocument
        | Property.OldNumbering | Property.IgnoreNumberedFirstLineIndent | Property.ConsiderWrapPosition
        | Property.LegacyOutlineNumbering | Property.LegacyPrinterMetrics | Property.ApplyParagraphMarkFormatToNumbering
        | Property.ListLabelAlignmentIgnoresDirection | Property.TabAtListIndent | Property.TerminalBreakFont | Property.TerminalMarkFont
        | Property.HiddenMarkPerLineProperties | Property.NoGapAfterNoteNumber | Property.UnbreakableNumberings
        | Property.FieldAutoUpdate | Property.FrameOffsets | Property.VerticalFrameOffsets)) != Property.None;

    public bool ListLabelAlignmentIgnoresDirection(string? generator)
        => listLabelAlignmentIgnoresDirection ?? (configuration && UsesHistoricalListAlignment(generator.AsSpan()));

    private static bool UsesHistoricalListAlignment(ReadOnlySpan<char> generator)
    {
        // Writer only uses the historical default for generators its importer recognizes.
        if (generator.Contains("LibreOffice_project/", StringComparison.Ordinal))
        {
            var slash = generator.IndexOf('/');
            var version = generator[(slash + 1)..];
            var dot = version.IndexOf('.');
            if (dot < 0 || !int.TryParse(version[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var major)) { return false; }
            var tail = version[(dot + 1)..];
            var end = tail.IndexOfAnyExceptInRange('0', '9');
            if (end >= 0) { tail = tail[..end]; }
            if (!int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)) { return false; }
            return dot == 1 ? major is 3 or 5 or 6 or 7 || major == 4 && minor <= 4
                : (major, minor) is (24 or 25, 2 or 8) or (26, 2);
        }
        if (generator.StartsWith("StarOffice 6", StringComparison.Ordinal) || generator.StartsWith("StarOffice 7", StringComparison.Ordinal)
            || generator.StartsWith("StarSuite 6", StringComparison.Ordinal) || generator.StartsWith("StarSuite 7", StringComparison.Ordinal)
            || generator.StartsWith("OpenOffice.org 1", StringComparison.Ordinal) || generator.StartsWith("NeoOffice/2", StringComparison.Ordinal))
        { return true; }
        var secondProduct = generator.IndexOf(' ');
        if (secondProduct < 0) { return false; }
        var build = generator[secondProduct..];
        var buildSlash = build.IndexOf('/');
        if (buildSlash < 0) { return false; }
        build = build[(buildSlash + 1)..];
        var milestone = build.IndexOf('m');
        if (milestone < 0 || !int.TryParse(build[..milestone], NumberStyles.None, CultureInfo.InvariantCulture, out var update)) { return false; }
        const string buildMarker = "$Build-";
        var buildIndex = build[milestone..].IndexOf(buildMarker, StringComparison.Ordinal);
        if (buildIndex < 0 || !int.TryParse(build[(milestone + buildIndex + buildMarker.Length)..], NumberStyles.None,
            CultureInfo.InvariantCulture, out var number)) { return false; }
        return update is >= 640 and <= 645 or 680 or 310 or 320 or 330 or 340 or 400 or 401
            || update == 300 && number <= 9379;
    }

    public async Task ReadAsync(OdfPackage package)
    {
        if (!package.Contains("settings.xml")) { return; }
        await using var stream = await package.OpenPartAsync("settings.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var groups = new Group[3];
        var root = false; var settings = false; var view = false;
        var nonzeroViewArea = false;
        var seenPrintSettings = OdfSettings.PrintSetting.None;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in document settings."); }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            var depth = reader.Depth;
            var parent = depth > 0 && depth <= groups.Length ? groups[depth - 1] : Group.None;
            if (depth == 0)
            {
                if (root || !xml.Is(OdfPackage.Office, "document-settings")) { context.Invalid("The settings XML root is invalid."); }
                root = true; OdfPackage.CheckVersion(reader.GetAttribute("version", OdfPackage.Office), context);
                xml.CheckAttributes((OdfPackage.Office, "version")); groups[0] = Group.Document;
            }
            else if (parent == Group.Document && xml.Is(OdfPackage.Office, "settings"))
            {
                if (settings) { context.Invalid("Document settings are duplicated."); }
                settings = true; xml.CheckAttributes(); groups[depth] = Group.Settings;
            }
            else if (parent == Group.Settings && xml.Is(Config, "config-item-set")
                && OdfSettings.IsSet(reader, "view-settings", budget, context))
            {
                if (view) { context.Invalid("The document view settings set is duplicated."); }
                view = true; xml.CheckAttributes((Config, "name")); groups[depth] = Group.View;
            }
            else if (parent == Group.Settings && xml.Is(Config, "config-item-set")
                && OdfSettings.IsSet(reader, "configuration-settings", budget, context))
            {
                if (configuration) { context.Invalid("The document configuration settings set is duplicated."); }
                configuration = true; xml.CheckAttributes((Config, "name")); groups[depth] = Group.Configuration;
                // Writer uses legacy numbering when an imported configuration omits its flag.
                UseOldNumbering = true;
            }
            else
            {
                var item = xml.Is(Config, "config-item");
                var name = item ? reader.GetAttribute("name", Config) : null;
                var printSetting = parent == Group.Configuration ? OdfSettings.GetPrintSetting(name, true) : OdfSettings.PrintSetting.None;
                if (printSetting != OdfSettings.PrintSetting.None)
                {
                    if ((seenPrintSettings & printSetting) != 0) { context.Invalid("A document print setting is duplicated."); }
                    seenPrintSettings |= printSetting;
                    await OdfSettings.ReadPrintSettingAsync(xml, budget, context, printSetting).ConfigureAwait(false);
                    continue;
                }
                var property = item ? (parent, name) switch
                {
                    (Group.View, "ViewAreaTop") => Property.ViewAreaTop,
                    (Group.View, "ViewAreaLeft") => Property.ViewAreaLeft,
                    (Group.View, "ViewAreaWidth") => Property.ViewAreaWidth,
                    (Group.View, "ViewAreaHeight") => Property.ViewAreaHeight,
                    (Group.View, "InBrowseMode") => Property.Browse,
                    (Group.View, "ShowRedlineChanges") => Property.ShowChanges,
                    (Group.Configuration, "LoadReadonly") => Property.ReadOnly,
                    (Group.Configuration, "ProtectForm") => Property.ProtectForm,
                    (Group.Configuration, "ProtectBookmarks") => Property.ProtectBookmarks,
                    (Group.Configuration, "ProtectFields") => Property.ProtectFields,
                    (Group.Configuration, "AddExternalLeading") => Property.ExternalLeading,
                    (Group.Configuration, "MsWordUlTrailSpace") => Property.UnderlineTrailingSpace,
                    (Group.Configuration, "DoNotJustifyLinesWithManualBreak") => Property.ManualBreak,
                    (Group.Configuration, "AdjustTableLineHeightsToGridHeight") => Property.TableGridHeight,
                    (Group.Configuration, "BalanceSpacesAndIdeographicSpaces") => Property.BalanceSpaces,
                    (Group.Configuration, "AddParaTableSpacing") => Property.ParagraphSpacing,
                    (Group.Configuration, "AddParaTableSpacingAtStart") => Property.PageStartSpacing,
                    (Group.Configuration, "AddParaSpacingToTableCells") => Property.TableCellParagraphSpacing,
                    (Group.Configuration, "AddParaLineSpacingToTableCells") => Property.TableCellLineSpacing,
                    (Group.Configuration, "UseFormerLineSpacing") => Property.FormerLineSpacing,
                    (Group.Configuration, "PropLineSpacingShrinksFirstLine") => Property.ShrinkFirstLine,
                    (Group.Configuration, "SmallCapsPercentage66") => Property.LegacySmallCaps,
                    (Group.Configuration, "PrinterIndependentLayout") => Property.PrinterLayout,
                    (Group.Configuration, "UseOldPrinterMetrics") => Property.LegacyPrinterMetrics,
                    (Group.Configuration, "GutterAtTop") => Property.GutterAtTop,
                    (Group.Configuration, "TabsRelativeToIndent") => Property.RelativeTabs,
                    (Group.Configuration, "AlignTabStopPosition") => Property.AlignTabStopPosition,
                    (Group.Configuration, "TreatSingleColumnBreakAsPageBreak") => Property.SingleColumnBreakAsPageBreak,
                    (Group.Configuration, "FootnoteInColumnToPageEnd") => Property.FootnotesAtPageEnd,
                    (Group.Configuration, "NoNumberingShowFollowBy") => Property.EmptyListSuffix,
                    (Group.Configuration, "TabAtLeftIndentForParagraphsInList") => Property.TabAtListIndent,
                    (Group.Configuration, "ApplyTextAttrToEmptyLineAtEndOfParagraph") => Property.TerminalBreakFont,
                    (Group.Configuration, "ApplyParagraphMarkFormatToEmptyLineAtEndOfParagraph") => Property.TerminalMarkFont,
                    (Group.Configuration, "HiddenParagraphMarkPerLineProperties") => Property.HiddenMarkPerLineProperties,
                    (Group.Configuration, "NoGapAfterNoteNumber") => Property.NoGapAfterNoteNumber,
                    (Group.Configuration, "UnbreakableNumberings") => Property.UnbreakableNumberings,
                    (Group.Configuration, "FieldAutoUpdate") => Property.FieldAutoUpdate,
                    (Group.Configuration, "AddFrameOffsets") => Property.FrameOffsets,
                    (Group.Configuration, "AddVerticalFrameOffsets") => Property.VerticalFrameOffsets,
                    (Group.Configuration, "IsKernAsianPunctuation") => Property.PunctuationKerning,
                    (Group.Configuration, "CharacterCompressionType") => Property.Compression,
                    (Group.Configuration, "EmbedFonts") => Property.EmbedFonts,
                    (Group.Configuration, "EmbedSystemFonts") => Property.EmbedSystemFonts,
                    (Group.Configuration, "CollapseEmptyCellPara") => Property.CollapseEmptyCells,
                    (Group.Configuration, "MsWordCompTrailingBlanks") => Property.WordTrailingBlanks,
                    (Group.Configuration, "EmbeddedDatabaseName") => Property.EmbeddedDatabaseName,
                    (Group.Configuration, "CurrentDatabaseDataSource") => Property.DatabaseDataSource,
                    (Group.Configuration, "CurrentDatabaseCommand") => Property.DatabaseCommand,
                    (Group.Configuration, "CurrentDatabaseCommandType") => Property.DatabaseCommandType,
                    (Group.Configuration, "ApplyUserData") => Property.ApplyUserData,
                    (Group.Configuration, "SaveVersionOnClose") => Property.SaveVersionOnClose,
                    (Group.Configuration, "UpdateFromTemplate") => Property.UpdateFromTemplate,
                    (Group.Configuration, "SaveGlobalDocumentLinks") => Property.SaveGlobalDocumentLinks,
                    (Group.Configuration, "LinkUpdateMode") => Property.LinkUpdateMode,
                    (Group.Configuration, "IsLabelDocument") => Property.LabelDocument,
                    (Group.Configuration, "UseOldNumbering") => Property.OldNumbering,
                    (Group.Configuration, "OutlineLevelYieldsNumbering") => Property.LegacyOutlineNumbering,
                    (Group.Configuration, "ListLabelAlignmentIgnoresDirection") => Property.ListLabelAlignmentIgnoresDirection,
                    (Group.Configuration, "ApplyParagraphMarkFormatToNumbering") => Property.ApplyParagraphMarkFormatToNumbering,
                    (Group.Configuration, "IgnoreFirstLineIndentInNumbering") => Property.IgnoreNumberedFirstLineIndent,
                    (Group.Configuration, "ConsiderTextWrapOnObjPos") => Property.ConsiderWrapPosition,
                    (Group.Configuration, "RedlineProtectionKey") => Property.RedlineProtectionKey,
                    (Group.Configuration, "RsidRoot") => Property.RevisionRoot,
                    (Group.Configuration, "Rsid") => Property.RevisionSession,
                    _ => Property.None
                } : Property.None;
                if (property == Property.None)
                {
                    xml.Unsupported("This text-document setting has no preservation mapping and is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                if ((seen & property) != 0) { context.Invalid("A document settings property is duplicated."); }
                seen |= property;
                var viewArea = (property & Property.ViewArea) != 0;
                var databaseName = (property & Property.DatabaseNames) != 0;
                var type = property switch
                {
                    _ when viewArea => "long",
                    _ when databaseName => "string",
                    Property.DatabaseCommandType or Property.RevisionRoot or Property.RevisionSession => "int",
                    Property.PrinterLayout => "string",
                    Property.Compression or Property.LinkUpdateMode => "short",
                    Property.RedlineProtectionKey => "base64Binary",
                    _ => "boolean"
                };
                if (reader.GetAttribute("type", Config) != type)
                { context.Invalid("A document setting has the wrong scalar type."); }
                xml.CheckAttributes((Config, "name"), (Config, "type"));
                if (property == Property.ConsiderWrapPosition)
                {
                    // Its presence selects Writer's newer indentation defaults. Its
                    // effect on the positioning of wrapped objects remains unsupported.
                    xml.Unsupported("This text-document setting has no preservation mapping and is omitted.");
                }
                if (databaseName)
                {
                    if (await OdfSettings.HasScalarTextAsync(xml, context).ConfigureAwait(false)) { OmitDatabaseSetting(name); }
                    continue;
                }
                if (property == Property.RedlineProtectionKey)
                {
                    ProtectionEnablesTracking = await OdfSettings.HasBase64ScalarAsync(xml, context, "The revision protection key").ConfigureAwait(false);
                    if (ProtectionEnablesTracking)
                    { context.Unsupported("RedlineProtectionKey specifies protected change tracking. Lossy conversion retains recording and omits the protection."); }
                    continue;
                }
                using var scalar = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
                if (property == Property.DatabaseCommandType)
                {
                    if (!int.TryParse(scalar.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var commandType))
                    { context.Invalid("A database command type is invalid for its int scalar type."); }
                    if (commandType != 0) { OmitDatabaseSetting(name); }
                    continue;
                }
                if (property is Property.RevisionRoot or Property.RevisionSession)
                {
                    if (!int.TryParse(scalar.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id))
                    { context.Invalid("A document revision session ID is invalid for its int scalar type."); }
                    if (id == 0)
                    { context.Unsupported(name + " specifies a zero revision session ID, which Word treats as absent."); }
                    else if (property == Property.RevisionRoot) { revisionRoot = unchecked((uint)id); }
                    else { revisionSession = unchecked((uint)id); }
                    continue;
                }
                if (viewArea)
                {
                    if (!long.TryParse(scalar.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var coordinate))
                    { context.Invalid("A document view area coordinate is invalid for its long scalar type."); }
                    nonzeroViewArea |= coordinate != 0;
                    continue;
                }
                if (property == Property.PrinterLayout)
                {
                    var mode = scalar.Value.AsSpan().Trim(" \t\r\n");
                    if (mode.SequenceEqual("disabled")) { printerMetrics = true; }
                    else if (mode.SequenceEqual("high-resolution")) { printerMetrics = false; }
                    else if (mode.SequenceEqual("low-resolution"))
                    {
                        context.Unsupported("The low-resolution virtual-printer metric has no native equivalent; printer-independent layout is retained without that resolution.");
                        printerMetrics = false;
                    }
                    else { context.Invalid("The printer-independent layout mode is invalid."); }
                    continue;
                }
                if (property == Property.LinkUpdateMode)
                {
                    if (!short.TryParse(scalar.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var mode)
                        || mode is < 0 or > 3)
                    { context.Invalid("LinkUpdateMode must be 0, 1, 2 or 3."); }
                    // Writer takes link refresh policy from the editor profile on import.
                    continue;
                }
                if (property == Property.Compression)
                {
                    if (!short.TryParse(scalar.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var mode) || mode is < 0 or > 2)
                    { context.Invalid("The character compression mode must be 0, 1 or 2."); }
                    characterCompression = mode switch { 0 => "doNotCompress", 1 => "compressPunctuation", _ => "compressPunctuationAndJapaneseKana" };
                    continue;
                }
                if (!OdfLexical.TryBoolean(scalar.Value.AsSpan().Trim(" \t\r\n"), out var value)) { context.Invalid("A document settings flag is invalid."); }
                switch (property)
                {
                    case Property.Browse: browse = value; break;
                    case Property.ReadOnly: recommendReadOnly = value; break;
                    case Property.ProtectForm: protectForm = value; break;
                    case Property.ProtectBookmarks:
                    case Property.ProtectFields:
                        if (value) { context.Unsupported(property + "=true has no native editing restriction mapping and is omitted."); }
                        break;
                    case Property.ExternalLeading: externalLeading = value; break;
                    case Property.UnderlineTrailingSpace: underlineTrailingSpace = value; break;
                    case Property.ManualBreak: manualBreak = value; break;
                    case Property.TableGridHeight: tableGridHeight = value; break;
                    case Property.BalanceSpaces: balanceSpaces = value; break;
                    case Property.ParagraphSpacing: paragraphSpacing = value; break;
                    case Property.PageStartSpacing:
                        // The default layout and mode 14 retain before spacing at supported
                        // explicit breaks. Mode 15 is selected separately for hyphenation.
                        KeepsPageStartSpacing = value;
                        if (!value) { context.Unsupported("AddParaTableSpacingAtStart=false has no native page-start spacing mapping."); }
                        break;
                    case Property.FormerLineSpacing:
                        if (value) { context.Unsupported("UseFormerLineSpacing=true requests legacy proportional spacing between paragraphs. Native Word spacing is retained."); }
                        break;
                    case Property.ShrinkFirstLine:
                        if (!value) { context.Unsupported("PropLineSpacingShrinksFirstLine=false preserves a full-height first line at reduced spacing. Native Word first-line shrinking is retained."); }
                        break;
                    case Property.LegacySmallCaps:
                        if (value) { context.Unsupported("SmallCapsPercentage66=true selects Writer's 66 percent small caps. Native Word small caps are retained."); }
                        break;
                    case Property.TableCellParagraphSpacing:
                    case Property.TableCellLineSpacing:
                        // Word includes paragraph spacing and line-height contributions at the cell bottom.
                        if (!value) { context.Unsupported(name + "=false suppresses spacing at the bottom of table cells. Native Word spacing is retained."); }
                        break;
                    case Property.GutterAtTop: gutterAtTop = value; break;
                    case Property.RelativeTabs: TabsRelativeToIndent = value; break;
                    case Property.AlignTabStopPosition:
                        if (!value) { context.Unsupported("AlignTabStopPosition=false uses Writer's tab alignment in centered and right-aligned paragraphs. Native Word tab alignment is retained."); }
                        break;
                    case Property.SingleColumnBreakAsPageBreak:
                        SingleColumnBreakAsPageBreak = value;
                        if (!value) { context.Unsupported("TreatSingleColumnBreakAsPageBreak=false has no equivalent editing policy in Word. Lossy conversion omits dormant column breaks in single-column body flow."); }
                        break;
                    case Property.FootnotesAtPageEnd: FootnotesAtPageEnd = value; break;
                    case Property.EmptyListSuffix: ShowsEmptyListSuffix = value; break;
                    case Property.TabAtListIndent: TabAtListIndent = value; break;
                    case Property.TerminalBreakFont: UseBreakFontForTerminalLine = value; break;
                    case Property.TerminalMarkFont: UseMarkFontForTerminalLine = value; break;
                    case Property.HiddenMarkPerLineProperties: HiddenParagraphMarkPerLineProperties = value; break;
                    case Property.NoGapAfterNoteNumber: NoGapAfterNoteNumber = value; break;
                    case Property.UnbreakableNumberings: UnbreakableNumberings = value; break;
                    case Property.FieldAutoUpdate: FieldAutoUpdate = value; break;
                    case Property.FrameOffsets: AddFrameOffsets = value; break;
                    case Property.VerticalFrameOffsets: AddVerticalFrameOffsets = value; break;
                    case Property.OldNumbering: UseOldNumbering = value; break;
                    case Property.IgnoreNumberedFirstLineIndent: IgnoreNumberedFirstLineIndent = value; break;
                    case Property.ApplyParagraphMarkFormatToNumbering: ApplyParagraphMarkFormatToNumbering = value; break;
                    case Property.ListLabelAlignmentIgnoresDirection: listLabelAlignmentIgnoresDirection = value; break;
                    // Writer accepts both typed Booleans and ignores their values.
                    case Property.LegacyOutlineNumbering:
                    case Property.LegacyPrinterMetrics: break;
                    case Property.PunctuationKerning: punctuationKerning = value; break;
                    case Property.ShowChanges: showChanges = value; break;
                    case Property.EmbedFonts: embedFonts = value; break;
                    case Property.EmbedSystemFonts: embedSystemFonts = value; break;
                    case Property.ApplyUserData: OdfSettings.CheckApplyUserData(value, context); break;
                    case Property.SaveVersionOnClose: OdfSettings.CheckSaveVersionOnClose(value, context); break;
                    // DocumentProperties diagnoses any template association, including its update policy.
                    case Property.UpdateFromTemplate: break;
                    // This affects master documents only. The ODT reader diagnoses deprecated master mode.
                    case Property.SaveGlobalDocumentLinks: break;
                    case Property.LabelDocument:
                        if (value) { context.Unsupported("IsLabelDocument=true selects Writer's synchronized-label editing mode, which has no native Word mapping."); }
                        break;
                    case Property.CollapseEmptyCells:
                        // Native tables already collapse an empty final paragraph after nested
                        // content; hideMark would also shrink ordinary empty cells.
                        if (!value) { context.Unsupported("CollapseEmptyCellPara=false is not implemented; native cell-paragraph collapsing is retained."); }
                        break;
                    case Property.WordTrailingBlanks:
                        // Word-compatible alignment and underlining already use the native
                        // defaults. wrapTrailSpaces controls a different line-breaking policy.
                        if (!value) { context.Unsupported("MsWordCompTrailingBlanks=false is not implemented; native Word trailing-space alignment and underlining are retained."); }
                        break;
                }
            }
        }
        if (!root || !settings) { context.Invalid("The settings part requires one settings document and settings container."); }
        if (configuration && (seen & (Property.IgnoreNumberedFirstLineIndent | Property.ConsiderWrapPosition)) == 0)
        { IgnoreNumberedFirstLineIndent = true; }
        // Writer's complete zero rectangle is the default empty view area.
        var area = seen & Property.ViewArea;
        if (area != Property.None && (area != Property.ViewArea || nonzeroViewArea))
        { context.Unsupported("An incomplete or nonzero document view area has no native mapping and is omitted."); }
        if (revisionRoot is { } first && revisionSession is { } last && last < first)
        {
            context.Unsupported("Rsid precedes RsidRoot in unsigned session order. The native revision table retains the root and omits the later session.");
            revisionSession = null;
        }

        void OmitDatabaseSetting(string? name) => context.Unsupported("The explicit database setting \"" + name + "\" has no native mapping and is omitted.");
    }

    public async Task WriteRevisionDisplayAsync(XmlWriter writer)
    {
        if (showChanges is not { } show) { return; }
        await DocxWriter.Start(writer, "revisionView").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "insDel", show ? "1" : "0").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "formatting", show ? "1" : "0").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public async Task WriteRevisionSessionsAsync(XmlWriter writer)
    {
        if (revisionRoot is null && revisionSession is null) { return; }
        await DocxWriter.Start(writer, "rsids").ConfigureAwait(false);
        if (revisionRoot is { } first)
        {
            await DocxWriter.Value(writer, "rsidRoot", Hex(first)).ConfigureAwait(false);
            await DocxWriter.Value(writer, "rsid", Hex(first)).ConfigureAwait(false);
        }
        if (revisionSession is { } last && last != revisionRoot)
        { await DocxWriter.Value(writer, "rsid", Hex(last)).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        static string Hex(uint id) => id.ToString("X8", CultureInfo.InvariantCulture);
    }

    public async Task WriteProtectionAsync(XmlWriter writer)
    {
        if (protectForm is not { } protect) { return; }
        await DocxWriter.Start(writer, "documentProtection").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "edit", "forms").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "enforcement", protect ? "1" : "0").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public void RequireSectionProtection()
    {
        if (protectForm == false)
        {
            var part = context.Part; context.Part = "settings.xml";
            try { context.Unsupported("Protected source sections require native form enforcement; the explicitly disabled document form mode cannot be retained independently."); }
            finally { context.Part = part; }
        }
        protectForm = true; seen |= Property.ProtectForm;
    }

    public async Task WritePropertiesAsync(XmlWriter writer, bool mirrorMargins)
    {
        // Word treats the presence of this element with recommended="0" as a password prompt.
        if (recommendReadOnly)
        {
            await DocxWriter.Start(writer, "writeProtection").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "recommended", "1").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (browse is { } web) { await DocxWriter.Value(writer, "view", web ? "web" : "print").ConfigureAwait(false); }
        if (embedFonts is { } embed) { await DocxWriter.Value(writer, "embedTrueTypeFonts", embed ? "1" : "0").ConfigureAwait(false); }
        if (embedSystemFonts is { } system) { await DocxWriter.Value(writer, "embedSystemFonts", system ? "1" : "0").ConfigureAwait(false); }
        if (mirrorMargins) { await DocxWriter.Value(writer, "mirrorMargins", "1").ConfigureAwait(false); }
        if (!mirrorMargins && gutterAtTop is { } top) { await DocxWriter.Value(writer, "gutterAtTop", top ? "1" : "0").ConfigureAwait(false); }
    }

    public async Task WriteTypographyAsync(XmlWriter writer)
    {
        if (punctuationKerning is { } kern) { await DocxWriter.Value(writer, "noPunctuationKerning", kern ? "0" : "1").ConfigureAwait(false); }
        if (characterCompression is { } compression) { await DocxWriter.Value(writer, "characterSpacingControl", compression).ConfigureAwait(false); }
    }

    public async Task WriteCompatibilityAsync(XmlWriter writer, bool needsMode14, WordHyphenationBoundary? boundary, bool modernLayout, bool explicitListTabs)
    {
        if (externalLeading is null && underlineTrailingSpace is null && manualBreak is null && tableGridHeight is null
            && balanceSpaces is null && paragraphSpacing is null && printerMetrics is null && !needsMode14 && boundary is null
            && !modernLayout && !explicitListTabs) { return; }
        await DocxWriter.Start(writer, "compat").ConfigureAwait(false);
        if (externalLeading is { } leading) { await Flag("noLeading", !leading).ConfigureAwait(false); }
        // This switch also defaults to false; some readers ignore an explicit false value.
        if (balanceSpaces == true) { await Flag("balanceSingleByteDoubleByteWidth", true).ConfigureAwait(false); }
        // Both switches default to false. Absence also avoids readers that enable them on presence.
        if (underlineTrailingSpace == true) { await Flag("ulTrailSpace", true).ConfigureAwait(false); }
        if (manualBreak == true) { await Flag("doNotExpandShiftReturn", true).ConfigureAwait(false); }
        if (printerMetrics is { } metrics) { await Flag("usePrinterMetrics", metrics).ConfigureAwait(false); }
        if (tableGridHeight is { } height) { await Flag("adjustLineHeightInTable", height).ConfigureAwait(false); }
        if (paragraphSpacing is { } spacing) { await Flag("doNotUseHTMLParagraphAutoSpacing", spacing).ConfigureAwait(false); }
        if (explicitListTabs) { await Flag("doNotUseIndentAsNumberingTabStop", true).ConfigureAwait(false); }
        if (needsMode14 || modernLayout)
        {
            // Text fills and two-line groups work in mode 14. Page-wide footnotes and boundary keeping need mode 15.
            await Compatibility("compatibilityMode", modernLayout ? "15" : "14").ConfigureAwait(false);
        }
        if (boundary is { } keeping)
        {
            await Compatibility("allowHyphenationAtTrackBottom", keeping.Allow ? "1" : "0").ConfigureAwait(false);
            await Compatibility("useWord2013TrackBottomHyphenation", keeping.MoveLine ? "1" : "0").ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Flag(string name, bool value) => DocxWriter.Value(writer, name, value ? "1" : "0");
        async Task Compatibility(string name, string value)
        {
            await DocxWriter.Start(writer, "compatSetting").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "name", name).ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "uri", "http://schemas.microsoft.com/office/word").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "val", value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    private enum Group { None, Document, Settings, View, Configuration }
    [Flags]
    private enum Property : ulong { None = 0, Browse = 1, ReadOnly = 2, ExternalLeading = 4, UnderlineTrailingSpace = 8, ManualBreak = 16, TableGridHeight = 32,
        BalanceSpaces = 64, ParagraphSpacing = 128, PrinterLayout = 256, GutterAtTop = 512, RelativeTabs = 1024, PunctuationKerning = 2048, Compression = 4096, ShowChanges = 8192,
        EmbedFonts = 16384, EmbedSystemFonts = 32768, ProtectForm = 65536, CollapseEmptyCells = 131072, WordTrailingBlanks = 262144, PageStartSpacing = 524288,
        ViewAreaTop = 1 << 20, ViewAreaLeft = 1 << 21, ViewAreaWidth = 1 << 22, ViewAreaHeight = 1 << 23,
        ViewArea = ViewAreaTop | ViewAreaLeft | ViewAreaWidth | ViewAreaHeight,
        EmbeddedDatabaseName = 1 << 24, DatabaseDataSource = 1 << 25, DatabaseCommand = 1 << 26, DatabaseCommandType = 1 << 27,
        DatabaseNames = EmbeddedDatabaseName | DatabaseDataSource | DatabaseCommand, Database = DatabaseNames | DatabaseCommandType,
        ApplyUserData = 1 << 28, RedlineProtectionKey = 1 << 29, SaveVersionOnClose = 1 << 30,
        ProtectBookmarks = 1UL << 31, ProtectFields = 1UL << 32, RevisionRoot = 1UL << 33, RevisionSession = 1UL << 34,
        FormerLineSpacing = 1UL << 35, ShrinkFirstLine = 1UL << 36, LegacySmallCaps = 1UL << 37,
        TableCellParagraphSpacing = 1UL << 38, TableCellLineSpacing = 1UL << 39, AlignTabStopPosition = 1UL << 40,
        SingleColumnBreakAsPageBreak = 1UL << 41, UpdateFromTemplate = 1UL << 42, SaveGlobalDocumentLinks = 1UL << 43,
        FootnotesAtPageEnd = 1UL << 44, EmptyListSuffix = 1UL << 45, LinkUpdateMode = 1UL << 46, LabelDocument = 1UL << 47,
        OldNumbering = 1UL << 48, IgnoreNumberedFirstLineIndent = 1UL << 49, ConsiderWrapPosition = 1UL << 50,
        LegacyOutlineNumbering = 1UL << 51, LegacyPrinterMetrics = 1UL << 52, ApplyParagraphMarkFormatToNumbering = 1UL << 53,
        ListLabelAlignmentIgnoresDirection = 1UL << 54, TabAtListIndent = 1UL << 55,
        TerminalBreakFont = 1UL << 56, TerminalMarkFont = 1UL << 57, HiddenMarkPerLineProperties = 1UL << 58,
        NoGapAfterNoteNumber = 1UL << 59, UnbreakableNumberings = 1UL << 60, FieldAutoUpdate = 1UL << 61,
        FrameOffsets = 1UL << 62, VerticalFrameOffsets = 1UL << 63 }
}
