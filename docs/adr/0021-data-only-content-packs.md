# ADR-0021: Data-only content packs

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Content packs](../specifications/content-packs.md), [scenario DSL](../specifications/scenario-dsl.md), [architecture §9.7](../architecture/01-architecture-overview.md#97-security-of-the-tool-itself), [ADR-0011](0011-yaml-authoring-profile.md) |

## Context

Extensibility is a stated priority: new blueprints, scenarios, behaviors, sensor postures, and
datasets should not require changes to Veyra's code. Packs will be shared between instructors
and communities, so they are untrusted input. Native AOT also rules out loading code at run time.

## Decision

1. Content packs contain **data only**:
   - YAML and JSON content documents, TSV/CSV datasets, and logic-less text templates;
   - inert assets.

   Packs never contain executable code, scripts that Veyra runs, assemblies, native libraries,
   or expressions with side effects.
2. **Behavior lives in C#.** Actions, handlers, sensors, behavior code, and evidence renderers
   are implemented in Veyra and referenced from content by ID. Content parameterizes and
   composes them.
3. The scenario DSL's expressions (time expressions, selectors, conditions) are a closed,
   side-effect-free language evaluated by Veyra. It has no loops, no user-defined functions, and
   no access to files, the network, the clock, or reflection.
4. Templates are logic-less: substitution, a fixed set of formatters, and grammar expansion
   from datasets. Templates cannot reach the file system or reflection.
5. Packs are parsed with strict limits, archive extraction protections (zip-slip, zip-bomb,
   links, device names), and the restricted YAML profile. Assets with executable magic bytes or
   encoded executables are rejected (VY1505).
6. Third-party packs cannot weaken safety rules. The synthetic data lint applies to every pack,
   and its rules cannot be configured off by content.
7. Packs declare `apiVersion: veyra/v1`, dependencies, and provenance. Runs lock exact pack
   versions and digests.

## Alternatives considered

- **Plugin assemblies.** Rejected: reflection-based loading conflicts with Native AOT and Core
  isolation, and arbitrary code in shared packs is a security risk.
- **Embedded scripting** (Lua, JavaScript, or C# scripting). Rejected: sandboxing, determinism,
  AOT support, and long-term API stability would all become Veyra's burden.
- **A general expression language** (for example dynamic LINQ). Rejected: hard to bound and
  analyze, with the same safety concerns.

## Consequences

- New kinds of behavior or new sources need a Veyra release. New organizations, scenarios
  composed from existing activities, datasets, and postures do not.
- Packs are safe to share and review: diffs are data.

## Verification

- Pack validation tests for every rejection rule (CP-AT series), and archive fuzzing.
- Template engine tests showing that no template can reach files, environment, or reflection.
- Safety lint over every built-in and test pack in CI.
