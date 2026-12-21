# ADR-0003: Solution structure

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Solution dependencies](../architecture/02-solution-dependencies.md), [architecture overview §5](../architecture/01-architecture-overview.md#5-solution-structure), [ADR-0004](0004-core-isolation.md) |

## Context

The brief names ten projects and requires that the CLI and GUI share the same Application
services, that Core has no third-party dependencies or IO, and that several agents can work in
parallel without inventing incompatible abstractions. Project boundaries are the strongest
enforcement mechanism .NET offers: a type cannot be used without a reference.

## Decision

1. The solution has exactly these projects: **Veyra.Core, Veyra.Content, Veyra.Exporters,
   Veyra.Replay, Veyra.Application, Veyra.Infrastructure, Veyra.Cli, Veyra.Gui, Veyra.Tests,
   Veyra.Benchmarks**, in an XML solution file (`Veyra.slnx`).
2. Project references follow the matrix in
   [solution dependencies §2](../architecture/02-solution-dependencies.md#2-allowed-project-references).
   Hosts reference only Application and Infrastructure. Infrastructure owns the single
   composition helper (`AddVeyra`).
3. Project roles are assigned centrally in `Directory.Build.props`:
   - **AOT libraries** (CLI closure): Core, Content, Application, Infrastructure, Exporters, Replay;
   - **deterministic projects**: Core, Content, Exporters;
   - **public API tracked**: all six libraries;
   - **Native AOT host**: Cli. **JIT host**: Gui.
4. Inside Core, namespaces are layered (levels 0–7) as in
   [solution dependencies §6](../architecture/02-solution-dependencies.md#6-layering-inside-veyracore).
5. The repository layout is as in
   [solution dependencies §4](../architecture/02-solution-dependencies.md#4-repository-layout).

## Alternatives considered

- **Fewer projects** (Core, Application, hosts). Rejected: content parsing, export formats, and
  replay networking would share assemblies with the domain, weakening isolation and AOT checks.
- **One assembly per platform** (Windows, Linux, cloud). Rejected for now: cross-assembly
  `internal` access and project sprawl cost more than namespace layering with architecture
  tests. It can be revisited if Core's build time becomes a problem.
- **Runtime plugins** (loading assemblies from packs). Rejected: it needs reflection-based
  loading, conflicts with Native AOT, and would let content run code
  ([ADR-0021](0021-data-only-content-packs.md)).

## Consequences

- Each agent owns whole projects or Core namespaces, and reviewers can see boundary changes in
  `.csproj` diffs and public API files.
- Core is large. Namespace layering and architecture tests are therefore mandatory, not optional.

## Verification

Architecture tests (`ArchitectureTests.ProjectReferences`, `AssemblyReferences`,
`CoreLayering`, `BannedMembers`) as defined in
[solution dependencies §7](../architecture/02-solution-dependencies.md#7-enforcement).
