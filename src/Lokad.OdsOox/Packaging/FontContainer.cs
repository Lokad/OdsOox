using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record FontMetadata(string Family, int Variant, int Weight, bool Oblique, byte Charset, bool Cff, string Sha256);

// Reads SFNT container metadata, not glyph programs. The payload stays on the package stream.
// Table bounds/checksums and the complete ZIP entry are checked before a binding is published.
internal static class FontContainer
{
    private readonly record struct Table(uint Tag, uint Checksum, uint Offset, uint Length);

    public static async Task<FontMetadata?> ReadAsync(Stream source, long length, IMemoryBudget budget,
        Action<long> retain, ConversionContext context)
    {
        using var scratch = context.Reserve(budget, 1024 * 1024);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536]; long position = 0; uint sum = 0;
        await ReadExactly(buffer.AsMemory(0, 12)).ConfigureAwait(false);
        var version = U32(buffer, 0);
        if (version is 0x74746366 or 0x774f4646 or 0x774f4632)
        {
            context.Unsupported("Font collections and web-font containers have no qualified native document binding; the font is omitted.");
            await Drain().ConfigureAwait(false); return null;
        }
        if (version is not (0x00010000 or 0x4f54544f)) { context.Invalid("An embedded font has no TrueType or OpenType SFNT header."); }
        var cff = version == 0x4f54544f;
        var count = U16(buffer, 4);
        if (count == 0 || 12L + count * 16L > length) { context.Invalid("An embedded font table directory is truncated or empty."); }
        context.Grow(scratch, 1024 * 1024 + count * 128L);
        var directory = new byte[count * 16];
        await ReadExactly(directory).ConfigureAwait(false);
        var tables = new Table[count]; var tags = new HashSet<uint>(); var variable = false; uint previousTag = 0;
        for (var i = 0; i < count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var start = i * 16; var tag = U32(directory, start); var offset = U32(directory, start + 8); var size = U32(directory, start + 12);
            if (i != 0 && tag <= previousTag || tag == 0x20202020) { context.Invalid("An embedded font table directory is not ordered by valid tags."); }
            var space = false;
            for (var j = 0; j < 4; j++)
            {
                var value = directory[start + j];
                if (value is < 0x20 or > 0x7e || space && value != 0x20) { context.Invalid("An embedded font table tag is invalid."); }
                space |= value == 0x20;
            }
            previousTag = tag;
            if (!tags.Add(tag) || offset % 4 != 0 || offset < position || (long)offset + size > length)
            { context.Invalid("An embedded font table has duplicate identity or invalid bounds."); }
            tables[i] = new(tag, U32(directory, start + 4), offset, size);
            variable |= tag is 0x66766172 or 0x43464632; // fvar / CFF2
        }
        foreach (var tag in new uint[] { 0x68656164, 0x68686561, 0x686d7478, 0x6d617870, 0x636d6170, 0x6e616d65, 0x706f7374, 0x4f532f32 })
        { if (!tags.Contains(tag)) { context.Invalid("An embedded font lacks a required SFNT table."); } }
        if (cff ? !tags.Contains(0x43464620) && !tags.Contains(0x43464632) : !tags.Contains(0x676c7966) || !tags.Contains(0x6c6f6361))
        { context.Invalid("An embedded font lacks its outline tables."); }
        Array.Sort(tables, (a, b) => a.Offset.CompareTo(b.Offset));
        byte[] head = [], os2 = [], names = [], cmap = []; uint cmapLength = 0;
        foreach (var table in tables)
        {
            if (table.Length == 0)
            { if (table.Checksum != 0) { context.Invalid("An empty embedded font table has an invalid checksum."); } continue; }
            if (table.Offset < position) { context.Invalid("Embedded font tables overlap."); }
            await Advance(table.Offset).ConfigureAwait(false);
            // name string offsets and lengths are uint16; bytes beyond this window cannot
            // contain a referenced family string. cmap's encoding-record count is uint16 too.
            var window = table.Tag switch { 0x68656164 => 54, 0x4f532f32 => 64, 0x6e616d65 => 196605, 0x636d6170 => 524284, _ => 0 };
            var prefix = window == 0 ? Array.Empty<byte>() : new byte[(int)Math.Min(table.Length, window)];
            uint tableSum = 0; long consumed = 0;
            while (consumed < table.Length)
            {
                var size = (int)Math.Min(buffer.Length, table.Length - consumed);
                await ReadExactly(buffer.AsMemory(0, size)).ConfigureAwait(false);
                if (consumed < prefix.Length) { buffer.AsSpan(0, (int)Math.Min(size, prefix.Length - consumed)).CopyTo(prefix.AsSpan((int)consumed)); }
                tableSum = AddChecksum(tableSum, buffer.AsSpan(0, size), consumed);
                consumed += size;
            }
            if (table.Tag == 0x68656164 && prefix.Length >= 12) { tableSum = unchecked(tableSum - U32(prefix, 8)); }
            if (tableSum != table.Checksum) { context.Invalid("An embedded font table checksum is invalid."); }
            switch (table.Tag) { case 0x68656164: head = prefix; break; case 0x4f532f32: os2 = prefix; break; case 0x6e616d65: names = prefix; break; case 0x636d6170: cmap = prefix; cmapLength = table.Length; break; }
        }
        await Advance(length).ConfigureAwait(false);
        await Drain().ConfigureAwait(false); // Includes the ZIP CRC/length check at EOF.
        if (sum != 0xb1b0afba) { context.Invalid("An embedded font file checksum is invalid."); }
        if (head.Length < 54 || U32(head, 12) != 0x5f0f3cf5 || os2.Length < 64)
        { context.Invalid("An embedded font header or selection metadata is invalid."); }
        var selection = U16(os2, 62); var mac = U16(head, 44);
        var bold = (selection & 32) != 0; var italic = (selection & 1) != 0;
        if (bold != ((mac & 1) != 0) || italic != ((mac & 2) != 0) || (selection & 64) != 0 && (bold || italic))
        { context.Invalid("Embedded font style-linking flags disagree."); }
        var weight = U16(os2, 4);
        if (weight is < 1 or > 1000) { context.Invalid("An embedded font weight is invalid."); }
        var preferred = FamilyName(names, context);
        var charset = Charset(cmap, cmapLength, context);
        if (variable || preferred is null || charset is null)
        {
            context.Unsupported("Variable/CFF2 fonts or fonts without a Unicode family and Unicode/symbol character map have no qualified native binding; the font is omitted.");
            return null;
        }
        retain(1024 + preferred.Length * 4L);
        return new(preferred, (bold ? 1 : 0) + (italic ? 2 : 0), weight, (selection & 512) != 0, charset.Value, cff, Convert.ToHexString(hash.GetHashAndReset()));

        async Task ReadExactly(Memory<byte> target)
        {
            while (!target.IsEmpty)
            {
                var read = await source.ReadAsync(target, context.CancellationToken).ConfigureAwait(false);
                if (read == 0) { context.Invalid("An embedded font is truncated."); }
                Append(target.Span[..read]); target = target[read..];
            }
        }
        void Append(ReadOnlySpan<byte> bytes)
        {
            hash.AppendData(bytes);
            sum = AddChecksum(sum, bytes, position);
            position += bytes.Length;
        }
        async Task Advance(long end)
        { while (position < end) { await ReadExactly(buffer.AsMemory(0, (int)Math.Min(buffer.Length, end - position))).ConfigureAwait(false); } }
        async Task Drain()
        {
            int read;
            while ((read = await source.ReadAsync(buffer, context.CancellationToken).ConfigureAwait(false)) != 0) { Append(buffer.AsSpan(0, read)); }
            if (position != length) { context.Invalid("An embedded font length differs from its package identity."); }
        }
    }

    private static string? FamilyName(byte[] data, ConversionContext context)
    {
        string? preferred = null; var english = false;
        if (data.Length < 6 || U16(data, 0) > 1) { context.Invalid("An embedded font name table is invalid."); }
        var count = U16(data, 2); var storage = U16(data, 4);
        if (6L + count * 12L > storage || storage > data.Length) { context.Invalid("An embedded font name directory is truncated."); }
        for (var i = 0; i < count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var record = 6 + i * 12; var size = U16(data, record + 8); var offset = storage + U16(data, record + 10);
            if ((long)offset + size > data.Length) { context.Invalid("An embedded font name string has invalid bounds."); }
            var platform = U16(data, record); var encoding = U16(data, record + 2); var language = U16(data, record + 4);
            if (U16(data, record + 6) != 1 || platform != 0 && !(platform == 3 && encoding is 0 or 1 or 10)) { continue; }
            if (size == 0 || size % 2 != 0) { context.Invalid("An embedded font family string is invalid."); }
            for (var j = 0; j < size; j += 2)
            {
                var character = (char)U16(data, offset + j);
                if (char.IsHighSurrogate(character) && j + 2 < size && char.IsLowSurrogate((char)U16(data, offset + j + 2))) { j += 2; continue; }
                if (!XmlConvert.IsXmlChar(character)) { context.Invalid("An embedded font family contains invalid characters."); }
            }
            if (preferred is null || !english && platform == 3 && language == 0x409)
            {
                preferred = string.Create(size / 2, (data, offset), static (characters, state) =>
                { for (var j = 0; j < characters.Length; j++) { characters[j] = (char)U16(state.data, state.offset + j * 2); } });
                english = platform == 3 && language == 0x409;
            }
        }
        return preferred;
    }

    private static byte? Charset(byte[] data, uint length, ConversionContext context)
    {
        if (data.Length < 4 || U16(data, 0) != 0 || 4L + U16(data, 2) * 8L > data.Length) { context.Invalid("An embedded font character-map directory is invalid."); }
        var unicode = false; var symbol = false;
        for (var i = 0; i < U16(data, 2); i++)
        {
            var record = 4 + i * 8; var platform = U16(data, record); var encoding = U16(data, record + 2);
            var offset = U32(data, record + 4);
            if (offset < 4L + U16(data, 2) * 8L || (long)offset + 2 > length) { context.Invalid("An embedded font character-map subtable has invalid bounds."); }
            unicode |= platform == 0 || platform == 3 && encoding is 1 or 10;
            symbol |= platform == 3 && encoding == 0;
        }
        return unicode ? (byte)1 : symbol ? (byte)2 : null;
    }
    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
    private static uint AddChecksum(uint sum, ReadOnlySpan<byte> bytes, long offset)
    {
        var index = 0;
        while (index < bytes.Length && (offset + index) % 4 != 0)
        { sum = unchecked(sum + ((uint)bytes[index] << (24 - (int)((offset + index) % 4) * 8))); index++; }
        for (; index <= bytes.Length - 4; index += 4) { sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes[index..])); }
        for (; index < bytes.Length; index++) { sum = unchecked(sum + ((uint)bytes[index] << (24 - (int)((offset + index) % 4) * 8))); }
        return sum;
    }
}
