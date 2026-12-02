namespace Lokad.OdsOox;

// Callers admit URI parsing/copy scratch before invoking this shared lexical mapping.
internal readonly record struct OdfHyperlinkTarget(string? External, string? Fragment)
{
    public static string DecodeFragment(string href) => Uri.UnescapeDataString(href[1..]);

    public static OdfHyperlinkTarget? Parse(string href, ConversionContext context)
    {
        if (href.Length == 0) { context.Unsupported("An empty self-document hyperlink target has no implemented mapping."); return null; }
        if (href.Any(c => c < ' ')) { context.Invalid("A hyperlink IRI contains a control character."); }
        for (var index = 0; index < href.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (href[index] != '%') { continue; }
            if (index + 2 >= href.Length || !char.IsAsciiHexDigit(href[index + 1]) || !char.IsAsciiHexDigit(href[index + 2])) { context.Invalid("A hyperlink IRI contains an invalid percent escape."); }
            index += 2;
        }
        if (href[0] == '#') { return new(null, DecodeFragment(href)); }
        if (!Uri.TryCreate(href, UriKind.RelativeOrAbsolute, out var uri))
        {
            context.Unsupported("This external IRI has no mapping in the framework URI profile."); return null;
        }
        if (uri.IsAbsoluteUri || href[0] == '/') { return new(href, null); }
        // ODF 1.3 part 2, 3.7: the first ../ from root content.xml exits the
        // package. External OOXML relationships already use the package base.
        var end = href.AsSpan().IndexOfAny('?', '#');
        if (end < 0) { end = href.Length; }
        var start = 0;
        while (href.AsSpan(start, end - start).StartsWith("./")) { start += 2; }
        if (href.AsSpan(start, end - start).StartsWith("../")) { return new("./" + href[(start + 3)..], null); }
        if (href.AsSpan(start, end - start).SequenceEqual("..")) { return new("." + href[end..], null); }
        context.Unsupported("A hyperlink into the source package or a self-document query has no implemented member mapping; its target is omitted.");
        return null;
    }
}
