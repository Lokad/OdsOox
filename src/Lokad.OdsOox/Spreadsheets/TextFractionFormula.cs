using System.Text.RegularExpressions;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct TextFractionInput(string Number, string Integer, string Remainder);

    private static TextFractionInput BindTextFractionInput(LetScope scope, string number)
    {
        var magnitude = scope.Bind("magnitude", $"ABS({number})");
        var integer = BindNonnegativeFloor(scope, "whole", magnitude);
        var fraction = scope.Bind("fraction", $"STANDARDIZE({magnitude},{integer},1)");
        return new(number, integer, fraction);
    }

    private string FormatTextFraction(LetScope scope, TextFractionInput input, Match format, string fallback, string skipArray)
    {
        var numeratorWidth = Dimension(format.Groups[1].Length);
        var denominatorPicture = format.Groups[2].Value;
        var fixedDenominator = denominatorPicture[0] != '?';
        var denominatorWidth = Dimension(denominatorPicture.Length);
        var (number, integer, fraction) = input;
        string numerator;
        string denominator;
        if (fixedDenominator)
        {
            denominator = denominatorPicture;
            var scaled = scope.Bind("scaled", $"{fraction}*{denominator}");
            var floor = BindNonnegativeFloor(scope, "numerator", scaled);
            // Compare the distances to the two adjacent fractions. Ties keep the lower one.
            var below = $"STANDARDIZE({fraction},{floor}/{denominator},1)";
            var above = $"STANDARDIZE(({floor}+1)/{denominator},{fraction},1)";
            numerator = scope.Bind("approx", $"{floor}+(SIGN(STANDARDIZE({below},{above},1))>0)");
        }
        else
        {
            requiresSingleCellArray = true;
            (numerator, denominator) = BindTextFractionNeighbors(scope, fraction, denominatorPicture.Length, skipArray);
        }

        var whole = scope.Bind("integer", $"{integer}+({numerator}>={denominator})");
        var proper = scope.Bind("proper", $"IF({numerator}>={denominator},0,{numerator})");
        var figure = scope.Bind("figure", "_xlfn.UNICHAR(8199)");
        var integralText = $"IF(AND({whole}=0,{proper}<>0),\"\",TEXT({whole},\"0\"))";
        var sign = $"IF(AND({number}<0,OR({whole}<>0,{proper}<>0)),\"-\",\"\")";
        var absent = $"REPT({figure},{numeratorWidth})&\" \"";
        if (!fixedDenominator) { absent += $"&REPT({figure},{denominatorWidth})"; }
        var numeratorText = scope.Bind("numtext", $"TEXT({proper},\"0\")");
        var denominatorText = fixedDenominator ? WorkbookFormulaString(denominatorPicture)
            : scope.Bind("dentext", $"TEXT({denominator},\"0\")");
        var present = $"REPT({figure},MAX(0,{numeratorWidth}-LEN({numeratorText})))&{numeratorText}&\"/\"&{denominatorText}";
        if (!fixedDenominator) { present += $"&REPT({figure},MAX(0,{denominatorWidth}-LEN({denominatorText})))"; }
        var rendered = $"{sign}&{integralText}&\" \"&IF({proper}=0,{absent},{present})";
        const string positiveLimit = "4294967296";
        return $"IF(ISNUMBER({number}),IF(SIGN(STANDARDIZE({number},{positiveLimit},1))>=0,\"#FMT\",{rendered}),{fallback})";
    }

    private static (string Numerator, string Denominator) BindTextFractionNeighbors(LetScope scope, string fraction, int width, string skipArray)
    {
        var limit = new string('9', width);
        var divisors = scope.Bind("divisors", $"IF({skipArray},1,_xlfn.SEQUENCE({limit}))");
        var numerators = scope.Bind("numerators", $"INT({fraction}*{divisors})");
        var lower = scope.Bind("lower", $"{numerators}/{divisors}");
        var upper = scope.Bind("upper", $"({numerators}+1)/{divisors}");
        // The closest fractions on either side are the extrema of these
        // arrays. The first occurrence of an extremum has the smallest divisor.
        var lowerDivisor = scope.Bind("ld", $"_xlfn.XMATCH(MAX({lower}),{lower},0)");
        var upperDivisor = scope.Bind("ud", $"_xlfn.XMATCH(MIN({upper}),{upper},0)");
        var lowerNumerator = scope.Bind("ln", $"INDEX({numerators},{lowerDivisor})");
        var upperNumerator = scope.Bind("un", $"INDEX({numerators},{upperDivisor})+1");
        // Compare with the midpoint after cross-multiplication. Dividing the
        // distances before comparing can lose a tie at the workbook's precision.
        var midpoint = $"{lowerNumerator}*{upperDivisor}+{upperNumerator}*{lowerDivisor}";
        var scaled = $"2*{lowerDivisor}*{upperDivisor}*{fraction}";
        var comparison = scope.Bind("compare", $"SIGN(STANDARDIZE({midpoint},{scaled},1))");
        var chooseLower = scope.Bind("choose", $"OR({comparison}>0,AND({comparison}=0,{lowerDivisor}<={upperDivisor}))");
        var numerator = scope.Bind("approx", $"IF({chooseLower},{lowerNumerator},{upperNumerator})");
        var denominator = scope.Bind("divisor", $"IF({chooseLower},{lowerDivisor},{upperDivisor})");
        return (numerator, denominator);
    }
}
