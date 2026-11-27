using System.Globalization;

namespace Lokad.OdsOox.FixtureTool;

internal readonly record struct NameArea(string Sheet, int Top, int Left, int Bottom, int Right);
internal readonly record struct NameCell(int Row, int Column);
internal sealed record NameComputation(string Operator, IReadOnlyList<NameValue> Arguments, string? Literal);
internal readonly record struct NameValue(long? Number, bool? Boolean, NameArea? Area, string? Error, NameComputation? Computation)
{
    public static NameValue Numeric(long value) => new(value, null, null, null, null);
    public static NameValue Logical(bool value) => new(null, value, null, null, null);
    public static NameValue Reference(NameArea value) => new(null, null, value, null, null);
    public static NameValue Failure(string code) => new(null, null, null, code, null);
    public static NameValue Expression(string op, IReadOnlyList<NameValue> arguments) => new(null, null, null, null, new(op, arguments, null));
    public static NameValue Literal(string kind, string value) => new(null, null, null, null, new(kind, [], value));
}

// Development-only symbolic reader for the fixture's native reference expressions.
// It never reads cell values or calculates the workbook. Reference bounds, caller
// coordinates and native guard predicates are checked independently of the writer.
internal sealed class NamedReferenceFormula(string text, string sheet, int row, int column, bool inDefinition, NameCell origin,
    Func<string, string?, NameValue> name, List<string> errors, Func<string, IReadOnlyList<NameValue>, NameValue?>? projection = null)
{
    private static readonly string[] FormulaErrors = ["#DIV/0!", "#N/A", "#NAME?", "#NULL!", "#NUM!", "#REF!", "#VALUE!"];
    private int position;
    private int depth;
    private readonly List<string> parameters = [];

    public NameValue Read()
    {
        try
        {
            var value = Expression(); Space();
            if (position != text.Length) { throw new FormatException(); }
            return value;
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        { errors.Add("A named expression is outside the independent reference-reader grammar."); return NameValue.Failure("#VALUE!"); }
    }

    private NameValue Expression()
    {
        var left = Concatenation();
        foreach (var op in new[] { "<=", ">=", "<>", "=", "<", ">" })
        {
            if (!Take(op)) { continue; } var right = Concatenation();
            if (left.Error is not null) { return left; } if (right.Error is not null) { return right; }
            if (left.Number is not { } a || right.Number is not { } b) { return NameValue.Expression(op, [left, right]); }
            return NameValue.Logical(op switch { "<=" => a <= b, ">=" => a >= b, "<>" => a != b, "=" => a == b, "<" => a < b, _ => a > b });
        }
        return left;
    }

    private NameValue Concatenation()
    {
        var value = Additive();
        while (Take("&"))
        {
            var right = Additive();
            value = projection?.Invoke("&", [value, right]) ?? NameValue.Expression("&", [value, right]);
        }
        return value;
    }

    private NameValue Additive()
    {
        var value = Multiplicative();
        while (true)
        {
            var add = Take("+"); if (!add && !Take("-")) { return value; }
            var next = Multiplicative();
            if (value.Error is not null) { continue; } if (next.Error is not null) { value = next; continue; }
            value = value.Number is { } a && next.Number is { } b ? NameValue.Numeric(add ? checked(a + b) : checked(a - b))
                : NameValue.Expression(add ? "+" : "-", [value, next]);
        }
    }

    private NameValue Multiplicative()
    {
        var value = Power();
        while (true)
        {
            var multiply = Take("*"); if (!multiply && !Take("/")) { return value; }
            var next = Power();
            value = value.Number is { } a && next.Number is { } b && (multiply || b != 0 && a % b == 0)
                ? NameValue.Numeric(multiply ? checked(a * b) : a / b) : NameValue.Expression(multiply ? "*" : "/", [value, next]);
        }
    }

    private NameValue Power()
    {
        var value = Percent();
        while (Take("^")) { value = NameValue.Expression("^", [value, Percent()]); }
        return value;
    }

    private NameValue Percent()
    {
        var value = ReferenceRange();
        while (Take("%")) { value = NameValue.Expression("/", [value, NameValue.Numeric(100)]); }
        return value;
    }

    private NameValue ReferenceRange()
    {
        var value = Primary();
        while (Take(":"))
        {
            var next = Primary();
            if (value.Error is not null) { continue; } if (next.Error is not null) { value = next; continue; }
            if (value.Area is not { } a || next.Area is not { } b || !string.Equals(a.Sheet, b.Sheet, StringComparison.OrdinalIgnoreCase)) { throw new FormatException(); }
            value = NameValue.Reference(new(a.Sheet, Math.Min(a.Top, b.Top), Math.Min(a.Left, b.Left), Math.Max(a.Bottom, b.Bottom), Math.Max(a.Right, b.Right)));
        }
        return value;
    }

    private NameValue Primary()
    {
        if (++depth > 128) { throw new FormatException(); }
        try
        {
            Space();
            if (Take("+")) { return Primary(); }
            if (Take("-"))
            {
                var value = Primary();
                return value.Error is not null ? value : value.Number is { } n ? NameValue.Numeric(checked(-n))
                    : value.Computation is { Operator: "number", Literal: { } number } ? NameValue.Literal("number", number.StartsWith('-') ? number[1..] : "-" + number)
                    : NameValue.Expression("-", [NameValue.Numeric(0), value]);
            }
            if (Take("(")) { var value = Expression(); Need(")"); return value; }
            if (Take("\""))
            {
                var value = new System.Text.StringBuilder(); var closed = false;
                while (position < text.Length)
                {
                    var c = text[position++]; if (c != '"') { value.Append(c); continue; }
                    if (position < text.Length && text[position] == '"') { value.Append('"'); position++; continue; }
                    closed = true; break;
                }
                if (!closed) { throw new FormatException(); }
                return NameValue.Literal("text", value.ToString());
            }
            foreach (var code in FormulaErrors)
            {
                if (Take(code)) { return NameValue.Failure(code); }
            }
            if (TryReference(out var reference)) { return reference; }
            var start = position;
            while (position < text.Length && char.IsAsciiDigit(text[position])) { position++; }
            if (position > start || position + 1 < text.Length && text[position] == '.' && char.IsAsciiDigit(text[position + 1]))
            {
                if (position < text.Length && text[position] == '.') { position++; while (position < text.Length && char.IsAsciiDigit(text[position])) { position++; } }
                if (position < text.Length && text[position] is 'e' or 'E')
                { position++; if (position < text.Length && text[position] is '+' or '-') { position++; } while (position < text.Length && char.IsAsciiDigit(text[position])) { position++; } }
                var value = text[start..position];
                if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var integer)) { return NameValue.Numeric(integer); }
                return NameValue.Literal("number", NumericLiterals.Canonical(value, true) ?? throw new FormatException());
            }
            var identifier = Word(); if (identifier.Length == 0) { throw new FormatException(); }
            if (!Take("("))
            {
                return parameters.Contains(identifier, StringComparer.OrdinalIgnoreCase)
                    ? NameValue.Literal("parameter", identifier) : name(identifier, null);
            }
            if (identifier.Equals("_xlfn.LET", StringComparison.OrdinalIgnoreCase)) { return Let(); }
            // The generated caller references are relative to a name's native A1
            // anchor. Read only their unambiguous zero-offset axis here; arbitrary
            // relative A1 references remain outside this independent grammar.
            if (identifier.Equals("ROW", StringComparison.OrdinalIgnoreCase) && (Take("!$A1") || !inDefinition && Take("$A1")))
            { Need(")"); return NameValue.Numeric(inDefinition ? row : row + 1 - origin.Row); }
            if (identifier.Equals("COLUMN", StringComparison.OrdinalIgnoreCase) && (Take("!A$1") || !inDefinition && Take("A$1")))
            { Need(")"); return NameValue.Numeric(inDefinition ? column : column + 1 - origin.Column); }
            var arguments = new List<NameValue>();
            if (!Take(")")) { do { arguments.Add(Expression()); } while (Take(",")); Need(")"); }
            var operation = identifier.ToUpperInvariant();
            if (projection?.Invoke(operation, arguments) is { } projected) { return projected; }
            switch (operation)
            {
                case "ROW" when arguments.Count == 0: return NameValue.Numeric(row);
                case "COLUMN" when arguments.Count == 0: return NameValue.Numeric(column);
                case "ROW" when arguments is [{ Area: { } rowCell }] && rowCell.Top == rowCell.Bottom && rowCell.Left == rowCell.Right:
                    return NameValue.Numeric(rowCell.Top);
                case "COLUMN" when arguments is [{ Area: { } columnCell }] && columnCell.Top == columnCell.Bottom && columnCell.Left == columnCell.Right:
                    return NameValue.Numeric(columnCell.Left);
                case "INDIRECT" when arguments is [{ Computation: { Operator: "text", Literal: "RC" } }, { Boolean: false }]:
                    return NameValue.Reference(new(sheet, row, column, row, column));
                case "OFFSET" when arguments is [{ Area: { } anchor }, { Number: { } down }, { Number: { } across },
                    { Number: { } height }, { Number: { } width }] && anchor.Top == anchor.Bottom && anchor.Left == anchor.Right:
                    var firstRow = checked(anchor.Top + down); var firstColumn = checked(anchor.Left + across);
                    var lastRow = checked(firstRow + height - 1); var lastColumn = checked(firstColumn + width - 1);
                    return firstRow < 1 || firstColumn < 1 || height < 1 || width < 1 || lastRow > 1048576 || lastColumn > 16384
                        ? NameValue.Failure("#REF!") : NameValue.Reference(new(anchor.Sheet, (int)firstRow, (int)firstColumn, (int)lastRow, (int)lastColumn));
                case "MIN" when arguments is [{ Number: { } firstMin }, { Number: { } secondMin }]:
                    return NameValue.Numeric(Math.Min(firstMin, secondMin));
                case "MAX" when arguments is [{ Number: { } firstMax }, { Number: { } secondMax }]:
                    return NameValue.Numeric(Math.Max(firstMax, secondMax));
                case "ABS" when arguments is [{ Number: { } absolute }]:
                    return NameValue.Numeric(Math.Abs(absolute));
                case "OR" when arguments.Count != 0 && arguments.All(a => a.Boolean is not null):
                    return NameValue.Logical(arguments.Any(a => a.Boolean == true));
                case "IF" when arguments.Count == 3:
                    if (arguments[0].Error is not null) { return arguments[0]; }
                    if (arguments[0].Boolean is { } condition) { return condition ? arguments[1] : arguments[2]; }
                    if (arguments[0].Number is { } number) { return number != 0 ? arguments[1] : arguments[2]; }
                    return NameValue.Expression("IF", arguments);
                case "INDEX" when arguments.Count is 3 or 4:
                    foreach (var argument in arguments) { if (argument.Error is not null) { return argument; } }
                    if (arguments[0].Area is not { } area || arguments.Count == 4 && Number(arguments[3]) != 1) { throw new FormatException(); }
                    var r = Number(arguments[1]); var c = Number(arguments[2]);
                    if (r < 0 || c < 0 || r > area.Bottom - area.Top + 1L || c > area.Right - area.Left + 1L) { return NameValue.Failure("#REF!"); }
                    return NameValue.Reference(new(area.Sheet, r == 0 ? area.Top : checked(area.Top + (int)r - 1), c == 0 ? area.Left : checked(area.Left + (int)c - 1),
                        r == 0 ? area.Bottom : checked(area.Top + (int)r - 1), c == 0 ? area.Right : checked(area.Left + (int)c - 1)));
                case "TRUE" when arguments.Count == 0: return NameValue.Logical(true);
                case "FALSE" when arguments.Count == 0: return NameValue.Logical(false);
                default: return NameValue.Expression(operation, arguments);
            }
        }
        finally { depth--; }
    }

    private NameValue Let()
    {
        var first = parameters.Count;
        List<NameValue> arguments = [];
        try
        {
            while (true)
            {
                var start = position;
                var parameter = Word();
                if (parameter.Length == 0 || !Take(","))
                {
                    if (arguments.Count == 0) { throw new FormatException(); }
                    position = start;
                    arguments.Add(Expression());
                    Need(")");
                    return NameValue.Expression("_XLFN.LET", arguments);
                }
                if (parameters.Count - first >= 126) { throw new FormatException(); }
                arguments.Add(NameValue.Literal("parameter", parameter));
                arguments.Add(Expression());
                parameters.Add(parameter);
                Need(",");
            }
        }
        finally { parameters.RemoveRange(first, parameters.Count - first); }
    }

    private bool TryReference(out NameValue value)
    {
        var saved = position; var targetSheet = sheet; var qualified = false; value = default;
        if (Take("!")) { qualified = true; }
        else if (position < text.Length && text[position] == '\'')
        {
            position++; var buffer = new System.Text.StringBuilder(); var closed = false;
            while (position < text.Length)
            {
                var c = text[position++];
                if (c != '\'') { buffer.Append(c); continue; }
                if (position < text.Length && text[position] == '\'') { position++; buffer.Append('\''); continue; }
                closed = true; break;
            }
            if (!closed || !Take("!")) { throw new FormatException(); } targetSheet = buffer.ToString(); qualified = true;
        }
        else
        {
            var word = Word(); if (word.Length != 0 && Take("!")) { targetSheet = word; qualified = true; } else { position = saved; }
        }
        if (Take("#REF!")) { value = NameValue.Failure("#REF!"); return true; }
        if (qualified)
        {
            var start = position; var identifier = Word();
            if (identifier.Length != 0 && !CellLike(identifier)) { value = name(identifier, targetSheet); return true; }
            position = start;
        }
        if (!Coordinate(out var first)) { position = saved; return false; }
        // A function such as LOG10 also has the spelling of an A1 address.
        if (!qualified && Take("(")) { position = saved; return false; }
        var colon = position;
        if (Take(":"))
        {
            if (Coordinate(out var last) && first.Shape == last.Shape)
            {
                value = Area(first, last); return true;
            }
            position = colon;
        }
        if (first.Shape != 0) { position = saved; return false; }
        value = Area(first, first); return true;

        NameValue Area((int Row, int Column, int Shape, bool FixedRow, bool FixedColumn) a, (int Row, int Column, int Shape, bool FixedRow, bool FixedColumn) b)
        {
            if (inDefinition && !qualified) { throw new FormatException(); }
            // Relative A1 names have wrapping/anchor ambiguities. This profile accepts
            // proven absolute areas and reference-form INDEX representations instead.
            if (inDefinition && (!a.FixedRow || !a.FixedColumn || !b.FixedRow || !b.FixedColumn)) { throw new FormatException(); }
            if (!inDefinition)
            {
                a = Rebase(a); b = Rebase(b);
            }
            if (a.Row > 1048576 || b.Row > 1048576 || a.Column > 16384 || b.Column > 16384
                || a.Shape != 1 && (a.Row < 1 || b.Row < 1) || a.Shape != 2 && (a.Column < 1 || b.Column < 1)) { return NameValue.Failure("#REF!"); }
            return NameValue.Reference(new(targetSheet, a.Shape == 1 ? 1 : Math.Min(a.Row, b.Row), a.Shape == 2 ? 1 : Math.Min(a.Column, b.Column),
                a.Shape == 1 ? 1048576 : Math.Max(a.Row, b.Row), a.Shape == 2 ? 16384 : Math.Max(a.Column, b.Column)));

            (int Row, int Column, int Shape, bool FixedRow, bool FixedColumn) Rebase((int Row, int Column, int Shape, bool FixedRow, bool FixedColumn) point)
                => (point.Row == 0 || point.FixedRow ? point.Row : checked(row + point.Row - origin.Row),
                    point.Column == 0 || point.FixedColumn ? point.Column : checked(column + point.Column - origin.Column), point.Shape, point.FixedRow, point.FixedColumn);
        }
    }

    private static bool CellLike(string text)
    {
        var i = 0; while (i < text.Length && char.IsAsciiLetter(text[i])) { i++; }
        return i > 0 && i < text.Length && text.AsSpan(i).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private bool Coordinate(out (int Row, int Column, int Shape, bool FixedRow, bool FixedColumn) coordinate)
    {
        Space(); var saved = position; coordinate = default; var fixedColumn = Take("$"); var c = 0; var count = 0;
        while (position < text.Length && char.IsAsciiLetter(text[position]))
        { c = c <= 16384 ? c * 26 + char.ToUpperInvariant(text[position]) - 'A' + 1 : 16385; position++; count++; }
        var fixedRow = count == 0 ? fixedColumn : Take("$"); var start = position;
        while (position < text.Length && char.IsAsciiDigit(text[position])) { position++; }
        var hasRow = position != start;
        if (count == 0 && !hasRow) { position = saved; return false; }
        var r = 0;
        if (hasRow && !int.TryParse(text.AsSpan(start, position - start), NumberStyles.None, CultureInfo.InvariantCulture, out r))
        { r = 1048577; }
        if (hasRow && r == 0 && fixedRow) { throw new FormatException(); }
        coordinate = (r, c, hasRow ? count > 0 ? 0 : 2 : 1, !hasRow || fixedRow, count == 0 || fixedColumn); return true;
    }

    private string Word()
    {
        Space(); var start = position;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '_' or '.' or '\\')) { position++; }
        return text[start..position];
    }
    private bool Take(string token)
    {
        Space(); if (!text.AsSpan(position).StartsWith(token, StringComparison.OrdinalIgnoreCase)) { return false; }
        position += token.Length; return true;
    }
    private void Need(string token) { if (!Take(token)) { throw new FormatException(); } }
    private void Space() { while (position < text.Length && char.IsWhiteSpace(text[position])) { position++; } }
    private static long Number(NameValue value) => value.Number ?? throw new FormatException();
}
