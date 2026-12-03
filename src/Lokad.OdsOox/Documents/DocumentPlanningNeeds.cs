namespace Lokad.OdsOox;

[Flags]
internal enum FieldRefreshNeeds { None = 0, ManualCache = 1, Unqualified = 2, IndependentLive = 4 }

// Collected during the identity pass, without retaining source nodes or style names.
// Observe omitted subtrees too: their fields/declarations still require source validation.
internal sealed class DocumentPlanningNeeds
{
    private bool inTopLevelSection;
    private bool inNestedSection;

    public bool Variables { get; private set; }
    public bool Regions { get; private set; }
    public bool NonBodyParagraphs { get; private set; }
    public bool Lists { get; private set; }
    public bool TextBoxes { get; private set; }
    public bool HasTableOrDrawing { get; private set; }
    public bool TextBoxChains { get; private set; }
    public bool PageSequence { get; private set; }
    public bool NamedIndexSources { get; private set; }
    public bool MixedIndexSources { get; private set; }
    public bool IndexEntryTemplates { get; private set; }
    public bool CheckFieldRefresh { private get; set; }
    public FieldRefreshNeeds FieldRefresh { get; private set; }
    public bool CheckHiddenTextPrinting { private get; set; }
    public bool HasHiddenText { get; private set; }
    public bool CheckFormControlPrinting { private get; set; }
    public bool CheckPlaceholderPrinting { private get; set; }
    public bool HasFormControls { get; private set; }
    public bool HasTextPlaceholders { get; private set; }

    public void Observe(XmlPart xml, bool bodyStory)
    {
        var variable = DocumentVariables.IsField(xml);
        Variables |= DocumentVariables.IsContainer(xml) || variable;
        Regions |= xml.Reader.NamespaceURI == OdfPackage.Text
            && xml.Reader.LocalName is "section" or "table-of-content" or "index-title" or "index-body";
        if (xml.Is(OdfPackage.Text, "table-of-content-source"))
        {
            var value = xml.Reader.GetAttribute("use-index-source-styles", OdfPackage.Text);
            if (OdfLexical.TryBoolean(value.AsSpan().Trim(), out var enabled) && enabled)
            {
                NamedIndexSources = true;
                var heading = xml.Reader.GetAttribute("use-outline-level", OdfPackage.Text);
                MixedIndexSources |= heading is null || OdfLexical.TryBoolean(heading.AsSpan().Trim(), out var outline) && outline;
            }
        }
        IndexEntryTemplates |= xml.Is(OdfPackage.Text, "table-of-content-entry-template");
        Lists |= xml.Is(OdfPackage.Text, "list");
        HasTableOrDrawing |= xml.Reader.NamespaceURI is OdfPackage.Table or OdtGraphicStyleReader.Draw;
        switch (xml.Reader.Depth)
        {
            case 3:
                inTopLevelSection = xml.Is(OdfPackage.Text, "section");
                inNestedSection = false;
                break;
            case 4:
                inNestedSection = inTopLevelSection && xml.Is(OdfPackage.Text, "section");
                break;
        }
        NonBodyParagraphs |= xml.Is(OdfPackage.Text, "h")
            || xml.Is(OdfPackage.Text, "p") && xml.Reader.Depth != 3 && !(inTopLevelSection && xml.Reader.Depth == 4)
                && !(inNestedSection && xml.Reader.Depth == 5);
        PageSequence |= xml.Reader.Depth == 3 && xml.Is(OdfPackage.Text, "page-sequence");
        if (CheckFieldRefresh) { FieldRefresh |= ObserveFieldRefresh(xml, bodyStory); }
        if (CheckHiddenTextPrinting && !HasHiddenText && xml.Reader.NamespaceURI == OdfPackage.Text)
        {
            HasHiddenText = xml.Reader.LocalName is "hidden-text" or "hidden-paragraph"
                || variable && OdtVariableFieldReader.IsDisplayHidden(xml.Reader, xml.Reader.GetAttribute("display", OdfPackage.Text));
        }
        if (CheckFormControlPrinting) { HasFormControls |= xml.Is(OdtGraphicStyleReader.Draw, "control"); }
        if (CheckPlaceholderPrinting) { HasTextPlaceholders |= xml.Is(OdfPackage.Text, "placeholder"); }
        if (xml.Is(OdtGraphicStyleReader.Draw, "text-box"))
        {
            TextBoxes = true;
            TextBoxChains |= xml.Reader.GetAttribute("chain-next-name", OdtGraphicStyleReader.Draw) is not null;
        }
    }

    private static FieldRefreshNeeds ObserveFieldRefresh(XmlPart xml, bool bodyStory)
    {
        var reader = xml.Reader;
        if (reader.NamespaceURI != OdfPackage.Text)
        {
            return reader.NamespaceURI == OdfPackage.Table && reader.LocalName is "table-cell" or "covered-table-cell"
                && reader.GetAttribute("formula", OdfPackage.Table) is not null ? FieldRefreshNeeds.Unqualified : FieldRefreshNeeds.None;
        }
        var name = reader.LocalName;
        switch (name)
        {
            case "bookmark-ref" when reader.GetAttribute("reference-format", OdfPackage.Text) == "text":
            case "sequence-ref" when reader.GetAttribute("reference-format", OdfPackage.Text) == "value":
            case "variable-set" or "variable-get" or "sequence":
                return bodyStory ? FieldRefreshNeeds.ManualCache : FieldRefreshNeeds.Unqualified;
            case "bookmark-ref" or "sequence-ref" or "note-ref" or "reference-ref" or "chapter" or "expression"
                or "conditional-text" or "hidden-text" or "hidden-paragraph" or "table-formula" or "variable-input" or "user-field-input":
                return FieldRefreshNeeds.Unqualified;
            case "user-field-get" or "page-count":
                return FieldRefreshNeeds.IndependentLive;
            default:
                if (name is "page-number" or "date" or "time" || OdtMetadataFieldReader.IsField(name))
                {
                    var fixedValue = reader.GetAttribute("fixed", OdfPackage.Text);
                    if (!OdfLexical.TryBoolean(fixedValue.AsSpan().Trim(), out var locked) || !locked) { return FieldRefreshNeeds.IndependentLive; }
                }
                return FieldRefreshNeeds.None;
        }
    }
}
