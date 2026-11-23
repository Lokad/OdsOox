using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class WordEquation(WordEquation.Node root, IMemoryReservation memory) : IDisposable
{
    private const string MathMl = "http://www.w3.org/1998/Math/MathML";
    private const string OfficeMath = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    public static bool IsMathRoot(XmlPart xml) => xml.Is(MathMl, "math");

    public static async Task<(bool Recognized, WordEquation? Equation)> ReadObjectAsync(
        XmlPart xml, OdfPackage package, IMemoryBudget budget, ConversionContext context)
    {
        var reader = xml.Reader;
        var href = reader.GetAttribute("href", DocumentLinks.Xlink);
        var depth = reader.Depth;
        if (href is not null)
        {
            if (!package.HasEquationParts) { return await OmitOtherObjectAsync().ConfigureAwait(false); }
            using var linkMemory = context.Reserve(budget, checked(256 + href.Length * 16L));
            var directory = OdfMemberReference.ResolvePath(href, "formula", context);
            var part = directory is null ? null : directory.TrimEnd('/') + "/content.xml";
            if (part is null || !package.IsEquationPart(part)) { return await OmitOtherObjectAsync().ConfigureAwait(false); }
            var linked = reader.GetAttribute("type", DocumentLinks.Xlink) is (null or "simple")
                && reader.GetAttribute("show", DocumentLinks.Xlink) is (null or "embed")
                && reader.GetAttribute("actuate", DocumentLinks.Xlink) is (null or "onLoad");
            xml.CheckAttributes((DocumentLinks.Xlink, "href"), (DocumentLinks.Xlink, "type"),
                (DocumentLinks.Xlink, "show"), (DocumentLinks.Xlink, "actuate"));
            if (!linked)
            {
                xml.Unsupported("This equation link behavior has no native mapping; the equation is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return (true, null);
            }
            await xml.ConsumeEmptyAsync().ConfigureAwait(false);
            package.MarkEquationRead(part);
            return (true, await ReadAsync(part).ConfigureAwait(false));
        }
        if (reader.IsEmptyElement) { return await OmitOtherObjectAsync().ConfigureAwait(false); }
        xml.CheckAttributes();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                ReportOtherObject();
                return (false, null);
            }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (!IsMathRoot(xml))
                {
                    ReportOtherObject();
                    do { await xml.SkipElementAsync().ConfigureAwait(false); }
                    while (await xml.ReadAsync().ConfigureAwait(false)
                        && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth));
                    return (false, null);
                }
                var equation = await ReadAsync(null).ConfigureAwait(false);
                try
                {
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                        if (reader.NodeType == XmlNodeType.Element) { context.Invalid("An inline formula object contains multiple payloads."); }
                        await RequireWhitespaceAsync(xml, context).ConfigureAwait(false);
                    }
                    return (true, equation);
                }
                catch { equation?.Dispose(); throw; }
            }
            await RequireWhitespaceAsync(xml, context).ConfigureAwait(false);
        }
        return (false, null);

        void ReportOtherObject()
            => context.Unsupported("This frame child and its text/content have no image mapping and are omitted.");

        async Task<(bool, WordEquation?)> OmitOtherObjectAsync()
        {
            ReportOtherObject();
            await xml.SkipElementAsync().ConfigureAwait(false);
            return (false, null);
        }

        async Task<WordEquation?> ReadAsync(string? part)
        {
            var reservation = context.Reserve(budget, 4096);
            try
            {
                var parser = new Parser(reservation, context);
                var node = part is not null
                    ? await package.ReadNestedPartAsync(part, parser.ReadPartAsync).ConfigureAwait(false)
                    : await parser.ReadMathAsync(xml).ConfigureAwait(false);
                if (node is not null) { return new WordEquation(node, reservation); }
            }
            catch { reservation.Dispose(); throw; }
            reservation.Dispose();
            return null;
        }
    }

    public async Task WriteAsync(XmlWriter writer, ConversionContext context)
    {
        await Start("oMath").ConfigureAwait(false);
        await WriteNodeAsync(root).ConfigureAwait(false);
        await End().ConfigureAwait(false);

        async Task WriteNodeAsync(Node node)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (node.Text is { } text)
            {
                await Start("r").ConfigureAwait(false);
                await Start("rPr").ConfigureAwait(false);
                if (node.Name == "mtext") { await Empty("nor").ConfigureAwait(false); }
                else { await Value("sty", node.Style).ConfigureAwait(false); }
                await End().ConfigureAwait(false);
                await Start("t").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("xml", "space", null, "preserve").ConfigureAwait(false);
                await writer.WriteStringAsync(text).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                return;
            }
            switch (node.Name)
            {
                case "mfrac":
                    await Start("f").ConfigureAwait(false);
                    await Argument("num", node.Children[0]).ConfigureAwait(false);
                    await Argument("den", node.Children[1]).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case "msqrt":
                case "mroot":
                    var indexed = node.Name == "mroot";
                    await Start("rad").ConfigureAwait(false);
                    if (!indexed)
                    {
                        await Start("radPr").ConfigureAwait(false);
                        await Value("degHide", "1").ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    if (indexed) { await Argument("deg", node.Children[1]).ConfigureAwait(false); }
                    else { await Empty("deg").ConfigureAwait(false); }
                    await Start("e").ConfigureAwait(false);
                    if (indexed) { await WriteNodeAsync(node.Children[0]).ConfigureAwait(false); }
                    else { await WriteChildrenAsync(node.Children).ConfigureAwait(false); }
                    await End().ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case "msub":
                case "msup":
                case "msubsup":
                    var sub = node.Name != "msup";
                    var sup = node.Name != "msub";
                    await Start(sub && sup ? "sSubSup" : sub ? "sSub" : "sSup").ConfigureAwait(false);
                    await Argument("e", node.Children[0]).ConfigureAwait(false);
                    if (sub) { await Argument("sub", node.Children[1]).ConfigureAwait(false); }
                    if (sup) { await Argument("sup", node.Children[^1]).ConfigureAwait(false); }
                    await End().ConfigureAwait(false);
                    break;
                default: await WriteChildrenAsync(node.Children).ConfigureAwait(false); break;
            }
        }

        async Task WriteChildrenAsync(IReadOnlyList<Node> nodes)
        {
            foreach (var child in nodes) { await WriteNodeAsync(child).ConfigureAwait(false); }
        }
        async Task Argument(string name, Node child)
        {
            await Start(name).ConfigureAwait(false);
            await WriteNodeAsync(child).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task Value(string name, string value)
        {
            await Start(name).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("m", "val", OfficeMath, value).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task Empty(string name) { await Start(name).ConfigureAwait(false); await End().ConfigureAwait(false); }
        Task Start(string name) => writer.WriteStartElementAsync("m", name, OfficeMath);
        Task End() => writer.WriteEndElementAsync();
    }

    public void Dispose() => memory.Dispose();

    private static bool IsText(XmlNodeType kind)
        => kind is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;

    private static async ValueTask RequireWhitespaceAsync(XmlPart xml, ConversionContext context)
    {
        if (!IsText(xml.Reader.NodeType)) { return; }
        int count;
        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
        {
            if (xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") >= 0)
            { context.Invalid("Unexpected character data outside a MathML token."); }
        }
    }

    internal sealed record Node(string Name, string? Text, string Style, IReadOnlyList<Node> Children);

    private sealed class Parser(IMemoryReservation memory, ConversionContext context)
    {
        private long retained = 4096;

        public async Task<Node?> ReadPartAsync(XmlPart xml)
        {
            while (await xml.ReadAsync().ConfigureAwait(false) && xml.Reader.NodeType != XmlNodeType.Element) { }
            if (!IsMathRoot(xml)) { context.Invalid("The embedded formula content requires a MathML root."); }
            var node = await ReadMathAsync(xml).ConfigureAwait(false);
            while (await xml.ReadAsync().ConfigureAwait(false)) { }
            return node;
        }

        public Task<Node?> ReadMathAsync(XmlPart xml) => ReadNodeAsync(xml, 0);

        private async Task<Node?> ReadNodeAsync(XmlPart xml, int nesting)
        {
            var reader = xml.Reader;
            var name = reader.LocalName;
            if (nesting == 64 || nesting != 0 && name == "math" || reader.NamespaceURI != MathMl || name is not ("math" or "semantics" or "mrow"
                or "mi" or "mn" or "mo" or "mtext" or "mfrac" or "msqrt" or "mroot" or "msub" or "msup" or "msubsup"))
            {
                xml.Unsupported("This MathML structure has no native mapping; the equation is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return null;
            }
            Admit(512);
            if (name is "mi" or "mn" or "mo" or "mtext") { return await ReadTokenAsync(xml, name).ConfigureAwait(false); }
            if (name == "math")
            {
                if (reader.GetAttribute("display") is not (null or "inline"))
                { xml.Unsupported("The equation's MathML display mode is replaced by native inline math."); }
                xml.CheckAttributes(("", "display"));
            }
            else { xml.CheckAttributes(); }
            var children = new List<Node>();
            var available = true;
            var starMathSeen = false;
            var expressions = 0;
            var depth = reader.Depth;
            if (!reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (reader.NodeType != XmlNodeType.Element)
                    {
                        await RequireWhitespaceAsync(xml, context).ConfigureAwait(false);
                        continue;
                    }
                    if (name == "semantics" && expressions != 0 && (xml.Is(MathMl, "annotation") || xml.Is(MathMl, "annotation-xml")))
                    {
                        if (xml.Is(MathMl, "annotation") && reader.GetAttribute("encoding") == "StarMath 5.0")
                        {
                            if (starMathSeen) { context.Invalid("The equation has duplicate StarMath source annotations."); }
                            starMathSeen = true;
                            xml.CheckAttributes(("", "encoding"));
                            var notation = await ReadLeafAsync(xml, false).ConfigureAwait(false);
                            if (children.Count != 1 || notation is null || !MatchesStarMath(children[0], notation, context.CancellationToken))
                            {
                                context.Unsupported("The StarMath authoring expression cannot be verified against MathML; the editable equation is omitted.");
                                available = false;
                            }
                        }
                        else
                        {
                            xml.Unsupported("Alternate equation authoring or semantic markup is omitted; editable math uses the presentation expression.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                        }
                        continue;
                    }
                    expressions++;
                    var node = await ReadNodeAsync(xml, nesting + 1).ConfigureAwait(false);
                    if (node is null) { available = false; }
                    else { children.Add(node); }
                }
            }
            var required = name switch
            {
                "semantics" => 1, "mfrac" or "mroot" or "msub" or "msup" => 2, "msubsup" => 3, _ => expressions
            };
            if (expressions != required) { context.Invalid("A MathML structure has the wrong number of expressions."); }
            if (expressions == 0 && name is "math" or "msqrt")
            {
                context.Unsupported("An empty equation or square root has no qualified mapping; the equation is omitted.");
                available = false;
            }
            return available ? new Node(name, null, "", children) : null;
        }

        private async Task<string?> ReadLeafAsync(XmlPart xml, bool collapseWhitespace)
        {
            var text = new StringBuilder();
            var reader = xml.Reader;
            var depth = reader.Depth;
            var plain = true;
            var pendingSpace = false;
            if (!reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        plain = false;
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (!plain || !IsText(reader.NodeType)) { continue; }
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        Admit(count * 8L);
                        if (!collapseWhitespace) { text.Append(xml.TextChunk(count)); continue; }
                        foreach (var c in xml.TextChunk(count))
                        {
                            if (c is ' ' or '\t' or '\r' or '\n') { pendingSpace = text.Length != 0; continue; }
                            if (pendingSpace) { text.Append(' '); pendingSpace = false; }
                            text.Append(c);
                        }
                    }
                }
            }
            return plain ? text.ToString() : null;
        }

        private async Task<Node?> ReadTokenAsync(XmlPart xml, string name)
        {
            var reader = xml.Reader;
            var variant = reader.GetAttribute("mathvariant");
            var stretchy = name == "mo" ? reader.GetAttribute("stretchy") : null;
            var style = variant switch { "normal" => "p", "italic" => "i", "bold" => "b", "bold-italic" => "bi", _ => null };
            if (variant is not null && (style is null || name == "mtext" && style != "p"))
            { xml.Unsupported("This MathML token style has no native mapping and is omitted."); }
            if (name == "mo")
            {
                if (stretchy is not (null or "false"))
                { xml.Unsupported("Stretching a MathML operator has no qualified inline mapping; the operator text is retained."); }
                xml.CheckAttributes(("", "mathvariant"), ("", "stretchy"));
            }
            else { xml.CheckAttributes(("", "mathvariant")); }
            var value = await ReadLeafAsync(xml, true).ConfigureAwait(false);
            if (value is null)
            {
                xml.Unsupported("Nested markup inside a MathML token has no native mapping; the equation is omitted.");
                return null;
            }
            if (value.Length == 0)
            {
                context.Unsupported("An empty MathML token has no qualified mapping; the equation is omitted.");
                return null;
            }
            if (name == "mo" && stretchy is null && value is not ("+" or "-" or "−" or "=" or "×" or "÷" or "*" or "/"
                or "<" or ">" or "≤" or "≥" or "≠" or "±" or "∓" or "·" or "⋅"))
            { xml.Unsupported("This operator's default MathML layout is unqualified; the operator text is retained."); }
            return new Node(name, value, style ?? (name == "mi" && Rune.GetRuneAt(value, 0).Utf16SequenceLength == value.Length ? "i" : "p"), []);
        }

        private void Admit(long bytes)
        {
            retained = checked(retained + bytes);
            context.Grow(memory, checked((retained + 4095) / 4096 * 4096));
        }
    }

    // Writer prefers the saved StarMath annotation when it differs from the
    // presentation tree. Verify the intersection whose token and grouping
    // semantics are identical before using that tree.
    private static bool MatchesStarMath(Node expression, string notation, CancellationToken cancellationToken)
    {
        var offset = 0;
        return Match(expression, 0) && Complete();

        bool Match(Node node, int enclosingPrecedence)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return node.Name switch
            {
                "mrow" => Sequence(node.Children, enclosingPrecedence),
                "mfrac" => Group(node.Children[0]) && Take("over") && Group(node.Children[1]),
                "msqrt" => Take("sqrt") && Take("{") && Sequence(node.Children, 0) && Take("}"),
                "msub" => Base(node.Children[0]) && Take("_") && Script(node.Children[1]),
                "msup" => Base(node.Children[0]) && Take("^") && Script(node.Children[1]),
                "msubsup" => Base(node.Children[0]) && Take("_") && Script(node.Children[1])
                    && Take("^") && Script(node.Children[2]),
                "mi" or "mn" => Base(node),
                "mo" when node.Style == "p" && node.Text is "+" or "=" or "−" or "-" => Take(node.Text == "−" ? "-" : node.Text),
                _ => false
            };
        }

        bool Base(Node node) => node.Text is { } text && (node.Name == "mi" && node.Style == "i"
            && text.Length == 1 && char.IsAsciiLetter(text[0])
            || node.Name == "mn" && node.Style == "p" && text.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0)
            && Take(text);
        bool Script(Node node) => node.Name is "mi" or "mn" ? Base(node) : Group(node);
        bool Group(Node node) => Take("{") && Match(node, 0) && Take("}");
        bool Sequence(IReadOnlyList<Node> nodes, int enclosingPrecedence)
        {
            if (nodes.Count % 2 == 0) { return false; }
            for (var index = 1; index < nodes.Count; index += 2)
            {
                if (OperatorPrecedence(nodes[index]) <= enclosingPrecedence) { return false; }
            }
            for (var index = 0; index < nodes.Count; index += 2)
            {
                if (nodes[index].Name == "mo") { return false; }
                var left = index == 0 ? enclosingPrecedence : OperatorPrecedence(nodes[index - 1]);
                var right = index + 1 == nodes.Count ? enclosingPrecedence : OperatorPrecedence(nodes[index + 1]);
                if (!Match(nodes[index], Math.Max(left, right))) { return false; }
                if (index + 1 < nodes.Count && !Match(nodes[index + 1], 0)) { return false; }
            }
            return true;
        }
        static int OperatorPrecedence(Node node) => node.Name != "mo" ? 0
            : node.Text switch { "=" => 1, "+" or "-" or "−" => 2, _ => 0 };
        bool Complete()
        {
            SkipSpace();
            return offset == notation.Length;
        }
        bool Take(string token)
        {
            SkipSpace();
            if (!notation.AsSpan(offset).StartsWith(token, StringComparison.Ordinal)) { return false; }
            var next = offset + token.Length;
            if (char.IsAsciiLetterOrDigit(token[^1]) && next < notation.Length && char.IsAsciiLetterOrDigit(notation[next]))
            { return false; }
            offset = next;
            return true;
        }
        void SkipSpace()
        {
            while (offset < notation.Length && notation[offset] is ' ' or '\t' or '\r' or '\n')
            {
                if (offset % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                offset++;
            }
        }
    }
}
