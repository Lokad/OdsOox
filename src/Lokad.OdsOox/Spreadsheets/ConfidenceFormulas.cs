namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileConfidenceMargin(LetScope scope, string alpha, string deviation, string size,
        bool student, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "count", size, Binary64IntegralLimit, pointwise);
        var root = scope.Bind("root", $"SQRT({count})");
        var gap = scope.Bind("gap", $"STANDARDIZE(1,{alpha},1)");
        var quantile = student ? StudentQuantile() : BindNormalUpperQuantile(scope, alpha, "TRUE()");
        var margin = $"IFERROR({quantile}*{deviation}/{root},{quantile}*({deviation}/{root}))";
        if (student) { margin = $"IF({count}=1,#DIV/0!,{margin})"; }
        return $"IF((SIGN({alpha})<=0)+(SIGN({gap})<=0)+(SIGN({deviation})<=0)+(SIGN({size})<0)+({count}<1),#NUM!,{margin})";

        string StudentQuantile()
        {
            var degrees = scope.Bind("degrees", $"{count}-1");
            var reciprocal = scope.Bind("reciprocal", $"1/{degrees}");
            var cauchy = $"IF({alpha}>0.5,TAN((PI()/2)*{gap}),1/TAN((PI()/2)*{alpha}))";
            var twoDegrees = $"SQRT(2)*{gap}/(SQRT({alpha})*SQRT(2-{alpha}))";

            // The central slope is twice the t density at zero. Use the log gamma ratio
            // for small degrees and its expansion to avoid cancellation at large degrees.
            var betaRatio = $"EXP(GAMMALN({degrees}/2)-GAMMALN(({degrees}+1)/2))";
            var center = $"IF({degrees}<256,({gap}/2)*SQRT({degrees}*PI())*{betaRatio},"
                + $"({gap}/2)*SQRT(2*PI())*EXP({reciprocal}/4-{reciprocal}^3/24))";
            var large = scope.Bind("large", $"{degrees}>=1E12");
            var normal = BindNormalUpperQuantile(scope, alpha, large);
            var asymptotic = $"{normal}+({normal}*({normal}^2+1)/4)*{reciprocal}";

            // For x = df / (df + t^2), the two-tailed probability is I_x(df/2, 1/2).
            // At x < exp(-30) the leading term of the incomplete beta gives the tail
            // to binary64 precision needed here, without evaluating t^2.
            var a = scope.Bind("beta", $"{degrees}/2");
            var logX = scope.Bind("logx", $"IF(({degrees}>=3)*({degrees}<=50)*({alpha}>0)*({alpha}<1E-20),"
                + $"(LN({alpha})+LN({a})+GAMMALN({a})+GAMMALN(0.5)-GAMMALN({a}+0.5))/{a},0)");
            var far = $"SQRT({degrees})*EXP(-{logX}/2)*SQRT(1-EXP({logX}))";
            var ordinary = $"_xlfn.T.INV.2T({alpha},{degrees})";
            return scope.Bind("student", $"IF({degrees}=1,{cauchy},IF({degrees}=2,{twoDegrees},"
                + $"IF({gap}<1E-7,{center},IF({large},{asymptotic},IF({logX}<-30,{far},{ordinary})))))");
        }
    }

    private static string BindNormalUpperQuantile(LetScope scope, string alpha, string needed)
    {
        // Symmetry avoids subtracting a small probability from one. When alpha/2 falls
        // below the normal binary64 range, refine the quantile using the log survival tail.
        var extreme = scope.Bind("extreme", $"({needed})*({alpha}>0)*({alpha}<POWER(2,-1020))");
        var target = scope.Bind("tailp", $"IF({extreme},LN({alpha})-LN(2),0)");
        var q = scope.Bind("tailq0", $"IF({extreme},-_xlfn.NORM.S.INV({alpha}),0)");
        for (var step = 1; step <= 3; step++)
        {
            var fraction = q;
            for (var term = 8; term >= 1; term--)
            { fraction = $"{q}+{Dimension(term)}/({fraction})"; }
            var index = Dimension(step);
            var mills = scope.Bind("tailr" + index, $"IF({extreme},1/({fraction}),0)");
            var logTail = $"-({q}/2)*{q}-LN(2*PI())/2+LN({mills})";
            q = scope.Bind("tailq" + index, $"IF({extreme},{q}+({logTail}-{target})*{mills},0)");
        }
        return scope.Bind("normal", $"IF({extreme},{q},IF({needed},-_xlfn.NORM.S.INV({alpha}/2),0))");
    }
}
