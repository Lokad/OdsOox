namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileConfidenceMargin(LetScope scope, string alpha, string deviation, string size,
        bool student, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "count", size, Binary64IntegralLimit, pointwise);
        var root = scope.Bind("root", $"SQRT({count})");
        var gap = scope.Bind("gap", $"STANDARDIZE(1,{alpha},1)");
        string margin;
        if (student)
        {
            var degrees = scope.Bind("degrees", $"{count}-1");
            var quantile = scope.Bind("student", CompileUnsignedStudentQuantile(scope, degrees, alpha, alpha, gap, oneTail: false));
            // A one-degree quantile can overflow even though its scaled confidence margin is finite.
            var cauchy = $"IFERROR((2/PI()/{root})*({deviation}/{alpha}),"
                + $"EXP(LN({deviation})-LN({alpha})+LN(2/PI())-LN({root})))";
            margin = $"IF({count}=1,#DIV/0!,IFERROR(IF(({degrees}=1)*({alpha}<1E-8),{cauchy},{quantile}/{root}*{deviation}),#NUM!))";
        }
        else
        {
            var quantile = BindNormalUpperQuantile(scope, alpha, "TRUE()");
            margin = $"IFERROR({quantile}*{deviation}/{root},{quantile}*({deviation}/{root}))";
        }
        return $"IF((SIGN({alpha})<=0)+(SIGN({gap})<=0)+(SIGN({deviation})<=0)+(SIGN({size})<0)+({count}<1),#NUM!,{margin})";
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
