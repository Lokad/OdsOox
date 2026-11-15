using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetLinkUpdateTests
{
    [Theory]
    [InlineData("0", "never")]
    [InlineData("2", "always")]
    [InlineData("3", "userSet")]
    [InlineData(" &#x9;+2&#xA; ", "always")]
    [InlineData("0000", "never")]
    [InlineData("+0003", "userSet")]
    public async Task QualifiedModesRetainExplicitNativePolicyWithoutChangingOriginalCells(string source, string native)
    {
        using var input = Source(Item("LinkUpdateMode", "short", source)); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        Assert.Equal(native, (string?)workbook.Root?.Element(S + "workbookPr")?.Attribute("updateLinks"));
        Assert.Equal("0", (string?)workbook.Root?.Element(S + "workbookPr")?.Attribute("date1904"));
        Assert.Null(workbook.Root?.Element(S + "bookViews")); CheckCells(zip);
    }

    [Fact]
    public async Task PolicySurvivesWithoutAnyCurrentFormulaOrExternalLink()
    {
        var settings = "<o:document-settings xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:c=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" xmlns:v=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings><c:config-item-set c:name=\"v:configuration-settings\">"
            + Item("LinkUpdateMode", "short", "0") + "</c:config-item-set></o:settings></o:document-settings>";
        using var input = Input(settings, 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("never", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Root?.Element(S + "workbookPr")?.Attribute("updateLinks"));
        Assert.Empty(Read(zip).Descendants(S + "f")); Assert.Equal("data", Read(zip).Descendants(S + "t").Single().Value);
    }

    [Theory]
    [InlineData("1")]
    [InlineData(" +01 ")]
    public async Task ForcedPromptingRequiresLossAndLeavesUnrelatedOutputUnchanged(string mode)
    {
        using var input = Source(Item("LinkUpdateMode", "short", mode)); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics); Assert.Contains("Forced prompting", warning.Message, StringComparison.Ordinal); Assert.Equal("settings.xml", warning.Part); Assert.Equal(0, budget.Current);
        using var original = Source(""); using var expected = await SpreadsheetFormulaTests.Convert(original); Assert.Equal(expected.ToArray(), output.ToArray());
    }

    [Theory]
    [InlineData("")] [InlineData("-1")] [InlineData("4")] [InlineData("32768")] [InlineData("-32769")]
    [InlineData("1.0")] [InlineData("&#xA0;2")] [InlineData("true")]
    public async Task MalformedOrUnknownSourceModesFailUnderBothPolicies(string mode)
    {
        await Invalid(Item("LinkUpdateMode", "short", mode));
    }

    [Theory]
    [InlineData("type")]
    [InlineData("duplicate")]
    [InlineData("nested")]
    public Task SettingTypeUniquenessAndScalarShapeRemainRequired(string mutation) => Invalid(mutation switch
    {
        "type" => Item("LinkUpdateMode", "int", "0"),
        "duplicate" => Item("LinkUpdateMode", "short", "0") + Item("LinkUpdateMode", "short", "2"),
        _ => Item("LinkUpdateMode", "short", "<c:config-item/>")
    });

    [Fact]
    public async Task UnknownConfigurationDoesNotHideTheLaterSupportedPolicy()
    {
        using var input = Source(Item("Unknown", "boolean", "true") + Item("LinkUpdateMode", "short", "2"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("always", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Root?.Element(S + "workbookPr")?.Attribute("updateLinks")); CheckCells(zip);
    }

    [Fact]
    public async Task AutomaticLinkPolicyDoesNotAdmitExternalFormulasOrChangeTheirStoredCache()
    {
        using var input = Source(Item("LinkUpdateMode", "short", "2"));
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            const string part = "content.xml"; XNamespace t = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var content = SpreadsheetConversionTests.ReadXml(zip, part); content.Descendants(t + "table-cell").Single(c => c.Attribute(t + "formula") is not null).SetAttributeValue(t + "formula", "of:=['file:///unread.ods'#$Grid.A1]");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); content.Save(stream);
        }
        input.Position = 0; await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("External formula references", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var target = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("always", (string?)SpreadsheetConversionTests.ReadXml(target, "xl/workbook.xml").Root?.Element(S + "workbookPr")?.Attribute("updateLinks"));
        var cells = Read(target).Descendants(S + "c").ToArray(); Assert.Equal("99", cells[1].Element(S + "v")?.Value); Assert.Null(cells[1].Element(S + "f"));
        Assert.DoesNotContain(target.Entries, e => e.FullName.Contains("externalLink", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LinkPolicyAdmissionsAndCancellationRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("link-updates.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    private static MemoryStream Source(string configuration) => SpreadsheetConfigurationTests.Source("<c:config-item-set c:name=\"v:configuration-settings\">" + configuration + "</c:config-item-set>", true);
    private static async Task Invalid(string configuration)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(configuration); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }
    private static void CheckCells(ZipArchive zip)
    {
        var cells = Read(zip).Descendants(S + "c").ToArray(); Assert.Equal("7", cells[0].Element(S + "v")?.Value);
        Assert.Equal("A1*2", cells[1].Element(S + "f")?.Value); Assert.Equal("99", cells[1].Element(S + "v")?.Value);
    }
}
