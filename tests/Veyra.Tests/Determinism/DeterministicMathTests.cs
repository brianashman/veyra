using System;
using AwesomeAssertions;
using Veyra.Core.Randomness;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Determinism;

[Trait(TestTraits.Category, TestTraits.Categories.Determinism)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class DeterministicMathTests
{
    private const int MaxAllowedUlp = 2;

    [Fact]
    public void Log_Matches_Reference_Within_2Ulp_And_Handles_Edge_Cases()
    {
        DeterministicMath.Log(1.0).Should().Be(0.0);
        double.IsNegativeInfinity(DeterministicMath.Log(0.0)).Should().BeTrue();
        double.IsNegativeInfinity(DeterministicMath.Log(-0.0)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Log(-1.0)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Log(double.NaN)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.Log(double.PositiveInfinity)).Should().BeTrue();

        double[] samples = [double.Epsilon, 1e-300, 1e-100, 1e-10, 0.001, 0.5, 0.7071067811865475, 0.9999999, 1.0000001, 1.5, 2.0, Math.E, 10.0, 1e5, 1e100, 1e300, double.MaxValue];
        AssertAllWithinUlp("Log", samples, DeterministicMath.Log, Math.Log, MaxAllowedUlp);
    }

    [Fact]
    public void Log1p_Matches_Reference_Within_2Ulp()
    {
        DeterministicMath.Log1p(0.0).Should().Be(0.0);
        double.IsNegativeInfinity(DeterministicMath.Log1p(-1.0)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Log1p(-1.1)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.Log1p(double.PositiveInfinity)).Should().BeTrue();

        // Near zero: ln(1+x) ~ x - x^2/2
        double tiny = 1e-14;
        AssertWithinUlp("Log1p", tiny, DeterministicMath.Log1p(tiny), tiny - (tiny * tiny * 0.5), MaxAllowedUlp);

        double[] samples = [-0.999, -0.5, -0.3, -1e-4, -1e-8, 1e-8, 1e-4, 0.1, 0.4, 0.5, 1.0, 10.0, 1e10, 1e100];
        AssertAllWithinUlp("Log1p", samples, DeterministicMath.Log1p, ReferenceLog1p, MaxAllowedUlp);
    }

    [Fact]
    public void Log2_And_Log10_Match_Reference_Within_2Ulp()
    {
        for (int e = -1000; e <= 1000; e += 50)
        {
            double pow2 = Math.Pow(2.0, e);
            DeterministicMath.Log2(pow2).Should().Be(e);
        }

        double[] samples = [double.Epsilon, 1e-100, 1e-5, 0.123, 0.5, 1.0, 1.5, 3.14159265, 10.0, 100.0, 1000.0, 1e20, 1e200];
        AssertAllWithinUlp("Log2", samples, DeterministicMath.Log2, Math.Log2, MaxAllowedUlp);
        AssertAllWithinUlp("Log10", samples, DeterministicMath.Log10, Math.Log10, MaxAllowedUlp);

        double.IsNegativeInfinity(DeterministicMath.Log2(0.0)).Should().BeTrue();
        double.IsNegativeInfinity(DeterministicMath.Log10(0.0)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Log2(-1.0)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Log10(-1.0)).Should().BeTrue();
    }

    [Fact]
    public void Exp_And_Expm1_Match_Reference_Within_2Ulp_And_Handle_Edge_Cases()
    {
        DeterministicMath.Exp(0.0).Should().Be(1.0);
        double.IsPositiveInfinity(DeterministicMath.Exp(double.PositiveInfinity)).Should().BeTrue();
        DeterministicMath.Exp(double.NegativeInfinity).Should().Be(0.0);
        double.IsNaN(DeterministicMath.Exp(double.NaN)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.Exp(710.0)).Should().BeTrue();
        DeterministicMath.Exp(-746.0).Should().Be(0.0);

        double[] samples = [-740.0, -708.0, -100.0, -10.0, -1.5, -0.7, -0.1, -1e-6, 1e-6, 0.1, 0.5, 1.0, 2.5, 10.0, 100.0, 709.0];
        AssertAllWithinUlp("Exp", samples, DeterministicMath.Exp, Math.Exp, MaxAllowedUlp);

        DeterministicMath.Expm1(0.0).Should().Be(0.0);
        DeterministicMath.Expm1(double.NegativeInfinity).Should().Be(-1.0);
        double.IsPositiveInfinity(DeterministicMath.Expm1(double.PositiveInfinity)).Should().BeTrue();

        double[] expm1Samples = [-100.0, -10.0, -1.5, -0.5, -0.1, 0.1, 0.5, 1.0, 2.0, 10.0, 100.0, 700.0];
        AssertAllWithinUlp("Expm1", expm1Samples, DeterministicMath.Expm1, ReferenceExpm1, MaxAllowedUlp);
        AssertWithinUlp("Expm1", 1e-12, DeterministicMath.Expm1(1e-12), 1e-12 + (0.5e-24), MaxAllowedUlp);
    }

    [Fact]
    public void Pow_Matches_Reference_Within_2Ulp_And_Handles_Edge_Cases()
    {
        DeterministicMath.Pow(1.0, double.NaN).Should().Be(1.0);
        DeterministicMath.Pow(double.NaN, 0.0).Should().Be(1.0);
        DeterministicMath.Pow(1.0, double.PositiveInfinity).Should().Be(1.0);
        DeterministicMath.Pow(-1.0, double.PositiveInfinity).Should().Be(1.0);
        DeterministicMath.Pow(-2.0, 3.0).Should().Be(-8.0);
        DeterministicMath.Pow(-2.0, 4.0).Should().Be(16.0);
        double.IsNaN(DeterministicMath.Pow(-2.0, 2.5)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.Pow(2.0, 1024.0)).Should().BeTrue();
        DeterministicMath.Pow(2.0, -1075.0).Should().Be(0.0);

        (double X, double Y)[] pairs =
        [
            (2.0, 0.5),
            (2.0, 10.0),
            (2.0, -10.0),
            (Math.E, Math.PI),
            (1.0001, 10000.0),
            (0.9999, 10000.0),
            (10.0, 3.7),
            (0.5, 50.0),
            (123.456, 7.89),
            (1e-10, 0.3333333333333333),
            (1e10, -0.5),
            (double.Epsilon, 0.5),
        ];

        for (int i = 0; i < pairs.Length; i++)
        {
            (double x, double y) = pairs[i];
            AssertWithinUlp($"Pow({x},{y})", x, DeterministicMath.Pow(x, y), Math.Pow(x, y), MaxAllowedUlp);
        }
    }

    [Fact]
    public void Sin_Cos_Tan_Match_Reference_Within_2Ulp_Including_Large_Arguments()
    {
        double.IsNaN(DeterministicMath.Sin(double.PositiveInfinity)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Cos(double.NegativeInfinity)).Should().BeTrue();
        double.IsNaN(DeterministicMath.Tan(double.NaN)).Should().BeTrue();
        DeterministicMath.Sin(0.0).Should().Be(0.0);
        DeterministicMath.Cos(0.0).Should().Be(1.0);
        DeterministicMath.Tan(0.0).Should().Be(0.0);

        double[] samples = [-1e20, -1e6, -100.0, -10.0, -Math.PI, -1.5, -0.785, -0.1, -1e-8, 1e-8, 0.1, 0.5, 0.785, 1.0, 1.5, 2.0, Math.PI, 4.71, 10.0, 100.0, 1e6, 1e20, 1e100];
        AssertAllWithinUlp("Sin", samples, DeterministicMath.Sin, Math.Sin, MaxAllowedUlp);
        AssertAllWithinUlp("Cos", samples, DeterministicMath.Cos, Math.Cos, MaxAllowedUlp);
        AssertAllWithinUlp("Tan", samples, DeterministicMath.Tan, Math.Tan, MaxAllowedUlp);
    }

    [Fact]
    public void Atan_Atan2_And_Cbrt_Match_Reference_Within_2Ulp()
    {
        double[] atanSamples = [-1e100, -1000.0, -10.0, -1.5, -1.0, -0.5, -0.1, -1e-10, 0.0, 1e-10, 0.1, 0.5, 1.0, 1.5, 10.0, 1000.0, 1e100];
        AssertAllWithinUlp("Atan", atanSamples, DeterministicMath.Atan, Math.Atan, MaxAllowedUlp);

        (double Y, double X)[] atan2Pairs =
        [
            (0.0, 1.0), (0.0, -1.0), (-0.0, -1.0), (1.0, 0.0), (-1.0, 0.0),
            (1.0, 1.0), (1.0, -1.0), (-1.0, 1.0), (-1.0, -1.0),
            (3.0, 4.0), (-3.0, 4.0), (3.0, -4.0), (-3.0, -4.0),
            (double.PositiveInfinity, double.PositiveInfinity),
            (double.PositiveInfinity, double.NegativeInfinity),
            (double.NegativeInfinity, 1.0),
            (1.0, double.NegativeInfinity),
        ];

        for (int i = 0; i < atan2Pairs.Length; i++)
        {
            (double y, double x) = atan2Pairs[i];
            AssertWithinUlp($"Atan2({y},{x})", y, DeterministicMath.Atan2(y, x), Math.Atan2(y, x), MaxAllowedUlp);
        }

        double[] cbrtSamples = [-1e300, -1e10, -27.0, -8.0, -2.0, -0.001, -double.Epsilon, 0.0, double.Epsilon, 0.001, 2.0, 8.0, 27.0, 1e10, 1e300];
        AssertAllWithinUlp("Cbrt", cbrtSamples, DeterministicMath.Cbrt, Math.Cbrt, MaxAllowedUlp);
    }

    [Fact]
    public void LogGamma_Matches_Known_Values_And_Factorials()
    {
        DeterministicMath.LogGamma(1.0).Should().Be(0.0);
        DeterministicMath.LogGamma(2.0).Should().Be(0.0);
        double.IsPositiveInfinity(DeterministicMath.LogGamma(0.0)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.LogGamma(-1.0)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.LogGamma(-5.0)).Should().BeTrue();
        double.IsPositiveInfinity(DeterministicMath.LogGamma(double.PositiveInfinity)).Should().BeTrue();
        double.IsNaN(DeterministicMath.LogGamma(double.NaN)).Should().BeTrue();

        // ln(Γ(0.5)) = ln(sqrt(pi))
        double expectedHalf = Math.Log(Math.Sqrt(Math.PI));
        AssertWithinUlp("LogGamma(0.5)", 0.5, DeterministicMath.LogGamma(0.5), expectedHalf, MaxAllowedUlp);

        // ln(Γ(n)) = ln((n-1)!)
        double logFact = 0.0;
        for (int n = 3; n <= 20; n++)
        {
            logFact += Math.Log(n - 1);
            AssertWithinUlp($"LogGamma({n})", n, DeterministicMath.LogGamma(n), logFact, 4);
        }

        // Reflection: ln(|Γ(-0.5)|) = ln(2*sqrt(pi))
        AssertWithinUlp("LogGamma(-0.5)", -0.5, DeterministicMath.LogGamma(-0.5), Math.Log(2.0 * Math.Sqrt(Math.PI)), MaxAllowedUlp);
    }

    // High-precision references using 128-bit decimal Taylor series near zero where Math.Log(1+x)/Math.Exp(x)-1 cancel.
    private static double ReferenceLog1p(double x)
    {
        if (Math.Abs(x) < 0.25)
        {
            decimal xd = (decimal)x;
            decimal term = xd;
            decimal sum = xd;
            for (int n = 2; n <= 40; n++)
            {
                term *= -xd;
                decimal delta = term / n;
                sum += delta;
                if (delta == 0m)
                {
                    break;
                }
            }

            return (double)sum;
        }

        return Math.Log(1.0 + x);
    }

    private static double ReferenceExpm1(double x)
    {
        if (Math.Abs(x) < 0.5)
        {
            decimal xd = (decimal)x;
            decimal term = xd;
            decimal sum = xd;
            for (int n = 2; n <= 40; n++)
            {
                term *= xd / n;
                sum += term;
                if (term == 0m)
                {
                    break;
                }
            }

            return (double)sum;
        }

        return Math.Exp(x) - 1.0;
    }

    private static void AssertAllWithinUlp(string name, double[] samples, Func<double, double> actualFn, Func<double, double> refFn, long maxUlp)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            double x = samples[i];
            AssertWithinUlp(name, x, actualFn(x), refFn(x), maxUlp);
        }
    }

    private static void AssertWithinUlp(string name, double x, double actual, double expected, long maxUlp)
    {
        if (double.IsNaN(expected))
        {
            double.IsNaN(actual).Should().BeTrue(because: $"{name}({x:R}) expected NaN");
            return;
        }

        if (double.IsInfinity(expected))
        {
            actual.Should().Be(expected, because: $"{name}({x:R}) expected {expected}");
            return;
        }

        if (expected == 0.0)
        {
            actual.Should().Be(0.0, because: $"{name}({x:R}) expected 0.0");
            return;
        }

        long ulp = UlpDistance(actual, expected);
        ulp.Should().BeLessThanOrEqualTo(maxUlp,
            because: $"{name}({x:R}) produced {actual:R} vs ref {expected:R} (ulp={ulp})");
    }

    private static long UlpDistance(double a, double b)
    {
        long ia = BitConverter.DoubleToInt64Bits(a);
        long ib = BitConverter.DoubleToInt64Bits(b);
        if (ia < 0)
        {
            ia = long.MinValue - ia;
        }

        if (ib < 0)
        {
            ib = long.MinValue - ib;
        }

        return Math.Abs(ia - ib);
    }
}
