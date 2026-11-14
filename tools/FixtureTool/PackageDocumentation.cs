using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Lokad.OdsOox.FixtureTool;

/// <summary>Checks package-local inline Markdown links without fetching external resources.</summary>
public static class PackageDocumentation
{
    private static readonly Regex Links = new(@"\[[^\]\r\n]+\]\((?<target><[^>]+>|[^\s)]+)(?:\s+""[^""]*"")?\)", RegexOptions.CultureInvariant);
    private static readonly Regex Punctuation = new(@"[^\p{L}\p{M}\p{N}_ -]", RegexOptions.CultureInvariant);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Returns unresolved package-local files or heading fragments in every packaged Markdown page.</summary>
    public static IReadOnlyList<string> Check(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        return Check(archive);
    }

    /// <summary>Checks an open archive while leaving its ownership with the caller.</summary>
    public static IReadOnlyList<string> Check(ZipArchive archive)
    {
        var entries = archive.Entries.ToDictionary(e => e.FullName, StringComparer.Ordinal);
        var pages = entries.Values.Where(e => e.FullName.EndsWith(".md", StringComparison.Ordinal))
            .ToDictionary(e => e.FullName, Read, StringComparer.Ordinal);
        var headings = pages.ToDictionary(p => p.Key, p => Headings(p.Value), StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var (name, markdown) in pages)
        {
            foreach (Match match in Links.Matches(markdown))
            {
                var target = match.Groups["target"].Value.Trim('<', '>');
                if (Uri.TryCreate(target, UriKind.Absolute, out _) || target.StartsWith("//", StringComparison.Ordinal)) { continue; }
                var resolved = new Uri(new Uri("https://package.invalid/" + name), target);
                var part = Uri.UnescapeDataString(resolved.AbsolutePath[1..]);
                if (!entries.ContainsKey(part)) { errors.Add($"{name}: missing file {target}"); }
                else if (resolved.Fragment.Length > 0 && headings.TryGetValue(part, out var anchors)
                    && !anchors.Contains(Uri.UnescapeDataString(resolved.Fragment[1..])))
                { errors.Add($"{name}: missing heading {target}"); }
            }
        }
        return errors;

        static string Read(ZipArchiveEntry entry)
        {
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }
    }

    private static HashSet<string> Headings(string markdown)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        string? fence = null;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
            {
                var marker = line[..3];
                if (fence is null) { fence = marker; }
                else if (fence == marker) { fence = null; }
                continue;
            }
            if (fence is not null || !line.StartsWith('#')) { continue; }
            var stem = Spaces.Replace(Punctuation.Replace(line.TrimStart('#').Trim().ToLowerInvariant(), ""), "-");
            var ordinal = counts.GetValueOrDefault(stem);
            counts[stem] = ordinal + 1;
            anchors.Add(stem + (ordinal == 0 ? "" : "-" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        return anchors;
    }
}
