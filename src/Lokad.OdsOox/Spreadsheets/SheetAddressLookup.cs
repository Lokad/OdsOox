using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class SheetAddressLookup
{
    public const string SheetPrefix = "_OdsOoxAddressSheets";
    public const string PositionsName = "_OdsOox.AddressSheetPositions";
    public const string QualifiersName = "_OdsOox.AddressSheetQualifiers";
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static async Task WriteAsync(XmlWriter writer, IReadOnlyList<string> sheets, int count,
        ConversionContext context, GeneratedSheetIndices? indices)
    {
        await writer.WriteStartElementAsync(null, "worksheet", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "sheetData", Main).ConfigureAwait(false);
        for (var index = 0; index < count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var row = (index + 1).ToString(CultureInfo.InvariantCulture);
            var sheet = OpenFormula.QuoteSheet(sheets[index]);
            var source = "A" + row;
            await writer.WriteStartElementAsync(null, "row", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, row).ConfigureAwait(false);
            // A whole-sheet reference survives deletion of a particular cell, row or column.
            // A deleted sheet contributes zero so that the remaining positions still match.
            await FormulaCell(source, $"IFERROR(_xlfn.SHEET({sheet}!$A:$XFD),0)", "n", row).ConfigureAwait(false);
            if (indices is not null) { await indices.WriteCellAsync(writer, index + 1).ConfigureAwait(false); }
            await FormulaCell("C" + row, OpenFormula.SheetQualifierExpression(source), "str", null).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (indices is not null) { await indices.WriteRemainingRowsAsync(writer, count).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        async Task FormulaCell(string address, string formula, string type, string? value)
        {
            await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "t", null, type).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "f", Main).ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, formula).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (value is not null) { await writer.WriteElementStringAsync(null, "v", Main, value).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

}

internal sealed partial class OpenFormula
{
    internal static string SheetQualifierExpression(string source)
    {
        var scope = new LetScope("_xlpm.sa.", false);
        var formula = scope.Bind("form", $"_xlfn.FORMULATEXT({source})");
        // Isolate the reference inside IFERROR(SHEET(reference),0). The final
        // sheet separator follows any periods or exclamation marks in its name.
        var reference = scope.Bind("ref", $"MID(_xlfn.TEXTBEFORE({formula},CHAR(41),-2),FIND(CHAR(40),{formula},FIND(CHAR(40),{formula})+1)+1,32767)");
        var dot = scope.Bind("dot", $"IFERROR(_xlfn.TEXTBEFORE({reference},\".\",-1),\"\")");
        var bang = scope.Bind("bang", $"IFERROR(_xlfn.TEXTBEFORE({reference},\"!\",-1),\"\")");
        var name = scope.Bind("name", $"IF(LEN({dot})>LEN({bang}),{dot},{bang})");
        var excel = scope.Bind("excel", $"LEFT({name},1)<>\"$\"");
        var plain = scope.Bind("plain", $"IF(LEFT({name},1)=\"'\",SUBSTITUTE(MID({name},2,LEN({name})-2),\"''\",\"'\"),{name})");

        // Calc tests the low byte of each UTF-16 code unit for reference-like names.
        // The parallel ASCII text keeps their positions for the row and column tests.
        const string character = "_xlpm.sa.character";
        const string unit = "_xlpm.sa.unit";
        const string code = "_xlpm.sa.code";
        var characters = $"_xlfn.REGEXEXTRACT({plain},\"[\\s\\S]\",1)";
        var points = scope.Bind("points", $"IF({excel},{Map(characters, character, $"_xlfn.UNICODE({character})")},65)");
        var high = LowByte($"MOD(55296+INT(({unit}-65536)/1024),256)");
        var low = LowByte($"MOD({unit},256)");
        var shape = scope.Bind("shape", Join(Map(points, unit, $"IF({unit}>65535,{high},\"\")&{low}")));
        var ascii = scope.Bind("ascii", Join(Map(points, code, $"IF({code}>65535,\"~~\",_xlfn.UNICHAR(IF({code}<128,{code},126)))")));
        var letters = scope.Bind("letters", $"IF({excel},LEN(_xlfn.REGEXREPLACE({shape},\"[0-9]+\\z\",\"\")),0)");
        var row = scope.Bind("row", $"IF({excel},IFERROR(--_xlfn.REGEXEXTRACT(MID({ascii},{letters}+1,31),\"^[0-9]+\"),0),0)");
        var maxRows = SheetGeometry.MaxRows.ToString(CultureInfo.InvariantCulture);
        var a1 = scope.Bind("aone", $"IF({excel},AND({Test(shape, "^[A-Za-z]{1,3}[0-9]+\\z")}," +
            $"OR({letters}<3,{Test(ascii, "^[A-Wa-w]|^[Xx][A-Ea-e]|^[Xx][Ff][A-Ca-c]")}),{row}>0,{row}<={maxRows}),FALSE())");
        var r1c1 = scope.Bind("rone", $"IF({excel},AND({Test(ascii, "^[RrCc]")},{Test($"MID({shape},2,1)", "[0-9]")}),FALSE())");

        // These punctuation marks and combining characters are admitted by Calc's identifier parser.
        const string start = """\p{L}_\x{3008}-\x{300F}\x{2018}\x{2019}\x{201C}\x{201D}""";
        const string continuation = """\p{N}\p{Mn}\p{Mc}\x{00B7}\x{0387}\x{055F}\x{05F4}\x{2027}\x{30FB}\x{FE13}\x{FE55}\x{FF1A}\x{FF65}""";
        var legal = $"AND({Test(plain, $"^[{start}][{start}{continuation}]*\\z")},NOT(EXACT({plain},\"TRUE\")),NOT(EXACT({plain},\"FALSE\")),NOT({a1}),NOT({r1c1}))";
        var normalized = $"IF({legal},{plain},\"'\"&SUBSTITUTE({plain},\"'\",\"''\")&\"'\")";
        var qualifier = scope.Finish($"IF({excel},\"$\"&{normalized},{name})&\".\"", logical: false, out _);
        return $"IF({source}=0,\"\",{qualifier})";

        string Join(string expression) => $"IF({excel},_xlfn.TEXTJOIN(\"\",TRUE(),{expression}),\"\")";
        static string Map(string values, string name, string expression) => $"_xlfn.MAP({values},_xlfn.LAMBDA({name},{expression}))";
        static string LowByte(string value) => $"_xlfn.UNICHAR(IF({value}=0,126,{value}))";
        static string Test(string value, string pattern) => $"_xlfn.REGEXTEST({value},\"{pattern}\")";
    }
}
