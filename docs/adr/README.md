# Architecture Decision Records

This folder holds Veyra's architecture decision records (ADRs). The process is defined in
[ADR-0001](0001-record-architecture-decisions.md).

All ADRs below are **Proposed**: they become Accepted when the owner approves the design.

| ADR | Title | Area | Status |
|---|---|---|---|
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Process | Proposed |
| [0002](0002-target-dotnet-10-lts.md) | Target .NET 10 LTS | Platform | Superseded by 0025 |
| [0003](0003-solution-structure.md) | Solution structure | Architecture | Proposed |
| [0004](0004-core-isolation.md) | Core isolation | Architecture | Proposed |
| [0005](0005-simulation-pipeline.md) | Action → observation → sensor simulation pipeline | Simulation | Proposed |
| [0006](0006-deterministic-generation.md) | Deterministic generation | Simulation | Proposed |
| [0007](0007-embedded-time-zone-rules.md) | Embedded time-zone rules | Simulation | Proposed |
| [0008](0008-cli-command-parsing.md) | CLI command parsing with System.CommandLine | CLI | Proposed |
| [0009](0009-cli-presentation.md) | CLI presentation with Spectre.Console | CLI | Proposed |
| [0010](0010-json-source-generation.md) | JSON through System.Text.Json source generation | Serialization | Proposed |
| [0011](0011-yaml-authoring-profile.md) | Restricted YAML authoring profile | Content | Proposed |
| [0012](0012-sqlite-persistence.md) | SQLite for the catalog and workbench index | Persistence | Proposed |
| [0013](0013-logging.md) | Logging | Operations | Proposed |
| [0014](0014-dependency-injection.md) | Explicit dependency injection | Composition | Proposed |
| [0015](0015-gui-framework-and-design-system.md) | GUI framework and design system | GUI | Proposed |
| [0016](0016-gui-runtime-mode.md) | GUI runtime mode | GUI | Proposed |
| [0017](0017-gui-component-libraries.md) | GUI component libraries | GUI | Proposed |
| [0018](0018-test-stack.md) | Test stack | Quality | Proposed |
| [0019](0019-reject-bogus-curated-datasets.md) | Reject Bogus; use curated datasets | Content | Proposed |
| [0020](0020-csv-with-sep.md) | CSV with Sep | Serialization | Proposed |
| [0021](0021-data-only-content-packs.md) | Data-only content packs | Content | Proposed |
| [0022](0022-synthetic-data-policy.md) | Synthetic data policy | Safety | Proposed (contains an owner decision) |
| [0023](0023-canonical-dataset.md) | Canonical dataset as the single persisted record stream | Output | Proposed |
| [0024](0024-analyzer-policy.md) | Analyzer policy | Quality | Proposed |
| [0025](0025-target-dotnet-11.md) | Target .NET 11 | Platform | Accepted |

## Template

```markdown
# ADR-NNNN: Title

| | |
|---|---|
| Status | Proposed |
| Date | yyyy-mm-dd |
| Deciders | … |
| Related | … |

## Context
## Decision
## Alternatives considered
## Consequences
## Verification
```
