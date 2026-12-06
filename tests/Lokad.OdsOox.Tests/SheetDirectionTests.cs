using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SheetDirectionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Theory]
    [InlineData("lr-tb", false)] [InlineData("lr", false)] [InlineData("rl-tb", true)] [InlineData("rl", true)]
    public async Task HorizontalAliasesCreateOneBoundViewWithoutReorderingCells(string mode, bool right)
    {
        using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + TableStyle("T", mode, "", "") + "</office:automatic-styles>", Table("Layout", "T"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output, path =>
        {
            Check(path, "Layout", right, 1); using var zip = ZipFile.OpenRead(path); var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            Assert.Equal("A1", (string?)Assert.Single(sheet.Descendants(S + "c")).Attribute("r")); Assert.Equal("keep", Assert.Single(sheet.Descendants(S + "t")).Value);
        });
    }

    [Theory]
    [InlineData(null, "lr-tb", true)] [InlineData("lr-tb", "rl-tb", false)]
    [InlineData("page", "rl-tb", true)] [InlineData("page", "lr-tb", false)]
    public async Task NamedParentsResetsAndPageInheritanceResolveBeforeViewEmission(string? child, string page, bool right)
    {
        using var input = Source(TableStyle("Parent", "rl-tb", "", ""), TableStyle("T", child, "Parent", "M"), "", page, Table("Layout", "T"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output, path => Check(path, "Layout", right, 1));
    }

    [Theory]
    [InlineData(null, true)] [InlineData("lr-tb", false)] [InlineData("page", false)]
    public async Task TableFamilyDefaultsDoNotOverrideExplicitLeftOrContainingPage(string? mode, bool right)
    {
        const string defaults = "<style:default-style style:family=\"table\"><style:table-properties style:writing-mode=\"rl-tb\"/></style:default-style>";
        using var input = Source(defaults, TableStyle("T", mode, "", "M"), "", "lr-tb", Table("Layout", "T"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output, path => Check(path, "Layout", right, 1));
    }

    [Theory]
    [InlineData(null, true)] [InlineData("lr-tb", false)]
    public async Task PageDefaultsAndExplicitOverridesRemainSeparateFromTableDefaults(string? page, bool right)
    {
        const string defaults = "<style:default-page-layout><style:page-layout-properties style:writing-mode=\"rl-tb\"/></style:default-page-layout>";
        using var input = Source("", TableStyle("T", "page", "", "M"), defaults, page, Table("Layout", "T"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output, path => Check(path, "Layout", right, 1));
    }

    [Fact]
    public async Task AnAbsentTableDirectionDoesNotInheritPageDirectionOrCreateAView()
    {
        using var first = Source("", TableStyle("T", null, "", "M"), "", "lr-tb", Table("Layout", "T"));
        using var second = Source("", TableStyle("T", null, "", "M"), "", "rl-tb", Table("Layout", "T"));
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second); Assert.Equal(a.ToArray(), b.ToArray());
        await SpreadsheetOutputAssertions.Inspect(a, path =>
        {
            Check(path, "Layout", false, 1); using var zip = ZipFile.OpenRead(path);
            Assert.Empty(Read(zip, "xl/workbook.xml").Descendants(S + "workbookView")); Assert.Empty(Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "sheetView"));
        });
    }

    [Fact]
    public async Task AFirstDirectionOnALaterSheetKeepsEarlierImplicitLeftViews()
    {
        using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + TableStyle("T", "rl-tb", "", "") + "</office:automatic-styles>", Table("First", "") + Table("Later", "T") + Table("Last", ""));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output, path => { Check(path, "First", false, 1); Check(path, "Later", true, 1); Check(path, "Last", false, 1); });
    }

    [Fact]
    public async Task SavedViewsRetainEveryExistingBindingWhileSharingTheTableDirection()
    {
        var source = await FeatureFixtureSource.CreateAsync("views.ods.xml"); using var input = new MemoryStream(); input.Write(source.Input);
        using var beforeInput = new MemoryStream(source.Input); using var before = await SpreadsheetFormulaTests.Convert(beforeInput);
        string[] names;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "content.xml"); XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            names = xml.Descendants(table + "table").Select(n => (string?)n.Attribute(table + "name") ?? "").ToArray();
            var styles = xml.Root?.Element(office + "automatic-styles");
            if (styles is null) { styles = new(office + "automatic-styles"); xml.Root?.AddFirst(styles); }
            styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", "Right"), new XAttribute(Style + "family", "table"), new XElement(Style + "table-properties", new XAttribute(Style + "writing-mode", "rl-tb"))));
            foreach (var item in xml.Descendants(table + "table")) { item.SetAttributeValue(table + "style-name", "Right"); }
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); xml.Save(stream);
        }
        input.Position = 0; using var after = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(after, path =>
        {
            using var zip = ZipFile.OpenRead(path); using var old = new ZipArchive(before, ZipArchiveMode.Read, true);
            var book = Read(zip, "xl/workbook.xml"); Assert.Equal(2, book.Descendants(S + "workbookView").Count());
            Assert.Equal(names.Length, book.Descendants(S + "sheet").Count());
            foreach (var name in names) { Check(path, name, true, 2); }
            var changed = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
                {
                    var current = Read(zip, entry.FullName);
                    foreach (var view in current.Descendants(S + "sheetView")) { Assert.Equal("1", (string?)view.Attribute("rightToLeft")); view.Attribute("rightToLeft")?.Remove(); changed++; }
                    Assert.True(XNode.DeepEquals(Read(old, entry.FullName), current));
                }
                else { using var actual = entry.Open(); using var expected = old.GetEntry(entry.FullName)?.Open() ?? throw new InvalidDataException(); Assert.Equal(Bytes(expected), Bytes(actual)); }
            }
            Assert.Equal(names.Length * 2, changed);
        });
        static byte[] Bytes(Stream stream) { using var copy = new MemoryStream(); stream.CopyTo(copy); return copy.ToArray(); }
    }

    [Theory]
    [InlineData("table", "RTL")] [InlineData("page", "right-to-left")]
    [InlineData("table", "")] [InlineData("page", "page")]
    public async Task MalformedOrSelfInheritingUnusedModesFailUnderEitherPolicy(string scope, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("", TableStyle("Unused", scope == "table" ? value : null, "", ""), "", scope == "page" ? value : null, Table("Layout", ""));
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("table", "tb-rl")] [InlineData("page", "tb-lr")] [InlineData("table", "sideways-rl")]
    public async Task ValidUnmappedVerticalModesKeepTheirLossPolicyAndOtherFormatting(string scope, string value)
    {
        using var input = Source("", TableStyle("T", scope == "table" ? value : "lr-tb", "", "M"), "", scope == "page" ? value : "lr-tb", Table("Layout", "T"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Vertical or sideways", Assert.Single(sink.Diagnostics).Message); Assert.Equal(0, budget.Current);
        await SpreadsheetOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path); Assert.Equal("keep", Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "t")).Value);
        });
    }

    [Fact]
    public async Task NamespaceAliasesAndXmlWhitespaceRetainExactNativeBytes()
    {
        using var a = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + TableStyle("T", "rl-tb", "", "") + "</office:automatic-styles>", Table("Layout", "T"));
        var alias = TableStyle("T", "rl", "", "").Replace("<style:table-properties style:writing-mode=\"rl\"", "<style:table-properties xmlns:d=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" d:writing-mode=\" rl \"", StringComparison.Ordinal);
        using var b = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + alias + "</office:automatic-styles>", Table("Layout", "T"));
        using var x = await SpreadsheetFormulaTests.Convert(a); using var y = await SpreadsheetFormulaTests.Convert(b); Assert.Equal(x.ToArray(), y.ToArray());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SynthesizedViewsAndResolvedDirectionsRefundEveryAdmissionAndCancellation(bool cancel)
    {
        // The semantic fixture keeps all worksheet rows. One full sheet exercises every
        // row admission here, while each sheet still contributes its direction and view.
        var source = await FeatureFixtureSource.ReadInputAsync("sheet-direction.ods.xml");
        using var reduced = new MemoryStream(source.Length);
        reduced.Write(source);
        using (var zip = new ZipArchive(reduced, ZipArchiveMode.Update, true))
        {
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var content = Read(zip, "content.xml");
            var sheets = content.Descendants(office + "spreadsheet").Single().Elements(table + "table");
            sheets.Skip(1).Elements(table + "table-row").Remove();
            zip.GetEntry("content.xml")?.Delete();
            using var part = zip.CreateEntry("content.xml").Open();
            content.Save(part, SaveOptions.DisableFormatting);
        }
        await ConversionAdmissionAssertions.SweepAsync(reduced.ToArray(), SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    private static MemoryStream Source(string common, string automatic, string pageDefault, string? pageMode, string tables)
    {
        var styles = "<office:styles>" + common + pageDefault + "</office:styles><office:automatic-styles><style:page-layout style:name=\"P\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"" + Mode(pageMode) + "/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"M\" style:page-layout-name=\"P\"/></office:master-styles>";
        return SpreadsheetStyleTests.Package(styles, "<office:automatic-styles>" + automatic + "</office:automatic-styles>", tables);
    }
    private static string TableStyle(string name, string? mode, string parent, string master) => "<style:style style:name=\"" + name + "\" style:family=\"table\"" + (parent.Length == 0 ? "" : " style:parent-style-name=\"" + parent + "\"") + (master.Length == 0 ? "" : " style:master-page-name=\"" + master + "\"") + "><style:table-properties" + Mode(mode) + "/></style:style>";
    private static string Mode(string? value) => value is null ? "" : " style:writing-mode=\"" + value + "\"";
    private static string Table(string name, string style) => "<table:table table:name=\"" + name + "\"" + (style.Length == 0 ? "" : " table:style-name=\"" + style + "\"") + "><table:table-row><table:table-cell office:value-type=\"string\"><text:p>keep</text:p></table:table-cell></table:table-row></table:table>";
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Check(string path, string name, bool right, int views)
    { Assert.Empty(SheetDirectionExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = name, sheetDirection = new { rightToLeft = right, views } }))); }
}
