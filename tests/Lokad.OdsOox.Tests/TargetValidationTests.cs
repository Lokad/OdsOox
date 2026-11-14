using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TargetValidationTests
{
    [Theory]
    [InlineData("empty.xlsx")]
    [InlineData("paragraphs.docx")]
    public void ValidationAllowsConcurrentReadersOfImmutablePackages(string name)
    {
        WithPackage(name, path =>
        {
            using var reader = File.OpenRead(path);
            Assert.Empty(TargetValidation.Validate(path));
            Assert.True(reader.CanRead);
        });
    }

    [Theory]
    [InlineData("empty.xlsx")]
    [InlineData("paragraphs.docx")]
    public void ValidationLeavesOriginalPackagesUnchanged(string name)
    {
        WithPackage(name, path =>
        {
            var before = File.ReadAllBytes(path);
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Equal(before, File.ReadAllBytes(path));
        });
    }

    [Theory]
    [InlineData("empty.xlsx", "xl/workbook.xml")]
    [InlineData("paragraphs.docx", "word/document.xml")]
    public void SchemaErrorsStillFailWithoutRepair(string name, string part)
    {
        WithPackage(name, path =>
        {
            Edit(path, part, root => root.SetAttributeValue("unexpected", "invalid"));
            var before = File.ReadAllBytes(path);
            Assert.NotEmpty(TargetValidation.Validate(path));
            Assert.Equal(before, File.ReadAllBytes(path));
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://[broken")]
    public void MalformedExternalTargetsFailBeforeSdkUriRepair(string target)
    {
        WithPackage("empty.xlsx", path =>
        {
            Edit(path, "_rels/.rels", root => root.Add(new XElement(root.Name.Namespace + "Relationship",
                new XAttribute("Id", "broken"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"),
                new XAttribute("TargetMode", "External"), new XAttribute("Target", target))));
            var before = File.ReadAllBytes(path);
            Assert.Contains(TargetValidation.Validate(path), error => error.Contains("Invalid external target", StringComparison.Ordinal));
            Assert.Equal(before, File.ReadAllBytes(path));
        });
    }

    private static void Edit(string path, string part, Action<XElement> mutate)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = zip.GetEntry(part) ?? throw new InvalidDataException("Missing fixture part.");
        XDocument document;
        using (var stream = entry.Open()) { document = XDocument.Load(stream); }
        mutate(document.Root ?? throw new InvalidDataException("Missing fixture root."));
        entry.Delete();
        using var output = zip.CreateEntry(part).Open();
        document.Save(output);
    }

    private static void WithPackage(string name, Action<string> verify)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "fixtures", "reference", name);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + Path.GetExtension(name));
        File.Copy(source, path);
        try { verify(path); }
        finally { File.Delete(path); }
    }
}
