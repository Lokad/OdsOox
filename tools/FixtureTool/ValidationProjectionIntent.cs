using System.Globalization;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Interpret the generated lookup table without reading or calculating authored cell values.
internal sealed class ValidationProjectionIntent(int authoredSheets, XElement[] sheets, Func<int, XDocument?> worksheet, List<string> errors)
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private readonly Dictionary<int, ILookup<string, XElement>> cells = [];
    public Dictionary<int, HashSet<XElement>> UsedCells { get; } = [];

    public NameValue? Read(string operation, IReadOnlyList<NameValue> args, string caller, bool outsideProjection)
    {
        switch (operation)
        {
            case "_XLFN.SHEET" when args.Count == 0:
                return NameValue.Numeric(outsideProjection ? 0 : SheetIndex(caller) + 1);
            case "_XLFN.SHEET" when args is [{ Area: { Top: 1, Bottom: 1, Left: 1, Right: 1 } cell }]:
                var index = SheetIndex(cell.Sheet);
                return index >= 0 && index < authoredSheets ? NameValue.Numeric(index + 1) : NameValue.Failure("#REF!");
            case "&" when args is [{ Computation: { Operator: "text", Literal: { } text } }, { Number: { } number }]:
                return NameValue.Literal("text", text + number.ToString(CultureInfo.InvariantCulture));
            case "MOD" when args is [{ Number: >= 0 and { } number }, { Number: > 0 and { } divisor }]:
                return NameValue.Numeric(number % divisor);
            case "INT" when args is [{ Number: { } integer }]:
                return NameValue.Numeric(integer);
            case "INT" when args is [{ Computation: { Operator: "/", Arguments: [{ Number: >= 0 and { } dividend }, { Number: > 0 and { } divisor }] } }]:
                return NameValue.Numeric(dividend / divisor);
            case "INDEX" when args is [{ Area: { } area }, { Number: > 0 and { } row }, { Number: > 0 and { } column }]
                && row <= area.Bottom - area.Top + 1 && column <= area.Right - area.Left + 1:
                return Lookup(area, (int)row - 1, (int)column - 1);
            case "ADDRESS" when args is [{ Number: 1 }, { Number: 1 }, { Number: 1 }, { Boolean: true }, { Computation: { Operator: "text", Literal: { } helper } }]:
                return NameValue.Literal("text", "'" + helper.Replace("'", "''", StringComparison.Ordinal) + "'!$A$1");
            case "INDIRECT" when args is [{ Computation: { Operator: "text", Literal: { } address } }]:
                return new NamedReferenceFormula(address, caller, 1, 1, false, new(1, 1), (_, _) => NameValue.Failure("#NAME?"), errors).Read();
            case "_XLFN.MINIFS":
                return Minimum(args);
            default:
                return null;
        }
    }

    public bool IsFallback(NameArea area)
        => area is { Top: 1, Bottom: 1 } && area.Left == area.Right
            && CellAt(area.Sheet, area.Top, area.Left) is { } cell && (string?)cell.Attribute("t") == "e"
            && cell.Element(S + "f") is null && cell.Element(S + "v")?.Value == "#N/A";

    private NameValue Minimum(IReadOnlyList<NameValue> args)
    {
        if (args.Count < 3 || args.Count % 2 == 0 || args[0].Area is not { } target) { return NameValue.Failure("#VALUE!"); }
        var rows = target.Bottom - target.Top + 1;
        var columns = target.Right - target.Left + 1;
        var criteria = new (NameArea Area, Func<long, bool> Matches)[args.Count / 2];
        for (var i = 0; i < criteria.Length; i++)
        {
            if (args[i * 2 + 1].Area is not { } area || area.Sheet != target.Sheet || area.Bottom - area.Top + 1 != rows
                || area.Right - area.Left + 1 != columns || Criterion(args[i * 2 + 2]) is not { } match) { return NameValue.Failure("#VALUE!"); }
            criteria[i] = (area, match);
        }
        // Fixture expectations are deliberately bounded even if a mutation expands a defined name.
        if ((long)rows * columns > 65536) { return NameValue.Failure("#VALUE!"); }
        long? minimum = null;
        for (var column = 0; column < columns; column++)
        {
            for (var row = 0; row < rows; row++)
            {
                if (Lookup(target, row, column).Number is not { } ordinal) { return NameValue.Failure("#VALUE!"); }
                var matches = true;
                foreach (var (area, match) in criteria)
                {
                    if (Lookup(area, row, column).Number is not { } number) { return NameValue.Failure("#VALUE!"); }
                    matches &= match(number);
                }
                if (matches && (minimum is null || ordinal < minimum)) { minimum = ordinal; }
            }
        }
        return NameValue.Numeric(minimum ?? 0);
    }

    private static Func<long, bool>? Criterion(NameValue value)
    {
        if (value.Number is { } number) { return candidate => candidate == number; }
        if (value.Computation is not { Operator: "text", Literal: { Length: > 2 } condition }
            || !long.TryParse(condition.AsSpan(2), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var bound)) { return null; }
        return condition[..2] switch { "<=" => candidate => candidate <= bound, ">=" => candidate => candidate >= bound, _ => null };
    }

    private NameValue Lookup(NameArea area, int row, int column)
    {
        if (CellAt(area.Sheet, area.Top + row, area.Left + column) is not { } cell) { return NameValue.Failure("#REF!"); }
        if (cell.Element(S + "f") is { } formula)
        {
            if (!formula.Value.StartsWith("_xlfn.SHEET(", StringComparison.Ordinal)) { return NameValue.Failure("#VALUE!"); }
            return new NamedReferenceFormula(formula.Value, area.Sheet, 1, 1, false, new(1, 1), (_, _) => NameValue.Failure("#NAME?"), errors,
                (op, args) => op == "_XLFN.SHEET" ? Read(op, args, area.Sheet, false) : null).Read();
        }
        if ((string?)cell.Attribute("t") == "inlineStr" && cell.Element(S + "is")?.Element(S + "t") is { } text)
        { return NameValue.Literal("text", ContentExpectations.DecodeXstring(text.Value)); }
        return long.TryParse(cell.Element(S + "v")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? NameValue.Numeric(number) : NameValue.Failure("#VALUE!");
    }

    private XElement? CellAt(string sheet, int row, int column)
    {
        var index = SheetIndex(sheet);
        if (index < authoredSheets || (string?)sheets[index].Attribute("state") != "veryHidden") { return null; }
        if (!cells.TryGetValue(index, out var entries))
        {
            if (worksheet(index) is not { } doc) { return null; }
            entries = doc.Descendants(S + "c").ToLookup(n => (string?)n.Attribute("r") ?? "");
            cells.Add(index, entries);
        }
        var address = row.ToString(CultureInfo.InvariantCulture);
        while (column > 0) { column--; address = (char)('A' + column % 26) + address; column /= 26; }
        var matching = entries[address];
        var cell = matching.FirstOrDefault();
        if (cell is null || matching.Skip(1).Any()) { return null; }
        if (!UsedCells.TryGetValue(index, out var used)) { used = []; UsedCells.Add(index, used); }
        used.Add(cell);
        return cell;
    }

    private int SheetIndex(string name) => Array.FindIndex(sheets, sheet => string.Equals((string?)sheet.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
}
