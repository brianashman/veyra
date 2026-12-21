# ADR-0010: JSON through System.Text.Json source generation

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [AOT report §2–3](../architecture/08-native-aot-compatibility.md#3-coding-rules-for-aot-compatible-projects), [export and run layout §3](../specifications/export-and-run-layout.md#3-canonical-dataset-vcd1), [`Directory.Build.props`](../../Directory.Build.props) |

## Context

Veyra writes and reads JSON everywhere: settings, run manifests, the canonical dataset, JSON
export formats, CLI output, and generated JSON Schemas. Reflection-based serialization is not
AOT-safe, and its default behaviors (property order, escaping) are not a sound basis for
byte-identical output.

## Decision

1. All JSON serialization uses **System.Text.Json source generation**. Each assembly that
   serializes has one `JsonSerializerContext` listing every serialized type. Calls always pass
   `JsonTypeInfo<T>` or the context.
2. `JsonSerializerIsReflectionEnabledByDefault=false` is set for Veyra.Cli and Veyra.Gui, so
   accidental reflection use fails in every build configuration.
3. **Byte-stable output.** Canonical and export JSON is written with `Utf8JsonWriter` in explicit
   field order, as each format's specification documents. Each format pins its encoder and
   escaping rules explicitly. `JavaScriptEncoder.Default` is never relied on implicitly.
   Numbers are integers only in the canonical dataset (VCD-2).
4. Indentation: canonical and export files are compact (one JSON object per line where the
   format is line-delimited). Settings and manifests are indented with LF line endings.
5. JSON Schemas for content kinds are generated from the content model and checked in under
   `schemas/`. CI verifies they are current.

## Alternatives considered

- **Reflection-based `JsonSerializer`.** Not AOT-safe, and output details would depend on
  runtime metadata.
- **Newtonsoft.Json.** Reflection-based and not AOT-compatible.
- **Handwritten writers everywhere.** Used where byte layout is a specification (canonical
  dataset, exports). For settings and DTOs, source generation is safer and less code.

## Consequences

- Adding a serialized type requires registering it in the context. Analyzer warnings catch
  omissions at build time.
- Escaping differences between Veyra's JSON and a real product's JSON logs are controlled per
  format and covered by golden samples.

## Verification

- AOT analyzers (IL2026, IL3050) under warnings as errors; reflection switch off in hosts.
- Golden snapshot tests per JSON format; schema freshness check in CI.
