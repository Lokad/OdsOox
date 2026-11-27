using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

// Compile the portion of ICU's pattern dialect with a qualified Excel mapping.
// Never evaluate authored regexes in the converter.
internal sealed partial class CalcRegexPattern(string source, int maximumLength, CancellationToken cancellationToken, bool preserveCaseOptions)
{
    public CalcRegexPattern(string source, int maximumLength, CancellationToken cancellationToken)
        : this(source, maximumLength, cancellationToken, preserveCaseOptions: false) { }

    private const string Word = @"\p{Alphabetic}\p{M}\p{Nd}\p{Pc}\x{200C}\x{200D}";
    private const string Space = @"\x{09}-\x{0D}\x{85}\p{Z}";
    private const string HorizontalSpace = @"\x{09}\p{Zs}";
    private const string Line = @"\x{0B}\x{0C}\x{85}\x{2028}\x{2029}";
    private const string BeforeNewline = @"\r\n|(?<!\r)\n|[\r" + Line + "]";
    private const string FinalEnd = @"(?=(?:" + BeforeNewline + @")\z|\z)";
    private const string LineEnd = "(?=" + BeforeNewline + @"|\z)";
    private const string LineStart = @"(?:\A|(?:(?<=[\n" + Line + @"])|(?<=\r)(?!\n))(?!\z))";
    private const int MaximumIcuParseDepth = 99;

    private readonly StringBuilder target = new(source.Length);
    private readonly HashSet<string> names = new(StringComparer.Ordinal);
    private int captures;
    private int position;

    public string Expression => target.ToString();
    public (int Count, string Names) ReplacementCaptures => (captures, string.Join(',', names.Order(StringComparer.Ordinal)));
    public bool RepeatedMatchesQualified { get; private set; }
    public bool ExceedsLengthBound => target.Length > maximumLength;

    public bool TryCompile()
    {
        Stack<Branch> parents = new();
        var branch = new Branch();
        while (position < source.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ExceedsLengthBound) { return false; }
            var character = source[position++];
            var consumes = true;
            var quantifiable = true;
            switch (character)
            {
                case '(':
                    if (!OpenGroup(ref branch, parents)) { return false; }
                    continue;
                case ')':
                    if (!parents.TryPop(out var parent)) { return false; }
                    consumes = branch.Consumes;
                    quantifiable = !branch.Assertion;
                    target.Append(')');
                    branch = parent;
                    break;
                case '|':
                    branch.Alternate();
                    target.Append('|');
                    continue;
                case '.':
                    // ICU consumes a CRLF pair as one dot in dot-all mode.
                    target.Append(branch.DotAll ? @"(?>\r\n|(?s:.))" : @"[^\r\n" + Line + "]");
                    break;
                case '^':
                    target.Append(branch.Multiline ? LineStart : @"\A");
                    consumes = quantifiable = false;
                    break;
                case '$':
                    target.Append(branch.Multiline ? LineEnd : FinalEnd);
                    consumes = quantifiable = false;
                    break;
                case '[':
                    if (!ReadSet(parents.Count)) { return false; }
                    break;
                case '\\':
                    if (!ReadEscape(inSet: false, out _, out consumes)) { return false; }
                    quantifiable = consumes;
                    break;
                case '*' or '+' or '?' or '{' or '}' or ']':
                    return false;
                default:
                    target.Append(character);
                    break;
            }
            if (!ReadQuantifier(quantifiable, out var required)) { return false; }
            branch.Required |= consumes && required;
        }
        RepeatedMatchesQualified = source.Length == 0 || branch.Consumes;
        return parents.Count == 0 && !ExceedsLengthBound;
    }

    public string? TranslateReplacement(string replacement)
    {
        var result = new StringBuilder(replacement.Length);
        for (var index = 0; index < replacement.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = replacement[index++];
            if (value == '\\')
            {
                if (index == replacement.Length) { break; }
                value = replacement[index++];
                if (value is 'u' or 'U')
                {
                    if (!ReadHex(replacement, ref index, value == 'u' ? 4 : 8, out var point)) { return null; }
                    AppendHex(result, point);
                    continue;
                }
                if (value is '\\' or '$') { result.Append('\\'); }
            }
            else if (value == '$')
            {
                // An invalid replacement only fails if the requested match occurs.
                const string invalid = "$";
                if (index == replacement.Length) { return invalid; }
                if (replacement[index] == '{')
                {
                    var end = replacement.IndexOf('}', index + 1);
                    if (end < 0) { return invalid; }
                    var name = replacement[(index + 1)..end];
                    if (name.Contains('0') || !names.Contains(name)) { return invalid; }
                    result.Append("${").Append(name).Append('}');
                    index = end + 1;
                    continue;
                }
                var start = index;
                var capture = 0;
                while (index < replacement.Length && Rune.TryGetRuneAt(replacement, index, out var digit)
                    && Rune.GetUnicodeCategory(digit) == UnicodeCategory.DecimalDigitNumber)
                {
                    var candidate = capture * 10 + (int)Rune.GetNumericValue(digit);
                    if (candidate > captures) { break; }
                    capture = candidate;
                    index += digit.Utf16SequenceLength;
                }
                if (index == start) { return invalid; }
                result.Append("${").Append(capture.ToString(CultureInfo.InvariantCulture)).Append('}');
                continue;
            }
            result.Append(value);
        }
        return result.ToString();
    }

    private bool OpenGroup(ref Branch branch, Stack<Branch> parents)
    {
        var child = new Branch { DotAll = branch.DotAll, Multiline = branch.Multiline };
        if (!Take('?'))
        {
            captures++;
            target.Append('(');
        }
        else if (Take(':')) { target.Append("(?:"); }
        else if (Take('>')) { target.Append("(?>"); }
        else if (Take('=') || Take('!'))
        {
            target.Append("(?").Append(source[position - 1]);
            child.Assertion = true;
        }
        else if (Take('<'))
        {
            var start = position;
            while (position < source.Length && char.IsAsciiLetterOrDigit(source[position])) { position++; }
            if (position == start || !char.IsAsciiLetter(source[start]) || position - start > 32 || !Take('>')) { return false; }
            var name = source[start..(position - 1)];
            if (!names.Add(name)) { return false; }
            captures++;
            target.Append("(?<").Append(name).Append('>');
        }
        else
        {
            var start = position;
            var enabled = true;
            bool? ignoreCase = null;
            while (position < source.Length)
            {
                var flag = source[position];
                if (flag == 's') { child.DotAll = enabled; }
                else if (flag == 'm') { child.Multiline = enabled; }
                else if (flag == 'i' && preserveCaseOptions) { ignoreCase = enabled; }
                else if (flag == '-' && enabled) { enabled = false; }
                else { break; }
                position++;
            }
            if (position == start || source[position - 1] == '-') { return false; }
            if (Take(')'))
            {
                branch.DotAll = child.DotAll;
                branch.Multiline = child.Multiline;
                if (ignoreCase is { } insensitive) { target.Append(insensitive ? "(?i)" : "(?-i)"); }
                return true;
            }
            if (!Take(':')) { return false; }
            target.Append(ignoreCase switch { true => "(?i:", false => "(?-i:", null => "(?:" });
        }
        if (parents.Count == MaximumIcuParseDepth) { return false; }
        parents.Push(branch);
        branch = child;
        return true;
    }

    private bool ReadQuantifier(bool quantifiable, out bool required)
    {
        required = true;
        var start = position;
        if (Take('*') || Take('?')) { required = false; }
        else if (Take('{'))
        {
            if (!ReadCount(out var lower)) { return false; }
            required = lower != 0;
            if (Take(',') && position < source.Length && char.IsAsciiDigit(source[position])
                && (!ReadCount(out var upper) || upper < lower)) { return false; }
            if (!Take('}')) { return false; }
        }
        else if (!Take('+')) { return true; }
        if (!quantifiable) { return false; }
        if (!Take('?')) { Take('+'); }
        target.Append(source.AsSpan(start, position - start));
        return true;
    }

    private bool ReadCount(out int value)
    {
        var start = position;
        while (position < source.Length && char.IsAsciiDigit(source[position])) { position++; }
        return int.TryParse(source.AsSpan(start, position - start), NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value <= 65535;
    }

    private bool ReadEscape(bool inSet, out int point, out bool consumes)
    {
        point = -1;
        consumes = true;
        if (position == source.Length) { return false; }
        var escape = source[position++];
        switch (escape)
        {
            case 'd' or 'D':
                target.Append(escape == 'd' ? @"\p{Nd}" : @"\P{Nd}");
                return true;
            case 's' or 'S' or 'w' or 'W' or 'h' or 'H':
                if (inSet && char.IsAsciiLetterUpper(escape)) { return false; }
                if (!inSet) { target.Append(char.IsAsciiLetterUpper(escape) ? "[^" : "["); }
                target.Append(escape switch { 's' or 'S' => Space, 'h' or 'H' => HorizontalSpace, _ => Word });
                if (!inSet) { target.Append(']'); }
                return true;
            case 'p' or 'P':
                if (!Take('{')) { return false; }
                var end = source.IndexOf('}', position);
                if (end < 0) { return false; }
                var property = SharedRegexProperty(source[position..end]);
                if (property is null) { return false; }
                target.Append('\\').Append(escape).Append('{').Append(property).Append('}');
                position = end + 1;
                return true;
            case 'a' or 'e' or 'f' or 'n' or 'r' or 't':
                point = escape switch { 'a' => 7, 'e' => 27, 'f' => 12, 'n' => 10, 'r' => 13, _ => 9 };
                AppendHex(target, point);
                return true;
            case 'v' or 'V':
                target.Append('\\').Append(escape);
                return true;
            case 'A' or 'z' or 'Z' when !inSet:
                consumes = false;
                target.Append(escape == 'Z' ? FinalEnd : "\\" + escape);
                return true;
            case 'R' or 'X' when !inSet:
                target.Append('\\').Append(escape);
                return true;
            case 'u' or 'U' or 'x':
                return ReadHexEscape(escape, out point);
            case 'Q' when !inSet:
                // Quoting expands to individual literal atoms. Quantifiers at
                // its boundary belong only to the final quoted character.
                var quoteEnd = source.IndexOf(@"\E", position, StringComparison.Ordinal);
                if (quoteEnd <= position) { return false; }
                target.Append(@"\Q").Append(source.AsSpan(position, quoteEnd + 2 - position));
                position = quoteEnd + 2;
                return true;
            default:
                if (char.IsAsciiLetterOrDigit(escape) || char.IsSurrogate(escape)) { return false; }
                point = escape;
                AppendHex(target, point);
                return true;
        }
    }

    private bool ReadHexEscape(char escape, out int point)
    {
        if (!TryReadHexEscape(escape, ref position, out point)) { return false; }
        AppendHex(target, point);
        return true;
    }

    private bool TryReadHexEscape(char escape, ref int index, out int point)
    {
        if (escape != 'x' || index == source.Length || source[index] != '{')
        {
            return ReadHex(source, ref index, escape switch { 'u' => 4, 'U' => 8, _ => 2 }, out point);
        }
        index++;
        var end = source.IndexOf('}', index);
        var length = end - index;
        point = 0;
        if (length is < 1 or > 6 || !ReadHex(source, ref index, length, out point)) { return false; }
        index++;
        return true;
    }

    private static bool ReadHex(string value, ref int start, int length, out int point)
    {
        point = 0;
        if (length > value.Length - start || !int.TryParse(value.AsSpan(start, length), NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out point) || !Rune.IsValid(point)) { return false; }
        start += length;
        return true;
    }

    private static string? SharedRegexProperty(string source) => source switch
    {
        "alpha" or "Alphabetic" => "Alphabetic",
        "digit" or "Decimal_Number" => "Nd",
        "L" or "Ll" or "Lm" or "Lo" or "Lt" or "Lu" or "M" or "Mc" or "Me" or "Mn"
            or "N" or "Nd" or "Nl" or "No" or "P" or "Pc" or "Pd" or "Pe" or "Pf" or "Pi" or "Po" or "Ps"
            or "S" or "Sc" or "Sk" or "Sm" or "So" or "Z" or "Zl" or "Zp" or "Zs" => source,
        _ => null
    };

    private static void AppendHex(StringBuilder expression, int point)
        => expression.Append(@"\x{").Append(point.ToString("X", CultureInfo.InvariantCulture)).Append('}');

    private bool Take(char expected)
    {
        if (position == source.Length || source[position] != expected) { return false; }
        position++;
        return true;
    }

    private struct Branch()
    {
        private bool priorRequired = true;
        public bool Required { get; set; }
        public bool Assertion { get; set; }
        public bool DotAll { get; set; }
        public bool Multiline { get; set; }
        public readonly bool Consumes => !Assertion && priorRequired && Required;

        public void Alternate()
        {
            priorRequired &= Required;
            Required = false;
        }
    }
}
