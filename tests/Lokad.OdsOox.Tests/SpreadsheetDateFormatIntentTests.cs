using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetDateFormatFixture() : SemanticFeatureFixture("number-formats.ods.xml", "features/expectations.json", ["number-formats", "number-formats-dates"]) { }

public sealed class SpreadsheetDateFormatIntentTests(SpreadsheetDateFormatFixture fixture) : IClassFixture<SpreadsheetDateFormatFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("\"yyyy-mm-dd\"")]
    [InlineData("\"yyyy\"-mm-dd")]
    [InlineData("yyyy-\"mm\"-dd")]
    [InlineData("yyyy-mm-\"dd\"")]
    [InlineData("\\y\\y\\y\\y-mm-dd")]
    [InlineData("yyyy-\\m\\m-dd")]
    [InlineData("yyyy-mm-\\d\\d")]
    [InlineData("yyyy/mm/dd")]
    [InlineData("yyyy-mmm-dd")]
    [InlineData("yyyy-mm-dd;\"yyyy-mm-dd\"")]
    [InlineData("0.00")]
    public Task LiteralTokensAndChangedPicturesFailDatesWithoutChangingValues(string code) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = Read(zip, "xl/styles.xml"); var (_, format) = Binding(zip, styles, "xl/worksheets/sheet1.xml");
            Picture(styles, format).SetAttributeValue("formatCode", code); Write(zip, "xl/styles.xml", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats"));
        Assert.Contains("A2: date number format differs.", ContentExpectations.Check(path, expected, "number-formats-dates"));
    });

    [Theory]
    [InlineData("apply")] [InlineData("cell-binding")] [InlineData("builtin")]
    [InlineData("live-style")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    public Task DateChecksFollowTheEffectiveStyleAndLiveParts(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var stylePart = mutation == "live-style" ? "xl/selected-styles.xml" : "xl/styles.xml";
            var sheetPart = mutation == "live-sheet" ? "xl/worksheets/selected.xml" : "xl/worksheets/sheet1.xml";
            Redirect(zip, mutation);
            var styles = Read(zip, stylePart); var (sheet, format) = Binding(zip, styles, sheetPart);
            if (mutation == "apply") { format.SetAttributeValue("applyNumberFormat", "0"); }
            else if (mutation == "cell-binding") { DateCell(sheet).SetAttributeValue("s", "0"); }
            else if (mutation == "builtin") { format.SetAttributeValue("numFmtId", "14"); }
            else { Picture(styles, format).SetAttributeValue("formatCode", "\"yyyy-mm-dd\""); }
            Write(zip, stylePart, styles); Write(zip, sheetPart, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "number-formats-dates"));
    });

    [Theory]
    [InlineData("yyyy-mm-dd")] [InlineData("YYYY-MM-DD")]
    [InlineData("yyyy\\-mm\\-dd")] [InlineData("yyyy\"-\"mm\\-dd")]
    [InlineData("yyyy\"\"-mm\"\"-dd")]
    public Task QuotedEscapedAndPlainSeparatorsKeepTheSameDateMeaning(string code) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = Read(zip, "xl/styles.xml"); var (_, format) = Binding(zip, styles, "xl/worksheets/sheet1.xml");
            Picture(styles, format).SetAttributeValue("formatCode", code); Write(zip, "xl/styles.xml", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats-dates"));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats"));
    });

    [Theory]
    [InlineData("parent")] [InlineData("row")] [InlineData("column")]
    [InlineData("live-style")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    public Task EquivalentEffectiveStylesAndLiveBindingsPass(string equivalent) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            Redirect(zip, equivalent);
            var stylePart = equivalent == "live-style" ? "xl/selected-styles.xml" : "xl/styles.xml";
            var sheetPart = equivalent == "live-sheet" ? "xl/worksheets/selected.xml" : "xl/worksheets/sheet1.xml";
            var styles = Read(zip, stylePart); var (sheet, format) = Binding(zip, styles, sheetPart); var cell = DateCell(sheet);
            if (equivalent == "parent")
            {
                var parents = styles.Root?.Element(S + "cellStyleXfs") ?? throw new InvalidDataException();
                var parent = new XElement(parents.Elements().First()); parent.SetAttributeValue("numFmtId", (string?)format.Attribute("numFmtId"));
                format.SetAttributeValue("xfId", parents.Elements().Count()); format.SetAttributeValue("applyNumberFormat", "0");
                parents.Add(parent); parents.SetAttributeValue("count", parents.Elements().Count());
            }
            if (equivalent is "row" or "column")
            {
                var index = (int?)cell.Attribute("s") ?? 0; cell.Attribute("s")?.Remove();
                if (equivalent == "row") { cell.Parent?.SetAttributeValue("s", index); cell.Parent?.SetAttributeValue("customFormat", "1"); }
                else
                {
                    var column = sheet.Root?.Element(S + "cols")?.Elements(S + "col").First() ?? throw new InvalidDataException();
                    var maximum = (int?)column.Attribute("max") ?? 1;
                    if (maximum > 1) { var remainder = new XElement(column); remainder.SetAttributeValue("min", "2"); column.AddAfterSelf(remainder); }
                    column.SetAttributeValue("max", "1"); column.SetAttributeValue("style", index);
                }
            }
            Write(zip, stylePart, styles); Write(zip, sheetPart, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats-dates"));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats"));
    });

    [Fact]
    public Task StoredValueChangesFailValuesWithoutChangingTheDatePicture() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = Read(zip, part); DateCell(sheet).Element(S + "v")?.SetValue("45352"); Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "number-formats"));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats-dates"));
    });

    [Fact]
    public Task DateSystemChangesFailDatesWithoutChangingStoredValues() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var workbook = Read(zip, part); workbook.Root?.Element(S + "workbookPr")?.SetAttributeValue("date1904", "1"); Write(zip, part, workbook);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "number-formats"));
        Assert.Contains("Unexpected 1904 date system.", ContentExpectations.Check(path, expected, "number-formats-dates"));
    });

    [Fact]
    public Task RetiredCellDateFieldsCannotSilentlyDisableDateChecks() => fixture.WithCopyAsync((path, expected) =>
    {
        var document = JsonNode.Parse(File.ReadAllText(expected)) ?? throw new InvalidDataException();
        var intent = document["spreadsheets"]?["number-formats"] ?? throw new InvalidDataException();
        intent["cells"]?["A2"]?.AsObject().Add("dateFormat", "yyyy-mm-dd");
        WithExpectations(document, modified => Assert.NotEmpty(ContentExpectations.Check(path, modified, "number-formats")));
    });

    [Fact]
    public void MigratedDateStyleStillChecksItsFillIndependentlyOfThePicture()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            File.Copy(Path.Combine(root, "reference/date-style.xlsx"), path);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/styles.xml"; var styles = Read(zip, part);
                var sheet = Read(zip, "xl/worksheets/sheet1.xml"); var cell = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "A1");
                var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
                var fill = styles.Root?.Element(S + "fills")?.Elements().ElementAt((int?)format.Attribute("fillId") ?? 0) ?? throw new InvalidDataException();
                fill.Descendants(S + "fgColor").Single().SetAttributeValue("rgb", "FF00FFFF"); Write(zip, part, styles);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Equal(["A1: fill differs."], ContentExpectations.Check(path, Path.Combine(root, "expectations.json"), "date-style"));
        }
        finally { File.Delete(path); }
    }

    private static void Redirect(ZipArchive zip, string selection)
    {
        var (owner, original, active, kind) = selection switch
        {
            "live-style" => ("xl/workbook.xml", "xl/styles.xml", "xl/selected-styles.xml", "styles"),
            "live-sheet" => ("xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/selected.xml", "worksheet"),
            "live-workbook" => ("", "xl/workbook.xml", "xl/selected-workbook.xml", "officeDocument"),
            _ => ("", "", "", "")
        };
        if (kind.Length != 0) { NativeDocumentMutation.RedirectRelatedPart(zip, owner, original, active, kind, Read(zip, original)); }
    }

    private static (XDocument Sheet, XElement Format) Binding(ZipArchive zip, XDocument styles, string sheetPart)
    {
        var sheet = Read(zip, sheetPart); var cell = DateCell(sheet);
        return (sheet, styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException());
    }
    private static XElement DateCell(XDocument sheet) => sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "A2");
    private static XElement Picture(XDocument styles, XElement format) => styles.Descendants(S + "numFmt").Single(n => (string?)n.Attribute("numFmtId") == (string?)format.Attribute("numFmtId"));
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output); }
    private static void WithExpectations(JsonNode document, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try { File.WriteAllText(path, document.ToJsonString()); check(path); }
        finally { File.Delete(path); }
    }
}
