using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Lokad.OdsOox.FixtureTool;

public sealed record PartDifference(string Name, string? LeftHash, string? RightHash,
    long? FirstDifferentByte);

public sealed record EntryEnvelope(string Name, long Length, long CompressedLength,
    DateTimeOffset Timestamp, int ExternalAttributes, ushort CompressionMethod, ushort Flags,
    string CompressedHash, string LocalExtraFields, string CentralExtraFields, string Comment);

public sealed record ComparisonResult(string LeftHash, string RightHash, bool RawEqual,
    long? FirstDifferentByte, bool PayloadEqual, bool NormalizedEqual, string Normalizer,
    IReadOnlyList<PartDifference> Differences, IReadOnlyList<EntryEnvelope> LeftEnvelope,
    IReadOnlyList<EntryEnvelope> RightEnvelope, long LeftPackagingBytes, long RightPackagingBytes,
    string LeftArchiveComment, string RightArchiveComment);

// Development-only comparisons deliberately retain every uncompressed byte. No metadata
// exception is justified until repeat conversions prove a specific field volatile.
public static class PackageComparison
{
    public const string NormalizerVersion = "1-empty-allowlist";

    public static ComparisonResult Compare(string leftPath, string rightPath)
    {
        var leftBytes = File.ReadAllBytes(leftPath);
        var rightBytes = File.ReadAllBytes(rightPath);
        using var left = new ZipArchive(new MemoryStream(leftBytes), ZipArchiveMode.Read);
        using var right = new ZipArchive(new MemoryStream(rightBytes), ZipArchiveMode.Read);
        var leftParts = ReadParts(left);
        var rightParts = ReadParts(right);
        var differences = new List<PartDifference>();
        foreach (var name in leftParts.Keys.Union(rightParts.Keys).Order(StringComparer.Ordinal))
        {
            leftParts.TryGetValue(name, out var a);
            rightParts.TryGetValue(name, out var b);
            if (a is null || b is null || !a.AsSpan().SequenceEqual(b))
            {
                differences.Add(new(name, a is null ? null : Hash(a), b is null ? null : Hash(b),
                    a is null || b is null ? null : FirstDifference(a, b)));
            }
        }

        var leftEnvelope = Envelope(left, leftBytes);
        var rightEnvelope = Envelope(right, rightBytes);
        return new(Hash(leftBytes), Hash(rightBytes), leftBytes.AsSpan().SequenceEqual(rightBytes),
            FirstDifference(leftBytes, rightBytes), differences.Count == 0, differences.Count == 0,
            NormalizerVersion, differences, leftEnvelope.Entries, rightEnvelope.Entries,
            leftBytes.LongLength - left.Entries.Sum(e => e.CompressedLength),
            rightBytes.LongLength - right.Entries.Sum(e => e.CompressedLength),
            leftEnvelope.Comment, rightEnvelope.Comment);
    }

    private static Dictionary<string, byte[]> ReadParts(ZipArchive archive)
    {
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            if (!parts.TryAdd(entry.FullName, buffer.ToArray()))
            {
                throw new InvalidDataException($"Duplicate ZIP entry: {entry.FullName}");
            }
        }
        return parts;
    }

    private static (EntryEnvelope[] Entries, string Comment) Envelope(ZipArchive archive, byte[] bytes)
    {
        // This tiny-corpus tool accepts ordinary single-disk ZIP32 envelopes. Fail explicitly
        // for ZIP64 rather than misreporting its extra fields or compressed payloads.
        var end = bytes.Length - 22;
        while (end >= Math.Max(0, bytes.Length - 65557))
        {
            if (U32(end) == 0x06054b50 && end + 22 + U16(end + 20) == bytes.Length)
            {
                break;
            }
            end--;
        }
        if (end < Math.Max(0, bytes.Length - 65557) || U16(end + 4) != 0 || U16(end + 6) != 0
            || U16(end + 10) == ushort.MaxValue || U32(end + 16) == uint.MaxValue)
        {
            throw new InvalidDataException("Expected a single-disk ZIP32 fixture.");
        }
        var position = checked((int)U32(end + 16));
        var entries = new List<EntryEnvelope>();
        foreach (var entry in archive.Entries)
        {
            if (U32(position) != 0x02014b50)
            {
                throw new InvalidDataException("Invalid central directory.");
            }
            var nameLength = U16(position + 28);
            var extraLength = U16(position + 30);
            var commentLength = U16(position + 32);
            var local = checked((int)U32(position + 42));
            if (U32(local) != 0x04034b50)
            {
                throw new InvalidDataException("Invalid local ZIP header.");
            }
            var localNameLength = U16(local + 26);
            var localExtraLength = U16(local + 28);
            var payload = local + 30 + localNameLength + localExtraLength;
            entries.Add(new(entry.FullName, entry.Length, entry.CompressedLength, entry.LastWriteTime,
                entry.ExternalAttributes, U16(position + 10), U16(position + 8),
                Convert.ToHexString(SHA256.HashData(bytes.AsSpan(payload, checked((int)entry.CompressedLength)))),
                Convert.ToBase64String(bytes, local + 30 + localNameLength, localExtraLength),
                Convert.ToBase64String(bytes, position + 46 + nameLength, extraLength),
                Convert.ToBase64String(bytes, position + 46 + nameLength + extraLength, commentLength)));
            position += 46 + nameLength + extraLength + commentLength;
        }
        return (entries.ToArray(), Convert.ToBase64String(bytes, end + 22, U16(end + 20)));

        ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static long? FirstDifference(byte[] left, byte[] right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            if (left[i] != right[i])
            {
                return i;
            }
        }
        return left.Length == right.Length ? null : Math.Min(left.Length, right.Length);
    }
}
