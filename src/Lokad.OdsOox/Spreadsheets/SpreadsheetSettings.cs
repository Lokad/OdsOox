using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal enum StringReferenceSyntax { Unspecified, ExcelA1, ExcelR1C1, CalcA1ExcelA1 }

// Calc's application-defined settings are separate from ODF content/styles.
// Retained state scales with views and named sheet settings, never processed rows.
internal sealed class SpreadsheetSettings(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Config = OdfSettings.Config;
    private const string UnmappedConfiguration = "This spreadsheet configuration setting has no preservation mapping and is omitted.";
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly List<WorkbookView> views = [];
    private readonly List<int> gridColors = [];
    private readonly HashSet<string> configurationSeen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptIdentity> scripts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptIdentity> codeNameOwners = new(StringComparer.OrdinalIgnoreCase);
    private WorkbookView? defaults;
    private long bytes;
    private int firstVisibleSheet;
    private int lastVisibleSheet;
    private int viewportSheet;
    private bool viewportSheetSelected;
    public IReadOnlyList<WorkbookView> Views => views;
    public IReadOnlyList<int> GridColors => gridColors;
    public bool? AutomaticCalculation { get; private set; }
    public StringReferenceSyntax StringReferences { get; private set; }
    public bool? PageBreakGuides { get; private set; }
    public bool ReadOnlyRecommended { get; private set; }
    public ushort ModifyPasswordHash { get; private set; }
    public SpreadsheetLinkUpdate? LinkUpdate { get; private set; }
    public string? WorkbookCodeName => CodeName("*doc*");
    public string? CodeName(string sheet) => scripts.TryGetValue(sheet, out var identity) ? identity.Name : null;
    public SpreadsheetViewport Viewport { get; } = new(context);

    public async Task ReadAsync(OdfPackage package)
    {
        if (!package.Contains("settings.xml")) { return; }
        await using var stream = await package.OpenPartAsync("settings.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var groups = new Group[7]; var root = false; var settings = false; var viewSet = false; var configurationSet = false; var indexed = false;
        WorkbookView? view = null; SheetView? sheet = null; ScriptIdentity? script = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in spreadsheet settings."); }
            if (r.NodeType != XmlNodeType.Element) { continue; }
            var depth = r.Depth; var parent = depth > 0 && depth <= groups.Length ? groups[depth - 1] : Group.None;
            if (parent == Group.Configuration) { context.Sheet = null; }
            if (depth == 0)
            {
                if (root || !xml.Is(OdfPackage.Office, "document-settings")) { context.Invalid("The settings XML root is invalid."); }
                root = true; OdfPackage.CheckVersion(r.GetAttribute("version", OdfPackage.Office), context);
                xml.CheckAttributes((OdfPackage.Office, "version")); groups[0] = Group.Document;
            }
            else if (parent == Group.Document && xml.Is(OdfPackage.Office, "settings"))
            {
                if (settings) { context.Invalid("Spreadsheet settings are duplicated."); } settings = true;
                xml.CheckAttributes(); groups[depth] = Group.Settings;
            }
            else if (parent == Group.Settings && xml.Is(Config, "config-item-set") && OdfSettings.IsSet(r, "configuration-settings", budget, context))
            {
                if (configurationSet) { context.Invalid("The spreadsheet configuration settings set is duplicated."); }
                configurationSet = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.Configuration;
            }
            else if (parent == Group.Configuration && xml.Is(Config, "config-item-map-named") && r.GetAttribute("name", Config) == "ScriptConfiguration")
            {
                if (!configurationSeen.Add("ScriptConfiguration")) { context.Invalid("The spreadsheet script configuration is duplicated."); }
                Retain(0); xml.CheckAttributes((Config, "name")); groups[depth] = Group.Scripts;
            }
            else if (parent == Group.Scripts && xml.Is(Config, "config-item-map-entry"))
            {
                var name = r.GetAttribute("name", Config);
                if (string.IsNullOrEmpty(name)) { context.Invalid("A script configuration entry requires a nonempty workbook or sheet name."); }
                context.Sheet = name == "*doc*" ? null : name;
                Retain(name.Length); script = new();
                if (!scripts.TryAdd(name, script)) { context.Invalid("A script configuration entry is duplicated."); }
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.Script;
            }
            else if (parent == Group.Script && xml.Is(Config, "config-item") && r.GetAttribute("name", Config) == "CodeName")
            {
                await ReadCodeNameAsync(xml, Current(script)).ConfigureAwait(false);
            }
            else if (parent == Group.Configuration)
            {
                await ReadConfigurationAsync(xml).ConfigureAwait(false);
            }
            else if (parent == Group.Settings && xml.Is(Config, "config-item-set") && OdfSettings.IsSet(r, "view-settings", budget, context))
            {
                if (viewSet) { context.Invalid("The spreadsheet view settings set is duplicated."); } viewSet = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.ViewSet;
            }
            else if (parent == Group.ViewSet && xml.Is(Config, "config-item-map-indexed") && r.GetAttribute("name", Config) == "Views")
            {
                if (indexed) { context.Invalid("The spreadsheet view list is duplicated."); } indexed = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.Views;
            }
            else if (parent == Group.ViewSet && xml.Is(Config, "config-item") && SpreadsheetViewport.IsProperty(r.GetAttribute("name", Config)))
            {
                await Viewport.ReadAsync(xml, budget).ConfigureAwait(false);
            }
            else if (parent == Group.Views && xml.Is(Config, "config-item-map-entry"))
            {
                xml.CheckAttributes(); Retain(0); view = new(); views.Add(view); sheet = null; context.Sheet = null; groups[depth] = Group.View;
            }
            else if (parent == Group.View && xml.Is(Config, "config-item-map-named") && r.GetAttribute("name", Config) == "Tables")
            {
                var current = Current(view);
                if (current.TablesSeen) { context.Invalid("The view's table map is duplicated."); } current.TablesSeen = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.Tables;
            }
            else if (parent == Group.Tables && xml.Is(Config, "config-item-map-entry"))
            {
                var name = r.GetAttribute("name", Config);
                if (string.IsNullOrEmpty(name)) { context.Invalid("A sheet view requires a nonempty sheet name."); }
                xml.CheckAttributes((Config, "name")); Retain(name.Length); sheet = new();
                if (!Current(view).Tables.TryAdd(name, sheet)) { context.Invalid("A sheet view name is duplicated in one workbook view."); }
                context.Sheet = name;
                groups[depth] = Group.Table;
            }
            else if (parent is Group.View or Group.Table && xml.Is(Config, "config-item"))
            {
                if (parent == Group.View) { context.Sheet = null; }
                await ReadItemAsync(xml, Current(view), parent == Group.Table ? Current(sheet) : null).ConfigureAwait(false);
            }
            else
            {
                xml.Unsupported("This spreadsheet setting or settings structure has no preservation mapping and is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
        }
        if (!root || !settings) { context.Invalid("The settings part requires one settings document and settings container."); }
        context.Sheet = null;
        ApplyDefaults();
        foreach (var item in views)
        {
            PrepareZoom(item);
            if (item.GridColor is { } color && color >= 0)
            {
                var index = gridColors.IndexOf(color);
                if (index < 0)
                {
                    if (gridColors.Count == 64) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Grid colors exceed the native 64-entry palette."); }
                    if (gridColors.Count == 0) { Retain(0); }
                    index = gridColors.Count; gridColors.Add(color);
                }
                item.GridColorIndex = index;
            }
            foreach (var (name, table) in item.Tables)
            { context.CancellationToken.ThrowIfCancellationRequested(); context.Sheet = name; PrepareZoom(table); PrepareSplit(table, item.Preview); }
            context.Sheet = null;
        }
    }

    private async Task ReadCodeNameAsync(XmlPart xml, ScriptIdentity identity)
    {
        if (identity.Seen) { context.Invalid("A script code name is duplicated."); } identity.Seen = true;
        if (xml.Reader.GetAttribute("type", Config) != "string") { context.Invalid("A script code name requires a string scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        using var text = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
        var value = text.Value;
        if (value.Length == 0) { return; }
        // Office's identifier profile is narrower than the schema's unrestricted string.
        if (value.Length > 31 || !Start(value[0]) || !Continuation(value.AsSpan(1)))
        { context.Unsupported("This script code name is outside the qualified native identifier profile and is omitted without renaming."); return; }
        Retain(value.Length);
        if (!codeNameOwners.TryAdd(value, identity))
        {
            codeNameOwners[value].Name = null;
            context.Unsupported("Colliding workbook or worksheet code names are omitted without renaming.");
            return;
        }
        identity.Name = value;

        static bool Start(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '\u0080';
        static bool Continuation(ReadOnlySpan<char> value)
        {
            foreach (var c in value) { if (!Start(c) && c is not (>= '0' and <= '9' or '_')) { return false; } }
            return true;
        }
    }

    private enum StringReferenceLexeme { Start, Digits, Matched, Trailing, Unsupported }

    private async Task ReadStringReferenceSyntaxAsync(XmlPart xml)
    {
        var fallback = xml.DescribeUnsupported(UnmappedConfiguration);
        var r1c1 = context.AllowsLossy
            ? xml.DescribeUnsupported("The Excel R1C1 string-reference setting uses Calc's workbook extension. Newly entered formulas can use a different syntax in other editors.")
            : fallback;
        var combinedA1 = context.AllowsLossy
            ? xml.DescribeUnsupported("The combined Calc and Excel A1 string-reference setting uses Calc's workbook extension. Other editors may reject Calc-style sheet references in text.")
            : fallback;
        var state = StringReferenceLexeme.Start;
        var syntax = StringReferenceSyntax.Unspecified;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (state == StringReferenceLexeme.Unsupported) { continue; }
                if (xml.Reader.NodeType == XmlNodeType.Element) { state = StringReferenceLexeme.Unsupported; continue; }
                if (xml.Reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
                { continue; }
                int count;
                while (state != StringReferenceLexeme.Unsupported && (count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    foreach (var character in xml.TextChunk(count))
                    {
                        state = (state, character) switch
                        {
                            (StringReferenceLexeme.Start, '+' or '0') or (StringReferenceLexeme.Digits, '0') => StringReferenceLexeme.Digits,
                            (StringReferenceLexeme.Start or StringReferenceLexeme.Digits, '2' or '3' or '7') => StringReferenceLexeme.Matched,
                            (StringReferenceLexeme.Start, ' ' or '\t' or '\r' or '\n') => StringReferenceLexeme.Start,
                            (StringReferenceLexeme.Matched or StringReferenceLexeme.Trailing, ' ' or '\t' or '\r' or '\n') => StringReferenceLexeme.Trailing,
                            _ => StringReferenceLexeme.Unsupported
                        };
                        if (state == StringReferenceLexeme.Matched)
                        {
                            syntax = character switch
                            {
                                '2' => StringReferenceSyntax.ExcelA1,
                                '3' => StringReferenceSyntax.ExcelR1C1,
                                _ => StringReferenceSyntax.CalcA1ExcelA1
                            };
                        }
                    }
                }
            }
        }
        if (state is not (StringReferenceLexeme.Matched or StringReferenceLexeme.Trailing))
        { context.Unsupported(fallback); return; }
        if (syntax != StringReferenceSyntax.ExcelA1)
        {
            context.Unsupported(syntax == StringReferenceSyntax.ExcelR1C1 ? r1c1 : combinedA1);
            if (StringReferences == StringReferenceSyntax.Unspecified) { StringReferences = syntax; }
            return;
        }
        if (StringReferences == StringReferenceSyntax.ExcelA1) { context.Invalid("A spreadsheet configuration property is duplicated."); }
        StringReferences = syntax;
    }

    private async Task ReadConfigurationAsync(XmlPart xml)
    {
        var name = xml.Reader.GetAttribute("name", Config);
        if (name == "ModifyPasswordInfo")
        {
            context.Unsupported("This password-to-modify verifier has no qualified XLSX mapping and is omitted; the read-only recommendation is preserved separately.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        if (name == "SyntaxStringRef" && xml.Is(Config, "config-item")
            && xml.Reader.GetAttribute("type", Config) == "short"
            && xml.FirstUnsupportedAttribute((Config, "name"), (Config, "type")) is null)
        {
            await ReadStringReferenceSyntaxAsync(xml).ConfigureAwait(false);
            return;
        }
        var type = name switch
        {
            "AutoCalculate" or "ShowPageBreaks" or "ShowGrid" or "ShowZeroValues" or "HasColumnRowHeaders"
                or "HasSheetTabs" or "IsOutlineSymbolsSet" or "LoadReadonly" or "ApplyUserData" or "SaveVersionOnClose" or "SaveThumbnail"
                or "EmbedFonts" or "EmbedOnlyUsedFonts" or "EmbedLatinScriptFonts" or "EmbedAsianScriptFonts"
                or "EmbedComplexScriptFonts" or "IsDocumentShared" or "UpdateFromTemplate" => "boolean",
            "GridColor" or "ModifyPasswordHash" or "ImagePreferredDPI" => "int",
            "LinkUpdateMode" => "short",
            _ => null
        };
        var printSetting = OdfSettings.GetPrintSetting(name, false);
        if (!xml.Is(Config, "config-item") || name is null || type is null && printSetting == OdfSettings.PrintSetting.None)
        {
            xml.Unsupported(UnmappedConfiguration);
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        if (configurationSeen.Count == 0) { Retain(0); }
        if (!configurationSeen.Add(name)) { context.Invalid("A spreadsheet configuration property is duplicated."); }
        if (printSetting != OdfSettings.PrintSetting.None)
        {
            await OdfSettings.ReadPrintSettingAsync(xml, budget, context, printSetting).ConfigureAwait(false);
            return;
        }
        var hash = name == "ModifyPasswordHash";
        if (xml.Reader.GetAttribute("type", Config) != type)
        { context.Invalid("A spreadsheet configuration property has the wrong scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        using var text = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
        if (name == "ImagePreferredDPI")
        {
            if (OdfSettings.IsPreferredImageDpiEnabled(text.Value, context))
            { context.Unsupported("ImagePreferredDPI enables Calc's preferred picture resolution setting. The workbook preference has no native XLSX mapping and is omitted."); }
            return;
        }
        var scalar = text.Value.AsSpan().Trim(" \t\r\n");
        if (name == "LinkUpdateMode")
        {
            if (!short.TryParse(scalar, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var mode) || mode is < 0 or > 3)
            { context.Invalid("A link-update mode is invalid for its declared scalar type or source enumeration."); }
            switch (mode)
            {
                case 0: LinkUpdate = SpreadsheetLinkUpdate.Never; break;
                case 2: LinkUpdate = SpreadsheetLinkUpdate.Always; break;
                case 3: LinkUpdate = SpreadsheetLinkUpdate.Application; break;
                case 1: context.Unsupported("Forced prompting for link updates has no qualified XLSX mapping and is omitted; the native application-selected update policy applies."); break;
            }
            return;
        }
        if (name == "GridColor")
        {
            if (ParseGridColor(scalar) is { } color) { defaults ??= new(); defaults.GridColor = color; }
            return;
        }
        if (hash)
        {
            if (!int.TryParse(scalar, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var verifier))
            { context.Invalid("A password-to-modify verifier is invalid for its integer scalar type."); }
            if (verifier < 0 || verifier > ushort.MaxValue)
            { context.Unsupported("This password-to-modify verifier exceeds the compatible legacy XLSX range and is omitted; the read-only recommendation is preserved separately."); }
            else { ModifyPasswordHash = (ushort)verifier; }
            return;
        }
        if (!OdfLexical.TryBoolean(scalar, out var value)) { context.Invalid("A spreadsheet configuration flag is invalid."); }
        if (name == "AutoCalculate") { AutomaticCalculation = value; return; }
        if (name == "ShowPageBreaks") { PageBreakGuides = value; return; }
        if (name == "LoadReadonly") { ReadOnlyRecommended = value; return; }
        if (name == "ApplyUserData") { OdfSettings.CheckApplyUserData(value, context); return; }
        if (name == "SaveVersionOnClose") { OdfSettings.CheckSaveVersionOnClose(value, context); return; }
        if (name == "SaveThumbnail") { OdfSettings.CheckSaveThumbnail(value, context); return; }
        // DocumentProperties diagnoses any template association, including its update policy.
        if (name == "UpdateFromTemplate") { return; }
        if (name == "EmbedFonts")
        {
            if (value) { context.Unsupported("EmbedFonts=true requests spreadsheet font embedding on save; that policy has no XLSX mapping and is omitted."); }
            return;
        }
        if (name == "EmbedOnlyUsedFonts")
        {
            if (value) { context.Unsupported("EmbedOnlyUsedFonts=true restricts future font embedding to used fonts. XLSX retains the unrestricted default."); }
            return;
        }
        if (name is "EmbedLatinScriptFonts" or "EmbedAsianScriptFonts" or "EmbedComplexScriptFonts")
        {
            if (!value) { context.Unsupported(name + "=false excludes a script from future font embedding. XLSX retains the unrestricted default."); }
            return;
        }
        if (name == "IsDocumentShared")
        {
            if (value) { context.Unsupported("IsDocumentShared=true requests Calc's legacy multi-user editing mode; that policy has no qualified XLSX mapping and is omitted."); }
            return;
        }
        defaults ??= new();
        switch (name)
        {
            case "ShowGrid": defaults.Grid = value; break;
            case "ShowZeroValues": defaults.Zeros = value; break;
            case "HasColumnRowHeaders": defaults.Headers = value; break;
            case "HasSheetTabs": defaults.Tabs = value; break;
            case "IsOutlineSymbolsSet": defaults.Outline = value; break;
        }
    }

    private void ApplyDefaults()
    {
        if (defaults is null) { return; }
        if (views.Count == 0) { views.Add(defaults); return; }
        foreach (var view in views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            view.Grid ??= defaults.Grid;
            view.GridColor ??= defaults.GridColor;
            if (!view.Seen.Contains("ShowZeroValues")) { view.Zeros = defaults.Zeros; }
            if (!view.Seen.Contains("HasColumnRowHeaders")) { view.Headers = defaults.Headers; }
            if (!view.Seen.Contains("HasSheetTabs")) { view.Tabs = defaults.Tabs; }
            if (!view.Seen.Contains("IsOutlineSymbolsSet")) { view.Outline = defaults.Outline; }
        }
    }

    private async Task ReadItemAsync(XmlPart xml, WorkbookView view, SheetView? sheet)
    {
        var name = xml.Reader.GetAttribute("name", Config) ?? "";
        var type = xml.Reader.GetAttribute("type", Config);
        var properties = sheet is null ? (ViewProperties)view : sheet;
        var expected = name switch
        {
            "ZoomType" or "ActiveSplitRange" or "HorizontalSplitMode" or "VerticalSplitMode" => "short",
            "GridColor" or "ZoomValue" or "PageViewZoomValue" or "CursorPositionX" or "CursorPositionY" or "HorizontalSplitPosition" or "VerticalSplitPosition"
                or "HorizontalSplitPositionTwips" or "VerticalSplitPositionTwips" or "PositionLeft" or "PositionRight" or "PositionTop" or "PositionBottom" => "int",
            "ShowGrid" or "ShowPageBreakPreview" or "ShowZeroValues" or "HasColumnRowHeaders" or "HasSheetTabs" or "IsOutlineSymbolsSet" => "boolean",
            "ActiveTable" or "ViewId" => "string", _ => null
        };
        var tableOnly = name is "ActiveSplitRange" or "HorizontalSplitMode" or "VerticalSplitMode" or "CursorPositionX" or "CursorPositionY"
            or "HorizontalSplitPosition" or "VerticalSplitPosition" or "HorizontalSplitPositionTwips" or "VerticalSplitPositionTwips"
            or "PositionLeft" or "PositionRight" or "PositionTop" or "PositionBottom";
        var globalOnly = name is "ActiveTable" or "ViewId" or "GridColor" or "ShowPageBreakPreview" or "ShowZeroValues" or "HasColumnRowHeaders" or "HasSheetTabs" or "IsOutlineSymbolsSet";
        if (expected is null || sheet is null && tableOnly || sheet is not null && globalOnly)
        {
            xml.Unsupported("This spreadsheet view property has no preservation mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        if (!properties.Seen.Add(name)) { context.Invalid("A spreadsheet view property is duplicated."); }
        if (type != expected) { context.Invalid("A spreadsheet view property has the wrong declared scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        using var text = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
        var value = text.Value;
        var scalar = value.AsSpan().Trim(" \t\r\n"); var number = 0; var flag = false;
        if (name == "GridColor") { view.GridColor = ParseGridColor(scalar); return; }
        if (expected is "int" or "short")
        {
            if (scalar.IsEmpty || !int.TryParse(scalar, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) || number < 0
                || expected == "short" && number > short.MaxValue) { context.Invalid("A view count or coordinate is invalid for its scalar type."); }
        }
        if (expected == "boolean")
        {
            if (!OdfLexical.TryBoolean(scalar, out flag)) { context.Invalid("A view flag is invalid."); }
        }
        switch (name)
        {
            case "ViewId": break; // Source identity is represented by the ordered native view ID.
            case "ActiveTable": Retain(value.Length); view.Active = value.Length == 0 ? null : value; break;
            case "ZoomType": properties.ZoomType = number; break;
            case "ZoomValue": properties.Zoom = number; break;
            case "PageViewZoomValue": properties.PageZoom = number; break;
            case "ShowGrid": properties.Grid = flag; break;
            case "ShowPageBreakPreview": view.Preview = flag; break;
            case "ShowZeroValues": view.Zeros = flag; break;
            case "HasColumnRowHeaders": view.Headers = flag; break;
            case "HasSheetTabs": view.Tabs = flag; break;
            case "IsOutlineSymbolsSet": view.Outline = flag; break;
            default:
                var target = Current(sheet);
                switch (name)
                {
                    case "CursorPositionX": target.CursorX = Coordinate(number, 16384); break;
                    case "CursorPositionY": target.CursorY = Coordinate(number, 1048576); break;
                    case "HorizontalSplitMode": target.ModeX = Mode(number); break;
                    case "VerticalSplitMode": target.ModeY = Mode(number); break;
                    case "HorizontalSplitPosition": target.SplitX = number; break;
                    case "VerticalSplitPosition": target.SplitY = number; break;
                    case "HorizontalSplitPositionTwips": target.TwipsX = number; break;
                    case "VerticalSplitPositionTwips": target.TwipsY = number; break;
                    case "ActiveSplitRange": if (number > 3) { context.Invalid("An active pane is invalid."); } target.ActivePane = number; break;
                    case "PositionLeft": target.Left = Coordinate(number, 16384); break;
                    case "PositionRight": target.Right = Coordinate(number, 16384); break;
                    case "PositionTop": target.Top = Coordinate(number, 1048576); break;
                    case "PositionBottom": target.Bottom = Coordinate(number, 1048576); break;
                }
                break;
        }
    }

    private int? ParseGridColor(ReadOnlySpan<char> scalar)
    {
        if (!int.TryParse(scalar, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var color))
        { context.Invalid("A grid color is invalid for its integer scalar type."); }
        if (color is >= -1 and <= 0xFFFFFF) { return color; }
        context.Unsupported("A grid color with an alpha channel has no qualified native mapping and is omitted.");
        return null;
    }

    public void RequireView()
    {
        if (views.Count != 0) { return; }
        Retain(0);
        views.Add(new() { ActiveSheet = firstVisibleSheet == 0 ? null : firstVisibleSheet });
    }

    public void Match(string name, int index, bool visible)
    {
        if (visible)
        {
            if (firstVisibleSheet == 0) { firstVisibleSheet = index; }
            lastVisibleSheet = index;
        }
        if (scripts.TryGetValue(name, out var script)) { script.Matched = true; }
        foreach (var view in views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (view.Active == name) { view.ActiveMatched = true; }
            if (visible && view.ActiveSheet is null && (view.Active is null || view.ActiveMatched))
            { view.ActiveSheet = index; }
            if (view.Tables.TryGetValue(name, out var table)) { table.Matched = true; }
        }
    }
    public SpreadsheetViewport? BeginViewport(int index, bool visible, SpreadsheetStyles styles, bool rightToLeft)
    {
        if (!Viewport.HasArea) { return null; }
        var selected = views.Count == 0 ? firstVisibleSheet : views[0].ActiveSheet;
        if (selected is { } active ? active != index : !styles.MayHideTables || !visible && index != 1) { return null; }
        // A hidden active tab at the end of the workbook can fall back to its
        // predecessor. Keep that candidate's geometry until the view is resolved.
        viewportSheet = index;
        viewportSheetSelected = selected == index;
        Viewport.Begin(styles, rightToLeft);
        return Viewport;
    }
    public void CompleteViewport(int rows)
    {
        Viewport.Complete(rows);
        if (viewportSheetSelected) { Viewport.Apply(); }
    }
    public void ValidateZeros(bool printZeros)
    {
        if (views.Count == 0 && !printZeros) { Different(); return; }
        foreach (var view in views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (view.Zeros != printZeros) { Different(); return; }
        }
        void Different() => context.Unsupported("Zero display and printing policies differ, but the native consumer couples them; lossy conversion retains the view policy and cell data.");
    }
    public void Validate(SheetNames sheets)
    {
        if (firstVisibleSheet == 0)
        {
            context.Part = "content.xml";
            context.Sheet = null;
            context.Cell = null;
            context.Unsupported("XLSX requires a visible worksheet. The first authored worksheet is made visible.");
            sheets.ShowFirst();
            firstVisibleSheet = lastVisibleSheet = 1;
        }
        if (views.Count != 0 || scripts.Count != 0) { context.Part = "settings.xml"; context.Sheet = null; context.Cell = null; }
        foreach (var (name, script) in scripts)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (name != "*doc*" && !script.Matched) { context.Sheet = name; context.Invalid("A script code name refers to a missing worksheet."); }
        }
        if (scripts.Count != 0) { context.Sheet = null; }
        foreach (var view in views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (view.Active is not null && !view.ActiveMatched) { context.Sheet = view.Active; context.Invalid("A workbook view refers to a missing active worksheet."); }
            view.ActiveSheet ??= lastVisibleSheet;
            foreach (var (name, table) in view.Tables)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!table.Matched) { context.Sheet = name; context.Invalid("A sheet view refers to a missing worksheet."); }
            }
        }
        if (!viewportSheetSelected && views.Count != 0 && views[0].ActiveSheet == viewportSheet)
        {
            context.Sheet = sheets.Names[viewportSheet - 1];
            try { Viewport.Apply(); }
            finally { context.Sheet = null; }
        }
    }
    private void PrepareZoom(ViewProperties properties)
    {
        if (properties.ZoomType is > 0) { context.Unsupported("Dynamic view fitting has no native mapping; the stored percentage is retained."); }
        properties.Zoom = Zoom(properties.Zoom); properties.PageZoom = Zoom(properties.PageZoom);
        int? Zoom(int? value)
        {
            if (value is not null && (value < 10 || value > 400)) { context.Unsupported("The view zoom is clamped to the native range 10 through 400."); return Math.Clamp(value.Value, 10, 400); }
            return value;
        }
    }
    private void PrepareSplit(SheetView sheet, bool preview)
    {
        if (sheet.ModeX == 2 && sheet.TwipsX is { } tx && sheet.Seen.Contains("HorizontalSplitPosition") && tx != sheet.SplitX
            || sheet.ModeY == 2 && sheet.TwipsY is { } ty && sheet.Seen.Contains("VerticalSplitPosition") && ty != sheet.SplitY)
        { context.Unsupported("Conflicting legacy and newer frozen-pane positions have no unambiguous mapping; the newer position is retained only with loss permission."); }
        var x = sheet.TwipsX ?? sheet.SplitX; var y = sheet.TwipsY ?? sheet.SplitY;
        if (sheet.ModeX == 2) { _ = Coordinate(x, 16384); if (x <= sheet.Left) { context.Invalid("A frozen column boundary must follow its visible origin."); } }
        if (sheet.ModeY == 2) { _ = Coordinate(y, 1048576); if (y <= sheet.Top) { context.Invalid("A frozen row boundary must follow its visible origin."); } }
        if (sheet.ModeX == 1 || sheet.ModeY == 1)
        {
            // Legacy movable positions are device pixels. Only use the explicitly authored physical distances.
            // The preview needs a worksheet-local zoom. Calc can ignore a workbook-only preview zoom.
            if ((!preview || sheet.PageZoom is not null) && sheet.ModeX != 2 && sheet.ModeY != 2
                && (sheet.ModeX == 0 || sheet.TwipsX is > 0 and <= ushort.MaxValue)
                && (sheet.ModeY == 0 || sheet.TwipsY is > 0)) { return; }
            context.Unsupported("Movable split panes are outside the qualified view profile; lossy conversion retains the current cell and unsplit scrolling.");
            if (sheet.ModeX == 1) { if ((sheet.ActivePane & 1) != 0) { sheet.Left = sheet.Right; } sheet.ModeX = 0; }
            if (sheet.ModeY == 1) { if ((sheet.ActivePane & 2) == 0) { sheet.Bottom = sheet.Top; } sheet.ModeY = 0; }
        }
    }
    private int Coordinate(int value, int bound)
    {
        if (value >= bound) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A view coordinate exceeds native worksheet bounds."); } return value;
    }
    private int Mode(int value) { if (value > 2) { context.Invalid("A view split mode is invalid."); } return value; }
    private T Current<T>(T? value) where T : class { if (value is null) { context.Invalid("A spreadsheet view has no enclosing definition."); } return value; }
    private void Retain(int characters) { bytes = checked(bytes + 16384 + characters * 8L); context.Grow(retained, bytes); }
    public void Dispose() => retained.Dispose();
    private sealed class ScriptIdentity
    {
        public string? Name { get; set; }
        public bool Seen { get; set; }
        public bool Matched { get; set; }
    }
    private enum Group { None, Document, Settings, Configuration, Scripts, Script, ViewSet, Views, View, Tables, Table }
}

internal enum SpreadsheetLinkUpdate { Application, Never, Always }

internal class ViewProperties
{
    public HashSet<string> Seen { get; } = new(StringComparer.Ordinal);
    public int? Zoom { get; set; }
    public int? PageZoom { get; set; }
    public int? ZoomType { get; set; }
    public bool? Grid { get; set; }
}
internal sealed class WorkbookView : ViewProperties
{
    public int? GridColor { get; set; }
    public int? GridColorIndex { get; set; }
    public Dictionary<string, SheetView> Tables { get; } = new(StringComparer.Ordinal);
    public bool TablesSeen { get; set; }
    public string? Active { get; set; }
    public int? ActiveSheet { get; set; }
    public bool ActiveMatched { get; set; }
    public bool Preview { get; set; }
    public bool Zeros { get; set; } = true;
    public bool Headers { get; set; } = true;
    public bool Tabs { get; set; } = true;
    public bool Outline { get; set; } = true;
}
internal sealed class SheetView : ViewProperties
{
    public bool Matched { get; set; }
    public int CursorX { get; set; }
    public int CursorY { get; set; }
    public int ModeX { get; set; }
    public int ModeY { get; set; }
    public int SplitX { get; set; }
    public int SplitY { get; set; }
    public int? TwipsX { get; set; }
    public int? TwipsY { get; set; }
    public int ActivePane { get; set; } = 2;
    public int Left { get; set; }
    public int Right { get; set; }
    public int Top { get; set; }
    public int Bottom { get; set; }
}
