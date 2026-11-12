namespace Lokad.OdsOox;

internal static class ZipChecksum
{
    public static uint Update(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) { crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0U : 0xedb88320U); }
        }
        return crc;
    }
}
