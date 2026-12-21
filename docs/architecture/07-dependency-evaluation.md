# NuGet Dependency Evaluation

| | |
|---|---|
| Status | Proposed |
| Deliverable | 10. NuGet dependency evaluation |
| Survey date | 2026-12-21 (nuget.org registration and flat-container APIs, package `.nuspec` files, nuget.org license pages, upstream project files, vendor documentation) |
| Owner | AG-01 Platform & Build, with the consuming agent for each package |
| Pinned versions | [Directory.Packages.props](../../Directory.Packages.props) |
| AOT details | [Native AOT compatibility report](08-native-aot-compatibility.md) |

> **Evidence boundary.** Nothing in this document has been verified by restoring or building.
> Restore and build require explicit approval, so they run in Phase 0 (gates G0.2–G0.5,
> [roadmap](../roadmap/roadmap.md)). "AOT declared" means the package's own project file declares
> `IsAotCompatible`/`IsTrimmable`. It is a claim by the package author, not proof. Anything without
> a declaration is marked **unverified**. Facts marked *verified* were read from the source named
> in the row on the survey date.

---

## 1. Criteria

| # | Criterion | Rule |
|---|---|---|
| C1 | License | Allowed: MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, MS-PL; SIL OFL 1.1 for fonts. Not allowed without an owner decision: copyleft (GPL, LGPL, AGPL), commercial or fee-bearing terms, source-available licenses, missing license metadata. The rule applies to the whole dependency closure, not only direct references |
| C2 | Maintenance | A release (stable or preview) within the last 12 months, a supported line for the target framework, responsive issue tracker |
| C3 | Native AOT and trimming | **Required** for every package in the CLI's closure (Core, Content, Application, Infrastructure, Exporters, Replay, Cli). Not required for Gui, Tests, Benchmarks |
| C4 | Determinism | Must not introduce nondeterminism into deterministic projects. No package is allowed in Core |
| C5 | Dependency closure | Small and compatible. Transitive conflicts must be resolvable by central transitive pinning |
| C6 | Privacy and network behavior | Product binaries must not contact any network service on their own. Build-time and test-time telemetry in the toolchain must be opted out (§7). NuGet audit clean at the pinned version |
| C7 | Fit | Solves a real need better than a small in-house implementation |

## 2. Summary

| Package | Version | License | Published | Used by | AOT/trim evidence | Decision |
|---|---|---|---|---|---|---|
| System.CommandLine | 2.0.16 | MIT | 2026-12-08 | Cli | Declared | **Adopted** (ADR-0008) |
| Spectre.Console | 0.57.2 | MIT | 2026-07-02 | Cli | Declared for net8.0+. Its new dependency Spectre.Console.Ansi 0.57.2 is **unverified** | **Adopted**, presentation only (ADR-0009) |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | 2026-12-08 | Infrastructure | `.Core` declared. Native e_sqlite3 via SQLitePCLRaw 2.1.14 (Apache-2.0) | **Adopted** (ADR-0012) |
| Microsoft.Extensions.DependencyInjection (+ .Abstractions) | 10.0.16 | MIT | 2026-12-08 | Application, Infrastructure, hosts | Part of the .NET runtime libraries, trim-annotated. Explicit registrations only | **Adopted** (ADR-0014) |
| Microsoft.Extensions.Logging (+ .Abstractions) | 10.0.16 | MIT | 2026-12-08 | Application, Infrastructure, hosts | Part of the .NET runtime libraries, trim-annotated. Source-generated `LoggerMessage` | **Adopted** (ADR-0013) |
| Serilog | 4.4.2 | Apache-2.0 | 2026-12-04 | Infrastructure | Declared for net7.0+ | **Provisional** (ADR-0013) |
| Serilog.Sinks.File | 8.0.0 | Apache-2.0 | 2026-12-04 | Infrastructure | **Unverified** (no declaration) | **Provisional** |
| Serilog.Extensions.Logging | 10.0.0 | Apache-2.0 | 2025-11-21 | Infrastructure | **Unverified** (no declaration) | **Provisional** |
| YamlDotNet | 18.1.2 | MIT | 2026-12-20 | Content | **Unverified** (no declaration). Only the parser is used, never the reflection serializer | **Adopted, pending G0.3** (ADR-0011) |
| Sep | 0.19.0 | MIT | 2026-12-07 | Exporters | Declared | **Adopted** (ADR-0020) |
| Avalonia, Avalonia.Desktop, Avalonia.Fonts.Inter | 12.2.2 | MIT | 2026-12-15 | Gui | Not required (GUI runs JIT, ADR-0016) | **Adopted** (ADR-0015) |
| Avalonia.Controls.DataGrid | 12.1.2 | MIT | 2026-08-03 | Gui | Not required | **Adopted** (ADR-0017) |
| Semi.Avalonia, Semi.Avalonia.DataGrid | 12.2.0 | MIT | 2026-12-16 | Gui | Not required | **Adopted** (ADR-0017) |
| Irihi.Ursa, Irihi.Ursa.Themes.Semi | 2.3.2 | MIT | 2026-12-07 | Gui | Not required | **Adopted** (ADR-0017) |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | 2026-03-25 | Gui | Not required (source generators) | **Adopted** (ADR-0015) |
| Dock.Avalonia, Dock.Avalonia.Themes.Fluent, Dock.Model.Mvvm | 12.2.0 | MIT | 2026-11-23 | Gui | Not required | **Adopted** (ADR-0017) |
| Avalonia.AvaloniaEdit, AvaloniaEdit.TextMate | 12.0.0 | MIT | 2026-04-07 | Gui | Not required | **Adopted** (ADR-0017) |
| ScottPlot.Avalonia | 5.1.59 | MIT | 2026-06-22 | Gui | Not required | **Adopted** (ADR-0017) |
| xunit.v3 | 4.0.4 | Apache-2.0 | 2026-12-04 | Tests | n/a | **Adopted** (ADR-0018). Test telemetry opted out (§7) |
| AwesomeAssertions | 9.6.0 | Apache-2.0 | 2026-08-20 | Tests | n/a | **Adopted** (ADR-0018), owner to confirm (§8) |
| Avalonia.Headless | 12.2.2 | MIT | 2026-12-15 | Tests | n/a | **Adopted** (ADR-0018) |
| NodaTime | 3.3.7 | Apache-2.0 | 2026-10-28 | Tests (oracle only) | n/a | **Adopted, tests only** |
| BenchmarkDotNet | 0.15.8 | MIT | 2025-11-29 | Benchmarks | n/a | **Adopted** (0.16 previews show active maintenance) |
| Microsoft.CodeAnalysis.BannedApiAnalyzers | 5.6.0 | MIT | 2026-07-02 | Deterministic projects (build time) | n/a | **Adopted** (ADR-0024) |
| Microsoft.CodeAnalysis.PublicApiAnalyzers | 5.6.0 | MIT | 2026-07-02 | Libraries (build time) | n/a | **Adopted** (ADR-0024) |
| Verify.XunitV3 | 33.9.4 | MIT, but depends on **Verify 33.9.4 under a fee-bearing EULA** | 2026-12-17 | Tests | n/a | **Owner decision** (§8). Default: not used; in-house snapshot helper |

Rejected and deferred packages are in §4 and §5.

## 3. Evaluations by area

### 3.1 CLI parsing

| Candidate | License | Latest | AOT evidence | Assessment |
|---|---|---|---|---|
| **System.CommandLine 2.0.16** | MIT | 2.0.16 (2026-12-08) | Declared | First-party, stable 2.0 API, no reflection-based model binding. Serviced on the same day as the .NET 10.0.16 packages, which matches the LTS target. **Chosen** |
| System.CommandLine 3.0.1 | MIT | 3.0.1 (2026-12-08), targets net10.0 and netstandard2.0 | Not reviewed | New major version published alongside the .NET 11 servicing release. Its changes have not been reviewed. Moving to 3.x requires an ADR-0008 amendment after the Phase 0 spike |
| Spectre.Console.Cli 0.57.2 | MIT | 0.57.2 (2026-09-29); 1.0 in alpha | **Verified: the upstream project file sets `IsAotCompatible=false` and `IsTrimmable=false` for every target except netstandard2.0** | Rejected (§4) |
| ConsoleAppFramework 5.8.1 | MIT | 2026-11-06 | Source generator; upstream describes it as AOT-safe (claim) | Strong runner-up and the ADR-0008 fallback: generator-based, with no reflection at run time. Not chosen because System.CommandLine is first-party and serviced with .NET 10; its help and completion features were not evaluated in depth |
| CliFx 3.1.0 | MIT | 2026-12-10 | **Unverified** | Not evaluated further because System.CommandLine meets the need |
| Cocona 2.2.0 | MIT | 2023-03-27 | **Unverified** | Fails C2 (no release since 2023). Rejected |

### 3.2 CLI presentation

**Spectre.Console 0.57.2** gives tables, trees, live progress, and prompts with excellent terminal
compatibility. Its AOT claim is declared, not verified, and 0.57 split ANSI handling into a new
`Spectre.Console.Ansi` package whose declaration has not been checked. The CLI limits itself to
the widgets listed in [CLI §8](05-cli-command-structure.md#8-implementation-structure), and the
Phase 0 spike exercises each one. Fallback: the plain renderers used for redirected output also
work on a terminal, so dropping Spectre would cost polish, not function.

### 3.3 Persistence

| Candidate | Assessment |
|---|---|
| **Microsoft.Data.Sqlite 10.0.16** | First-party ADO.NET provider; `.Core` declares AOT compatibility. Depends on SQLitePCLRaw 2.1.14 (bundle_e_sqlite3, core, provider, lib; all Apache-2.0), which ships native e_sqlite3 builds. Veyra needs FTS5 for workbench search; whether the bundled build enables FTS5 is verified in G0.3. **Chosen**, with handwritten mapping |
| Microsoft.Data.Sqlite 11.0.1 | Depends on SQLitePCLRaw 3.0.5 and follows the .NET 11 train. Veyra stays on 10.0.x with SQLitePCLRaw 2.1.x until a deliberate, ADR-recorded upgrade |
| Entity Framework Core (Sqlite) | The current 11.0.1 package targets net11.0 only, and EF Core's AOT support depends on precompiled queries. Too heavy for a catalog and an index. Rejected |
| Dapper 2.1.100 | Runtime IL emit for mapping, which Native AOT cannot use; its separate AOT generator would add machinery for little benefit over handwritten readers. Not adopted |

### 3.4 Logging and dependency injection

- **Microsoft.Extensions.Logging** with source-generated `LoggerMessage` methods is the logging
  API everywhere except Core, which does not log.
- **Serilog** (with `Serilog.Sinks.File` and `Serilog.Extensions.Logging`) provides rolling file
  output. It is **provisional**: Serilog declares AOT compatibility, the two satellites do not.
  If the G0.3 spike shows trim or AOT warnings, the fallback is a small in-house
  `ILoggerProvider` that writes rolling files (estimated at a few hundred lines, no dependency).
  Configuration is code-only; `Serilog.Settings.Configuration` is never used because it binds
  configuration by reflection. `Serilog.Extensions.Logging` 10.0.0 matches the Microsoft.Extensions
  10.0 line; its 11.x line was not evaluated.
- **Microsoft.Extensions.DependencyInjection** with explicit registrations in one composition
  helper. No assembly scanning and no convention-based registration.
  `Microsoft.Extensions.Hosting` is not adopted: both hosts are short-lived desktop or console
  processes that do not need the generic host's configuration and lifetime machinery.

### 3.5 YAML

| Candidate | License | Latest | Assessment |
|---|---|---|---|
| **YamlDotNet 18.1.2** | MIT, no dependencies | 2026-12-20 | Mature, actively maintained parser with line and column marks. Veyra uses only the parser's event stream and maps events to DTOs itself, which also enforces the restricted profile (no anchors, aliases, tags, or merge keys). **AOT unverified** until G0.3 |
| VYaml 1.6.2 | MIT | 2026-12-07 | Upstream describes it as built for AOT environments, with a low-level parser and a source-generated serializer (claim). **Fallback** if YamlDotNet's parser produces AOT warnings |
| SharpYaml 3.19.1 | MIT | 2026-12-19 | Viable alternative. Not needed |
| Vecc.YamlDotNet.Analyzers.StaticGenerator 18.1.2 | License file, no SPDX expression | 2026-12-20 | Not needed, because Veyra does not use the YamlDotNet serializer |

### 3.6 CSV

**Sep 0.19.0** (MIT, no dependencies, declares AOT and trim compatibility, span-based) is used for
CSV exports and dataset files. **CsvHelper 34.1.0** (MS-PL or Apache-2.0) builds its class maps
with reflection and expression trees, which conflicts with C3. Rejected.

### 3.7 GUI

| Area | Choice | Alternatives considered |
|---|---|---|
| Framework | **Avalonia 12.2.2** | Mandated by the brief; verified current and MIT. Brings Avalonia.BuildServices (build-time telemetry, §7) |
| Theme and design system | **Semi.Avalonia 12.2.0** and **Ursa 2.3.2** (both depend on Irihi.Avalonia.Shared 0.5.0, MIT) | FluentAvaloniaUI 3.1.0 (MIT, net10.0 only): a good alternative with a Windows look; not chosen because Semi and Ursa together cover more of Veyra's controls. SukiUI 7.0.1: rejected (§4) |
| MVVM | **CommunityToolkit.Mvvm 8.4.2** | ReactiveUI: a heavier reactive programming model that Veyra does not need |
| Data grid | **Avalonia.Controls.DataGrid 12.1.2** with the Semi theme | Avalonia.Controls.TreeDataGrid 12.3.4: rejected (§4) |
| Docking | **Dock.Avalonia 12.2.0** | Hand-built split panes: less capable, no layout persistence |
| Record viewer | **AvaloniaEdit 12.0.0** with TextMate grammars (TextMateSharp 2.0.3 and Onigwrap 1.0.10, both MIT) | A plain `TextBox`: no highlighting or virtualization |
| Charts | **ScottPlot.Avalonia 5.1.59** | LiveChartsCore.SkiaSharpView.Avalonia 2.2.0: rejected (§4) |
| Developer tools | None in the product | `Avalonia.Diagnostics` has no 12.x release (latest 11.3.24). `AvaloniaUI.DiagnosticsSupport` 2.2.3 has no license metadata. Neither is referenced |

Transitive note (verified from nuspecs): Avalonia.Skia 12.2.2 requires SkiaSharp 3.119.4 and
ScottPlot 5.1.59 requires SkiaSharp 3.119.0 or later, so NuGet resolves 3.119.4 without conflict.
SkiaSharp 4.x exists (4.159.0) but must not be pinned until Avalonia supports it.

### 3.8 Testing and benchmarks

| Area | Choice | Notes |
|---|---|---|
| Framework | **xunit.v3 4.0.4** on Microsoft.Testing.Platform (MTP) v2 | `global.json` sets `"test": { "runner": "Microsoft.Testing.Platform" }`, the .NET 10 SDK switch for `dotnet test` on MTP. The `xunit` 2.x package is marked legacy in favor of xunit.v3. `Microsoft.NET.Test.Sdk` is not needed under MTP. xunit.v3's MTP packages bring Microsoft.Testing.Extensions.Telemetry, which is opted out (§7) |
| Snapshots | **In-house snapshot helper** in Veyra.Tests (default, [testing §4.4](09-testing-and-validation.md#44-snapshot-and-golden-tests)) | Verify.XunitV3 is technically excellent, but the `Verify` binaries carry a fee-bearing EULA (§8, OD-DEP-1) |
| Assertions | **AwesomeAssertions 9.6.0** (Apache-2.0, no dependencies) | FluentAssertions 8.x: rejected (§4). Shouldly 4.3.0 (BSD-3-Clause): last stable release 2025-01 (5.0 is in preview); not chosen |
| GUI tests | **Avalonia.Headless 12.2.2** through `HeadlessUnitTestSession` | `Avalonia.Headless.XUnit` 12.2.2 constrains `xunit.v3.extensibility.core` to `[3.2.2, 4.0.0)`, but xunit.v3 4.0.4 itself requires 4.0.4. Not used |
| Time-zone oracle | **NodaTime 3.3.7** (tests only) | Product code embeds its own rules ([ADR-0007](../adr/0007-embedded-time-zone-rules.md)) |
| Property testing | Handwritten generators over Veyra's deterministic random streams | CsCheck 5.0.2 (Apache-2.0): **deferred**, revisit in Phase 1 if shrinking is needed |
| Benchmarks | **BenchmarkDotNet 0.15.8** | Its closure (CommandLineParser, Iced, Gee.External.Capstone, Perfolizer, Microsoft.Diagnostics.*, Roslyn) is all MIT. Benchmarks are never shipped |

### 3.9 Analyzers

**BannedApiAnalyzers** and **PublicApiAnalyzers** 5.6.0 are adopted
([ADR-0024](../adr/0024-analyzer-policy.md)). The built-in .NET analyzers at
`AnalysisLevel 10.0-recommended`, with warnings as errors, cover most quality rules.
Meziantou.Analyzer (MIT), Roslynator.Analyzers (Apache-2.0), and StyleCop.Analyzers (MIT; latest
stable 1.3.180) were reviewed and not adopted: they overlap heavily with the built-in rules and
add noise under warnings as errors. They can be reconsidered by ADR.

## 4. Rejected

### Rejected: Spectre.Console.Cli

The upstream project file sets `IsAotCompatible=false` and `IsTrimmable=false` for net8.0, net9.0,
and net10.0. Its reflection-based settings binding is central to its design. See ADR-0008.

### Rejected: Bogus

MIT and popular, but unsuitable for Veyra ([ADR-0019](../adr/0019-reject-bogus-curated-datasets.md)):
its generated values depend on its datasets and algorithms, which can change between versions (a
determinism risk across upgrades); its locale data produces generic, repetitive output (a realism
problem); `Faker<T>` populates objects by reflection; its datasets carry no per-item provenance;
and its last release was 2025-10-26. Veyra uses curated datasets with provenance instead
([content packs §6](../specifications/content-packs.md#6-datasets)).

### Rejected: MediatR

Current versions are distributed under commercial licensing terms (C1). Veyra does not need a
mediator: Application services are called directly.

### Rejected: FluentAssertions

Version 8 is licensed under the Xceed Community License, which restricts commercial use (C1).
AwesomeAssertions is the Apache-2.0 community fork of the last Apache-licensed line.

### Rejected: Avalonia.Controls.TreeDataGrid

Version 12.3.4 has no license metadata and depends on `AvaloniaUI.Licensing` 3.2.1 (verified
from its nuspec), which ties it to Avalonia's commercial licensing.

### Rejected: LiveChartsCore.SkiaSharpView.Avalonia

Version 2.2.0 depends on Avalonia 11.0.0 (verified from its nuspec). Incompatible with Avalonia 12.

### Rejected: SukiUI

Version 7.0.1 depends on `System.Linq.Dynamic.Core` (runtime expression parsing) and its nuspec
carries no license metadata.

### Rejected: CsvHelper

Reflection and expression-tree mapping conflict with the Native AOT requirement for Exporters.

### Rejected: NetArchTest.Rules

Last release 1.3.2 in 2021 (C2), and no license metadata in the package. Architecture rules are
implemented as tests over assembly metadata with `System.Reflection.Metadata` (part of the .NET
runtime libraries), which reads references and types without loading assemblies
([02-solution-dependencies](02-solution-dependencies.md)).

### Rejected: Cocona, Entity Framework Core, Dapper

See §3.1 and §3.3.

## 5. Deferred

| Package | Reason | Revisit |
|---|---|---|
| MimeKit 5.1.1 (MIT) | Email evidence can be written as RFC 5322 text without it. Adopt only if MIME construction (multipart, transfer encodings) becomes complex enough to justify it | Phase 3 |
| DocumentFormat.OpenXml 3.5.1 (MIT) | DOCX and XLSX evidence are not in early phases. AOT status to be checked if they enter the CLI closure | Phase 3+ |
| CsCheck 5.0.2 (Apache-2.0) | Property testing with shrinking | Phase 1 |
| VYaml 1.6.2 (MIT) | Fallback for YAML if YamlDotNet fails G0.3 | Phase 0 |
| ConsoleAppFramework 5.8.1 (MIT) | Fallback for CLI parsing if System.CommandLine fails G0.3 | Phase 0 |
| System.CommandLine 3.x | Review changes and AOT declaration | After Phase 0 |

## 6. License closure

**Method.** A script walked the dependency closure of every package in
`Directory.Packages.props` (as surveyed, including Verify.XunitV3), choosing the net10.0
dependency group (or the nearest compatible one), resolving each dependency at the lowest version
its range allows, and applying central pins. It then read each package's license metadata, and
nuget.org's rendered license file where the package ships a file instead of an SPDX expression.
This approximates NuGet's resolution. The authoritative check is G0.2: after restore,
`dotnet list package --include-transitive` must match this section.

**Result.** 128 packages. All carry MIT or Apache-2.0 expressions except:

| Package | Reached through | License (verified text) | Status |
|---|---|---|---|
| Verify 33.9.4 | Verify.XunitV3 | `OsmfEula.txt`: an Open Source Maintenance Fee agreement. The source is MIT; the NuGet binaries require a fee from users who use the software in revenue-generating activities and have annual gross revenue of US$10,000 or more. Self-compiled binaries are not subject to it | **Owner decision** (§8) |
| Avalonia.Angle.Windows.Natives 2.1.27548.20260419 | Avalonia.Win32 | ANGLE license, BSD-3-Clause | Allowed. **Attribution required** in binary distributions |
| CommandLineParser 2.9.1 | BenchmarkDotNet | MIT (license file) | Allowed; benchmarks only |
| Microsoft.DotNet.PlatformAbstractions 3.1.6 | BenchmarkDotNet | MIT, .NET Foundation (license file) | Allowed; benchmarks only |
| System.Threading.Tasks.Extensions 4.5.2 | Microsoft.Bcl.AsyncInterfaces (benchmarks closure) | License URL pointing to the .NET MIT license | Allowed; benchmarks only |

**Notices.** Shipped binaries include a `THIRD-PARTY-NOTICES.txt` generated from the restored
closure of Veyra.Cli and Veyra.Gui: every package's license text, the ANGLE attribution, the SQLite
public-domain notice, the Inter font license (SIL OFL 1.1), and any icon or monospace font licenses
([GUI §7](06-gui-information-architecture.md#7-design-system)). Generation and review are part of the
release checklist ([acceptance criteria](../roadmap/acceptance-criteria.md)).

## 7. Build and test telemetry

The shipped Veyra product sends no telemetry and makes no network connections except replay
targets the user configures. The **toolchain** does have telemetry, verified on the survey date:

| Source | What it is | Collects (vendor documentation) | Opt-out |
|---|---|---|---|
| .NET SDK CLI | SDK usage telemetry | Command usage data | `DOTNET_CLI_TELEMETRY_OPTOUT=1` |
| Microsoft.Testing.Platform (via xunit.v3 4.x: `Microsoft.Testing.Extensions.Telemetry` 2.5.3 and `Microsoft.ApplicationInsights` 2.23.0, auto-registered through `Microsoft.Testing.Platform.MSBuild`) | Test-run usage telemetry, on by default | Usage data such as hashed executable and framework names, test counts, OS and runtime, a three-octet IP address for geolocation | `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` (or `DOTNET_CLI_TELEMETRY_OPTOUT=1`) |
| Avalonia.BuildServices 12.0.0 (dependency of Avalonia 12.2.2) | Build-time telemetry; deployed applications are unaffected | Hashed project name, target framework, build settings, IDE, OS, CI and container detection, machine-kind estimates, licence tier, a random machine GUID, and whether an AI coding agent ran the build | `AVALONIA_TELEMETRY_OPTOUT=1`. Avalonia states that the variable is honored for builds with no Avalonia licence (Veyra's case) and **ignored when every licence ticket found on the machine is Community or Trial** |

**Policy TEL-1.** CI sets all three variables at workflow level, plus `DOTNET_NOLOGO=1`.
**TEL-2.** The repository ships `eng/dev-env.ps1` and `eng/dev-env.sh` (Phase 0, AG-01) that set
them for a developer shell, and the README documents them. **TEL-3.** A Phase 0 check (part of
G0.4 and G0.5) runs the build and tests in CI with outbound network access restricted to the NuGet
feed and confirms that both succeed. **TEL-4.** Contributors whose machines hold an Avalonia
Community or Trial licence ticket are told that Avalonia's build telemetry cannot be disabled
there (§8, OD-DEP-2).

## 8. Owner decisions

| ID | Decision | Options | Default until decided |
|---|---|---|---|
| OD-DEP-1 | Snapshot testing library | **A.** In-house snapshot helper in Veyra.Tests (about 200–300 lines: `*.verified.*` files, `*.received.*` on mismatch, an accept switch, line-ending normalization). **B.** Verify NuGet binaries under the OSMF agreement (the owner confirms whether the fee applies and pays it if so). **C.** Build Verify from its MIT source into a private feed | **A**. `Verify.XunitV3` is not in `Directory.Packages.props` |
| OD-DEP-2 | Avalonia build telemetry on machines with Community or Trial licence tickets | **A.** Accept it on those machines (CI and most machines opt out). **B.** Require contributors to build without Avalonia licence tickets present | **A**, with TEL-1 to TEL-4 |
| OD-DEP-3 | Assertion library | **A.** AwesomeAssertions. **B.** xunit.v3's built-in `Assert` only | **A** |

## 9. Verification plan

| Gate | Check | Pass condition |
|---|---|---|
| G0.1 | Install .NET SDK 10.0.405 (owner action) | `dotnet --version` reports 10.0.405 under `global.json` |
| G0.2 | `dotnet restore` with lock files and NuGet audit; transitive listing | Restore succeeds; no audit findings at low severity or above; the transitive list matches §6 |
| G0.3 | AOT spike: a throwaway console app referencing System.CommandLine, Spectre.Console, Microsoft.Data.Sqlite (with an FTS5 query), Microsoft.Extensions.Logging and DependencyInjection, Serilog and its satellites, YamlDotNet (parser only), Sep, and `System.Text.Json` source generation, published with `PublishAot` for win-x64, linux-x64, and osx-arm64 | Zero trim and AOT warnings under warnings as errors; the smoke test passes on each runtime identifier |
| G0.4 | GUI spike: a window with the Semi theme, an Ursa control, DataGrid, a Dock layout, AvaloniaEdit with a TextMate grammar, a ScottPlot chart, and compiled bindings; built with TEL-1 variables set | Renders on Windows, Linux, and macOS; the headless test passes |
| G0.5 | Test-stack spike: xunit.v3 on MTP, the in-house snapshot helper, AwesomeAssertions, an Avalonia.Headless session; run with TEL-1 variables set | `dotnet test` passes from the command line and in CI |

Results update this document and the [AOT report](08-native-aot-compatibility.md). An item moves
from *declared* or *unverified* to *verified* only with a recorded build log.

## 10. Adding or upgrading a dependency

1. Open an ADR (or amend the area's ADR) with the criteria in §1 assessed, including the license
   closure (§6) and any network or telemetry behavior (§7).
2. Add the version to `Directory.Packages.props` with a comment stating license, AOT status, and ADR.
3. For CLI-closure packages, re-run the G0.3 AOT publish in CI on all runtime identifiers.
4. Microsoft packages follow the 10.0.x servicing train. Major-version upgrades are planned
   changes with their own ADR.
