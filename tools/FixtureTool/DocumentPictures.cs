using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record PicturePart(string Media, string Sha256);
public sealed record ImagePlacement
{
    public int Paragraph { get; init; }
    public int Offset { get; init; }
    public bool Inline { get; init; }
    public string Name { get; init; } = "";
    public string? Title { get; init; }
    public string? Description { get; init; }
    public long Width { get; init; }
    public long Height { get; init; }
    public decimal Opacity { get; init; } = 100000;
    public PictureCrop? Crop { get; init; }
    public int Rotation { get; init; }
    public string Media { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public PicturePart? Fallback { get; init; }
    public string HorizontalReference { get; init; } = "";
    public string HorizontalPosition { get; init; } = "";
    public string VerticalReference { get; init; } = "";
    public string VerticalPosition { get; init; } = "";
    public string Wrap { get; init; } = "";
    public string? WrapSide { get; init; }
    public long Left { get; init; }
    public long Right { get; init; }
    public long Top { get; init; }
    public long Bottom { get; init; }
    public uint ZOrder { get; init; }
    public bool Behind { get; init; }
    public bool LayoutInCell { get; init; }
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
    public int Baseline { get; init; }
    public string? ClickTarget { get; init; }
}
public sealed record DocumentPictures(IReadOnlyList<ImagePlacement> Placements, IReadOnlyList<PicturePart> Parts, IReadOnlyList<string> Errors)
{
    internal sealed record EffectBinding(string Name, XElement Picture, XElement? Extent);
    internal IReadOnlyList<EffectBinding> Effects { get; init; } = [];

    public static IReadOnlyList<string> CheckShadows(string path, JsonElement intent)
        => CheckShadows(Read(path), intent.GetProperty("pictureShadows"));

    internal static IReadOnlyList<string> CheckShadows(DocumentPictures pictures, JsonElement specifications)
    {
        var errors = pictures.Errors.ToList(); var expected = specifications.EnumerateArray().ToArray();
        if (pictures.Effects.Count != expected.Length) { errors.Add("Picture shadow binding count differs."); }
        for (var index = 0; index < Math.Min(pictures.Effects.Count, expected.Length); index++)
        {
            var binding = pictures.Effects[index]; var spec = expected[index];
            if (binding.Name != spec.GetProperty("name").GetString()) { errors.Add("Picture shadow identity differs."); }
            errors.AddRange(NativeDrawingShadow.Check(binding.Picture, spec.GetProperty("shadow")));
            var bounds = spec.GetProperty("effectExtent").EnumerateArray().Select(e => e.GetInt64()).ToArray();
            var actual = new[] { "l", "t", "r", "b" }.Select(n => long.TryParse((string?)binding.Extent?.Attribute(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : long.MinValue);
            if (!actual.SequenceEqual(bounds)) { errors.Add("Picture shadow flow extents differ."); }
        }
        return errors;
    }
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var pictures = Read(path);
        var errors = pictures.Errors.ToList();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var images = intent.GetProperty("images").EnumerateArray().Select(item => JsonSerializer.Deserialize<ImagePlacement>(item.GetRawText(), options));
        if (!pictures.Placements.SequenceEqual(images)) { errors.Add("Image payload, effects, position, geometry, metadata or click target differs."); }
        var parts = intent.GetProperty("imageParts").EnumerateArray().Select(item => JsonSerializer.Deserialize<PicturePart>(item.GetRawText(), options));
        if (!pictures.Parts.OrderBy(p => p.Sha256, StringComparer.Ordinal).ThenBy(p => p.Media, StringComparer.Ordinal)
            .SequenceEqual(parts.OrderBy(p => p?.Sha256, StringComparer.Ordinal).ThenBy(p => p?.Media, StringComparer.Ordinal)))
        { errors.Add("Preserved image-part payloads/types differ."); }
        return errors;
    }

    public static DocumentPictures Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        var part = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        return part is null ? new([], [], errors) : Read(zip, part, errors);
    }
    public static DocumentPictures Read(string path, string documentPart)
    {
        using var zip = ZipFile.OpenRead(path);
        return Read(zip, documentPart, []);
    }

    private static DocumentPictures Read(ZipArchive zip, string documentPart, List<string> errors)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var relationshipPart = Path.GetDirectoryName(documentPart)?.Replace('\\', '/') + "/_rels/" + Path.GetFileName(documentPart) + ".rels";
        var relationships = (zip.GetEntry(relationshipPart) is null ? new XDocument() : ReadPart(relationshipPart)).Descendants(rel + "Relationship").ToDictionary(e => (string?)e.Attribute("Id") ?? "");
        var types = ReadPart("[Content_Types].xml").Descendants(ct + "Override").ToDictionary(e => (string?)e.Attribute("PartName") ?? "", e => (string?)e.Attribute("ContentType") ?? "");
        var defaults = ReadPart("[Content_Types].xml").Descendants(ct + "Default").ToDictionary(e => (string?)e.Attribute("Extension") ?? "", e => (string?)e.Attribute("ContentType") ?? "");
        var parts = new Dictionary<string, PicturePart>();
        foreach (var relationship in relationships.Values.Where(e => (string?)e.Attribute("Type") == r.NamespaceName + "/image"))
        {
            var part = Resolve(relationship);
            var entry = zip.GetEntry(part);
            if (entry is null) { errors.Add("Image relationship has no payload."); continue; }
            var media = types.TryGetValue("/" + part, out var type) ? type : defaults.GetValueOrDefault(Path.GetExtension(part).TrimStart('.'), "");
            using var stream = entry.Open();
            parts[part] = new(media, Convert.ToHexString(SHA256.HashData(stream)));
        }
        var placements = new List<ImagePlacement>();
        var effects = new List<EffectBinding>();
        var ids = new HashSet<string>();
        var paragraph = -1;
        var offset = 0;
        foreach (var element in ReadPart(documentPart).Descendants())
        {
            if (element.Name == w + "p") { paragraph++; offset = 0; }
            else if (element.Name == w + "t") { offset += element.Value.Length; }
            else if (element.Name == w + "br" || element.Name == w + "tab" && element.Parent?.Name == w + "r") { offset++; }
            else if (element.Name == w + "drawing")
            {
                var frame = element.Element(wp + "inline") ?? element.Element(wp + "anchor");
                if (frame is null) { errors.Add("Drawing has no inline/anchor frame."); continue; }
                var inline = frame.Name == wp + "inline";
                var properties = frame.Element(wp + "docPr");
                XNamespace pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
                var pictures = frame.Descendants(pic + "pic").ToArray();
                if (pictures.Length == 1) { effects.Add(new((string?)properties?.Attribute("name") ?? "", pictures[0], frame.Element(wp + "effectExtent"))); }
                else { errors.Add("A drawing picture binding is missing or ambiguous."); }
                if (!ids.Add((string?)properties?.Attribute("id") ?? "")) { errors.Add("Drawing IDs are duplicated."); }
                var blip = frame.Descendants(a + "blip").SingleOrDefault();
                var binding = NativeImageBinding.Read(blip, ResolveImage, errors);
                if (binding is null) { continue; }
                var image = binding.Primary;
                var extent = frame.Element(wp + "extent");
                var transform = frame.Descendants(a + "xfrm").FirstOrDefault();
                if ((string?)extent?.Attribute("cx") != (string?)transform?.Element(a + "ext")?.Attribute("cx")
                    || (string?)extent?.Attribute("cy") != (string?)transform?.Element(a + "ext")?.Attribute("cy")) { errors.Add("Drawing/shape extents differ."); }
                var wrap = frame.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("wrap", StringComparison.Ordinal));
                string? click = null;
                if ((string?)properties?.Element(a + "hlinkClick")?.Attribute(r + "id") is { } target)
                {
                    if (!relationships.TryGetValue(target, out var relationship) || (string?)relationship.Attribute("Type") != r.NamespaceName + "/hyperlink" || (string?)relationship.Attribute("TargetMode") != "External")
                    { errors.Add("Drawing click relationship cannot be resolved."); }
                    else { click = (string?)relationship.Attribute("Target"); }
                }
                placements.Add(new()
                {
                    Paragraph = paragraph, Offset = offset, Inline = inline, Name = (string?)properties?.Attribute("name") ?? "",
                    Title = (string?)properties?.Attribute("title"), Description = (string?)properties?.Attribute("descr"),
                    Width = (long?)extent?.Attribute("cx") ?? 0, Height = (long?)extent?.Attribute("cy") ?? 0, Media = image.Media, Sha256 = image.Sha256,
                    Fallback = binding.Fallback,
                    Opacity = NativeImageOpacity.Read(blip, errors), Crop = NativeImageCrop.Read(blip?.Parent, errors),
                    Rotation = (int?)transform?.Attribute("rot") ?? 0,
                    HorizontalReference = (string?)frame.Element(wp + "positionH")?.Attribute("relativeFrom") ?? "",
                    HorizontalPosition = frame.Element(wp + "positionH")?.Elements().FirstOrDefault()?.Value ?? "",
                    VerticalReference = (string?)frame.Element(wp + "positionV")?.Attribute("relativeFrom") ?? "",
                    VerticalPosition = frame.Element(wp + "positionV")?.Elements().FirstOrDefault()?.Value ?? "",
                    Wrap = wrap?.Name.LocalName ?? "", WrapSide = (string?)wrap?.Attribute("wrapText"),
                    Left = (long?)frame.Attribute("distL") ?? 0, Right = (long?)frame.Attribute("distR") ?? 0,
                    Top = (long?)frame.Attribute("distT") ?? 0, Bottom = (long?)frame.Attribute("distB") ?? 0,
                    ZOrder = (uint?)frame.Attribute("relativeHeight") ?? 0, Behind = Enabled(frame.Attribute("behindDoc")), LayoutInCell = Enabled(frame.Attribute("layoutInCell")),
                    FlipHorizontal = Enabled(transform?.Attribute("flipH")), FlipVertical = Enabled(transform?.Attribute("flipV")),
                    Baseline = int.TryParse((string?)element.Parent?.Element(w + "rPr")?.Element(w + "position")?.Attribute(w + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var baseline) ? baseline : 0,
                    ClickTarget = click
                });
                if (inline) { offset++; }
            }
        }
        return new(placements, parts.Values.ToArray(), errors) { Effects = effects };

        PicturePart? ResolveImage(string id)
        {
            if (!relationships.TryGetValue(id, out var link) || (string?)link.Attribute("Type") != r.NamespaceName + "/image"
                || (string?)link.Attribute("TargetMode") == "External" || !parts.TryGetValue(Resolve(link), out var image))
            { errors.Add("Drawing image relationship cannot be resolved."); return null; }
            return image;
        }
        static bool Enabled(XAttribute? attribute) => attribute?.Value is "1" or "true" or "on";
        string Resolve(XElement relationship) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + documentPart), (string?)relationship.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        XDocument ReadPart(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}
