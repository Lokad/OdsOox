using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class FileSharingExpectations
{
    public static IReadOnlyList<string> Check(XDocument workbook, JsonElement intent)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var errors = new List<string>();
        var nodes = workbook.Root?.Elements(s + "fileSharing").ToArray() ?? [];
        if (nodes.Length > 1) { errors.Add("Workbook file sharing is duplicated."); return errors; }
        var sharing = nodes.SingleOrDefault();
        var flag = (string?)sharing?.Attribute("readOnlyRecommended") ?? "false";
        if (flag is not ("0" or "1" or "true" or "false")) { errors.Add("The read-only recommendation flag is invalid."); }
        if ((flag is "1" or "true") != intent.GetProperty("readOnlyRecommended").GetBoolean())
        { errors.Add("Workbook read-only recommendation differs."); }
        var verifier = (string?)sharing?.Attribute("reservationPassword");
        if (intent.TryGetProperty("modifyPassword", out var password))
        {
            if (verifier is not { Length: 4 } || !ushort.TryParse(verifier, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hash)
                || hash != LegacyVerifier(password.GetString() ?? "")) { errors.Add("Workbook password-to-modify verifier differs."); }
            if ((string?)sharing?.Attribute("userName") != "Unknown")
            { errors.Add("The legacy verifier needs a neutral reservation identity for the Office profile."); }
        }
        else if (verifier is not null) { errors.Add("Workbook acquired a password-to-modify verifier."); }
        else if (sharing?.Attribute("userName") is not null) { errors.Add("A password-free recommendation acquired a reservation identity."); }
        if (sharing?.Attributes().Any(a => a.Name.LocalName is "algorithmName" or "hashValue" or "saltValue" or "spinCount") == true)
        { errors.Add("Workbook acquired unrequested file-sharing identity or password parameters."); }
        return errors;
    }

    // Independent fixture verifier for ASCII passwords under the legacy XLSX
    // fileSharing/sheetProtection algorithm. Runtime conversion only preserves the stored value.
    public static ushort LegacyVerifier(string password)
    {
        if (password.Length == 0 || password.Any(c => c > 127)) { throw new ArgumentException("A nonempty ASCII fixture password is required.", nameof(password)); }
        var verifier = 0;
        foreach (var (character, index) in password.Select((c, i) => (c, i + 1)))
        {
            var rotated = character << (index % 15);
            verifier ^= (rotated & 0x7fff) | (rotated >> 15);
        }
        return (ushort)(verifier ^ password.Length ^ 0xce4b);
    }
}
