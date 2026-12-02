using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ValidationOperandTests
{
    [Theory]
    [InlineData("of:cell-content-is-whole-number() and cell-content() > [.A1]", "whole")]
    [InlineData("of:cell-content-is-time() and cell-content() < [.A1]", "time")]
    public async Task PreviouslyExcludedReferencesBecomeLiveNativeCriteria(string condition, string kind)
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule(condition, "", ""),
            "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal(kind, (string?)rule.Attribute("type"));
            var formula = Assert.Single(rule.Elements(s + "formula1")).Value;
            if (kind == "time")
            {
                Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
                Assert.Equal("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),1,INDEX($A$1:$XFD$1048576,ROW(),COLUMN()))", formula);
            }
            else
            {
                Assert.Equal("INDEX($A$1:$XFD$1048576,ROW(A1),COLUMN(A1))", ValidationTestFormula.Body(formula));
            }
            Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
        });
    }

    [Fact]
    public async Task ComparisonAndListBoundsKeepDistinctLiveSourcesInOneWorkbook()
    {
        var comparison = SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content() > [.$B$2]", "", "");
        var list = SpreadsheetValidationTests.Rule("cell-content-is-in-list([.$C$2:.$C$3])", "", "").Replace("table:name=\"Rule\"", "table:name=\"Choices\"", StringComparison.Ordinal);
        using var input = SpreadsheetValidationTests.Source(comparison + list, "<table:table-row>" + SpreadsheetValidationTests.Cell
            + "<table:table-cell table:content-validation-name=\"Choices\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation").ToArray();
            Assert.Equal(["decimal", "list"], rules.Select(n => (string?)n.Attribute("type")));
            Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
            Assert.Equal("$B$2", ValidationTestFormula.Body(rules[0].Element(s + "formula1")?.Value ?? ""));
            Assert.Equal("$C$2:$C$3", rules[1].Element(s + "formula1")?.Value);
        });
    }

    [Theory]
    [InlineData("[.A1:.A2]")]
    [InlineData("[.A:.B]")]
    [InlineData("[.1:.2]")]
    [InlineData("[$Entry.$A$1:$Other.$A$1]")]
    [InlineData("[Other.A1]")]
    public async Task UnqualifiedAreaExpressionAndSheetDisplacementRequireDiagnosedLoss(string operand)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(operand, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion; Assert.Equal(2, sink.Diagnostics.Count); output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation"));
                Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(SpreadsheetPrintTests.S + "definedName"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothOperandDefinitionsRefundEveryRefusedOrCanceledAdmission(bool deferred, bool cancel)
    {
        using var input = Source("[$Entry.$B$2]", deferred);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Fact]
    public async Task BothOperandsStayOwnedAcrossHeldCanceledNameWrites()
    {
        using var input = Source("[$Entry.$B$2]", true); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/workbook.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current; Assert.True(held > 2 * 1024 * 1024); cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Theory]
    [InlineData("A1")]
    [InlineData(".$A$1")]
    [InlineData("$Entry.$A")]
    [InlineData("$Missing.$A$1")]
    public async Task ReferenceOperandsRequireAnExistingSingleCellBaseInEitherPolicy(string basis)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content() > [.A1]",
                "table:base-cell-address=\"" + basis + "\"", ""), "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UndefinedNamedBoundsKeepTheirIdentityWithoutHelperCapture()
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content() > MissingThreshold", "", ""),
            "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var helper = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
            Assert.Equal("MissingThreshold", helper.Value); Assert.Equal("0", (string?)helper.Attribute("localSheetId")); Assert.NotEqual("MissingThreshold", (string?)helper.Attribute("name"));
        });
    }

    [Fact]
    public async Task UnusedReferenceBoundsDoNotCreateNamesOrCalendarDependencies()
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("cell-content-is-date() and cell-content() > [.A2]", "", ""),
            "<table:table-row><table:table-cell office:value-type=\"date\" office:date-value=\"1900-01-01\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation")); Assert.Equal("1", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "v")).Value);
        });
    }

    [Fact]
    public async Task NamedAreaBoundsRetainReferenceGeometryAndOriginalDependency()
    {
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + SpreadsheetValidationTests.Rule(
            "cell-content-is-decimal-number() and cell-content() > ThresholdArea", "", "") + "</table:content-validations>"
            + SpreadsheetValidationTests.Table("<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>")
            + "<table:named-expressions><table:named-range table:name=\"ThresholdArea\" table:cell-range-address=\"$Entry.$B$2:.$C$3\"/></table:named-expressions>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        using var intent = System.Text.Json.JsonDocument.Parse("""
            {
              "date1904": false,
              "namedReferences": {
                "calculateOnLoad": false,
                "sheets": [{"name":"Entry","cells":{}}],
                "names": [{"name":"ThresholdArea","kind":"reference","sheetMode":"fixed","targetSheet":"Entry",
                  "firstRow":{"fixed":2},"lastRow":{"fixed":3},"firstColumn":{"fixed":2},"lastColumn":{"fixed":3}}],
                "cases": ["A1"]
              },
              "liveBounds": [{"sheet":"Entry","address":"A1","type":"decimal","operator":"greaterThan",
                "allowBlank":true,"help":null,"error":null,
                "first":{"area":{"sheet":"Entry","bounds":[2,2,3,3]},"dependency":{"name":"ThresholdArea"}}}]
            }
            """);
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray()); Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ReferencedValidationExpectations.Check(path, intent.RootElement));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("whole-number", true)]
    [InlineData("whole-number", false)]
    [InlineData("date", true)]
    [InlineData("date", false)]
    [InlineData("time", true)]
    [InlineData("time", false)]
    public async Task ReferenceCriteriaKeepTheEarlyCalendarGuardInBothInputOrders(string kind, bool dateFirst)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var date = "<table:table-row><table:table-cell office:value-type=\"date\" office:date-value=\"1900-02-28\"/></table:table-row>";
            var bound = "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>";
            using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("of:cell-content-is-" + kind + "() and cell-content() > [.$B$3]", "", ""), dateFirst ? date + bound : bound + date);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Contains("date-system-aware", error.Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        }
    }

    private static MemoryStream Source(string operand, bool deferred)
        => SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + SpreadsheetValidationTests.Rule(
            "of:cell-content-is-decimal-number() and cell-content-is-between(" + operand + ",[$Entry.$B$3])", deferred ? "" : "table:base-cell-address=\"$Entry.$A$1\"", "")
            + "</table:content-validations>" + SpreadsheetValidationTests.Table("<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>"));
}

public sealed class ValidationOperandIntentFixture() : SemanticFeatureFixture(
    "validation-operands.ods.xml", "features/validation-operands-expectations.json", ["validation-operands"]) { }

public sealed class ValidationOperandIntentTests(ValidationOperandIntentFixture fixture) : IClassFixture<ValidationOperandIntentFixture>
{
    [Fact]
    public async Task SourceCoordinatesNamesScopesBothOperandsAndOriginalCellsMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "validation-operands"))); }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("second-snapshot")]
    [InlineData("caller-offset")]
    [InlineData("name-scope")]
    [InlineData("literal")]
    [InlineData("binding")]
    [InlineData("type")]
    [InlineData("operator")]
    [InlineData("date-system")]
    [InlineData("original-value")]
    [InlineData("calculation")]
    public async Task SchemaValidChangesFailLiveBoundIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetPrintTests.S; var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
                var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); var pair = Rule("H8");
                switch (mutation)
                {
                    case "snapshot": pair.Element(s + "formula1")?.SetValue("10"); break;
                    case "second-snapshot": pair.Element(s + "formula2")?.SetValue("20"); break;
                    case "caller-offset":
                        var operand = Assert.IsType<XElement>(Rule("H16:H17").Element(s + "formula1"));
                        operand.Value = ValidationTestFormula.WithBody(operand.Value, "$B$2"); break;
                    case "name-scope": Rule("H23").Element(s + "formula1")?.SetValue("Shadow"); break;
                    case "literal": Rule("H10").Element(s + "formula1")?.SetValue("1"); break;
                    case "binding": pair.SetAttributeValue("sqref", "G8"); break;
                    case "type": pair.SetAttributeValue("type", "whole"); break;
                    case "operator": pair.SetAttributeValue("operator", "notBetween"); break;
                    case "date-system": book.Root?.Element(s + "workbookPr")?.SetAttributeValue("date1904", "true"); break;
                    case "original-value": sheet.Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "B2").Element(s + "v")?.SetValue("2"); break;
                    case "calculation": book.Root?.Add(new XElement(s + "calcPr", new XAttribute("calcMode", "auto"), new XAttribute("fullCalcOnLoad", "1"))); break;
                }
                Replace("xl/workbook.xml", book); Replace("xl/worksheets/sheet1.xml", sheet);
                XElement Rule(string range) => sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == range);
                void Replace(string part, XDocument xml)
                { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "validation-operands"));
        });
    }
}
