using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class Days360Fixture() : SemanticFeatureFixture(
    "days360.ods.xml", "features/days360-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetDays360Tests(Days360Fixture fixture) : IClassFixture<Days360Fixture>
{
    [Fact]
    public async Task RefusedAndCanceledDayCountCompilationRefundsItsStorage()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=DAYS360(EOMONTH(DATE([.B1];1;1);1);[.C1];[.D1])", "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("february", "E1", "month=2", "month=3")]
    [InlineData("method-binding", "E1", "rawMethod,D1,", "rawMethod,D2,")]
    [InlineData("signed-fraction", "E8", "_xlpm.o.s.q+SIGN(_xlpm.o.s.q)*MIN(0,SIGN(STANDARDIZE(ABS(_xlpm.o.s.serial),ABS(_xlpm.o.s.q),1)))", "INT(_xlpm.o.s.serial)")]
    [InlineData("cache", "E1", "987.125", "30")]
    public Task CalculationAndStoredResultChangesFailTheirOwnIntent(string mutation, string address, string before, string after)
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var cached = mutation == "cache";
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var ns = SpreadsheetPrintTests.S;
                var xml = SpreadsheetFormulaTests.Read(zip, part);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == address);
                var changed = cell.Element(ns + (cached ? "v" : "f")) ?? throw new InvalidDataException("Missing cell formula or cache.");
                Assert.Contains(before, changed.Value);
                changed.Value = changed.Value.Replace(before, after, StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, cached ? "calculations" : "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, cached ? "content" : "calculations"));
        });
}
