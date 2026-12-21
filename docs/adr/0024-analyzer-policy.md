# ADR-0024: Analyzer policy

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [`Directory.Build.props`](../../Directory.Build.props), [`.editorconfig`](../../.editorconfig), [`eng/analyzers/`](../../eng/analyzers/), [dependency evaluation §3.9](../architecture/07-dependency-evaluation.md#39-analyzers) |

## Context

The brief requires nullable reference types, warnings as errors, static analyzers, and an
EditorConfig. Several agents write code in parallel, so mechanical rules must catch what review
might miss, especially for determinism, Core isolation, AOT safety, and public contracts.

## Decision

1. **Compiler:**
   - `Nullable=enable` and `Features=strict`;
   - `ImplicitUsings=disable`, so IO namespaces never appear silently in IO-free projects;
   - `GenerateDocumentationFile=true` and `Deterministic=true`.
2. **Warnings are errors:** `TreatWarningsAsErrors`, `MSBuildTreatWarningsAsErrors`, and
   `CodeAnalysisTreatWarningsAsErrors`.
3. **.NET analyzers** at a pinned `AnalysisLevel` of `10.0-recommended`, so SDK updates cannot
   silently change the rule set. `EnforceCodeStyleInBuild=true`.
4. **Raised severities** in `.editorconfig`:
   - culture and ordinal rules (CA1304, CA1305, CA1307, CA1309, CA1310, CA1311);
   - source-generated logging (CA1848);
   - no captured synchronization context in libraries (CA2007);
   - documented public APIs (CS1591);
   - unused usings (IDE0005) and naming (IDE1006).
5. **Exemptions** are path-scoped in `.editorconfig`:
   - hosts exempt CA2007 and CS1591;
   - tests and benchmarks exempt CA1707, CA2007, CS1591, CA1515, and CA1812.
6. **Banned APIs** through Microsoft.CodeAnalysis.BannedApiAnalyzers 5.6.0. There are two
   lists: determinism (Core, Content, Exporters) and Core isolation (Core). RS0030 is an error.
7. **Public API tracking** through Microsoft.CodeAnalysis.PublicApiAnalyzers 5.6.0 for the six
   libraries. RS0016 and RS0017 are errors. Changes to `PublicAPI.*.txt` are contract changes.
8. **AOT analyzers** through `IsAotCompatible=true` on CLI-closure libraries.
9. **Suppressions:**
   - every suppression uses `SuppressMessage` or `UnconditionalSuppressMessage` with a
     `Justification`;
   - `#pragma warning disable` is not used in product code;
   - `NoWarn` and `TreatWarningsAsErrors=false` may not appear in project files;
   - suppressing RS0030 in a deterministic project, or any IL2xxx or IL3xxx warning, needs AG-01
     approval, and for AOT warnings, rule A-12 of the AOT report.
10. No further third-party analyzer packages. Meziantou.Analyzer, Roslynator, and
    StyleCop.Analyzers were reviewed and not adopted. They can be added by ADR.

## Alternatives considered

- **`AnalysisLevel=latest`.** Rejected: a new SDK could break the build without a code change.
- **Adding StyleCop or Roslynator.** Rejected for now: heavy overlap with built-in rules and
  noise under warnings as errors.
- **Warnings as warnings in Debug.** Rejected: problems pile up and surface late.

## Consequences

- Strictness slows the first commits slightly and prevents classes of bugs that would be costly
  later (culture-dependent output, nondeterminism, AOT breakage).
- Raising the analysis level is a deliberate, ADR-recorded change.

## Verification

- CI builds every project with these settings.
- An architecture test reads every `.csproj` and fails on `NoWarn`, `TreatWarningsAsErrors`
  overrides, or `AnalysisLevel` overrides.
