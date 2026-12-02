using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class DocumentRevisions
{
    private bool sawList;
    private string? previousRootListStyle;
    private bool hasListContinuation;
    private bool hasOpenEndedSuffix;
    private RestartScope restartScope;
    private OpenRestart? continuationCandidate;

    public (int Count, bool Continues) HistoricalRestartSuffix(XmlSourcePosition anchor, int start, int current)
        => !hasListContinuation && numberedPoints.TryGetValue(anchor, out var point)
            && (long)start + point.HistoricalCount <= int.MaxValue
            // A restart equal to the next current value can reuse the original native
            // instance. That instance would have a different count after rejection.
            && point.HistoricalBoundaryStart != (long)current + point.HistoricalCount
                ? (point.HistoricalCount, point.HistoricalContinuation) : default;

    // Observe the existing root-list grammar before the document write. Keep only the
    // restart point and length of a simple suffix, not a second list or paragraph model.
    public void ObserveNumberedRestartScope(XmlPart xml, int rootListDepth, bool liveList)
    {
        if (!observed || hasListContinuation) { return; }
        var reader = xml.Reader;
        if (liveList)
        {
            var continuation = reader.GetAttribute("continue-numbering", OdfPackage.Text);
            // The first list may use Writer's default continue flag without a predecessor.
            var root = reader.Depth == rootListDepth;
            var style = reader.GetAttribute("style-name", OdfPackage.Text);
            var target = reader.GetAttribute("continue-list", OdfPackage.Text);
            var continuationRoot = root && target is not null && continuationCandidate is { } candidate
                && target == candidate.Identity && style == candidate.ListStyle ? continuationCandidate : null;
            var linked = target is not null
                || sawList && continuation is not (null or "false" or "0")
                    && (!root || style is null || previousRootListStyle is null || style == previousRootListStyle);
            if (linked && continuationRoot is null && (!root || hasOpenEndedSuffix))
            { hasListContinuation = true; return; }
            sawList = true;
            if (root)
            {
                previousRootListStyle = style;
                restartScope = new()
                {
                    Active = !reader.IsEmptyElement && xml.FirstUnsupportedAttribute(
                        (OdfPackage.Text, "style-name"), (OdfPackage.Text, "continue-numbering"),
                        (OdfPackage.Text, "continue-list"), (Xml, "id")) is null,
                    Linked = linked, ExtendsRestart = continuationRoot is not null,
                    Anchor = continuationRoot?.Anchor ?? default,
                    Style = continuationRoot?.ParagraphStyle,
                    ListStyle = style,
                    Identity = reader.GetAttribute("id", Xml)
                };
                if (continuationRoot is not null) { continuationCandidate = null; }
                if (linked && !restartScope.Active) { RejectScope(); }
                return;
            }
        }
        if (!restartScope.Active) { return; }
        if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rootListDepth)
        {
            if (restartScope.Linked && (!restartScope.ExtendsRestart || restartScope.Count == 0)) { RejectScope(); }
            else { SaveSuffix(); restartScope = default; }
        }
        else if (reader.NodeType == XmlNodeType.Element)
        {
            var depth = reader.Depth - rootListDepth;
            if (depth == 1 && xml.Is(OdfPackage.Text, "list-item") && !reader.IsEmptyElement
                && xml.FirstUnsupportedAttribute((OdfPackage.Text, "start-value")) is null)
            {
                var start = reader.GetAttribute("start-value", OdfPackage.Text);
                if (start is not null)
                {
                    if (restartScope.ExtendsRestart || restartScope.Count == 0 && !restartScope.Linked
                        || !int.TryParse(start.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                        || value < 0)
                    { RejectScope(); return; }
                    restartScope.BoundaryStart = value;
                }
                else if (restartScope.Linked && !restartScope.ExtendsRestart) { RejectScope(); return; }
                restartScope.Paragraph = false;
                restartScope.Item = true;
            }
            else if (depth == 2 && restartScope.Item && !restartScope.Paragraph
                && xml.Is(OdfPackage.Text, "p") && !reader.IsEmptyElement
                && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null)
            {
                var style = reader.GetAttribute("style-name", OdfPackage.Text);
                if (restartScope.BoundaryStart is null && (restartScope.ExtendsRestart || restartScope.Count != 0)
                    && style != restartScope.Style) { RejectScope(); return; }
                var position = xml.ParagraphPosition;
                restartScope.Style = style;
                restartScope.Position = position;
                restartScope.Paragraph = true;
            }
            else if (depth != 3 || !restartScope.Paragraph || !xml.Is(OdfPackage.Text, "change")
                || restartScope.BoundaryStart is not null || restartScope.ExtendsRestart || restartScope.Count != 0 || restartScope.HasPoint)
            { RejectScope(); }
            else { restartScope.HasPoint = true; }
        }
        else if (reader.NodeType == XmlNodeType.EndElement)
        {
            if (reader.Depth == rootListDepth + 2)
            {
                if (restartScope.HasPoint && !numberedPoints.ContainsKey(restartScope.Position))
                { RejectScope(); return; }
                if (restartScope.BoundaryStart is null && (restartScope.ExtendsRestart || restartScope.HasPoint || restartScope.Count != 0))
                {
                    if (restartScope.Count == 0 && !restartScope.ExtendsRestart) { restartScope.Anchor = restartScope.Position; }
                    restartScope.Count = checked(restartScope.Count + 1);
                }
                restartScope.HasPoint = false;
            }
            else if (reader.Depth == rootListDepth + 1)
            {
                if (!restartScope.Paragraph) { RejectScope(); }
                else if (restartScope.BoundaryStart is not null) { SaveSuffix(); restartScope = default; }
                else { restartScope.Item = false; }
            }
        }

        void SaveSuffix()
        {
            if (restartScope.Count == 0) { return; }
            // The paragraph anchor already has an admitted entry for its change point.
            var point = numberedPoints[restartScope.Anchor];
            numberedPoints[restartScope.Anchor] = point with
            {
                HistoricalCount = restartScope.ExtendsRestart ? checked(point.HistoricalCount + restartScope.Count) : restartScope.Count,
                HistoricalBoundaryStart = restartScope.BoundaryStart,
                HistoricalContinuation = restartScope.ExtendsRestart
            };
            if (!restartScope.ExtendsRestart)
            {
                // Only one history can be in flight during the write. A second numbered
                // deletion before a continuation would make that pair ambiguous.
                continuationCandidate = null;
                if (!hasOpenEndedSuffix && restartScope.BoundaryStart is null
                    && restartScope.Identity is { Length: > 0 } id && restartScope.ListStyle is { Length: > 0 } listStyle)
                {
                    Admit(256 + (id.Length + (long)listStyle.Length + (restartScope.Style?.Length ?? 0)) * 4);
                    continuationCandidate = new(restartScope.Anchor, id, listStyle, restartScope.Style);
                }
            }
            hasOpenEndedSuffix |= restartScope.BoundaryStart is null;
        }

        void RejectScope()
        {
            hasListContinuation |= restartScope.Linked;
            restartScope = default;
        }
    }

    private struct RestartScope
    {
        public bool Active;
        public bool Item;
        public int? BoundaryStart;
        public bool Linked;
        public bool ExtendsRestart;
        public bool Paragraph;
        public bool HasPoint;
        public string? Style;
        public string? ListStyle;
        public string? Identity;
        public XmlSourcePosition Position;
        public XmlSourcePosition Anchor;
        public int Count;
    }

    private readonly record struct OpenRestart(XmlSourcePosition Anchor, string Identity, string ListStyle, string? ParagraphStyle);
}
