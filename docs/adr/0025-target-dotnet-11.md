# ADR-0025: Target .NET 11

| | |
|---|---|
| Status | Accepted |
| Date | 2026-12-23 |
| Deciders | Project owner |
| Related | [`global.json`](../../global.json), [`Directory.Build.props`](../../Directory.Build.props), supersedes [ADR-0002](0002-target-dotnet-10-lts.md) |

## Context

Veyra Labs, which builds Veyra's libraries into its own program, already targets `net11.0`.
ADR-0002 kept Veyra on .NET 10 because the brief asked for a long-term support release. The owner now
prefers the newer runtime and compiler for the next version.

## Decision

1. All projects target `net11.0`.
2. `global.json` pins SDK `11.0.100` with `rollForward: latestFeature` and `allowPrerelease: false`.
3. Microsoft packages that ship with .NET follow the 11.0.x servicing train.
4. `AnalysisLevel` stays pinned at `10.0-recommended`, so this move does not change the rule set.

## Alternatives considered

- **Stay on .NET 10 LTS.** Longer support, but two runtime versions across one product.
- **Target both.** No consumer needs it, and it doubles the verification matrix.

## Consequences

- .NET 11 is a Standard Term Support release, supported for a shorter time than .NET 10. Plan to move
  to .NET 12 LTS when it ships.
- Builds need a .NET 11 SDK.
