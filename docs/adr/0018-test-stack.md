# ADR-0018: Test stack

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending); owner decisions OD-DEP-1 and OD-DEP-3 open |
| Related | [Testing and validation](../architecture/09-testing-and-validation.md), [dependency evaluation §3.8, §7, §8](../architecture/07-dependency-evaluation.md#38-testing-and-benchmarks), [`global.json`](../../global.json) |

## Context

Veyra's tests must cover:

- unit, property, invariant, and snapshot tests;
- cross-platform determinism;
- headless GUI tests;
- architecture rules;
- Native AOT smoke tests.

The stack must run with `dotnet test` from the command line and in CI, be license-clean, and
send no telemetry.

## Decision

1. **Framework:** xunit.v3 **4.0.4** on Microsoft.Testing.Platform v2. `global.json` selects MTP
   as the `dotnet test` runner. Veyra.Tests is an executable project. `Microsoft.NET.Test.Sdk` is
   not used.
2. **Assertions:** AwesomeAssertions **9.6.0** (Apache-2.0), pending owner confirmation
   (OD-DEP-3). FluentAssertions 8 is excluded by license.
3. **Snapshots:** an **in-house snapshot helper** in Veyra.Tests. It stores `*.verified.*` files
   next to tests and writes `*.received.*` on mismatch. An explicit accept switch updates
   snapshots, and line endings are normalized as each format specifies. Verify.XunitV3 is not
   used unless the owner chooses it under its binary EULA (OD-DEP-1).
4. **GUI tests:** Avalonia.Headless **12.2.2** through `HeadlessUnitTestSession`.
   Avalonia.Headless.XUnit is not used: it requires `xunit.v3.extensibility.core` below 4.0.0.
5. **Oracles:** NodaTime **3.3.7** as the time-zone oracle (tests only).
6. **Benchmarks:** BenchmarkDotNet **0.15.8** in Veyra.Benchmarks.
7. **Telemetry:** test runs set `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` and
   `DOTNET_CLI_TELEMETRY_OPTOUT=1` (policy TEL-1 to TEL-4).
8. **Test hygiene:** tests never read the wall clock or unseeded randomness. Every generated
   case logs its seed. Tests never execute generated scripts or open generated documents
   (synthetic data policy NC-9).

## Alternatives considered

- **MSTest or NUnit.** Both are capable. xunit.v3 is chosen for its isolation model and its
  first-class MTP support.
- **xunit.v3 on VSTest.** Rejected in favor of MTP, which the .NET 10 SDK selects natively
  through `global.json`. The AOT smoke tests do not depend on the runner: they start the
  published CLI binary as a separate process.
- **Verify.XunitV3.** Technically excellent. Excluded by default for licensing (§3 above).
- **Shouldly.** Last stable release in January 2025.

## Consequences

- The in-house snapshot helper is a small, owned piece of test infrastructure (AG-19).
- Telemetry opt-out depends on environment variables, which CI and the developer scripts set.

## Verification

- Gate G0.5: the stack runs from the command line and in CI with telemetry variables set.
- G0.2 license closure check of the test projects.
