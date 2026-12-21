using System;
using System.Collections.Immutable;

namespace Veyra.Core.Randomness;

/// <summary>
/// A table of values with weights, sampled in file order with a cumulative distribution (content packs spec DS-5, DS-6).
/// </summary>
public sealed class WeightedTable
{
    private readonly double[] _cumulative;

    /// <summary>Initializes a table.</summary>
    /// <param name="values">The values, in source order. Never re-sorted.</param>
    /// <param name="weights">Finite, non-negative weights parallel to <paramref name="values"/>; not all zero.</param>
    public WeightedTable(ImmutableArray<string> values, ImmutableArray<double> weights)
    {
        if (values.IsDefaultOrEmpty || values.Length != weights.Length)
        {
            throw new ArgumentException("Values and weights must be non-empty and the same length.", nameof(values));
        }

        _cumulative = new double[weights.Length];
        double total = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            double w = weights[i];
            if (double.IsNaN(w) || double.IsInfinity(w) || w < 0)
            {
                throw new ArgumentException("Weights must be finite and non-negative.", nameof(weights));
            }

            total += w;
            _cumulative[i] = total;
        }

        if (total <= 0)
        {
            throw new ArgumentException("Weights must not all be zero.", nameof(weights));
        }

        Values = values;
    }

    /// <summary>Gets the values in source order.</summary>
    public ImmutableArray<string> Values { get; }

    /// <summary>Draws one value.</summary>
    /// <param name="random">The random stream.</param>
    /// <returns>A value.</returns>
    public string Sample(DeterministicRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        double point = random.NextDouble() * _cumulative[^1];
        int index = Array.BinarySearch(_cumulative, point);
        if (index < 0)
        {
            index = ~index;
        }

        while (index < _cumulative.Length - 1 && _cumulative[index] <= point)
        {
            index++;
        }

        return Values[Math.Min(index, Values.Length - 1)];
    }
}
