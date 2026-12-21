# ADR-0006: Deterministic generation

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Simulation engine §4 and §10](../architecture/04-simulation-engine.md#10-determinism-contract), [export and run layout §7](../specifications/export-and-run-layout.md), [`BannedSymbols.Deterministic.txt`](../../eng/analyzers/BannedSymbols.Deterministic.txt) |

## Context

Learners, instructors, and testers need reproducible runs: the same exercise for a whole class,
regression tests with golden digests, and comparisons between runs that differ in one
parameter. The brief requires reproducible randomness and stable event IDs.

## Decision

1. **Guarantee.** For the same `determinismKey`, which is SHA-256 over the GeneratorEpoch, the
   content-lock digest, and the spec digest including the seed, Veyra produces **byte-identical
   uncompressed output** on Windows, Linux, and macOS. This holds for every thread count and for
   both JIT and Native AOT builds.
2. **Randomness** comes only from named streams. Each stream key is derived by SHA-256 over a
   hierarchical path ("veyra/rng/v1", string segments tagged 0x01, ordinal segments tagged 0x02)
   and seeds xoshiro256**. Streams are independent of execution order.
3. **Math.** Transcendental functions use `DeterministicMath` (within 2 ulp, the same bits on
   every platform). `float` is not used. Conversions to integers use explicit rounding.
4. **Banned inputs** in deterministic projects (Core, Content, Exporters):
   - the wall clock, environment variables, and machine and user names;
   - processor count, culture, and OS time zones;
   - `System.Random`, `Guid.NewGuid`, and `string.GetHashCode`;
   - `System.Math` transcendentals and direct file IO.
5. **Ordering** never depends on hash codes, dictionary enumeration, or thread timing.
   Scheduler ties use the scheduling sequence. Sinks order by `(WriteTime, EmitSequence)`.
6. **Digests** are computed over uncompressed logical content. Compressed container bytes are
   not part of the guarantee.
7. **GeneratorEpoch** is an integer recorded in every manifest. Any change that alters output
   bytes for identical inputs must increment it. CI compares golden digests and fails on
   unexplained changes.
8. Rules D-1 to D-10 in the simulation engine design are normative.

## Alternatives considered

- **`System.Random` with a seed.** Rejected: its algorithm is an implementation detail that has
  changed across .NET versions, and a single sequential stream makes every draw depend on
  execution order.
- **Determinism per platform only.** Rejected: classrooms mix operating systems, and CI would
  need per-platform golden files.
- **Best-effort determinism without an epoch.** Rejected: silent output drift would break
  shared exercises and regression tests.

## Consequences

- Engine code must avoid many convenient APIs. Analyzers catch most violations at compile time.
- `DeterministicMath` must be implemented and tested against high-precision references.
- Parallelism is limited to pipeline stages that are pure functions of ordered input.
- Any bug fix that changes output bumps the epoch. Old runs remain reproducible with the version
  that produced them, which their manifests record.

## Verification

- Golden digest tests per fixture spec. Cross-platform determinism matrix in CI (Windows,
  Linux, macOS). AOT/JIT parity
  ([testing §6](../architecture/09-testing-and-validation.md#6-determinism-verification)).
- RNG and `DeterministicMath` golden vectors
  ([testing §4.2](../architecture/09-testing-and-validation.md#42-unit-and-property-tests)).
- BannedApiAnalyzers and IL scans for the deterministic projects.
