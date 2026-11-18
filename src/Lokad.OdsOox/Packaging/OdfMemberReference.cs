namespace Lokad.OdsOox;

// One package-relative IRI policy for image and font assets; no resource is fetched.
internal static class OdfMemberReference
{
    public static string? Resolve(OdfPackage package, string href, string kind, ConversionContext context)
    {
        var part = ResolvePath(href, kind, context);
        if (part is not null && !package.Contains(part))
        { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, $"A referenced {kind} package part is missing."); }
        return part;
    }

    public static string? ResolvePath(string href, string kind, ConversionContext context)
    {
        var article = kind == "image" ? "An" : "A";
        if (href.Length == 0 || href.Any(c => c < ' ')) { context.Invalid($"{article} {kind} member IRI is empty or contains a control character."); }
        for (var index = 0; index < href.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (href[index] != '%') { continue; }
            if (index + 2 >= href.Length || !char.IsAsciiHexDigit(href[index + 1]) || !char.IsAsciiHexDigit(href[index + 2])) { context.Invalid($"{article} {kind} member IRI contains an invalid percent escape."); }
            var code = href.AsSpan(index + 1, 2);
            if (code.Equals("2f", StringComparison.OrdinalIgnoreCase) || code.Equals("5c", StringComparison.OrdinalIgnoreCase))
            { context.Unsupported($"Encoded separators or dot segments in {kind} member IRIs have no qualified mapping; the {kind} is omitted."); return null; }
            index += 2;
        }
        foreach (var range in href.AsSpan().Split('/'))
        {
            var segment = href.AsSpan()[range];
            if (segment.Contains('%') && Uri.UnescapeDataString(segment.ToString()) is "." or "..")
            { context.Unsupported($"Encoded dot segments in {kind} member IRIs have no qualified mapping; the {kind} is omitted."); return null; }
        }
        if (!Uri.TryCreate(href, UriKind.RelativeOrAbsolute, out var relative)) { context.Invalid($"The {kind} member IRI is invalid."); }
        if (relative.IsAbsoluteUri || href[0] == '/' || href.Contains('\\'))
        { context.Unsupported($"External {kind} sources are not fetched or mapped; the {kind} is omitted."); return null; }
        if (!Uri.TryCreate(new Uri("https://package.invalid/odf/content.xml"), href, out var uri)) { context.Invalid($"The {kind} member IRI is invalid."); }
        if (!uri.AbsolutePath.StartsWith("/odf/", StringComparison.Ordinal) || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        { context.Unsupported($"{article} {kind} target outside the package, query or fragment has no implemented mapping; the {kind} is omitted."); return null; }
        return Uri.UnescapeDataString(uri.AbsolutePath[5..]);
    }
}
