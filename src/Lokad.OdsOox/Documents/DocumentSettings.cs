using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

[Flags]
internal enum TabPlacementPolicy { None = 0, Overflow = 1, OverMargin = 2, OverSpacing = 4 }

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
    private bool? formerObjectPositioning, doNotCaptureDrawingsOnPage;
    private bool? automaticIndentIgnoresLineSpacing;
    private bool configuration;
    private bool recommendReadOnly;
    private string? characterCompression;
    private uint? revisionRoot, revisionSession;
    private bool hasNativeSettings;
    public bool? TabsRelativeToIndent { get; private set; }
    public TabPlacementPolicy TabPlacement { get; private set; }
    public bool? InvertBorderSpacing { get; private set; }
    public bool KeepsWriterBuiltInStyleDefaults { get; private set; }
    public bool? SingleColumnBreakAsPageBreak { get; private set; }
    public bool FootnotesAtPageEnd { get; private set; }
    public bool SeparateEndnotePages { get; private set; }
    public bool ShowsEmptyListSuffix { get; private set; }
    public bool TabAtListIndent { get; private set; }
    public bool UseBreakFontForTerminalLine { get; private set; }
    public bool UseMarkFontForTerminalLine { get; private set; }
    public bool HiddenParagraphMarkPerLineProperties { get; private set; }
    public bool NoGapAfterNoteNumber { get; private set; }
    public bool HeaderSpacingBelowLastParagraph { get; private set; }
    public bool FrameAutowidthWithMoreParagraphs { get; private set; }
    public bool? ShrinkJustifiedLines { get; private set; }
    public bool HasUrlHyphenationPolicy { get; private set; }
    public bool AutomaticIndentIgnoresLineSpacing => automaticIndentIgnoresLineSpacing ?? !configuration;
    public bool UsesWordGridMetrics { get; private set; }
    public bool? UnbreakableNumberings { get; private set; }
    public bool? FieldAutoUpdate { get; private set; }
    public bool EmptyDatabaseFieldsHideParagraphs { get; private set; }
    public bool HasMathBaselineAlignment { get; private set; }
    public bool? AddFrameOffsets { get; private set; }
    public bool? AddVerticalFrameOffsets { get; private set; }
    public bool? ConsiderWrapOnObjectPosition { get; private set; }
    public bool ForceTopAlignmentInCellWithFloatingAnchor { get; private set; }
    public bool? UseFormerTextWrapping { get; private set; }
    public DrawingPolicies DrawingPolicies { get; private set; }
    public bool HasFloatingPictureClippingPolicy { get; private set; }
    public bool NoClippingWithWrapPolygon { get; private set; }
    public bool BackgroundParaOverDrawings { get; private set; }
    public bool HasPageBackgroundPrintPolicy { get; private set; }
    public bool HasAnnotationPrintPolicy { get; private set; }
    public bool PrintHiddenText { get; private set; }
    public bool SkipEmptyPages { get; private set; }
    public bool SkipFormControls { get; private set; }
    public bool PrintTextPlaceholders { get; private set; }
    public bool DisableOffPagePositioning { get; private set; }
    public bool? TableRowKeep { get; private set; }
    public bool? RowHeightIncludesBorders { get; private set; }
    public bool HasWhitespaceLineHeightPolicy { get; private set; }
    public bool? IgnoreHiddenCharsForLineCalculation { get; private set; }
    public bool UsesFormerObjectPositioning => formerObjectPositioning ?? configuration;
    public bool UseOldNumbering { get; private set; }
    public bool IgnoreNumberedFirstLineIndent { get; private set; }
    public bool ApplyParagraphMarkFormatToNumbering { get; private set; }
    public bool HasFormProtectionMode => protectForm is not null;
    public bool GutterAtTop => gutterAtTop == true;
    public bool RequiresLegacyLeading => externalLeading == false;
    public bool KeepsPageStartSpacing { get; private set; }
    public bool ProtectionEnablesTracking { get; private set; }
    public bool Any => recommendReadOnly || revisionRoot is not null || revisionSession is not null || hasNativeSettings;

    public bool ListLabelAlignmentIgnoresDirection(string? generator)
        => listLabelAlignmentIgnoresDirection ?? (configuration && UsesHistoricalListAlignment(generator.AsSpan()));

    public bool? DoNotCaptureDrawingsOnPage(string? generator)
    {
        if (doNotCaptureDrawingsOnPage is { } declared) { return declared; }
        // The presence of the wrapping flag distinguishes newer Writer configurations.
        if (configuration) { return !ConsiderWrapOnObjectPosition.HasValue; }
        return generator?.StartsWith("LibreOffice/", StringComparison.Ordinal) == true ? false : null;
    }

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
        var forceZeroUnixLeading = false;
        var nonzeroViewArea = false;
        var viewCoordinates = 0;
        string? disabledDrawingPrintSetting = null;
        var seen = new bool[(int)Property.Count];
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
                    (Group.Configuration, "PrintPageBackground") => Property.PrintPageBackground,
                    (Group.Configuration, "PrintDrawings") => Property.PrintDrawings,
                    (Group.Configuration, "PrintGraphics") => Property.PrintGraphics,
                    (Group.Configuration, "PrintAnnotationMode") => Property.PrintAnnotationMode,
                    (Group.Configuration, "PrintHiddenText") => Property.PrintHiddenText,
                    (Group.Configuration, "PrintEmptyPages") => Property.PrintEmptyPages,
                    (Group.Configuration, "PrintControls") => Property.PrintControls,
                    (Group.Configuration, "PrintTextPlaceholder") => Property.PrintTextPlaceholder,
                    (Group.Configuration, "PrintBlackFonts") => Property.PrintBlackFonts,
                    (Group.Configuration, "ProtectForm") => Property.ProtectForm,
                    (Group.Configuration, "ProtectBookmarks") => Property.ProtectBookmarks,
                    (Group.Configuration, "ProtectFields") => Property.ProtectFields,
                    (Group.Configuration, "AddExternalLeading") => Property.ExternalLeading,
                    (Group.Configuration, "MsWordUlTrailSpace") => Property.UnderlineTrailingSpace,
                    (Group.Configuration, "DoNotJustifyLinesWithManualBreak") => Property.ManualBreak,
                    (Group.Configuration, "UseVariableWidthNBSP") => Property.VariableWidthNonbreakingSpace,
                    (Group.Configuration, "JustifyLinesWithShrinking") => Property.ShrinkJustifiedLines,
                    (Group.Configuration, "HyphenateURLs") => Property.UrlHyphenation,
                    (Group.Configuration, "AutoFirstLineIndentDisregardLineSpace") => Property.AutomaticIndentIgnoresLineSpacing,
                    (Group.Configuration, "DropCapPunctuation") => Property.DropCapPunctuation,
                    (Group.Configuration, "AdjustTableLineHeightsToGridHeight") => Property.TableGridHeight,
                    (Group.Configuration, "MsWordCompGridMetrics") => Property.WordGridMetrics,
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
                    (Group.Configuration, "UnxForceZeroExtLeading") => Property.LegacyUnixLeading,
                    (Group.Configuration, "GutterAtTop") => Property.GutterAtTop,
                    (Group.Configuration, "TabsRelativeToIndent") => Property.RelativeTabs,
                    (Group.Configuration, "AlignTabStopPosition") => Property.AlignTabStopPosition,
                    (Group.Configuration, "TabOverflow") => Property.TabOverflow,
                    (Group.Configuration, "TabOverMargin") => Property.TabOverMargin,
                    (Group.Configuration, "TabOverSpacing") => Property.TabOverSpacing,
                    (Group.Configuration, "InvertBorderSpacing") => Property.InvertBorderSpacing,
                    (Group.Configuration, "StylesNoDefault") => Property.WriterStyleDefaults,
                    (Group.Configuration, "TreatSingleColumnBreakAsPageBreak") => Property.SingleColumnBreakAsPageBreak,
                    (Group.Configuration, "FootnoteInColumnToPageEnd") => Property.FootnotesAtPageEnd,
                    (Group.Configuration, "ContinuousEndnotes") => Property.ContinuousEndnotes,
                    (Group.Configuration, "NoNumberingShowFollowBy") => Property.EmptyListSuffix,
                    (Group.Configuration, "TabAtLeftIndentForParagraphsInList") => Property.TabAtListIndent,
                    (Group.Configuration, "ApplyTextAttrToEmptyLineAtEndOfParagraph") => Property.TerminalBreakFont,
                    (Group.Configuration, "ApplyParagraphMarkFormatToEmptyLineAtEndOfParagraph") => Property.TerminalMarkFont,
                    (Group.Configuration, "HiddenParagraphMarkPerLineProperties") => Property.HiddenMarkPerLineProperties,
                    (Group.Configuration, "NoGapAfterNoteNumber") => Property.NoGapAfterNoteNumber,
                    (Group.Configuration, "UnbreakableNumberings") => Property.UnbreakableNumberings,
                    (Group.Configuration, "FieldAutoUpdate") => Property.FieldAutoUpdate,
                    (Group.Configuration, "ChartAutoUpdate") => Property.ChartAutoUpdate,
                    (Group.Configuration, "MathBaselineAlignment") => Property.MathBaselineAlignment,
                    (Group.Configuration, "AddFrameOffsets") => Property.FrameOffsets,
                    (Group.Configuration, "AddVerticalFrameOffsets") => Property.VerticalFrameOffsets,
                    (Group.Configuration, "UseFormerObjectPositioning") => Property.FormerObjectPositioning,
                    (Group.Configuration, "UseFormerTextWrapping") => Property.FormerTextWrapping,
                    (Group.Configuration, "SurroundTextWrapSmall") => Property.SmallDynamicWrap,
                    (Group.Configuration, "MsWordCompMinLineHeightByFly") => Property.InlineDrawingMinimumHeight,
                    (Group.Configuration, "ClipAsCharacterAnchoredWriterFlyFrames") => Property.InlineFrameClipping,
                    (Group.Configuration, "ClippedPictures") => Property.ClippedPictures,
                    (Group.Configuration, "NoClippingWithWrapPolygon") => Property.NoClippingWithWrapPolygon,
                    (Group.Configuration, "BackgroundParaOverDrawings") => Property.BackgroundParaOverDrawings,
                    (Group.Configuration, "SubtractFlysAnchoredAtFlys") => Property.FramePaintSubtraction,
                    (Group.Configuration, "PaintHellOverHeaderFooter") => Property.PaintHellOverHeaderFooter,
                    (Group.Configuration, "HeaderSpacingBelowLastPara") => Property.HeaderSpacingBelowLastParagraph,
                    (Group.Configuration, "FrameAutowidthWithMorePara") => Property.FrameAutowidthWithMoreParagraphs,
                    (Group.Configuration, "TableRowKeep") => Property.TableRowKeep,
                    (Group.Configuration, "MinRowHeightInclBorder") => Property.RowHeightIncludesBorders,
                    (Group.Configuration, "IgnoreTabsAndBlanksForLineCalculation") => Property.WhitespaceLineHeight,
                    (Group.Configuration, "IgnoreHiddenCharsForLineCalculation") => Property.HiddenTextLineHeight,
                    (Group.Configuration, "DoNotCaptureDrawObjsOnPage") => Property.DoNotCaptureDrawingsOnPage,
                    (Group.Configuration, "DisableOffPagePositioning") => Property.DisableOffPagePositioning,
                    (Group.Configuration, "ImagePreferredDPI") => Property.PreferredImageDpi,
                    (Group.Configuration, "IsKernAsianPunctuation") => Property.PunctuationKerning,
                    (Group.Configuration, "CharacterCompressionType") => Property.Compression,
                    (Group.Configuration, "EmbedFonts") => Property.EmbedFonts,
                    (Group.Configuration, "EmbedSystemFonts") => Property.EmbedSystemFonts,
                    (Group.Configuration, "EmbedOnlyUsedFonts") => Property.EmbedOnlyUsedFonts,
                    (Group.Configuration, "EmbedLatinScriptFonts") => Property.EmbedLatinScriptFonts,
                    (Group.Configuration, "EmbedAsianScriptFonts") => Property.EmbedAsianScriptFonts,
                    (Group.Configuration, "EmbedComplexScriptFonts") => Property.EmbedComplexScriptFonts,
                    (Group.Configuration, "CollapseEmptyCellPara") => Property.CollapseEmptyCells,
                    (Group.Configuration, "MsWordCompTrailingBlanks") => Property.WordTrailingBlanks,
                    (Group.Configuration, "EmbeddedDatabaseName") => Property.EmbeddedDatabaseName,
                    (Group.Configuration, "CurrentDatabaseDataSource") => Property.DatabaseDataSource,
                    (Group.Configuration, "CurrentDatabaseCommand") => Property.DatabaseCommand,
                    (Group.Configuration, "CurrentDatabaseCommandType") => Property.DatabaseCommandType,
                    (Group.Configuration, "EmptyDbFieldHidesPara") => Property.EmptyDatabaseFieldsHideParagraphs,
                    (Group.Configuration, "ApplyUserData") => Property.ApplyUserData,
                    (Group.Configuration, "SaveVersionOnClose") => Property.SaveVersionOnClose,
                    (Group.Configuration, "SaveThumbnail") => Property.SaveThumbnail,
                    (Group.Configuration, "UpdateFromTemplate") => Property.UpdateFromTemplate,
                    (Group.Configuration, "SaveGlobalDocumentLinks") => Property.SaveGlobalDocumentLinks,
                    (Group.Configuration, "LinkUpdateMode") => Property.LinkUpdateMode,
                    (Group.Configuration, "IsLabelDocument") => Property.LabelDocument,
                    (Group.Configuration, "UseOldNumbering") => Property.OldNumbering,
                    (Group.Configuration, "OutlineLevelYieldsNumbering") => Property.LegacyOutlineNumbering,
                    (Group.Configuration, "ListLabelAlignmentIgnoresDirection") => Property.ListLabelAlignmentIgnoresDirection,
                    (Group.Configuration, "ApplyParagraphMarkFormatToNumbering") => Property.ApplyParagraphMarkFormatToNumbering,
                    (Group.Configuration, "DoNotResetParaAttrsForNumFont") => Property.InheritParagraphLabelDecorations,
                    (Group.Configuration, "IgnoreFirstLineIndentInNumbering") => Property.IgnoreNumberedFirstLineIndent,
                    (Group.Configuration, "ConsiderTextWrapOnObjPos") => Property.ConsiderWrapPosition,
                    (Group.Configuration, "ForceTopAlignmentInCellWithFloatingAnchor") => Property.FloatingCellAlignment,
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
                // The global style-pool policy still has no native equivalent.
                if (property == Property.WriterStyleDefaults)
                { xml.Unsupported("This text-document setting has no preservation mapping and is omitted."); }
                var index = (int)property;
                if (seen[index]) { context.Invalid("A document settings property is duplicated."); }
                seen[index] = true;
                hasNativeSettings |= property is Property.Browse or Property.ExternalLeading or Property.UnderlineTrailingSpace
                    or Property.ManualBreak or Property.TableGridHeight or Property.BalanceSpaces or Property.ParagraphSpacing
                    or Property.PrinterLayout or Property.GutterAtTop or Property.PunctuationKerning or Property.Compression
                    or Property.ShowChanges or Property.EmbedFonts or Property.EmbedSystemFonts or Property.ProtectForm;
                var viewArea = property is Property.ViewAreaTop or Property.ViewAreaLeft or Property.ViewAreaWidth or Property.ViewAreaHeight;
                if (viewArea) { viewCoordinates++; }
                var databaseName = property is Property.EmbeddedDatabaseName or Property.DatabaseDataSource or Property.DatabaseCommand;
                var type = property switch
                {
                    _ when viewArea => "long",
                    _ when databaseName => "string",
                    Property.DatabaseCommandType or Property.RevisionRoot or Property.RevisionSession or Property.PreferredImageDpi => "int",
                    Property.PrinterLayout => "string",
                    Property.Compression or Property.LinkUpdateMode or Property.PrintAnnotationMode => "short",
                    Property.RedlineProtectionKey => "base64Binary",
                    _ => "boolean"
                };
                if (reader.GetAttribute("type", Config) != type)
                { context.Invalid("A document setting has the wrong scalar type."); }
                xml.CheckAttributes((Config, "name"), (Config, "type"));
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
                if (property == Property.PreferredImageDpi)
                {
                    if (OdfSettings.IsPreferredImageDpiEnabled(scalar.Value, context))
                    { context.Unsupported("ImagePreferredDPI sets the physical size of newly inserted pictures in Writer. Lossy conversion keeps existing pictures and uses Word's default insertion size."); }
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
                if (property == Property.PrintAnnotationMode)
                {
                    if (!short.TryParse(scalar.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var mode))
                    { context.Invalid("PrintAnnotationMode is invalid for its short scalar type."); }
                    if (mode is >= 0 and <= 3) { HasAnnotationPrintPolicy = true; }
                    else { context.Unsupported("PrintAnnotationMode is outside Writer's qualified stored range of 0 through 3. Lossy conversion uses Word's print markup settings."); }
                    continue;
                }
                if (!OdfLexical.TryBoolean(scalar.Value.AsSpan().Trim(" \t\r\n"), out var value)) { context.Invalid("A document settings flag is invalid."); }
                switch (property)
                {
                    case Property.Browse: browse = value; break;
                    case Property.PrintPageBackground: HasPageBackgroundPrintPolicy = true; break;
                    case Property.PrintHiddenText: PrintHiddenText = value; break;
                    case Property.PrintEmptyPages: SkipEmptyPages = !value; break;
                    case Property.PrintControls: SkipFormControls = !value; break;
                    case Property.PrintTextPlaceholder: PrintTextPlaceholders = value; break;
                    case Property.PrintBlackFonts:
                        if (value) { context.Unsupported("PrintBlackFonts=true forces black text at print time and has no per-document Word mapping. Lossy conversion retains authored colors."); }
                        break;
                    case Property.PrintDrawings:
                    case Property.PrintGraphics:
                        // Writer imports both aliases into one flag in document order.
                        disabledDrawingPrintSetting = value ? null : name;
                        break;
                    case Property.ReadOnly: recommendReadOnly = value; break;
                    case Property.ProtectForm: protectForm = value; break;
                    case Property.ProtectBookmarks:
                    case Property.ProtectFields:
                        if (value) { context.Unsupported(property + "=true has no native editing restriction mapping and is omitted."); }
                        break;
                    case Property.ExternalLeading: externalLeading = value; break;
                    case Property.UnderlineTrailingSpace: underlineTrailingSpace = value; break;
                    case Property.ManualBreak: manualBreak = value; break;
                    case Property.VariableWidthNonbreakingSpace:
                        if (value) { context.Unsupported("UseVariableWidthNBSP=true expands nonbreaking spaces in justified lines. Lossy conversion keeps the original characters and uses Word's native spacing."); }
                        break;
                    case Property.ShrinkJustifiedLines: ShrinkJustifiedLines = value; break;
                    case Property.UrlHyphenation: HasUrlHyphenationPolicy = true; break;
                    case Property.AutomaticIndentIgnoresLineSpacing: automaticIndentIgnoresLineSpacing = value; break;
                    // This only changes drop-cap sizing, which the paragraph property reader already diagnoses.
                    case Property.DropCapPunctuation: break;
                    case Property.TableGridHeight: tableGridHeight = value; break;
                    case Property.WordGridMetrics:
                        UsesWordGridMetrics = value;
                        if (!value)
                        { context.Unsupported("MsWordCompGridMetrics=false selects Writer's CJK line metrics. Lossy conversion retains native Word line metrics."); }
                        break;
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
                    case Property.TabOverflow: TabPlacement |= TabPlacementPolicy.Overflow; break;
                    case Property.TabOverMargin: TabPlacement |= TabPlacementPolicy.OverMargin; break;
                    case Property.TabOverSpacing: TabPlacement |= TabPlacementPolicy.OverSpacing; break;
                    case Property.InvertBorderSpacing: InvertBorderSpacing = value; break;
                    case Property.AlignTabStopPosition:
                        if (!value) { context.Unsupported("AlignTabStopPosition=false uses Writer's tab alignment in centered and right-aligned paragraphs. Native Word tab alignment is retained."); }
                        break;
                    case Property.SingleColumnBreakAsPageBreak:
                        SingleColumnBreakAsPageBreak = value;
                        if (!value) { context.Unsupported("TreatSingleColumnBreakAsPageBreak=false has no equivalent editing policy in Word. Lossy conversion omits dormant column breaks in single-column body flow."); }
                        break;
                    case Property.FootnotesAtPageEnd: FootnotesAtPageEnd = value; break;
                    case Property.ContinuousEndnotes: SeparateEndnotePages = !value; break;
                    case Property.EmptyListSuffix: ShowsEmptyListSuffix = value; break;
                    case Property.TabAtListIndent: TabAtListIndent = value; break;
                    case Property.TerminalBreakFont: UseBreakFontForTerminalLine = value; break;
                    case Property.TerminalMarkFont: UseMarkFontForTerminalLine = value; break;
                    case Property.HiddenMarkPerLineProperties: HiddenParagraphMarkPerLineProperties = value; break;
                    case Property.NoGapAfterNoteNumber: NoGapAfterNoteNumber = value; break;
                    case Property.UnbreakableNumberings: UnbreakableNumberings = value; break;
                    case Property.FieldAutoUpdate: FieldAutoUpdate = value; break;
                    case Property.EmptyDatabaseFieldsHideParagraphs: EmptyDatabaseFieldsHideParagraphs = value; break;
                    // Embedded Writer charts and their refresh behavior have their own loss diagnostic.
                    case Property.ChartAutoUpdate: break;
                    case Property.MathBaselineAlignment: HasMathBaselineAlignment = true; break;
                    case Property.FrameOffsets: AddFrameOffsets = value; break;
                    case Property.VerticalFrameOffsets: AddVerticalFrameOffsets = value; break;
                    case Property.FormerObjectPositioning: formerObjectPositioning = value; break;
                    case Property.FormerTextWrapping: UseFormerTextWrapping = value; break;
                    // The threshold only affects dynamic wrapping, which the drawing reader already diagnoses.
                    case Property.SmallDynamicWrap: break;
                    case Property.InlineDrawingMinimumHeight: DrawingPolicies |= DrawingPolicies.MinimumHeight; break;
                    case Property.InlineFrameClipping:
                        if (value) { DrawingPolicies |= DrawingPolicies.ClipFrames; }
                        break;
                    case Property.ClippedPictures: HasFloatingPictureClippingPolicy = true; break;
                    case Property.NoClippingWithWrapPolygon: NoClippingWithWrapPolygon = value; break;
                    case Property.BackgroundParaOverDrawings: BackgroundParaOverDrawings = value; break;
                    case Property.FramePaintSubtraction: DrawingPolicies |= DrawingPolicies.FramePaint; break;
                    // The drawing reader checks interaction with live header/footer content for either value.
                    case Property.PaintHellOverHeaderFooter: break;
                    case Property.HeaderSpacingBelowLastParagraph: HeaderSpacingBelowLastParagraph = value; break;
                    case Property.FrameAutowidthWithMoreParagraphs: FrameAutowidthWithMoreParagraphs = value; break;
                    case Property.FloatingCellAlignment: ForceTopAlignmentInCellWithFloatingAnchor = value; break;
                    case Property.TableRowKeep: TableRowKeep = value; break;
                    case Property.RowHeightIncludesBorders: RowHeightIncludesBorders = value; break;
                    case Property.WhitespaceLineHeight: HasWhitespaceLineHeightPolicy = true; break;
                    case Property.HiddenTextLineHeight: IgnoreHiddenCharsForLineCalculation = value; break;
                    case Property.ConsiderWrapPosition: ConsiderWrapOnObjectPosition = value; break;
                    case Property.DoNotCaptureDrawingsOnPage: doNotCaptureDrawingsOnPage = value; break;
                    case Property.DisableOffPagePositioning: DisableOffPagePositioning = value; break;
                    case Property.OldNumbering: UseOldNumbering = value; break;
                    case Property.IgnoreNumberedFirstLineIndent: IgnoreNumberedFirstLineIndent = value; break;
                    case Property.ApplyParagraphMarkFormatToNumbering: ApplyParagraphMarkFormatToNumbering = value; break;
                    case Property.InheritParagraphLabelDecorations:
                        if (value)
                        { context.Unsupported("DoNotResetParaAttrsForNumFont=true requests paragraph underline and overline on list labels, and paragraph weight and posture on bullets. Native Word numbering is retained."); }
                        break;
                    case Property.ListLabelAlignmentIgnoresDirection: listLabelAlignmentIgnoresDirection = value; break;
                    // Writer accepts both typed Booleans and ignores their values.
                    case Property.LegacyOutlineNumbering:
                    case Property.LegacyPrinterMetrics: break;
                    case Property.LegacyUnixLeading: forceZeroUnixLeading = value; break;
                    case Property.PunctuationKerning: punctuationKerning = value; break;
                    case Property.ShowChanges: showChanges = value; break;
                    case Property.EmbedFonts: embedFonts = value; break;
                    case Property.EmbedSystemFonts: embedSystemFonts = value; break;
                    case Property.EmbedOnlyUsedFonts:
                        if (value)
                        { context.Unsupported("The font selection setting \"EmbedOnlyUsedFonts\" restricts future embedding to used font families. Lossy conversion retains Word's unrestricted embedding policy."); }
                        break;
                    case Property.EmbedLatinScriptFonts:
                    case Property.EmbedAsianScriptFonts:
                    case Property.EmbedComplexScriptFonts:
                        if (!value)
                        { context.Unsupported("The font selection setting \"" + name + "\" excludes a script from Writer's used-font embedding. Lossy conversion retains the native embedding policy."); }
                        break;
                    case Property.ApplyUserData: OdfSettings.CheckApplyUserData(value, context); break;
                    case Property.SaveVersionOnClose: OdfSettings.CheckSaveVersionOnClose(value, context); break;
                    case Property.SaveThumbnail: OdfSettings.CheckSaveThumbnail(value, context); break;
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
                    case Property.WriterStyleDefaults: KeepsWriterBuiltInStyleDefaults = !value; break;
                    case Property.WordTrailingBlanks:
                        // Word-compatible alignment and underlining already use the native
                        // defaults. wrapTrailSpaces controls a different line-breaking policy.
                        if (!value) { context.Unsupported("MsWordCompTrailingBlanks=false is not implemented; native Word trailing-space alignment and underlining are retained."); }
                        break;
                }
            }
        }
        if (!root || !settings) { context.Invalid("The settings part requires one settings document and settings container."); }
        if (disabledDrawingPrintSetting is { } disabled)
        {
            context.Unsupported(disabled + "=false can suppress drawings and pictures in Writer print output. Lossy conversion retains the objects and uses Word's print preferences.");
        }
        if (forceZeroUnixLeading && externalLeading != false)
        {
            context.Unsupported("UnxForceZeroExtLeading=true can suppress font leading on Writer's Unix virtual device. Lossy conversion keeps the document's native external-leading policy.");
        }
        if (configuration && !seen[(int)Property.IgnoreNumberedFirstLineIndent] && !ConsiderWrapOnObjectPosition.HasValue)
        { IgnoreNumberedFirstLineIndent = true; }
        // Writer's complete zero rectangle is the default empty view area.
        if (viewCoordinates != 0 && (viewCoordinates != 4 || nonzeroViewArea))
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
        protectForm = true; hasNativeSettings = true;
    }

    public async Task WritePropertiesAsync(XmlWriter writer, bool mirrorMargins, bool displayBackground)
    {
        // Word treats the presence of this element with recommended="0" as a password prompt.
        if (recommendReadOnly)
        {
            await DocxWriter.Start(writer, "writeProtection").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "recommended", "1").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (browse is { } web) { await DocxWriter.Value(writer, "view", web ? "web" : "print").ConfigureAwait(false); }
        if (displayBackground) { await DocxWriter.Value(writer, "displayBackgroundShape", "1").ConfigureAwait(false); }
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

    public async Task WriteCompatibilityAsync(XmlWriter writer, bool needsMode14, WordHyphenationBoundary? boundary, bool modernLayout,
        bool explicitListTabs, bool alignFloatingCellsAtTop)
    {
        if (externalLeading is null && underlineTrailingSpace is null && manualBreak is null && tableGridHeight is null
            && balanceSpaces is null && paragraphSpacing is null && printerMetrics is null && !needsMode14 && boundary is null
            && !modernLayout && !explicitListTabs && !alignFloatingCellsAtTop) { return; }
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
        if (alignFloatingCellsAtTop) { await Flag("doNotVertAlignCellWithSp", true).ConfigureAwait(false); }
        if (needsMode14 || modernLayout || alignFloatingCellsAtTop)
        {
            // Text fills and two-line groups work in mode 14. Page-wide footnotes, boundary keeping and shrinking need mode 15.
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
    private enum Property
    {
        None, Browse, ReadOnly, PrintPageBackground, PrintDrawings, PrintGraphics, PrintAnnotationMode, PrintHiddenText, PrintEmptyPages,
        PrintControls, PrintTextPlaceholder, PrintBlackFonts, ExternalLeading, UnderlineTrailingSpace,
        ManualBreak, TableGridHeight, BalanceSpaces, ParagraphSpacing, PrinterLayout,
        GutterAtTop, RelativeTabs, PunctuationKerning, Compression, ShowChanges,
        EmbedFonts, EmbedSystemFonts, EmbedOnlyUsedFonts, ProtectForm, CollapseEmptyCells, WordTrailingBlanks,
        PageStartSpacing, ViewAreaTop, ViewAreaLeft, ViewAreaWidth, ViewAreaHeight,
        EmbeddedDatabaseName, DatabaseDataSource, DatabaseCommand, DatabaseCommandType, ApplyUserData,
        RedlineProtectionKey, SaveVersionOnClose, SaveThumbnail, ProtectBookmarks, ProtectFields, RevisionRoot,
        RevisionSession, FormerLineSpacing, ShrinkFirstLine, LegacySmallCaps, TableCellParagraphSpacing,
        TableCellLineSpacing, AlignTabStopPosition, SingleColumnBreakAsPageBreak, UpdateFromTemplate, SaveGlobalDocumentLinks, WriterStyleDefaults,
        FootnotesAtPageEnd, ContinuousEndnotes, EmptyListSuffix, LinkUpdateMode, LabelDocument, OldNumbering,
        IgnoreNumberedFirstLineIndent, ConsiderWrapPosition, LegacyOutlineNumbering, LegacyPrinterMetrics, ApplyParagraphMarkFormatToNumbering,
        InheritParagraphLabelDecorations, ListLabelAlignmentIgnoresDirection, TabAtListIndent,
        TerminalBreakFont, TerminalMarkFont, HiddenMarkPerLineProperties,
        NoGapAfterNoteNumber, UnbreakableNumberings, FieldAutoUpdate, ChartAutoUpdate, MathBaselineAlignment, FrameOffsets, VerticalFrameOffsets,
        DoNotCaptureDrawingsOnPage, FormerObjectPositioning, FormerTextWrapping, InlineDrawingMinimumHeight, InlineFrameClipping, ClippedPictures, TableRowKeep,
        WhitespaceLineHeight, HiddenTextLineHeight, LegacyUnixLeading,
        TabOverflow, TabOverMargin, TabOverSpacing, InvertBorderSpacing, SmallDynamicWrap, NoClippingWithWrapPolygon, BackgroundParaOverDrawings,
        PaintHellOverHeaderFooter, HeaderSpacingBelowLastParagraph, FloatingCellAlignment, FrameAutowidthWithMoreParagraphs,
        VariableWidthNonbreakingSpace, ShrinkJustifiedLines, RowHeightIncludesBorders, DisableOffPagePositioning, UrlHyphenation, PreferredImageDpi,
        AutomaticIndentIgnoresLineSpacing, DropCapPunctuation, EmptyDatabaseFieldsHideParagraphs, WordGridMetrics,
        EmbedLatinScriptFonts, EmbedAsianScriptFonts, EmbedComplexScriptFonts, FramePaintSubtraction, Count
    }
}
