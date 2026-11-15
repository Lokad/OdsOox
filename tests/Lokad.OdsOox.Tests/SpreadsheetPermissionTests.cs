using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPermissionTests
{
    internal const string Extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    internal const string OfficeExtension = "http://openoffice.org/2009/office";
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    public static TheoryData<string, string> Permissions => new()
    {
        { "select-protected-cells", "selectLockedCells" }, { "select-unprotected-cells", "selectUnlockedCells" },
        { "insert-columns", "insertColumns" }, { "insert-rows", "insertRows" },
        { "delete-columns", "deleteColumns" }, { "delete-rows", "deleteRows" },
        { "use-autofilter", "autoFilter" }, { "use-pivot", "pivotTables" }
    };

    [Theory]
    [MemberData(nameof(Permissions))]
    public async Task EachPermissionRetainsItsIndependentAllowedAndDeniedStates(string source, string native)
    {
        foreach (var allowed in new[] { false, true })
        {
            using var input = Source(Element("loext:" + source + "=\"" + (allowed ? "true" : "false") + "\""), "true");
            using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip);
            var expected = Denied(); expected[native] = allowed;
            Assert.Empty(ProtectionExpectations.Sheet(sheet, true, null, JsonSerializer.SerializeToElement(expected)));
            Assert.Equal("7", sheet.Descendants(S + "v").Single().Value);
        }
    }

    [Fact]
    public async Task AbsentAndEmptyElementsHaveDifferentSelectionDefaults()
    {
        using var absent = Source("", "true"); using var empty = Source(Element(""), "true");
        using var left = await SpreadsheetFormulaTests.Convert(absent); using var right = await SpreadsheetFormulaTests.Convert(empty);
        using var a = new ZipArchive(left, ZipArchiveMode.Read, true); using var b = new ZipArchive(right, ZipArchiveMode.Read, true);
        Assert.Empty(ProtectionExpectations.Sheet(Read(a), true));
        Assert.Empty(ProtectionExpectations.Sheet(Read(b), true, null, JsonSerializer.SerializeToElement(Denied())));
        Assert.NotEqual(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData("loext", "loext")]
    [InlineData("loext", "table")]
    [InlineData("loext", "officeooo")]
    [InlineData("table", "loext")]
    [InlineData("table", "table")]
    [InlineData("table", "officeooo")]
    [InlineData("officeooo", "loext")]
    [InlineData("officeooo", "table")]
    [InlineData("officeooo", "officeooo")]
    public async Task HistoricalElementAndSelectionAliasesRetainTheSameBits(string element, string attribute)
    {
        using var canonical = Source(Element("loext:select-protected-cells=\"true\" loext:select-unprotected-cells=\"true\" loext:insert-rows=\"true\""), "true");
        using var variant = Source("<" + element + ":table-protection " + attribute + ":select-protected-cells=\"true\" " + attribute + ":select-unprotected-cells=\"true\" loext:insert-rows=\"true\"/>", "true");
        using var left = await SpreadsheetFormulaTests.Convert(canonical); using var right = await SpreadsheetFormulaTests.Convert(variant);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData(" &#x9;true&#xA; ", true)]
    [InlineData(" &#xD;true ", true)]
    [InlineData("false", false)]
    [InlineData(" &#x9;false&#xD; ", false)]
    public async Task PermissionValuesHonorTheExtensionBooleanTokens(string value, bool allowed)
    {
        using var input = Source(Element("loext:select-protected-cells=\"" + value + "\" loext:insert-rows=\"" + value + "\""), "true");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var expected = Denied(); expected["selectLockedCells"] = allowed; expected["insertRows"] = allowed;
        Assert.Empty(ProtectionExpectations.Sheet(Read(zip), true, null, JsonSerializer.SerializeToElement(expected)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("True")]
    [InlineData("2")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("&#xA0;true")]
    [InlineData("true&#xA0;")]
    public async Task MalformedPermissionValuesFailUnderBothPolicies(string value)
    { using var input = Source(Element("loext:insert-columns=\"" + value + "\""), "true"); await Invalid(input); }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("aliases-equal")]
    [InlineData("aliases-conflicting")]
    [InlineData("text")]
    public async Task AmbiguousOrMalformedPermissionContainersFailUnderBothPolicies(string shape)
    {
        var element = shape switch
        {
            "duplicate" => Element("") + "<officeooo:table-protection/>",
            "aliases-equal" => Element("loext:select-protected-cells=\"true\" table:select-protected-cells=\"true\""),
            "aliases-conflicting" => Element("officeooo:select-unprotected-cells=\"true\" table:select-unprotected-cells=\"false\""),
            _ => "<loext:table-protection>unexpected text</loext:table-protection>"
        };
        using var input = Source(element, "true"); await Invalid(input);
    }

    [Theory]
    [InlineData("unknown", "")]
    [InlineData("", "<loext:future><table:table-row/></loext:future>")]
    [InlineData("wrong-namespace", "")]
    public async Task UnmappedPermissionDataRequiresLossAndRetainsKnownFlags(string attribute, string nested)
    {
        var extra = attribute switch { "unknown" => "loext:future=\"true\"", "wrong-namespace" => "table:insert-columns=\"true\"", _ => "" };
        using var input = Source("<loext:table-protection loext:insert-rows=\"true\" " + extra + ">" + nested + "</loext:table-protection>", "true");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var expected = Denied(); expected["insertRows"] = true;
        Assert.Empty(ProtectionExpectations.Sheet(Read(zip), true, null, JsonSerializer.SerializeToElement(expected)));
        Assert.Equal("7", Read(zip).Descendants(S + "v").Single().Value);
    }

    [Fact]
    public async Task InactivePermissionOptionsRemainStoredWithoutEnablingProtection()
    {
        using var input = Source(Element("loext:delete-columns=\"true\""), "false"); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var expected = Denied(); expected["deleteColumns"] = true;
        Assert.Empty(ProtectionExpectations.Sheet(Read(zip), false, null, JsonSerializer.SerializeToElement(expected)));
    }

    [Fact]
    public async Task PermissionAdmissionRefusalAndCancellationRefundTheBorrowedRoot()
    {
        using var input = Source(Element("loext:select-protected-cells=\"true\" loext:insert-columns=\"true\" loext:use-pivot=\"true\""), "true");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    [Fact]
    public async Task AllowedFilteringComposesWithPasswordVerificationAndEveryOriginalFilterIntent()
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "filters.ods.xml"), source);
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Update))
            {
                XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0"; XNamespace extension = Extension;
                var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
                foreach (var sheet in content.Descendants(table + "table"))
                {
                    sheet.SetAttributeValue(table + "protected", "true"); sheet.SetAttributeValue(table + "protection-key", "2qc=");
                    sheet.SetAttributeValue(table + "protection-key-digest-algorithm", SpreadsheetPasswordTests.Legacy);
                    sheet.AddFirst(new XElement(extension + "table-protection", new XAttribute(extension + "select-protected-cells", "true"),
                        new XAttribute(extension + "select-unprotected-cells", "true"), new XAttribute(extension + "use-autofilter", "true")));
                }
                zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); content.Save(stream);
            }
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            Assert.Empty(ContentExpectations.Check(target, Path.Combine(fixtures, "expectations.json"), "filters"));
            using var native = new ZipArchive(output, ZipArchiveMode.Read, true); var allowed = Denied();
            allowed["selectLockedCells"] = true; allowed["selectUnlockedCells"] = true; allowed["autoFilter"] = true;
            for (var sheet = 1; sheet <= 3; sheet++)
            { Assert.Empty(ProtectionExpectations.Sheet(SpreadsheetConversionTests.ReadXml(native, "xl/worksheets/sheet" + sheet + ".xml"), true, "secret", JsonSerializer.SerializeToElement(allowed))); }
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    internal static string Element(string attributes) => "<loext:table-protection " + attributes + "/>";
    internal static MemoryStream Source(string permissions, string enabled) => SpreadsheetStyleTests.Package("", "",
        "<table:table xmlns:loext=\"" + Extension + "\" xmlns:officeooo=\"" + OfficeExtension + "\" table:name=\"Sheet\" table:protected=\"" + enabled + "\">"
        + permissions + "<table:table-column/><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"7\"/></table:table-row></table:table>");
    private static Dictionary<string, bool> Denied() => Permissions.ToDictionary(p => (string)p[1], _ => false, StringComparer.Ordinal);
    private static XDocument Read(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
    private static async Task Invalid(MemoryStream input)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }
}
