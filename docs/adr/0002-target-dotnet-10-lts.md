# ADR-0002: Target .NET 10 LTS

| | |
|---|---|
| Status | Superseded by [ADR-0025](0025-target-dotnet-11.md) |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [`global.json`](../../global.json), [`Directory.Build.props`](../../Directory.Build.props), [dependency evaluation §9](../architecture/07-dependency-evaluation.md#9-verification-plan) |

## Context

The brief requires the latest stable .NET LTS release. On 2026-12-21:

- .NET 10 is the current LTS release, supported until 2028-11-14. Its latest runtime is 10.0.16
  and the latest SDK in the 10.0.4xx feature band is 10.0.405.
- .NET 11 is a Standard Term Support release, so it does not meet the requirement.
- The development machine has SDKs 9.0.124, 9.0.321, 10.0.100-rc.1 (a prerelease), and 11.0.101.
  **No stable .NET 10 SDK is installed.**

## Decision

1. All projects target `net10.0` (`TargetFramework` in `Directory.Build.props`). The C# language
   version is the SDK default for `net10.0` and is not overridden.
2. `global.json` pins SDK **10.0.405** with `rollForward: latestFeature` and
   `allowPrerelease: false`, so builds use a stable 10.0 SDK at or above 10.0.405 and never an
   11.x or prerelease SDK.
3. `global.json` selects Microsoft.Testing.Platform as the `dotnet test` runner
   ([ADR-0018](0018-test-stack.md)).
4. Microsoft packages that ship with .NET (Microsoft.Extensions.*, Microsoft.Data.Sqlite,
   System.CommandLine 2.0.x) follow the 10.0.x servicing train.
5. Moving to the next LTS release is a new ADR.

## Alternatives considered

- **.NET 11 (STS).** Newer, but the brief requires LTS.
- **Multi-targeting** (for example net10.0 and net11.0). No consumer needs it, and it doubles
  the AOT and determinism verification matrix.
- **Unpinned SDK.** Rejected: SDK changes can alter analyzer results and build output, which
  matters under warnings as errors and the determinism contract.

## Consequences

- The owner must install SDK 10.0.405 or a later 10.0 feature band before any build (gate G0.1).
  With only the installed SDKs, `dotnet build` would fail the `global.json` check, which is the
  intended behavior.
- Servicing updates are routine: bump the patch versions in `Directory.Packages.props` and the
  SDK in `global.json` together.

## Verification

- G0.1: `dotnet --version` in the repository root reports 10.0.405 or a later 10.0 SDK.
- CI installs the SDK from `global.json` and fails if it cannot.
