using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentVariableTests
{
    [Fact]
    public async Task AuthoredStatefulFieldsMatchIndependentIntentAcrossStories()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "variables.odt.xml"), source); using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "variables")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\t")]
    public async Task AuxiliarySetCacheDoesNotChangeItsNormativelyEmptyDisplay(string whitespace)
    {
        using var input = Package(Declarations + "<text:p>" + Set("Red", "value") + "</text:p>", "", ""); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        using var intent = System.Text.Json.JsonDocument.Parse("""{"variables":{"User":"Global  世界 🧮"},"variableFields":[{"story":"body","index":0,"paragraph":0,"offset":0,"operation":"SET","result":"","value":"Red","assignment":"red"},{"story":"body","index":1,"paragraph":0,"offset":0,"operation":"REF","result":"Red","assignment":"red"}]}""");
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "word/document.xml"); xml.Descendants(W + "instrText").First().Value = xml.Descendants(W + "instrText").First().Value.Replace("SET ", "SET" + whitespace, StringComparison.Ordinal);
            var separator = xml.Descendants(W + "fldChar").First(c => (string?)c.Attribute(W + "fldCharType") == "separate");
            separator.Parent?.AddAfterSelf(new XElement(W + "r", new XElement(W + "t", "auxiliary cache")));
            zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => { Assert.Empty(VariableExpectations.Check(path, intent.RootElement)); Assert.Equal("auxiliary cache", DocumentFields.Read(path).Values[0].Result); using var zip = ZipFile.OpenRead(path); Assert.Equal("Red", DocumentText.Read(Read(zip, "word/document.xml").Descendants(W + "p").Single())); });
    }

    [Fact]
    public async Task EquivalentSwitchOrderAndOptionalFormattingPreserveStatefulIntent()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "variables.odt.xml"), source); using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var target = (string?)Read(zip, "word/document.xml").Descendants(W + "bookmarkStart").Single().Attribute(W + "name");
                foreach (var part in zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(e => e.FullName).ToArray())
                {
                    var xml = Read(zip, part);
                    foreach (var code in xml.Descendants(W + "instrText"))
                    {
                        code.Value = code.Value.Replace(" \\* MERGEFORMAT", "", StringComparison.Ordinal).Replace("\\* Arabic", "\\* ARABIC", StringComparison.Ordinal);
                        if (code.Value.Contains("SEQ ", StringComparison.Ordinal))
                        {
                            if (code.Value.Contains("\\r 7", StringComparison.Ordinal)) { code.Value = code.Value.Replace(" \\r 7", "", StringComparison.Ordinal).TrimEnd() + " \\r 7 "; }
                            else if (!code.Value.Contains("\\c", StringComparison.Ordinal)) { code.Value = code.Value.TrimEnd() + " \\n "; }
                        }
                        else if (target is not null && code.Value.Contains(target, StringComparison.Ordinal)) { code.Value = code.Value.TrimEnd() + " \\h "; }
                    }
                    zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
                }
            }
            await Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "variables")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("assignment")]
    [InlineData("getter")]
    [InlineData("reuse")]
    [InlineData("hidden")]
    [InlineData("cache")]
    [InlineData("counter")]
    [InlineData("action")]
    [InlineData("reset")]
    [InlineData("format")]
    [InlineData("target")]
    [InlineData("position")]
    [InlineData("static-value")]
    [InlineData("static-name")]
    [InlineData("static-relationship")]
    public async Task SchemaValidStateGraphMutationsFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "variables.odt.xml"), source); using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var part = mutation.StartsWith("static-", StringComparison.Ordinal) ? "word/settings.xml" : "word/document.xml"; var xml = Read(zip, part);
                var codes = xml.Descendants(W + "instrText").ToArray();
                if (mutation == "assignment") { codes.First().Value = codes.First().Value.Replace("Red", "Changed", StringComparison.Ordinal); }
                else if (mutation is "getter" or "reuse")
                {
                    var setters = codes.Where(c => c.Value.TrimStart().StartsWith("SET ", StringComparison.Ordinal)).ToArray();
                    var first = setters[0].Value.Trim().Split(' ')[1]; var second = setters[1].Value.Trim().Split(' ')[1];
                    if (mutation == "reuse") { setters[1].Value = setters[1].Value.Replace(second, first, StringComparison.Ordinal); }
                    else { codes.First(c => c.Value.TrimStart().StartsWith("REF " + second, StringComparison.Ordinal)).Value = " REF " + first + " \\* MERGEFORMAT "; }
                }
                else if (mutation == "hidden") { xml.Descendants(W + "r").Last(r => r.Element(W + "t") is not null && r.Element(W + "rPr")?.Element(W + "vanish") is not null).Element(W + "rPr")?.Element(W + "vanish")?.SetAttributeValue(W + "val", "0"); }
                else if (mutation == "cache") { xml.Descendants(W + "t").First(t => t.Value == "Blue").Value = "Changed"; }
                else if (mutation == "counter") { var code = codes.First(c => c.Value.Contains("SEQ ", StringComparison.Ordinal)); code.Value = code.Value.Replace("Figure", "Other", StringComparison.Ordinal); }
                else if (mutation == "action") { var code = codes.First(c => c.Value.Contains("\\c", StringComparison.Ordinal)); code.Value = code.Value.Replace(" \\c", "", StringComparison.Ordinal); }
                else if (mutation == "reset") { var code = codes.First(c => c.Value.Contains("\\r 7", StringComparison.Ordinal)); code.Value = code.Value.Replace("\\r 7", "\\r 8", StringComparison.Ordinal); }
                else if (mutation == "format") { var code = codes.First(c => c.Value.Contains("ROMAN", StringComparison.Ordinal)); code.Value = code.Value.Replace("ROMAN", "roman", StringComparison.Ordinal); }
                else if (mutation == "target") { codes.First(c => c.Value.Contains("PAGEREF", StringComparison.Ordinal)).Value = " PAGEREF Missing \\* MERGEFORMAT "; }
                else if (mutation == "position") { xml.Descendants(W + "bookmarkStart").Single().AddBeforeSelf(new XElement(W + "r", new XElement(W + "t", "x"))); }
                else if (mutation == "static-value") { xml.Descendants(W + "docVar").Single().SetAttributeValue(W + "val", "Changed"); }
                else if (mutation == "static-name") { xml.Descendants(W + "docVar").Single().SetAttributeValue(W + "name", "Other"); }
                else if (mutation == "static-relationship") { xml.Descendants(W + "docVar").Single().SetAttributeValue(W + "val", "Wrong settings graph"); }
                if (mutation == "static-relationship")
                { NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", part, "word/alternate-settings.xml", "settings", xml); }
                else { Write(part, xml); }
                void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var target = zip.CreateEntry(name).Open(); document.Save(target); }
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "variables")));
        }
        finally { File.Delete(source); }
    }
    internal const string Declarations = "<text:variable-decls><text:variable-decl text:name=\"Client\" office:value-type=\"string\"/></text:variable-decls><text:user-field-decls><text:user-field-decl text:name=\"User\" office:value-type=\"string\" office:string-value=\"Global  世界 🧮\"/></text:user-field-decls><text:sequence-decls><text:sequence-decl text:name=\"Figure\" text:display-outline-level=\"0\"/></text:sequence-decls>";
    internal static string Set(string value, string display) => "<text:variable-set text:name=\"Client\" office:value-type=\"string\" office:string-value=\"" + new XAttribute("value", value).ToString()[7..^1] + "\" text:display=\"" + display + "\">" + new XText(value) + "</text:variable-set>";
    internal const string Get = "<text:variable-get text:name=\"Client\">cached</text:variable-get>";
    internal static string Seq(string formula, string value, string extra) => "<text:sequence xmlns:ooow=\"http://openoffice.org/2004/writer\" text:name=\"Figure\" text:formula=\"ooow:" + formula + "\" " + extra + ">" + value + "</text:sequence>";

    [Fact]
    public async Task StringAssignmentsUseDistinctNativeTargetsAndGetTheLastPrecedingAssignment()
    {
        using var input = Package(Declarations + "<text:p>First " + Set("Red \" West \\ 🧮", "value") + "; " + Get + ".</text:p><text:p>Next " + Set("Blue", "none") + "; " + Get + ".</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors); Assert.Equal(5, fields.Values.Count);
            var first = fields.Values[0].Instruction.Split(' ')[1]; var second = fields.Values[3].Instruction.Split(' ')[1]; Assert.NotEqual(first, second);
            Assert.StartsWith("SET " + first + " \"Red \\\" West \\\\ 🧮\"", fields.Values[0].Instruction, StringComparison.Ordinal);
            Assert.Equal("REF " + first + " \\* MERGEFORMAT", fields.Values[1].Instruction); Assert.Equal(fields.Values[1].Instruction, fields.Values[2].Instruction);
            Assert.Equal("REF " + second + " \\* MERGEFORMAT", fields.Values[4].Instruction);
            using var zip = ZipFile.OpenRead(path); var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal("First Red \" West \\ 🧮; cached.", DocumentText.Read(paragraphs[0])); Assert.Equal("Next ; cached.", DocumentText.Read(paragraphs[1]));
            Assert.Equal("Blue", fields.Values[3].Result); Assert.All(fields.Values[3].ResultFormats, f => Assert.True(f.Hidden));
        });
    }

    [Fact]
    public async Task StaticUserVariablesPersistInSettingsAndHiddenGetsDoNotMoveVisibleOffsets()
    {
        using var input = Package(Declarations + "<text:p><text:user-field-get text:name=\"User\" text:display=\"none\">hidden cached</text:user-field-get>tail <text:user-field-get text:name=\"User\">Global  世界 🧮</text:user-field-get></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var value = Assert.Single(Read(zip, "word/settings.xml").Descendants(W + "docVar")); Assert.Equal("User", (string?)value.Attribute(W + "name")); Assert.Equal("Global  世界 🧮", (string?)value.Attribute(W + "val"));
            var fields = DocumentFields.Read(path).Values; Assert.Equal(new[] { 0, 5 }, fields.Select(f => f.Offset)); Assert.All(fields[0].ResultFormats, f => Assert.True(f.Hidden));
            Assert.Equal("tail Global  世界 🧮", DocumentText.Read(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        });
    }

    [Theory]
    [InlineData("Figure+1", "", "")]
    [InlineData("Figure", " \\c", "")]
    [InlineData("7", " \\r 7", "style:num-format=\"I\"")]
    public async Task SequenceOperationsAndFormatsRemainNative(string formula, string operation, string attributes)
    {
        using var input = Package(Declarations + "<text:p>" + Seq(formula, "cached", attributes) + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path => Assert.Equal("SEQ Figure" + operation + " \\* " + (attributes.Length == 0 ? "Arabic" : "ROMAN") + " \\* MERGEFORMAT", Assert.Single(DocumentFields.Read(path).Values).Instruction));
    }

    [Fact]
    public async Task ForwardSequenceValueAndPageReferencesResolveTheActualSequenceRange()
    {
        using var input = Package(Declarations + "<text:p><text:sequence-ref text:ref-name=\"target\" text:reference-format=\"value\">1</text:sequence-ref> / <text:sequence-ref text:ref-name=\"target\">1</text:sequence-ref></text:p><text:p>Figure " + Seq("Figure+1", "1", "text:ref-name=\"target\"") + " caption</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var xml = Read(zip, "word/document.xml"); var bookmark = Assert.Single(xml.Descendants(W + "bookmarkStart")); var name = (string?)bookmark.Attribute(W + "name");
            var fields = DocumentFields.Read(path).Values; Assert.Equal("REF " + name + " \\* MERGEFORMAT", fields[0].Instruction); Assert.Equal("PAGEREF " + name + " \\* MERGEFORMAT", fields[1].Instruction);
            Assert.Equal("Figure 1 caption", DocumentText.Read(xml.Descendants(W + "p").Last()));
        });
    }

    [Fact]
    public async Task SetterWithoutExplicitValueUsesAdmittedLiteralCache()
    {
        using var input = Package(Declarations + "<text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\"> literal  世界 🧮 </text:variable-set> " + Get + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path => Assert.Equal("SET OdsField1 \" literal  世界 🧮 \"", DocumentFields.Read(path).Values[0].Instruction));
    }

    [Fact]
    public async Task CaseCollisionsAndEscapedStaticNamesKeepDistinctBindings()
    {
        const string body = "<text:user-field-decls><text:user-field-decl text:name=\"User\" office:value-type=\"string\" office:string-value=\"A\"/><text:user-field-decl text:name=\"user\" office:value-type=\"string\" office:string-value=\"B\"/><text:user-field-decl text:name=\"West &quot; \\ 🧮\" office:value-type=\"string\" office:string-value=\"C\"/></text:user-field-decls><text:p><text:user-field-get text:name=\"User\">A</text:user-field-get><text:user-field-get text:name=\"user\">B</text:user-field-get><text:user-field-get text:name=\"West &quot; \\ 🧮\">C</text:user-field-get></text:p>";
        using var input = Package(body, "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var values = Read(zip, "word/settings.xml").Descendants(W + "docVar").ToArray();
            Assert.Equal(3, values.Select(v => (string?)v.Attribute(W + "name")).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(new[] { "A", "B", "C" }, values.Select(v => (string?)v.Attribute(W + "val")));
            Assert.Contains("DOCVARIABLE \"West \\\" \\\\ 🧮\" \\* MERGEFORMAT", DocumentFields.Read(path).Values.Select(f => f.Instruction));
        });
    }

    [Fact]
    public async Task CaseCollidingAndNonIdentifierSequenceNamesReceiveDistinctSafeAliases()
    {
        using var input = Package("<text:sequence-decls><text:sequence-decl text:name=\"Figure\"/><text:sequence-decl text:name=\"figure\"/><text:sequence-decl text:name=\"1 Fig 🧮\"/></text:sequence-decls><text:p><text:sequence text:name=\"Figure\">1</text:sequence> <text:sequence text:name=\"figure\">1</text:sequence> <text:sequence text:name=\"1 Fig 🧮\">1</text:sequence></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var names = DocumentFields.Read(path).Values.Select(f => f.Instruction.Split(' ')[1]).ToArray();
            Assert.Equal(3, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(names, n => { Assert.InRange(n.Length, 1, 40); Assert.True(char.IsAsciiLetter(n[0])); Assert.All(n, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c == '_')); });
        });
    }

    [Theory]
    [InlineData("float")]
    [InlineData("percentage")]
    [InlineData("currency")]
    [InlineData("boolean")]
    [InlineData("date")]
    [InlineData("time")]
    public async Task NonStringVariableTypesRequireExplicitLossPermission(string type)
    {
        using var input = Package("<text:variable-decls><text:variable-decl text:name=\"Client\" office:value-type=\"" + type + "\"/></text:variable-decls><text:p>" + Get + "</text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path); Assert.Equal("cached", DocumentText.Read(Read(zip, "word/document.xml").Descendants(W + "p").Single())); });
    }

    [Theory]
    [InlineData("<text:user-field-input text:name=\"User\">edit</text:user-field-input>")]
    [InlineData("<text:sequence text:name=\"Figure\">1</text:sequence>")]
    [InlineData("<text:variable-set text:name=\"Client\" office:value-type=\"string\">edit</text:variable-set>")]
    public async Task StatefulUpdatesInNotesInvalidateAllAffectedLiveUses(string update)
    {
        var body = Declarations + "<text:p>" + Set("Red", "value") + " " + Seq("Figure+1", "1", "") + " <text:user-field-get text:name=\"User\">Global</text:user-field-get>" + TextDocumentNoteTests.Note("footnote", "1", "<text:p>" + update + "</text:p>", "") + "</text:p>";
        using var input = Package(body, "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path =>
        {
            var operation = update.StartsWith("<text:user", StringComparison.Ordinal) ? "DOCVARIABLE" : update.StartsWith("<text:sequence", StringComparison.Ordinal) ? "SEQ" : "SET";
            Assert.DoesNotContain(DocumentFields.Read(path).Values, f => f.Instruction.StartsWith(operation + " ", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task RepeatedAssignmentsDoNotRetainPerOccurrenceState()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            using var input = Package(Declarations + string.Concat(Enumerable.Repeat("<text:p>" + Set("Red", "value") + Get + "</text:p>", count)), "", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(0, budget.Current); peaks.Add(budget.Peak);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RepeatedCellsAndRowsPreserveInheritedFormulaNamespacesAndAssignmentOrder(bool row, bool identity)
    {
        var formulaNamespace = row ? "urn:oasis:names:tc:opendocument:xmlns:of:1.2" : "http://openoffice.org/2004/writer";
        var table = "<table:table xmlns:q=\"" + formulaNamespace + "\" table:name=\"Replay\"><table:table-column table:number-columns-repeated=\"" + (row ? "1" : "2") + "\"/><table:table-row" + (row ? " table:number-rows-repeated=\"2\"" : "") + "><table:table-cell" + (row ? "" : " table:number-columns-repeated=\"2\"") + "><text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\" text:formula=\"q:&quot;Red&quot;\">Red</text:variable-set> / <text:variable-get text:name=\"Client\">Red</text:variable-get> / <text:sequence text:name=\"Figure\" text:formula=\"q:Figure+1\" style:num-format=\"1\"" + (identity ? " text:ref-name=\"repeated\"" : "") + ">1</text:sequence></text:p></table:table-cell></table:table-row></table:table>";
        using var input = Package(Declarations + table + "<text:p>Last " + Get + (identity ? "<text:sequence-ref text:ref-name=\"repeated\" text:reference-format=\"value\">1</text:sequence-ref>" : "") + "</text:p>", "", "");
        if (identity) { await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0; }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(identity ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None); Assert.Equal(0, budget.Current);
        if (identity) { Assert.NotEmpty(sink.Diagnostics); } else { Assert.Empty(sink.Diagnostics); }
        await Inspect(output.ToArray(), path =>
        {
            var fields = DocumentFields.Read(path).Values; var setters = fields.Where(f => f.Instruction.StartsWith("SET ", StringComparison.Ordinal)).Select(f => f.Instruction.Split(' ')[1]).ToArray();
            Assert.Equal(2, setters.Distinct(StringComparer.OrdinalIgnoreCase).Count()); Assert.Equal(2, fields.Count(f => f.Instruction == "SEQ Figure \\* Arabic \\* MERGEFORMAT"));
            Assert.Equal(3, fields.Count(f => f.Instruction == "REF " + setters[1] + " \\* MERGEFORMAT"));
            using var zip = ZipFile.OpenRead(path); Assert.Equal(identity ? 1 : 0, Read(zip, "word/document.xml").Descendants(W + "bookmarkStart").Count());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaticValuesStayOwnedUntilSettingsIoCompletes(bool cancel)
    {
        using var input = Package(Declarations + "<text:p><text:user-field-get text:name=\"User\">Global</text:user-field-get></text:p>", "", "");
        using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/settings.xml", PartWritePoint.AfterHeader); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        if (cancel) { cancellation.Cancel(); } Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); } else { await conversion; }
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task LargeGetterCachesStreamWithoutRetainingTheirText()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 100000 })
        {
            var text = string.Concat(Enumerable.Repeat("a世界🧮", count));
            using var input = Package(Declarations + "<text:p>" + Set("Red", "none") + "<text:variable-get text:name=\"Client\">" + text + "</text:variable-get></text:p>", "", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal(text, DocumentText.Read(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" text:display='value'")]
    public async Task DeletedStaticGetterSharesItsDeclarationAndOneNativeRevision(string display)
    {
        var historical = "<text:user-field-get text:name='HistoricalLabel'" + display + ">OldCache</text:user-field-get>";
        using var input = Package(DeletedGetter(historical) + HistoricalDeclaration +
            "<text:p>Lead <text:change text:change-id='history'/>Tail</text:p>" +
            "<text:p>Live <text:user-field-get text:name='HistoricalLabel'>LiveCache</text:user-field-get></text:p>", "", "");
        var bytes = await ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal("History Author", (string?)revision.Attribute(W + "author"));
            Assert.Equal("2026-12-02T10:20:30Z", (string?)revision.Attribute(W + "date"));
            Assert.Equal("""DOCVARIABLE "HistoricalLabel" \* MERGEFORMAT""", Assert.Single(revision.Descendants(W + "delInstrText")).Value.Trim());
            Assert.Equal(new[] { "begin", "separate", "end" }, revision.Descendants(W + "fldChar").Select(n => (string?)n.Attribute(W + "fldCharType")));
            Assert.Equal("DeletedLeft OldCache DeletedRight", string.Concat(revision.Descendants(W + "delText").Select(n => n.Value)));
            Assert.Equal(new[] { "Lead Tail", "Live LiveCache" }, document.Descendants(W + "p").Select(n => DocumentText.Read(n)));
            Assert.Equal(Assert.Single(revision.Descendants(W + "delInstrText")).Value, Assert.Single(document.Descendants(W + "instrText")).Value);
            var variable = Assert.Single(Read(zip, "word/settings.xml").Descendants(W + "docVar"));
            Assert.Equal("HistoricalLabel", (string?)variable.Attribute(W + "name"));
            Assert.Equal("SharedValue", (string?)variable.Attribute(W + "val"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStyledDeletionKeepsBothEditableStaticGettersAndTheirFormatting(bool styleFirstGetter)
    {
        const string styles = """
            <style:style style:name="Red" style:family="text"><style:text-properties fo:color="#9e2133"/></style:style>
            <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#284ab0" fo:font-style="italic"/></style:style>
            """;
        var first = StaticGetter("HistoricalLabel", "FirstCache");
        var leading = "<text:span text:style-name='Red'>Prefix</text:span> ";
        var fragment = leading + (styleFirstGetter ? "<text:span text:style-name='Blue'>" + first + "</text:span>" : first)
            + "<text:s/>" + StaticGetter("SecondLabel", "SecondCache");
        var declarations = DeclareSecondHistoricalLabel("string", "string-value", "SecondValue");
        using var source = Package(DeletedGetter(fragment) + declarations + HistoricalMark
            + "<text:p>" + StaticGetter("HistoricalLabel", "LiveFirst") + " " + StaticGetter("SecondLabel", "LiveSecond") + "</text:p>",
            styles, "");
        await Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var deleted = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal("History Author", (string?)deleted.Attribute(W + "author"));
            var historical = deleted.Descendants(W + "delInstrText").Select(node => node.Value).ToArray();
            Assert.Equal(document.Descendants(W + "instrText").Select(node => node.Value), historical);
            Assert.Equal(new[] { """DOCVARIABLE "HistoricalLabel" \* MERGEFORMAT""", """DOCVARIABLE "SecondLabel" \* MERGEFORMAT""" },
                historical.Select(value => value.Trim()));
            Assert.Equal("DeletedLeft Prefix FirstCache SecondCache DeletedRight",
                string.Concat(deleted.Descendants(W + "delText").Select(node => node.Value)));
            var firstResult = Assert.Single(deleted.Elements(W + "r"), run => run.Element(W + "delText")?.Value == "FirstCache");
            if (styleFirstGetter)
            {
                Assert.Equal("284AB0", (string?)firstResult.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
                Assert.Equal("1", (string?)firstResult.Element(W + "rPr")?.Element(W + "i")?.Attribute(W + "val"));
            }
            var styledText = Assert.Single(deleted.Elements(W + "r"), run => run.Element(W + "delText")?.Value == "Prefix");
            Assert.Equal("9E2133", (string?)styledText.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PairedDeletedStaticGettersShareOneNativeRevision(bool distinct)
    {
        var second = distinct ? "SecondLabel" : "HistoricalLabel";
        var declarations = distinct ? DeclareSecondHistoricalLabel("string", "string-value", "SecondValue") : HistoricalDeclaration;
        using var input = Package(DeletedGetter(StaticGetter("HistoricalLabel", "FirstCache") + " Between " + StaticGetter(second, "SecondCache"))
            + declarations + HistoricalMark + "<text:p>Live " + StaticGetter("HistoricalLabel", "LiveCache") + "</text:p>", "", "");
        var bytes = await ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal("History Author", (string?)revision.Attribute(W + "author"));
            var firstCode = """DOCVARIABLE "HistoricalLabel" \* MERGEFORMAT""";
            var secondCode = distinct ? """DOCVARIABLE "SecondLabel" \* MERGEFORMAT""" : firstCode;
            Assert.Equal(new[] { firstCode, secondCode }, revision.Descendants(W + "delInstrText").Select(n => n.Value.Trim()));
            Assert.Equal(new[] { "begin", "separate", "end", "begin", "separate", "end" },
                revision.Descendants(W + "fldChar").Select(n => (string?)n.Attribute(W + "fldCharType")));
            Assert.Equal("DeletedLeft FirstCache Between SecondCache DeletedRight", string.Concat(revision.Descendants(W + "delText").Select(n => n.Value)));
            Assert.Equal(firstCode, Assert.Single(document.Descendants(W + "instrText")).Value.Trim());
            Assert.Equal(new[] { "Before After", "Live LiveCache" }, document.Descendants(W + "p").Select(n => DocumentText.Read(n)));
            var variables = Read(zip, "word/settings.xml").Descendants(W + "docVar")
                .Select(n => ((string?)n.Attribute(W + "name"), (string?)n.Attribute(W + "val")));
            (string?, string?)[] expectedVariables = distinct ? [("HistoricalLabel", "SharedValue"), ("SecondLabel", "SecondValue")]
                : [("HistoricalLabel", "SharedValue")];
            Assert.Equal(expectedVariables, variables);
        });
        if (distinct) { await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), Convert, 8 * 1024 * 1024); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalGetterGroupsRetainEveryStaticBinding(bool distinct)
    {
        string[] names = distinct ? ["HistoricalLabel", "SecondLabel", "OtherLabel", "HistoricalLabel", "LastLabel"]
            : ["HistoricalLabel", "HistoricalLabel", "HistoricalLabel", "HistoricalLabel", "HistoricalLabel"];
        var historical = string.Join(" Between ", names.Select((name, index) => StaticGetter(name, $"Cache{index}")));
        var allowedNames = names.Distinct().ToArray();
        var declarations = HistoricalDeclaration.Replace("</text:user-field-decls>",
            string.Concat(allowedNames.Skip(1).Select(name =>
                $"<text:user-field-decl text:name='{name}' office:value-type='string' office:string-value='SharedValue'/>")) +
            "</text:user-field-decls>", StringComparison.Ordinal);
        using var input = Package(DeletedGetter(historical) + declarations + HistoricalMark, "", "");
        var bytes = await ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal(names.Select(name => $"DOCVARIABLE \"{name}\" \\* MERGEFORMAT"),
                revision.Descendants(W + "delInstrText").Select(node => node.Value.Trim()));
            Assert.Equal(Enumerable.Repeat(new[] { "begin", "separate", "end" }, names.Length).SelectMany(types => types),
                revision.Descendants(W + "fldChar").Select(node => (string?)node.Attribute(W + "fldCharType")));
            Assert.Equal("DeletedLeft Cache0 Between Cache1 Between Cache2 Between Cache3 Between Cache4 DeletedRight",
                string.Concat(revision.Descendants(W + "delText").Select(node => node.Value)));
            Assert.Equal(allowedNames, Read(zip, "word/settings.xml").Descendants(W + "docVar")
                .Select(node => (string?)node.Attribute(W + "name")));
        });
        if (distinct) { await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), Convert, 8 * 1024 * 1024); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalGettersAndBookmarksStayInOneRevision(bool range)
    {
        var startTag = range ? "bookmark-start" : "bookmark";
        const string end = "<text:bookmark-end text:name='Saved History'/>";
        var historical = StaticGetter("HistoricalLabel", "FirstCache") + " Between "
            + $"<text:{startTag} text:name='Saved History'/>" + StaticGetter("SecondLabel", "SecondCache") + (range ? end : "");
        using var input = Package(DeletedGetter(historical) + DeclareSecondHistoricalLabel("string", "string-value", "SecondValue")
            + HistoricalMark + "<text:p>Live " + StaticGetter("HistoricalLabel", "LiveCache") + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            const string firstCode = """DOCVARIABLE "HistoricalLabel" \* MERGEFORMAT""";
            const string secondCode = """DOCVARIABLE "SecondLabel" \* MERGEFORMAT""";
            Assert.Equal(new[] { firstCode, secondCode }, revision.Descendants(W + "delInstrText").Select(node => node.Value.Trim()));
            Assert.Equal(firstCode, Assert.Single(document.Descendants(W + "instrText")).Value.Trim());
            Assert.Equal(new[] { "Before After", "Live LiveCache" }, document.Descendants(W + "p").Select(DocumentText.Read));
            var start = Assert.Single(revision.Elements(W + "bookmarkStart"));
            var finish = Assert.Single(revision.Elements(W + "bookmarkEnd"));
            Assert.Equal("OdsOox1", (string?)start.Attribute(W + "name"));
            Assert.Equal((string?)start.Attribute(W + "id"), (string?)finish.Attribute(W + "id"));
            Assert.Equal("DeletedLeft FirstCache Between ", string.Concat(start.ElementsBeforeSelf().SelectMany(node => node.Descendants(W + "delText")).Select(node => node.Value)));
            var selected = start.ElementsAfterSelf().TakeWhile(node => node != finish).ToArray();
            Assert.Equal(range ? "SecondCache" : "", string.Concat(selected.SelectMany(node => node.Descendants(W + "delText")).Select(node => node.Value)));
            Assert.Equal(range ? new[] { "begin", "separate", "end" } : [],
                selected.SelectMany(node => node.Descendants(W + "fldChar")).Select(node => (string?)node.Attribute(W + "fldCharType")));
        });
    }

    [Theory]
    [InlineData("point-first", true)]
    [InlineData("getter-first", true)]
    [InlineData("two-getters", false)]
    [InlineData("reused", false)]
    [InlineData("range", false)]
    public async Task DeletedPointAndStaticGetterShareOnlyAQualifiedRevision(string shape, bool retained)
    {
        const string point = """
            <office:annotation office:name="HistoryPoint" xmlns:dc="http://purl.org/dc/elements/1.1/">
              <dc:creator>Point Author</dc:creator><text:p>Point body.</text:p>
            </office:annotation>
            """;
        const string cacheWarning = "Word can keep a deleted field's cached value after a variable edit and rejection.";
        const string getterLoss = "Deleted variable bindings have no qualified history mapping and are omitted.";
        const string pointLoss = "This annotation in deleted content has no qualified native comment anchor and is omitted.";
        var getter = StaticGetter("HistoricalLabel", "OldCache");
        var historical = shape switch
        {
            "getter-first" => getter + " Between " + point,
            "two-getters" => point + " Between " + getter + " and " + getter,
            "range" => point + " Between " + getter + "<office:annotation-end office:name='HistoryPoint'/>",
            _ => point + " Between " + getter
        };
        var body = HistoricalMark + (shape == "reused" ? HistoricalMark : "");
        using var input = Package(DeletedGetter(historical) + HistoricalDeclaration + body
            + "<text:p>Live " + StaticGetter("HistoricalLabel", "LiveCache") + "</text:p>", "", "");
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.StartsWith(retained ? cacheWarning : pointLoss, Assert.Single(strict.Diagnostics).Message);
        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, lossy);
        if (retained) { Assert.StartsWith(cacheWarning, Assert.Single(lossy.Diagnostics).Message); }
        else
        {
            string[] warnings = shape switch
            {
                "two-getters" => [pointLoss, getterLoss, getterLoss],
                "reused" => [pointLoss, getterLoss, pointLoss, getterLoss],
                _ => [pointLoss, getterLoss]
            };
            Assert.Equal(warnings, lossy.Diagnostics.Select(warning => warning.Message));
        }

        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            const string binding = """DOCVARIABLE "HistoricalLabel" \* MERGEFORMAT""";
            Assert.Equal(binding, Assert.Single(document.Descendants(W + "instrText")).Value.Trim());
            if (!retained)
            {
                Assert.Empty(document.Descendants(W + "delInstrText"));
                Assert.Empty(document.Descendants(W + "commentReference"));
                return;
            }

            var revision = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal("History Author", (string?)revision.Attribute(W + "author"));
            Assert.Equal(binding, Assert.Single(revision.Descendants(W + "delInstrText")).Value.Trim());
            var reference = Assert.Single(revision.Descendants(W + "commentReference"));
            Assert.Empty(document.Descendants(W + "commentRangeStart"));
            var comment = Assert.Single(Read(zip, "word/comments.xml").Descendants(W + "comment"));
            Assert.Equal((string?)comment.Attribute(W + "id"), (string?)reference.Attribute(W + "id"));
            Assert.Equal("Point body.", Assert.Single(comment.Descendants(W + "t")).Value);
            var before = string.Concat(Assert.IsType<XElement>(reference.Parent).ElementsBeforeSelf()
                .SelectMany(run => run.Descendants(W + "delText")).Select(text => text.Value));
            Assert.Equal(shape == "getter-first" ? "DeletedLeft OldCache Between " : "DeletedLeft ", before);
            Assert.Equal(shape == "getter-first" ? "DeletedLeft OldCache Between DeletedRight" : "DeletedLeft Between OldCache DeletedRight",
                string.Concat(revision.Descendants(W + "delText").Select(text => text.Value)));
        });
    }

    [Theory]
    [InlineData("crossing-bookmark")]
    [InlineData("reused-bookmark")]
    [InlineData("mixed-unmapped")]
    [InlineData("unmapped-second")]
    [InlineData("unmapped-last")]
    public async Task UnqualifiedHistoricalGetterFragmentsKeepTheirOrderedLoss(string shape)
    {
        const string getterLoss = "Deleted variable bindings have no qualified history mapping and are omitted.";
        const string bookmarkLoss = "Bookmark identities in deleted content have no qualified history binding and are omitted.";
        const string typeLoss = "This variable type, expression, chapter numbering or cross-story update has no qualified native mapping; its cached displays are retained.";
        var historical = StaticGetter("HistoricalLabel", "FirstCache") + " Between ";
        historical += shape switch
        {
            "crossing-bookmark" => "<text:bookmark-start text:name='HistoryPoint'/>",
            "reused-bookmark" or "mixed-unmapped" => "<text:bookmark text:name='HistoryPoint'/>",
            _ => ""
        };
        historical += StaticGetter("SecondLabel", "SecondCache");
        if (shape == "unmapped-last") { historical += StaticGetter("LastLabel", "ThirdCache"); }
        var declarations = shape is "unmapped-second" or "mixed-unmapped" ? DeclareSecondHistoricalLabel("float", "value", "2")
            : DeclareSecondHistoricalLabel("string", "string-value", "SecondValue");
        if (shape == "unmapped-last")
        {
            declarations = declarations.Replace("</text:user-field-decls>",
                "<text:user-field-decl text:name='LastLabel' office:value-type='float' office:value='2'/></text:user-field-decls>",
                StringComparison.Ordinal);
        }
        var body = shape switch
        {
            "crossing-bookmark" => HistoricalMark.Replace("After</text:p>", "After<text:bookmark-end text:name='HistoryPoint'/></text:p>", StringComparison.Ordinal),
            "reused-bookmark" => HistoricalMark + HistoricalMark,
            _ => HistoricalMark
        };
        using var input = Package(DeletedGetter(historical) + declarations + body, "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        string[] diagnostics = shape switch
        {
            "crossing-bookmark" => [getterLoss, bookmarkLoss, getterLoss],
            "reused-bookmark" => [getterLoss, bookmarkLoss, getterLoss, getterLoss, bookmarkLoss, getterLoss],
            "mixed-unmapped" => [typeLoss, getterLoss, bookmarkLoss, getterLoss],
            "unmapped-last" => [typeLoss, getterLoss, getterLoss, getterLoss],
            _ => [typeLoss, getterLoss, getterLoss]
        };
        Assert.Equal(diagnostics, sink.Diagnostics.Select(d => d.Message));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var document = Read(zip, "word/document.xml");
        Assert.Empty(document.Descendants(W + "delInstrText"));
        Assert.Empty(document.Descendants(W + "bookmarkStart"));
        Assert.Empty(document.Descendants(W + "bookmarkEnd"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("late")]
    [InlineData("ordinary")]
    [InlineData("nested")]
    [InlineData("duplicate")]
    [InlineData("nested-cache")]
    [InlineData("missing-second")]
    public async Task HistoricalPreludeDoesNotPermitInvalidVariableUses(string shape)
    {
        const string getter = "<text:user-field-get text:name='HistoricalLabel'>cache</text:user-field-get>";
        const string mark = "<text:p>Before <text:change text:change-id='history'/>After</text:p>";
        var body = shape switch
        {
            "missing" => DeletedGetter(getter) + mark,
            "late" => DeletedGetter(getter) + mark + HistoricalDeclaration,
            "ordinary" => "<text:p>" + getter + "</text:p>" + HistoricalDeclaration,
            "nested" => DeletedGetter("<text:span>" + getter + "</text:span>") + HistoricalDeclaration + mark,
            "duplicate" => DeletedGetter(getter) + HistoricalDeclaration + HistoricalDeclaration + mark,
            "missing-second" => DeletedGetter(getter + StaticGetter("SecondLabel", "SecondCache")) + HistoricalDeclaration + mark,
            _ => DeletedGetter("<text:user-field-get text:name='HistoricalLabel'><text:span>cache</text:span></text:user-field-get>")
                + HistoricalDeclaration + mark
        };
        using var input = Package(body, "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task HistoricalGetterInAWholeDeletedBlockRetainsTheExistingLoss()
    {
        var historical = "<text:user-field-get text:name='HistoricalLabel'>old cache</text:user-field-get>";
        using var input = Package(DeletedGetter(historical) + HistoricalDeclaration +
            "<text:p>Before</text:p><text:change text:change-id='history'/><text:p>After</text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task DeferredHistoricalGetterAdmissionPermitsSameRootReplay()
    {
        const string getter = "<text:user-field-get text:name='HistoricalLabel'>cache</text:user-field-get>";
        using var input = Package(DeletedGetter(getter) + HistoricalDeclaration +
            "<text:p>Before <text:change text:change-id='history'/>After</text:p>", "", "");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), Convert, 8 * 1024 * 1024);
    }

    private const string HistoricalDeclaration =
        "<text:user-field-decls><text:user-field-decl text:name='HistoricalLabel' office:value-type='string' office:string-value='SharedValue'/></text:user-field-decls>";

    private const string HistoricalMark = "<text:p>Before <text:change text:change-id='history'/>After</text:p>";

    private static string StaticGetter(string name, string cache)
        => $"<text:user-field-get text:name='{name}'>{cache}</text:user-field-get>";

    private static string DeclareSecondHistoricalLabel(string type, string valueAttribute, string value)
        => HistoricalDeclaration.Replace("</text:user-field-decls>",
            $"<text:user-field-decl text:name='SecondLabel' office:value-type='{type}' office:{valueAttribute}='{value}'/></text:user-field-decls>",
            StringComparison.Ordinal);

    private static string DeletedGetter(string getter)
        => "<text:tracked-changes><text:changed-region text:id='history'><text:deletion>" +
            "<office:change-info xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:creator>History Author</dc:creator><dc:date>2026-12-02T10:20:30Z</dc:date></office:change-info>" +
            "<text:p>DeletedLeft " + getter + " DeletedRight</text:p></text:deletion></text:changed-region></text:tracked-changes>";

    [Theory]
    [InlineData("<text:p><text:variable-get text:name=\"Missing\">cached</text:variable-get></text:p>")]
    [InlineData("<text:variable-decls><text:variable-decl text:name=\"Client\" office:value-type=\"string\"/></text:variable-decls>")]
    [InlineData("<text:p><text:variable-set text:name=\"Client\" office:value-type=\"float\" office:value=\"1\">1</text:variable-set></text:p>")]
    [InlineData("<text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\" office:boolean-value=\"true\">true</text:variable-set></text:p>")]
    [InlineData("<text:p><text:sequence-ref>1</text:sequence-ref></text:p>")]
    [InlineData("<text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\"><text:span>nested</text:span></text:variable-set></text:p>")]
    public async Task MalformedVariableIdentityTypeAndCacheMarkupFailWithCleanup(string body)
    { using var input = Package(Declarations + body, "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("<text:p><text:variable-get text:name=\"Client\">cached</text:variable-get></text:p>")]
    [InlineData("<text:p><text:variable-input text:name=\"Client\" office:value-type=\"string\">cached</text:variable-input></text:p>")]
    [InlineData("<text:p><text:variable-set xmlns:ooow=\"http://openoffice.org/2004/writer\" text:name=\"Client\" office:value-type=\"string\" text:formula=\"ooow:Client+1\">cached</text:variable-set></text:p>")]
    [InlineData("<text:p><text:user-field-get text:name=\"User\" text:display=\"formula\">cached</text:user-field-get></text:p>")]
    [InlineData("<text:p><text:sequence-ref text:ref-name=\"Missing\" text:reference-format=\"value\">cached</text:sequence-ref></text:p>")]
    public async Task UnmappedStatefulBehaviorRequiresLossPermissionAndRetainsCaches(string body)
    {
        using var input = Package(Declarations + body, "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { using var zip = ZipFile.OpenRead(path); Assert.Equal("cached", DocumentText.Read(Read(zip, "word/document.xml").Descendants(W + "p").Single())); });
    }
}
