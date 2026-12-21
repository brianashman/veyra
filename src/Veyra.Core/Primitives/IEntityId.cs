using System;

namespace Veyra.Core.Primitives;

/// <summary>A dense, world-scoped identifier assigned in deterministic generation order.</summary>
/// <typeparam name="TSelf">The concrete identifier struct type.</typeparam>
public interface IEntityId<TSelf> : IEquatable<TSelf>, IComparable<TSelf>
    where TSelf : struct, IEntityId<TSelf>
{
    /// <summary>Gets the zero-based ordinal within the entity kind.</summary>
    uint Value { get; }

    /// <summary>Gets the stable lowercase prefix used in diagnostics, for example <c>"host"</c>.</summary>
    static abstract string Prefix { get; }
}
