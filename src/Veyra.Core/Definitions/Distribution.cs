using System;
using System.Globalization;
using Veyra.Core.Randomness;

namespace Veyra.Core.Definitions;

/// <summary>The distribution families Phase 1 content can declare (simulation engine §4.4 subset).</summary>
internal enum DistributionKind
{
    Fixed,
    Uniform,
    Normal,
    TruncatedNormal,
    LogNormal,
    Exponential,
    Poisson,
}

/// <summary>
/// A declarative distribution. Values are plain doubles in the unit the author used: seconds for durations and times of day, otherwise dimensionless.
/// Sampling uses only <see cref="DeterministicRandom"/> and <see cref="DeterministicMath"/>.
/// </summary>
internal sealed class Distribution
{
    private Distribution(DistributionKind kind, double a, double b, double min, double max)
    {
        Kind = kind;
        A = a;
        B = b;
        Min = min;
        Max = max;
    }

    public DistributionKind Kind { get; }

    /// <summary>Gets the first parameter: value, mean, median, minimum or lambda depending on the kind.</summary>
    public double A { get; }

    /// <summary>Gets the second parameter: standard deviation, sigma or maximum depending on the kind.</summary>
    public double B { get; }

    public double Min { get; }

    public double Max { get; }

    public static Distribution Fixed(double value) => new(DistributionKind.Fixed, value, 0, value, value);

    public static Distribution Uniform(double min, double max) => new(DistributionKind.Uniform, min, max, min, max);

    public static Distribution Normal(double mean, double stddev) => new(DistributionKind.Normal, mean, stddev, double.NegativeInfinity, double.PositiveInfinity);

    public static Distribution TruncatedNormal(double mean, double stddev, double min, double max) => new(DistributionKind.TruncatedNormal, mean, stddev, min, max);

    public static Distribution LogNormal(double median, double sigma) => new(DistributionKind.LogNormal, median, sigma, 0, double.PositiveInfinity);

    public static Distribution Exponential(double mean) => new(DistributionKind.Exponential, mean, 0, 0, double.PositiveInfinity);

    public static Distribution Poisson(double lambda) => new(DistributionKind.Poisson, lambda, 0, 0, double.PositiveInfinity);

    public double Sample(DeterministicRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        switch (Kind)
        {
            case DistributionKind.Fixed:
                return A;
            case DistributionKind.Uniform:
                return A + (random.NextDouble() * (B - A));
            case DistributionKind.Normal:
                return A + (B * StandardNormal(random));
            case DistributionKind.TruncatedNormal:
                for (int i = 0; i < 64; i++)
                {
                    double x = A + (B * StandardNormal(random));
                    if (x >= Min && x <= Max)
                    {
                        return x;
                    }
                }

                return Math.Clamp(A, Min, Max);
            case DistributionKind.LogNormal:
                return A * DeterministicMath.Exp(B * StandardNormal(random));
            case DistributionKind.Exponential:
                return -A * DeterministicMath.Log(1.0 - random.NextDouble());
            default:
                return SamplePoisson(random);
        }
    }

    public int SampleInt32(DeterministicRandom random) => (int)Math.Round(Sample(random), MidpointRounding.AwayFromZero);

    public TimeSpan SampleDuration(DeterministicRandom random) => TimeSpan.FromTicks((long)(Sample(random) * TimeSpan.TicksPerSecond));

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Kind}({A},{B})");

    private static double StandardNormal(DeterministicRandom random)
    {
        // Marsaglia polar method; one variate is used, the second is discarded so the stream consumption is state-free.
        while (true)
        {
            double u = (2.0 * random.NextDouble()) - 1.0;
            double v = (2.0 * random.NextDouble()) - 1.0;
            double s = (u * u) + (v * v);
            if (s is > 0 and < 1)
            {
                return u * Math.Sqrt(-2.0 * DeterministicMath.Log(s) / s);
            }
        }
    }

    private double SamplePoisson(DeterministicRandom random)
    {
        if (A <= 0)
        {
            return 0;
        }

        if (A >= 30)
        {
            // Normal approximation for large rates (Phase 1 content uses small rates; PTRS is not implemented).
            return Math.Max(0, Math.Round(A + (Math.Sqrt(A) * StandardNormal(random)), MidpointRounding.AwayFromZero));
        }

        double limit = DeterministicMath.Exp(-A);
        double product = 1.0;
        int count = 0;
        do
        {
            count++;
            product *= random.NextDouble();
        }
        while (product > limit);
        return count - 1;
    }
}
