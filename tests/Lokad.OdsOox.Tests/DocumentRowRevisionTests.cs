using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentRowRevisionTests
{
    private const string FirstPoint = "<text:change text:change-id=\"a\"/>";
    private const string SecondPoint = "<text:change text:change-id=\"b\"/>";
    private const string Date = "2026-11-16T12:34:56+02:30";

    [Theory]
    [InlineData("false", true)]
    [InlineData(" &#x9;0 ", true)]
    [InlineData("true", false)]
    public async Task RowRevisionRetainsSeparateCellTextAndTheExistingRowFormat(string value, bool structural)
    {
        using var source = Input(value, FirstPoint, SecondPoint, Definitions("Avery", "<text:p>Remove B2</text:p>"), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml").Root?.Element(W + "body");
            Assert.NotNull(body);
            Assert.Equal(["Lead", "Tail"], body.Elements(W + "p").Select(Text));
            var rows = body.Descendants(W + "tr").ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Empty(rows[0].Descendants(W + "del"));
            Assert.Empty(rows[2].Descendants(W + "del"));
            var properties = rows[1].Element(W + "trPr");
            Assert.Equal("400", (string?)properties?.Element(W + "trHeight")?.Attribute(W + "val"));
            var rowDeletion = properties?.Element(W + "del");
            Assert.Equal(structural, rowDeletion is not null);
            var cellDeletions = rows[1].Elements(W + "tc").Select(cell => Assert.Single(cell.Descendants(W + "del"))).ToArray();
            Assert.Equal(["Remove A2", "Remove B2"], cellDeletions.Select(element => Assert.Single(element.Descendants(W + "delText")).Value));
            var all = rows[1].Descendants(W + "del").ToArray();
            Assert.Equal(structural ? 3 : 2, all.Select(element => (string?)element.Attribute(W + "id")).Distinct().Count());
            Assert.All(all, element =>
            {
                Assert.Equal("Avery", (string?)element.Attribute(W + "author"));
                Assert.Equal(Date, (string?)element.Attribute(W + "date"));
            });
        });
    }

    [Theory]
    [InlineData("loss", "Native table row revision count differs.")]
    [InlineData("placement", "Native table row revision placement, direction or attribution differs.")]
    [InlineData("direction", "Native table row revision placement, direction or attribution differs.")]
    [InlineData("author", "Native table row revision placement, direction or attribution differs.")]
    [InlineData("date", "Native table row revision placement, direction or attribution differs.")]
    [InlineData("identity", null)]
    public async Task RowIntentChecksTheLiveStructuralMarkIndependentlyOfCellHistory(string mutation, string? error)
    {
        using var source = Input("false", FirstPoint, SecondPoint, Definitions("Avery", "<text:p>Remove B2</text:p>"), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            var tracking = history.Tracking;
            var accepted = history.AcceptedParagraphs;
            var rejected = history.RejectedParagraphs;
            var legacy = JsonSerializer.SerializeToElement(new { tracking, accepted, rejected });
            var expected = RowIntent("del");
            Assert.Empty(DocumentRevisionHistory.Check(path, expected));

            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "word/document.xml";
                var document = Read(zip, part);
                var properties = document.Descendants(W + "tr").Select(row => Assert.IsType<XElement>(row.Element(W + "trPr"))).ToArray();
                var mark = Assert.IsType<XElement>(properties[1].Element(W + "del"));
                switch (mutation)
                {
                    case "loss": mark.Remove(); break;
                    case "placement": mark.Remove(); properties[0].Add(mark); break;
                    case "direction": mark.Name = W + "ins"; break;
                    case "author": mark.SetAttributeValue(W + "author", "Different Editor"); break;
                    case "date": mark.SetAttributeValue(W + "date", "2026-11-17T12:34:56+02:30"); break;
                    case "identity": mark.SetAttributeValue(W + "id", "100"); break;
                }
                NativeDocumentMutation.RedirectRelatedPart(zip, "", part, "word/live-row-intent.xml", "officeDocument", document);
            }

            Assert.Empty(TargetValidation.Validate(path));
            Assert.Equal(JsonSerializer.Serialize(history), JsonSerializer.Serialize(DocumentRevisionHistory.Read(path)));
            Assert.Empty(DocumentRevisionHistory.Check(path, legacy));
            var errors = DocumentRevisionHistory.Check(path, expected);
            if (error is null) { Assert.Empty(errors); }
            else { Assert.Equal(error, Assert.Single(errors)); }
            if (mutation == "direction") { Assert.Empty(DocumentRevisionHistory.Check(path, RowIntent("ins"))); }

            JsonElement RowIntent(string kind) => JsonSerializer.SerializeToElement(new
            {
                tracking, accepted, rejected,
                rowRevisions = new[] { new { table = 0, row = 1, changes = new[] { new { kind, author = "Avery", date = Date } } } }
            });
        });
    }

    [Theory]
    [InlineData(true, "false", true)]
    [InlineData(false, "false", true)]
    [InlineData(true, "true", false)]
    public async Task RowInsertionRetainsTheAuthoredCarrierAndInlineMembership(bool filled, string flag, bool structural)
    {
        using var source = InsertedRow(filled, flag);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml").Root?.Element(W + "body");
            Assert.NotNull(body);
            Assert.Equal(["Lead", "Tail"], body.Elements(W + "p").Select(Text));
            var rows = body.Descendants(W + "tr").ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Empty(rows[0].Descendants(W + "ins"));
            Assert.Empty(rows[2].Descendants(W + "ins"));
            var properties = rows[1].Element(W + "trPr");
            Assert.Equal("400", (string?)properties?.Element(W + "trHeight")?.Attribute(W + "val"));
            Assert.Equal(structural, properties?.Element(W + "ins") is not null);
            Assert.Equal(filled ? ["Insert A2\u200d", "Insert B2"] : ["\u200d", ""], rows[1].Elements(W + "tc").Select(Text));
            var inline = rows[1].Elements(W + "tc").Descendants(W + "ins").ToArray();
            Assert.Equal(filled ? ["Insert A2\u200d", "Insert B2"] : ["\u200d"], inline.Select(Text));
            var marks = rows[1].Descendants(W + "ins").ToArray();
            Assert.Equal(inline.Length + (structural ? 1 : 0), marks.Select(element => (string?)element.Attribute(W + "id")).Distinct().Count());
            Assert.All(marks, element =>
            {
                Assert.Equal("Avery", (string?)element.Attribute(W + "author"));
                Assert.Equal(Date, (string?)element.Attribute(W + "date"));
            });
        });
    }

    [Theory]
    [InlineData("Avery", "Insert A2", "", 3)]
    [InlineData("Avery", "Insert A2\u200d\u200d", "", 3)]
    [InlineData("Avery", "Insert\u200d A2", "", 3)]
    [InlineData("Avery", "Insert<text:line-break/>A2\u200d", "", 3)]
    [InlineData("Blaire", "Insert A2\u200d", "", 3)]
    [InlineData("Avery", "Insert A2\u200d", "table:number-rows-repeated=\"2\"", 4)]
    public async Task UnqualifiedRowInsertionsKeepInlineHistory(string secondAuthor, string first, string rowAttributes, int rowCount)
    {
        using var source = Input("false", Insert("a", first), Insert("b", "Insert B2"),
            DocumentInsertionTests.Definition("a", "Avery", Date) + DocumentInsertionTests.Definition("b", secondAuthor, Date), rowAttributes);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await AssertLossAsync(source, sink);
        await DocumentOutputAssertions.Inspect(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Assert.Contains("no qualified structural revision mapping", Assert.Single(sink.Diagnostics).Message);
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            Assert.Equal(rowCount, document.Descendants(W + "tr").Count());
            Assert.Empty(document.Descendants(W + "trPr").Elements(W + "ins"));
            Assert.Equal((rowCount - 2) * 2, document.Descendants(W + "tc").Count(cell => cell.Descendants(W + "ins").Any()));
        });
    }

    [Theory]
    [InlineData("Other", "<text:p>Remove B2</text:p>", SecondPoint, "", 3, 2)]
    [InlineData("Avery", "<text:p>Remove B2</text:p><text:p>Restored next paragraph</text:p>", SecondPoint, "", 3, 2)]
    [InlineData("Avery", "<text:p>Remove<text:line-break/>B2</text:p>", SecondPoint, "", 3, 2)]
    [InlineData("Avery", "<text:p>Remove B2</text:p>", SecondPoint + "Current text", "", 3, 2)]
    [InlineData("Avery", "<text:p>Remove B2</text:p>", SecondPoint, "table:number-rows-repeated=\"2\"", 4, 4)]
    public async Task UnqualifiedStructuralRowsKeepTheirCellHistory(string author, string priorBody, string second, string rowAttributes,
        int rowCount, int deletedCellCount)
    {
        using var source = Input("false", FirstPoint, second, Definitions(author, priorBody), rowAttributes);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await AssertLossAsync(source, sink);
        await DocumentOutputAssertions.Inspect(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Assert.Contains("no qualified structural revision mapping", Assert.Single(sink.Diagnostics).Message);
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            Assert.Equal(rowCount, document.Descendants(W + "tr").Count());
            Assert.Empty(document.Descendants(W + "trPr").Elements(W + "del"));
            Assert.Equal(deletedCellCount, document.Descendants(W + "tc").Count(cell => cell.Descendants(W + "delText").Any()));
        });
    }

    [Fact]
    public async Task ARowFlagWithoutCellChangesDoesNotInventADeletedRow()
    {
        using var source = Input("false", "Keep A2", "Keep B2", "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await AssertLossAsync(source, sink);
        using var zip = new ZipArchive(new MemoryStream(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains("no qualified structural revision mapping", Assert.Single(sink.Diagnostics).Message);
        var rows = Read(zip, "word/document.xml").Descendants(W + "tr").ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Empty(rows[1].Descendants(W + "del"));
        Assert.Equal(["Keep A2", "Keep B2"], rows[1].Elements(W + "tc").Select(Text));
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task MissingCellDeletionDefinitionRemainsInvalid(UnsupportedContentHandling policy)
    {
        using var source = Input("false", FirstPoint, SecondPoint, Delete("a", "Avery", "<text:p>Remove A2</text:p>"), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Contains("undeclared", Assert.Single(sink.Diagnostics).Message);
    }

    [Fact]
    public async Task InvalidRowFlagFailsBeforeTheRevisionIsWritten()
    {
        using var source = Input("off", FirstPoint, SecondPoint, Definitions("Avery", "<text:p>Remove B2</text:p>"), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Contains("row text-only flag is invalid", Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowPlanningAndCellHistoryRefundEveryRefusalAndCancellation(bool insertion)
    {
        using var source = insertion ? InsertedRow(true, "false")
            : Input("false", FirstPoint, SecondPoint, Definitions("Avery", "<text:p>Remove B2</text:p>"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), Convert, 32 * 1024 * 1024);
    }

    private static async Task AssertLossAsync(MemoryStream source, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("no qualified structural revision mapping", Assert.Single(sink.Diagnostics).Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
    }

    private static MemoryStream Input(string value, string first, string second, string definitions, string rowAttributes)
    {
        var body = $"""
            <text:p>Lead</text:p><table:table table:name="Tracked"><table:table-column table:number-columns-repeated="2"/>
            <table:table-row><table:table-cell><text:p>Keep A1</text:p></table:table-cell><table:table-cell><text:p>Keep B1</text:p></table:table-cell></table:table-row>
            <table:table-row table:style-name="R" {rowAttributes}><table:table-cell><text:p>{first}</text:p></table:table-cell><table:table-cell><text:p>{second}</text:p></table:table-cell></table:table-row>
            <table:table-row><table:table-cell><text:p>Keep A3</text:p></table:table-cell><table:table-cell><text:p>Keep B3</text:p></table:table-cell></table:table-row>
            </table:table><text:p>Tail</text:p>
            """;
        var styles = $"""
            <style:style style:name="R" style:family="table-row">
              <style:table-row-properties style:row-height="20pt" xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:text-changes-only="{value}"/>
            </style:style>
            """;
        return Package(DocumentInsertionTests.Content(body, definitions, null), styles, "");
    }

    private static string Definitions(string author, string body)
        => Delete("a", "Avery", "<text:p>Remove A2</text:p>") + Delete("b", author, body);

    private static MemoryStream InsertedRow(bool filled, string flag)
    {
        var definitions = DocumentInsertionTests.Definition("a", "Avery", Date);
        if (filled) { definitions += DocumentInsertionTests.Definition("b", "Avery", Date); }
        return Input(flag, Insert("a", filled ? "Insert A2\u200d" : "\u200d"), filled ? Insert("b", "Insert B2") : "", definitions, "");
    }

    private static string Insert(string id, string text) => DocumentInsertionTests.Start(id) + text + DocumentInsertionTests.End(id);

    private static string Delete(string id, string author, string body)
        => DocumentInsertionTests.Definition(id, author, Date).Replace("text:insertion", "text:deletion", StringComparison.Ordinal)
            .Replace("</text:deletion>", body + "</text:deletion>", StringComparison.Ordinal);
}
