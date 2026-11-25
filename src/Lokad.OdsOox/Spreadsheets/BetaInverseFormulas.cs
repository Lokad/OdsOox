namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string CompileBetaInverse(LetScope scope, string probability, string alpha, string beta,
        string lower, string upper, bool pointwise, bool unitAlpha, bool unitBeta)
    {
        requiresSingleCellArray = true;
        var zeroLowerBound = lower == "0";
        var (factor, span) = zeroLowerBound ? ("1", upper) : BindBetaInterval(scope, lower, upper, scaleLargeBounds: true);
        var a = scope.Bind("alpha", $"IFERROR(IF(SIGN({alpha})>0,{alpha},1),1)");
        var b = scope.Bind("beta", $"IFERROR(IF(SIGN({beta})>0,{beta},1),1)");
        var upperProbability = scope.Bind("upperProbability", $"SIGN(STANDARDIZE({probability},1,1))");
        var p = scope.Bind("probability", $"IFERROR(IF((SIGN({probability})>0)*({upperProbability}<0),{probability},0.5),0.5)");
        var q = scope.Bind("complement", $"STANDARDIZE(1,{p},1)");
        var logP = $"LN({p})";
        var logQ = $"IF({p}<1E-20,-{p},IF({p}<0.5,2*ATANH(-{p}/(2-{p})),LN({q})))";
        if (unitAlpha || unitBeta)
        {
            var logProbability = unitAlpha ? logQ : $"IF({p}>0.5,2*ATANH(-{q}/(2-{q})),{logP})";
            var shape = unitAlpha ? b : a;
            var unitDistance = BindUnitBetaDistance(scope, shape, logProbability, span, out var useComplement);
            return WithEndpoints(Interpolate(unitAlpha ? $"NOT({useComplement})" : useComplement, unitDistance));
        }

        var reversed = scope.Bind("reversed", $"{a}>{b}");
        var smaller = scope.Bind("smaller", $"IF({reversed},{b},{a})");
        var larger = scope.Bind("larger", $"IF({reversed},{a},{b})");
        var symmetricMedian = $"(SIGN(STANDARDIZE({p},0.5,1))=0)*(SIGN(STANDARDIZE({a},{b},1))=0)";
        var concentrated = scope.Bind("concentrated", $"({smaller}>=1E10)+{symmetricMedian}");
        var ratio = scope.Bind("shapeRatio", $"{smaller}/{larger}");
        var logRatio = scope.Bind("logShapeRatio", $"IFERROR(LN({ratio}),LN({smaller})-LN({larger}))");
        // The ratio can be subnormal before the seed divides by a tiny shape.
        // Apply its leading logarithmic term after that division.
        var linearShapeRatio = $"{ratio}<1E-200";
        var logShapeSum = scope.Bind("logShapeScale", $"IF({linearShapeRatio},0,2*ATANH({ratio}/(2+{ratio})))");
        var (normalization, logMode) = BindBetaQuantileNormalization(scope, smaller, larger, ratio, logRatio, logShapeSum, pointwise);
        var seedOffset = scope.Bind("seedOffset", $"{normalization}+IF({linearShapeRatio},1/{larger},0)");
        var leftStart = BindBetaEndpointLogSeed(scope, a, smaller, logShapeSum, $"{reversed}*{logRatio}", logP, seedOffset);
        var rightStart = BindBetaEndpointLogSeed(scope, b, smaller, logShapeSum, $"(1-{reversed})*{logRatio}", logQ, seedOffset);
        var fromLower = scope.Bind("nearLower", $"{leftStart}<LN(0.002)-LN(IF({b}>1,{b},1))");
        var fromUpper = scope.Bind("nearUpper", $"{rightStart}<LN(0.002)-LN(IF({a}>1,{a},1))");
        var endpoint = scope.Bind("endpoint", $"({fromLower}+{fromUpper})>0");
        var smallTail = scope.Bind("smallTail", $"({p}<=1E-5)+({q}<=1E-5)");
        var fromHigh = scope.Bind("fromHigh", $"IF({fromLower},0,IF({fromUpper},1,IF({smallTail},{p}>0.5,{reversed})))");
        var first = scope.Bind("first", $"IF({concentrated},1,IF({fromHigh},{b},{a}))");
        var second = scope.Bind("second", $"IF({concentrated},1,IF({fromHigh},{a},{b}))");
        var seed = scope.Bind("seed", $"IF({endpoint},IF({fromHigh},{rightStart},{leftStart}),-1)");
        var endpointLog = BindBetaEndpointLogQuantile(scope, first, second, seed);

        var selected = scope.Bind("selectedProbability", $"IF({fromHigh},{q},{p})");
        // As b tends to zero, the lower mass divided by b has a finite limit.
        // Scale the shape and probability together before invoking the native inverse.
        var lift = scope.Bind("liftShape", $"({second}<1E-12)*({first}>=0.25)");
        var effectiveSecond = scope.Bind("effectiveShape", $"IF({lift},1E-12,{second})");
        var effectiveProbability = scope.Bind("effectiveProbability", $"IF({lift},({selected}/{second})*1E-12,{selected})");
        var farTail = scope.Bind("farTail", $"{smallTail}*"
            + $"(({smaller}>=0.25)+(({first}>=0.25)*({effectiveProbability}<=1E-9*{effectiveSecond})))>0");
        var solveTail = scope.Bind("solveTail", $"{farTail}*NOT({endpoint}+{concentrated})");
        // At this scale the large shape affects the physical distance but does not
        // affect the continued fraction at binary64 precision. Keep its products finite.
        var tailA = scope.Bind("alpha", TailShape(first));
        var tailB = scope.Bind("beta", TailShape(effectiveSecond));
        var tailProbability = scope.Bind("tailProbability", $"LN(IF({solveTail},{effectiveProbability},0.001))");
        var peak = $"IF({solveTail},{logMode}+IF({lift},LN(1E-12)-LN({second}),0),-LN(4))";
        var distance = BindBetaInverseTail(scope, tailA, tailB, tailProbability, peak, pointwise);
        var logOdds = scope.Bind("logOdds", $"LN({first})-LN({effectiveSecond})-{distance}");
        var odds = scope.Bind("odds", $"EXP(-ABS({logOdds}))");
        var tailLog = $"-ABS({logOdds})-2*ATANH({odds}/(2+{odds}))";
        var nearest = scope.Bind("nearestEndpoint", $"ABS({fromHigh}-{solveTail}*({logOdds}>0))");
        var gamma = scope.Bind("gamma", $"_xlfn.GAMMA.INV({selected},{first},1)");
        // First-order correction to the gamma limit, in normalized beta coordinates.
        var gammaLog = $"LN({gamma})-LN({second})+LN(1+(1-{first}-{gamma})/{second}/2)";
        var skew = $"({second}/({first}+4)>=8E6)";
        var logarithm = scope.Bind("logarithm", $"IF({endpoint},{endpointLog},IF({farTail},{tailLog},{gammaLog}))");
        var native = $"{span}*_xlfn.BETA.INV({effectiveProbability},{first},{effectiveSecond})";
        var small = $"IF({logarithm}<-708,EXP({logarithm}+LN({span})),{span}*EXP({logarithm}))";
        var shift = $"IF({endpoint}+{farTail}+{skew},{small},{native})";
        return WithEndpoints($"IF({concentrated},{NormalQuantile()},{Interpolate(nearest, shift)})");

        string TailShape(string shape)
        {
            var capped = pointwise ? $"IF({shape}>1E30,1E30,{shape})" : $"MIN({shape},1E30)";
            return $"IF({solveTail},{capped},1)";
        }

        string WithEndpoints(string interior)
        {
            var invalid = $"(SIGN({span})<=0)+(SIGN({alpha})<=0)+(SIGN({beta})<=0)+(SIGN({probability})<0)+({upperProbability}>0)";
            return $"IF({invalid},#NUM!,IF(SIGN({probability})=0,{lower},IF({upperProbability}=0,{upper},{interior})))";
        }

        string Interpolate(string fromHigh, string shift)
        {
            var movement = $"(2*{fromHigh}-1)*{shift}";
            return zeroLowerBound ? $"STANDARDIZE({fromHigh}*{upper},{movement},1)"
                : $"STANDARDIZE(IF({fromHigh},{upper},{lower})*{factor},{movement},1)/{factor}";
        }

        string NormalQuantile()
        {
            // Keep the displacement in the authored interval. A normalized quantile
            // can round to the mean before a large interval makes the difference visible.
            var divisor = scope.Bind("shapeScale", $"1+{ratio}");
            var tail = pointwise ? $"IF({p}>0.5,{q},{p})" : $"MIN({p},{q})";
            var z = scope.Bind("normalQuantile", $"(1-2*({p}>0.5))*_xlfn.NORM.S.INV({tail})");
            var step = $"({z}*{ratio}/SQRT({smaller})/SQRT({divisor}))";
            // The first skewness term also retains the asymmetric median when the mean is zero.
            var skew = $"({z}*{z}-1)*(1-{ratio})*(1-2*{reversed})/(3*{divisor})/{larger}";
            if (zeroLowerBound)
            {
                // With a zero lower bound, the next correction is below the relative
                // precision of the result even at the smallest shape in this branch.
                return $"{span}*((IF({reversed},1,{ratio})+{step}+{skew})/{divisor})";
            }

            var origin = $"IF({reversed},{upper},{lower})";
            var opposite = $"IF({reversed},{lower},{upper})";
            var center = $"STANDARDIZE({origin}*{factor},-{opposite}*{factor}*{ratio},1)/{divisor}";
            var correction = $"IF({smaller}<1E10,0,((1-{ratio})^2*({z}*{z}-7)-9*{ratio}*({z}*{z}-3))/(36*{divisor})/{smaller})";
            var displacement = $"{span}*(({step}*(1+{correction})+{skew})/{divisor})";
            return $"STANDARDIZE({center},-({displacement}),1)/{factor}";
        }
    }

    private static string BindUnitBetaDistance(LetScope scope, string shape, string logProbability, string span,
        out string useComplement)
    {
        // For a unit shape, one endpoint distance is a power of the tail probability.
        var logTail = scope.Bind("logTail", logProbability);
        var exponent = scope.Bind("exponent", $"IFERROR({logTail}/{shape},-1E100)");
        var logSize = scope.Bind("logSize", $"LN(-{logTail})-LN({shape})");
        useComplement = scope.Bind("useComplement", $"{exponent}>=-0.6931471805599453");
        var logSpan = scope.Bind("logSpan", $"LN({span})");
        var power = $"IF({exponent}<-708,EXP({exponent}+{logSpan}),EXP({exponent})*{span})";
        var remainder = $"IF({logSize}<-708,EXP({logSize}+{logSpan}),"
            + $"IF({exponent}>-0.001,-{exponent}*{span}*(1+{exponent}*(0.5+{exponent}*(1/6+{exponent}/24))),"
            + $"STANDARDIZE(1,EXP({exponent}),1)*{span}))";
        return $"IF({useComplement},{remainder},{power})";
    }
}
