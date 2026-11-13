using System.Text;

namespace Lokad.OdsOox.FixtureTool;

// Independent ECMA-376 field argument/picture reader for the authored intent corpus.
// Decode field argument escaping before interpreting the date/time picture.
internal static class FieldInstructions
{
    public static string[] Tokens(string instruction, List<string> errors)
    {
        var result = new List<string>(); var index = 0;
        while (index < instruction.Length)
        {
            if (char.IsWhiteSpace(instruction[index])) { index++; continue; }
            if (instruction[index] == '\\' && index + 1 < instruction.Length)
            { result.Add(instruction.Substring(index, 2)); index += 2; continue; }
            var token = new StringBuilder();
            if (instruction[index] == '"')
            {
                index++; var closed = false;
                while (index < instruction.Length)
                {
                    var c = instruction[index++];
                    if (c == '"') { closed = true; break; }
                    if (c == '\\' && index < instruction.Length && instruction[index] is '\\' or '"') { c = instruction[index++]; }
                    token.Append(c);
                }
                if (!closed) { errors.Add("A field argument has no closing quote."); }
            }
            else
            {
                while (index < instruction.Length && !char.IsWhiteSpace(instruction[index]) && instruction[index] != '"')
                { token.Append(instruction[index++]); }
            }
            result.Add(token.ToString());
        }
        return result.ToArray();
    }

    public static string[] Picture(string picture, List<string> errors)
    {
        string[] codes = ["AM/PM", "am/pm", "yyyy", "dddd", "MMMM", "ddd", "MMM", "yy", "dd", "MM", "HH", "hh", "mm", "ss", "d", "M", "H", "h", "m", "s"];
        var result = new List<string>(); var index = 0;
        while (index < picture.Length)
        {
            if (picture[index] == '\'')
            {
                index++; var end = picture.IndexOf('\'', index);
                if (end < 0) { errors.Add("A temporal picture literal has no closing apostrophe."); return result.ToArray(); }
                while (index < end) { Literal(picture[index++]); } index++; continue;
            }
            var code = codes.FirstOrDefault(c => picture.AsSpan(index).StartsWith(c, StringComparison.Ordinal));
            if (code is null) { Literal(picture[index++]); }
            else { result.Add("component:" + code); index += code.Length; }
        }
        return result.ToArray();
        void Literal(char c) => result.Add("literal:" + (int)c);
    }
}
