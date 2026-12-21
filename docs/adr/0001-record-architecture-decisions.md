# ADR-0001: Record architecture decisions

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Agent ownership](../architecture/10-agent-ownership.md), [dependency evaluation](../architecture/07-dependency-evaluation.md) |

## Context

Veyra is designed by one team and implemented by several independent agents. Decisions that
shape contracts, dependencies, determinism, safety, or formats must be visible, reasoned, and
stable. Otherwise implementers reinvent or contradict them. The brief requires dependency
decisions to be recorded as ADRs.

## Decision

1. Decisions are recorded as Markdown files in `docs/adr/`, named `NNNN-kebab-case-title.md`
   with a four-digit sequence number, using the template in the [index](README.md).
2. Each ADR states its context, the decision, the alternatives considered, the consequences
   (including negative ones), and how compliance is **verified**.
3. Status lifecycle: `Proposed` → `Accepted` or `Rejected`. An accepted ADR can later become
   `Superseded by ADR-NNNN` or `Deprecated`.
4. Accepted ADRs are not rewritten. A changed decision is a new ADR that supersedes the old
   one. Only the status line, a "Superseded by" link, and clearly marked errata may change.
5. An ADR is **required** for:
   - adding, removing, or major-upgrading a NuGet package;
   - changing the determinism contract, `GeneratorEpoch` rules, or the canonical dataset format;
   - changing layering or project references;
   - changing the synthetic data policy or any safety rule;
   - changing a versioned external contract (`veyra/v1` content API, `vcd/1`, `veyra.cli/1`);
   - accepting a Native AOT exception.
6. The project owner approves ADRs. AG-01 maintains the index. Contract changes that do not need
   an ADR follow the [contract change process](../architecture/10-agent-ownership.md#5-contract-change-process).

## Alternatives considered

- **Decisions only inside design documents.** Rejected: documents evolve, and the reasoning
  behind a choice gets lost when the text is edited.
- **Issue-tracker discussions.** Rejected as the record of truth: they are not versioned with
  the code and are hard to audit.

## Consequences

- Every dependency in `Directory.Packages.props` points to an ADR, and the ADR points to evidence.
- Reviewers can reject pull requests that contradict an accepted ADR without debating it again.
- Writing ADRs adds a small cost to significant changes. That cost is intended.

## Verification

- A documentation check in CI verifies that each file in `docs/adr/` is listed in the index and
  that every `ADR-NNNN` reference in `Directory.*.props` and `docs/` resolves to an existing file.
- Pull requests that add a `PackageVersion` without an ADR reference fail review (AG-01).
