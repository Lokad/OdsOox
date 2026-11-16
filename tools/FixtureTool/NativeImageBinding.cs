using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal sealed record NativeImageBinding(PicturePart Primary, PicturePart? Fallback)
{
    public static NativeImageBinding? Read(XElement? blip, Func<string, PicturePart?> resolve, List<string> errors)
    {
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace svg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
        if (blip is null) { errors.Add("The picture has no native image binding."); return null; }
        if (blip.Attribute(r + "link") is not null) { errors.Add("The picture has an external base image binding."); }
        var extensions = blip.Element(a + "extLst")?.Elements(a + "ext").Where(e => (string?)e.Attribute("uri") == "{96DAC541-7B7A-43D3-8B79-37D633B846F1}").ToArray() ?? [];
        if (extensions.Length > 1) { errors.Add("The active SVG extension is duplicated."); return null; }
        var vectors = extensions.SelectMany(e => e.Elements(svg + "svgBlip")).ToArray();
        if (extensions.Length != vectors.Length) { errors.Add("The active SVG extension has no unique image binding."); return null; }
        if (vectors.Length == 0)
        { return Resolve(blip) is { } raster ? new(raster, null) : null; }
        var primary = Resolve(vectors[0]);
        if (primary is null) { return null; }
        if (primary.Media != "image/svg+xml") { errors.Add("The active SVG relationship reaches another media type."); }
        var fallback = blip.Attribute(r + "embed") is null ? null : Resolve(blip);
        if (fallback is not null && fallback.Media is not ("image/png" or "image/jpeg")) { errors.Add("An SVG compatibility image is not a supported raster."); }
        return new(primary, fallback);

        PicturePart? Resolve(XElement node)
        {
            if ((string?)node.Attribute(r + "embed") is not { Length: > 0 } id || node.Attribute(r + "link") is not null)
            { errors.Add("The intended embedded image has a missing or external binding."); return null; }
            return resolve(id);
        }
    }
}
