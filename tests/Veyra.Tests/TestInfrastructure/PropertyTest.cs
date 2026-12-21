using System;
using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Veyra.Core.Randomness;

namespace Veyra.Tests.TestInfrastructure;

/// <summary>
/// Thrown when a seeded property test discovers a counterexample.
/// Always reports the exact seed, iteration index, original input, and shrunk counterexample.
/// </summary>
public sealed class PropertyTestFailureException : Exception
{
    public PropertyTestFailureException()
    {
    }

    public PropertyTestFailureException(string message)
        : base(message)
    {
    }

    public PropertyTestFailureException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PropertyTestFailureException(
        string message,
        ulong seed,
        int iteration,
        string originalInput,
        string shrunkInput,
        int shrinkSteps,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Seed = seed;
        Iteration = iteration;
        OriginalInput = originalInput;
        ShrunkInput = shrunkInput;
        ShrinkSteps = shrinkSteps;
    }

    public ulong Seed { get; }

    public int Iteration { get; }

    public string OriginalInput { get; } = string.Empty;

    public string ShrunkInput { get; } = string.Empty;

    public int ShrinkSteps { get; }
}

/// <summary>
/// Seeded property-test runner over <see cref="DeterministicRandom"/> with simple shrinking.
/// </summary>
public static class PropertyTest
{
    /// <summary>
    /// Default deterministic seed (ASCII "VEYRA001").
    /// </summary>
    public const ulong DefaultSeed = 0x5645_5952_4130_3031UL;

    public const int DefaultIterations = 200;
    public const int DefaultMaxShrinkSteps = 200;

    private const int MaxFormattedItems = 32;

    public static void ForAll<T>(
        Gen<T> generator,
        Action<T> property,
        int iterations = DefaultIterations,
        ulong seed = DefaultSeed,
        int maxShrinkSteps = DefaultMaxShrinkSteps,
        Func<T, string>? formatter = null,
        string? streamName = null)
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(iterations);
        ArgumentOutOfRangeException.ThrowIfNegative(maxShrinkSteps);

        ForAllCore(
            generator,
            value =>
            {
                property(value);
                return null;
            },
            iterations,
            seed,
            maxShrinkSteps,
            formatter ?? DefaultFormat,
            streamName);
    }

    public static void ForAll<T>(
        Gen<T> generator,
        Func<T, bool> predicate,
        int iterations = DefaultIterations,
        ulong seed = DefaultSeed,
        int maxShrinkSteps = DefaultMaxShrinkSteps,
        Func<T, string>? formatter = null,
        string? streamName = null)
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(iterations);
        ArgumentOutOfRangeException.ThrowIfNegative(maxShrinkSteps);

        ForAllCore(
            generator,
            value => predicate(value) ? null : new InvalidOperationException("Predicate returned false."),
            iterations,
            seed,
            maxShrinkSteps,
            formatter ?? DefaultFormat,
            streamName);
    }

    public static void ForAll<T1, T2>(
        Gen<T1> first,
        Gen<T2> second,
        Action<T1, T2> property,
        int iterations = DefaultIterations,
        ulong seed = DefaultSeed,
        int maxShrinkSteps = DefaultMaxShrinkSteps,
        Func<(T1 First, T2 Second), string>? formatter = null,
        string? streamName = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ForAll(
            Gen.Combine(first, second),
            pair => property(pair.First, pair.Second),
            iterations,
            seed,
            maxShrinkSteps,
            formatter,
            streamName);
    }

    public static void ForAll<T1, T2>(
        Gen<T1> first,
        Gen<T2> second,
        Func<T1, T2, bool> predicate,
        int iterations = DefaultIterations,
        ulong seed = DefaultSeed,
        int maxShrinkSteps = DefaultMaxShrinkSteps,
        Func<(T1 First, T2 Second), string>? formatter = null,
        string? streamName = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ForAll(
            Gen.Combine(first, second),
            pair => predicate(pair.First, pair.Second),
            iterations,
            seed,
            maxShrinkSteps,
            formatter,
            streamName);
    }

    public static void ForAll<T1, T2, T3>(
        Gen<T1> first,
        Gen<T2> second,
        Gen<T3> third,
        Action<T1, T2, T3> property,
        int iterations = DefaultIterations,
        ulong seed = DefaultSeed,
        int maxShrinkSteps = DefaultMaxShrinkSteps,
        Func<(T1 First, T2 Second, T3 Third), string>? formatter = null,
        string? streamName = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ForAll(
            Gen.Combine(first, second, third),
            triple => property(triple.First, triple.Second, triple.Third),
            iterations,
            seed,
            maxShrinkSteps,
            formatter,
            streamName);
    }

    public static string DefaultFormat<T>(T value)
    {
        if (value is null)
        {
            return "null";
        }

        if (value is string s)
        {
            return FormatString(s);
        }

        if (value is byte[] bytes)
        {
            return FormatBytes(bytes);
        }

        if (value is ITuple tuple)
        {
            return FormatTuple(tuple);
        }

        if (value is IEnumerable enumerable)
        {
            return FormatEnumerable(enumerable);
        }

        if (value is IFormattable formattable)
        {
            return formattable.ToString(null, CultureInfo.InvariantCulture);
        }

        return value.ToString() ?? string.Empty;
    }

    private static void ForAllCore<T>(
        Gen<T> generator,
        Func<T, Exception?> check,
        int iterations,
        ulong seed,
        int maxShrinkSteps,
        Func<T, string> formatter,
        string? streamName)
    {
        RandomStreamKey rootKey = RandomStreamKey.Root(seed).Child("property-test");
        if (!string.IsNullOrEmpty(streamName))
        {
            rootKey = rootKey.Child(streamName);
        }

        var rootRandom = DeterministicRandom.Open(rootKey);

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            DeterministicRandom iterationRandom = rootRandom.Fork(iteration);
            T input = generator.Sample(iterationRandom);
            Exception? failure = TryCheck(check, input);

            if (failure is null)
            {
                continue;
            }

            (T shrunk, Exception shrunkFailure, int shrinkSteps) = Shrink(
                generator,
                check,
                input,
                failure,
                maxShrinkSteps);

            string originalText = formatter(input);
            string shrunkText = formatter(shrunk);

            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"Property test failed after {iteration + 1} iteration(s).\n" +
                $"  Seed: 0x{seed:X16} ({seed})\n" +
                $"  Iteration: {iteration}\n" +
                $"  Shrink steps: {shrinkSteps}\n" +
                $"  Original input: {originalText}\n" +
                $"  Shrunk input: {shrunkText}\n" +
                $"  Failure: {shrunkFailure.Message}");

            throw new PropertyTestFailureException(
                message,
                seed,
                iteration,
                originalText,
                shrunkText,
                shrinkSteps,
                shrunkFailure);
        }
    }

    private static (T Shrunk, Exception Failure, int Steps) Shrink<T>(
        Gen<T> generator,
        Func<T, Exception?> check,
        T initial,
        Exception initialFailure,
        int maxShrinkSteps)
    {
        T current = initial;
        Exception currentFailure = initialFailure;
        int steps = 0;

        while (steps < maxShrinkSteps)
        {
            bool improved = false;
            foreach (T candidate in generator.Shrink(current))
            {
                Exception? candidateFailure = TryCheck(check, candidate);
                if (candidateFailure is not null)
                {
                    current = candidate;
                    currentFailure = candidateFailure;
                    steps++;
                    improved = true;
                    break;
                }
            }

            if (!improved)
            {
                break;
            }
        }

        return (current, currentFailure, steps);
    }

    private static Exception? TryCheck<T>(Func<T, Exception?> check, T value)
    {
        try
        {
            return check(value);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ex;
        }
    }

    private static string FormatString(string value)
    {
        StringBuilder sb = new(value.Length + 2);
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    if (char.IsControl(c))
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static string FormatBytes(byte[] bytes)
    {
        int count = Math.Min(bytes.Length, MaxFormattedItems);
        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"byte[{bytes.Length}] {{ ");
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(CultureInfo.InvariantCulture, $"0x{bytes[i]:X2}");
        }

        if (bytes.Length > count)
        {
            sb.Append(", ...");
        }

        sb.Append(" }");
        return sb.ToString();
    }

    private static string FormatTuple(ITuple tuple)
    {
        StringBuilder sb = new();
        sb.Append('(');
        for (int i = 0; i < tuple.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(DefaultFormat(tuple[i]));
        }

        sb.Append(')');
        return sb.ToString();
    }

    private static string FormatEnumerable(IEnumerable enumerable)
    {
        StringBuilder sb = new();
        sb.Append('[');
        int count = 0;
        bool truncated = false;
        foreach (object? item in enumerable)
        {
            if (count >= MaxFormattedItems)
            {
                truncated = true;
                break;
            }

            if (count > 0)
            {
                sb.Append(", ");
            }

            sb.Append(DefaultFormat(item));
            count++;
        }

        if (truncated)
        {
            sb.Append(", ...");
        }

        sb.Append(']');
        return sb.ToString();
    }
}
