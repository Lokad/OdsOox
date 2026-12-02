namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string Utf16Search(string pattern, string text, string? start, bool versionOne, bool scalarWildcard)
    {
        const string prefix = "_xlpm.searchPos.";
        var native = NativeSearch(pattern, text, start);
        var scope = new LetScope(prefix, nested: true);

        if (!scalarWildcard)
        {
            if (versionOne)
            {
                var found = scope.Bind("found", native);
                return scope.Finish($"IF({found}=1,1,{found}-{SupplementaryPairCount(text, found + "-1")})",
                    logical: false, out _);
            }

            if (start is null) { return native; }
            var length = scope.Bind("size", $"LEN({text})");
            var ordinal = scope.Bind("ordinal", $"TRUNC({start})");
            var forward = new LetScope(prefix, nested: true);
            var (_, starts) = BindWidths(forward, text, length, "end");
            var search = forward.Finish(NativeSearch(pattern, text, $"1+SUMPRODUCT(--({starts}<{ordinal}))"),
                logical: false, out _);
            return scope.Finish($"IF({length}=0,{native},IF({ordinal}=1,{NativeSearch(pattern, text, null)},{search}))",
                logical: false, out _);
        }

        return ScalarWildcard();

        static string NativeSearch(string key, string subject, string? offset)
            => offset is null ? $"SEARCH({key},{subject})" : $"SEARCH({key},{subject},{offset})";

        static (string Width, string Starts) BindWidths(LetScope widths, string subject, string length, string endName)
            => BindUtf16CharacterStarts(widths, subject, length, "width", endName, prefix + "idx", prefix + "acc", prefix + "unit");

        string ScalarWildcard()
        {
            // Each wildcard token expands to at most seven UTF-16 units. Leave
            // room for the anchored prefix and keep native SEARCH for longer keys.
            const string matchPrefix = "(?s)\\A(.*?)";
            var maximumKey = Dimension((32767 - matchPrefix.Length) / 7);
            var subject = scope.Bind("subject", text);
            var length = scope.Bind("length", $"LEN({subject})");
            var ordinal = scope.Bind("ordinal", start is null ? "1" : $"TRUNC({start})");
            // The outer operand guard already checked the coerced ordinal.
            // Repeating that expression in the fallback can corrupt Calc's
            // import of the dormant regex calls in explicit-start formulas.
            var fallback = NativeSearch(pattern, subject, start is null ? null : ordinal);
            var coordinates = new LetScope(prefix, nested: true);
            string point, orphan, suffixStart, outside, hasPair;
            if (versionOne)
            {
                var preceding = $"IF(OR({ordinal}<=2,{ordinal}>{length}),0,{SupplementaryPairCount(subject, ordinal + "-2")})";
                point = coordinates.Bind("point", $"{ordinal}-{preceding}");
                orphan = coordinates.Bind("orphan",
                    $"IF({ordinal}=1,FALSE(),IFERROR(_xlfn.UNICODE(MID({subject},{ordinal}-1,2))>65535,FALSE()))");
                suffixStart = $"{ordinal}+--{orphan}";
                outside = $"{ordinal}>{length}";
                hasPair = $"IF({length}<2,FALSE(),{SupplementaryPairCount(subject, length + "-1")}>0)";
            }
            else
            {
                var (width, starts) = BindWidths(coordinates, subject, length, "ends");
                point = coordinates.Bind("point", $"1+SUMPRODUCT(--({starts}<{ordinal}))");
                orphan = coordinates.Bind("orphan", $"SUMPRODUCT(--({starts}={ordinal}))=0");
                suffixStart = point;
                outside = $"{ordinal}>SUM({width})";
                hasPair = $"SUM({width})>{length}";
            }

            var matched = new LetScope(prefix, nested: true);
            var suffix = matched.Bind("tail", $"MID({subject},{suffixStart},{length})");
            var body = matched.Bind("regex", WildcardRegexBody(pattern, ReplaceWildcardToken));
            var first = matched.Bind("lead", $"LEFT({pattern},1)");
            // Starting on a low surrogate leaves one wildcard character. Test
            // the remaining pattern on the real suffix without a placeholder.
            var orphanMatch = $"IF({first}=\"?\",_xlfn.REGEXTEST({suffix},\"\\A\"&MID({body},7,LEN({body})),1),"
                + $"IF({first}=\"*\",_xlfn.REGEXTEST({suffix},\"\\A\"&{body},1),FALSE()))";

            var match = new LetScope(prefix, nested: true);
            var before = match.Bind("prefix", $"INDEX(_xlfn.REGEXEXTRACT({suffix},{WorkbookFormulaString(matchPrefix)}&{body},2,1),1,1)");
            var beforeLength = $"LEN({before})";
            if (versionOne)
            {
                beforeLength += $"-IF(LEN({before})<2,0,{SupplementaryPairCount(before, $"LEN({before})-1")})";
            }
            var search = $"IFERROR({match.Finish($"{point}+{beforeLength}", logical: false, out _)},#VALUE!)";
            var found = matched.Finish($"IF(IF({orphan},{orphanMatch},FALSE()),{point},IF({suffix}=\"\",#VALUE!,{search}))",
                logical: false, out _);
            var projected = $"IF({outside},#VALUE!,{found})";
            var converted = coordinates.Finish($"IF({hasPair},{projected},{fallback})", logical: false, out _);
            return scope.Finish($"IF(OR({length}=0,LEN({pattern})>{maximumKey}),{fallback},{converted})",
                logical: false, out _);
        }
    }
}
