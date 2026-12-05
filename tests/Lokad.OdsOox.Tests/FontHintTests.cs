using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class FontHintTests
{
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace S = SpreadsheetViewTests.S;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/font-expectations.json");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnboundWriterContentDuplicateKeepsOutputAndTheStylesDiagnostic(bool bodyText)
    {
        using var source = WriterFontDuplicate(bodyText, "Arial", "", "system");
        using var omission = WriterFontDuplicate(bodyText, "Arial", "", null);
        var sourceSink = new SpreadsheetConversionTests.DiagnosticSink();
        var omissionSink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(omission, true, UnsupportedContentHandling.AllowLossy, omissionSink),
            await Convert(source, true, UnsupportedContentHandling.AllowLossy, sourceSink));
        var warning = Assert.Single(sourceSink.Diagnostics);
        Assert.Equal(Assert.Single(omissionSink.Diagnostics), warning);
        Assert.Equal("styles.xml", warning.Part);
        Assert.Contains("System generic font selection", warning.Message);

        source.Position = 0;
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, true, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Same(error.Diagnostic, Assert.Single(strict.Diagnostics));
        Assert.Equal(warning.Part, error.Diagnostic.Part);
        Assert.Equal(warning.Message, error.Diagnostic.Message);
    }

    [Theory]
    [InlineData("Tahoma", "")]
    [InlineData("Arial", "font-name")]
    [InlineData("Arial", "font-name-asian")]
    [InlineData("Arial", "font-name-complex")]
    public async Task DistinctOrPotentiallyUsedWriterContentFacesKeepBothDiagnostics(string family, string alias)
    {
        var automatic = alias.Length == 0 ? "" : $$"""
            <style:style style:name="Unused" style:family="text">
              <style:text-properties style:{{alias}}="Witness"/>
            </style:style>
            """;
        using var source = WriterFontDuplicate(false, family, automatic, "system");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(source, true, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(new[] { "styles.xml", "content.xml" }, sink.Diagnostics.Select(diagnostic => diagnostic.Part));
        Assert.All(sink.Diagnostics, diagnostic => Assert.Contains("System generic font selection", diagnostic.Message));
    }

    [Fact]
    public async Task UnboundWriterContentDuplicateStillValidatesItsPitch()
    {
        using var source = WriterFontDuplicate(false, "Arial", "", "system");
        Change(source, "content.xml", xml => xml.Descendants(Style + "font-face").Single().SetAttributeValue(Style + "font-pitch", "invalid"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, true, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("font pitch is invalid", error.Diagnostic.Message);
        Assert.Collection(sink.Diagnostics, warning => Assert.Equal("styles.xml", warning.Part), invalid => Assert.Same(error.Diagnostic, invalid));
    }

    [Fact]
    public async Task RefusedWriterFontPrologueReportsAtTheOriginalSinkAndDoesNotRetry()
    {
        using var source = WriterFontDuplicate(false, "Arial", "", "system");
        using var output = new MemoryStream();
        var payload = ZipPartReadStream.FindPayload(source.ToArray(), "content.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var reads = 0;
        budget.BeforeAdmission = () =>
        {
            if (source.Position == payload && budget.Requests[^1] == 128 * 1024 && ++reads == 2)
            { budget.RefuseAt = budget.Admissions; }
        };
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(2, reads);
        Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Collection(sink.Diagnostics, warning => Assert.Equal("styles.xml", warning.Part), refusal => Assert.Same(error.Diagnostic, refusal));
        Assert.Equal(0, budget.Current);
        Assert.True(source.CanRead && output.CanWrite);
    }

    [Theory]
    [InlineData("-asian")]
    [InlineData("-complex")]
    public async Task RepeatedWriterScriptFontHintKeepsOnlyTheDeclaredFaceDiagnostic(string suffix)
    {
        using var source = WriterScriptHint(suffix, "Arial", "variable", "Witness", "system", named: true, writer: true);
        using var omission = WriterScriptHint(suffix, "Arial", "variable", "Witness", null, named: true, writer: true);
        var sourceSink = new SpreadsheetConversionTests.DiagnosticSink();
        var omissionSink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(omission, true, UnsupportedContentHandling.AllowLossy, omissionSink),
            await Convert(source, true, UnsupportedContentHandling.AllowLossy, sourceSink));
        var diagnostic = Assert.Single(sourceSink.Diagnostics);
        Assert.Equal(Assert.Single(omissionSink.Diagnostics), diagnostic);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains("System generic font selection", diagnostic.Message);

        source.Position = 0;
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, true, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(diagnostic.Message, Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(diagnostic.Part, error.Diagnostic.Part);
    }

    [Theory]
    [InlineData("-asian", "Liberation Serif", "variable", "Witness", true, true)]
    [InlineData("-asian", "Arial", "fixed", "Witness", true, true)]
    [InlineData("-complex", "Arial", "variable", null, true, true)]
    [InlineData("-complex", "Arial", "variable", "Witness", false, true)]
    [InlineData("-asian", "Arial", "variable", "Witness", true, false)]
    [InlineData("", "Arial", "variable", "Witness", true, true)]
    public async Task DistinctOrUnqualifiedWriterScriptHintsKeepTheirOwnDiagnostic(
        string suffix, string family, string pitch, string? alias, bool named, bool writer)
    {
        using var source = WriterScriptHint(suffix, family, pitch, alias, "system", named, writer);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(source, true, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count(diagnostic => diagnostic.Message.Contains("System generic font selection", StringComparison.Ordinal)));
    }

    private static MemoryStream WriterScriptHint(string suffix, string family, string pitch, string? alias, string? generic,
        bool named, bool writer)
    {
        const string face = """
            <office:font-face-decls><style:font-face style:name="Witness" svg:font-family="Arial"
              style:font-family-generic="system" style:font-pitch="variable"/></office:font-face-decls>
            """;
        var section = named ? "styles" : "automatic-styles";
        var familyNamespace = suffix.Length == 0 ? "fo" : "style";
        var aliasHint = alias is null ? "" : $" style:font-name{suffix}=\"{alias}\"";
        var genericHint = generic is null ? "" : $" style:font-family-generic{suffix}=\"{generic}\"";
        var style = $"""
            <office:{section}><style:style style:name="Report" style:family="paragraph">
              <style:text-properties {familyNamespace}:font-family{suffix}="{family}" style:font-pitch{suffix}="{pitch}"{aliasHint}{genericHint}/>
            </style:style></office:{section}>
            """;
        var body = named ? """<text:p text:style-name="Report">Script label</text:p>""" : "<text:p>Script label</text:p>";
        var input = TextDocumentConversionTests.Package(body, "", face + style);
        if (writer) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        return input;
    }

    private static MemoryStream WriterFontDuplicate(bool bodyText, string family, string automatic, string? contentGeneric)
    {
        const string stylesFace = """
            <office:font-face-decls><style:font-face style:name="Witness" svg:font-family="Arial"
              style:font-family-generic="system" style:font-pitch="variable"/></office:font-face-decls>
            """;
        const string bodyStyles = """
            <office:styles>
              <style:style style:name="Standard" style:family="paragraph"/>
              <style:style style:name="Text_20_body" style:family="paragraph" style:display-name="Text body"
                style:parent-style-name="Standard" style:class="text"/>
            </office:styles><office:automatic-styles/><office:master-styles/>
            """;
        var input = TextDocumentConversionTests.Package("<text:p>Keep this paragraph</text:p>", automatic, stylesFace + (bodyText ? bodyStyles : ""));
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        Change(input, "content.xml", xml => xml.Root?.AddFirst(new XElement(Office + "font-face-decls", new XElement(Style + "font-face",
            new XAttribute(Style + "name", "Witness"), new XAttribute(Svg + "font-family", family), new XAttribute(Style + "font-pitch", "variable"),
            contentGeneric is null ? null : new XAttribute(Style + "font-family-generic", contentGeneric)))));
        return input;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllFiveAuthoredFamiliesAndDocumentPitchHaveIndependentLiveBindingIntent(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        await Inspect(fixture.Output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectFamiliesAndHintsHaveTheSameNativeMeaningAsFontDeclarations(bool document)
    {
        var direct = await FeatureFixtureSource.CreateAsync(document ? "fonts-direct.odt.xml" : "fonts-direct.ods.xml");
        var aliases = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        Assert.Equal(aliases.Output, direct.Output);
        await Inspect(direct.Output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatchingAliasesAndDirectHintsHaveTheSameOutputAsDeclarations(bool document)
    {
        var coherent = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        var aliases = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        Assert.Equal(aliases.Output, coherent.Output);
        await Inspect(coherent.Output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MatchingNamesAllowCaseDifferencesAndIndependentXmlAttributeSpelling(bool document, bool upperCase)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            foreach (var properties in xml.Descendants(Style + "text-properties"))
            {
                foreach (var attribute in properties.Attributes())
                {
                    if (attribute.Name.LocalName == "font-family" && upperCase) { attribute.Value = attribute.Value.ToUpperInvariant(); }
                    if (attribute.Name.LocalName is "font-family-generic" or "font-pitch") { attribute.Value = " \t" + attribute.Value + "\n "; }
                }
                var attributes = properties.Attributes().Reverse().Select(attribute => new XAttribute(attribute)).ToArray();
                properties.RemoveAttributes(); properties.Add(attributes);
            }
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "alias", Style.NamespaceName);
            xml.Root?.Attribute(XNamespace.Xmlns + "style")?.Remove();
        });
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectHintsFillOnlyMissingAliasDeclarationFields(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var face = xml.Descendants(Style + "font-face").First();
            face.Attribute(Style + "font-family-generic")?.Remove(); face.Attribute(Style + "font-pitch")?.Remove();
        });
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false, "generic")]
    [InlineData(true, "generic")]
    [InlineData(true, "pitch")]
    public async Task ConflictingInlineAndAliasHintsRequireLossAndKeepDeclaredValues(bool document, string conflict)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(Style + "text-properties").First()
            .SetAttributeValue(Style + (conflict == "generic" ? "font-family-generic" : "font-pitch"), conflict == "generic" ? "swiss" : "fixed"));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("Conflicting", Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData(false, "asian", "東")]
    [InlineData(true, "asian", "東")]
    [InlineData(false, "complex", "אב")]
    [InlineData(true, "complex", "אב")]
    public async Task MatchingScriptAliasesReceiveHintsAtTheActualTextBinding(bool document, string script, string text)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            xml.Descendants(Office + "font-face-decls").Single().Add(new XElement(Style + "font-face",
                new XAttribute(Style + "name", "ScriptFace"), new XAttribute(Svg + "font-family", "Tahoma")));
            var properties = xml.Descendants(Style + "text-properties").First();
            properties.SetAttributeValue(Style + ("font-name-" + script), "ScriptFace");
            properties.SetAttributeValue(Style + ("font-family-" + script), "Tahoma");
            properties.SetAttributeValue(Style + ("font-family-generic-" + script), "swiss");
            if (document) { properties.SetAttributeValue(Style + ("font-pitch-" + script), "variable"); }
            xml.Descendants(XName.Get("p", "urn:oasis:names:tc:opendocument:xmlns:text:1.0")).First().Value = text;
        });
        var output = await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        var face = document ? JsonSerializer.SerializeToElement(new { text, script, font = "Tahoma", family = "swiss", pitch = "variable" })
            : JsonSerializer.SerializeToElement(new { cell = "A1", text, font = "Tahoma", family = "swiss" });
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Fonts", fontFaces = new[] { face } });
        await Inspect(output, document, path => Assert.Empty(FontExpectations.Check(path, intent, document)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MatchingAliasesKeepTheirDeclaringPartAndCommonFallback(bool document, bool commonUse)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        if (commonUse)
        {
            Change(input, "content.xml", xml => xml.Descendants(XName.Get(document ? "p" : "table-cell",
                document ? "urn:oasis:names:tc:opendocument:xmlns:text:1.0" : "urn:oasis:names:tc:opendocument:xmlns:table:1.0"))
                .ElementAt(1).SetAttributeValue(XName.Get("style-name", document ? "urn:oasis:names:tc:opendocument:xmlns:text:1.0" : "urn:oasis:names:tc:opendocument:xmlns:table:1.0"), "Foreign"));
            AddStyles(input, "<office:font-face-decls><style:font-face style:name=\"Roman\" svg:font-family=\"Arial\" style:font-family-generic=\"swiss\" style:font-pitch=\"variable\"/></office:font-face-decls><office:styles><style:style style:name=\"Foreign\" style:family=\""
                + (document ? "paragraph" : "table-cell") + "\"><style:text-properties style:font-name=\"Roman\" fo:font-family=\"Arial\" style:font-family-generic=\"swiss\"/></style:style></office:styles>");
            if (!document) { Change(input, "styles.xml", xml => xml.Descendants(Style + "font-face").Attributes(Style + "font-pitch").Remove()); }
        }
        else
        {
            Change(input, "content.xml", xml => xml.Descendants(Style + "font-face").First().Remove());
            AddStyles(input, "<office:font-face-decls><style:font-face style:name=\"Roman\" svg:font-family=\"Times New Roman\" style:font-family-generic=\"roman\""
                + (document ? " style:font-pitch=\"variable\"" : "") + "/></office:font-face-decls><office:styles/>");
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, document, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        await Inspect(output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommonMatchingHintsNeverBorrowAContentLocalAlias(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        AddStyles(input, "<office:styles><style:style style:name=\"Foreign\" style:family=\"" + (document ? "paragraph" : "table-cell")
            + "\"><style:text-properties style:font-name=\"Roman\" fo:font-family=\"Times New Roman\" style:font-family-generic=\"roman\"/></style:style></office:styles>");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("styles.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatchingAliasesDoNotConcealUnsupportedDirectHintValues(bool system)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(system ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(Style + "text-properties").First()
            .SetAttributeValue(Style + (system ? "font-family-generic" : "font-pitch"), system ? "system" : "fixed"));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, system, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, system, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains(system ? "System generic" : "no native pitch", Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("tables")]
    [InlineData("lists")]
    public async Task MatchingWordTableAndListFontsUseTheSharedScopedReader(string name)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(name + ".odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var declarations = xml.Root?.Element(Office + "font-face-decls");
            if (declarations is null) { declarations = new XElement(Office + "font-face-decls"); xml.Root?.AddFirst(declarations); }
            declarations.Add(new XElement(Style + "font-face", new XAttribute(Style + "name", "Coherent"),
                new XAttribute(Svg + "font-family", "Times New Roman"), new XAttribute(Style + "font-family-generic", "roman"), new XAttribute(Style + "font-pitch", "variable")));
            var properties = new XElement(Style + "text-properties", new XAttribute(Style + "font-name", "Coherent"),
                new XAttribute(XName.Get("font-family", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"), "Times New Roman"),
                new XAttribute(Style + "font-family-generic", "roman"), new XAttribute(Style + "font-pitch", "variable"));
            if (name == "tables")
            {
                var existing = xml.Descendants(Style + "style").First(node => (string?)node.Attribute(Style + "family") == "table-cell").Element(Style + "text-properties") ?? throw new InvalidDataException();
                foreach (var attribute in properties.Attributes()) { existing.SetAttributeValue(attribute.Name, attribute.Value); }
            }
            else { xml.Descendants(XName.Get("list-level-style-number", "urn:oasis:names:tc:opendocument:xmlns:text:1.0")).First().Add(properties); }
        });
        var output = await Convert(input, true, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        input.Position = 0;
        Change(input, "content.xml", xml =>
        {
            var properties = xml.Descendants(Style + "text-properties").Single(node => (string?)node.Attribute(Style + "font-name") == "Coherent");
            properties.Attribute(XName.Get("font-family", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"))?.Remove();
            properties.Attribute(Style + "font-family-generic")?.Remove(); properties.Attribute(Style + "font-pitch")?.Remove();
        });
        Assert.Equal(output, await Convert(input, true, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        await Inspect(output, true, path => Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json"), name)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatchingAliasHintAdmissionAndCancellationRefundTheBorrowedRoot(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-coherent.odt.xml" : "fonts-coherent.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectHintAttributeOrderPrefixesAndXmlTokenWhitespaceDoNotChangeOutput(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-direct.odt.xml" : "fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            foreach (var properties in xml.Descendants(Style + "text-properties"))
            {
                foreach (var attribute in properties.Attributes().Where(attribute => attribute.Name.Namespace == Style))
                { attribute.Value = " \t" + attribute.Value + "\n "; }
                var attributes = properties.Attributes().Reverse().Select(attribute => new XAttribute(attribute)).ToArray();
                properties.RemoveAttributes(); properties.Add(attributes);
            }
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "alias", Style.NamespaceName);
            xml.Root?.Attribute(XNamespace.Xmlns + "style")?.Remove();
        });
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Theory]
    [InlineData(false, "asian", "東")]
    [InlineData(true, "asian", "東")]
    [InlineData(false, "complex", "אב")]
    [InlineData(true, "complex", "אב")]
    public async Task DirectScriptHintsBindToTheirOwnFaceAndActualText(bool document, string script, string text)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-direct.odt.xml" : "fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var properties = xml.Descendants(Style + "text-properties").First();
            properties.SetAttributeValue(Style + ("font-family-" + script), "Tahoma");
            properties.SetAttributeValue(Style + ("font-family-generic-" + script), "swiss");
            if (document) { properties.SetAttributeValue(Style + ("font-pitch-" + script), "variable"); }
            xml.Descendants(XName.Get("p", "urn:oasis:names:tc:opendocument:xmlns:text:1.0")).First().Value = text;
        });
        var output = await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        using var intent = JsonDocument.Parse("{\"sheet\":\"Fonts\",\"fontFaces\":[{\"cell\":\"A1\",\"text\":\"" + text
            + "\",\"script\":\"" + script + "\",\"font\":\"Tahoma\",\"family\":\"swiss\"" + (document ? ",\"pitch\":\"variable\"" : "") + "}]}");
        await Inspect(output, document, path => Assert.Empty(FontExpectations.Check(path, intent.RootElement, document)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectHintsFollowNamedParentsAndInactiveChildHintsDoNotOverrideThem(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-direct.odt.xml" : "fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddStyles(input, "<office:styles><style:style style:name=\"Parent\" style:family=\"" + (document ? "paragraph" : "table-cell")
            + "\"><style:text-properties fo:font-family=\"Times New Roman\" style:font-family-generic=\"roman\""
            + (document ? " style:font-pitch=\"variable\"" : "") + "/></style:style></office:styles>");
        Change(input, "content.xml", xml =>
        {
            var style = xml.Descendants(Style + "style").First();
            style.SetAttributeValue(Style + "parent-style-name", "Parent");
            style.Element(Style + "text-properties")?.ReplaceWith(new XElement(Style + "text-properties",
                new XAttribute(Style + "font-family-generic", "system"), new XAttribute(Style + "font-pitch", "fixed")));
        });
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, document, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        await Inspect(output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Fact]
    public async Task DirectAndDeclaredHintsForOneWordFaceShareTheSameConflictPolicy()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Root?.AddFirst(new XElement(Office + "font-face-decls",
            new XElement(Style + "font-face", new XAttribute(Style + "name", "Unused"),
                new XAttribute(Svg + "font-family", "Times New Roman"), new XAttribute(Style + "font-family-generic", "swiss")))));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, true, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, true, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("Conflicting hints", Assert.Single(sink.Diagnostics).Message);
        using var intent = JsonDocument.Parse("{\"fontFaces\":[{\"text\":\"Roman\",\"font\":\"Times New Roman\",\"family\":\"swiss\",\"pitch\":\"variable\"}]}");
        await Inspect(output, true, path => Assert.Empty(FontExpectations.Check(path, intent.RootElement, true)));
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "-asian")]
    [InlineData(true, "-asian")]
    [InlineData(false, "-complex")]
    [InlineData(true, "-complex")]
    public async Task DirectHintsWithoutTheirOwnFaceNeverChangeInheritedOrAliasedFonts(bool document, string suffix)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var properties = xml.Descendants(Style + "text-properties").First();
            properties.SetAttributeValue(Style + ("font-family-generic" + suffix), "system");
            properties.SetAttributeValue(Style + ("font-pitch" + suffix), "fixed");
        });
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false, "generic", true)]
    [InlineData(true, "generic", true)]
    [InlineData(false, "pitch", true)]
    [InlineData(true, "pitch", true)]
    [InlineData(false, "generic", false)]
    [InlineData(true, "generic", false)]
    [InlineData(false, "pitch", false)]
    [InlineData(true, "pitch", false)]
    public async Task MalformedDirectHintsFailEvenWhenTheyWouldBeInactive(bool document, string invalid, bool active)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-direct.odt.xml" : "fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var properties = xml.Descendants(Style + "text-properties").First();
            if (!active) { properties.Attribute(XName.Get("font-family", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"))?.Remove(); }
            properties.SetAttributeValue(Style + (invalid == "generic" ? "font-family-generic" : "font-pitch"), "invalid");
        });
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("content.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AliasesCombinedWithDirectHintsRequireExplicitLossPermission(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var properties = xml.Descendants(Style + "text-properties").First();
            properties.SetAttributeValue(XName.Get("font-family", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"), "Arial");
            properties.SetAttributeValue(Style + "font-family-generic", "swiss");
        });
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("no qualified precedence", Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectHintsShareExistingSystemFamilyAndSpreadsheetPitchLossPolicies(bool system)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(Style + "text-properties").First()
            .SetAttributeValue(Style + (system ? "font-family-generic" : "font-pitch"), system ? "system" : "fixed"));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(system ? "System generic" : "no native pitch", Assert.Single(sink.Diagnostics).Message);
        if (!system) { Assert.Equal(fixture.Output, output); }
        using var intent = JsonDocument.Parse("{\"sheet\":\"Fonts\",\"fontFaces\":[{\"cell\":\"A1\",\"font\":\"Times New Roman\",\"family\":\"" + (system ? "none" : "roman") + "\"}]}");
        await Inspect(output, false, path => Assert.Empty(FontExpectations.Check(path, intent.RootElement, false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectHintAdmissionAndCancellationRefundTheBorrowedRoot(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts-direct.odt.xml" : "fonts-direct.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XmlTokenWhitespaceAndNamespacePrefixChangesKeepIdenticalNativeHints(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            foreach (var attribute in xml.Descendants(Style + "font-face").Attributes().Where(attribute => attribute.Name.LocalName is "font-family-generic" or "font-pitch"))
            { attribute.Value = " \t" + attribute.Value + "\n "; }
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "alias", Style.NamespaceName);
            xml.Root?.Attribute(XNamespace.Xmlns + "style")?.Remove();
        });
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Theory]
    [InlineData(false, "generic")]
    [InlineData(true, "generic")]
    [InlineData(false, "pitch")]
    [InlineData(true, "pitch")]
    public async Task InvalidKnownHintValuesFailInBothPolicies(bool document, string invalid)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(Style + "font-face").First()
            .SetAttributeValue(Style + (invalid == "generic" ? "font-family-generic" : "font-pitch"), "unknown"));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("content.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData("family")]
    [InlineData("pitch")]
    [InlineData("case")]
    public async Task ConflictingHintsForOneNativeNameRequireExplicitLossAndKeepTheFirstValue(string conflict)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var original = xml.Descendants(Style + "font-face").First();
            var duplicate = new XElement(original);
            duplicate.SetAttributeValue(Style + "name", "OtherAlias");
            duplicate.SetAttributeValue(Style + (conflict == "pitch" ? "font-pitch" : "font-family-generic"), conflict == "pitch" ? "fixed" : "swiss");
            if (conflict == "case") { duplicate.SetAttributeValue(Svg + "font-family", "'TIMES NEW ROMAN'"); }
            original.Parent?.Add(duplicate);
        });
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, true, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, true, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("Conflicting hints", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(fixture.Output, bytes);
    }

    [Fact]
    public async Task EquivalentAndComplementaryAliasesMergeWithoutDuplicateNativeFaces()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.odt.xml");
        foreach (var complementary in new[] { false, true })
        {
            using var input = Copy(fixture.Input);
            Change(input, "content.xml", xml =>
            {
                var original = xml.Descendants(Style + "font-face").First();
                var other = new XElement(original); other.SetAttributeValue(Style + "name", "OtherAlias");
                if (complementary) { original.Attribute(Style + "font-pitch")?.Remove(); other.Attribute(Style + "font-family-generic")?.Remove(); }
                original.Parent?.Add(other);
            });
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            Assert.Equal(fixture.Output, await Convert(input, true, UnsupportedContentHandling.Strict, sink));
            Assert.Empty(sink.Diagnostics);
        }
    }

    [Fact]
    public async Task CaseVariantNamesWithEqualHintsShareOneNativeFontEntry()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var original = xml.Descendants(Style + "font-face").First();
            var other = new XElement(original); other.SetAttributeValue(Style + "name", "UppercaseAlias");
            other.SetAttributeValue(Svg + "font-family", "'TIMES NEW ROMAN'"); original.Parent?.Add(other);
        });
        Assert.Equal(fixture.Output, await Convert(input, true, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Theory]
    [InlineData(false, "family")]
    [InlineData(true, "family")]
    [InlineData(true, "pitch")]
    [InlineData(false, "font-name")]
    [InlineData(true, "font-name")]
    [InlineData(false, "binding")]
    [InlineData(true, "binding")]
    [InlineData(false, "live-styles")]
    [InlineData(true, "live-font-table")]
    [InlineData(false, "equivalent-styles")]
    [InlineData(true, "equivalent-font-table")]
    [InlineData(false, "inherited-font")]
    [InlineData(false, "equivalent-inherited-font")]
    public async Task IndependentFontIntentFollowsLiveTablesAndDetectsSchemaValidChanges(bool document, string change)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var bytes = Copy(fixture.Output);
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var part = document ? "word/fontTable.xml" : "xl/styles.xml";
            var xml = Read(zip, part);
            var font = document ? xml.Descendants(W + "font").Single(node => (string?)node.Attribute(W + "name") == "Times New Roman")
                : xml.Root?.Element(S + "fonts")?.Elements(S + "font").Single(node => (string?)node.Element(S + "name")?.Attribute("val") == "Times New Roman") ?? throw new InvalidDataException();
            if (change is "family" or "live-styles" or "live-font-table") { font.Element((document ? W : S) + "family")?.SetAttributeValue(document ? W + "val" : "val", document ? "swiss" : "2"); }
            if (change == "pitch") { font.Element(W + "pitch")?.SetAttributeValue(W + "val", "fixed"); }
            if (change == "font-name")
            {
                if (document) { font.SetAttributeValue(W + "name", "Unused substitute"); }
                else { font.Element(S + "name")?.SetAttributeValue("val", "Unused substitute"); }
            }
            if (change == "binding")
            {
                var bodyPart = document ? "word/document.xml" : "xl/worksheets/sheet1.xml";
                var body = Read(zip, bodyPart);
                if (document)
                {
                    var run = body.Descendants(W + "r").Single(node => node.Element(W + "t")?.Value == "Roman");
                    var properties = run.Element(W + "rPr");
                    if (properties is null) { properties = new XElement(W + "rPr"); run.AddFirst(properties); }
                    properties.Element(W + "rFonts")?.Remove();
                    properties.AddFirst(new XElement(W + "rFonts", new XAttribute(W + "ascii", "Arial"), new XAttribute(W + "hAnsi", "Arial")));
                }
                else
                {
                    var cell = body.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A1");
                    cell.SetAttributeValue("s", body.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A2").Attribute("s")?.Value);
                }
                Write(zip, bodyPart, body);
            }
            if (change is "inherited-font" or "equivalent-inherited-font")
            {
                var sheet = Read(zip, "xl/worksheets/sheet1.xml");
                var cell = sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A1");
                var format = xml.Root?.Element(S + "cellXfs")?.Elements().ElementAt(int.Parse((string?)cell.Attribute("s") ?? "0")) ?? throw new InvalidDataException();
                var basis = xml.Root?.Element(S + "cellStyleXfs")?.Elements().First() ?? throw new InvalidDataException();
                var original = (string?)format.Attribute("fontId");
                basis.SetAttributeValue("fontId", change == "inherited-font" ? "0" : original);
                format.SetAttributeValue("applyFont", "0"); format.SetAttributeValue("xfId", "0");
            }
            if (change.StartsWith("live-", StringComparison.Ordinal) || change is "equivalent-styles" or "equivalent-font-table")
            {
                var current = document ? "word/currentFonts.xml" : "xl/currentStyles.xml";
                NativeDocumentMutation.RedirectRelatedPart(zip, document ? "word/document.xml" : "xl/workbook.xml", part,
                    current, document ? "fontTable" : "styles", xml);
            }
            else { Write(zip, part, xml); }
        }
        await Inspect(bytes.ToArray(), document, path =>
        {
            var differences = ContentExpectations.CheckNative(path, Expectations, "fonts");
            if (change.StartsWith("equivalent-", StringComparison.Ordinal)) { Assert.Empty(differences); }
            else { Assert.NotEmpty(differences); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SystemFamilySelectionRemainsDiagnosedWithoutLosingExplicitNames(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(Style + "font-face").First().SetAttributeValue(Style + "font-family-generic", "system"));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("System generic font", Assert.Single(sink.Diagnostics).Message);
        await Inspect(output, document, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains("Times New Roman", Read(zip, document ? "word/styles.xml" : "xl/styles.xml").ToString());
        });
    }

    [Theory]
    [InlineData("fixed")]
    [InlineData("variable")]
    public async Task SpreadsheetPitchRequiresLossPermissionWhileKeepingTheSupportedClassification(string pitch)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(Style + "font-face").First().SetAttributeValue(Style + "font-pitch", pitch));
        await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("no native pitch field", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(fixture.Output, bytes);
    }

    [Theory]
    [InlineData("fixed")]
    [InlineData("variable")]
    public async Task UnusedContentDeclarationAdmitsPitchWithoutChangingNativeFonts(string pitch)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, pitch, "swiss");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, false, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("unrecognized", "system", "A font pitch is invalid.")]
    [InlineData("fixed", "unrecognized", "A generic font family is invalid.")]
    public async Task UnusedContentDeclarationStillValidatesItsHints(string pitch, string generic, string message)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, pitch, generic);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(message, error.Diagnostic.Message);
    }

    [Fact]
    public async Task UnusedContentDeclarationAdmitsSystemFamilyWithoutChangingNativeFonts()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, "variable", "system");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, false, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public async Task UnusedFaceWithoutAFamilyKeepsStrictOutput(string? family)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddFamilyDeclaration(input, family);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, false, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("font-name", false)]
    [InlineData("font-name-asian", false)]
    [InlineData("font-name-complex", false)]
    [InlineData("font-name", true)]
    public async Task ReferencedFaceWithoutAFamilyNeedsLossPermissionAndKeepsExistingFormatting(string attribute, bool direct)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var control = Copy(fixture.Input);
        if (!direct)
        {
            AddStyles(control, """
                <office:styles><style:style style:name="Inherited" style:family="table-cell">
                  <style:text-properties fo:font-family="Times New Roman" style:font-family-generic="roman"
                    style:font-family-asian="Noto Sans CJK JP" style:font-family-complex="Noto Naskh Arabic"/>
                </style:style></office:styles>
                """);
            Change(control, "content.xml", xml =>
            {
                var cellStyle = xml.Descendants(Style + "style").First();
                cellStyle.SetAttributeValue(Style + "parent-style-name", "Inherited");
                var properties = cellStyle.Element(Style + "text-properties") ?? throw new InvalidDataException();
                properties.RemoveAttributes();
            });
        }
        using var input = Copy(control.ToArray());
        AddFamilyDeclaration(input, "");
        Change(input, "content.xml", xml => xml.Descendants(Style + "text-properties").First()
            .SetAttributeValue(Style + attribute, "EmptyFamily"));
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Same(error.Diagnostic, Assert.Single(strict.Diagnostics));
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("no font family", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(control, false, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        Assert.Equal(expected, await Convert(input, false, UnsupportedContentHandling.AllowLossy, lossy));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(lossy.Diagnostics).Message);
    }

    private static void AddFamilyDeclaration(MemoryStream input, string? family)
        => Change(input, "content.xml", xml => xml.Root?.AddFirst(new XElement(Office + "font-face-decls",
            new XElement(Style + "font-face", new XAttribute(Style + "name", "EmptyFamily"),
                family is null ? null : new XAttribute(Svg + "font-family", family)))));

    [Theory]
    [InlineData("Times New Roman, Arial", false)]
    [InlineData("'Times New Roman', 'Tahoma, UI', Impact", false)]
    [InlineData("\"Times New Roman\", 'Arial'", true)]
    public async Task SpreadsheetFontFallbackKeepsFirstFamilyAndReportsLoss(string families, bool direct)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(direct ? "fonts-direct.ods.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        SetFirstSpreadsheetFamily(input, families, direct);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Same(error.Diagnostic, Assert.Single(strict.Diagnostics));
        Assert.Contains("reduced to its first family", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, false, UnsupportedContentHandling.AllowLossy, lossy));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(lossy.Diagnostics).Message);
    }

    [Fact]
    public async Task SpreadsheetQuotedFamilyKeepsALiteralCommaWithLossPermission()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        SetFirstSpreadsheetFamily(input, "'Example, Lab'", true);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("comma in a font family", Assert.Single(strict.Diagnostics).Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var native = await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        await Inspect(native, false, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var fonts = Read(zip, "xl/styles.xml").Descendants(S + "fonts").Single();
            Assert.Contains(fonts.Elements(S + "font"), font => (string?)font.Element(S + "name")?.Attribute("val") == "Example, Lab");
        });
    }

    [Theory]
    [InlineData("Times New Roman,")]
    [InlineData("Times New Roman, 'Arial")]
    [InlineData("'Times New Roman' 'Arial'")]
    public async Task SpreadsheetDoesNotTreatMalformedFontListAsLossyFormatting(string families)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.ods.xml");
        using var input = Copy(fixture.Input);
        SetFirstSpreadsheetFamily(input, families, false);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, policy, sink));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
            Assert.Contains("font family list is invalid", error.Diagnostic.Message, StringComparison.Ordinal);
        }
    }

    private static void SetFirstSpreadsheetFamily(MemoryStream input, string families, bool direct)
        => Change(input, "content.xml", xml =>
        {
            if (direct)
            {
                XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
                xml.Descendants(Style + "text-properties").First().SetAttributeValue(fo + "font-family", families);
            }
            else { xml.Descendants(Style + "font-face").First().SetAttributeValue(Svg + "font-family", families); }
        });

    [Theory]
    [InlineData("font-name")]
    [InlineData("font-name-asian")]
    [InlineData("font-name-complex")]
    public async Task AnUnappliedContentStyleStillKeepsThePitchWarning(string attribute)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, "fixed", "swiss");
        Change(input, "content.xml", xml =>
        {
            xml.Descendants(Office + "automatic-styles").Single().Add(new XElement(Style + "style",
                new XAttribute(Style + "name", "UnappliedCellStyle"), new XAttribute(Style + "family", "table-cell"),
                new XElement(Style + "text-properties", new XAttribute(Style + attribute, "ProbeFace"))));
        });
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Contains("no native pitch field", error.Diagnostic.Message);
    }

    [Fact]
    public async Task AContentFaceDoesNotShadowAnUnappliedNamedStyleFont()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, "fixed", "swiss");
        AddStyles(input, """
            <office:font-face-decls><style:font-face style:name="ProbeFace" svg:font-family="Courier New" style:font-family-generic="modern" style:font-pitch="variable"/></office:font-face-decls>
            <office:styles><style:style style:name="NamedProbe" style:family="table-cell"><style:text-properties style:font-name="ProbeFace"/></style:style></office:styles>
            """);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("styles.xml", warning.Part);
        Assert.Contains("no native pitch field", warning.Message);
        await Inspect(bytes, false, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var styles = Read(zip, "xl/styles.xml");
            var named = styles.Descendants(S + "cellStyle").Single(node => (string?)node.Attribute("name") == "NamedProbe");
            var styleId = (int?)named.Attribute("xfId") ?? throw new InvalidDataException();
            var style = styles.Descendants(S + "cellStyleXfs").Single().Elements(S + "xf").ElementAt(styleId);
            var fontId = (int?)style.Attribute("fontId") ?? throw new InvalidDataException();
            var font = styles.Descendants(S + "fonts").Single().Elements(S + "font").ElementAt(fontId);
            Assert.Equal("Courier New", (string?)font.Element(S + "name")?.Attribute("val"));
        });
    }

    [Fact]
    public async Task AnOpaqueDrawingObjectKeepsGenericFamilyAndPitchDiagnostics()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("live-column-charts.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, "fixed", "system");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("System generic font selection", Assert.Single(sink.Diagnostics).Message);
        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, false, UnsupportedContentHandling.AllowLossy, lossy));
        Assert.Collection(lossy.Diagnostics,
            family => Assert.Equal(error.Diagnostic.Message, family.Message),
            pitch => Assert.Contains("no native pitch field", pitch.Message));
    }

    [Fact]
    public async Task AContentFaceWithSourceChildrenKeepsItsDiagnostics()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts-direct.ods.xml");
        using var input = Copy(fixture.Input);
        AddContentFace(input, "fixed", "system");
        Change(input, "content.xml", xml => xml.Descendants(Style + "font-face").Single().Add(new XElement(Svg + "font-face-src",
            new XElement(Svg + "font-face-name", new XAttribute(Svg + "name", "Arial")))));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(fixture.Output, await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Collection(sink.Diagnostics,
            family => Assert.Contains("System generic font selection", family.Message),
            pitch => Assert.Contains("no native pitch field", pitch.Message),
            source => Assert.Contains("Font-source declarations", source.Message));
    }

    private static void AddContentFace(MemoryStream input, string pitch, string generic)
        => Change(input, "content.xml", xml => xml.Root?.AddFirst(new XElement(Office + "font-face-decls",
            new XElement(Style + "font-face", new XAttribute(Style + "name", "ProbeFace"),
                new XAttribute(Svg + "font-family", "Arial"), new XAttribute(Style + "font-family-generic", generic),
                new XAttribute(Style + "font-pitch", pitch)))));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EqualAliasesInDifferentSourcePartsRetainTheirOwnFontAndHints(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            if (document) { xml.Descendants(Office + "text").Single().Elements().ElementAt(1).SetAttributeValue(XName.Get("style-name", "urn:oasis:names:tc:opendocument:xmlns:text:1.0"), "Foreign"); }
            else { xml.Descendants(XName.Get("table-cell", "urn:oasis:names:tc:opendocument:xmlns:table:1.0")).ElementAt(1).SetAttributeValue(XName.Get("style-name", "urn:oasis:names:tc:opendocument:xmlns:table:1.0"), "Foreign"); }
        });
        AddStyles(input, "<office:font-face-decls><style:font-face style:name=\"Roman\" svg:font-family=\"Arial\" style:font-family-generic=\"swiss\"/></office:font-face-decls><office:styles><style:style style:name=\"Foreign\" style:family=\"" + (document ? "paragraph" : "table-cell") + "\"><style:text-properties style:font-name=\"Roman\"/></style:style></office:styles>");
        var output = await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        await Inspect(output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewRichTextFaceWithoutAHintClearsTheInheritedCellClassification(bool directName)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
            xml.Descendants(Office + "font-face-decls").Single().Add(new XElement(Style + "font-face", new XAttribute(Style + "name", "Plain"), new XAttribute(Svg + "font-family", "Tahoma")));
            xml.Descendants(Office + "automatic-styles").Single().Add(new XElement(Style + "style", new XAttribute(Style + "name", "Plain"), new XAttribute(Style + "family", "text"),
                new XElement(Style + "text-properties", new XAttribute(directName ? XName.Get("font-family", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0") : Style + "font-name", directName ? "Tahoma" : "Plain"))));
            var paragraph = xml.Descendants(text + "p").ElementAt(1);
            paragraph.ReplaceNodes("Sw", new XElement(text + "span", new XAttribute(text + "style-name", "Plain"), "iss"));
        });
        var output = await Convert(input, false, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        await Inspect(output, false, path =>
        {
            Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts"));
            using var zip = ZipFile.OpenRead(path);
            var run = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "r").Single(node => node.Element(S + "t")?.Value == "iss");
            Assert.Equal("Tahoma", (string?)run.Element(S + "rPr")?.Element(S + "rFont")?.Attribute("val"));
            Assert.Equal("0", (string?)run.Element(S + "rPr")?.Element(S + "family")?.Attribute("val"));
        });
    }

    [Fact]
    public async Task ConditionalChangesToOnlyTheFamilyHintNeverDisappearWithoutADiagnostic()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.ods.xml");
        using var input = Copy(fixture.Input);
        AddStyles(input, "<office:font-face-decls><style:font-face style:name=\"Alternate\" svg:font-family=\"'Times New Roman'\" style:font-family-generic=\"swiss\"/></office:font-face-decls><office:styles><style:style style:name=\"Target\" style:family=\"table-cell\"><style:text-properties style:font-name=\"Alternate\"/></style:style></office:styles>");
        Change(input, "content.xml", xml => xml.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "Roman")
            .Add(new XElement(Style + "map", new XAttribute(Style + "condition", "cell-content()=1"), new XAttribute(Style + "apply-style-name", "Target"))));
        await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("Conditional font", Assert.Single(sink.Diagnostics).Message);
        await Inspect(output, false, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "fonts")));
    }

    [Fact]
    public async Task HeaderFontCommandsRequireExplicitLossForAnUnrepresentableFamilyHint()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("print-headers.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            xml.Root?.AddFirst(new XElement(Office + "font-face-decls", new XElement(Style + "font-face",
                new XAttribute(Style + "name", "PrintFont"), new XAttribute(Svg + "font-family", "Arial"), new XAttribute(Style + "font-family-generic", "swiss"))));
            var properties = xml.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "Header").Element(Style + "text-properties") ?? throw new InvalidDataException();
            properties.Attribute(XName.Get("font-family", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"))?.Remove();
            properties.SetAttributeValue(Style + "font-name", "PrintFont");
        });
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, false, UnsupportedContentHandling.AllowLossy, sink);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Contains("no native header/footer font command", diagnostic.Message);
        });
        Assert.Equal(fixture.Output, output);
    }

    [Fact]
    public async Task AnOutstandingFontTableWriteRemainsOwnedUntilReleasedAndAllowsReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("fonts.odt.xml");
        using var input = Copy(fixture.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/fontTable.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var held = budget.Current; Assert.True(held > 1024 * 1024);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult();
            try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdmissionAndCancellationAcrossFontReadsAndNativeTablesRefundTheSameRoot(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "fonts.odt.xml" : "fonts.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("fo:font-family", "ascii", false)]
    [InlineData("style:font-family-asian", "eastAsia", false)]
    [InlineData("style:font-family-complex", "cs", false)]
    [InlineData("style:font-name", "ascii", true)]
    [InlineData("style:font-name-asian", "eastAsia", true)]
    [InlineData("style:font-name-complex", "cs", true)]
    public async Task WordRunFontsUseTheEffectiveFamilyAndRespectTheUtf16Bound(string attribute, string target, bool inherited)
    {
        foreach (var family in new[] { new string('X', 31), new string('X', 29) + "𠀋" })
        {
            using var source = Source(family);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var bytes = await Convert(source, true, UnsupportedContentHandling.Strict, sink);
            Assert.Empty(sink.Diagnostics);
            await Inspect(bytes, true, path =>
            {
                using var zip = ZipFile.OpenRead(path);
                Assert.Contains(new[] { "word/document.xml", "word/styles.xml" }.SelectMany(part =>
                    Read(zip, part).Descendants(W + "rFonts")), fonts => (string?)fonts.Attribute(W + target) == family);
            });
        }
        foreach (var family in new[] { new string('X', 32), new string('X', 30) + "𠀋" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var source = Source(family);
                var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, true, policy, sink));
                Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
                Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
                Assert.Equal(ConversionDiagnosticSeverity.Error, error.Diagnostic.Severity);
                Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
            }
        }

        MemoryStream Source(string family)
        {
            const string body = """<text:p text:style-name="Child">Preserve editable text.</text:p>""";
            var input = inherited
                ? TextDocumentConversionTests.Package(body, "", $$"""
                    <office:font-face-decls><style:font-face style:name="Witness" svg:font-family="{{family}}"/></office:font-face-decls>
                    <office:styles>
                      <style:style style:name="Parent" style:family="paragraph">
                        <style:text-properties {{attribute}}="Witness"/>
                      </style:style>
                      <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Parent"/>
                    </office:styles>
                    """)
                : TextDocumentConversionTests.Package(body, $$"""
                    <style:style style:name="Child" style:family="paragraph">
                      <style:text-properties {{attribute}}="{{family}}"/>
                    </style:style>
                    """, "");
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("ChartAutoUpdate", "boolean", "false")));
            return input;
        }
    }

    [Fact]
    public async Task UnusedLongFontFaceNeverBecomesARunFont()
    {
        var family = new string('X', 32);
        using var source = TextDocumentConversionTests.Package("<text:p>Unrelated regular text</text:p>", "", $$"""
            <office:font-face-decls><style:font-face style:name="Unused" svg:font-family="{{family}}" style:font-pitch="variable"/></office:font-face-decls>
            """);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(source, true, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        await Inspect(bytes, true, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains(Read(zip, "word/fontTable.xml").Descendants(W + "font"),
                font => (string?)font.Attribute(W + "name") == family);
        });
    }

    private static async Task<byte[]> Convert(MemoryStream input, bool document, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (document) { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); }
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
    private static MemoryStream Copy(byte[] bytes) { var input = new MemoryStream(); input.Write(bytes); input.Position = 0; return input; }
    private static void AddStyles(MemoryStream input, string content)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            Write(zip, "styles.xml", XDocument.Parse("<office:document-styles " + TextDocumentConversionTests.Namespaces + " office:version=\"1.3\">" + content + "</office:document-styles>"));
            var manifest = Read(zip, "META-INF/manifest.xml");
            XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "styles.xml"), new XAttribute(m + "media-type", "text/xml")));
            Write(zip, "META-INF/manifest.xml", manifest);
        }
        input.Position = 0;
    }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    { using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } input.Position = 0; }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static async Task Inspect(byte[] bytes, bool document, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}
