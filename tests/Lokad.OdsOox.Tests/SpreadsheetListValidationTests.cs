using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetListValidationTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Original = "Original β _x0041_";
    private const string Cell = "<table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"string\"><text:p>" + Original + "</text:p></table:table-cell>";

    [Theory]
    [InlineData(null, "0")]
    [InlineData("unsorted", "0")]
    [InlineData("none", "1")]
    public async Task LiteralEntriesKeepTheirExactCharactersOrderAndDuplicates(string? display, string suppressDropdown)
    {
        string[] values = ["comma, value", "semi;colon", "say \"yes\"", "", "repeat", "repeat", "=1+1", " 世界 🧮 _x0041_ ", "_x0001F9EE_", "line\r\n\tnext", new string('x', 300)];
        var attributes = "table:allow-empty-cell=\"false\"";
        if (display is not null) { attributes += " table:display-list=\"" + display + "\""; }
        var messages = "<table:help-message table:display=\"true\" table:title=\"Choice\"><text:p>Original prompt.</text:p></table:help-message>"
            + "<table:error-message table:display=\"true\" table:message-type=\"warning\"><text:p>Original error.</text:p></table:error-message>";
        using var input = SpreadsheetValidationTests.Source(Rule(Condition("of:", values), attributes, messages), "<table:table-row>" + Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var validation = SpreadsheetValidationTests.Single(zip);
            Assert.Equal("list", (string?)validation.Attribute("type"));
            Assert.Equal("A1", (string?)validation.Attribute("sqref"));
            Assert.Equal("0", (string?)validation.Attribute("allowBlank"));
            Assert.Equal(suppressDropdown, (string?)validation.Attribute("showDropDown"));
            Assert.Equal("1", (string?)validation.Attribute("showInputMessage"));
            Assert.Equal("1", (string?)validation.Attribute("showErrorMessage"));
            Assert.Equal("Original prompt.", (string?)validation.Attribute("prompt"));
            Assert.Equal("warning", (string?)validation.Attribute("errorStyle"));
            Assert.Equal("Original error.", (string?)validation.Attribute("error"));
            Assert.Equal(values, ReadList(zip, validation));
            Assert.Equal(Original, XmlConvert.DecodeName(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Single().Value));
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("of:")]
    [InlineData("calc:")]
    public async Task AColonInsideALiteralDoesNotBecomeANamespaceQualifier(string prefix)
    {
        string[] values = ["https://example.invalid/a:b", "tail"];
        using var input = SpreadsheetValidationTests.Source(Rule(Condition(prefix, values), "xmlns:calc=\"urn:oasis:names:tc:opendocument:xmlns:of:1.2\"", ""),
            "<table:table-row>" + Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(values, ReadList(zip, SpreadsheetValidationTests.Single(zip))));
    }

    [Fact]
    public async Task HelperIdentitiesCannotCollideWithLaterSheetsOrLocalAndGlobalNames()
    {
        var definitions = "<table:content-validations>" + Rule(Condition("of:", ["One", "Two"]), "", "") + "</table:content-validations>";
        var local = "<table:named-expressions><table:named-expression table:name=\"_odsooxList2\" table:expression=\"of:=8\" table:base-cell-address=\"Entry.A1\"/></table:named-expressions>";
        var first = "<table:table table:name=\"Entry\"><table:table-column/><table:table-row>" + Cell + "</table:table-row>" + local + "</table:table>";
        var others = "<table:table table:name=\"_OdsOoxValidation\"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>"
            + "<table:table table:name=\"_odsooxvalidation2\"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>";
        var global = "<table:named-expressions><table:named-expression table:name=\"_OdsOoxList1\" table:expression=\"of:=7\" table:base-cell-address=\"Entry.A1\"/></table:named-expressions>";
        using var input = SpreadsheetStyleTests.Package("", "", definitions + first + others + global);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = Read(zip, "xl/workbook.xml");
            var sheets = book.Descendants(S + "sheet").ToArray();
            Assert.Equal(["Entry", "_OdsOoxValidation", "_odsooxvalidation2"], sheets.Take(3).Select(s => (string?)s.Attribute("name")));
            Assert.Equal(4, sheets.Length);
            Assert.Equal(4, sheets.Select(s => (string?)s.Attribute("name")).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var names = book.Descendants(S + "definedName").ToArray();
            Assert.Equal("7", names.Single(n => (string?)n.Attribute("name") == "_OdsOoxList1").Value);
            var sourceLocal = names.Single(n => (string?)n.Attribute("name") == "_odsooxList2");
            Assert.Equal("8", sourceLocal.Value); Assert.Equal("0", (string?)sourceLocal.Attribute("localSheetId"));
            var validation = SpreadsheetValidationTests.Single(zip);
            var nativeName = Assert.IsType<string>(validation.Element(S + "formula1")?.Value);
            Assert.DoesNotContain(nativeName, new[] { "_OdsOoxList1", "_odsooxList2" }, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(["One", "Two"], ReadList(zip, validation));
        });
    }

    internal static string Condition(string prefix, IReadOnlyList<string> values) => prefix + "cell-content-is-in-list("
        + string.Join(';', values.Select(s => "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"")) + ")";

    [Fact]
    public async Task ListSourcesDoNotCaptureAnExistingUndefinedFormulaName()
    {
        using var input = SpreadsheetValidationTests.Source(Rule(Condition("of:", ["One", "Two"]), "", ""),
            "<table:table-row>" + Cell + "<table:table-cell table:formula=\"of:=_OdsOoxList1\" office:value-type=\"float\" office:value=\"99\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray();
            Assert.Equal("_OdsOoxList1", cells[1].Element(S + "f")?.Value); Assert.Equal("99", cells[1].Element(S + "v")?.Value);
            Assert.DoesNotContain(Read(zip, "xl/workbook.xml").Descendants(S + "definedName"), n =>
                string.Equals((string?)n.Attribute("name"), "_OdsOoxList1", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(["One", "Two"], ReadList(zip, SpreadsheetValidationTests.Single(zip)));
        });
    }

    [Theory]
    [InlineData("formula")]
    [InlineData("name")]
    [InlineData("hyperlink")]
    [InlineData("three-dimensional")]
    public async Task ListSourcesCannotMakeOriginallyMissingWorksheetsResolve(string reference)
    {
        const string missing = "_OdsOoxValidation";
        var rule = Rule(Condition("of:", ["One", "Two"]), "", "");
        var formula = reference == "three-dimensional" ? "of:=SUM([$'Entry'.$A$1:$'_OdsOoxValidation'.$A$1])" : "of:=[$'_OdsOoxValidation'.$A$1]";
        var cell = reference == "hyperlink"
            ? "<table:table-cell office:value-type=\"string\"><text:p><text:a xlink:href=\"#'_OdsOoxValidation'.$A$1\">missing</text:a></text:p></table:table-cell>"
            : "<table:table-cell office:value-type=\"float\" office:value=\"99\" table:formula=\"" + formula + "\"/>";
        var names = reference == "name" ? "<table:named-expressions><table:named-expression table:name=\"BrokenReference\" table:expression=\"" + formula + "\" table:base-cell-address=\"Entry.A1\"/></table:named-expressions>" : "";
        var row = "<table:table-row>" + SpreadsheetValidationTests.Cell + (reference == "name" ? "" : cell) + "</table:table-row>";
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rule + "</table:content-validations>" + SpreadsheetValidationTests.Table(row) + names);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            Assert.DoesNotContain(Read(zip, "xl/workbook.xml").Descendants(S + "sheet"), s => string.Equals((string?)s.Attribute("name"), missing, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(["One", "Two"], ReadList(zip, SpreadsheetValidationTests.Single(zip)));
            if (reference == "name") { Assert.Equal("INDEX(0,2,1)", Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "BrokenReference").Value); }
            else if (reference == "hyperlink") { Assert.Contains(missing, (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(S + "hyperlink").Single().Attribute("location") ?? ""); }
            else { Assert.Equal(reference == "three-dimensional" ? "SUM(#NAME?)" : "INDEX(0,2,1)", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Single().Value); }
        });
    }

    [Fact]
    public async Task AnUnusedLiteralListDoesNotAddNativeDataSheetsOrNames()
    {
        var row = "<table:table-row><table:table-cell/></table:table-row>";
        using var input = SpreadsheetValidationTests.Source(Rule(Condition("of:", ["unused", "values"]), "", ""), row);
        using var plain = SpreadsheetStyleTests.Package("", "", SpreadsheetValidationTests.Table(row));
        using var actual = await SpreadsheetFormulaTests.Convert(input); using var expected = await SpreadsheetFormulaTests.Convert(plain);
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Fact]
    public async Task RepeatedBlankListBindingsKeepCompactRangesAndShareOneSource()
    {
        using var input = SpreadsheetValidationTests.Source(Rule(Condition("of:", ["One", "Two"]), "", ""),
            "<table:table-row table:number-rows-repeated=\"1048576\"><table:table-cell table:content-validation-name=\"Rule\" table:number-columns-repeated=\"16384\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var validation = SpreadsheetValidationTests.Single(zip); Assert.Equal("A1:XFD1048576", (string?)validation.Attribute("sqref"));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row"));
            Assert.Equal(["One", "Two"], ReadList(zip, validation));
            Assert.Equal(2, Read(zip, "xl/workbook.xml").Descendants(S + "sheet").Count());
            Assert.Single(Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        });
    }

    [Fact]
    public async Task SortedPresentationRequiresLossPermissionAndKeepsEveryOriginalEntry()
    {
        var rule = Rule(Condition("of:", ["b", "a", "β"]), "table:display-list=\"sort-ascending\"", "");
        var row = "<table:table-row>" + Cell + "</table:table-row>";
        using var strict = SpreadsheetValidationTests.Source(rule, row); using var strictOutput = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, strictOutput, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure); Assert.Equal(0, budget.Current);
        using var input = SpreadsheetValidationTests.Source(rule, row); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output);
        Assert.Equal(["b", "a", "β"], ReadList(zip, SpreadsheetValidationTests.Single(zip)));
        Assert.Equal(Original, XmlConvert.DecodeName(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Single().Value));
    }

    [Theory]
    [InlineData("[$Entry.$E$1]", "table:base-cell-address=\"$Entry.$A$1\"")]
    [InlineData("[.$E$1]", "")]
    [InlineData("[.E1:.E1]", "table:base-cell-address=\"$Entry.$A$1\"")]
    [InlineData("[.E1:.E1]", "")]
    public async Task SortedDirectSingleCellReusesTheNativeList(string expression, string basis)
    {
        using var sortedSource = Source("sort-ascending");
        using var unsortedSource = Source("unsorted");
        using var sorted = await SpreadsheetFormulaTests.Convert(sortedSource);
        using var unsorted = await SpreadsheetFormulaTests.Convert(unsortedSource);
        Assert.Equal(unsorted.ToArray(), sorted.ToArray());
        await SpreadsheetFormulaTests.Validate(sorted);

        using var zip = new ZipArchive(sorted, ZipArchiveMode.Read, true);
        var validation = SpreadsheetValidationTests.Single(zip);
        Assert.Equal("list", (string?)validation.Attribute("type"));
        Assert.Equal("0", (string?)validation.Attribute("showDropDown"));
        Assert.Equal(expression.StartsWith("[.E", StringComparison.Ordinal) ? "E1" : "$E$1",
            validation.Element(S + "formula1")?.Value);

        MemoryStream Source(string mode) => SpreadsheetValidationTests.Source(
            Rule("of:cell-content-is-in-list(" + expression + ")", basis + " table:display-list=\"" + mode + "\"", ""),
            "<table:table-row>" + Cell + "</table:table-row>");
    }

    [Theory]
    [InlineData("$Entry.$B$2", false, true)]
    [InlineData("$Source.$B$2", false, true)]
    [InlineData("$Source.$B$2:.$B$2", false, true)]
    [InlineData("$Source.$B$2:.$B$3", false, false)]
    [InlineData("$Source.B2", false, false)]
    [InlineData("$Source.$B$2", true, false)]
    public async Task SortedWorkbookNameRequiresAnUnshadowedFixedSingleCell(string address, bool shadowed, bool supported)
    {
        using var sortedSource = Source("sort-ascending");
        if (!supported)
        {
            var refusal = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(sortedSource));
            Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
            Assert.Equal("Sorted validation-list presentation is not mapped; original list order is retained.", refusal.Diagnostic.Message);
            return;
        }

        using var unsortedSource = Source("unsorted");
        using var sorted = await SpreadsheetFormulaTests.Convert(sortedSource);
        using var unsorted = await SpreadsheetFormulaTests.Convert(unsortedSource);
        Assert.Equal(unsorted.ToArray(), sorted.ToArray());
        await SpreadsheetFormulaTests.Validate(sorted);

        using var zip = new ZipArchive(sorted, ZipArchiveMode.Read, true);
        var validation = SpreadsheetValidationTests.Single(zip);
        Assert.Equal("0", (string?)validation.Attribute("showDropDown"));
        Assert.Equal("'Entry'!_OdsOox.ValidationRange1", validation.Element(S + "formula1")?.Value);
        Assert.Contains(Read(zip, "xl/workbook.xml").Descendants(S + "definedName"),
            name => (string?)name.Attribute("name") == "Choices");
        Assert.Equal(2, Read(zip, "xl/workbook.xml").Descendants(S + "sheet").Count());

        MemoryStream Source(string mode)
        {
            var rule = Rule("of:cell-content-is-in-list(Choices)",
                $"table:base-cell-address=\"$Entry.$A$1\" table:display-list=\"{mode}\"", "");
            var global = Formulas(address);
            var local = shadowed ? Formulas("$Source.$C$2") : "";
            var row = "<table:table-row>" + Cell + "</table:table-row>";
            var other = "<table:table table:name=\"Source\"><table:table-row><table:table-cell/></table:table-row>"
                + local + "</table:table>";
            return SpreadsheetStyleTests.Package("", "",
                "<table:content-validations>" + rule + "</table:content-validations>"
                + SpreadsheetValidationTests.Table(row) + other + global);
        }

        static string Formulas(string range) => "<table:named-expressions>"
            + $"<table:named-range table:name=\"Choices\" table:base-cell-address=\"$Entry.$A$1\" table:cell-range-address=\"{range}\"/>"
            + "</table:named-expressions>";
    }

    [Theory]
    [InlineData(1, "$Source.$B$2", null, true)]
    [InlineData(2, "$Source.$B$2", null, true)]
    [InlineData(64, "$Source.$B$2", null, true)]
    [InlineData(65, "$Source.$B$2", null, false)]
    [InlineData(2, "$Source.$B$2:.$B$3", null, false)]
    [InlineData(2, "$Source.B2", null, false)]
    [InlineData(2, "$Source.$B$2", "Offer1", false)]
    [InlineData(2, "$Source.$B$2", "Offer2", false)]
    [InlineData(2, "$Source.$B$2", "Choices", false)]
    public async Task SortedWorkbookAliasKeepsItsLiveSingletonNameChain(int hops, string address, string? shadow, bool supported)
    {
        using var sortedSource = Source("sort-ascending");
        if (!supported)
        {
            var refusal = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(sortedSource));
            Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
            Assert.Equal("Sorted validation-list presentation is not mapped; original list order is retained.", refusal.Diagnostic.Message);
            return;
        }

        using var unsortedSource = Source("unsorted");
        using var sorted = await SpreadsheetFormulaTests.Convert(sortedSource);
        using var unsorted = await SpreadsheetFormulaTests.Convert(unsortedSource);
        Assert.Equal(unsorted.ToArray(), sorted.ToArray());
        await SpreadsheetFormulaTests.Validate(sorted);

        using var zip = new ZipArchive(sorted, ZipArchiveMode.Read, true);
        var validation = SpreadsheetValidationTests.Single(zip);
        Assert.Equal("list", (string?)validation.Attribute("type"));
        Assert.Equal("0", (string?)validation.Attribute("showDropDown"));
        Assert.Equal("'Entry'!_OdsOox.ValidationRange1", validation.Element(S + "formula1")?.Value);
        var workbook = Read(zip, "xl/workbook.xml");
        Assert.Equal(2, workbook.Descendants(S + "sheet").Count());
        var names = workbook.Descendants(S + "definedName").ToDictionary(name => (string)name.Attribute("name")!, name => name.Value);
        Assert.Equal("Offer1", names["_OdsOox.ValidationRange1"]);
        Assert.Equal("'Source'!$B$2", names["Choices"]);
        for (var hop = 1; hop <= hops; hop++)
        {
            Assert.Equal(Next(hop), names[$"Offer{hop}"]);
        }

        string Next(int hop) => hop == hops ? "Choices" : $"Offer{hop + 1}";

        MemoryStream Source(string mode)
        {
            var names = string.Concat(Enumerable.Range(1, hops).Select(hop =>
                $"""<table:named-expression table:name="Offer{hop}" table:base-cell-address="$Entry.$A$1" table:expression="{Next(hop)}"/>"""));
            var local = shadow is null ? "" : $"""
                <table:named-expressions><table:named-range table:name="{shadow}" table:base-cell-address="$Source.$A$1"
                  table:cell-range-address="$Source.$C$2"/></table:named-expressions>
                """;
            var input = SpreadsheetStyleTests.Package("", "", $$"""
                <table:content-validations>
                  <table:content-validation table:name="Rule" table:base-cell-address="$Entry.$A$1"
                    table:condition="of:cell-content-is-in-list(Offer1)" table:display-list="{{mode}}"/>
                </table:content-validations>
                <table:table table:name="Entry"><table:table-row>{{Cell}}</table:table-row></table:table>
                <table:table table:name="Source"><table:table-row><table:table-cell/></table:table-row>{{local}}</table:table>
                <table:named-expressions>
                  <table:named-range table:name="Choices" table:base-cell-address="$Entry.$A$1" table:cell-range-address="{{address}}"/>
                  {{names}}
                </table:named-expressions>
                """);
            MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
            return input;
        }
    }

    [Theory]
    [InlineData(0, "$Source.$B$2", "local", true)]
    [InlineData(1, "$Entry.$B$2", "local", true)]
    [InlineData(3, "$Source.$B$2", "local", true)]
    [InlineData(4, "$Source.$B$2", "local", false)]
    [InlineData(1, "$Source.$B$2:.$B$3", "local", false)]
    [InlineData(1, "$Source.B2", "local", false)]
    [InlineData(2, "$Source.$B$2", "forward", false)]
    [InlineData(2, "$Source.$B$2", "workbook-hop", false)]
    [InlineData(2, "$Source.$B$2", "peer-hop", false)]
    public async Task SortedWorksheetNameKeepsAnEditableSingleCell(int hops, string address, string ownership, bool supported)
    {
        const string origin = "$Entry.$A$1";
        var choice = hops == 0 ? "Anchor" : $"Offer{hops}";
        var names = Enumerable.Range(1, hops).Select(index =>
        {
            var next = index == 1 ? "Anchor" : $"Offer{index - 1}";
            if (ownership == "peer-hop" && index == 1) { next = "$Peer.Anchor"; }
            return $"""<table:named-expression table:name="Offer{index}" table:base-cell-address="{origin}" table:expression="{next}"/>""";
        }).ToArray();
        var anchor = $"""<table:named-range table:name="Anchor" table:base-cell-address="{origin}" table:cell-range-address="{address}"/>""";
        var local = ownership switch
        {
            "forward" => string.Concat(names.Reverse()) + anchor,
            "workbook-hop" => string.Concat(names),
            _ => anchor + string.Concat(names)
        };
        var rule = Rule($"of:cell-content-is-in-list({choice})",
            """table:base-cell-address="$Entry.$A$1" table:display-list="sort-ascending" """, "");
        using var source = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>{{rule}}</table:content-validations>
            <table:table table:name="Entry"><table:table-row>{{Cell}}</table:table-row>
              <table:named-expressions>{{local}}</table:named-expressions>
            </table:table>
            <table:table table:name="Source"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Peer"><table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Anchor" table:base-cell-address="$Peer.$A$1" table:cell-range-address="$Source.$E$2"/>
              </table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="Anchor" table:base-cell-address="{{origin}}" table:cell-range-address="$Source.$C$2"/>
              <table:named-range table:name="Offer1" table:base-cell-address="{{origin}}" table:cell-range-address="$Source.$D$2"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        const string worksheetWarning = "A worksheet-local sorted list retains its single-cell binding. Calc can accept numeric zero and existing errors with a blank source cell where Excel rejects them. Calc can remove worksheet qualifiers on XLSX save, causing Excel to reject valid choices after reopening.";
        var refusal = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
        Assert.Equal(supported ? worksheetWarning :
            "Sorted validation-list presentation is not mapped; original list order is retained.", refusal.Diagnostic.Message);
        if (!supported) { return; }

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(worksheetWarning, Assert.Single(sink.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var validation = SpreadsheetValidationTests.Single(zip);
        Assert.Equal("0", (string?)validation.Attribute("showDropDown"));
        Assert.Equal("'Entry'!_OdsOox.ValidationRange1", validation.Element(S + "formula1")?.Value);
        var definitions = Read(zip, "xl/workbook.xml").Descendants(S + "definedName");
        var entry = definitions.Where(name => (string?)name.Attribute("localSheetId") == "0")
            .ToDictionary(name => (string)name.Attribute("name")!, name => name.Value);
        Assert.Equal($"'Entry'!{choice}", entry["_OdsOox.ValidationRange1"]);
        Assert.Equal(address.StartsWith("$Entry", StringComparison.Ordinal) ? "'Entry'!$B$2" : "'Source'!$B$2", entry["Anchor"]);
        for (var index = 1; index <= hops; index++)
        {
            Assert.Equal(index == 1 ? "'Entry'!Anchor" : $"'Entry'!Offer{index - 1}", entry[$"Offer{index}"]);
        }
        Assert.Contains(definitions, name => (string?)name.Attribute("name") == "Anchor"
            && name.Attribute("localSheetId") is null && name.Value == "'Source'!$C$2");
    }


    [Theory]
    [InlineData("[.$E$1:.$E$6]", "")]
    [InlineData("[.$E1:.$E$1]", "table:base-cell-address=\"$Entry.$A$1\"")]
    [InlineData("[.$E1:.$E$1]", "")]
    [InlineData("[.$E:.$E]", "")]
    [InlineData("Choices", "")]
    [InlineData("\"pear\"", "")]
    public async Task SortedListsWithOtherSourcesRetainThePresentationDiagnostic(string expression, string basis)
    {
        var rule = Rule("of:cell-content-is-in-list(" + expression + ")", basis + " table:display-list=\"sort-ascending\"", "");
        using var input = SpreadsheetValidationTests.Source(rule, "<table:table-row>" + Cell + "</table:table-row>");
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("Sorted validation-list presentation is not mapped; original list order is retained.", error.Diagnostic.Message);
    }

    [Theory]
    [InlineData("cell-content-is-in-list()")]
    [InlineData("cell-content-is-in-list(\"one\",\"two\")")]
    [InlineData("cell-content-is-in-list(One;Two)")]
    [InlineData("cell-content-is-in-list(\"unterminated)")]
    [InlineData("cell-content-is-in-list(\"one\";)")]
    [InlineData("cell-content-is-in-list(\"one\") or is-true-formula(TRUE())")]
    public async Task UnmappedListSyntaxIsDiagnosedWithoutInventingAList(string condition)
    {
        var row = "<table:table-row>" + Cell + "</table:table-row>"; var rule = Rule(condition, "", "");
        using var strict = SpreadsheetValidationTests.Source(rule, row); using var strictOutput = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, strictOutput, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        using var input = SpreadsheetValidationTests.Source(rule, row); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(2, sink.Diagnostics.Count); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output);
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Single(Read(zip, "xl/workbook.xml").Descendants(S + "sheet"));
        Assert.Equal(Original, XmlConvert.DecodeName(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Single().Value));
    }

    [Theory]
    [InlineData(32767, true)]
    [InlineData(32768, false)]
    public async Task NativeEntryBoundsCountDecodedCharactersAndNeverTruncate(int length, bool supported)
    {
        var value = new string('"', length);
        using var input = SpreadsheetValidationTests.Source(Rule(Condition("of:", [value]), "", ""), "<table:table-row>" + Cell + "</table:table-row>");
        if (supported) { await SpreadsheetCommentTests.Check(input, zip => Assert.Equal([value], ReadList(zip, SpreadsheetValidationTests.Single(zip)))); }
        else
        {
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, failure.Diagnostic.Code); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("no", "true", "stop", "Lookup", 48, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 49, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 96, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 97, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 256, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 257, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 1_024, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 1_025, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 16_384, true, true, true, false)]
    [InlineData("no", "true", "stop", "Lookup", 4, true, true, true, true)]
    [InlineData("no", "true", "stop", "Lookup", 49, true, true, true, true)]
    [InlineData("no", "false", "stop", "Lookup", 4, true, true, false, true)]
    [InlineData("none", "true", "stop", "Lookup", 3, true, true, false, false)]
    [InlineData("no", "false", "stop", "Lookup", 3, true, true, false, false)]
    [InlineData("no", "true", "warning", "Lookup", 3, true, true, false, false)]
    [InlineData("no", "true", "stop", "Entry", 3, true, true, false, false)]
    [InlineData("no", "true", "stop", "Lookup", 3, false, true, false, false)]
    [InlineData("none", "true", "stop", "Lookup", 3, true, false, false, false)]
    public async Task CalcHiddenForeignVectorKeepsTypedMembershipOnlyWithinItsReserve(
        string visibility, string allowEmpty, string alert, string owner, int count, bool automatic, bool calc, bool projected, bool horizontal)
    {
        var last = horizontal ? count == 4 ? "$D$2" : "$AW$2" : $"$A${count + 1}";
        var definition = Rule($"of:cell-content-is-in-list([${owner}.$A$2:.{last}])",
            $"""table:display-list="{visibility}" table:base-cell-address="Entry.A1" table:allow-empty-cell="{allowEmpty}" """,
            $"""<table:error-message table:display="true" table:message-type="{alert}" table:title="Entry"><text:p>Rejected</text:p></table:error-message>""");
        const string bindings = """
            <table:table-row table:number-rows-repeated="3">
              <table:table-cell table:content-validation-name="Rule" table:number-columns-repeated="2"/>
            </table:table-row>
            """;
        const string lookup = """
            <table:table table:name="Lookup">
              <table:table-row><table:table-cell office:value-type="string"><text:p>first</text:p></table:table-cell></table:table-row>
              <table:table-row><table:table-cell office:value-type="float" office:value="0"/></table:table-row>
            </table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + definition
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(bindings) + lookup);
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        if (!automatic)
        {
            SpreadsheetViewTests.WithSettings(input, """
                <o:document-settings xmlns:o="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                  xmlns:c="urn:oasis:names:tc:opendocument:xmlns:config:1.0" xmlns:v="http://openoffice.org/2004/office" o:version="1.3">
                  <o:settings><c:config-item-set c:name="v:configuration-settings">
                    <c:config-item c:name="AutoCalculate" c:type="boolean">false</c:config-item>
                  </c:config-item-set></o:settings>
                </o:document-settings>
                """);
        }

        XNamespace extended = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        XNamespace excel = "http://schemas.microsoft.com/office/excel/2006/main";
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = Read(zip, "xl/workbook.xml");
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Empty(sheet.Descendants(S + "c"));
        if (!projected)
        {
            Assert.Equal(2, book.Descendants(S + "sheet").Count());
            Assert.Empty(sheet.Descendants(extended + "dataValidation"));
            Assert.Equal("list", (string?)SpreadsheetValidationTests.Single(zip).Attribute("type"));
            Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("rejects nonempty entries", StringComparison.Ordinal));
            return;
        }

        Assert.Equal("auto", (string?)book.Descendants(S + "calcPr").Single().Attribute("calcMode"));
        Assert.Equal("1", (string?)book.Descendants(S + "calcPr").Single().Attribute("fullCalcOnLoad"));
        var helper = Assert.Single(book.Descendants(S + "sheet"), el => (string?)el.Attribute("state") == "veryHidden");
        var helperName = (string?)helper.Attribute("name");
        var validation = Assert.Single(sheet.Descendants(extended + "dataValidation"));
        Assert.Equal("custom", (string?)validation.Attribute("type"));
        Assert.Equal("1", (string?)validation.Attribute("allowBlank"));
        Assert.Equal("stop", (string?)validation.Attribute("errorStyle"));
        Assert.Equal("Entry", (string?)validation.Attribute("errorTitle"));
        Assert.Equal("Rejected", (string?)validation.Attribute("error"));
        Assert.Null(validation.Attribute("showDropDown"));
        Assert.Equal("A1:B3", validation.Element(excel + "sqref")?.Value);
        var formula = Assert.Single(validation.Descendants(excel + "f")).Value;
        var reserve = count switch
        {
            <= 48 => 48,
            <= 96 => 96,
            <= 256 => 256,
            <= 1_024 => 1_024,
            _ => 16_384
        };
        var guard = reserve + 1;
        Assert.StartsWith("IF(ISBLANK(INDEX($1:$1048576,ROW(),COLUMN())),TRUE(),", formula, StringComparison.Ordinal);
        Assert.Contains($"INDEX('{helperName}'!$G$1:$G${reserve},0,1)", formula);
        Assert.Contains($"INDEX('{helperName}'!$H$1:$H${reserve},0,1)", formula);
        var tracksEmptyMembers = horizontal || reserve > 1_024;
        Assert.Contains(tracksEmptyMembers ? $"'{helperName}'!$H${guard}" : $"NOT(ISERROR('{helperName}'!$G${guard}))",
            formula);
        Assert.Contains($"IF('{helperName}'!$G${guard},FALSE()", formula);
        Assert.Empty(book.Descendants(S + "definedName"));
        var tracked = Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "c").ToDictionary(c => (string)c.Attribute("r")!);
        Assert.Equal(2 * reserve + (tracksEmptyMembers ? 2 : 1), tracked.Count);
        var coordinates = horizontal ? $"1,{reserve}" : $"{reserve},1";
        var address = $"'Lookup'!$A$2:{last}";
        var span = horizontal ? "COLUMNS" : "ROWS";
        Assert.Contains($"ISTEXT(INDEX({address},{coordinates}))", tracked[$"G{reserve}"].Element(S + "f")?.Value ?? "");
        Assert.Contains($"ISLOGICAL(INDEX({address},{coordinates}))", tracked[$"H{reserve}"].Element(S + "f")?.Value ?? "");
        Assert.Equal($"{span}({address})>{reserve}", tracked[$"G{guard}"].Element(S + "f")?.Value);
        if (tracksEmptyMembers)
        {
            Assert.Equal($"COUNTBLANK({address})>0", tracked[$"H{guard}"].Element(S + "f")?.Value);
        }
        else { Assert.False(tracked.ContainsKey($"H{guard}")); }
        Assert.Contains($"reserves {reserve} live entries", Assert.Single(sink.Diagnostics,
            d => d.Message.Contains("rejects nonempty entries", StringComparison.Ordinal)).Message);
    }

    [Fact]
    public async Task CalcTallForeignColumnsShareTypedSpillsBesideALegacyVector()
    {
        const string definitions = """
            <table:content-validations>
              <table:content-validation table:name="Tall" table:condition="of:cell-content-is-in-list([$Lookup.$A$2:.$A$16386])"
                  table:display-list="no" table:base-cell-address="Entry.A1" table:allow-empty-cell="true">
                <table:error-message table:display="true" table:message-type="stop"/>
              </table:content-validation>
              <table:content-validation table:name="Short" table:condition="of:cell-content-is-in-list([$Lookup.$B$2:.$B$49])"
                  table:display-list="no" table:base-cell-address="Entry.C1" table:allow-empty-cell="true">
                <table:error-message table:display="true" table:message-type="stop"/>
              </table:content-validation>
            </table:content-validations>
            """;
        const string bindings = """
            <table:table-row>
              <table:table-cell table:content-validation-name="Tall" table:number-columns-repeated="2"/>
              <table:table-cell table:content-validation-name="Short"/>
            </table:table-row>
            """;
        const string lookup = """
            <table:table table:name="Lookup">
              <table:table-row><table:table-cell office:value-type="float" office:value="1"/></table:table-row>
            </table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", definitions + SpreadsheetValidationTests.Table(bindings) + lookup);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.NotNull(zip.GetEntry("xl/metadata.xml"));
        var workbook = Read(zip, "xl/workbook.xml");
        var helper = Assert.Single(workbook.Descendants(S + "sheet"), el => (string?)el.Attribute("state") == "veryHidden");
        var helperName = (string?)helper.Attribute("name");
        XNamespace extended = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        XNamespace excel = "http://schemas.microsoft.com/office/excel/2006/main";
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(extended + "dataValidation")
            .ToDictionary(rule => rule.Element(excel + "sqref")?.Value ?? "", rule => Assert.Single(rule.Descendants(excel + "f")).Value);
        Assert.Equal(2, rules.Count);
        Assert.Contains($"_xlfn.ANCHORARRAY('{helperName}'!$G$1)", rules["A1:B1"]);
        Assert.Contains($"_xlfn.ANCHORARRAY('{helperName}'!$H$1)", rules["A1:B1"]);
        Assert.Contains("!$I$1", rules["A1:B1"]);
        Assert.Contains("!$J$1:$J$48", rules["C1"]);

        var cells = Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "c")
            .ToDictionary(cell => (string?)cell.Attribute("r") ?? "");
        const string large = "'Lookup'!$A$2:$A$16386";
        foreach (var column in new[] { "G", "H" })
        {
            var cell = cells[column + "1"];
            Assert.Equal("1", (string?)cell.Attribute("cm"));
            var formula = Assert.Single(cell.Elements(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal(column + "1:" + column + "16385", (string?)formula.Attribute("ref"));
            Assert.Contains(large, formula.Value);
            Assert.DoesNotContain(column + "2", cells.Keys);
        }
        Assert.Equal($"COUNTBLANK({large})>0", cells["I1"].Element(S + "f")?.Value);
        Assert.DoesNotContain("I2", cells.Keys);
        Assert.Equal("ROWS('Lookup'!$B$2:$B$49)>48", cells["J49"].Element(S + "f")?.Value);
        Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("needs dynamic arrays in Excel", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CalcHiddenForeignColumnsKeepIndependentReservesOnOneHelperSheet()
    {
        const string definitions = """
            <table:content-validations>
              <table:content-validation table:name="Small" table:condition="of:cell-content-is-in-list([$Lookup.$A$2:.$A$49])"
                  table:display-list="no" table:base-cell-address="Entry.A1" table:allow-empty-cell="true">
                <table:error-message table:display="true" table:message-type="stop"/>
              </table:content-validation>
              <table:content-validation table:name="Wide" table:condition="of:cell-content-is-in-list([$Lookup.$A$2:.$A$50])"
                  table:display-list="no" table:base-cell-address="Entry.B1" table:allow-empty-cell="true">
                <table:error-message table:display="true" table:message-type="stop"/>
              </table:content-validation>
              <table:content-validation table:name="Large" table:condition="of:cell-content-is-in-list([$Lookup.$A$2:.$A$257])"
                  table:display-list="no" table:base-cell-address="Entry.C1" table:allow-empty-cell="true">
                <table:error-message table:display="true" table:message-type="stop"/>
              </table:content-validation>
            </table:content-validations>
            """;
        const string bindings = """
            <table:table-row>
              <table:table-cell table:content-validation-name="Small"/>
              <table:table-cell table:content-validation-name="Wide"/>
              <table:table-cell table:content-validation-name="Large"/>
            </table:table-row>
            """;
        const string lookup = """
            <table:table table:name="Lookup">
              <table:table-row><table:table-cell office:value-type="float" office:value="1"/></table:table-row>
            </table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", definitions + SpreadsheetValidationTests.Table(bindings) + lookup);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = Read(zip, "xl/workbook.xml");
        Assert.Single(workbook.Descendants(S + "sheet"), el => (string?)el.Attribute("state") == "veryHidden");
        XNamespace extended = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        XNamespace excel = "http://schemas.microsoft.com/office/excel/2006/main";
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(extended + "dataValidation")
            .ToDictionary(rule => rule.Element(excel + "sqref")?.Value ?? "", rule => Assert.Single(rule.Descendants(excel + "f")).Value);
        Assert.Equal(3, rules.Count);
        Assert.Contains("!$G$1:$G$48", rules["A1"]);
        Assert.Contains("!$G$49", rules["A1"]);
        Assert.Contains("!$I$1:$I$96", rules["B1"]);
        Assert.Contains("!$I$97", rules["B1"]);
        Assert.Contains("!$K$1:$K$256", rules["C1"]);
        Assert.Contains("!$K$257", rules["C1"]);

        var cells = Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "c")
            .ToDictionary(cell => (string?)cell.Attribute("r") ?? "", cell => cell.Element(S + "f")?.Value);
        Assert.Equal(803, cells.Count);
        Assert.Equal("ROWS('Lookup'!$A$2:$A$49)>48", cells["G49"]);
        Assert.DoesNotContain("H49", cells.Keys);
        Assert.DoesNotContain("G50", cells.Keys);
        Assert.Contains("INDEX('Lookup'!$A$2:$A$50,49,1)", cells["I49"]);
        Assert.Contains("ISLOGICAL(INDEX('Lookup'!$A$2:$A$50,96,1))", cells["J96"]);
        Assert.Equal("ROWS('Lookup'!$A$2:$A$50)>96", cells["I97"]);
        Assert.DoesNotContain("J97", cells.Keys);
        Assert.Contains("INDEX('Lookup'!$A$2:$A$257,97,1)", cells["K97"]);
        Assert.Contains("ISLOGICAL(INDEX('Lookup'!$A$2:$A$257,256,1))", cells["L256"]);
        Assert.Equal("ROWS('Lookup'!$A$2:$A$257)>256", cells["K257"]);
        Assert.DoesNotContain("L257", cells.Keys);
        Assert.Collection(sink.Diagnostics,
            d => Assert.Contains("reserves 48 live entries", d.Message),
            d => Assert.Contains("reserves 96 live entries", d.Message),
            d => Assert.Contains("reserves 256 live entries", d.Message));
    }

    [Theory]
    [InlineData(" no ", "")]
    [InlineData("no", " ")]
    public async Task CalcHiddenForeignColumnReservesItsHelperBeforeReadingLaterSheets(string visibility, string argumentSpace)
    {
        var definition = Rule($"of:cell-content-is-in-list({argumentSpace}[$Lookup.$A$2:.$A$3])",
            $"""table:display-list="{visibility}" table:base-cell-address="Entry.A1" table:allow-empty-cell=" true " """,
            """<table:error-message table:display="true" table:message-type="stop"><text:p>Rejected</text:p></table:error-message>""");
        const string lookup = """
            <table:table table:name="Lookup">
              <table:table-row>
                <table:table-cell table:formula="of:=IFERROR([$_OdsOoxTemporal.$A$1];-77)" office:value-type="float" office:value="-77"/>
                <table:table-cell office:value-type="string"><text:p><text:a xmlns:xlink="http://www.w3.org/1999/xlink" xlink:type="simple" xlink:href="#%5FOdsOoxTemporal2.A1">Dangling</text:a></text:p></table:table-cell>
              </table:table-row>
              <table:table-row><table:table-cell office:value-type="float" office:value="2"/></table:table-row>
            </table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + definition
            + "</table:content-validations>" + SpreadsheetValidationTests.Table("<table:table-row>"
                + SpreadsheetValidationTests.Cell + "</table:table-row>") + lookup);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = Read(zip, "xl/workbook.xml");
        Assert.Equal(["Entry", "Lookup", "_OdsOoxTemporal3"], book.Descendants(S + "sheet").Select(sheet => (string?)sheet.Attribute("name")));
        var source = Read(zip, "xl/worksheets/sheet2.xml");
        Assert.Equal("'_OdsOoxTemporal2'!A1", (string?)Assert.Single(source.Descendants(S + "hyperlink")).Attribute("location"));
        XNamespace excel = "http://schemas.microsoft.com/office/excel/2006/main";
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(excel + "f"));
        Assert.Contains("INDEX('_OdsOoxTemporal3'!$G$1:$G$48,0,1)", rule.Value);
    }

    [Fact]
    public async Task CalcHiddenTransposeKeepsItsExistingListRule()
    {
        const string rule = """
            <table:content-validation table:name="Rule" table:condition="of:cell-content-is-in-list(TRANSPOSE([$Lookup.$A$2:.$A$4]))"
                table:display-list="no" table:base-cell-address="Entry.A1" table:allow-empty-cell="true">
              <table:error-message table:display="true" table:message-type="stop"><text:p>Rejected</text:p></table:error-message>
            </table:content-validation>
            """;
        const string lookup = """
            <table:table table:name="Lookup"><table:table-row><table:table-cell office:value-type="float" office:value="2"/></table:table-row></table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table("<table:table-row>"
                + SpreadsheetValidationTests.Cell + "</table:table-row>") + lookup);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            Assert.Equal(2, Read(zip, "xl/workbook.xml").Descendants(S + "sheet").Count());
            Assert.Equal("list", (string?)SpreadsheetValidationTests.Single(zip).Attribute("type"));
        });
    }

    internal static string Rule(string condition, string attributes, string children) =>
        "<table:content-validation table:name=\"Rule\" table:condition=\"" + SecurityElement.Escape(condition)
            .Replace("\r", "&#xD;", StringComparison.Ordinal).Replace("\n", "&#xA;", StringComparison.Ordinal).Replace("\t", "&#x9;", StringComparison.Ordinal)
        + "\" " + attributes + ">" + children + "</table:content-validation>";

    internal static string[] ReadList(ZipArchive zip, XElement validation)
    {
        var book = Read(zip, "xl/workbook.xml");
        var formula = Assert.IsType<string>(validation.Element(S + "formula1")?.Value);
        Assert.True(formula.Length <= 255);
        var definition = Assert.Single(book.Descendants(S + "definedName"), n => (string?)n.Attribute("name") == formula);
        Assert.Null(definition.Attribute("localSheetId"));
        var bang = definition.Value.LastIndexOf('!'); Assert.True(bang > 0);
        var sheetName = definition.Value[..bang].Trim('\'').Replace("''", "'", StringComparison.Ordinal);
        var sheet = Assert.Single(book.Descendants(S + "sheet"), s => (string?)s.Attribute("name") == sheetName);
        Assert.Contains((string?)sheet.Attribute("state"), new[] { "hidden", "veryHidden" });
        var relationship = Assert.Single(Read(zip, "xl/_rels/workbook.xml.rels").Descendants(P + "Relationship"),
            r => (string?)r.Attribute("Id") == (string?)sheet.Attribute(R + "id"));
        var target = new Uri(new Uri("https://package.invalid/xl/workbook.xml"), (string?)relationship.Attribute("Target") ?? "");
        var part = Read(zip, Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')));
        var endpoints = definition.Value[(bang + 1)..].Split(':'); Assert.InRange(endpoints.Length, 1, 2);
        var first = Address(endpoints[0]); var last = Address(endpoints[^1]); Assert.Equal(first.Column, last.Column);
        var cells = part.Descendants(S + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
        var values = new List<string>();
        for (var row = first.Row; row <= last.Row; row++)
        {
            var cell = cells[first.Column + row.ToString(CultureInfo.InvariantCulture)];
            Assert.Equal("inlineStr", (string?)cell.Attribute("t")); Assert.Null(cell.Element(S + "f"));
            values.Add(Regex.Replace(string.Concat(cell.Descendants(S + "t").Select(t => t.Value)), "_x([0-9A-Fa-f]{4})_",
                m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString()));
        }
        return values.ToArray();

        static (string Column, int Row) Address(string value)
        {
            value = value.Replace("$", "", StringComparison.Ordinal); var i = 0;
            while (i < value.Length && char.IsAsciiLetter(value[i])) { i++; }
            Assert.True(i > 0); return (value[..i], int.Parse(value.AsSpan(i), CultureInfo.InvariantCulture));
        }
    }

    private static XDocument Read(ZipArchive zip, string name)
    {
        using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException(name)).Open(); return XDocument.Load(stream);
    }
}
