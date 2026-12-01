using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentListLabelTests
{
    private const string Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private const string One = "<number:num-list-label text:level=\"1\"/>";
    private const string Two = "<number:num-list-label text:level=\"2\"/>";
    private const string Item = "<text:list-item><text:p>item</text:p></text:list-item>";
    private const string List = "<text:list text:style-name=\"N\">" + Item + Item + "</text:list>";

    [Fact]
    public void NativeLabelReaderResolvesUsedInstancesWithIndependentCounters()
    {
        var numbering = XDocument.Parse($$"""
            <w:numbering xmlns:w="{{W}}">
              <w:abstractNum w:abstractNumId="10">
                <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/></w:lvl>
              </w:abstractNum>
              <w:abstractNum w:abstractNumId="11"><w:lvl w:ilvl="unused"/></w:abstractNum>
              <w:num w:numId="1"><w:abstractNumId w:val="10"/></w:num>
              <w:num w:numId="2">
                <w:abstractNumId w:val="10"/>
                <w:lvlOverride w:ilvl="0">
                  <w:startOverride w:val="4"/>
                  <w:lvl w:ilvl="0"><w:numFmt w:val="upperLetter"/><w:lvlText w:val="%1)"/></w:lvl>
                </w:lvlOverride>
              </w:num>
              <w:num w:numId="3"><w:abstractNumId w:val="11"/></w:num>
            </w:numbering>
            """);
        var document = new XDocument(new XElement(W + "document",
            new[] { "1", "2", "1", "2" }.Select(id =>
                new XElement(W + "p", new XElement(W + "pPr", new XElement(W + "numPr",
                    new XElement(W + "numId", new XAttribute(W + "val", id))))))));

        Assert.Equal(new[] { "1.", "D)", "2.", "E)" }, DocumentNumbering.Labels(document, numbering));
        Assert.Equal(new[] { "1.", "D)", "2.", "E)" }, DocumentNumbering.Labels(document, numbering));
    }

    [Fact]
    public async Task ATemplateNameAtTheWordLimitKeepsItsCommaAndSupplementaryCharacter()
    {
        var name = "List," + new string('a', 246) + "😀";
        using var input = Package(List, NamedTemplate("N", name), "");
        var bytes = await ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var numbering = Read(zip, "word/numbering.xml");
        Assert.Equal(name, (string?)Assert.Single(numbering.Descendants(W + "name")).Attribute(W + "val"));
        Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(Read(zip, "word/document.xml"), numbering));
    }

    [Fact]
    public async Task AnOverlongTemplateNameShortensBeforeTheWholeSupplementaryCharacter()
    {
        var prefix = new string('a', 252);
        using var input = Package(List, NamedTemplate("N", prefix + "😀"), "");
        var bytes = await ConvertWithLabelWarning(input, "253 UTF-16 code units");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var numbering = Read(zip, "word/numbering.xml");
        Assert.Equal(prefix, (string?)Assert.Single(numbering.Descendants(W + "name")).Attribute(W + "val"));
        Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(Read(zip, "word/document.xml"), numbering));
    }

    [Fact]
    public async Task AShortenedTemplateNameKeepsItsOwnDefinitionAndRestart()
    {
        var name = new string('a', 253);
        const string restarted = "<text:list text:style-name=\"Second\"><text:list-item text:start-value=\"7\"><text:p>restart</text:p></text:list-item>"
            + Item + "</text:list>";
        using var input = Package(List + restarted, "",
            "<office:styles>" + NamedTemplate("N", name) + NamedTemplate("Second", name + "B") + "</office:styles>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("styles.xml", warning.Part);
        Assert.Contains("253 UTF-16 code units", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var numbering = Read(zip, "word/numbering.xml");
        Assert.Equal(new[] { name, name }, numbering.Descendants(W + "name").Select(value => (string?)value.Attribute(W + "val")));
        Assert.Equal(2, numbering.Descendants(W + "abstractNumId").Select(value => (string?)value.Attribute(W + "val")).Distinct().Count());
        Assert.Equal(new[] { "1.", "2.", "7.", "8." }, DocumentNumbering.Labels(Read(zip, "word/document.xml"), numbering));
    }

    [Fact]
    public async Task ThirtyOnePositionLabelKeepsItsSuffixAsTheCounterGrows()
    {
        var prefix = new string('a', 29);
        var content = "<text:list text:style-name=\"N\"><text:list-item text:start-value=\"9\"><text:p>first</text:p></text:list-item>"
            + Item + "</text:list>";
        using var input = Package(content, AffixedListStyle(prefix), "");
        Assert.Equal(new[] { prefix + "9!", prefix + "10!" }, Labels(await ConvertBytes(input)));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("😀")]
    public async Task OverlongLabelsRequireLossPermissionAndKeepTheirPatterns(string ending)
    {
        var prefix = new string('a', 28) + ending;
        using var input = Package(List, AffixedListStyle(prefix), "");
        var bytes = await ConvertWithLabelWarning(input, "31 UTF-16 positions");
        Assert.Equal(new[] { prefix + "1!", prefix + "2!" }, Labels(bytes));
    }

    [Theory]
    [InlineData("&#xA;", "\n", true)]
    [InlineData("&#x9;", "\t", false)]
    [InlineData("&#xD;", "\r", false)]
    [InlineData("&#x2028;", "\u2028", false)]
    [InlineData("&#x2029;", "\u2029", false)]
    public async Task ListPrefixLineFeedsRequireLossPermissionAndKeepTheSeparator(string xml, string separator, bool requiresLossPermission)
    {
        using var input = Package(List, AffixedListStyle("One" + xml + "Two "), "");
        var bytes = requiresLossPermission ? await ConvertWithLabelWarning(input, "drop a line feed") : await ConvertBytes(input);
        Assert.Equal(new[] { $"One{separator}Two 1!", $"One{separator}Two 2!" }, Labels(bytes));
    }

    [Fact]
    public async Task ALineFeedSurvivesANamedFormatOverrideWithoutRepeatingItsDiagnostic()
    {
        var definitions = Format("Child", One + "<number:text>&#xA;</number:text>" + Two)
            + "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/>"
            + "<text:list-level-style-number text:level=\"2\" style:num-format=\"1\" style:num-list-format-name=\"Child\"/></text:list-style>";
        var content = "<text:list text:style-name=\"N\"><text:list-item text:start-value=\"3\"><text:p>parent</text:p><text:list>"
            + "<text:list-item text:start-value=\"5\"><text:p>restart</text:p></text:list-item>" + Item
            + "</text:list></text:list-item></text:list>";
        using var input = Package(content, definitions, "");
        var bytes = await ConvertWithLabelWarning(input, "drop a line feed");
        Assert.Equal(new[] { "3", "3\n5", "3\n6" }, Labels(bytes));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Contains(Read(zip, "word/numbering.xml").Descendants(W + "lvlOverride").Elements(W + "lvl"),
            level => (string?)level.Element(W + "lvlText")?.Attribute(W + "val") == "3\n%2");
    }

    [Fact]
    public async Task TenPlaceholdersRequireLossPermissionEvenInAShortLabel()
    {
        var picture = Format("T", string.Concat(Enumerable.Repeat(One, 9)));
        using var nine = Package(List, picture + Style("T", "1"), "");
        Assert.Equal(new[] { new string('1', 9), new string('2', 9) }, Labels(await ConvertBytes(nine)));

        using var ten = Package(List, Format("T", string.Concat(Enumerable.Repeat(One, 10))) + Style("T", "1"), "");
        var bytes = await ConvertWithLabelWarning(ten, "after the ninth");
        Assert.Equal(new[] { new string('1', 10), new string('2', 10) }, Labels(bytes));
    }

    [Theory]
    [InlineData("999", false)]
    [InlineData("1000", true)]
    public async Task BoundAncestorTextCountsTowardTheOverrideLimit(string start, bool tooLong)
    {
        var prefix = new string('b', 25);
        var definitions = "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/>"
            + "<text:list-level-style-number text:level=\"2\" style:num-format=\"1\" text:display-levels=\"2\" style:num-prefix=\"" + prefix
            + "\" style:num-suffix=\"!\"/></text:list-style>";
        var content = "<text:list text:style-name=\"N\"><text:list-item text:start-value=\"" + start
            + "\"><text:p>parent</text:p><text:list><text:list-item text:start-value=\"5\"><text:p>child</text:p></text:list-item>"
            + "</text:list></text:list-item></text:list>";
        using var input = Package(content, definitions, "");
        var bytes = tooLong ? await ConvertWithLabelWarning(input, "31 UTF-16 positions") : await ConvertBytes(input);
        Assert.Equal(new[] { start, prefix + start + ".5!" }, Labels(bytes));
    }

    [Fact]
    public async Task ReorderedRepeatedAncestorsBindThroughRestartsAndContinuation()
    {
        var definitions = Format("T", "<number:text>§ </number:text>" + Two + "<number:text> / </number:text>" + One + "<number:text> - </number:text>" + Two)
            + "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\" style:num-suffix=\".\"/>"
            + "<text:list-level-style-number text:level=\"2\" style:num-format=\"a\" style:num-list-format-name=\"T\" style:num-prefix=\"ignored%1\" style:num-suffix=\"ignored\" text:display-levels=\"1\"/></text:list-style>";
        var content = "<text:list text:style-name=\"N\" xml:id=\"main\"><text:list-item><text:p>parent</text:p><text:list>"
            + "<text:list-item text:start-value=\"5\"><text:p>restart</text:p></text:list-item>" + Item + "</text:list></text:list-item>"
            + "<text:list-item><text:p>next parent</text:p><text:list>" + Item + "</text:list></text:list-item></text:list>"
            + "<text:list text:style-name=\"N\" text:continue-list=\"main\">" + Item + "</text:list>";
        using var input = Package(content, definitions, "");
        var bytes = await ConvertBytes(input);
        Assert.Equal(new[] { "1.", "§ e / 1 - e", "§ f / 1 - f", "2.", "§ a / 2 - a", "3." }, Labels(bytes));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Contains(Read(zip, "word/numbering.xml").Descendants(W + "lvlOverride").Elements(W + "lvl"),
            level => (string?)level.Element(W + "lvlText")?.Attribute(W + "val") == "§ %2 / 1 - %2");
    }

    [Theory]
    [InlineData("<number:num-list-label text:level=\"1\"/>", "1", "2")]
    [InlineData("<number:text>fixed Ω</number:text>", "fixed Ω", "fixed Ω")]
    [InlineData("", null, null)]
    [InlineData("<number:text>[</number:text><number:num-list-label text:level=\"2\"/><number:text>]</number:text>", "[]", "[]")]
    [InlineData("<number:text>a</number:text><number:num-list-label text:level=\"99999999999999999999999999999\"/><number:text>b</number:text>", "ab", "ab")]
    [InlineData("<number:text>100% / </number:text><number:num-list-label text:level=\" +0001 \"/>", "100% / 1", "100% / 2")]
    [InlineData("<number:text> x </number:text><number:text><![CDATA[ y ]]></number:text><number:num-list-label text:level=\"1\"/>", " x  y 1", " x  y 2")]
    public async Task LiteralsEmptyFormatsAndIgnoredHigherLevelsKeepTheirMeaning(string picture, string? first, string? second)
    {
        using var input = Package(List, Style("T", "1") + Format("T", picture), "");
        Assert.Equal(new[] { first, second }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task SuppressedNumberFormatsRetainLiteralTemplatesAndOmitTheirPlaceholders()
    {
        using var input = Package(List, Format("T", "<number:text>fixed</number:text>" + One) + Style("T", ""), "");
        Assert.Equal(new[] { "fixed", "fixed" }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task AStaticMiddleLabelDoesNotInventAnAncestorNumberForItsDescendants()
    {
        var definitions = Format("Middle", "<number:text>static</number:text>" + Two)
            + Format("Leaf", One + "<number:text>|</number:text>" + Two + "<number:text>|</number:text><number:num-list-label text:level=\"3\"/>")
            + "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"I\"/>"
            + "<text:list-level-style-number text:level=\"2\" style:num-format=\"\" style:num-list-format-name=\"Middle\"/>"
            + "<text:list-level-style-number text:level=\"3\" style:num-format=\"i\" style:num-list-format-name=\"Leaf\"/></text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>parent</text:p><text:list><text:list-item><text:p>middle</text:p><text:list>"
            + Item + "</text:list></text:list-item></text:list></text:list-item></text:list>", definitions, "");
        Assert.Equal(new[] { "I", "static", "I||i" }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task BindingALegacyAncestorCannotTurnAPercentPrefixIntoANativePlaceholder()
    {
        var definitions = "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/>"
            + "<text:list-level-style-number text:level=\"2\" style:num-format=\"a\" text:display-levels=\"2\" style:num-prefix=\"%\"/></text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>parent</text:p><text:list><text:list-item text:start-value=\"5\"><text:p>child</text:p></text:list-item></text:list></text:list-item></text:list>", definitions, "");
        await Failure(input, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task OutlineHeadingsUseTheSameCustomLabelPath()
    {
        var named = "<office:styles>" + Format("T", "<number:text>Chapter </number:text>" + One)
            + "<text:outline-style style:name=\"O\"><text:outline-level-style text:level=\"1\" style:num-format=\"I\" style:num-list-format-name=\"T\"/></text:outline-style></office:styles>";
        using var input = Package("<text:h text:outline-level=\"1\">first</text:h><text:h text:outline-level=\"1\" text:restart-numbering=\"true\" text:start-value=\"4\">second</text:h>", "", named);
        Assert.Equal(new[] { "Chapter I", "Chapter IV" }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task AutomaticFormatsStayInTheirDeclaringPartAndResolveForwardCommonReferences()
    {
        var common = "<office:styles>" + Style("T", "1") + Format("T", "<number:text>common </number:text>" + One) + "</office:styles>";
        var local = Format("T", "<number:text>local </number:text>" + One);
        using var named = Package(List, local, common);
        Assert.Equal(new[] { "common 1", "common 2" }, Labels(await ConvertBytes(named)));
        using var automatic = Package(List, local + Style("T", "1"), common.Replace(Style("T", "1"), "", StringComparison.Ordinal));
        Assert.Equal(new[] { "local 1", "local 2" }, Labels(await ConvertBytes(automatic)));
    }

    [Theory]
    [InlineData("<number:num-list-label/>")]
    [InlineData("<number:num-list-label text:level=\"0\"/>")]
    [InlineData("<number:num-list-label text:level=\"-1\"/>")]
    [InlineData("<number:num-list-label text:level=\"1.0\"/>")]
    [InlineData("<number:num-list-label text:level=\"one\"/>")]
    [InlineData("<number:text><text:span>nested</text:span></number:text>")]
    [InlineData("text outside literals")]
    public async Task MalformedUnusedDefinitionsFailUnderBothPolicies(string picture)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>retained</text:p>", Format("T", picture), "");
            await Failure(input, policy, ConversionFailure.InvalidInput);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingAndDuplicateFormatIdentitiesFailEvenWhenUnused(bool duplicate)
    {
        using var input = Package("<text:p>retained</text:p>", duplicate ? Format("T", One) + Format("T", Two) : Style("missing", "1"), "");
        await Failure(input, UnsupportedContentHandling.Strict, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("<number:text>%1</number:text>")]
    [InlineData("<number:text>%</number:text><number:text>1</number:text>")]
    [InlineData("<number:text>%</number:text><number:num-list-label text:level=\"2\"/><number:text>1</number:text>")]
    public async Task LiteralPercentDigitsCannotAcquireNativePlaceholderMeaning(string picture)
    {
        using var strict = Package(List, Format("T", picture) + Style("T", "1"), "");
        await Failure(strict, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedContent);
        using var lossy = Package(List, Format("T", picture) + Style("T", "1"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(new string?[] { null, null }, Labels(output.ToArray()));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomFormatsAndBoundRepeatedAncestorsRefundEveryAdmissionAndCancellation(bool cancel)
    {
        var picture = string.Concat(Enumerable.Repeat(One + "<number:text>/</number:text>", 35)) + Two;
        var definitions = Format("T", picture) + "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"I\"/>"
            + "<text:list-level-style-number text:level=\"2\" style:num-format=\"a\" style:num-list-format-name=\"T\"/></text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item text:start-value=\"123\"><text:p>parent</text:p><text:list>" + Item + "</text:list></text:list-item></text:list>", definitions, "");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), static (source, output, budget, sink, token) =>
            TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, token),
            cancel, 16 * 1024 * 1024);
    }

    private static string AffixedListStyle(string prefix) => "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\""
        + " style:num-format=\"1\" style:num-prefix=\"" + prefix + "\" style:num-suffix=\"!\"/></text:list-style>";

    private static string NamedTemplate(string identity, string name) =>
        $"<text:list-style style:name=\"{identity}\" style:display-name=\"{name}\"><text:list-level-style-number text:level=\"1\""
        + " style:num-format=\"1\" style:num-suffix=\".\"/></text:list-style>";

    private static async Task<byte[]> ConvertWithLabelWarning(MemoryStream input, string expected)
    {
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains(expected, error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        return bytes;
    }

    private static string Format(string name, string body) => "<number:num-list-format xmlns:number=\"" + Number + "\" style:name=\"" + name + "\">" + body + "</number:num-list-format>";
    private static string Style(string name, string format) => "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"" + format + "\" style:num-list-format-name=\"" + name + "\"/></text:list-style>";
    private static IReadOnlyList<string?> Labels(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        return DocumentNumbering.Labels(Read(zip, "word/document.xml"), Read(zip, "word/numbering.xml"));
    }
    private static async Task Failure(Stream input, UnsupportedContentHandling policy, ConversionFailure failure)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Equal(0, budget.Current);
    }
}
