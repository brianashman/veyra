# ADR-0004: Core isolation

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [`eng/analyzers/BannedSymbols.CoreIsolation.txt`](../../eng/analyzers/BannedSymbols.CoreIsolation.txt), [`BannedSymbols.Deterministic.txt`](../../eng/analyzers/BannedSymbols.Deterministic.txt), [ADR-0006](0006-deterministic-generation.md) |

## Context

The brief requires that Veyra.Core has **zero** third-party dependencies, no filesystem,
network, database, or UI access, and no reflection-based registration. Core holds the domain
model, the simulation engine, sensors, and scenario execution, which are the parts whose
correctness and determinism matter most.

## Decision

1. Veyra.Core has **no runtime package references**. The only package references are build-time
   analyzers with `PrivateAssets="all"` (BannedApiAnalyzers, PublicApiAnalyzers), which add
   nothing to Core's runtime dependencies.
2. Core references only .NET runtime assemblies.
3. Core performs no IO of any kind. Banned in Core (compile-time error RS0030):
   - file and directory APIs, console, sockets, HTTP, and DNS;
   - processes and `Stopwatch`;
   - threads, the thread pool, `Parallel`, and `Task.Run`;
   - reflection-based activation, `Type.GetType`, assembly loading and scanning, and `Reflection.Emit`;
   - `Environment.Exit` and manifest resources.

   Core also inherits the determinism bans ([ADR-0006](0006-deterministic-generation.md)).
4. Core talks to the outside only through **ports**, interfaces it defines and outer projects
   implement:
   - content arrives compiled (`CompiledContent`);
   - output leaves through `ISimulationOutput`, `IRecordSink`, and `IProvenanceSink`;
   - progress and diagnostics are reported through Core's own types.
5. Core is single-threaded. Concurrency is orchestrated by Veyra.Application
   ([architecture §9.6](../architecture/01-architecture-overview.md#96-concurrency-model)).
6. Registries in Core (actions, observations, sensors) are explicit static tables. Nothing is
   discovered by attributes or assembly scanning.

## Alternatives considered

- **Allow a few "safe" packages in Core** (for example a collections or hashing library).
  Rejected: the BCL covers these needs (`System.Collections.Immutable`, `SHA256`), and any
  package would weaken the guarantee and the AOT closure.
- **Enforce by review only.** Rejected: a guarantee this central needs mechanical checks.

## Consequences

- Core is fully unit-testable without mocks for the file system or network, and it is portable
  and deterministic.
- Some convenience is lost. For example, Core cannot log; it reports diagnostics and progress
  instead.
- All IO adapters live in Infrastructure, Exporters, Content, and Replay.

## Verification

- BannedApiAnalyzers with both banned-symbol lists, errors under warnings as errors.
- `ArchitectureTests.AssemblyReferences` checks that Core's IL references only framework
  assemblies. `ArchitectureTests.BannedMembers` scans Core's IL for banned members that
  analyzers can miss.
- `ArchitectureTests.ProjectReferences` checks that `Veyra.Core.csproj` has no `ProjectReference`
  and no `PackageReference` without `PrivateAssets="all"`.
