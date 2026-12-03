using System.Xml;

namespace Lokad.OdsOox;

// Retain source inventory statements, with target roles resolved through live OPC relationships.
// Fixed flags cover the entire supported graph, independent of input repetition.
internal sealed class PackageRdf(bool spreadsheet)
{
    public const string Namespace = "urn:lokad:odsoox:source-package:1";
    private const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private const string Package = "http://docs.oasis-open.org/ns/office/1.2/meta/pkg#";
    private const string Odf = "http://docs.oasis-open.org/ns/office/1.2/meta/odf#";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string CustomXml = "http://schemas.openxmlformats.org/officeDocument/2006/customXml";
    // Calc imports custom XML from numbered item/property pairs and saves their links.
    private readonly string itemName = spreadsheet ? "item1.xml" : "sourcePackage.xml";
    private readonly string propertiesName = spreadsheet ? "itemProps1.xml" : "sourcePackageProps.xml";
    private Statement statements;
    public bool Any => statements != Statement.None;

    public async Task ReadAsync(OdfPackage package, IMemoryBudget budget, ConversionContext context)
    {
        await using var stream = await package.OpenPartAsync("manifest.rdf").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var root = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                if (!root)
                {
                    root = true;
                    if (!xml.Is(Rdf, "RDF") || !xml.CheckAttributes())
                    {
                        if (!xml.Is(Rdf, "RDF")) { Unsupported(); }
                        await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                }
                else if (xml.Is(Rdf, "Description") && xml.Reader.Depth == 1)
                {
                    await DescriptionAsync().ConfigureAwait(false);
                }
                else { Unsupported(); await xml.SkipElementAsync().ConfigureAwait(false); }
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in the RDF inventory."); }
        }
        if (!root) { context.Invalid("The RDF metadata part is empty."); }

        void Unsupported() => context.Unsupported("RDF metadata outside the package inventory mapping is omitted.");

        async Task DescriptionAsync()
        {
            var subject = xml.Reader.GetAttribute("about", Rdf);
            if (subject is not ("" or "content.xml" or "styles.xml"))
            {
                Unsupported(); await xml.SkipElementAsync().ConfigureAwait(false); return;
            }
            if (!xml.CheckAttributes((Rdf, "about"))) { await xml.SkipElementAsync().ConfigureAwait(false); return; }
            if (xml.Reader.IsEmptyElement) { return; }
            var depth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    var resource = xml.Reader.GetAttribute("resource", Rdf);
                    var statement = (subject, xml.Reader.NamespaceURI, xml.Reader.LocalName, resource) switch
                    {
                        ("", Rdf, "type", Package + "Document") => Statement.Document,
                        ("content.xml", Rdf, "type", Odf + "ContentFile") => Statement.Content,
                        ("styles.xml", Rdf, "type", Odf + "StylesFile") => Statement.Styles,
                        ("", Package, "hasPart", "content.xml") => Statement.HasContent,
                        ("", Package, "hasPart", "styles.xml") => Statement.HasStyles,
                        _ => Statement.None
                    };
                    if (statement == Statement.None) { Unsupported(); await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                    if (!xml.CheckAttributes((Rdf, "resource"))) { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                    if (statement is Statement.Styles or Statement.HasStyles && !package.Contains("styles.xml"))
                    {
                        context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The RDF inventory refers to a missing styles part.");
                    }
                    if (!xml.Reader.IsEmptyElement)
                    {
                        var propertyDepth = xml.Reader.Depth;
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == propertyDepth) { break; }
                            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA)
                            { context.Invalid("An RDF inventory resource property must be empty."); }
                        }
                    }
                    statements |= statement;
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in an RDF inventory description."); }
            }
        }
    }

    public async Task WritePartsAsync(Func<string, Func<XmlWriter, Task>, Task> writePart)
    {
        if (!Any) { return; }
        await writePart("customXml/" + itemName, async writer =>
        {
            await writer.WriteStartElementAsync(null, "sourcePackage", Namespace).ConfigureAwait(false);
            if ((statements & (Statement.Document | Statement.HasContent | Statement.HasStyles)) != 0) { await Resource("", "package").ConfigureAwait(false); }
            if ((statements & (Statement.Content | Statement.HasContent)) != 0) { await Resource("content.xml", "officeDocument").ConfigureAwait(false); }
            if ((statements & (Statement.Styles | Statement.HasStyles)) != 0) { await Resource("styles.xml", "styles").ConfigureAwait(false); }
            await Triple(Statement.Document, "", Rdf + "type", Package + "Document").ConfigureAwait(false);
            await Triple(Statement.Content, "content.xml", Rdf + "type", Odf + "ContentFile").ConfigureAwait(false);
            await Triple(Statement.Styles, "styles.xml", Rdf + "type", Odf + "StylesFile").ConfigureAwait(false);
            await Triple(Statement.HasContent, "", Package + "hasPart", "content.xml").ConfigureAwait(false);
            await Triple(Statement.HasStyles, "", Package + "hasPart", "styles.xml").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);

            async Task Resource(string source, string binding)
            {
                await writer.WriteStartElementAsync(null, "resource", Namespace).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "source", null, source).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "binding", null, binding).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            async Task Triple(Statement flag, string subject, string predicate, string resource)
            {
                if ((statements & flag) == 0) { return; }
                await writer.WriteStartElementAsync(null, "statement", Namespace).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "subject", null, subject).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "predicate", null, predicate).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "resource", null, resource).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await writePart("customXml/" + propertiesName, async writer =>
        {
            await writer.WriteStartElementAsync("ds", "datastoreItem", CustomXml).ConfigureAwait(false);
            // One deterministic, package-local data-store identity; no document clock or randomness.
            await writer.WriteAttributeStringAsync("ds", "itemID", CustomXml, "{90CB6E29-F994-4CB2-A792-2D87C5D36E80}").ConfigureAwait(false);
            await writer.WriteStartElementAsync("ds", "schemaRefs", CustomXml).ConfigureAwait(false);
            await writer.WriteStartElementAsync("ds", "schemaRef", CustomXml).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("ds", "uri", CustomXml, Namespace).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await writePart("customXml/_rels/" + itemName + ".rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", Relationships).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "Relationship", Relationships).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "Id", null, "properties").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "Type", null, OfficeRelationships + "/customXmlProps").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "Target", null, propertiesName).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task WriteRelationshipAsync(XmlWriter writer)
    {
        if (!Any) { return; }
        await writer.WriteStartElementAsync(null, "Relationship", Relationships).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Id", null, "rIdSourcePackage").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Type", null, OfficeRelationships + "/customXml").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Target", null, "../customXml/" + itemName).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public async Task WriteContentTypesAsync(XmlWriter writer)
    {
        if (!Any) { return; }
        const string types = "http://schemas.openxmlformats.org/package/2006/content-types";
        foreach (var (name, type) in new[] { (itemName, "application/xml"), (propertiesName, "application/vnd.openxmlformats-officedocument.customXmlProperties+xml") })
        {
            await writer.WriteStartElementAsync(null, "Override", types).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "PartName", null, "/customXml/" + name).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "ContentType", null, type).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    [Flags]
    private enum Statement { None = 0, Document = 1, Content = 2, Styles = 4, HasContent = 8, HasStyles = 16 }
}
