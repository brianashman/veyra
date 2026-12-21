namespace Veyra.Core.Randomness;

/// <summary>A sampling distribution over <typeparamref name="T"/>.</summary>
/// <typeparam name="T">The sample value type.</typeparam>
public interface IDistribution<out T>
{
    /// <summary>Draws one sample from <paramref name="random"/>.</summary>
    /// <param name="random">The deterministic random stream to sample from.</param>
    /// <returns>A sampled value.</returns>
    T Sample(DeterministicRandom random);
}
