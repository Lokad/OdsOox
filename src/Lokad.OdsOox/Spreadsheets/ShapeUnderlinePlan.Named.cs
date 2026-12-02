using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class ShapeUnderlinePlan
{
    private sealed class NamedShapeUnderlines(IMemoryBudget budget, ConversionContext context) : IDisposable
    {
        private Dictionary<string, StyleUse>? aliases;
        private Dictionary<string, StyleUse>? owners;
        private IMemoryReservation? memory;
        private string? alias, parent;
        private bool hasUnderline, automatic, disabled, checkedStyles;

        public bool HasAliases => !disabled && aliases is not null;

        public void ObserveContentStyles(XmlReader reader)
        {
            if (disabled) { return; }
            if (reader.Depth <= 2) { FinishAlias(); }
            if (reader.Depth == 1)
            {
                automatic = Is(reader, Office, "automatic-styles");
                disabled = Is(reader, Office, "styles");
            }
            else if (automatic && reader.Depth == 2 && IsGraphicStyle(reader))
            {
                parent = reader.GetAttribute("parent-style-name", Style);
                alias = parent is null ? null : reader.GetAttribute("name", Style);
            }
            else if (alias is not null && reader.Depth == 3 && Is(reader, Style, "text-properties"))
            {
                hasUnderline |= reader.GetAttribute("text-underline-style", Style) is not null
                    || reader.GetAttribute("text-underline-type", Style) is not null
                    || reader.GetAttribute("text-underline-width", Style) is not null
                    || reader.GetAttribute("text-underline-color", Style) is not null;
            }
        }

        public StyleUse? ObserveUse(string name)
        {
            if (!HasAliases) { return null; }
            Share(name);
            return aliases is not null && aliases.TryGetValue(name, out var owner) ? owner : null;
        }

        public void CompleteContent()
        {
            if (!HasAliases || owners is null || !owners.Values.Any(owner => owner is { Used: true, Shared: false })) { Clear(); }
        }

        public bool IsQualified(string name) => checkedStyles && owners is not null
            && owners.TryGetValue(name, out var owner) && owner is { Candidate: true, Shared: false, Used: true };

        public async Task CheckAsync(OdfPackage package)
        {
            var styleOwners = owners;
            if (styleOwners is null) { return; }
            // This read only checks ownership. The usual parse reports XML, package and style diagnostics in order.
            var probe = new ConversionContext(UnsupportedContentHandling.Strict, QuietDiagnostics.Instance, context.CancellationToken);
            try { checkedStyles = await package.ReadNestedPartAsync("styles.xml", probe, ReadNamedStylesAsync).ConfigureAwait(false); }
            catch (ConversionException error) when (error.Failure == ConversionFailure.InvalidInput)
            {
                // Only the normal parser diagnoses invalid source in document order.
            }
            catch (ConversionException error) when (error.Failure == ConversionFailure.ResourceLimit)
            {
                var part = context.Part;
                context.Part = error.Diagnostic.Part;
                try { context.Fail(error.Failure, error.Diagnostic.Code, error.Diagnostic.Message); }
                finally { context.Part = part; }
                throw;
            }
            if (!checkedStyles || !styleOwners.Values.Any(owner => owner is { Candidate: true, Used: true, Shared: false })) { Clear(); }
        }

        private async Task<bool> ReadNamedStylesAsync(XmlPart xml)
        {
            var named = false;
            StyleUse? definition = null;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (reader.Depth == 0 && !Is(reader, Office, "document-styles")) { return false; }
                if (reader.Depth == 1) { named = Is(reader, Office, "styles"); }
                if (reader.Depth <= 2) { definition = null; }
                if (IsGraphicStyle(reader))
                {
                    Share(reader.GetAttribute("parent-style-name", Style));
                    if (named && reader.Depth == 2 && reader.GetAttribute("name", Style) is { } name
                        && owners is not null && owners.TryGetValue(name, out var owner) && owner is { Used: true, Shared: false })
                    {
                        if (owner.DeclarationSeen) { owner.Shared = true; }
                        else { owner.DeclarationSeen = true; definition = owner; }
                    }
                }
                else if (definition is not null && reader.Depth == 3 && Is(reader, Style, "text-properties"))
                {
                    if (definition.TextPropertiesSeen) { definition.Shared = true; }
                    definition.TextPropertiesSeen = true;
                    definition.Candidate = reader.GetAttribute("text-underline-width", Style) == "bold"
                        && reader.GetAttribute("text-underline-style", Style) == "solid"
                        && reader.GetAttribute("text-underline-type", Style) is null or "single"
                        && reader.GetAttribute("text-underline-color", Style) is { } color && IsUnderlineColor(color);
                }
                else if (reader.NamespaceURI == Draw || Is(reader, Office, "annotation"))
                { ShareReference(reader.GetAttribute("style-name", Draw)); }
                else if (Is(reader, Style, "map")) { ShareReference(reader.GetAttribute("apply-style-name", Style)); }
            }
            return true;
        }

        private void FinishAlias()
        {
            if (alias is not null && parent is not null)
            {
                var bytes = checked((memory?.Bytes ?? 0) + 512 + 4L * (alias.Length + (long)parent.Length));
                if (memory is null) { memory = context.Reserve(budget, bytes); }
                else { context.Grow(memory, bytes); }
                if (!(owners ??= new(StringComparer.Ordinal)).TryGetValue(parent, out var owner))
                { owners.Add(parent, owner = new() { Shared = hasUnderline }); }
                else { owner.Shared = true; }
                if (!(aliases ??= new(StringComparer.Ordinal)).TryAdd(alias, owner))
                { owner.Shared = true; aliases[alias].Shared = true; }
            }
            alias = parent = null;
            hasUnderline = false;
        }

        private void Share(string? name)
        {
            if (name is not null && owners is not null && owners.TryGetValue(name, out var owner)) { owner.Shared = true; }
        }

        private void ShareReference(string? name)
        {
            Share(name);
            if (name is not null && aliases is not null && aliases.TryGetValue(name, out var owner)) { owner.Shared = true; }
        }

        private static bool IsGraphicStyle(XmlReader reader) => Is(reader, Style, "style") && reader.GetAttribute("family", Style) == "graphic";
        private static bool Is(XmlReader reader, string ns, string local) => reader.NamespaceURI == ns && reader.LocalName == local;
        private void Clear()
        {
            aliases = owners = null;
            memory?.Dispose();
            memory = null;
        }

        public void Dispose() => Clear();

        private sealed class QuietDiagnostics : IConversionDiagnosticSink
        {
            public static QuietDiagnostics Instance { get; } = new();
            public void Report(ConversionDiagnostic diagnostic) { }
        }
    }
}
