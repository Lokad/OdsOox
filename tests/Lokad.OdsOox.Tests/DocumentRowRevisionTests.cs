using System.IO.Compression;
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

    [Fact]
    public async Task RowPlanningAndDeletedCellReadsRefundEveryRefusalAndCancellation()
    {
        using var source = Input("false", FirstPoint, SecondPoint, Definitions("Avery", "<text:p>Remove B2</text:p>"), "");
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

    private static string Delete(string id, string author, string body)
        => DocumentInsertionTests.Definition(id, author, Date).Replace("text:insertion", "text:deletion", StringComparison.Ordinal)
            .Replace("</text:deletion>", body + "</text:deletion>", StringComparison.Ordinal);
}
