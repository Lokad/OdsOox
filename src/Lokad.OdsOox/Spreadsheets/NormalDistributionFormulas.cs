using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string FisherTransformBindingPrefix = "_xlpm.fs.";

    private static bool IsDistributionFunction(string name) => name is "STANDARDIZE" or "NORMDIST" or "NORMINV"
        or "LEGACY.NORMSDIST" or "LEGACY.NORMSINV" or "COM.MICROSOFT.NORM.DIST" or "COM.MICROSOFT.NORM.INV"
        or "COM.MICROSOFT.NORM.S.DIST" or "COM.MICROSOFT.NORM.S.INV"
        or "LOGNORMDIST" or "LOGINV" or "COM.MICROSOFT.LOGNORM.DIST" or "COM.MICROSOFT.LOGNORM.INV"
        or "CONFIDENCE" or "COM.MICROSOFT.CONFIDENCE.NORM" or "COM.MICROSOFT.CONFIDENCE.T" or "PHI" or "GAUSS"
        or "POISSON" or "COM.MICROSOFT.POISSON.DIST" or "WEIBULL" or "COM.MICROSOFT.WEIBULL.DIST"
        or "BINOMDIST" or "COM.MICROSOFT.BINOM.DIST" or "BINOM.DIST.RANGE" or "CRITBINOM" or "COM.MICROSOFT.BINOM.INV"
        or "NEGBINOMDIST" or "COM.MICROSOFT.NEGBINOM.DIST"
        or "HYPGEOMDIST" or "COM.MICROSOFT.HYPGEOM.DIST"
        or "EXPONDIST" or "COM.MICROSOFT.EXPON.DIST" or "GAMMA" or "GAMMALN" or "COM.MICROSOFT.GAMMALN.PRECISE"
        or "GAMMADIST" or "COM.MICROSOFT.GAMMA.DIST" or "FISHER" or "FISHERINV"
        || IsGammaInverse(name) || IsChiSquare(name) || IsStudentDistribution(name) || IsStudentInverse(name)
        || IsFDistribution(name) || IsFInverse(name) || IsBetaDistribution(name) || IsBetaInverse(name) || IsErrorFunction(name);

    private static bool IsGammaInverse(string name) => name is "GAMMAINV" or "COM.MICROSOFT.GAMMA.INV";

    private static bool IsChiSquare(string name) => name is
        "CHISQDIST" or "LEGACY.CHIDIST" or "COM.MICROSOFT.CHISQ.DIST" or "COM.MICROSOFT.CHISQ.DIST.RT"
        or "CHISQINV" or "LEGACY.CHIINV" or "COM.MICROSOFT.CHISQ.INV" or "COM.MICROSOFT.CHISQ.INV.RT";

    private static bool IsStudentDistribution(string name) => name is
        "LEGACY.TDIST" or "COM.MICROSOFT.T.DIST" or "COM.MICROSOFT.T.DIST.RT" or "COM.MICROSOFT.T.DIST.2T";

    private static bool IsStudentInverse(string name) => name is "TINV" or "COM.MICROSOFT.T.INV" or "COM.MICROSOFT.T.INV.2T";

    private static bool IsFDistribution(string name) => name is "FDIST" or "LEGACY.FDIST" or "COM.MICROSOFT.F.DIST" or "COM.MICROSOFT.F.DIST.RT";

    private static bool IsFInverse(string name) => name is "FINV" or "LEGACY.FINV" or "COM.MICROSOFT.F.INV" or "COM.MICROSOFT.F.INV.RT";

    private static bool IsBetaDistribution(string name) => name is "BETADIST" or "COM.MICROSOFT.BETA.DIST";

    private static bool IsBetaInverse(string name) => name is "BETAINV" or "COM.MICROSOFT.BETA.INV";

    private static (int Minimum, int Maximum) DistributionArity(string name) => name switch
    {
        "LEGACY.NORMSDIST" or "LEGACY.NORMSINV" or "COM.MICROSOFT.NORM.S.INV" or "PHI" or "GAUSS"
            or "GAMMA" or "GAMMALN" or "COM.MICROSOFT.GAMMALN.PRECISE"
            or "ERFC" or "COM.MICROSOFT.ERF.PRECISE" or "COM.MICROSOFT.ERFC.PRECISE" or "FISHER" or "FISHERINV" => (1, 1),
        "COM.MICROSOFT.NORM.S.DIST" or "LEGACY.CHIDIST" or "COM.MICROSOFT.CHISQ.DIST.RT"
            or "CHISQINV" or "LEGACY.CHIINV" or "COM.MICROSOFT.CHISQ.INV" or "COM.MICROSOFT.CHISQ.INV.RT"
            or "COM.MICROSOFT.T.DIST.RT" or "COM.MICROSOFT.T.DIST.2T"
            or "TINV" or "COM.MICROSOFT.T.INV" or "COM.MICROSOFT.T.INV.2T" => (2, 2),
        "COM.MICROSOFT.NORM.DIST" or "COM.MICROSOFT.LOGNORM.DIST" or "WEIBULL" or "COM.MICROSOFT.WEIBULL.DIST"
            or "COM.MICROSOFT.GAMMA.DIST" or "BINOMDIST" or "COM.MICROSOFT.BINOM.DIST" or "COM.MICROSOFT.NEGBINOM.DIST" => (4, 4),
        "NORMDIST" or "GAMMADIST" or "BINOM.DIST.RANGE" or "FDIST" or "COM.MICROSOFT.F.DIST" => (3, 4),
        "HYPGEOMDIST" => (4, 5),
        "COM.MICROSOFT.HYPGEOM.DIST" => (5, 5),
        "BETADIST" => (3, 6),
        "COM.MICROSOFT.BETA.DIST" => (4, 6),
        "BETAINV" or "COM.MICROSOFT.BETA.INV" => (3, 5),
        "LOGNORMDIST" => (1, 4),
        "LOGINV" or "COM.MICROSOFT.LOGNORM.INV" => (1, 3),
        "POISSON" or "EXPONDIST" or "CHISQDIST" => (2, 3),
        "ERF" => (1, 2),
        _ => (3, 3)
    };

    private string? CompileDistribution(MappedCall call)
    {
        var standard = call.Name.StartsWith("LEGACY.", StringComparison.Ordinal)
            || call.Name.StartsWith("COM.MICROSOFT.NORM.S.", StringComparison.Ordinal);
        var lognormal = call.Name is "LOGNORMDIST" or "LOGINV" or "COM.MICROSOFT.LOGNORM.DIST" or "COM.MICROSOFT.LOGNORM.INV";
        var inverse = call.Name.EndsWith("INV", StringComparison.Ordinal);
        var standardize = call.Name == "STANDARDIZE";
        var count = call.Arguments.Count;
        var (minimum, maximum) = DistributionArity(call.Name);
        if (count < minimum || count > maximum
            || count == 1 && call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarOperandsStayWithinSheets(call)) { return null; }

        var chiSquare = IsChiSquare(call.Name);
        var student = IsStudentDistribution(call.Name) || IsStudentInverse(call.Name) || call.Name == "COM.MICROSOFT.CONFIDENCE.T";
        var fDistribution = IsFDistribution(call.Name) || IsFInverse(call.Name);
        var betaInverse = IsBetaInverse(call.Name);
        var betaDistribution = IsBetaDistribution(call.Name) || betaInverse;
        var nested = chiSquare || student || fDistribution || betaDistribution || InLetComposition();
        var pointwise = InAuthoredArrayCalculation();
        var prefix = call.Name switch
        {
            "FISHER" or "FISHERINV" => FisherTransformBindingPrefix,
            _ when IsErrorFunction(call.Name) => ErrorFunctionBindingPrefix,
            _ => "_xlpm.nd."
        };
        var compact = call.Name is "HYPGEOMDIST" or "COM.MICROSOFT.HYPGEOM.DIST"
            || chiSquare || student || fDistribution || betaDistribution || IsGammaInverse(call.Name);
        var scope = new LetScope(CalendarPrefix(call, prefix, nested), nested,
            betaDistribution ? NextCompactDistributionBinding : compact ? NextVariableBalanceBinding : null);
        List<string> eagerErrors = [];
        List<string> coercionErrors = [];
        List<(string Value, (int Rows, int Columns)? Extent)> arrays = [];
        string? literalError = null;
        var betaOperands = betaDistribution && !pointwise ? PackBetaOperands() : null;
        var value = Read(0, "x");
        var result = call.Name switch
        {
            "CONFIDENCE" or "COM.MICROSOFT.CONFIDENCE.NORM" or "COM.MICROSOFT.CONFIDENCE.T"
                => CompileConfidenceMargin(scope, value, Read(1, "s"), Read(2, "n"), call.Name == "COM.MICROSOFT.CONFIDENCE.T", pointwise),
            "PHI" => StandardNormalDensity(value),
            "POISSON" or "COM.MICROSOFT.POISSON.DIST"
                => CompilePoisson(scope, value, Read(1, "mean"), count == 2 ? "1" : Read(2, "c"), pointwise),
            "BINOMDIST" or "COM.MICROSOFT.BINOM.DIST"
                => CompileBinomial(scope, value, Read(1, "trials"), Read(2, "chance"), Read(3, "cum"), pointwise),
            "BINOM.DIST.RANGE"
                => CompileBinomialRange(scope, value, Read(1, "chance"), Read(2, "first"), count == 4 ? Read(3, "last") : null, pointwise),
            "CRITBINOM" or "COM.MICROSOFT.BINOM.INV"
                => CompileBinomialInverse(scope, value, Read(1, "chance"), Read(2, "alpha"), pointwise),
            "NEGBINOMDIST" or "COM.MICROSOFT.NEGBINOM.DIST" => CompileNegativeBinomial(scope, value,
                Read(1, "successes"), Read(2, "chance"), count == 4 ? Read(3, "cum") : null, pointwise),
            "HYPGEOMDIST" or "COM.MICROSOFT.HYPGEOM.DIST" => CompileHypergeometric(call, scope, value,
                Read(1, "sample"), Read(2, "marked"), Read(3, "population"), count == 5 ? Read(4, "cum") : "0", pointwise),
            "WEIBULL" or "COM.MICROSOFT.WEIBULL.DIST"
                => CompileWeibull(scope, value, Read(1, "shape"), Read(2, "scale"), Read(3, "c")),
            "EXPONDIST" or "COM.MICROSOFT.EXPON.DIST"
                => CompileExponential(scope, value, Read(1, "rate"), count == 2 ? "1" : Read(2, "c")),
            "GAMMA" => CompileGamma(scope, value),
            "GAMMALN" or "COM.MICROSOFT.GAMMALN.PRECISE" => CompileLogGamma(scope, value),
            "GAMMADIST" or "COM.MICROSOFT.GAMMA.DIST" => CompileGammaDistribution(scope, value, Read(1, "shape"),
                Read(2, "scale"), count == 3 ? "1" : Read(3, "c"), call.Name == "COM.MICROSOFT.GAMMA.DIST", null),
            "GAMMAINV" or "COM.MICROSOFT.GAMMA.INV" => CompileGammaInverse(scope, value, Read(1, "shape"), Read(2, "scale")),
            "CHISQDIST" or "COM.MICROSOFT.CHISQ.DIST" => CompileChiSquare(scope, value, Read(1, "df"),
                count == 2 ? "1" : Read(2, "c"), call.Name == "COM.MICROSOFT.CHISQ.DIST", pointwise),
            "LEGACY.CHIDIST" or "COM.MICROSOFT.CHISQ.DIST.RT" => CompileChiSquare(scope, value, Read(1, "df"),
                null, call.Name == "COM.MICROSOFT.CHISQ.DIST.RT", pointwise),
            "CHISQINV" or "LEGACY.CHIINV" or "COM.MICROSOFT.CHISQ.INV" or "COM.MICROSOFT.CHISQ.INV.RT"
                => CompileChiSquareInverse(scope, value, Read(1, "df"), call.Name is "LEGACY.CHIINV" or "COM.MICROSOFT.CHISQ.INV.RT", pointwise),
            "LEGACY.TDIST" or "COM.MICROSOFT.T.DIST" or "COM.MICROSOFT.T.DIST.RT" or "COM.MICROSOFT.T.DIST.2T"
                => CompileStudentDistribution(scope, call.Name, value, Read(1, "df"), count == 3 ? Read(2, "c") : "0", pointwise),
            "TINV" or "COM.MICROSOFT.T.INV" or "COM.MICROSOFT.T.INV.2T"
                => CompileStudentInverse(scope, value, Read(1, "df"), call.Name == "COM.MICROSOFT.T.INV", pointwise),
            "FDIST" or "COM.MICROSOFT.F.DIST" => CompileFDistribution(scope, value, Read(1, "df1"), Read(2, "df2"),
                FSelector(), call.Name == "FDIST", pointwise),
            "LEGACY.FDIST" or "COM.MICROSOFT.F.DIST.RT"
                => CompileFDistribution(scope, value, Read(1, "df1"), Read(2, "df2"), null, false, pointwise),
            "FINV" or "LEGACY.FINV" or "COM.MICROSOFT.F.INV" or "COM.MICROSOFT.F.INV.RT"
                => CompileFInverse(scope, value, Read(1, "df1"), Read(2, "df2"),
                    call.Name is "LEGACY.FINV" or "COM.MICROSOFT.F.INV.RT", pointwise),
            "BETADIST" or "COM.MICROSOFT.BETA.DIST" => Beta(),
            "BETAINV" or "COM.MICROSOFT.BETA.INV" => BetaInverse(),
            "ERF" => Erf(),
            "COM.MICROSOFT.ERF.PRECISE" => ErrorFunction(value),
            "ERFC" or "COM.MICROSOFT.ERFC.PRECISE" => ComplementaryErrorFunction(value),
            "FISHER" => $"ATANH({value})",
            "FISHERINV" => $"TANH({value})",
            // The error function preserves the centered probability near zero.
            "GAUSS" => CenteredNormalProbability(value),
            _ => Distribution()
        };

        coercionErrors.Reverse();
        if (literalError is not null) { eagerErrors.Add(literalError); }
        if (arrays.Count < 2) { eagerErrors.AddRange(coercionErrors); }
        else
        {
            result = PreserveErrors("args", coercionErrors, result);
            for (var left = 0; left < arrays.Count - 1; left++)
            {
                for (var right = left + 1; right < arrays.Count; right++)
                {
                    var a = arrays[left];
                    var b = arrays[right];
                    var stem = "a" + (left * 4 + right).ToString(CultureInfo.InvariantCulture);
                    result = KeepMissingArrayPositions(scope, stem, a.Value, b.Value, result, a.Extent, b.Extent);
                }
            }
        }
        result = PreserveErrors("err", eagerErrors, result);
        var expression = scope.Count == 0 ? result
            : betaDistribution ? scope.FinishCompact(call, result, CompactVariableBalanceBindings)
            : student || fDistribution || IsGammaInverse(call.Name) ? scope.Finish(call, result, CompactVariableBalanceBindings)
            : scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Beta()
        {
            var alpha = Read(1, "alpha");
            var beta = Read(2, "beta");
            var modern = call.Name == "COM.MICROSOFT.BETA.DIST";
            var cumulative = modern ? BetaSelector(3) : "1";
            var lowerSlot = modern ? 4 : 3;
            var upperSlot = lowerSlot + 1;
            var lower = count > lowerSlot ? Read(lowerSlot, "lower") : "0";
            var upper = count > upperSlot ? Read(upperSlot, "upper") : "1";
            if (!modern && count == 6) { cumulative = BetaSelector(5); }
            return CompileBetaDistribution(scope, value, alpha, beta, lower, upper, cumulative, modern, pointwise);

            string BetaSelector(int slot)
            {
                var argument = call.Arguments[slot];
                if (TrySignedNumericLiteral(argument, out var number) && double.IsFinite(number)) { return number == 0 ? "0" : "1"; }
                var (start, end) = Unwrap(argument);
                if (end == start + 1)
                {
                    var text = tokens[start].Text;
                    if (text.Equals("\"FALSE\"", StringComparison.OrdinalIgnoreCase)) { return "0"; }
                    if (text.Equals("\"TRUE\"", StringComparison.OrdinalIgnoreCase)) { return "1"; }
                }
                return Read(slot, "c");
            }
        }

        string BetaInverse()
        {
            var alpha = Read(1, "alpha");
            var beta = Read(2, "beta");
            var lower = count > 3 ? Read(3, "lower") : "0";
            var upper = count > 4 ? Read(4, "upper") : "1";
            return CompileBetaInverse(scope, value, alpha, beta, lower, upper, pointwise, UnitShape(1), UnitShape(2));

            bool UnitShape(int slot) => TrySignedNumericLiteral(call.Arguments[slot], out var shape) && shape == 1;
        }

        string FSelector()
        {
            if (count == 3 || call.Arguments[3].Start == call.Arguments[3].End) { return "1"; }
            return TrySignedNumericLiteral(call.Arguments[3], out var literal) && double.IsFinite(literal)
                ? literal == 0 ? "0" : "1" : Read(3, "c");
        }

        string Erf()
        {
            var missingStart = call.Arguments[0].Start == call.Arguments[0].End;
            if (count == 1 || call.Arguments[1].Start == call.Arguments[1].End)
            { return missingStart ? "#NUM!" : ErrorFunction(value); }
            var end = Read(1, "end");
            return missingStart ? "#NUM!" : CompileErrorFunctionInterval(scope, value, end);
        }

        string Distribution()
        {
            var mean = standard || count < 2 ? "0" : Read(1, "m");
            var deviation = standard || count < 3 ? "1" : Read(2, "s");
            var cumulative = call.Name == "COM.MICROSOFT.NORM.S.DIST" ? Read(1, "c") : count == 4 ? Read(3, "c") : "1";

            string result;
            if (inverse)
            {
                // Excel's ordinary comparisons can equate an adjacent binary64 value to one.
                var upper = scope.Bind("upper", $"SIGN(STANDARDIZE({value},1,1))");
                var z = scope.Bind("q", $"_xlfn.NORM.S.INV({value})");
                var quantile = standard ? z : $"IFERROR({mean}+{deviation}*{z},({mean}/{deviation}+{z})*{deviation})";
                if (lognormal)
                {
                    var exponent = scope.Bind("exponent", quantile);
                    // An overflowing negative log quantile still gives a rounded result of zero.
                    var exp = $"IF(ISNA({exponent}),{exponent},IF(ISERROR({exponent}),IF(SIGN({z})<0,0,#NUM!),{DistributionExp(exponent)}))";
                    result = $"IF((SIGN({deviation})<=0)+(SIGN({value})<=0)+({upper}>=0),#NUM!,{exp})";
                }
                else
                {
                    result = $"IF((SIGN({deviation})<=0)+(SIGN({value})<0)+({upper}>0),#NUM!,IF((SIGN({value})=0)+({upper}=0),#VALUE!,{quantile}))";
                }
            }
            else
            {
                // Compute the difference before scaling unless that subtraction overflows.
                var input = lognormal ? scope.Bind("logx", $"LN({value})") : value;
                var difference = standard ? value : scope.Bind("d", $"STANDARDIZE({input},{mean},1)");
                var z = standard ? value : scope.Bind("z", $"IFERROR({difference}/{deviation},{input}/{deviation}-{mean}/{deviation})");
                if (standardize)
                {
                    result = $"IF(SIGN({deviation})<0,#NUM!,IF(SIGN({deviation})=0,#DIV/0!,{z}))";
                }
                else
                {
                    var cdf = $"IF({z}<-40,0,IF({z}>40,1,_xlfn.NORM.S.DIST({z},TRUE())))";
                    var density = $"_xlfn.NORM.S.DIST({z},FALSE())/{deviation}";
                    if (lognormal)
                    {
                        // Evaluate both denominator factors in the log domain to retain finite tails.
                        var logDensity = LognormalLogDensity(z, input, deviation);
                        var exponent = scope.Bind("exponent", $"IF(ABS({z})>80,-2048,{logDensity})");
                        density = DistributionExp(exponent);
                    }
                    else if (!standard)
                    {
                        // In the far tail the standard density can underflow before division by a small deviation.
                        var tail = $"EXP(-({z}/2)*{z}-LN({deviation})-LN(2*PI())/2)";
                        density = $"IF((ABS({z})>37)*({deviation}<1),{tail},{density})";
                    }
                    if (!lognormal) { density = $"IF(ABS({z})>64,0,{density})"; }
                    var distribution = $"IF({cumulative}<>0,{cdf},{density})";
                    // A standardized value beyond binary64 still determines the rounded tail.
                    var positive = $"--(IFERROR(SIGN({difference}),SIGN({input}))>0)";
                    var calculated = $"IF(ISNA({z}),{z},IF(ISERROR({z}),IF({cumulative}<>0,{positive},0),{distribution}))";
                    if (lognormal) { calculated = $"IF(SIGN({value})<=0,IF({cumulative}<>0,0,#NUM!),{calculated})"; }
                    result = $"IF(SIGN({deviation})<=0,#NUM!,{calculated})";
                }
            }
            return result;
        }

        string Read(int index, string stem)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (betaOperands?.TryGetValue(index, out var packed) == true)
            {
                coercionErrors.Add(packed);
                return packed;
            }
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return "0"; }
            var (start, end) = Unwrap(argument);
            if (IsLiteralOperandError(argument))
            {
                literalError ??= tokens[start].Text;
                return "0";
            }
            if (NumericLogicalLiteral(start, end) is { } logical) { return logical; }
            if (TrySignedNumericLiteral(argument, out var numberLiteral))
            { return betaInverse && index == 3 && numberLiteral == 0 ? "0" : scope.Bind(stem, Argument(argument)); }

            if (betaInverse && BetaNumericExtent(start, end) is { } extent)
            {
                // Arithmetic produces either numbers or errors. Its references are operands,
                // so the result itself cannot be a blank cell or text requiring coercion.
                var numeric = scope.Bind(stem, Argument(argument));
                if (extent == (1, 1)) { eagerErrors.Add(numeric); }
                else
                {
                    arrays.Add((numeric, extent));
                    coercionErrors.Add(numeric);
                }
                return numeric;
            }
            if (betaInverse && !pointwise && end == start + 1
                && tokens[start] is { Numeric: true, Area: null, ReturnsText: false, MayReturnReference: false })
            {
                var computed = BindCalcScalarOperand(scope, stem, argument);
                eagerErrors.Add(computed);
                return scope.Bind(stem + "number", $"{computed}*1");
            }
            if (betaInverse && end == start + 1 && tokens[start].Text.StartsWith('"'))
            {
                var literal = scope.Bind(stem, tokens[start].Text);
                var coerced = scope.Bind(stem + "number", BindCalcScalarCoercion(scope, stem, literal));
                coercionErrors.Add(coerced);
                return coerced;
            }

            var (raw, reference) = betaDistribution && end == start + 1 && tokens[start] is { Area: { } area, Text: { Length: <= 7 } address }
                && (pointwise || IsSingleCell(area)) ? (address, address) : BindWorksheetScalarOperand(scope, stem, argument, pointwise);
            if (reference is null)
            {
                var candidate = pointwise ? scope.Bind(stem + "scalar", ScalarResultError(raw)) : raw;
                eagerErrors.Add(scope.Bind(stem + "early", $"IF(ISREF({raw}),0,{candidate})"));
            }
            var number = BindCalcNumberWithBlankCells(scope, stem, raw, reference);
            coercionErrors.Add(number);
            if (pointwise && !IsScalarTest(argument)) { arrays.Add((raw, StaticOperandExtent(argument))); }
            return number;
        }

        (int Rows, int Columns)? BetaNumericExtent(int start, int end)
        {
            if (end != start + 3 || tokens[start + 1].Text is not ("+" or "-" or "*" or "/" or "^")) { return null; }
            var left = Extent(start);
            var right = Extent(start + 2);
            if (left is not { } a || right is not { } b
                || !BroadcastCompatible(a.Rows, b.Rows) || !BroadcastCompatible(a.Columns, b.Columns)) { return null; }
            var result = (Math.Max(a.Rows, b.Rows), Math.Max(a.Columns, b.Columns));
            return pointwise || result == (1, 1) ? result : null;

            (int Rows, int Columns)? Extent(int index) => tokens[index].NumericLiteral
                ? (1, 1) : StaticOperandExtent((index, index + 1));
        }

        Dictionary<int, string>? PackBetaOperands()
        {
            List<(int Slot, string Address)> cells = [];
            for (var i = 0; i < count; i++)
            {
                var (first, last) = Unwrap(call.Arguments[i]);
                if (last == first + 1 && tokens[first] is { Area: { } area, Text: { } address } && IsSingleCell(area))
                { cells.Add((i, address)); }
            }
            if (cells.Count < 3) { return null; }
            requiresSingleCellArray = true;
            var positions = $"{{{string.Join(';', Enumerable.Range(1, cells.Count))}}}";
            var numbers = BindPackedCalcNumbers(scope, positions, string.Join(',', cells.Select(c => c.Address)),
                string.Join(',', cells.Select(c => $"_xlfn.ISFORMULA({c.Address})")));
            Dictionary<int, string> values = [];
            for (var i = 0; i < cells.Count; i++)
            { values.Add(cells[i].Slot, scope.Bind("number", $"INDEX({numbers},{Dimension(i + 1)})")); }
            return values;
        }

        string PreserveErrors(string stem, List<string> errors, string calculation)
        {
            if (errors.Count == 0) { return calculation; }
            var error = scope.Bind(stem, FirstExpressionError(errors));
            return $"IF(ISERROR({error}),{error},{calculation})";
        }
    }

    private static string LognormalLogDensity(string z, string logx, string deviation)
        => $"-({z}/2)*{z}-LN({deviation})-{logx}-LN(2*PI())/2";

    private static string StandardNormalDensity(string value)
        => $"IF(ABS({value})>64,0,_xlfn.NORM.S.DIST({value},FALSE()))";

    private static string CenteredNormalProbability(string value)
        => $"IF(ABS({value})>9,SIGN({value})/2,_xlfn.ERF.PRECISE({value}/SQRT(2))/2)";

    private static string DistributionExp(string exponent) => $"IFERROR(EXP({exponent}),IF({exponent}<0,0,#NUM!))";

    private static string CalcLognormalSelector(string[] operands, int authoredCount)
    {
        for (var index = 0; index < operands.Length; index++)
        {
            if (index >= authoredCount) { operands[index] = index == 2 ? "1" : index == 3 ? "TRUE()" : "0"; }
            else if (operands[index].Length == 0) { operands[index] = index == 3 ? "FALSE()" : "0"; }
        }
        if (operands.Length == 3) { return NativeCall("_xlfn.LOGNORM.INV", operands); }
        var native = NativeCall("_xlfn.LOGNORM.DIST", operands);
        var cumulative = operands[3];
        if (cumulative == "TRUE()") { return native; }

        var logx = $"LN({operands[0]})";
        var deviation = $"({operands[2]})";
        var z = $"(STANDARDIZE({logx},{operands[1]},1)/{deviation})";
        // A valid native zero can hide a finite density after the numerator underflows.
        // If the standardized value overflows, the density does round to zero.
        var exponent = $"IFERROR({LognormalLogDensity(z, logx, deviation)},-2048)";
        var density = DistributionExp(exponent);
        var densityRequested = CalcDensityRequested(cumulative);
        return $"IF({native}<>0,{native},IF({densityRequested},{density},0))";
    }

    private static string CalcDensityRequested(string cumulative) => $"IFERROR(({cumulative})*1=0,TRIM({cumulative})=\"FALSE\")";

    private static string CompileWeibull(LetScope scope, string value, string shape, string scale, string cumulative)
    {
        var ratio = scope.Bind("ratio", $"IFERROR({value}/{scale},0)");
        var nearby = scope.Bind("nearby", $"({ratio}>0.5)*({ratio}<2)");
        var delta = scope.Bind("delta", $"IF({nearby},STANDARDIZE({value},{scale},1)/{scale},0)");
        // A rounded quotient can lose the input difference near one. Expand log(1 + delta) there.
        var series = $"{delta}*(1-{delta}*(0.5-{delta}*(1/3-{delta}*(0.25-{delta}/5))))";
        var logarithm = scope.Bind("logratio", $"IF({nearby}*(ABS({delta})<0.0001),{series},"
            + $"IF({ratio}<2^-1022,LN({value})-LN({scale}),LN({ratio})))");
        var exponent = scope.Bind("exponent", $"IFERROR({shape}*{logarithm},SIGN({logarithm})*1E100)");
        var power = scope.Bind("power", $"EXP(IF({exponent}>8,8,{exponent}))");
        var probability = $"IF({exponent}>4,1,{ComplementaryExponential(power)})";
        var logDensity = scope.Bind("density", $"LN({shape})-LN({value})+{exponent}-{power}");
        // Outside these bounds the density rounds to zero for finite binary64 inputs.
        var density = $"IF(({exponent}<-4096)+({exponent}>8),0,IFERROR(EXP({logDensity}),IF(SIGN({logDensity})<0,0,#NUM!)))";
        var unitShape = scope.Bind("unitshape", $"SIGN(STANDARDIZE({shape},1,1))");
        var atZero = $"IF({cumulative}<>0,0,IF({unitShape}=0,1/{scale},IF({unitShape}<0,#NUM!,0)))";
        return $"IF((SIGN({value})<0)+(SIGN({shape})<=0)+(SIGN({scale})<=0),#NUM!,"
            + $"IF(SIGN({value})=0,{atZero},IF({cumulative}<>0,{probability},{density})))";
    }

    private static string CompileExponential(LetScope scope, string value, string rate, string cumulative)
    {
        var power = scope.Bind("power", $"IFERROR({rate}*{value},1E100)");
        var probability = $"IF({power}>40,1,{ComplementaryExponential(power)})";
        var density = ExponentialDensity(rate, power);
        return $"IF(SIGN({rate})<=0,#NUM!,IF(SIGN({value})<0,0,IF({cumulative}<>0,{probability},{density})))";
    }

    // Scale the far-tail density before exponentiating so the unscaled exponential cannot underflow first.
    private static string ExponentialDensity(string rate, string power)
        => $"IF({power}<700,{rate}*EXP(-{power}),EXP(LN({rate})-{power}))";

    private static string ComplementaryExponential(string power)
    {
        // Expand 1 - exp(-power) to avoid cancellation in small cumulative probabilities.
        var small = $"{power}*(1-{power}*(0.5-{power}*(1/6-{power}*(1/24-{power}/120))))";
        return $"IF({power}<0.001,{small},1-EXP(-{power}))";
    }

    private static string CalcExponentialOrWeibullSelector(string function, string[] operands)
    {
        var cumulative = operands[^1];
        var value = Operand(0);
        var parameter = Operand(1);
        string result;
        if (operands.Length == 4)
        {
            var scale = Operand(2);
            var ratio = $"({value}/{scale})";
            var delta = $"STANDARDIZE({value},{scale},{scale})";
            // The log ratio avoids overflow or underflow in x/scale. The centered ratio preserves bits near one.
            var logarithm = $"IFERROR(IF(ABS({delta})<0.25,2*ATANH({delta}/({ratio}+1)),LN({ratio})),LN({value})-LN({scale}))";
            var exponent = $"({parameter}*{logarithm})";
            var power = $"EXP({exponent})";
            var density = $"EXP(LN({parameter})-LN({value})+IFERROR({exponent}-{power},-1E100))";
            var unitShape = $"SIGN(STANDARDIZE({parameter},1,1))";
            var atZero = Select("0", $"IF({unitShape}=0,1/{scale},IF({unitShape}<0,#NUM!,0))");
            result = $"IF(SIGN({value})=0,{atZero},{Select(Probability(power), density)})";
        }
        else
        {
            var power = $"IFERROR({value}*{parameter},1E100)";
            result = $"IF(SIGN({value})<0,0,{Select(Probability(power), ExponentialDensity(parameter, power))})";
        }

        // Let Calc validate the original argument types and error order using bounded parameters.
        // This keeps its own domain errors separate from a finite result that needs scaled arithmetic.
        for (var index = 0; index < operands.Length - 1; index++)
        {
            var operand = Operand(index);
            operands[index] = $"IFERROR(SIGN({operand}),{operand})";
        }
        var gate = NativeCall(function, operands);
        return $"IF({gate}>=0,{result},#NUM!)";

        string Operand(int index) => operands[index].Length == 0 ? "0" : $"({operands[index]})";

        string Select(string yes, string no) => cumulative switch
        {
            "TRUE()" => yes,
            "FALSE()" => no,
            _ => $"IF({CalcDensityRequested(cumulative)},{no},{yes})"
        };

        // The unit-shape gamma CDF is the same probability and retains small tails in Calc.
        static string Probability(string power) => $"IFERROR(_xlfn.GAMMA.DIST({power},1,1,TRUE()),1)";
    }

    private static string CompileGamma(LetScope scope, string value)
    {
        var integer = scope.Bind("integer", $"ROUND({value},0)");
        // Reduce sin(pi*x) around the nearest integer so adjacent values retain the pole distance.
        var difference = scope.Bind("delta", $"STANDARDIZE({value},{integer},1)");
        var sine = $"SIN(PI()*{difference})";
        var logarithm = $"LN(PI())-LN(ABS({sine}))-_xlfn.GAMMALN.PRECISE(1-{value})";
        var reflection = $"(1-2*MOD({integer},2))*SIGN({difference})*EXP({logarithm})";
        // Below -256 even the closest binary64 nonintegers to a pole give an underflowing result.
        return $"IF(SIGN({value})>0,_xlfn.GAMMA({value}),IF(SIGN({difference})=0,#NUM!,IF({value}<-256,0,{reflection})))";
    }

    private static string CompileLogGamma(LetScope scope, string value)
    {
        // Expand log gamma near its roots at one and two to avoid subtracting nearly equal terms.
        var one = scope.Bind("nearone", $"STANDARDIZE({value},1,1)");
        var two = scope.Bind("neartwo", $"STANDARDIZE({value},2,1)");
        var seriesOne = $"{one}*(-0.5772156649015329+{one}*(0.8224670334241132"
            + $"+{one}*(-0.4006856343865314+{one}*(0.2705808084277845-0.207385551028674*{one}))))";
        var seriesTwo = $"{two}*(0.4227843350984671+{two}*(0.3224670334241132"
            + $"+{two}*(-0.0673523010531981+{two}*(0.0205808084277845-0.007385551028674*{two}))))";
        var large = $"{value}*(LN({value})-1)";
        return $"IF(SIGN({value})<=0,#NUM!,IF(ABS({one})<0.001,{seriesOne},IF(ABS({two})<0.001,{seriesTwo},"
            + $"IF({value}>=1E15,{large},_xlfn.GAMMALN.PRECISE({value})))))";
    }
}
