# ADR-0011: Restricted YAML authoring profile

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Content packs §10](../specifications/content-packs.md#10-validation-pipeline), [scenario DSL](../specifications/scenario-dsl.md), [architecture §9.7](../architecture/01-architecture-overview.md#97-security-of-the-tool-itself), [dependency evaluation §3.5](../architecture/07-dependency-evaluation.md#35-yaml) |

## Context

Content (blueprints, scenarios, behaviors, sensors, catalogs) is authored by people and must be
readable, diff-friendly, and commentable. YAML fits, but full YAML has features that harm
safety and predictability: aliases enable expansion bombs, custom tags can trigger type
construction, and implicit typing turns unquoted values such as `NO`, `on`, or `012` into
booleans or numbers depending on the YAML version. Content packs from third parties are
untrusted input.

## Decision

1. Content files are YAML in a **restricted profile**:
   - one document per file;
   - no anchors, aliases, or merge keys;
   - no explicit tags;
   - UTF-8 without BOM and LF line endings;
   - the size, depth, node-count, and scalar-length limits in content packs §10.

   Violations are VY10xx errors with file, line, and column.
2. **Schema-driven typing.** Every scalar is read as text and converted according to the
   content kind's schema (string, integer, duration, time expression, selector). YAML's
   implicit typing is never used. `NO` is the string "NO" wherever the schema says string.
3. Parsing uses **YamlDotNet 18.1.2's parser** (event stream) only. Veyra maps events to its own
   DTOs and reports positions. YamlDotNet's reflection-based `Deserializer` and `Serializer` are
   banned.
4. JSON Schemas (2020-12) are published for editor support ([ADR-0010](0010-json-source-generation.md)).
5. Fallback if YamlDotNet's parser fails AOT gate G0.3: VYaml's parser, then an in-house parser
   for this profile.

## Alternatives considered

- **JSON for authoring.** Safe and simple, but no comments and poor readability for long
  narratives.
- **TOML.** Weak at deeply nested structures such as scenario timelines.
- **Full YAML with a reflection deserializer.** Unsafe for untrusted input and not AOT-safe.
- **A custom DSL syntax.** Higher learning and tooling cost for authors.

## Consequences

- Authors cannot use anchors to reuse fragments. Reuse happens through content references and
  parameters, which are explicit and validated.
- Typing surprises disappear, and errors point to exact positions.

## Verification

- Parser tests for every profile violation and limit, including alias bombs and deep nesting.
- Fuzz tests of the YAML front end (no crash, bounded memory).
- G0.3 parses every built-in content file in the AOT binary.
