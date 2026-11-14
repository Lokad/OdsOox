using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

// Calc's application-defined settings are separate from ODF content/styles.
// Retained state scales with views and named sheet settings, never processed rows.
internal sealed class SpreadsheetSettings(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly List<WorkbookView> views = [];
    private readonly HashSet<string> configurationSeen = new(StringComparer.Ordinal);
    private WorkbookView? defaults;
    private bool configurationLoss;
    private long bytes;
    public IReadOnlyList<WorkbookView> Views => views;
    public bool? AutomaticCalculation { get; private set; }

    public async Task ReadAsync(OdfPackage package)
    {
        if (!package.Contains("settings.xml")) { return; }
        await using var stream = await package.OpenPartAsync("settings.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var groups = new Group[7]; var root = false; var settings = false; var viewSet = false; var configurationSet = false; var indexed = false;
        WorkbookView? view = null; SheetView? sheet = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in spreadsheet settings."); }
            if (r.NodeType != XmlNodeType.Element) { continue; }
            var depth = r.Depth; var parent = depth > 0 && depth <= groups.Length ? groups[depth - 1] : Group.None;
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
            else if (parent == Group.Settings && xml.Is(Config, "config-item-set") && IsSettingsSet(r, "configuration-settings"))
            {
                if (configurationSet) { context.Invalid("The spreadsheet configuration settings set is duplicated."); }
                configurationSet = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.Configuration;
            }
            else if (parent == Group.Configuration)
            {
                await ReadConfigurationAsync(xml).ConfigureAwait(false);
            }
            else if (parent == Group.Settings && xml.Is(Config, "config-item-set") && IsSettingsSet(r, "view-settings"))
            {
                if (viewSet) { context.Invalid("The spreadsheet view settings set is duplicated."); } viewSet = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.ViewSet;
            }
            else if (parent == Group.ViewSet && xml.Is(Config, "config-item-map-indexed") && r.GetAttribute("name", Config) == "Views")
            {
                if (indexed) { context.Invalid("The spreadsheet view list is duplicated."); } indexed = true;
                xml.CheckAttributes((Config, "name")); groups[depth] = Group.Views;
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
                context.Unsupported("This spreadsheet setting or settings structure has no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
        }
        if (!root || !settings) { context.Invalid("The settings part requires one settings document and settings container."); }
        context.Sheet = null;
        ApplyDefaults();
        foreach (var item in views)
        {
            PrepareZoom(item);
            foreach (var (name, table) in item.Tables)
            { context.CancellationToken.ThrowIfCancellationRequested(); context.Sheet = name; PrepareZoom(table); PrepareSplit(table); }
            context.Sheet = null;
        }
    }

    private async Task ReadConfigurationAsync(XmlPart xml)
    {
        var name = xml.Reader.GetAttribute("name", Config);
        if (!xml.Is(Config, "config-item") || name is not ("AutoCalculate" or "ShowGrid" or "ShowZeroValues" or "HasColumnRowHeaders" or "HasSheetTabs" or "IsOutlineSymbolsSet"))
        {
            if (!configurationLoss)
            {
                context.Unsupported("Unmapped spreadsheet configuration settings are omitted; supported calculation and display flags are preserved.");
                configurationLoss = true;
            }
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        if (configurationSeen.Count == 0) { Retain(0); }
        if (!configurationSeen.Add(name)) { context.Invalid("A spreadsheet configuration property is duplicated."); }
        if (xml.Reader.GetAttribute("type", Config) != "boolean") { context.Invalid("A spreadsheet configuration flag requires the boolean scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        using var text = await ReadScalarAsync(xml).ConfigureAwait(false);
        if (!OdfLexical.TryBoolean(text.Value.AsSpan().Trim(), out var value)) { context.Invalid("A spreadsheet configuration flag is invalid."); }
        if (name == "AutoCalculate") { AutomaticCalculation = value; return; }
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
            "ZoomValue" or "PageViewZoomValue" or "CursorPositionX" or "CursorPositionY" or "HorizontalSplitPosition" or "VerticalSplitPosition"
                or "HorizontalSplitPositionTwips" or "VerticalSplitPositionTwips" or "PositionLeft" or "PositionRight" or "PositionTop" or "PositionBottom" => "int",
            "ShowGrid" or "ShowPageBreakPreview" or "ShowZeroValues" or "HasColumnRowHeaders" or "HasSheetTabs" or "IsOutlineSymbolsSet" => "boolean",
            "ActiveTable" or "ViewId" => "string", _ => null
        };
        var tableOnly = name is "ActiveSplitRange" or "HorizontalSplitMode" or "VerticalSplitMode" or "CursorPositionX" or "CursorPositionY"
            or "HorizontalSplitPosition" or "VerticalSplitPosition" or "HorizontalSplitPositionTwips" or "VerticalSplitPositionTwips"
            or "PositionLeft" or "PositionRight" or "PositionTop" or "PositionBottom";
        var globalOnly = name is "ActiveTable" or "ViewId" or "ShowPageBreakPreview" or "ShowZeroValues" or "HasColumnRowHeaders" or "HasSheetTabs" or "IsOutlineSymbolsSet";
        if (expected is null || sheet is null && tableOnly || sheet is not null && globalOnly)
        {
            context.Unsupported("This spreadsheet view property has no preservation mapping."); await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        if (!properties.Seen.Add(name)) { context.Invalid("A spreadsheet view property is duplicated."); }
        if (type != expected) { context.Invalid("A spreadsheet view property has the wrong declared scalar type."); }
        xml.CheckAttributes((Config, "name"), (Config, "type"));
        using var text = await ReadScalarAsync(xml).ConfigureAwait(false);
        var value = text.Value;
        var scalar = value.AsSpan().Trim(); var number = 0; var flag = false;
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

    private async Task<ScalarValue> ReadScalarAsync(XmlPart xml)
    {
        var scratch = context.Reserve(budget, 65536);
        try
        {
            var text = new StringBuilder();
            if (!xml.Reader.IsEmptyElement)
            {
                var depth = xml.Reader.Depth;
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                    if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("A scalar spreadsheet setting contains an element."); }
                    if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                    {
                        int count;
                        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                        {
                            context.Grow(scratch, checked(65536 + (text.Length + (long)count) * 16));
                            text.Append(xml.TextChunk(count));
                        }
                    }
                }
            }
            return new(text.ToString(), scratch);
        }
        catch { scratch.Dispose(); throw; }
    }

    public void Match(string name, int index)
    {
        foreach (var view in views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (view.Active == name) { view.ActiveIndex = index - 1; view.ActiveMatched = true; }
            if (view.Tables.TryGetValue(name, out var table)) { table.Matched = true; }
        }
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
    public void Validate()
    {
        if (views.Count != 0) { context.Part = "settings.xml"; context.Sheet = null; context.Cell = null; }
        foreach (var view in views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (view.Active is not null && !view.ActiveMatched) { context.Sheet = view.Active; context.Invalid("A workbook view refers to a missing active worksheet."); }
            foreach (var (name, table) in view.Tables)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!table.Matched) { context.Sheet = name; context.Invalid("A sheet view refers to a missing worksheet."); }
            }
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
    private void PrepareSplit(SheetView sheet)
    {
        if (sheet.ModeX == 2 && sheet.TwipsX is { } tx && sheet.Seen.Contains("HorizontalSplitPosition") && tx != sheet.SplitX
            || sheet.ModeY == 2 && sheet.TwipsY is { } ty && sheet.Seen.Contains("VerticalSplitPosition") && ty != sheet.SplitY)
        { context.Unsupported("Conflicting legacy and newer frozen-pane positions have no unambiguous mapping; the newer position is retained only with loss permission."); }
        var x = sheet.TwipsX ?? sheet.SplitX; var y = sheet.TwipsY ?? sheet.SplitY;
        if (sheet.ModeX == 2) { _ = Coordinate(x, 16384); if (x <= sheet.Left) { context.Invalid("A frozen column boundary must follow its visible origin."); } }
        if (sheet.ModeY == 2) { _ = Coordinate(y, 1048576); if (y <= sheet.Top) { context.Invalid("A frozen row boundary must follow its visible origin."); } }
        if (sheet.ModeX == 1 || sheet.ModeY == 1)
        {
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
    private bool IsSettingsSet(XmlReader reader, string localName)
    {
        var name = reader.GetAttribute("name", Config); if (name is null) { return false; }
        var text = name.AsSpan().Trim(); var colon = text.IndexOf(':');
        if (colon == 0 || !(colon < 0 ? text : text[(colon + 1)..]).SequenceEqual(localName)) { return false; }
        var prefix = colon < 0 ? default : text[..colon];
        using var scratch = context.Reserve(budget, checked(4096 + prefix.Length * 4L));
        return reader.LookupNamespace(prefix.ToString()) == "http://openoffice.org/2004/office";
    }
    private T Current<T>(T? value) where T : class { if (value is null) { context.Invalid("A spreadsheet view has no enclosing definition."); } return value; }
    private void Retain(int characters) { bytes = checked(bytes + 16384 + characters * 8L); context.Grow(retained, bytes); }
    public void Dispose() => retained.Dispose();
    private sealed class ScalarValue(string value, IMemoryReservation reservation) : IDisposable
    {
        public string Value { get; } = value;
        public void Dispose() => reservation.Dispose();
    }
    private enum Group { None, Document, Settings, Configuration, ViewSet, Views, View, Tables, Table }
}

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
    public Dictionary<string, SheetView> Tables { get; } = new(StringComparer.Ordinal);
    public bool TablesSeen { get; set; }
    public string? Active { get; set; }
    public int ActiveIndex { get; set; }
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
