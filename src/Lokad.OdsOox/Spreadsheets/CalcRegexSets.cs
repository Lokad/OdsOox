using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class CalcRegexPattern
{
    // Excel's PCRE2 compiler limits the depth of translated groups, including assertions.
    private const int MaximumExcelRegexGroupDepth = 250;

    private bool ReadSet(int patternDepth)
    {
        if (patternDepth == MaximumIcuParseDepth) { return false; }
        var quoted = false;
        AdvanceQuotes();
        if (!ReadPosix(out var rootProperty)) { return false; }
        if (rootProperty) { return true; }

        var start = target.Length;
        var nodes = new List<SetNode>();
        var parents = new Stack<SetFrame>();
        var frame = new SetFrame(!quoted && Take('^'));
        while (position < source.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ExceedsLengthBound) { return false; }
            AdvanceQuotes();
            if (position == source.Length) { return false; }
            var current = source[position];
            var escape = current == '\\' && position + 1 < source.Length ? source[position + 1] : '\0';
            var after = SkipSetQuotes(position + 1, quoted);
            var next = !after.Quoted && after.Index < source.Length ? source[after.Index] : '\0';
            var closingBracket = !quoted && current == ']';
            var leadingBracket = frame.AtOpening && closingBracket;
            frame.AtOpening = false;
            if (closingBracket && !leadingBracket)
            {
                if (frame.Previous == SetItem.None) { return false; }
                position++;
                var value = CombineLower(frame);
                if (frame.Negated)
                {
                    var node = nodes[value];
                    value = node.Operation == SetOperation.Class
                        ? AddNode(node with { Operation = SetOperation.NegatedClass })
                        : AddNode(new(SetOperation.Complement, value, 0));
                }
                if (!parents.TryPop(out frame)) { return Emit(value); }
                AddOperand(ref frame, value, SetItem.Set);
                continue;
            }
            if (!quoted && current is '&' or '-')
            {
                var repeated = current == next;
                if (frame.Previous == SetItem.None && frame.Higher < 0 && frame.Lower < 0 && repeated) { return false; }
                if (frame.Previous != SetItem.None && (repeated || frame.Previous == SetItem.Set && next == '['))
                {
                    var operation = current == '&' ? SetOperation.Intersection : SetOperation.Subtraction;
                    if (repeated)
                    {
                        // ICU gives double operators less precedence than juxtaposition and single operators.
                        frame.Lower = CombineLower(frame);
                        frame.LowerOperation = operation;
                        frame.Higher = -1;
                        position = after.Index + 1;
                    }
                    else
                    {
                        frame.HigherOperation = operation;
                        position++;
                    }
                    frame.Previous = SetItem.None;
                    continue;
                }
            }

            var atom = target.Length - start;
            if (!quoted && Take('['))
            {
                if (patternDepth + parents.Count + 1 == MaximumIcuParseDepth) { return false; }
                AdvanceQuotes();
                if (!ReadPosix(out var property)) { return false; }
                if (property)
                {
                    AddClass(ref frame, atom, SetItem.Set);
                }
                else
                {
                    parents.Push(frame);
                    frame = new SetFrame(!quoted && Take('^'));
                }
                continue;
            }
            if (!quoted && escape is 'W' or 'S' or 'H')
            {
                position++;
                if (!ReadEscape(inSet: false, out _, out _)) { return false; }
                AddOperand(ref frame, AddNode(new(SetOperation.Atom, atom, target.Length - start - atom)), SetItem.Range);
                continue;
            }
            var point = (int)']';
            if (leadingBracket)
            {
                target.Append(@"\]");
                position++;
            }
            else if (!ReadSetCharacter(quoted, out point)) { return false; }
            var kind = point >= 0 ? SetItem.Literal : escape is 'p' or 'P' ? SetItem.Set : SetItem.Range;
            if (kind == SetItem.Literal)
            {
                AdvanceQuotes();
                if (!quoted && position + 1 < source.Length && source[position] == '-')
                {
                    var endpoint = SkipSetQuotes(position + 1, quoted);
                    if (endpoint.Index < source.Length && (endpoint.Quoted || source[endpoint.Index] is not ('[' or ']' or '-')))
                    {
                        (position, quoted) = endpoint;
                        target.Append('-');
                        if (!ReadSetCharacter(quoted, out var upper) || upper < point) { return false; }
                        kind = SetItem.Range;
                    }
                }
            }
            AddClass(ref frame, atom, kind);
        }
        return false;

        void AdvanceQuotes() => (position, quoted) = SkipSetQuotes(position, quoted);

        bool ReadPosix(out bool found)
        {
            found = false;
            if (quoted || position == source.Length || source[position] != ':') { return true; }
            var cursor = SkipSetQuotes(position + 1, quoted: false);
            var first = ReadHead(ref cursor);
            var negated = first == '^';
            if (negated) { first = ReadHead(ref cursor); }
            if (!Rune.IsValid(first)) { return true; }
            var property = new StringBuilder(new Rune(first).ToString());
            while (cursor.Index < source.Length && !cursor.Quoted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var character = source[cursor.Index];
                if (character == '\\') { return true; }
                var following = SkipSetQuotes(cursor.Index + 1, quoted: false);
                if (character == ':')
                {
                    if (following.Index == source.Length || following.Quoted || source[following.Index] != ']')
                    { return true; }
                    var mapped = SharedRegexProperty(property.ToString());
                    if (mapped is null) { return false; }
                    target.Append(negated ? @"\P{" : @"\p{").Append(mapped).Append('}');
                    position = following.Index + 1;
                    found = true;
                    return true;
                }
                property.Append(character);
                cursor = following;
            }
            return true;

            // ICU reads the first property character before checking whether
            // later characters were quoted.
            int ReadHead(ref (int Index, bool Quoted) value)
            {
                var (index, isQuoted) = value;
                if (index == source.Length) { return -1; }
                if (!isQuoted && source[index] == '\\' && index + 1 < source.Length && source[index + 1] is 'u' or 'U' or 'x')
                {
                    var escape = source[index + 1];
                    index += 2;
                    if (!TryReadHexEscape(escape, ref index, out var point)) { return -1; }
                    value = SkipSetQuotes(index, quoted: false);
                    return point;
                }
                if (!Rune.TryGetRuneAt(source, index, out var rune)) { return -1; }
                value = SkipSetQuotes(index + rune.Utf16SequenceLength, isQuoted);
                return rune.Value;
            }
        }

        void AddClass(ref SetFrame state, int atom, SetItem kind)
        {
            var length = target.Length - start - atom;
            if (state.HigherOperation == SetOperation.Union && state.Higher >= 0
                && nodes[state.Higher] is { Operation: SetOperation.Class } previous && previous.First + previous.Second == atom)
            {
                nodes[state.Higher] = previous with { Second = previous.Second + length };
                state.Previous = kind;
            }
            else { AddOperand(ref state, AddNode(new(SetOperation.Class, atom, length)), kind); }
        }

        void AddOperand(ref SetFrame state, int value, SetItem kind)
        {
            state.Higher = state.Higher < 0 ? value : AddNode(new(state.HigherOperation, state.Higher, value));
            state.HigherOperation = SetOperation.Union;
            state.Previous = kind;
        }

        int CombineLower(SetFrame state) => state.Lower < 0 ? state.Higher : AddNode(new(state.LowerOperation, state.Lower, state.Higher));

        int AddNode(SetNode node)
        {
            nodes.Add(node);
            return nodes.Count - 1;
        }

        bool Emit(int root)
        {
            var direct = nodes[root];
            if (direct.Operation is SetOperation.Class or SetOperation.NegatedClass
                && direct.First == 0 && direct.Second == target.Length - start)
            {
                target.Insert(start, direct.Operation == SetOperation.Class ? "[" : "[^").Append(']');
                return !ExceedsLengthBound;
            }
            var atoms = target.ToString(start, target.Length - start);
            target.Length = start;
            var pending = new Stack<(int Node, SetRendering Mode, string? Text)>();
            var depth = patternDepth;
            Visit(root, SetRendering.Expression);
            while (pending.TryPop(out var step))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ExceedsLengthBound || depth > MaximumExcelRegexGroupDepth) { return false; }
                if (step.Text is { } text)
                {
                    if (step.Mode == SetRendering.OpenAssertion) { depth++; }
                    if (step.Mode == SetRendering.ConsumeAndClose && depth == MaximumExcelRegexGroupDepth) { return false; }
                    if (step.Mode is SetRendering.CloseGroup or SetRendering.ConsumeAndClose) { depth--; }
                    target.Append(text);
                    continue;
                }
                var node = nodes[step.Node];
                if (step.Mode == SetRendering.Union && node.Operation == SetOperation.Union)
                {
                    Visit(node.Second, SetRendering.Union);
                    Write("|");
                    Visit(node.First, SetRendering.Union);
                    continue;
                }
                if (step.Mode == SetRendering.Conjunction)
                {
                    switch (node.Operation)
                    {
                        case SetOperation.Intersection:
                            Visit(node.Second, SetRendering.Conjunction);
                            Visit(node.First, SetRendering.Conjunction);
                            break;
                        case SetOperation.Subtraction:
                            Assertion(node.Second, "(?!");
                            Visit(node.First, SetRendering.Conjunction);
                            break;
                        default:
                            Assertion(step.Node, "(?=");
                            break;
                    }
                    continue;
                }
                switch (node.Operation)
                {
                    case SetOperation.Class or SetOperation.NegatedClass:
                        target.Append(node.Operation == SetOperation.Class ? "[" : "[^");
                        target.Append(atoms.AsSpan(node.First, node.Second)).Append(']');
                        break;
                    case SetOperation.Atom:
                        target.Append(atoms.AsSpan(node.First, node.Second));
                        break;
                    case SetOperation.Union:
                        EnterGroup(")", SetRendering.CloseGroup);
                        Visit(step.Node, SetRendering.Union);
                        break;
                    case SetOperation.Intersection or SetOperation.Subtraction:
                        // Flatten successive constraints to keep a flat ICU
                        // set from producing deeply nested PCRE2 groups.
                        EnterGroup("(?s:.))", SetRendering.ConsumeAndClose);
                        Visit(step.Node, SetRendering.Conjunction);
                        break;
                    case SetOperation.Complement:
                        EnterGroup("(?s:.))", SetRendering.ConsumeAndClose);
                        Assertion(node.First, "(?!");
                        break;
                }
            }
            return !ExceedsLengthBound;

            void Visit(int node, SetRendering mode) => pending.Push((node, mode, null));

            void Write(string text, SetRendering mode = SetRendering.Expression) => pending.Push((0, mode, text));

            void EnterGroup(string closing, SetRendering mode)
            {
                target.Append("(?:");
                depth++;
                Write(closing, mode);
            }

            // Assertions test membership at the current code point while the
            // group consumes it once. All introduced groups are noncapturing.
            void Assertion(int node, string opening)
            {
                Write(")", SetRendering.CloseGroup);
                Visit(node, SetRendering.Expression);
                Write(opening, SetRendering.OpenAssertion);
            }
        }
    }

    private (int Index, bool Quoted) SkipSetQuotes(int index, bool quoted)
    {
        while (index + 1 < source.Length && source[index] == '\\' && source[index + 1] == (quoted ? 'E' : 'Q'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            index += 2;
            quoted = !quoted;
        }
        return (index, quoted);
    }

    private bool ReadSetCharacter(bool quoted, out int point)
    {
        point = -1;
        if (position == source.Length || !quoted && source[position] is '[' or ']') { return false; }
        if (!quoted && Take('\\')) { return ReadEscape(inSet: true, out point, out _); }
        if (!Rune.TryGetRuneAt(source, position, out var rune)) { return false; }
        point = rune.Value;
        if (point is '-' or '^' or '[' or ']' or '\\' or '|' or '&' or '~') { target.Append('\\'); }
        target.Append(source.AsSpan(position, rune.Utf16SequenceLength));
        position += rune.Utf16SequenceLength;
        return true;
    }

    private enum SetOperation { Union, Intersection, Subtraction, Complement, Class, NegatedClass, Atom }
    private enum SetItem { None, Literal, Range, Set }
    private enum SetRendering { Expression, Union, Conjunction, OpenAssertion, CloseGroup, ConsumeAndClose }

    private readonly record struct SetNode(SetOperation Operation, int First, int Second);

    private struct SetFrame(bool negated)
    {
        public readonly bool Negated = negated;
        public int Higher = -1;
        public int Lower = -1;
        public SetOperation HigherOperation;
        public SetOperation LowerOperation;
        public SetItem Previous;
        public bool AtOpening = true;
    }
}
