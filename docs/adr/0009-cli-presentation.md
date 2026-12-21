# ADR-0009: CLI presentation with Spectre.Console

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [CLI command structure §5 and §8](../architecture/05-cli-command-structure.md#5-output), [ADR-0008](0008-cli-command-parsing.md), [ADR-0010](0010-json-source-generation.md) |

## Context

Visual quality is Veyra's second priority, and the CLI is the primary interface for many
users. It needs readable tables, trees, and live progress for long generations, and it must
also be a stable scripting interface.

## Decision

1. Use **Spectre.Console 0.57.2** for terminal rendering, limited to `AnsiConsole`, `Table`,
   `Tree`, `Panel`, `Rule`, `Markup`, `Progress`, `Status`, `SelectionPrompt`, and
   `ConfirmationPrompt`. **Spectre.Console.Cli** and **Spectre.Console.Json** are not referenced.
2. **Streams:** results go to standard output. Progress, prompts, and diagnostics go to standard
   error.
3. **Modes:** rich rendering only when the relevant stream is an interactive terminal. With
   redirection, plain renderers produce stable, uncolored text. `--no-color` and `NO_COLOR`
   disable color everywhere.
4. **Machine output:** `--output json` writes exactly one `veyra.cli/1` document to standard
   output, using source-generated JSON ([ADR-0010](0010-json-source-generation.md)).
   `--progress json` writes `veyra.progress/1` lines to standard error.
5. Content-derived strings always pass through `Markup.Escape`. Generated data can contain
   square brackets, which Spectre treats as markup.
6. Status is never shown by color alone. Symbols and words accompany color.

## Alternatives considered

- **Plain `Console` output only.** Rejected: a large loss in readability for long, multi-stage
  operations.
- **Spectre.Console.Cli for everything.** Rejected for AOT reasons ([ADR-0008](0008-cli-command-parsing.md)).

## Consequences

- Each result type needs two renderers (rich and plain) plus a JSON DTO. This is deliberate: the
  plain renderer is also the fallback if Spectre.Console fails G0.3.
- The `veyra.cli/1` contract is versioned and additive only.

## Verification

- G0.3 exercises every listed widget in the AOT binary.
- CLI-AT-2 (standard output contains only the JSON document), CLI-AT-4 (markup escaping), and
  snapshot tests of plain output.
