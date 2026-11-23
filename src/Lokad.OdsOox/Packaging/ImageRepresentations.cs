namespace Lokad.OdsOox;

internal readonly record struct ImageContent(PackageImage Primary, PackageImage? Fallback)
{
    public PackageImage? Svg => Primary.IsSvg ? Primary : null;
    public PackageImage? Raster => Primary.IsSvg ? Fallback : Primary;
    public ImageMetrics Metrics => Raster?.Metrics ?? ImageMetrics.Unspecified;
}

// ODF 10.4.1: supported alternatives retain the author's order. A raster after
// the preferred SVG supplies compatibility data, never a second drawing.
internal struct ImageRepresentations
{
    private PackageImage? primary, fallback;
    public readonly ImageContent? Selected => primary is null ? null : new(primary, fallback);
    public void Add(PackageImage? candidate)
    {
        if (primary is null) { primary = candidate; }
        else if (primary.IsSvg && fallback is null && candidate is { IsSvg: false }) { fallback = candidate; }
    }
}
