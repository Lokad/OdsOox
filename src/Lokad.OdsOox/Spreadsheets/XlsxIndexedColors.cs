using System.Globalization;

namespace Lokad.OdsOox;

internal sealed class XlsxIndexedColors(IReadOnlyList<int> gridColors)
{
    public const int Count = 64;
    private const int CandidateSlot = Count - 1;
    private int? converterColor;
    private bool candidateSlotUsed;
    private bool writeConverterColor;

    private static ReadOnlySpan<int> DefaultPalette =>
    [
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
        0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
        0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
        0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
        0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
        0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333
    ];

    public bool ShouldWrite => gridColors.Count != 0 || writeConverterColor;

    public int this[int index] => index < gridColors.Count ? gridColors[index]
        : index == CandidateSlot && writeConverterColor && converterColor is { } color ? color
        : DefaultPalette[index];

    public int? ReserveEqualBottom(string argb)
    {
        var rgb = int.Parse(argb.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        for (var index = 0; index < Count; index++)
        {
            var represented = index == CandidateSlot && converterColor is { } color ? color : this[index];
            if (represented != rgb) { continue; }
            if (index == CandidateSlot) { candidateSlotUsed = true; }
            return index;
        }
        // Grid colors occupy the leading slots. Index 63 is available only if
        // neither a grid view nor a previously admitted border uses it.
        if (gridColors.Count == Count || candidateSlotUsed) { return null; }
        candidateSlotUsed = true;
        converterColor = rgb;
        return CandidateSlot;
    }

    public bool UseEqualBottom(int index)
    {
        if (index != CandidateSlot || converterColor is null) { return false; }
        writeConverterColor = true;
        return true;
    }
}
