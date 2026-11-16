using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal sealed record NativeWorksheet(string Main, XDocument Styles, XDocument Sheet)
{
    public static NativeWorksheet? Read(ZipArchive zip, string name, List<string> errors)
    {
        var binding = Bind(zip, name, errors);
        if (binding is null) { return null; }
        var stylePart = DocumentPackage.RelatedPart(zip, binding.Value.Main, "styles", errors, true);
        if (stylePart is null) { return null; }
        return new(binding.Value.Main, Part(zip, stylePart), binding.Value.Sheet);
    }

    public static XDocument? ReadSheet(ZipArchive zip, string name, List<string> errors) => Bind(zip, name, errors)?.Sheet;

    public static (string Main, XDocument Workbook, string Part, XDocument Sheet)? Bind(ZipArchive zip, string name, List<string> errors)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return null; }
        var workbook = Part(zip, main);
        var selected = workbook.Descendants(s + "sheet").Where(sheet => ContentExpectations.DecodeXstring((string?)sheet.Attribute("name") ?? "") == name).ToArray();
        if (selected.Length != 1 || (string?)selected[0].Attribute(r + "id") is not { } id)
        { errors.Add("The intended formatting worksheet is missing or ambiguous."); return null; }
        var part = DocumentPackage.RelatedPart(zip, main, "worksheet", id, errors, true);
        return part is null ? null : (main, workbook, part, Part(zip, part));
    }

    private static XDocument Part(ZipArchive zip, string path)
    { using var stream = (zip.GetEntry(path) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
}
