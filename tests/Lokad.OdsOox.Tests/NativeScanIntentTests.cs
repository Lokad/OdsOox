using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class NativeScanIntentTests
{
    [Fact]
    public async Task ScanPrefixesFollowTheirBindingAndCurrentOperands()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=0" office:value-type="float" office:value="0"/>
                <table:table-cell office:value-type="float" office:value="2"/>
                <table:table-cell office:value-type="float" office:value="11"/>
                <table:table-cell office:value-type="float" office:value="11"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell table:formula="of:=0" office:value-type="float" office:value="0"/>
                <table:table-cell office:value-type="float" office:value="3"/>
                <table:table-cell/>
                <table:table-cell office:value-type="float" office:value="20"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell table:formula="of:=0" office:value-type="float" office:value="0"/>
                <table:table-cell office:value-type="float" office:value="5"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell/>
                <table:table-cell office:value-type="float" office:value="7"/>
              </table:table-row>
            </table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var intent = JsonDocument.Parse("""{"sheet":"Data"}""");
        using var calculations = JsonDocument.Parse("""
            {
              "data": [{"sheet":"Data","bounds":[1,2,4,4]}],
              "cases": [
                {"cell":"A1","type":"number","value":"78",
                 "ranges":[{"sheet":"Data","bounds":[1,2,4,2]},{"sheet":"Data","bounds":[1,3,1,3]}],
                 "probes":[{"type":"number","value":"99","changes":[{"sheet":"Data","cell":"B2","type":"number","value":"10"}]}]},
                {"cell":"A2","type":"number","value":"192",
                 "ranges":[{"sheet":"Data","bounds":[1,2,4,2]},{"sheet":"Data","bounds":[1,4,2,4]}],
                 "probes":[{"type":"number","value":"128","changes":[{"sheet":"Data","cell":"D2","type":"number","value":"4"}]}]},
                {"cell":"A3","type":"number","value":"69",
                 "ranges":[{"sheet":"Data","bounds":[1,2,4,2]},{"sheet":"Data","bounds":[1,3,1,3]}],
                 "probes":[{"type":"number","value":"48","changes":[{"sheet":"Data","cell":"C1","type":"number","value":"4"}]}]}
              ]
            }
            """);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            const string sum = "_xlfn.LAMBDA(_xlpm.acc,_xlpm.item,_xlpm.acc+_xlpm.item)";
            var scan = $"_xlfn.SCAN(C1,B1:B4,{sum})";
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                XNamespace s = SpreadsheetPrintTests.S;
                var sheet = SpreadsheetFormulaTests.Read(zip, part);
                var formulas = sheet.Descendants(s + "c").Where(cell => cell.Element(s + "f") is not null)
                    .ToDictionary(cell => (string?)cell.Attribute("r") ?? "", cell => cell.Element(s + "f"));
                Assert.IsType<XElement>(formulas["A1"]).Value = $"SUMPRODUCT({scan})";
                Assert.IsType<XElement>(formulas["A2"]).Value =
                    $"SUMPRODUCT(_xlfn.MAP(D1:D2,_xlfn.LAMBDA(_xlpm.seed,SUMPRODUCT(_xlfn.SCAN(_xlpm.seed,B1:B4,{sum})))))";
                Assert.IsType<XElement>(formulas["A3"]).Value =
                    $"_xlfn.LET(_xlpm.prefix,{scan},INDEX(_xlpm.prefix,4)+INDEX(_xlpm.prefix,1)+INDEX(_xlpm.prefix,4))";
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                sheet.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ArrayCalculationExpectations.Check(path, intent.RootElement, calculations.RootElement));
        });
    }
}
