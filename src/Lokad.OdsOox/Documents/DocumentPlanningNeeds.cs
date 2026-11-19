namespace Lokad.OdsOox;

// Collected during the identity pass, without retaining source nodes or style names.
// Observe omitted subtrees too: their fields/declarations still require source validation.
internal sealed class DocumentPlanningNeeds
{
    public bool Variables { get; private set; }
    public bool Regions { get; private set; }
    public bool Lists { get; private set; }
    public bool TextBoxes { get; private set; }
    public bool TextBoxChains { get; private set; }
    public bool PageSequence { get; private set; }

    public void Observe(XmlPart xml)
    {
        Variables |= DocumentVariables.IsContainer(xml) || DocumentVariables.IsField(xml);
        Regions |= xml.Reader.NamespaceURI == OdfPackage.Text
            && xml.Reader.LocalName is "section" or "table-of-content" or "index-title" or "index-body";
        Lists |= xml.Is(OdfPackage.Text, "list");
        PageSequence |= xml.Reader.Depth == 3 && xml.Is(OdfPackage.Text, "page-sequence");
        if (xml.Is(OdtGraphicStyleReader.Draw, "text-box"))
        {
            TextBoxes = true;
            TextBoxChains |= xml.Reader.GetAttribute("chain-next-name", OdtGraphicStyleReader.Draw) is not null;
        }
    }
}
