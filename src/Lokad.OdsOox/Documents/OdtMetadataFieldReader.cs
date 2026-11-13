namespace Lokad.OdsOox;

internal sealed class OdtMetadataFieldReader(DocumentProperties properties, DocumentTemporalStyles temporal, bool stylesDocument, ConversionContext context)
{
    public static bool IsField(string name) => name is "title" or "subject" or "description" or "keywords" or "initial-creator" or "creator" or "printed-by"
        or "creation-date" or "creation-time" or "modification-date" or "modification-time" or "print-date" or "print-time" or "editing-cycles" or "editing-duration" or "user-defined";

    public WordField? Read(XmlPart xml)
    {
        var reader = xml.Reader; var kind = reader.LocalName;
        var locked = reader.GetAttribute("fixed", OdfPackage.Text) is { } fixedValue && DocumentTemporalStyles.Boolean(fixedValue, context);
        var prefix = kind switch
        {
            "title" => "TITLE", "subject" => "SUBJECT", "description" => "COMMENTS", "keywords" => "KEYWORDS", "initial-creator" => "AUTHOR", "creator" => "LASTSAVEDBY",
            "creation-date" or "creation-time" => "CREATEDATE", "modification-date" or "modification-time" => "SAVEDATE", "print-date" or "print-time" => "PRINTDATE",
            "editing-cycles" => "REVNUM", "printed-by" => properties.PrintedByPrefix, _ => null
        };
        TemporalStyle? style = null;
        if (kind == "user-defined")
        {
            xml.CheckAttributes((OdfPackage.Text, "fixed"), (OdfPackage.Text, "name"), (OdtStyleReader.Style, "data-style-name"),
                (OdfPackage.Office, "boolean-value"), (OdfPackage.Office, "date-value"), (OdfPackage.Office, "time-value"), (OdfPackage.Office, "value"), (OdfPackage.Office, "string-value"));
            var count = 0;
            foreach (var type in new[] { "boolean", "date", "time", "value", "string" })
            {
                var attribute = type == "value" ? type : type + "-value";
                if (reader.GetAttribute(attribute, OdfPackage.Office) is not { } value) { continue; } count++;
                if (type == "boolean") { DocumentTemporalStyles.Boolean(value, context); }
                else if (type == "date" && !TemporalFieldValues.Valid(value, false) || type == "time" && !TemporalFieldValues.Duration(value, context.CancellationToken, out _)
                    || type == "value" && !DocumentProperties.ValidDouble(value)) { context.Invalid("A user-defined field has an invalid typed value."); }
            }
            if (count > 1) { context.Invalid("A user-defined field has conflicting typed values."); }
            var property = properties.FindCustom(reader.GetAttribute("name", OdfPackage.Text));
            style = temporal.Find(reader.GetAttribute("data-style-name", OdtStyleReader.Style), stylesDocument);
            if (property is null || !property.Mapped) { return null; }
            if (style is not null && property.Type != "filetime")
            { context.Unsupported("This custom field data format has no qualified mapping; its cached display is retained."); return null; }
            prefix = properties.CustomPrefix(property.Name);
        }
        else if (kind.EndsWith("-date", StringComparison.Ordinal) || kind.EndsWith("-time", StringComparison.Ordinal))
        {
            var time = kind.EndsWith("-time", StringComparison.Ordinal); var attribute = time ? "time-value" : "date-value";
            xml.CheckAttributes((OdfPackage.Text, "fixed"), (OdfPackage.Text, attribute), (OdtStyleReader.Style, "data-style-name"));
            if (reader.GetAttribute(attribute, OdfPackage.Text) is { } value && !TemporalFieldValues.Valid(value, time)) { context.Invalid("A metadata field has an invalid XML date/time value."); }
            style = temporal.Find(reader.GetAttribute("data-style-name", OdtStyleReader.Style), stylesDocument);
        }
        else if (kind == "editing-duration")
        {
            xml.CheckAttributes((OdfPackage.Text, "fixed"), (OdfPackage.Text, "duration"), (OdtStyleReader.Style, "data-style-name"));
            if (reader.GetAttribute("duration", OdfPackage.Text) is { } duration && !TemporalFieldValues.Duration(duration, context.CancellationToken, out _)) { context.Invalid("The editing-duration field value is invalid."); }
            context.Unsupported("Editing-duration field formatting has no qualified native mapping; its cached display is retained."); return null;
        }
        else { xml.CheckAttributes((OdfPackage.Text, "fixed")); }
        if (style?.Mapped == false) { return null; }
        if (prefix is null) { context.Unsupported("The metadata field has no source property destination; its cached display is retained."); return null; }
        return new(properties.Instruction(prefix, style), locked) { Run = style?.Run ?? WordStyleFormat.Empty.Run };
    }
}
