using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Lokad.OdsOox;
using Lokad.OdsOox.Examples;

if (!typeof(IMemoryScope).IsAssignableTo(typeof(IMemoryBudget))
    || !typeof(IMemoryScope).IsAssignableTo(typeof(IDisposable))
    || !typeof(IMemoryReservation).IsAssignableTo(typeof(IDisposable)))
{
    throw new InvalidOperationException("The packaged memory ownership contract is incomplete.");
}

Console.WriteLine($"{typeof(IMemoryBudget).Assembly.GetName().Name}: {RuntimeInformation.FrameworkDescription}");

if (args.Length != 0)
{
    if (args is not ["convert-ods" or "convert-odt", _, _])
    {
        throw new ArgumentException("Expected convert-ods|convert-odt <input> <new-output>.");
    }
    await using var source = File.OpenRead(args[1]);
    await using var destination = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
    using var scope = new ExampleMemoryScope();
    if (args[0] == "convert-ods")
    {
        await SpreadsheetConverter.ConvertAsync(source, destination, new(UnsupportedContentHandling.Strict), scope, new RejectDiagnostics(), CancellationToken.None);
    }
    else
    {
        await TextDocumentConverter.ConvertAsync(source, destination, new(UnsupportedContentHandling.Strict), scope, new RejectDiagnostics(), CancellationToken.None);
    }
    if (!source.CanRead || !destination.CanWrite || scope.LiveBytes != 0 || scope.IsDisposed)
    {
        throw new InvalidOperationException("The installed converter did not honor caller ownership or cleanup.");
    }
    Console.WriteLine($"{args[0]}: {destination.Length} finalized bytes; live reservations = {scope.LiveBytes}.");
    return;
}

using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "typed.ods"));
using var output = new MemoryStream();
using var memory = new ExampleMemoryScope();
await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
{
    throw new InvalidOperationException("The packaged conversion did not honor caller ownership or cleanup.");
}
using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
{
    using var stream = (zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException("Missing worksheet.")).Open();
    var document = XDocument.Load(stream);
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    var cells = document.Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
    if (cells.Count != 6 || cells["A1"].Descendants(s + "t").Single().Value != "Hello 世界 🧮"
        || cells["B1"].Element(s + "v")?.Value != "42.125"
        || (string?)cells["C1"].Attribute("t") != "b" || cells["C1"].Element(s + "v")?.Value != "1"
        || cells.ContainsKey("D1") || (string?)cells["E1"].Attribute("t") != "inlineStr"
        || cells["E1"].Descendants(s + "t").Single().Value != ""
        || (string?)cells["F1"].Attribute("t") != "b" || cells["F1"].Element(s + "v")?.Value != "0"
        || cells["G1"].Element(s + "v")?.Value != "-0.000000000012345"
        || zip.GetEntry("[Content_Types].xml") is null || zip.GetEntry("xl/_rels/workbook.xml.rels") is null)
    {
        throw new InvalidDataException("The installed package failed the typed ODS conversion.");
    }
}
Console.WriteLine($"ODS -> XLSX: conforming typed fixture, blanks and empty strings verified; {output.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var multilineInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "whitespace.ods"));
using var multilineOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(multilineInput, multilineOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!multilineInput.CanRead || !multilineOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
{
    throw new InvalidOperationException("The packaged multiline conversion did not honor caller ownership or root reuse.");
}
using (var zip = new ZipArchive(multilineOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    var sheet = Read("xl/worksheets/sheet1.xml");
    var styles = Read("xl/styles.xml");
    var cells = sheet.Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
    var first = cells["A1"];
    var format = styles.Descendants(s + "cellXfs").Single().Elements().ElementAt((int?)first.Attribute("s") ?? 0);
    if (cells.Count != 2 || string.Concat(first.Descendants(s + "t").Select(t => t.Value)) != " a  b \nnext\tline\nend"
        || (string?)format.Element(s + "alignment")?.Attribute("wrapText") is not ("1" or "true")
        || string.Concat(cells["B1"].Descendants(s + "t").Select(t => t.Value)) != "plain bold tail"
        || !cells["B1"].Descendants(s + "r").Any(run => run.Element(s + "t")?.Value == "bold"
            && (string?)run.Element(s + "rPr")?.Element(s + "b")?.Attribute("val") is "1" or "true")
        || sheet.Descendants(s + "row").Any(row => (string?)row.Attribute("customHeight") is "1" or "true"))
    {
        throw new InvalidDataException("The installed package failed multiline wrapping, whitespace or rich text preservation.");
    }

    XDocument Read(string name)
    {
        using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing output part.")).Open();
        return XDocument.Load(stream);
    }
}
Console.WriteLine($"ODS -> XLSX: conforming multiline fixture, native wrapping and rich bold verified; {multilineOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

foreach (var fixture in new[] { "date-style", "number-formats" })
{
    using var numericInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, fixture + ".ods"));
    using var numericOutput = new MemoryStream();
    await SpreadsheetConverter.ConvertAsync(numericInput, numericOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
    if (memory.LiveBytes != 0 || memory.IsDisposed || !numericInput.CanRead || !numericOutput.CanWrite) { throw new InvalidDataException("Numeric conversion ownership or cleanup failed."); }
    using var zip = new ZipArchive(numericOutput, ZipArchiveMode.Read, true);
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XNamespace source = "urn:lokad:odsoox:source-data:1";
    XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    using var sheetStream = (zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException()).Open();
    var sheet = XDocument.Load(sheetStream);
    var cells = sheet.Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
    var date = cells[fixture == "date-style" ? "A1" : "A2"];
    if (date.Element(s + "v")?.Value != "45351" || (string?)date.Attribute("t") != "n"
        || date.Descendants(source + "scalar").Single().Attribute(office + "date-value")?.Value != "2024-02-29")
    {
        throw new InvalidDataException("The installed package failed Gregorian date conversion or exact source retention.");
    }
    if (fixture == "number-formats" && (cells["B2"].Element(s + "v")?.Value != "1.5"
        || cells["C2"].Element(s + "v")?.Value != "0.125" || cells["D2"].Element(s + "v")?.Value != "1234.50"
        || cells["D2"].Descendants(source + "scalar").Single().Attribute(office + "currency")?.Value != "CAD"))
    {
        throw new InvalidDataException("The installed package failed duration, percentage or currency-unit conversion.");
    }
    Console.WriteLine($"ODS -> XLSX: {fixture}, native numeric values and exact source scalar records verified; {numericOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");
}

foreach (var fixture in new[] { "formula", "formulas" })
{
    using var formulaInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, fixture + ".ods"));
    using var formulaOutput = new MemoryStream();
    await SpreadsheetConverter.ConvertAsync(formulaInput, formulaOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
    if (!formulaInput.CanRead || !formulaOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Formula conversion ownership/cleanup failed."); }
    using var zip = new ZipArchive(formulaOutput, ZipArchiveMode.Read, true);
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    using var sheetStream = (zip.GetEntry(fixture == "formula" ? "xl/worksheets/sheet1.xml" : "xl/worksheets/sheet3.xml") ?? throw new InvalidDataException()).Open();
    var cells = XDocument.Load(sheetStream).Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
    var first = cells[fixture == "formula" ? "C1" : "A2"];
    if (first.Element(s + "f")?.Value != (fixture == "formula" ? "SUM(A1:B1)" : "SUM('Inputs'!$A$1:$B$1)") || first.Element(s + "v")?.Value != "5")
    {
        throw new InvalidDataException("The installed package failed formula/cache translation.");
    }
    if (fixture == "formulas")
    {
        using var bookStream = (zip.GetEntry("xl/workbook.xml") ?? throw new InvalidDataException()).Open();
        var book = XDocument.Load(bookStream);
        if (cells["B2"].Attribute("t")?.Value != "b" || cells["A5"].Attribute("t")?.Value != "str" || cells["A5"].Element(s + "v")?.Value != ""
            || cells["C5"].Element(s + "v") is not null || book.Descendants(s + "definedName").Count() != 4
            || book.Descendants(s + "definedName").Single(n => n.Attribute("localSheetId")?.Value == "0").Value != "0.1"
            || book.Root?.Element(s + "calcPr")?.Attribute("fullCalcOnLoad")?.Value != "1")
        {
            throw new InvalidDataException("The installed package failed typed/missing caches, scoped names or recalculation intent.");
        }
    }
    Console.WriteLine($"ODS -> XLSX: {fixture}, native formulas and source caches verified; {formulaOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");
}

using var linkInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "hyperlinks.ods"));
using var linkOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(linkInput, linkOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!linkInput.CanRead || !linkOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Hyperlink conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(linkOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
    using var sheetStream = (zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException()).Open();
    using var relationshipStream = (zip.GetEntry("xl/worksheets/_rels/sheet1.xml.rels") ?? throw new InvalidDataException()).Open();
    var sheet = XDocument.Load(sheetStream);
    var relationships = XDocument.Load(relationshipStream).Descendants(p + "Relationship").ToDictionary(h => h.Attribute("Id")?.Value ?? "");
    var links = sheet.Descendants(s + "hyperlink").ToDictionary(h => h.Attribute("ref")?.Value ?? "");
    if (links.Count != 11 || links["A2"].Attribute("location")?.Value != "'Data O''Brien'!$A$1"
        || links["A4:B5"].Attribute("location")?.Value != "A1" || links["C2"].Attribute("location")?.Value != "Sales_Total"
        || !links.ContainsKey("A3") || !links.ContainsKey("B3")
        || relationships[links["C1"].Attribute(r + "id")?.Value ?? ""].Attribute("Target")?.Value != "./manuals/guide%20fr.pdf#page=2"
        || relationships.Values.Any(h => h.Attribute("TargetMode")?.Value != "External")
        || System.Xml.XmlConvert.DecodeName(links["A1"].Attribute("tooltip")?.Value ?? "") != "Guide _x0041_ 🧮")
    {
        throw new InvalidDataException("The installed package failed hyperlink targets, tooltips, typed/formula links or compact repeats.");
    }
}
Console.WriteLine($"ODS -> XLSX: hyperlinks, external/internal targets, tooltips and repeated ranges verified; {linkOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var textInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "paragraphs.odt"));
using var textOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(textInput, textOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!textInput.CanRead || !textOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Text conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(textOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/package/2006/relationships";
    using var documentStream = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    using var relationshipsStream = (zip.GetEntry("word/_rels/document.xml.rels") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(documentStream);
    var paragraphs = document.Descendants(w + "p").Select(p => string.Concat(p.Descendants().Select(e =>
        e.Name == w + "t" ? e.Value : e.Name == w + "tab" && e.Parent?.Name == w + "r" ? "\t" : e.Name == w + "br" ? "\n" : ""))).ToArray();
    if (!paragraphs.SequenceEqual(new[] { "Hello 世界 🧮", " a  b\tbold\nend", "" })
        || !document.Descendants(w + "r").Any(run => run.Element(w + "t")?.Value == "bold" && (string?)run.Element(w + "rPr")?.Element(w + "b")?.Attribute(w + "val") == "1")
        || zip.GetEntry("word/styles.xml") is null
        || !XDocument.Load(relationshipsStream).Descendants(r + "Relationship").Any(e => (string?)e.Attribute("Target") == "styles.xml"))
    {
        throw new InvalidDataException("The installed package failed ODT paragraph, whitespace, bold or styles relationships.");
    }
}
Console.WriteLine($"ODT -> DOCX: paragraph order, Unicode, explicit whitespace and bold verified; {textOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var listInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "lists.odt"));
using var listOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(listInput, listOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!listInput.CanRead || !listOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("List conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(listOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using var documentStream = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    using var numberingStream = (zip.GetEntry("word/numbering.xml") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(documentStream);
    var numbering = XDocument.Load(numberingStream);
    var paragraphs = document.Descendants(w + "p").ToArray();
    var instances = numbering.Descendants(w + "num").ToDictionary(n => (string?)n.Attribute(w + "numId") ?? "");
    string? Id(int paragraph) => (string?)paragraphs[paragraph].Element(w + "pPr")?.Element(w + "numPr")?.Element(w + "numId")?.Attribute(w + "val");
    var deep = instances[Id(7) ?? ""];
    var deepDefinition = deep.Elements(w + "lvlOverride").Single(l => (string?)l.Attribute(w + "ilvl") == "2").Element(w + "lvl");
    var deepTemplate = (string?)deepDefinition?.Element(w + "lvlText")?.Attribute(w + "val") ?? "";
    if (paragraphs.Length != 22 || document.Descendants(w + "numPr").Count() != 17 || Id(1) is not null || Id(3) is not null
        || Id(2) != Id(4) || Id(8) != Id(11) || Id(12) != Id(13)
        || (string?)instances[Id(8) ?? ""].Elements(w + "lvlOverride").First().Element(w + "startOverride")?.Attribute(w + "val") != "7"
        || !numbering.Descendants(w + "lvlText").Any(t => (string?)t.Attribute(w + "val") == "[•]")
        || deepTemplate.Replace("%1", "1", StringComparison.Ordinal).Replace("%2", "a", StringComparison.Ordinal).Replace("%3", "i", StringComparison.Ordinal) != "1.a.i)"
        || string.Concat(paragraphs[3].Descendants(w + "r").SelectMany(r => r.Elements()).Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "tab" ? "\t" : "")) != "Continuation paragraph\tend")
    {
        throw new InvalidDataException("The installed package failed list labels, continuation, restarts, nested counters or literal tabs.");
    }
}
Console.WriteLine($"ODT -> DOCX: nested lists, restarts, continuation, label definitions and literal tabs verified; {listOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

foreach (var tableFixture in new[] { "tables", "list-table" })
{
    using var tableInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, tableFixture + ".odt"));
    using var tableOutput = new MemoryStream();
    await TextDocumentConverter.ConvertAsync(tableInput, tableOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
    if (!tableInput.CanRead || !tableOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Table conversion ownership/cleanup failed."); }
    using var zip = new ZipArchive(tableOutput, ZipArchiveMode.Read, true);
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using var part = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(part);
    var tables = document.Descendants(w + "tbl").ToArray();
    if (tables.Length != (tableFixture == "tables" ? 3 : 1)) { throw new InvalidDataException("Table count differs."); }
    if (tableFixture == "tables")
    {
        var rows = tables[0].Elements(w + "tr").ToArray();
        var span = rows[1].Elements(w + "tc").First().Element(w + "tcPr");
        var continuation = rows[2].Elements(w + "tc").First().Element(w + "tcPr");
        var paragraphs = document.Descendants(w + "p").ToArray();
        if (rows.Length != 5 || paragraphs.Length != 23
            || (string?)span?.Element(w + "gridSpan")?.Attribute(w + "val") != "2"
            || (string?)span?.Element(w + "vMerge")?.Attribute(w + "val") != "restart"
            || (string?)continuation?.Element(w + "vMerge")?.Attribute(w + "val") != "continue"
            || document.Descendants(w + "numPr").Count() != 8
            || paragraphs.SelectMany(p => p.Descendants(w + "t")).Count(t => t.Value == "List first") != 4)
        { throw new InvalidDataException("Installed table merges, row/cell repetition or list text differ."); }
    }
    else if (document.Descendants(w + "p").Count() != 4 || tables[0].Elements(w + "tr").Count() != 1)
    { throw new InvalidDataException("Frozen table content or paragraph count differs."); }
    Console.WriteLine($"ODT -> DOCX: {tableFixture} native table structure and cleanup verified; {tableOutput.Length} finalized bytes.");
}

using var navigationInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "document-links.odt"));
using var navigationOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(navigationInput, navigationOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!navigationInput.CanRead || !navigationOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Navigation conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(navigationOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    using var part = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    using var relationships = (zip.GetEntry("word/_rels/document.xml.rels") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(part);
    var links = document.Descendants(w + "hyperlink").ToArray();
    var bookmarks = document.Descendants(w + "bookmarkStart").ToArray();
    var names = bookmarks.Select(b => (string?)b.Attribute(w + "name") ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
    var external = XDocument.Load(relationships).Descendants().Where(e => (string?)e.Attribute("TargetMode") == "External").ToDictionary(e => (string?)e.Attribute("Id") ?? "");
    if (document.Descendants(w + "p").Count() != 12 || links.Length != 14 || bookmarks.Length != 7 || names.Count != 7 || external.Count != 4
        || links.Any(link => link.Attribute(r + "id") is { } id ? !external.ContainsKey(id.Value) : !names.Contains((string?)link.Attribute(w + "anchor") ?? ""))
        || (string?)links[0].Attribute(w + "tooltip") != "Web tip _x0041_ 🧮"
        || (string?)external[(string?)links[0].Attribute(r + "id") ?? ""].Attribute("Target") != "https://example.invalid/a%20b?q=1&b=2#section"
        || !external.Values.Any(e => (string?)e.Attribute("Target") == "./manuals/guide%20fr.pdf#page=2")
        || links[^1].Descendants(w + "t").Any())
    { throw new InvalidDataException("Installed hyperlink relationships, bookmark targets, metadata or empty-anchor boundaries differ."); }
}
Console.WriteLine($"ODT -> DOCX: hyperlinks, forward bookmarks, relative targets and empty anchors verified; {navigationOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var imageInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "images.odt"));
using var imageOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(imageInput, imageOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!imageInput.CanRead || !imageOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Image conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(imageOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    using var part = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    using var relationships = (zip.GetEntry("word/_rels/document.xml.rels") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(part);
    var drawing = document.Descendants(w + "drawing").ToArray();
    var identities = document.Descendants(wp + "docPr").ToArray();
    var rels = XDocument.Load(relationships).Descendants().Where(e => e.Attribute("Id") is not null).ToDictionary(e => (string?)e.Attribute("Id") ?? "");
    var media = zip.Entries.Where(e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal)).ToArray();
    var hashes = media.Select(e => { using var bytes = e.Open(); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)); }).Order().ToArray();
    string[] expected = ["6DCF668917BA5AD5DBA22D894FBC1BFF6AFD507787BF56907BDC96604F8BB880", "6DCF668917BA5AD5DBA22D894FBC1BFF6AFD507787BF56907BDC96604F8BB880", "51EACEE0AEA2BAFAF450252185FD8AB643B0E201A0BDBC61AAFC7F340E8D7106", "77A97F390F71C48A268EB98C6DDF8430FF2DE4DD5E8F168547B86BED5A8A153D"];
    if (drawing.Length != 7 || identities.Select(e => (string?)e.Attribute("id")).Distinct().Count() != 7
        || media.Length != 4 || !hashes.SequenceEqual(expected.Order())
        || document.Descendants(wp + "inline").Count() != 4 || document.Descendants(wp + "anchor").Count() != 3
        || (string?)identities[1].Attribute("name") != "inline _x0041_ 🧮" || (string?)identities[1].Attribute("title") != "Tile title"
        || (string?)identities[1].Attribute("descr") != "Four colors\nsecond line"
        || (string?)drawing[1].Descendants(wp + "extent").Single().Attribute("cx") != "609600"
        || (string?)drawing[2].Descendants(a + "xfrm").Single().Attribute("flipH") != "1"
        || document.Descendants(a + "blip").Any(e => !rels.ContainsKey((string?)e.Attribute(r + "embed") ?? ""))
        || !document.Descendants(a + "hlinkClick").Any(e => (string?)rels[(string?)e.Attribute(r + "id") ?? ""].Attribute("Target") == "https://example.invalid/image#view")
        || document.Descendants(a + "hlinkClick").Count(e => (string?)rels[(string?)e.Attribute(r + "id") ?? ""].Attribute("Target") == "#Finish") != 2)
    { throw new InvalidDataException("Installed image payloads, native placements, metadata, mirrors or click targets differ."); }
}
Console.WriteLine($"ODT -> DOCX: four original PNG/JPEG parts, seven drawings and picture links verified; {imageOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var headingInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "headings.odt"));
using var headingOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(headingInput, headingOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!headingInput.CanRead || !headingOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Heading conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(headingOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using var part = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    using var definitions = (zip.GetEntry("word/numbering.xml") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(part);
    var paragraphs = document.Descendants(w + "p").ToArray();
    var levels = paragraphs.Select(p => int.TryParse((string?)p.Element(w + "pPr")?.Element(w + "outlineLvl")?.Attribute(w + "val"), out var level) && level != 9 ? level + 1 : 0).ToArray();
    int[] expected = [1,0,2,3,2,2,1,2,2,2,1,2,2,2,2,0,2,0,1,9,1];
    if (!levels.SequenceEqual(expected) || document.Descendants(w + "numPr").Count() != 15
        || paragraphs[0].Element(w + "pPr")?.Element(w + "keepNext")?.Attribute(w + "val")?.Value != "1"
        || paragraphs[13].Element(w + "pPr")?.Element(w + "keepNext")?.Attribute(w + "val")?.Value != "0"
        || paragraphs[17].Element(w + "pPr")?.Element(w + "outlineLvl")?.Attribute(w + "val")?.Value != "9"
        || (string?)document.Descendants(w + "hyperlink").Single().Attribute(w + "anchor") != "Top"
        || !XDocument.Load(definitions).Descendants(w + "startOverride").Any(e => (string?)e.Attribute(w + "val") == "7"))
    { throw new InvalidDataException("Installed heading levels, counters, keeps, assignment semantics or bookmarks differ."); }
}
Console.WriteLine($"ODT -> DOCX: 21 paragraphs, heading levels, restarts, repeated cells and assignment semantics verified; {headingOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var pageInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "pages.odt"));
using var pageOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(pageInput, pageOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!pageInput.CanRead || !pageOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Page conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(pageOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using var part = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
    var document = XDocument.Load(part);
    var sections = document.Descendants(w + "sectPr").ToArray();
    var paragraphs = document.Descendants(w + "p").ToArray();
    string? Value(XElement element, string child, string attribute) => (string?)element.Element(w + child)?.Attribute(w + attribute);
    if (paragraphs.Length != 13 || sections.Length != 9 || paragraphs[7].Descendants(w + "t").Any()
        || !sections.Select(s => Value(s, "type", "val")).SequenceEqual(new[] { "nextPage", "continuous", "continuous", "continuous", "continuous", "nextPage", "nextPage", "continuous", "continuous" })
        || (string?)paragraphs[11].Descendants(w + "br").Single().Attribute(w + "type") != "column"
        || Value(sections[0], "pgSz", "w") != "8640" || Value(sections[0], "pgMar", "left") != "720"
        || Value(sections[5], "pgSz", "w") != "12960" || Value(sections[5], "pgSz", "orient") != "landscape"
        || Value(sections[5], "pgNumType", "fmt") != "upperRoman" || Value(sections[5], "pgNumType", "start") != "7"
        || !sections[7].Descendants(w + "col").Select(c => (string?)c.Attribute(w + "w")).SequenceEqual(new[] { "2112", "4656" })
        || !sections[7].Descendants(w + "col").Select(c => (string?)c.Attribute(w + "space")).SequenceEqual(new[] { "432", "0" })
        || document.Descendants(w + "tc").Descendants(w + "sectPr").Any()
        || !document.Descendants(w + "hyperlink").Select(l => (string?)l.Attribute(w + "anchor")).SequenceEqual(new[] { "Columns", "Inner" }))
    { throw new InvalidDataException("Installed page geometry, columns, section starts, counters or region links differ."); }
}
Console.WriteLine($"ODT -> DOCX: page masters, nested columns, table boundary, counter restart and region links verified; {pageOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var headerInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "headers.odt"));
using var headerOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(headerInput, headerOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!headerInput.CanRead || !headerOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Header/footer conversion ownership/cleanup failed."); }
using (var zip = new ZipArchive(headerOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
    XDocument ReadPart(string name) { using var part = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); return XDocument.Load(part); }
    var document = ReadPart("word/document.xml"); var sections = document.Descendants(w + "sectPr").ToArray();
    var header = ReadPart("word/header1.xml"); var footer = ReadPart("word/footer4.xml");
    var relationships = ReadPart("word/_rels/header1.xml.rels").Root?.Elements().ToArray() ?? [];
    var id = (string?)header.Descendants(a + "blip").Single().Attribute(r + "embed");
    var imageTarget = (string?)relationships.Single(e => (string?)e.Attribute("Id") == id).Attribute("Target");
    using var image = (zip.GetEntry("word/" + imageTarget) ?? throw new InvalidDataException()).Open();
    var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image));
    var table = footer.Descendants(w + "tbl").Single(t => (string?)t.Element(w + "tblPr")?.Element(w + "tblCaption")?.Attribute(w + "val") == "Footer table");
    if (sections.Length != 7 || document.Descendants(w + "p").Count() != 7
        || zip.Entries.Count(e => e.FullName.StartsWith("word/header", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)) != 4
        || zip.Entries.Count(e => e.FullName.StartsWith("word/footer", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)) != 4
        || !sections[0].Elements(w + "headerReference").Select(e => (string?)e.Attribute(r + "id")).SequenceEqual(new[] { "s1", "s2", "s3" })
        || sections.Skip(1).Take(2).Any(s => s.Elements(w + "headerReference").Any() || s.Element(w + "titlePg") is not null)
        || sections[4].Elements(w + "headerReference").Any(h => (string?)h.Attribute(r + "id") != "header0")
        || (string?)sections[5].Element(w + "titlePg")?.Attribute(w + "val") != "1"
        || (string?)sections[6].Element(w + "titlePg")?.Attribute(w + "val") != "0"
        || !header.Descendants(w + "color").Any(c => (string?)c.Attribute(w + "val") == "000099")
        || header.Descendants(w + "numPr").Count() != 2 || header.Descendants(a + "xfrm").Any(t => t.Attribute("flipH") is not null)
        || !ReadPart("word/numbering.xml").Descendants(w + "lvlText").Any(t => (string?)t.Attribute(w + "val") == "%1)")
        || (string?)table.Element(w + "tblPr")?.Element(w + "tblW")?.Attribute(w + "w") != "4320"
        || (string?)table.Element(w + "tblGrid")?.Elements(w + "gridCol").Single().Attribute(w + "w") != "4320"
        || !footer.Descendants(w + "hyperlink").Select(h => (string?)h.Attribute(w + "anchor")).SequenceEqual(new[] { "Body", "Header" })
        || !relationships.Any(e => (string?)e.Attribute("Target") == "https://example.invalid/header")
        || ReadPart("word/_rels/document.xml.rels").Root?.Elements().Any(e => (string?)e.Attribute("Target") == "https://example.invalid/header") == true
        || hash != "6DCF668917BA5AD5DBA22D894FBC1BFF6AFD507787BF56907BDC96604F8BB880")
    { throw new InvalidDataException("Installed header/footer variants, scoped styles, native lists/tables/images or local relationships differ."); }
}
Console.WriteLine($"ODT -> DOCX: header/footer variants, master changes, clearing, scoped styles, list/table/image content and local relationships verified; {headerOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var noteInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "notes.odt"));
using var noteOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(noteInput, noteOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!noteInput.CanRead || !noteOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed note conversion ownership failed."); }
using (var zip = new ZipArchive(noteOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing note part.")).Open(); return XDocument.Load(stream); }
    var main = ReadPart("word/document.xml"); var foot = ReadPart("word/footnotes.xml"); var end = ReadPart("word/endnotes.xml");
    var references = main.Descendants(w + "footnoteReference").ToArray();
    var footnotes = foot.Descendants(w + "footnote").Where(n => n.Attribute(w + "type") is null).ToArray();
    var endnote = end.Descendants(w + "endnote").Single(n => n.Attribute(w + "type") is null);
    var settings = ReadPart("word/settings.xml");
    XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    var imageId = (string?)endnote.Descendants(a + "blip").Single().Attribute(r + "embed");
    var imageTarget = ReadPart("word/_rels/endnotes.xml.rels").Root?.Elements().Single(e => (string?)e.Attribute("Id") == imageId).Attribute("Target")?.Value ?? throw new InvalidDataException("Missing note image relationship.");
    var imagePart = Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/word/endnotes.xml"), imageTarget).AbsolutePath.TrimStart('/'));
    using var image = (zip.GetEntry(imagePart) ?? throw new InvalidDataException("Missing note picture.")).Open();
    var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image));
    if (references.Length != 3 || footnotes.Length != 3 || main.Descendants(w + "endnoteReference").Count() != 1
        || !references.Select(r => (string?)r.Attribute(w + "id")).SequenceEqual(footnotes.Select(n => (string?)n.Attribute(w + "id")))
        || (string?)references[1].Attribute(w + "customMarkFollows") != "1" || foot.Descendants(w + "footnoteRef").Count() != 2
        || !foot.Descendants(w + "t").Any(t => t.Value == "bold") || !foot.Descendants(w + "t").Any(t => t.Value.Contains("世界 🧮", StringComparison.Ordinal))
        || !endnote.Descendants(w + "t").Any(t => t.Value == "Endnote cell.") || (string?)endnote.Descendants(w + "gridCol").Single().Attribute(w + "w") != "4320"
        || !endnote.Descendants().Any(e => e.Name.LocalName == "blip") || hash != "6DCF668917BA5AD5DBA22D894FBC1BFF6AFD507787BF56907BDC96604F8BB880"
        || (string?)settings.Descendants(w + "footnotePr").Single().Element(w + "numStart")?.Attribute(w + "val") != "3"
        || (string?)settings.Descendants(w + "endnotePr").Single().Element(w + "numStart")?.Attribute(w + "val") != "2"
        || main.Descendants(w + "sectPr").Any(s => (string?)s.Element(w + "footnotePr")?.Element(w + "numRestart")?.Attribute(w + "val") != "continuous")
        || ReadPart("word/_rels/footnotes.xml.rels").Root?.Elements().Any(e => (string?)e.Attribute("Target") == "https://example.invalid/note") != true
        || ReadPart("word/_rels/document.xml.rels").Root?.Elements().Any(e => (string?)e.Attribute("Target") == "https://example.invalid/note") == true)
    { throw new InvalidDataException("Installed native note references, marks, numbering, bodies, table, picture or relationships differ."); }
}
Console.WriteLine($"ODT -> DOCX: native footnotes/endnotes, custom marks, continued numbering, rich/list/table/image bodies and local relationships verified; {noteOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var fieldInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fields.odt"));
using var fieldOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(fieldInput, fieldOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!fieldInput.CanRead || !fieldOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed field conversion ownership failed."); }
using (var zip = new ZipArchive(fieldOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing field part.")).Open(); return XDocument.Load(stream); }
    var main = ReadPart("word/document.xml"); var codes = main.Descendants(w + "instrText").Select(c => c.Value.Trim()).ToArray();
    var relationships = ReadPart("word/_rels/document.xml.rels").Root?.Elements().ToDictionary(e => (string?)e.Attribute("Id") ?? "") ?? throw new InvalidDataException("Missing field relationships.");
    XDocument Story(string kind)
    {
        var id = (string?)main.Descendants(w + (kind + "Reference")).First(e => (string?)e.Attribute(w + "type") == "default").Attribute(r + "id") ?? throw new InvalidDataException();
        var target = (string?)relationships[id].Attribute("Target") ?? throw new InvalidDataException();
        return ReadPart(Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/word/document.xml"), target).AbsolutePath.TrimStart('/')));
    }
    var noteCode = codes.Single(c => c.StartsWith("NOTEREF ", StringComparison.Ordinal)); var anchor = noteCode.Split(' ')[1];
    var start = main.Descendants(w + "bookmarkStart").Single(b => (string?)b.Attribute(w + "name") == anchor); var bookmarkId = (string?)start.Attribute(w + "id");
    var nodes = main.Descendants().SkipWhile(e => e != start).Skip(1).TakeWhile(e => e.Name != w + "bookmarkEnd" || (string?)e.Attribute(w + "id") != bookmarkId);
    var allCodes = zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).Sum(e => ReadPart(e.FullName).Descendants(w + "instrText").Count());
    if (codes.Length != 10 || allCodes != 15 || !codes.Contains("PAGE \\* ROMAN \\* MERGEFORMAT")
        || codes.Count(c => c.StartsWith("PAGEREF ", StringComparison.Ordinal)) != 3 || !codes.Any(c => c.Contains(" \\p ", StringComparison.Ordinal))
        || !main.Descendants(w + "t").Any(t => t.Value == "LOCK") || main.Descendants(w + "fldChar").Count(e => (string?)e.Attribute(w + "fldLock") == "1") != 1
        || !nodes.Any(e => e.Name == w + "footnoteReference") || Story("header").Descendants(w + "instrText").Count() != 2
        || Story("footer").Descendants(w + "instrText").Count() != 1 || ReadPart("word/footnotes.xml").Descendants(w + "instrText").Count() != 2)
    { throw new InvalidDataException("Installed field instructions, cached/locked values, note targets or header/footer/note fields differ."); }
}
Console.WriteLine($"ODT -> DOCX: live/locked page and total-page fields, forward bookmark/note references and header/footer/note field content verified; {fieldOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var temporalInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "temporal.odt"));
using var temporalOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(temporalInput, temporalOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!temporalInput.CanRead || !temporalOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed temporal conversion ownership failed."); }
using (var zip = new ZipArchive(temporalOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing temporal part.")).Open(); return XDocument.Load(stream); }
    var main = ReadPart("word/document.xml"); var codes = main.Descendants(w + "instrText").Select(c => c.Value.Trim()).ToArray();
    var parts = zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(e => ReadPart(e.FullName)).ToArray();
    var french = main.Descendants(w + "instrText").ElementAt(1).Parent?.Element(w + "rPr");
    if (codes.Length != 7 || parts.Sum(p => p.Descendants(w + "instrText").Count()) != 11
        || codes[0] != "DATE \\@ \"yyyy'-'MM'-'dd\" \\* MERGEFORMAT"
        || codes[2] != "TIME \\@ \"HH':'mm':'ss\" \\* MERGEFORMAT"
        || codes[3] != "TIME \\@ \"hh':'mm':'ss' 'AM/PM\" \\* MERGEFORMAT"
        || !main.Descendants(w + "t").Any(t => t.Value == "Year \"2012\" \\ 03/04")
        || (string?)french?.Element(w + "lang")?.Attribute(w + "val") != "fr-FR"
        || (string?)french?.Element(w + "color")?.Attribute(w + "val") != "2244AA"
        || parts.Sum(p => p.Descendants(w + "fldChar").Count(e => (string?)e.Attribute(w + "fldLock") == "1")) != 9
        || ReadPart("word/header1.xml").Descendants(w + "instrText").Single().Value.Trim() != "DATE \\@ \"dd'/'MM'/'yyyy\" \\* MERGEFORMAT"
        || ReadPart("word/footnotes.xml").Descendants(w + "instrText").Count() != 2)
    { throw new InvalidDataException("Installed temporal pictures, cache, language, color, locking or story scope differ."); }
}
Console.WriteLine($"ODT -> DOCX: live/locked DATE/TIME fields, scoped date/time pictures, locale/color and header/footer/note composition verified; {temporalOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var metadataInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "metadata.odt"));
using var metadataOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(metadataInput, metadataOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!metadataInput.CanRead || !metadataOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed metadata conversion ownership failed."); }
using (var zip = new ZipArchive(metadataOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XNamespace dc = "http://purl.org/dc/elements/1.1/"; XNamespace cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    XNamespace vt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing metadata part.")).Open(); return XDocument.Load(stream); }
    var core = ReadPart("docProps/core.xml"); var properties = ReadPart("docProps/custom.xml").Root?.Elements().ToDictionary(p => (string?)p.Attribute("name") ?? "") ?? throw new InvalidDataException();
    var parts = zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(e => ReadPart(e.FullName)).ToArray();
    var instructions = parts.SelectMany(p => p.Descendants(w + "instrText")).Select(c => c.Value.Trim()).ToArray();
    if (core.Root?.Element(dc + "title")?.Value != "Governed  metadata 世界 🧮" || core.Root?.Element(dc + "creator")?.Value != "Alice Initial"
        || core.Root?.Element(cp + "lastModifiedBy")?.Value != "Bob Last" || core.Root?.Element(cp + "keywords")?.Value != "alpha; beta"
        || properties.Count != 5 || properties["Client \" West \\ 🧮"].Element(vt + "lpwstr")?.Value != "Acme _x0041_ 世界"
        || properties["Approved"].Element(vt + "bool")?.Value != "true" || properties["Amount"].Element(vt + "r8")?.Value != "3.14159"
        || properties["Deadline"].Element(vt + "filetime")?.Value != "2008-09-10T11:12:13Z" || properties["ODF Printed By"].Value != "Carol Print"
        || instructions.Length != 23 || instructions.Count(c => c.StartsWith("DOCPROPERTY ", StringComparison.Ordinal)) != 7
        || instructions.Count(c => c.StartsWith("CREATEDATE ", StringComparison.Ordinal)) != 3 || instructions.Count(c => c.StartsWith("SAVEDATE ", StringComparison.Ordinal)) != 2
        || parts.Sum(p => p.Descendants(w + "fldChar").Count(f => (string?)f.Attribute(w + "fldLock") == "1")) != 7)
    { throw new InvalidDataException("Installed core/custom property values, types or metadata field bindings differ."); }
}
Console.WriteLine($"ODT -> DOCX: native core/application/custom properties, distinct authors, typed values and bound metadata fields across stories verified; {metadataOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var variableInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "variables.odt"));
using var variableOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(variableInput, variableOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!variableInput.CanRead || !variableOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed variable conversion ownership failed."); }
using (var zip = new ZipArchive(variableOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing variable part.")).Open(); return XDocument.Load(stream); }
    var main = ReadPart("word/document.xml"); var codes = main.Descendants(w + "instrText").Select(c => c.Value.Trim()).ToArray();
    var parts = zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(e => ReadPart(e.FullName)).ToArray();
    var all = parts.SelectMany(p => p.Descendants(w + "instrText")).Select(c => c.Value.Trim()).ToArray();
    var setters = codes.Where(c => c.StartsWith("SET ", StringComparison.Ordinal)).Select(c => c.Split(' ')[1]).ToArray();
    var value = ReadPart("word/settings.xml").Descendants(w + "docVar").Single();
    var bookmark = main.Descendants(w + "bookmarkStart").Single(); var target = (string?)bookmark.Attribute(w + "name");
    if (codes.Length != 20 || all.Length != 25 || setters.Length != 3 || setters.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3
        || codes[0] != "SET " + setters[0] + " \"Red\"" || codes[1] != "REF " + setters[0] + " \\* MERGEFORMAT" || codes[2] != codes[1]
        || codes[4] != "REF " + setters[1] + " \\* MERGEFORMAT" || all.Count(c => c.StartsWith("DOCVARIABLE ", StringComparison.Ordinal)) != 7
        || all.Count(c => c.StartsWith("SEQ ", StringComparison.Ordinal)) != 5 || !codes.Contains("SEQ Figure \\c \\* Arabic \\* MERGEFORMAT")
        || !codes.Contains("SEQ Figure \\r 7 \\* ROMAN \\* MERGEFORMAT") || !codes.Contains("PAGEREF " + target + " \\* MERGEFORMAT")
        || (string?)value.Attribute(w + "name") != "User" || (string?)value.Attribute(w + "val") != "Global  世界 🧮"
        || !main.Descendants(w + "r").Any(r => r.Element(w + "t")?.Value == "Blue" && (string?)r.Element(w + "rPr")?.Element(w + "vanish")?.Attribute(w + "val") == "1")
        || ReadPart("word/footnotes.xml").Descendants(w + "instrText").Count() != 2 || ReadPart("word/header1.xml").Descendants(w + "instrText").Count() != 2)
    { throw new InvalidDataException("Installed assignment identities, static settings, sequence operations, hidden caches or story bindings differ."); }
}
Console.WriteLine($"ODT -> DOCX: distinct SET/REF assignments, DOCVARIABLE settings, native sequences and forward references across stories verified; {variableOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var printInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "print.ods"));
using var printOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(printInput, printOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!printInput.CanRead || !printOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed print conversion ownership failed."); }
using (var zip = new ZipArchive(printOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument ReadPart(string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing print part.")).Open(); return XDocument.Load(stream); }
    var wide = ReadPart("xl/worksheets/sheet1.xml"); var narrow = ReadPart("xl/worksheets/sheet2.xml");
    var first = wide.Root?.Element(s + "pageSetup"); var second = narrow.Root?.Element(s + "pageSetup");
    var names = ReadPart("xl/workbook.xml").Descendants(s + "definedName").ToArray();
    var areas = names.Where(n => (string?)n.Attribute("name") == "_xlnm.Print_Area").ToArray();
    if ((string?)first?.Attribute("paperSize") != "1" || (string?)first?.Attribute("orientation") != "landscape" || (string?)first?.Attribute("scale") != "85"
        || (string?)first?.Attribute("firstPageNumber") != "3" || (string?)first?.Attribute("pageOrder") != "overThenDown"
        || (string?)second?.Attribute("paperSize") != "9" || (string?)second?.Attribute("fitToWidth") != "1" || (string?)second?.Attribute("fitToHeight") != "0"
        || (string?)second?.Attribute("useFirstPageNumber") != "0"
        || (double?)wide.Root?.Element(s + "pageMargins")?.Attribute("left") != .6 || (double?)narrow.Root?.Element(s + "pageMargins")?.Attribute("left") != .25
        || (string?)wide.Descendants(s + "pageSetUpPr").Single().Attribute("fitToPage") != "0" || (string?)narrow.Descendants(s + "pageSetUpPr").Single().Attribute("fitToPage") != "1"
        || areas.Length != 2 || areas.Single(a => (string?)a.Attribute("localSheetId") == "0").Value != "'Print O''Brien 🧮'!$A$1:$C$6,'Print O''Brien 🧮'!$E$1:$E$2"
        || areas.Single(a => (string?)a.Attribute("localSheetId") == "1").Value != "'Inputs, Notes'!$A$1:$D$4"
        || names.Single(n => (string?)n.Attribute("name") == "_xlnm.Print_Titles").Value != "'Print O''Brien 🧮'!$1:$1"
        || wide.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "F1").Descendants(s + "t").Single().Value != "outside _x005F_x0041_")
    { throw new InvalidDataException("Installed print geometry, scaling, inherited styles, scoped areas/titles or nonprinted cell data differ."); }
}
Console.WriteLine($"ODS -> XLSX: native paper geometry, print options, scaling, inherited master pages and scoped print areas/titles verified; {printOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var viewInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "views.ods"));
using var viewOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(viewInput, viewOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!viewInput.CanRead || !viewOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed view conversion ownership failed."); }
using (var zip = new ZipArchive(viewOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument ReadPart(string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing view part.")).Open(); return XDocument.Load(stream); }
    var workbook = ReadPart("xl/workbook.xml"); var windows = workbook.Descendants(s + "workbookView").ToArray();
    var both = ReadPart("xl/worksheets/sheet1.xml"); var scrolled = ReadPart("xl/worksheets/sheet4.xml");
    var first = both.Descendants(s + "sheetView").First(); var second = both.Descendants(s + "sheetView").Last(); var pane = first.Element(s + "pane");
    var offset = scrolled.Descendants(s + "sheetView").First(); var offsetPane = offset.Element(s + "pane");
    if (windows.Length != 2 || (string?)windows[0].Attribute("activeTab") != "1" || (string?)windows[1].Attribute("activeTab") != "0"
        || (string?)windows[0].Attribute("showSheetTabs") != "0" || both.Descendants(s + "sheetView").Count() != 2
        || (string?)first.Attribute("showGridLines") != "0" || (string?)second.Attribute("showGridLines") != "1"
        || (string?)first.Attribute("showZeros") != "1" || (string?)first.Attribute("zoomScale") != "150"
        || (string?)second.Attribute("view") != "pageBreakPreview" || (string?)second.Attribute("zoomScale") != "80"
        || (string?)pane?.Attribute("xSplit") != "2" || (string?)pane?.Attribute("ySplit") != "3" || (string?)pane?.Attribute("topLeftCell") != "F8"
        || (string?)pane?.Attribute("state") != "frozen" || (string?)pane?.Attribute("activePane") != "bottomRight"
        || (string?)first.Elements(s + "selection").Last().Attribute("activeCell") != "I10"
        || (string?)offset.Attribute("topLeftCell") != "B3" || (string?)offsetPane?.Attribute("xSplit") != "3" || (string?)offsetPane?.Attribute("ySplit") != "3"
        || both.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B2").Element(s + "v")?.Value != "0"
        || both.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "A2").Descendants(s + "t").Single().Value != "literal _x005F_x0041_")
    { throw new InvalidDataException("Installed view graph, frozen boundaries, scrolling, zoom, flags or retained data differ."); }
}
Console.WriteLine($"ODS -> XLSX: two workbook views, four worksheet bindings, native frozen panes, scroll/cursor state, zoom and display flags verified; {viewOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var printHeaderInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "print-headers.ods"));
using var printHeaderOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(printHeaderInput, printHeaderOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!printHeaderInput.CanRead || !printHeaderOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed print story ownership failed."); }
using (var zip = new ZipArchive(printHeaderOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument ReadPart(string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing print story part.")).Open(); return XDocument.Load(stream); }
    var main = ReadPart("xl/worksheets/sheet1.xml"); var shared = ReadPart("xl/worksheets/sheet2.xml");
    var stories = main.Root?.Element(s + "headerFooter"); var header = stories?.Element(s + "oddHeader")?.Value ?? "";
    if ((string?)stories?.Attribute("differentFirst") != "1" || (string?)stories?.Attribute("differentOddEven") != "1"
        || (string?)stories?.Attribute("scaleWithDoc") != "1" || (string?)stories?.Attribute("alignWithMargins") != "1"
        || !header.Contains("Left && &\"Arial,Bold\"&12&K123456&Urich", StringComparison.Ordinal)
        || !header.Contains("Sheet &A\nliteral _x005F_x0041_ 🧮", StringComparison.Ordinal) || !header.EndsWith("Page &P / &N", StringComparison.Ordinal)
        || stories?.Element(s + "firstHeader")?.Value != "&C&\"Arial,Regular\"&10&K000000First header"
        || stories?.Element(s + "evenFooter")?.Value != "&C&\"Arial,Regular\"&10&K000000Even footer"
        || (double?)main.Root?.Element(s + "pageMargins")?.Attribute("top") != 1.1
        || (double?)main.Root?.Element(s + "pageMargins")?.Attribute("footer") != .5
        || shared.Descendants(s + "firstFooter").Single().Value != "&C&\"Arial,Regular\"&10&K000000Shared footer"
        || main.Descendants(s + "c").Count() != 150 || shared.Descendants(s + "t").Single().Value != "second sheet")
    { throw new InvalidDataException("Installed print story regions, fields, variants, rich text, geometry or retained cells differ."); }
}
Console.WriteLine($"ODS -> XLSX: native printed header/footer regions, rich spans, live fields, first/even/shared variants and fixed geometry verified; {printHeaderOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var pictureInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "pictures.ods"));
using var pictureOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(pictureInput, pictureOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!pictureInput.CanRead || !pictureOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed picture conversion ownership failed."); }
using (var zip = new ZipArchive(pictureOutput, ZipArchiveMode.Read, true))
{
    XNamespace x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument ReadPart(string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing picture part.")).Open(); return XDocument.Load(stream); }
    var first = ReadPart("xl/drawings/drawing1.xml"); var second = ReadPart("xl/drawings/drawing2.xml"); var anchors = first.Root?.Elements().ToArray() ?? [];
    var media = zip.Entries.Where(e => e.FullName.StartsWith("xl/media/", StringComparison.Ordinal)).Select(e =>
    { using var stream = e.Open(); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)); }).OrderBy(v => v, StringComparer.Ordinal).ToArray();
    if (anchors.Length != 7 || second.Descendants(x + "pic").Count() != 1 || anchors.Count(e => e.Name == x + "oneCellAnchor") != 5
        || anchors.Count(e => e.Name == x + "twoCellAnchor") != 1 || anchors.Count(e => e.Name == x + "absoluteAnchor") != 1
        || (string?)second.Descendants(a + "xfrm").Single().Attribute("flipH") != "1"
        || first.Descendants(x + "cNvPr").Count(e => (string?)e.Attribute("name") == "Repeated") != 4
        || first.Descendants(x + "cNvPr").Any(e => (string?)e.Attribute("descr") != "Original pixels; literal _x0041_ 🧮")
        || ReadPart("xl/worksheets/sheet1.xml").Descendants(s + "c").Count() != 32
        || ReadPart("xl/worksheets/sheet2.xml").Descendants(s + "t").Single().Value != "mirror"
        || !media.SequenceEqual(new[] { "6DCF668917BA5AD5DBA22D894FBC1BFF6AFD507787BF56907BDC96604F8BB880", "51EACEE0AEA2BAFAF450252185FD8AB643B0E201A0BDBC61AAFC7F340E8D7106", "77A97F390F71C48A268EB98C6DDF8430FF2DE4DD5E8F168547B86BED5A8A153D" }.OrderBy(v => v, StringComparer.Ordinal)))
    { throw new InvalidDataException("Installed original media, anchors, repeated placements, mirrors, metadata or retained cell data differ."); }
}
Console.WriteLine($"ODS -> XLSX: original PNG/JPEG payloads, eight native absolute/cell/resizing picture placements, repetitions and mirrors verified; {pictureOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var commentInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "comments.ods"));
using var commentOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(commentInput, commentOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!commentInput.CanRead || !commentOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed comment conversion ownership failed."); }
using (var zip = new ZipArchive(commentOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XNamespace x = "urn:schemas-microsoft-com:office:excel";
    XNamespace v = "urn:schemas-microsoft-com:vml";
    XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
    XDocument ReadPart(string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing note part.")).Open(); return XDocument.Load(stream); }
    var notes = ReadPart("xl/comments1.xml"); var shapes = ReadPart("xl/drawings/notes1.vml");
    var sheet = ReadPart("xl/worksheets/sheet1.xml"); var links = ReadPart("xl/worksheets/_rels/sheet1.xml.rels");
    var first = notes.Descendants(s + "comment").First();
    if (notes.Descendants(s + "comment").Count() != 9 || ReadPart("xl/comments2.xml").Descendants(s + "comment").Count() != 1
        || !notes.Descendants(s + "comment").Select(e => (string?)e.Attribute("ref")).SequenceEqual(new[] { "A1", "B1", "C1", "A2", "A3", "B3", "A4", "B4", "A5" })
        || notes.Descendants(s + "author").First().Value != "Ada _x005F_x0041_ 🧮"
        || string.Concat(first.Descendants(s + "t").Select(t => t.Value)) != "First bold  line\tend\nSecond _x005F_x0041_ 🧮"
        || !first.Descendants(s + "b").Any(e => (string?)e.Attribute("val") == "1")
        || shapes.Descendants(v + "shape").Count() != 9 || shapes.Descendants(x + "Visible").Count() != 2
        || !((string?)shapes.Descendants(v + "shape").First().Attribute("style") ?? "").Contains("width:144pt", StringComparison.Ordinal)
        || links.Root?.Elements(p + "Relationship").Any(e => (string?)e.Attribute("Id") == "rIdNotes" && (string?)e.Attribute("Target") == "../drawings/notes1.vml") != true
        || sheet.Descendants(s + "c").Count() != 4 || sheet.Descendants(s + "f").Single().Value != "1+2"
        || sheet.Descendants(s + "hyperlink").Count() != 1)
    { throw new InvalidDataException("Installed note text, authors, rich runs, geometry, visibility, cell bindings or cell data differ."); }
}
Console.WriteLine($"ODS -> XLSX: ten native cell notes, original authors, rich text, empty/repeated placements, fixed geometry and visibility verified; {commentOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var validationInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "validation.ods"));
using var validationOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(validationInput, validationOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!validationInput.CanRead || !validationOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed validation conversion ownership failed."); }
using (var zip = new ZipArchive(validationOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing validation worksheet.")).Open(); return XDocument.Load(stream); }
    var sheet = ReadPart("xl/worksheets/sheet1.xml");
    var rules = sheet.Descendants(s + "dataValidation").ToDictionary(e => (string?)e.Attribute("sqref") ?? "");
    var quantity = rules["A1"]; var rate = rules["B1"]; var code = rules["C1"]; var hint = rules["D1"];
    if (rules.Count != 6 || !rules.ContainsKey("A2:B4") || !rules.ContainsKey("C6")
        || (string?)quantity.Attribute("type") != "whole" || quantity.Element(s + "formula1")?.Value != "1" || quantity.Element(s + "formula2")?.Value != "10"
        || (string?)quantity.Attribute("allowBlank") != "0" || (string?)quantity.Attribute("showErrorMessage") != "1"
        || (string?)quantity.Attribute("promptTitle") != "Quantity _x005F_x0041_"
        || (string?)quantity.Attribute("prompt") != "Enter 1 through 10._x000A_Whole numbers only."
        || (string?)rate.Attribute("type") != "decimal" || rate.Element(s + "formula1")?.Value != "-1.25" || (string?)rate.Attribute("errorStyle") != "warning"
        || (string?)code.Attribute("type") != "textLength" || (string?)code.Attribute("operator") != "notBetween" || (string?)code.Attribute("errorStyle") != "information"
        || (string?)hint.Attribute("type") != "none" || (string?)hint.Attribute("showInputMessage") != "1" || (string?)hint.Attribute("showErrorMessage") != "0"
        || (string?)ReadPart("xl/worksheets/sheet2.xml").Descendants(s + "dataValidation").Single().Attribute("sqref") != "A1:B2"
        || sheet.Descendants(s + "c").Count() != 3 || sheet.Descendants(s + "v").First().Value != "99")
    { throw new InvalidDataException("Installed validation kinds, literal bounds, messages, actions, bindings or existing values differ."); }
}
Console.WriteLine($"ODS -> XLSX: literal whole/decimal/text-length validation, messages, native actions and repeated blank-cell ranges verified; {validationOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var filterInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "filters.ods"));
using var filterOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(filterInput, filterOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!filterInput.CanRead || !filterOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed filter conversion ownership failed."); }
using (var zip = new ZipArchive(filterOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing filtered worksheet.")).Open(); return XDocument.Load(stream); }
    var sheet = ReadPart("xl/worksheets/sheet1.xml"); var filter = sheet.Descendants(s + "autoFilter").Single();
    var fields = filter.Elements(s + "filterColumn").ToArray(); var quiet = ReadPart("xl/worksheets/sheet2.xml");
    if ((string?)filter.Attribute("ref") != "A1:D8" || (string?)sheet.Root?.Element(s + "sheetPr")?.Attribute("filterMode") != "1"
        || fields.Length != 4 || !fields[0].Descendants(s + "filter").Select(e => (string?)e.Attribute("val")).SequenceEqual(new[] { "Blue", "Red" })
        || (string?)fields[1].Element(s + "customFilters")?.Attribute("and") != "1"
        || !fields[1].Descendants(s + "customFilter").Select(e => (string?)e.Attribute("val")).SequenceEqual(new[] { "10", "30" })
        || (string?)fields[2].Descendants(s + "customFilter").Single().Attribute("val") != "*~~~*~?*"
        || (string?)fields[3].Descendants(s + "customFilter").Single().Attribute("operator") != "notEqual"
        || !sheet.Descendants(s + "row").Where(e => (string?)e.Attribute("hidden") == "1").Select(e => (string?)e.Attribute("r")).SequenceEqual(new[] { "3", "6", "7", "8" })
        || sheet.Descendants(s + "c").Single(e => (string?)e.Attribute("r") == "B4").Element(s + "v")?.Value != "35"
        || (string?)quiet.Descendants(s + "autoFilter").Single().Attribute("ref") != "B3:C6"
        || quiet.Descendants(s + "filterColumn").Any(e => (string?)e.Attribute("hiddenButton") != "1")
        || quiet.Descendants(s + "f").Single().Value != "1-3"
        || ReadPart("xl/worksheets/sheet3.xml").Descendants(s + "filterColumn").Any()
        || ReadPart("xl/workbook.xml").Descendants(s + "definedName").Count() != 3)
    { throw new InvalidDataException("Installed filter criteria, field offsets, wildcard literals, controls, names, cached values or saved visibility differ."); }
}
Console.WriteLine($"ODS -> XLSX: native AutoFilter criteria, field offsets, controls, database range names and original saved visibility verified; {filterOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var cascadeInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "table-cascade.odt"));
using var cascadeOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(cascadeInput, cascadeOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!cascadeInput.CanRead || !cascadeOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed table-property conversion ownership failed."); }
using (var zip = new ZipArchive(cascadeOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using var part = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open(); var doc = XDocument.Load(part); var cells = doc.Descendants(w + "tc").ToArray();
    if (cells.Length != 3 || !cells.Select(c => string.Concat(c.Descendants(w + "t").Select(t => t.Value))).SequenceEqual(new[] { "Absent β _x0041_", "Row", "Reset" })) { throw new InvalidDataException("Installed table-property fixture text differs."); }
    for (var index = 0; index < cells.Length; index++)
    {
        var font = cells[index].Descendants(w + "r").First(r => r.Element(w + "t") is not null).Element(w + "rPr"); var properties = cells[index].Element(w + "tcPr");
        if ((string?)font?.Element(w + "b")?.Attribute(w + "val") != (index == 2 ? "0" : "1") || (string?)font?.Element(w + "i")?.Attribute(w + "val") != "1"
            || (string?)font?.Element(w + "sz")?.Attribute(w + "val") != "26" || (string?)font?.Element(w + "color")?.Attribute(w + "val") != (index == 2 ? "000000" : "1234AB")
            || (string?)properties?.Element(w + "tcBorders")?.Element(w + "left")?.Attribute(w + "color") != "123456"
            || (string?)properties?.Element(w + "shd")?.Attribute(w + "fill") != (index == 2 ? "auto" : "CCFFFF"))
        { throw new InvalidDataException("Installed table-cell inherited properties or explicit resets differ."); }
    }
}
Console.WriteLine($"ODT -> DOCX: per-property cell/row/column inheritance, empty declarations, explicit resets and source text verified; {cascadeOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var indexInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "indexes.odt"));
using var indexOutput = new MemoryStream();
await TextDocumentConverter.ConvertAsync(indexInput, indexOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!indexInput.CanRead || !indexOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed index conversion ownership failed."); }
using (var zip = new ZipArchive(indexOutput, ZipArchiveMode.Read, true))
{
    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using var stream = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Missing index document.")).Open(); var document = XDocument.Load(stream);
    var instructions = document.Descendants(w + "instrText").Select(e => e.Value.Trim()).ToArray();
    var beginnings = document.Descendants(w + "fldChar").Where(e => (string?)e.Attribute(w + "fldCharType") == "begin").ToArray();
    var paragraphs = document.Descendants(w + "p").Select(p => string.Concat(p.Descendants().Where(e => e.Name == w + "t" || e.Name == w + "tab").Select(e => e.Name == w + "tab" ? "\t" : e.Value))).ToArray();
    if (!instructions.SequenceEqual(new[] { "TOC \\o \"1-2\" \\u \\h", "TOC \\o \"1-1\" \\u \\h" })
        || beginnings.Length != 2 || beginnings.Any(e => (string?)e.Attribute(w + "dirty") != "0" || (string?)e.Attribute(w + "fldLock") is "1" or "true")
        || document.Descendants(w + "fldChar").Count(e => (string?)e.Attribute(w + "fldCharType") == "end") != 2
        || !paragraphs.SequenceEqual(new[] { "Before indexes.", "Saved contents 🧮", "Cached introduction\t17", "Cached details\tIV", "Actual introduction 🧮", "Actual details", "Beyond the first index", "Between indexes.", "Stale recap\t39", "After indexes." })
        || (string?)document.Descendants(w + "hyperlink").Single().Attribute(w + "anchor") != "Intro")
    { throw new InvalidDataException("Installed TOC generation instructions, stale saved contents, links or cache-update policy differ."); }
}
Console.WriteLine($"ODT -> DOCX: native heading-based TOCs, named ranges, stale multi-paragraph caches and destinations verified; {indexOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var conditionalInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "conditional.ods"));
using var conditionalOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(conditionalInput, conditionalOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!conditionalInput.CanRead || !conditionalOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed conditional-style conversion ownership failed."); }
using (var zip = new ZipArchive(conditionalOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing conditional part.")).Open(); return XDocument.Load(stream); }
    var first = Read("xl/worksheets/sheet1.xml"); var second = Read("xl/worksheets/sheet2.xml"); var styles = Read("xl/styles.xml");
    var rules = first.Descendants(s + "conditionalFormatting").First().Elements(s + "cfRule").ToArray();
    var formats = styles.Descendants(s + "dxf").ToArray(); var cells = first.Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
    var format = formats[(int?)rules[0].Attribute("dxfId") ?? throw new InvalidDataException("Missing conditional format binding.")];
    if (rules.Length != 4 || first.Descendants(s + "conditionalFormatting").Count() != 3 || second.Descendants(s + "conditionalFormatting").Count() != 6 || formats.Length != 4
        || rules[0].Element(s + "formula")?.Value != "+10.000000000000000001" || (string?)rules[0].Attribute("operator") != "greaterThan"
        || rules.Any(n => (string?)n.Attribute("stopIfTrue") != "1")
        || (string?)format.Element(s + "numFmt")?.Attribute("formatCode") != "0.00" || (string?)format.Descendants(s + "strike").Single().Attribute("val") != "1"
        || (string?)format.Descendants(s + "fgColor").Single().Attribute("rgb") != "FFCCFFCC"
        || cells["D2"].Element(s + "f")?.Value != "3+4" || cells["D2"].Element(s + "v")?.Value != "7"
        || !second.Descendants(s + "conditionalFormatting").Any(n => (string?)n.Attribute("sqref") == "A2" && n.Element(s + "cfRule")?.Element(s + "formula")?.Value == "TRUE")
        || !second.Descendants(s + "conditionalFormatting").Any(n => (string?)n.Attribute("sqref") == "A1:A1048576"))
    { throw new InvalidDataException("The installed package failed native conditional rules, exact operands, target formatting, defaults or original cell caches."); }
}
Console.WriteLine($"ODS -> XLSX: ordered native conditional rules, differential formatting, exact bounds, blank/default bindings and original data verified; {conditionalOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var listValidationInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "list-validation.ods"));
using var listValidationOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(listValidationInput, listValidationOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!listValidationInput.CanRead || !listValidationOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed list-validation ownership failed."); }
using (var zip = new ZipArchive(listValidationOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing native list part.")).Open(); return XDocument.Load(stream); }
    var book = Read("xl/workbook.xml"); var relationships = Read("xl/_rels/workbook.xml.rels");
    var sheets = book.Descendants(s + "sheet").ToArray(); var names = book.Descendants(s + "definedName").ToArray();
    if (sheets.Length != 4 || !sheets.Take(3).Select(n => (string?)n.Attribute("name")).SequenceEqual(new[] { "Entry", "_OdsOoxValidation", "_odsooxvalidation2" })
        || sheets.Any(n => string.Equals((string?)n.Attribute("name"), "_OdsOoxValidation3", StringComparison.OrdinalIgnoreCase))
        || names.Any(n => string.Equals((string?)n.Attribute("name"), "_OdsOoxList3", StringComparison.OrdinalIgnoreCase))
        || names.Single(n => (string?)n.Attribute("name") == "_OdsOoxList1").Value != "7"
        || names.Single(n => (string?)n.Attribute("name") == "_odsooxList2" && (string?)n.Attribute("localSheetId") == "0").Value != "8")
    { throw new InvalidDataException("Installed list sources changed original sheet/name identities or captured missing targets."); }
    XDocument Sheet(XElement node)
    {
        var link = relationships.Root?.Elements().Single(n => (string?)n.Attribute("Id") == (string?)node.Attribute(r + "id")) ?? throw new InvalidDataException("Missing native worksheet binding.");
        var target = new Uri(new Uri("https://package.invalid/xl/workbook.xml"), (string?)link.Attribute("Target") ?? "");
        return Read(Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')));
    }
    string Text(XElement cell) => System.Text.RegularExpressions.Regex.Replace(string.Concat(cell.Descendants(s + "t").Select(n => n.Value)), "_x([0-9A-Fa-f]{4})_",
        m => ((char)int.Parse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)).ToString());
    var entry = Sheet(sheets[0]); var cells = entry.Descendants(s + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "");
    var rules = entry.Descendants(s + "dataValidation").ToArray();
    XElement Rule(string area) => rules.Single(n => (string?)n.Attribute("sqref") == area);
    string[] Entries(XElement rule)
    {
        var definition = names.Single(n => (string?)n.Attribute("name") == rule.Element(s + "formula1")?.Value && n.Attribute("localSheetId") is null);
        var bang = definition.Value.LastIndexOf('!'); var sheetName = definition.Value[..bang].Trim('\'').Replace("''", "'", StringComparison.Ordinal);
        var source = sheets.Single(n => (string?)n.Attribute("name") == sheetName);
        if ((string?)source.Attribute("state") != "veryHidden") { throw new InvalidDataException("A native list source is visible."); }
        var range = definition.Value[(bang + 1)..].Split(':');
        if (!range.All(n => n.StartsWith("$A$", StringComparison.Ordinal))) { throw new InvalidDataException("A native list source is not an absolute column slice."); }
        var first = int.Parse(range[0].AsSpan(3), System.Globalization.CultureInfo.InvariantCulture); var last = int.Parse(range[^1].AsSpan(3), System.Globalization.CultureInfo.InvariantCulture);
        var stored = Sheet(source).Descendants(s + "c").ToDictionary(n => (string?)n.Attribute("r") ?? ""); var values = new List<string>();
        for (var row = first; row <= last; row++)
        {
            var cell = stored["A" + row.ToString(System.Globalization.CultureInfo.InvariantCulture)];
            if ((string?)cell.Attribute("t") != "inlineStr" || cell.Element(s + "f") is not null) { throw new InvalidDataException("A literal choice became a formula or non-string value."); }
            values.Add(Text(cell));
        }
        return values.ToArray();
    }
    var punctuation = new[] { "comma, value", "semi;colon", "say \"yes\"", "repeat", "repeat", "", "=1+1", "世界 🧮 _x0041_", " tail " };
    if (!Entries(Rule("A2")).SequenceEqual(punctuation) || !Entries(Rule("A3:B5")).SequenceEqual(punctuation)
        || !Entries(Rule("B2")).SequenceEqual(new[] { "b", "a" }) || !Entries(Rule("C2")).SequenceEqual(new[] { "long-" + new string('x', 300), "tail" })
        || !Entries(Rule("D2")).SequenceEqual(new[] { "" }) || (string?)Rule("B2").Attribute("showDropDown") != "1"
        || (string?)Rule("A2").Attribute("showDropDown") != "0" || (string?)Rule("E2").Attribute("type") != "whole"
        || cells["E2"].Element(s + "v")?.Value != "99" || cells["F2"].Element(s + "f")?.Value != "_OdsOoxList3" || cells["F2"].Element(s + "v")?.Value != "99"
        || cells["G2"].Element(s + "f")?.Value != "'_OdsOoxValidation3'!$A$1" || cells["G2"].Element(s + "v")?.Value != "99"
        || (string?)cells["D2"].Attribute("t") != "inlineStr" || Text(cells["D2"]) != ""
        || Text(cells["A1"]) != "Punctuation β _x0041_"
        || !Entries(Sheet(sheets[1]).Descendants(s + "dataValidation").Single()).SequenceEqual(new[] { "https://example.invalid/a:b", "literal _x0041_" })
        || !Entries(Sheet(sheets[2]).Descendants(s + "dataValidation").Single()).SequenceEqual(new[] { "b", "a" }))
    { throw new InvalidDataException("Installed literal choices, dropdowns, compact ranges, original cells or unresolved references differ."); }
}
Console.WriteLine($"ODS -> XLSX: exact literal lists, independent hidden sources, dropdown flags, original names/data/caches and unresolved references verified; {listValidationOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var relativeNamesInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "relative-names.ods"));
using var relativeNamesOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(relativeNamesInput, relativeNamesOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!relativeNamesInput.CanRead || !relativeNamesOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed relative-name conversion ownership failed."); }
using (var zip = new ZipArchive(relativeNamesOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing relative-name part.")).Open(); return XDocument.Load(stream); }
    var book = Read("xl/workbook.xml"); var names = book.Descendants(s + "definedName").ToArray();
    XElement Definition(string name) => names.Single(n => (string?)n.Attribute("name") == name && n.Attribute("localSheetId") is null);
    var fixedGrid = "'Entry O''Brien'!$A$1:$XFD$1048576";
    if (names.Length != 15 || !book.Descendants(s + "sheet").Select(n => (string?)n.Attribute("name")).SequenceEqual(new[] { "Entry O'Brien", "Other" })
        || Definition("Previous").Value != "INDEX(" + fixedGrid + ",IF(ROW($A1)-1<1,1048577,ROW($A1)-1),IF(COLUMN(A$1)-1<1,16385,COLUMN(A$1)-1))"
        || Definition("BaseCell").Value != "INDEX(" + fixedGrid + ",ROW($A1),COLUMN(A$1))"
        || Definition("Here").Value != "$F$6" || Definition("HereColumns").Value != "$A:$B" || Definition("Rate").Value != "7"
        || Definition("AliasPrevious").Value != "Previous"
        || !Definition("ColumnsWindow").Value.StartsWith("INDEX(" + fixedGrid + ",0,1):INDEX(", StringComparison.Ordinal)
        || !Definition("RowsWindow").Value.StartsWith("INDEX(" + fixedGrid + ",1,0):INDEX(", StringComparison.Ordinal)
        || names.Single(n => (string?)n.Attribute("name") == "Step" && (string?)n.Attribute("localSheetId") == "0").Value != Definition("Dynamic").Value
        || (string?)book.Root?.Element(s + "calcPr")?.Attribute("fullCalcOnLoad") != "1")
    { throw new InvalidDataException("Installed relative offsets, native reference guards, whole axes, scope or caller context differ."); }
    foreach (var part in new[] { "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml" })
    {
        var cells = Read(part).Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
        if (cells["B1"].Element(s + "f")?.Value != "Previous" || cells["E5"].Element(s + "f")?.Value != "Previous"
            || cells.Values.Where(c => c.Element(s + "f") is not null).Any(c => c.Element(s + "v")?.Value != "99")
            || (string?)cells["J1"].Attribute("t") != "inlineStr" || string.Concat(cells["J1"].Descendants(s + "t").Select(t => t.Value)) != ""
            || cells["H8"].Element(s + "f")?.Value != "SUM(Window)" || cells["G11"].Element(s + "f")?.Value != "COLUMNS(ColumnsWindow)")
        { throw new InvalidDataException("Installed original formula uses, stale caches or empty strings differ."); }
    }
}
Console.WriteLine($"ODS -> XLSX: relative named references, scoped aliases, whole axes, grid guards and original formula caches verified; {relativeNamesOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var validationSourcesInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "validation-sources.ods"));
using var validationSourcesOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(validationSourcesInput, validationSourcesOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!validationSourcesInput.CanRead || !validationSourcesOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed live validation-source ownership failed."); }
using (var zip = new ZipArchive(validationSourcesOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing live validation-source part.")).Open(); return XDocument.Load(stream); }
    var book = Read("xl/workbook.xml"); var names = book.Descendants(s + "definedName").ToArray();
    if (names.Length != 21 || names.Count(n => (string?)n.Attribute("hidden") == "1") != 15
        || !book.Descendants(s + "sheet").Select(n => (string?)n.Attribute("name")).SequenceEqual(new[] { "Entry", "Choices O'Brien" })
        || names.Single(n => (string?)n.Attribute("name") == "RelativeChoice").Value != "INDEX('Entry'!$A$1:$XFD$1048576,IF(ROW($A1)-2<1,1048577,ROW($A1)-2),IF(COLUMN(A$1)-2<1,16385,COLUMN(A$1)-2)):INDEX('Entry'!$A$1:$XFD$1048576,ROW($A1),IF(COLUMN(A$1)-2<1,16385,COLUMN(A$1)-2))")
    { throw new InvalidDataException("Installed original names, relative caller references or live-source identities differ."); }
    foreach (var part in new[] { "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml" })
    {
        var sheet = Read(part); var rules = sheet.Descendants(s + "dataValidation").ToArray(); var cells = sheet.Descendants(s + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "");
        XElement Rule(string address) => rules.Single(n => (string?)n.Attribute("sqref") == address);
        XElement Source(string address)
        {
            var formula = Rule(address).Element(s + "formula1")?.Value ?? ""; var offset = formula.LastIndexOf('!');
            return names.Single(n => (string?)n.Attribute("name") == formula[(offset + 1)..]);
        }
        if (rules.Length != 16 || Source("D1").Value != "'Entry'!$A$2:$A$5" || Source("D3").Value != "$A$2:$A$5"
            || Source("D4").Value != "'Choices O''Brien'!$A$2:$A$5" || Source("D5").Value != "'Entry'!$H$5:$J$5"
            || Source("F8").Value != "'Entry'!$A$2:$B$5" || Source("D2").Value != "Choice_β_x005F_x0041_"
            || (string?)Source("D2").Attribute("localSheetId") != "0" || (string?)Source("F3").Attribute("localSheetId") != "1"
            || Source("D9").Value != "UnresolvedChoice_x005F_x0041_" || Source("D10").Value != "'_OdsOoxValidation'!$A$2:$A$5"
            || Source("F7").Value != "RelativeChoice" || Source("F9").Value != "Rate"
            || (string?)Rule("D4").Attribute("showDropDown") != "1" || (string?)Rule("D2").Attribute("promptTitle") != "Live β _x005F_x0041_"
            || Rule("D11:E12").Element(s + "formula1")?.Value != Rule("D1").Element(s + "formula1")?.Value
            || cells["F1"].Element(s + "f")?.Value != "SUM(H2:H3)" || cells["F1"].Element(s + "v")?.Value != "99"
            || cells["H1"].Element(s + "f")?.Value != "UnresolvedChoice_x005F_x0041_" || cells["H1"].Element(s + "v")?.Value != "99"
            || cells["H4"].Element(s + "f")?.Value != "\"Keep Case _x005F_x0041_\"" || (string?)cells["J1"].Attribute("t") != "inlineStr")
        { throw new InvalidDataException("Installed live areas, source-name dependencies/scopes, bindings, messages or original cells/caches differ."); }
    }
}
Console.WriteLine($"ODS -> XLSX: live validation areas, base-sheet name lookup, relative caller references, two-dimensional lists and original cells/caches verified; {validationSourcesOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

using var validationDefaultInput = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "validation-default-base.ods"));
using var validationDefaultOutput = new MemoryStream();
await SpreadsheetConverter.ConvertAsync(validationDefaultInput, validationDefaultOutput, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None);
if (!validationDefaultInput.CanRead || !validationDefaultOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed) { throw new InvalidDataException("Installed default-base validation ownership failed."); }
using (var zip = new ZipArchive(validationDefaultOutput, ZipArchiveMode.Read, true))
{
    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing default-base validation part.")).Open(); return XDocument.Load(stream); }
    var book = Read("xl/workbook.xml"); var names = book.Descendants(s + "definedName").ToArray(); var sheet = Read("xl/worksheets/sheet2.xml");
    var rules = sheet.Descendants(s + "dataValidation").ToArray(); var cells = sheet.Descendants(s + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "");
    if (!book.Descendants(s + "sheet").Select(n => (string?)n.Attribute("name")).SequenceEqual(new[] { "Choices O'Brien", "Entry" })
        || names.Length != 9 || names.Count(n => (string?)n.Attribute("hidden") == "1") != 7 || rules.Length != 7
        || Read("xl/worksheets/sheet1.xml").Descendants(s + "dataValidation").Any())
    { throw new InvalidDataException("Installed default-base sheet order, aliases or bindings differ."); }
    const string start = "INDEX($A$1:$XFD$1048576,IF(ROW($A1)+1>1048576,1048577,ROW($A1)+1),IF(COLUMN(A$1)+1>16384,16385,COLUMN(A$1)+1))";
    const string end = "INDEX($A$1:$XFD$1048576,IF(ROW($A1)+3>1048576,1048577,ROW($A1)+3),IF(COLUMN(A$1)+1>16384,16385,COLUMN(A$1)+1))";
    const string rectangleEnd = "INDEX($A$1:$XFD$1048576,IF(ROW($A1)+3>1048576,1048577,ROW($A1)+3),IF(COLUMN(A$1)+2>16384,16385,COLUMN(A$1)+2))";
    const string column = "INDEX($A$1:$XFD$1048576,0,IF(COLUMN(A$1)+1>16384,16385,COLUMN(A$1)+1))";
    var expected = new Dictionary<string, string> { ["D3"] = start + ":" + end, ["D4"] = (start + ":" + end).Replace("INDEX(", "INDEX('Choices O''Brien'!", StringComparison.Ordinal),
        ["F4"] = start + ":" + rectangleEnd, ["F5"] = start + ":" + end, ["D6"] = "$B$2:$B$4", ["D7"] = "Choice", ["D8"] = column + ":" + column };
    foreach (var pair in expected)
    {
        var rule = rules.Single(n => (string?)n.Attribute("sqref") == pair.Key); var formula = rule.Element(s + "formula1")?.Value ?? "";
        var alias = names.Single(n => (string?)n.Attribute("name") == formula[(formula.LastIndexOf('!') + 1)..]);
        if (alias.Value != pair.Value || (string?)alias.Attribute("hidden") != "1" || (string?)rule.Attribute("allowBlank") != "0"
            || pair.Key == "D7" && ((string?)alias.Attribute("localSheetId") != "0" || !formula.StartsWith("'Choices O''Brien'!", StringComparison.Ordinal)))
        { throw new InvalidDataException("Installed omitted-base coordinates or first-sheet name lookup differ."); }
    }
    if (cells["J2"].Element(s + "f")?.Value != "SUM(B4:B4)" || cells["J2"].Element(s + "v")?.Value != "99"
        || (string?)cells["J1"].Attribute("t") != "inlineStr" || cells["J1"].Descendants(s + "t").Single().Value != ""
        || cells["J3"].Element(s + "f")?.Value != "\"Keep Case _x005F_x0041_\"")
    { throw new InvalidDataException("Installed omitted-base original data or formula caches differ."); }
}
Console.WriteLine($"ODS -> XLSX: omitted validation bases, later-sheet caller coordinates, first-sheet name lookup and original caches verified; {validationDefaultOutput.Length} finalized bytes; live reservations = {memory.LiveBytes}.");

sealed class RejectDiagnostics : IConversionDiagnosticSink
{
    public void Report(ConversionDiagnostic diagnostic) => throw new InvalidDataException(diagnostic.Message);
}
