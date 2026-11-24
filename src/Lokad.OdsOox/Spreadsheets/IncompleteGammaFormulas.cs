using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindGammaDevianceFactor(LetScope scope, string u, string small)
    {
        // Expand 2 (u - log(1 + u)) / u^2 to retain the deviance near the mean.
        Span<double> devianceTerms = stackalloc double[22];
        for (var i = 0; i < devianceTerms.Length; i++)
        { devianceTerms[i] = (i % 2 == 0 ? 2.0 : -2.0) / (i + 2); }
        return scope.Bind("factor", $"IF({small},{Polynomial(u, devianceTerms)},0)");
    }

    private static string BindGammaStirlingCorrection(LetScope scope, string inverse)
    {
        var square = scope.Bind("inv2", $"{inverse}^2");
        return $"{inverse}*(1/12+{square}*(-1/360+{square}*(1/1260+{square}*(-1/1680+{square}/1188))))";
    }

    private static string BindAsymptoticGammaTail(LetScope scope, string a, string u, string scaled, string small,
        string factor, string deviance, string logScale, string inverse, bool lower)
    {
        // DLMF 8.12.4 and 8.12.7–8.12.10. Expand the coefficients at the removable singularity u = 0.
        ReadOnlySpan<double> constantTerms =
        [
            -0.33333333333333331, 0.083333333333333329, -0.042592592592592592, 0.027237654320987653,
            -0.019477513227513229, 0.01489620076425632, -0.011915478640015678, 0.0098422305200372324,
            -0.0083280935121802322, 0.0071803483850698593, -0.0062844192721012142, 0.0055682526178851138,
            -0.0049844456844156584,
        ];
        ReadOnlySpan<double> linearTerms =
        [
            -0.0018518518518518519, -0.003472222222222222, 0.0038029100529100527, -0.003429049088771311,
            0.0029881319811875368, -0.0025972581998334313, 0.0022708655428187751, -0.002001612631813119,
            0.0017789427446165951, -0.0015934139242758903,
        ];
        ReadOnlySpan<double> quadraticTerms =
        [
            0.0041335978835978834, -0.0026813271604938273, 0.0016653806584362139, -0.0010337630744170097,
            0.00063890225774549335, -0.00038609516577918284,
        ];
        var eta = scope.Bind("eta", $"IF({small},{u}*SQRT({factor}),SIGN({u})*SQRT(2*{deviance}/{a}))");
        var z = scope.Bind("z", $"IF({small},{scaled}*SQRT({factor}),SIGN({u})*SQRT(2*{deviance}))");
        var c0 = scope.Bind("c00", $"IF({small},{Polynomial(u, constantTerms)},1/{u}-1/{eta})");
        var c1 = scope.Bind("c01", $"IF({small},{Polynomial(u, linearTerms)},1/{eta}^3-1/{u}^3-1/{u}^2-1/(12*{u}))");
        var farC2 = $"-3/{eta}^5+(1+{u})*(3/{u}^5+2/{u}^4+1/(12*{u}^3))+1/(288*{u})";
        var c2 = scope.Bind("c02", $"IF({small},{Polynomial(u, quadraticTerms)},{farC2})");
        var correction = $"EXP(-{deviance}-{logScale})*({c0}+{inverse}*({c1}+{inverse}*{c2}))";
        return lower
            ? $"_xlfn.ERFC.PRECISE(-{z}/SQRT(2))/2-{correction}"
            : $"_xlfn.ERFC.PRECISE({z}/SQRT(2))/2+{correction}";
    }

    private static string Polynomial(string argument, ReadOnlySpan<double> terms)
    {
        var expression = terms[^1].ToString("R", CultureInfo.InvariantCulture);
        for (var i = terms.Length - 2; i >= 0; i--)
        {
            var term = terms[i].ToString("R", CultureInfo.InvariantCulture);
            var sign = terms[i] < 0 ? "" : "+";
            expression = $"({expression}*{argument}{sign}{term})";
        }
        return expression;
    }
}
