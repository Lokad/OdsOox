using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record SectionLayout
{
    public int EndParagraph { get; init; }
    public bool Final { get; init; }
    public string Start { get; init; } = "nextPage";
    public int Width { get; init; } = 12240;
    public int Height { get; init; } = 15840;
    public int Left { get; init; } = 1440;
    public int Right { get; init; } = 1440;
    public int Top { get; init; } = 1440;
    public int Bottom { get; init; } = 1440;
    public int Gutter { get; init; }
    public bool RightGutter { get; init; }
    public bool Landscape { get; init; }
    public string? NumberFormat { get; init; }
    public int? NumberStart { get; init; }
    public string? Vertical { get; init; }
    public bool EqualWidth { get; init; } = true;
    public int ColumnCount { get; init; } = 1;
    public int Gap { get; init; }
    public IReadOnlyList<int> ColumnWidths { get; init; } = [];
    public IReadOnlyList<int> ColumnSpaces { get; init; } = [];
}

public static class DocumentSections
{
    public static IReadOnlyList<SectionLayout> Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true)
            ?? throw new InvalidDataException(string.Join(" ", errors));
        return Read(zip, main, null);
    }

    internal static IReadOnlyList<SectionLayout> Read(ZipArchive zip, string main, ICollection<string>? wordCompatibilityErrors)
    {
        using var stream = (zip.GetEntry(main) ?? throw new InvalidDataException()).Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var document = XDocument.Load(stream);
        var result = new List<SectionLayout>();
        var paragraph = -1;
        foreach (var element in document.Descendants())
        {
            if (element.Name == w + "p") { paragraph++; }
            if (element.Name != w + "sectPr") { continue; }
            var size = element.Element(w + "pgSz"); var margins = element.Element(w + "pgMar");
            var columns = element.Element(w + "cols"); var number = element.Element(w + "pgNumType");
            var equal = (string?)columns?.Attribute(w + "equalWidth") is not ("0" or "false" or "off");
            // ECMA counts child columns here; Word additionally requires matching @num.
            if (!equal && ((int?)columns?.Attribute(w + "num") ?? 1) != columns?.Elements(w + "col").Count())
            { wordCompatibilityErrors?.Add("Word requires an explicit unequal-column count matching the child columns."); }
            result.Add(new()
            {
                EndParagraph = paragraph, Final = element.Parent?.Name == w + "body", Start = (string?)element.Element(w + "type")?.Attribute(w + "val") ?? "nextPage",
                Width = (int?)size?.Attribute(w + "w") ?? 12240, Height = (int?)size?.Attribute(w + "h") ?? 15840,
                Landscape = (string?)size?.Attribute(w + "orient") == "landscape",
                Left = (int?)margins?.Attribute(w + "left") ?? 1440, Right = (int?)margins?.Attribute(w + "right") ?? 1440,
                Top = (int?)margins?.Attribute(w + "top") ?? 1440, Bottom = (int?)margins?.Attribute(w + "bottom") ?? 1440,
                Gutter = (int?)margins?.Attribute(w + "gutter") ?? 0,
                RightGutter = element.Element(w + "rtlGutter") is { } rtl && (string?)rtl.Attribute(w + "val") is not ("0" or "false" or "off"),
                NumberFormat = (string?)number?.Attribute(w + "fmt"), NumberStart = (int?)number?.Attribute(w + "start"),
                Vertical = (string?)element.Element(w + "vAlign")?.Attribute(w + "val"), EqualWidth = equal,
                ColumnCount = equal ? (int?)columns?.Attribute(w + "num") ?? 1 : columns?.Elements(w + "col").Count() ?? 0,
                Gap = (int?)columns?.Attribute(w + "space") ?? 0,
                ColumnWidths = equal ? [] : columns?.Elements(w + "col").Select(c => (int?)c.Attribute(w + "w") ?? 0).ToArray() ?? [],
                ColumnSpaces = equal ? [] : columns?.Elements(w + "col").Select(c => (int?)c.Attribute(w + "space") ?? 0).ToArray() ?? []
            });
        }
        return result;
    }
}
