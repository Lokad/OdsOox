using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetGroupedArgumentTests(TimeFormulaFixture time, DateFormulaFixture date)
    : IClassFixture<TimeFormulaFixture>, IClassFixture<DateFormulaFixture>
{
    [Theory]
    [InlineData("TIME", "(#)+(0)")]
    [InlineData("TIME", "((#)+(0))")]
    [InlineData("TIME", "(#)*(1)")]
    [InlineData("TIME", "(#)+((0)*(1))")]
    [InlineData("TIME", "(#)+(TIME(0;0;0))")]
    [InlineData("TIME", "(#)+(IF(\")\"=\")\";0;1))")]
    [InlineData("TIME", "(((#)))")]
    [InlineData("DATE", "(#)+(0)")]
    [InlineData("DATE", "((#)+(0))")]
    [InlineData("DATE", "(#)*(1)")]
    [InlineData("DATE", "(#)+((0)*(1))")]
    [InlineData("DATE", "(#)+(TIME(0;0;0))")]
    [InlineData("DATE", "(#)+(IF(\")\"=\")\";0;1))")]
    [InlineData("DATE", "(((#)))")]
    public async Task SiblingAndEnclosingGroupsPreserveLiveOperandsAndStaleCaches(string function, string grouping)
    {
        var original = function == "TIME" ? time.Input : date.Input;
        using var input = new MemoryStream(); input.Write(original);
        using (var package = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var content = SpreadsheetConversionTests.ReadXml(package, "content.xml");
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var formula = content.Descendants(table + "table-cell").Attributes(table + "formula")
                .Single(a => a.Value == "of:=" + function + "([.A2];[.B2];[.C2])");
            formula.Value = "of:=" + function + "(" + string.Join(';', new[] { "[.A2]", "[.B2]", "[.C2]" }
                .Select(operand => grouping.Replace("#", operand, StringComparison.Ordinal))) + ")";
            package.GetEntry("content.xml")?.Delete();
            using var part = package.CreateEntry("content.xml").Open(); content.Save(part);
        }
        input.Position = 0;
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var name = function == "TIME" ? "time-formulas" : "date-formulas";
        var expectations = Path.Combine(AppContext.BaseDirectory, "fixtures/features", name + "-expectations.json");
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, expectations, "content"));
            Assert.Empty(ContentExpectations.Check(path, expectations, function == "TIME" ? "duration" : "calendar"));
        });
    }
}
