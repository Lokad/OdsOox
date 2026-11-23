using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class DocumentShapes
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static IReadOnlyList<string> CheckBody(ZipArchive zip, JsonElement expected)
    {
        List<string> errors = [];
        if (ReadBody(zip, errors) is not { } source) { return errors; }
        var body = source.Body.Elements(W + "p").Select(p => string.Concat(DocumentText.Walk(p)
            .Where(e => e.Node.Ancestors(W + "p").FirstOrDefault() == p).Select(e => e.Text)));
        if (!body.SequenceEqual(expected.EnumerateArray().Select(e => e.GetString())))
        { errors.Add("Main story paragraph content differs."); }
        return errors;
    }

    public static IReadOnlyList<string> CheckPageDrawings(ZipArchive zip, JsonElement expected)
    {
        List<string> errors = [];
        if (ReadBody(zip, errors) is not { } source) { return errors; }
        var pages = expected.EnumerateArray().ToArray();
        var drawings = new List<string?>();
        var count = 0;
        foreach (var element in source.Body.Elements())
        {
            if (element.Name == W + "p")
            {
                foreach (var identity in element.Descendants(Wp + "docPr"))
                {
                    if (identity.Ancestors(W + "p").FirstOrDefault() != element) { continue; }
                    if (identity.Parent?.Name != Wp + "anchor") { errors.Add("A declared page drawing is inline."); }
                    drawings.Add((string?)identity.Attribute("name"));
                }
            }
            if (element.Name != W + "sectPr" && element.Element(W + "pPr")?.Element(W + "sectPr") is null) { continue; }
            if (count < pages.Length && !drawings.SequenceEqual(pages[count].EnumerateArray().Select(name => name.GetString())))
            { errors.Add($"Drawing membership or order differs on declared page {count + 1}."); }
            count++;
            drawings.Clear();
        }
        if (count != pages.Length || drawings.Count != 0) { errors.Add("Declared page count or final drawing boundary differs."); }
        return errors;
    }

    public static IReadOnlyList<string> CheckGeometry(ZipArchive zip, JsonElement expected)
    {
        List<string> errors = [];
        if (ReadBody(zip, errors) is not { } source) { return errors; }
        var anchors = source.Body.Descendants(W + "drawing").SelectMany(e => e.Elements()).ToArray();
        var drawings = expected.EnumerateArray().ToArray();
        HashSet<long> ids = [];
        Check(anchors.Length == drawings.Length, "Document drawing count differs.");
        for (var i = 0; i < Math.Min(anchors.Length, drawings.Length); i++)
        {
            var anchor = anchors[i];
            var intent = drawings[i];
            var kind = intent.GetProperty("anchor").GetString() ?? "";
            Check(anchor.Name == Wp + kind, "Document drawing anchor kind differs.");
            var extent = intent.GetProperty("extent");
            Pair(anchor.Element(Wp + "extent"), "cx", "cy", extent, "anchor extent");
            if (kind == "anchor")
            {
                Position("positionH", intent.GetProperty("horizontal"));
                Position("positionV", intent.GetProperty("vertical"));
                Check((uint?)anchor.Attribute("relativeHeight") == intent.GetProperty("zOrder").GetUInt32(), "Floating stacking rank differs.");
            }
            var graphic = anchor.Element(A + "graphic")?.Element(A + "graphicData");
            var required = intent.GetProperty("kind").GetString() == "group" ? Wpg : Wps;
            var branch = anchor.Ancestors(Mc + "Choice").FirstOrDefault();
            var prefix = (string?)branch?.Attribute("Requires");
            Check((string?)graphic?.Attribute("uri") == required.NamespaceName && prefix is not null
                && branch?.GetNamespaceOfPrefix(prefix) == required, "The live Word drawing namespace binding differs.");
            var node = graphic?.Elements().SingleOrDefault();
            if (node is null) { errors.Add("A document drawing has no native payload."); continue; }
            Member(node, anchor.Element(Wp + "docPr"), intent, true);

            void Position(string name, JsonElement values)
            {
                var position = anchor.Element(Wp + name);
                Check((string?)position?.Attribute("relativeFrom") == values[0].GetString()
                    && (long?)position?.Element(Wp + "posOffset") == values[1].GetInt64(), "Anchor position differs: " + name);
            }
        }
        return errors;

        void Member(XElement node, XElement? identity, JsonElement intent, bool root)
        {
            var kind = intent.GetProperty("kind").GetString();
            var name = intent.GetProperty("name").GetString();
            var tag = kind switch { "group" => Wpg + (root ? "wgp" : "grpSp"), "picture" => Pic + "pic", _ => Wps + "wsp" };
            identity ??= kind switch { "group" => node.Element(Wpg + "cNvPr"), "picture" => node.Element(Pic + "nvPicPr")?.Element(Pic + "cNvPr"),
                _ => node.Element(Wps + "cNvPr") };
            Check(node.Name == tag && (string?)identity?.Attribute("name") == name, "Drawing kind, name or order differs: " + name);
            Check((long?)identity?.Attribute("id") is > 0 and var id && ids.Add(id), "A document drawing identity is missing or duplicated.");
            foreach (var (property, attribute) in new[] { ("title", "title"), ("description", "descr") })
            { Check((string?)identity?.Attribute(attribute) == (intent.TryGetProperty(property, out var value) ? value.GetString() : null), "Alternative text differs: " + name); }
            var props = kind switch { "group" => node.Element(Wpg + "grpSpPr"), "picture" => node.Element(Pic + "spPr"), _ => node.Element(Wps + "spPr") };
            var transform = props?.Element(A + "xfrm");
            var extent = intent.GetProperty("extent");
            var offset = intent.GetProperty("offset");
            Pair(transform?.Element(A + "off"), "x", "y", offset, name + " offset");
            Pair(transform?.Element(A + "ext"), "cx", "cy", extent, name + " extent");
            if (kind == "group")
            {
                Check((long?)transform?.Element(A + "chOff")?.Attribute("x") == 0 && (long?)transform?.Element(A + "chOff")?.Attribute("y") == 0, "Group child origin differs.");
                Pair(transform?.Element(A + "chExt"), "cx", "cy", extent, name + " child extent");
                var children = node.Elements().Where(e => e.Name != Wpg + "cNvPr" && e.Name != Wpg + "cNvGrpSpPr" && e.Name != Wpg + "grpSpPr").ToArray();
                var expectedChildren = intent.GetProperty("members").EnumerateArray().ToArray();
                Check(children.Length == expectedChildren.Length, "Group member count differs: " + name);
                for (var index = 0; index < Math.Min(children.Length, expectedChildren.Length); index++) { Member(children[index], null, expectedChildren[index], false); }
            }
            else if (kind == "picture")
            {
                var relationship = (string?)node.Element(Pic + "blipFill")?.Element(A + "blip")?.Attribute(R + "embed");
                if (relationship is null) { errors.Add("Grouped picture has no live relationship."); }
                else if (DocumentPackage.RelatedPart(zip, source.Part, "image", relationship, errors, true) is { } media)
                {
                    using var stream = zip.GetEntry(media)!.Open();
                    Check(Convert.ToHexString(SHA256.HashData(stream)) == intent.GetProperty("sha256").GetString(), "Grouped picture payload differs.");
                }
            }
            else
            {
                var fill = props?.Element(A + "solidFill")?.Element(A + "srgbClr");
                if (intent.TryGetProperty("fill", out var color))
                {
                    Check((string?)fill?.Attribute("val") == color.GetString(), "Shape fill differs: " + name);
                    Check((int?)fill?.Element(A + "alpha")?.Attribute("val") == (intent.TryGetProperty("alpha", out var alpha) ? alpha.GetInt32() : null), "Shape fill opacity differs: " + name);
                }
                else { Check(props?.Element(A + "noFill") is not null, "Shape fill should be transparent."); }
                if (intent.TryGetProperty("radius", out var radius))
                { Check(NativeRoundedRectangle.Check(props, extent[0].GetInt64(), extent[1].GetInt64(), radius.GetDecimal()), "The rounded shape radius differs."); }
                else { Check((string?)props?.Element(A + "prstGeom")?.Attribute("prst") == kind, "Native primitive differs: " + name); }
                if (intent.TryGetProperty("textBoxFit", out var fit))
                {
                    var native = node.Element(Wps + "bodyPr");
                    Check((string?)node.Element(Wps + "cNvSpPr")?.Attribute("txBox") is "true" or "1"
                        && native?.Element(A + (fit.GetString() ?? "")) is not null, "Text frame sizing differs: " + name);
                    if (intent.TryGetProperty("inset", out var inset))
                    {
                        Check(new[] { "lIns", "rIns", "tIns", "bIns" }.All(side => (long?)native?.Attribute(side) == inset.GetInt64()),
                            "Text frame insets differ: " + name);
                    }
                }
                if (intent.TryGetProperty("stroke", out var stroke))
                {
                    var line = props?.Element(A + "ln");
                    Check((string?)line?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val") == stroke[0].GetString()
                        && (long?)line?.Attribute("w") == stroke[1].GetInt64() && (string?)line?.Attribute("cap") == stroke[2].GetString(), "Shape stroke differs.");
                }
                Check(((string?)transform?.Attribute("flipH") == "1") == (intent.TryGetProperty("flipH", out var h) && h.GetBoolean())
                    && ((string?)transform?.Attribute("flipV") == "1") == (intent.TryGetProperty("flipV", out var v) && v.GetBoolean()), "Shape orientation differs.");
            }
        }
        void Pair(XElement? element, string first, string second, JsonElement values, string name)
            => Check((long?)element?.Attribute(first) == values[0].GetInt64() && (long?)element?.Attribute(second) == values[1].GetInt64(), "Shape geometry differs: " + name);
        void Check(bool condition, string error) { if (!condition) { errors.Add(error); } }
    }

    public static IReadOnlyList<string> CheckLabels(ZipArchive zip, JsonElement intent)
    {
        List<string> errors = [];
        if (ReadBody(zip, errors) is not { } source) { return errors; }
        var name = intent.GetProperty("name").GetString();
        var shape = source.Body.Descendants(Wps + "wsp").SingleOrDefault(e => (string?)e.Element(Wps + "cNvPr")?.Attribute("name") == name);
        var paragraph = shape?.Element(Wps + "txbx")?.Element(W + "txbxContent")?.Element(W + "p");
        if (paragraph is null || DocumentText.Read(paragraph) != intent.GetProperty("text").GetString())
        { errors.Add("Editable shape label text differs."); return errors; }
        var run = paragraph.Descendants(W + "r").SingleOrDefault(e => (string?)e.Element(W + "t") == intent.GetProperty("boldText").GetString());
        var props = run?.Element(W + "rPr");
        if ((string?)props?.Element(W + "b")?.Attribute(W + "val") is not (null or "1" or "true")
            || props?.Element(W + "b") is null || (string?)props.Element(W + "color")?.Attribute(W + "val") != intent.GetProperty("color").GetString()
            || (int?)props.Element(W + "sz")?.Attribute(W + "val") != intent.GetProperty("size").GetInt32())
        { errors.Add("Shape label run formatting differs."); }
        var body = shape?.Element(Wps + "bodyPr");
        if ((string?)paragraph.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val") != "center"
            || (string?)body?.Attribute("anchor") != "ctr" || (string?)body?.Attribute("anchorCtr") != "1"
            || (string?)body?.Attribute("wrap") != intent.GetProperty("wrap").GetString()
            || new[] { "lIns", "rIns", "tIns", "bIns" }.Any(side => (long?)body?.Attribute(side) != intent.GetProperty("inset").GetInt64()))
        { errors.Add("Shape label alignment, wrap or margins differ."); }
        return errors;
    }

    public static IReadOnlyList<string> CheckFrameStories(ZipArchive zip, string path, JsonElement expected)
    {
        List<string> errors = [];
        if (ReadBody(zip, errors) is not { } source) { return errors; }
        var frames = source.Body.Descendants(Wps + "wsp").Where(e => (string?)e.Element(Wps + "cNvSpPr")?.Attribute("txBox") is "true" or "1").ToArray();
        var stories = expected.GetProperty("frames");
        if (frames.Length != stories.EnumerateObject().Count()) { errors.Add("Editable text frame story count differs."); }
        foreach (var placed in frames)
        {
            var name = FrameName(placed);
            if (name is null || !stories.TryGetProperty(name, out var wanted))
            { errors.Add("Unexpected text frame story."); continue; }
            var story = placed.Element(Wps + "txbx")?.Element(W + "txbxContent");
            var actual = story?.Elements().ToArray() ?? [];
            var blocks = wanted.GetProperty("blocks").EnumerateArray().ToArray();
            if (actual.Length != blocks.Length) { errors.Add("Text frame block count differs: " + name); }
            for (var index = 0; index < Math.Min(actual.Length, blocks.Length); index++)
            {
                var block = actual[index];
                var expectation = blocks[index];
                var match = expectation.ValueKind == JsonValueKind.String
                    ? block.Name == W + "p" && DocumentText.Read(block) == expectation.GetString()
                    : block.Name == W + "tbl" && block.Elements(W + "tr").SelectMany(r => r.Elements(W + "tc")).Select(DocumentText.Read)
                        .SequenceEqual(expectation.GetProperty("cells").EnumerateArray().Select(e => e.GetString()));
                if (!match) { errors.Add("Text frame story block differs: " + name); }
            }
            if (wanted.TryGetProperty("bold", out var bold))
            {
                var run = story?.Descendants(W + "r").SingleOrDefault(r => (string?)r.Element(W + "t") == bold.GetString());
                if (run?.Element(W + "rPr")?.Element(W + "b") is not { } property || (string?)property.Attribute(W + "val") is "0" or "false" or "off")
                { errors.Add("Text frame bold run differs: " + name); }
            }
            if (wanted.TryGetProperty("link", out var link))
            {
                var id = (string?)story?.Descendants(W + "hyperlink").SingleOrDefault()?.Attribute(R + "id");
                using var stream = zip.GetEntry(DocumentPackage.RelationshipPart(source.Part))?.Open();
                XNamespace relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
                var relationship = stream is null ? null : XDocument.Load(stream).Root?.Elements(relationships + "Relationship")
                    .SingleOrDefault(e => id is not null && (string?)e.Attribute("Id") == id);
                if ((string?)relationship?.Attribute("Target") != link.GetString() || (string?)relationship?.Attribute("TargetMode") != "External"
                    || (string?)relationship?.Attribute("Type") != R.NamespaceName + "/hyperlink")
                { errors.Add("Text frame hyperlink target differs: " + name); }
            }
        }
        if (expected.TryGetProperty("listLabels", out var labels))
        {
            var actual = DocumentNumbering.Labels(path).OfType<string>();
            if (!actual.SequenceEqual(labels.EnumerateArray().Select(e => e.GetString()))) { errors.Add("Body and frame list numbering differ."); }
        }
        return errors;
    }

    public static IReadOnlyList<string> CheckLinkedFrames(ZipArchive zip, JsonElement expected)
    {
        List<string> errors = [];
        if (ReadBody(zip, errors) is not { } source) { return errors; }
        var ids = new HashSet<ushort>();
        foreach (var scope in expected.EnumerateObject())
        {
            var story = scope.Name == "body" ? source.Body : Header(scope.Name);
            if (story is null) { continue; }
            var actual = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var shape in story.Descendants(Wps + "wsp").Where(e => (string?)e.Element(Wps + "cNvSpPr")?.Attribute("txBox") is "1" or "true"))
            {
                if (FrameName(shape) is not { } name || !actual.TryAdd(name, shape))
                { errors.Add("A text frame lacks a distinct name in " + scope.Name + "."); }
            }
            foreach (var chain in scope.Value.EnumerateArray())
            {
                var root = chain.GetProperty("root").GetString() ?? "";
                if (!actual.Remove(root, out var shape)) { errors.Add("Missing text frame story " + root + "."); continue; }
                var box = shape.Element(Wps + "txbx");
                var paragraphs = box?.Element(W + "txbxContent")?.Elements(W + "p").Select(DocumentText.Read);
                if (paragraphs is null || !paragraphs.SequenceEqual(chain.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString()))
                    || shape.Element(Wps + "linkedTxbx") is not null)
                { errors.Add("Text frame story payload differs for " + root + "."); }
                var id = (int?)box?.Attribute("id");
                if (!chain.TryGetProperty("continuations", out var continuations))
                {
                    if (id is > 0) { errors.Add("Unexpected native link on independent text frame " + root + "."); }
                    continue;
                }
                if (id is not (> 0 and <= ushort.MaxValue) || !ids.Add((ushort)id.Value))
                { errors.Add("A linked story ID is missing, out of range or duplicated."); }
                var sequence = 0;
                foreach (var expectedName in continuations.EnumerateArray())
                {
                    sequence++;
                    var name = expectedName.GetString() ?? "";
                    if (!actual.Remove(name, out var continuation)) { errors.Add("Missing text frame " + name + "."); continue; }
                    var link = continuation.Element(Wps + "linkedTxbx");
                    if (link is null || (int?)link.Attribute("id") != id || (int?)link.Attribute("seq") != sequence || continuation.Element(Wps + "txbx") is not null)
                    { errors.Add("Text frame continuation binding differs for " + name + "."); }
                }
            }
            if (actual.Count != 0) { errors.Add("Unexpected text frames in " + scope.Name + "."); }
        }
        return errors;

        XElement? Header(string kind)
        {
            var matches = source.Body.Descendants(W + "sectPr").Elements(W + "headerReference")
                .Where(e => (string?)e.Attribute(W + "type") == kind).Select(e => (string?)e.Attribute(R + "id")).Distinct().ToArray();
            if (matches is not [string relationship])
            { errors.Add("Missing or ambiguous active header of type " + kind + "."); return null; }
            var part = DocumentPackage.RelatedPart(zip, source.Part, "header", relationship, errors, true);
            if (part is null) { return null; }
            using var stream = zip.GetEntry(part)!.Open();
            return XDocument.Load(stream).Root;
        }
    }

    private static string? FrameName(XElement shape)
        => (string?)shape.Element(Wps + "cNvPr")?.Attribute("name")
            ?? (string?)shape.Ancestors().FirstOrDefault(e => e.Name == Wp + "anchor" || e.Name == Wp + "inline")?.Element(Wp + "docPr")?.Attribute("name");

    private static (string Part, XElement Body)? ReadBody(ZipArchive zip, List<string> errors)
    {
        var part = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (part is null) { return null; }
        using var stream = zip.GetEntry(part)!.Open();
        var body = XDocument.Load(stream).Root?.Element(W + "body");
        if (body is null) { errors.Add("The main WordprocessingML body is missing."); return null; }
        return (part, body);
    }
}
