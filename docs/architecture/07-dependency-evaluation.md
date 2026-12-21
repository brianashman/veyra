# NuGet Dependency Evaluation

| | |
|---|---|
| Status | Proposed |
| Deliverable | 10. NuGet dependency evaluation |
| Survey date | 2026-12-21 (nuget.org registration and flat-container APIs, package `.nuspec` files, upstream build properties) |
| Owner | AG-01 Platform & Build, with the consuming agent for each package |
| Pinned versions | [Directory.Packages.props](../../Directory.Packages.props) |
| AOT details | [Native AOT compatibility report](08-native-aot-compatibility.md) |

> **Evidence boundary.** Nothing in this document has been verified by restoring or building.
> Restore and build require explicit approval, so they run in Phase 0 (gates G0.2–G0.5,
> [roadmap](../roadmap/roadmap.md)). "AOT declared" means the package's own build
> properties declare `IsAotCompatible`/`IsTrimmable`. It is a claim, not proof. Anything without
> a declaration is marked **unverified**.

---

## 1. Criteria

| # | Criterion | Rule |
|---|---|---|
| C1 | License | Allowed in shipped binaries: MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, MS-PL. Fonts: SIL OFL 1.1. Not allowed: copyleft (GPL, LGPL, AGPL), commercial, source-available, missing license metadata |
| C2 | Maintenance | Release within the last 12 months, a supported line for the target framework, responsive issue tracker |
| C3 | Native AOT and trimming | **Required** for every package in the CLI's closure (Core, Content, Application, Infrastructure, Exporters, Replay, Cli). Not required for Gui, Tests, Benchmarks |
| C4 | Determinism | Must not introduce nondeterminism into deterministic projects. No package is allowed in Core |
| C5 | Dependency closure | Small and compatible. Transitive conflicts must be resolvable by central transitive pinning |
| C6 | Security posture | No network or telemetry behavior of its own. NuGet audit clean at the pinned version |
| C7 | Fit | Solves a real need better than a small in-house implementation |

## 2. Summary

| Package | Version | License | Published | Used by | AOT/trim evidence | Decision |
|---|---|---|---|---|---|---|
| System.CommandLine | 2.0.16 | MIT | 2026-12-08 | Cli | Declared (`IsAotCompatible`, `IsTrimmable`, trim analyzer) | **Adopted** (ADR-0008) |
| Spectre.Console | 0.57.2 | MIT | 2026-07-02 | Cli | Declared for net8.0+ targets | **Adopted**, presentation only (ADR-0009) |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | 2026-12-08 | Infrastructure | `.Core` declared. Native e_sqlite3 via SQLitePCLRaw 2.1.14 (Apache-2.0) | **Adopted** (ADR-0012) |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | MIT | 2026-12-08 | Infrastructure, hosts | Runtime library, annotated. Explicit registrations only | **Adopted** (ADR-0014) |
| Microsoft.Extensions.Logging | 10.0.16 | MIT | 2026-12-08 | Application, Infrastructure, hosts | Runtime library, annotated. Source-generated `LoggerMessage` | **Adopted** (ADR-0013) |
| Serilog | 4.4.2 | Apache-2.0 | 2026-12-04 | Infrastructure | Declared for net7.0+ | **Provisional** (ADR-0013) |
| Serilog.Sinks.File | 8.0.0 | Apache-2.0 | 2026-12-04 | Infrastructure | **Unverified** (no declaration) | **Provisional** |
| Serilog.Extensions.Logging | 10.0.0 | Apache-2.0 | 2025-11-21 | Infrastructure | **Unverified** (no declaration) | **Provisional** |
| YamlDotNet | 18.1.2 | MIT | 2026-12-20 | Content | **Unverified**. Only the parser is used, never the reflection serializer | **Adopted, pending G0.3** (ADR-0011) |
| Sep | 0.19.0 | MIT | 2026-12-07 | Exporters | Declared | **Adopted** (ADR-0020) |
| Avalonia, .Desktop, .Fonts.Inter | 12.2.2 | MIT | 2026-12-15 | Gui | Declared. Requires compiled bindings for AOT. GUI runs JIT | **Adopted** (ADR-0015) |
| Avalonia.Controls.DataGrid | 12.1.2 | MIT | 2026-08-03 | Gui | Not required (JIT) | **Adopted** (ADR-0017) |
| Semi.Avalonia, .DataGrid | 12.2.0 | MIT | 2026-12-16 | Gui | Declared for net8.0+ | **Adopted** (ADR-0017) |
| Irihi.Ursa, .Themes.Semi | 2.3.2 | MIT | 2026-12-07 | Gui | Not required (JIT) | **Adopted** (ADR-0017) |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | 2026-03-25 | Gui | Source generators. Not required (JIT) | **Adopted** (ADR-0015) |
| Dock.Avalonia, .Themes.Fluent, Dock.Model.Mvvm | 12.2.0 | MIT | 2026-11-23 | Gui | Not required (JIT) | **Adopted** (ADR-0017) |
| Avalonia.AvaloniaEdit, AvaloniaEdit.TextMate | 12.0.0 | MIT | 2026-04-07 | Gui | Not required (JIT) | **Adopted** (ADR-0017) |
| ScottPlot.Avalonia | 5.1.59 | MIT | 2026-06-22 | Gui | Not required (JIT) | **Adopted** (ADR-0017) |
| xunit.v3 | 4.0.4 | Apache-2.0 | 2026-12-04 | Tests | n/a | **Adopted** (ADR-0018) |
| Verify.XunitV3 | 33.9.4 | MIT | 2026-12-17 | Tests | n/a | **Adopted** (ADR-0018) |
| AwesomeAssertions | 9.6.0 | Apache-2.0 | 2026-08-20 | Tests | n/a | **Adopted** (ADR-0018) |
| Avalonia.Headless | 12.2.2 | MIT | 2026-12-15 | Tests | n/a | **Adopted** (ADR-0018) |
| NodaTime | 3.3.7 | Apache-2.0 | 2026-10-28 | Tests (oracle only) | n/a | **Adopted, tests only** |
| BenchmarkDotNet | 0.15.8 | MIT | 2025-11-29 | Benchmarks | n/a | **Adopted** |
| Microsoft.CodeAnalysis.BannedApiAnalyzers | 5.6.0 | MIT | 2026-07-02 | All (build time) | n/a | **Adopted** (ADR-0024) |
| Microsoft.CodeAnalysis.PublicApiAnalyzers | 5.6.0 | MIT | 2026-07-02 | Libraries (build time) | n/a | **Adopted** (ADR-0024) |

Rejected and deferred packages are in §4 and §5.

## 3. Evaluations by area

### 3.1 CLI parsing

| Candidate | License | Latest | AOT evidence | Assessment |
|---|---|---|---|---|
| **System.CommandLine 2.0.16** | MIT | 2.0.16 (2026-12-08). 3.0.1 is the .NET 11 train | Declared upstream | First-party, stable 2.0 API, no reflection-based binding. Tied to the .NET servicing train, which matches the LTS target. **Chosen** |
| Spectre.Console.Cli 0.57.2 | MIT | 0.57.2 (2026-09-29), 1.0 in alpha | **Declares `IsAotCompatible=false`, `IsTrimmable=false`** | Settings classes are discovered and bound by reflection. Incompatible with C3 |
| ConsoleAppFramework 5.8.1 | MIT | 2026-11-06 | Source generator. Upstream describes it as AOT-safe | Strong runner-up: fast, AOT-safe. Less conventional help and completion features, and a less familiar programming model. Kept as the fallback in ADR-0008 |
| CliFx 3.1.0 | MIT | 2026-12-10 | **Unverified** | Reflection-based attribute model in earlier versions. Not evaluated further |
| Cocona 2.2.0 | MIT | 2023-03-27 | Reflection-based | Stale (C2). Rejected |

### 3.2 CLI presentation

**Spectre.Console 0.57.2** gives tables, trees, live progress, and prompts with
excellent terminal compatibility. Its AOT claim is declared, not verified. The CLI limits
itself to the widgets listed in [CLI §8](05-cli-command-structure.md#8-implementation-structure),
and the Phase 0 spike exercises each one. Fallback: plain renderers already exist for
redirected output, so dropping Spectre would reduce polish but not function.

### 3.3 Persistence

| Candidate | Assessment |
|---|---|
| **Microsoft.Data.Sqlite 10.0.16** | First-party ADO.NET provider. The `.Core` package declares AOT compatibility. Bundles e_sqlite3 (SQLitePCLRaw 2.1.14), which includes the FTS5 module Veyra needs for workbench search (to be verified in G0.3). **Chosen** with handwritten mapping |
| Entity Framework Core (Sqlite) | AOT support requires precompiled queries and remains limited. Too heavy for a catalog and an index. Rejected |
| Dapper 2.1.100 | Reflection and emit-based mapping. Its AOT variant would add a generator for little benefit over handwritten readers. Not adopted |

Note: Microsoft.Data.Sqlite 11.x depends on SQLitePCLRaw 3.x. Veyra stays on the 10.0.x
servicing line with SQLitePCLRaw 2.1.x until a deliberate upgrade.

### 3.4 Logging and dependency injection

- **Microsoft.Extensions.Logging** with source-generated `LoggerMessage` methods is the logging
  API in all projects except Core, which does not log.
- **Serilog** (with `Serilog.Sinks.File` and `Serilog.Extensions.Logging`) provides rolling
  file output. It is **provisional**: Serilog declares AOT compatibility, the two satellites do
  not. If the G0.3 spike shows trim or AOT warnings, the fallback is a small in-house
  `ILoggerProvider` that writes rolling files (about 300 lines, no dependency). Configuration is
  code-only. `Serilog.Settings.Configuration` is never used because it is reflection-based.
- **Microsoft.Extensions.DependencyInjection** with explicit registrations in one composition
  helper. No assembly scanning, no `Scrutor`-style registration.
  `Microsoft.Extensions.Hosting` is not adopted: hosts are short-lived processes and do not
  need the generic host's configuration and lifetime machinery.

### 3.5 YAML

| Candidate | License | Latest | Assessment |
|---|---|---|---|
| **YamlDotNet 18.1.2** | MIT | 2026-12-20 | Mature, actively maintained, spec-compliant parser with line and column marks. Veyra uses only the event parser and maps events to DTOs itself, enforcing the restricted profile (no anchors, aliases, tags, merge keys). **AOT unverified** until G0.3 |
| VYaml 1.6.2 | MIT | 2026-12-07 | Designed for AOT and IL2CPP, source-generated serializer, low-level parser. **Fallback** if YamlDotNet's parser shows AOT warnings |
| SharpYaml 3.19.1 | MIT | 2026-12-19 | Viable alternative. Not needed |
| Vecc.YamlDotNet.Analyzers.StaticGenerator 18.1.2 | `LICENSE.txt` (no SPDX expression) | 2026-12-20 | Not needed, because Veyra does not use the YamlDotNet serializer. License metadata would need review |

### 3.6 CSV

**Sep 0.19.0** (MIT, declares AOT compatibility, very fast, span-based, net8.0+ targets) is
used for CSV exports and dataset files. **CsvHelper** 34.1.0 (MS-PL or Apache-2.0) relies on
reflection and expression-tree mapping, which conflicts with C3. Rejected.

### 3.7 GUI

| Area | Choice | Alternatives considered |
|---|---|---|
| Framework | **Avalonia 12.2.2** | — (mandated by the brief). Verified to be current and MIT |
| Theme and design system | **Semi.Avalonia 12.2.0** plus **Ursa 2.3.2** | FluentAvaloniaUI 3.1.0 (MIT, AOT declared, net10.0 only): a good alternative with a Windows-like look. SukiUI 7.0.1: rejected because it depends on `System.Linq.Dynamic.Core` (runtime expression parsing), and current nuspec license metadata is missing |
| MVVM | **CommunityToolkit.Mvvm 8.4.2** | ReactiveUI: heavier, reactive style not needed. The `ReactiveUI.Avalonia` package metadata shows a deprecation notice |
| Data grid | **Avalonia.Controls.DataGrid 12.1.2** (plus Semi theme) | `Avalonia.Controls.TreeDataGrid` 12.3.4: no license metadata and depends on `AvaloniaUI.Licensing` (commercial). Rejected |
| Docking | **Dock.Avalonia 12.2.0** | Hand-rolled split panes: less capable, no layout persistence |
| Code and record viewer | **AvaloniaEdit 12.0.0** with TextMate grammars | Plain `TextBox`: no highlighting or virtualization |
| Charts | **ScottPlot.Avalonia 5.1.59** | LiveChartsCore.SkiaSharpView.Avalonia 2.2.0 depends on **Avalonia 11.0.0**, incompatible with Avalonia 12. Rejected |
| Developer tools | None in the product | `Avalonia.Diagnostics` has no v12 release (latest 11.3.24). `AvaloniaUI.DiagnosticsSupport` 2.2.3 has no license metadata. Not adopted. Developers may use AvaloniaUI's separately licensed tools locally without adding package references |

Transitive note: Avalonia 12.2.2 (Avalonia.Skia) requires SkiaSharp ≥ 3.119.4 and ScottPlot
5.1.59 requires ≥ 3.119.0, so NuGet resolves 3.119.4 without conflict. SkiaSharp 4.x exists
(4.159.0) but must not be pinned until Avalonia supports it.

### 3.8 Testing and benchmarks

| Area | Choice | Notes |
|---|---|---|
| Framework | **xunit.v3 4.0.4** on Microsoft.Testing.Platform | `global.json` sets `"test": { "runner": "Microsoft.Testing.Platform" }`, the .NET 10 SDK mechanism for `dotnet test` with MTP. `xunit` 2.9.3 is deprecated in favor of xunit.v3. `Microsoft.NET.Test.Sdk` is not needed under MTP |
| Snapshots | **Verify.XunitV3 33.9.4** | Requires `xunit.v3.extensibility.core` ≥ 4.0.4 |
| Assertions | **AwesomeAssertions 9.6.0** (Apache-2.0, no dependencies) | FluentAssertions 8.x is under the Xceed community license (commercial use restricted): rejected (C1). Shouldly 4.3.0 (BSD-3): last release 2025-01, and its DiffEngine 11 dependency conflicts with Verify's DiffEngine line. Not chosen |
| GUI tests | **Avalonia.Headless 12.2.2** through `HeadlessUnitTestSession` | `Avalonia.Headless.XUnit` 12.2.2 constrains `xunit.v3.extensibility.core` to `[3.2.2, 4.0.0)`, which conflicts with Verify.XunitV3. Not used |
| Time-zone oracle | **NodaTime 3.3.7** (tests only) | Product code embeds its own rules ([ADR-0007](../adr/0007-embedded-time-zone-rules.md)) |
| Property testing | Handwritten generators over Veyra's deterministic RNG | CsCheck 5.0.2 (Apache-2.0, net10.0): **deferred**. Revisit in Phase 1 if shrinking is needed |
| Benchmarks | **BenchmarkDotNet 0.15.8** | 0.16 is in preview |

### 3.9 Analyzers

**BannedApiAnalyzers** and **PublicApiAnalyzers** 5.6.0 are adopted
([ADR-0024](../adr/0024-analyzer-policy.md)). The built-in .NET analyzers at
`AnalysisLevel 10.0-recommended` with warnings as errors cover most quality rules.
Meziantou.Analyzer (MIT), Roslynator (Apache-2.0), and StyleCop.Analyzers (MIT, last stable
1.3.180, with 1.4 still in beta) were reviewed and not adopted for now: they overlap
substantially with the built-in rules and add noise under warnings-as-errors. They can be
reconsidered by ADR.

## 4. Rejected

### Rejected: Spectre.Console.Cli

Declares `IsAotCompatible=false` and `IsTrimmable=false` upstream. Its reflection-based
settings binding is fundamental to its design. See ADR-0008.

### Rejected: Bogus

MIT and popular, but unsuitable for Veyra ([ADR-0019](../adr/0019-reject-bogus-curated-datasets.md)):
its datasets and algorithms change between versions (breaking determinism across upgrades),
its locales are generic fake data that produce repetitive, placeholder-like output (realism),
it relies on reflection for rule-based generation, and its data has no per-dataset provenance.
Veyra uses curated datasets with provenance instead ([content packs §6](../specifications/content-packs.md#6-datasets)).

### Rejected: MediatR

Version 15 is distributed under a dual commercial and RPL-1.5 license (C1). Veyra does not need a
mediator. Application services are called directly.

### Rejected: FluentAssertions

Version 8 is licensed under the Xceed Community License, which restricts commercial use (C1).
AwesomeAssertions is the community fork under Apache-2.0.

### Rejected: Avalonia.Controls.TreeDataGrid

No license metadata on the current version and a dependency on `AvaloniaUI.Licensing`
(commercial licensing).

### Rejected: LiveChartsCore.SkiaSharpView.Avalonia

Depends on Avalonia 11.0.0. Incompatible with Avalonia 12.

### Rejected: SukiUI

Depends on `System.Linq.Dynamic.Core`. License metadata missing in the current package.

### Rejected: CsvHelper

Reflection-based mapping conflicts with Native AOT requirements for Exporters.

### Rejected: NetArchTest.Rules

Last release 1.3.2 in 2021 (C2), and it has no license metadata in the package. Architecture
rules are implemented as tests over assembly metadata with `System.Reflection.Metadata` (part of
the BCL), which reads references and types without loading assemblies
([02-solution-dependencies](02-solution-dependencies.md)).

### Rejected: Cocona, Entity Framework Core, Dapper

See §3.1 and §3.3.

## 5. Deferred

| Package | Reason | Revisit |
|---|---|---|
| MimeKit 5.1.1 (MIT) | Email evidence can be written as RFC 5322 text without it. Adopt only if MIME construction (multipart, encodings) becomes complex enough to justify it | Phase 3 |
| DocumentFormat.OpenXml 3.5.1 (MIT) | DOCX and XLSX evidence are not in early phases. AOT status to be checked if they move into the CLI closure | Phase 3+ |
| CsCheck 5.0.2 (Apache-2.0) | Property testing with shrinking | Phase 1 |
| VYaml 1.6.2 (MIT) | Fallback for YAML if G0.3 fails for YamlDotNet | Phase 0 |
| ConsoleAppFramework 5.8.1 (MIT) | Fallback for CLI parsing if G0.3 fails for System.CommandLine | Phase 0 |

## 6. Verification plan

| Gate | Check | Pass condition |
|---|---|---|
| G0.1 | Install .NET SDK 10.0.405 (owner action) | `dotnet --version` reports 10.0.405 under `global.json` |
| G0.2 | `dotnet restore` with lock files and NuGet audit | Restore succeeds; no audit findings at moderate or higher severity |
| G0.3 | AOT spike: a throwaway console app referencing System.CommandLine, Spectre.Console, Microsoft.Data.Sqlite (with FTS5 query), MEL/MEDI, Serilog and satellites, YamlDotNet (parser), Sep, and `System.Text.Json` source generation, published with `PublishAot` on win-x64, linux-x64, osx-arm64 | Zero trim and AOT warnings with warnings as errors. Smoke test passes on each RID |
| G0.4 | GUI spike: window with Semi theme, Ursa control, DataGrid, Dock layout, AvaloniaEdit with a TextMate grammar, ScottPlot chart, compiled bindings | Renders on Windows, Linux, macOS. Headless test passes |
| G0.5 | Test-stack spike: xunit.v3 on MTP, Verify snapshot, AwesomeAssertions, Avalonia.Headless session | `dotnet test` passes from the command line and in CI |

Results update this document and the [AOT report](08-native-aot-compatibility.md). An item
moves from *declared* or *unverified* to *verified* only with a recorded build log.

## 7. Adding or upgrading a dependency

1. Open an ADR (or amend the area's ADR) with the criteria table above filled in.
2. Add the version to `Directory.Packages.props` with a comment stating license, AOT status, and ADR.
3. For CLI-closure packages, re-run the G0.3 AOT publish in CI on all RIDs.
4. Upgrades of Microsoft packages follow the 10.0.x servicing train. Major-version upgrades
   are planned changes with their own ADR.
