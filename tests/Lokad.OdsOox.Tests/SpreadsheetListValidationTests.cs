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
