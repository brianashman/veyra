# ADR-0023: Canonical dataset as the single persisted record stream

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Export and run layout §3](../specifications/export-and-run-layout.md#3-canonical-dataset-vcd1), [ADR-0006](0006-deterministic-generation.md), [ADR-0010](0010-json-source-generation.md) |

## Context

A run is exported in several formats (EVTX XML, Zeek TSV, syslog files, SIEM JSON lines, CSV),
indexed for the workbench, replayed to collectors, compared with other runs, and validated. If
each consumer formatted values independently, or re-ran the simulation, the same field could
differ between formats, and new formats would need a new simulation.

## Decision

1. Every run persists exactly one record stream: the **canonical dataset `vcd/1`**. It contains
   one JSON Lines file per sink, with lines of `{rid, seq, src, t, rec}` in write order.
2. Field values in `rec` are stored in their **native textual rendering** wherever the native
   format is textual (for example `0x1f3c9a2`, `%%1833`, `NtLmSsp `). Exporters change only the
   container (XML, JSON, CSV, text), never the values.
3. Exports, the workbench index, replay, validation, and comparison all read the canonical
   dataset. **Nothing re-simulates.**
4. Provenance and labels are stored in separate files. Canonical lines contain no causal or
   answer data (VCD-5).
5. Integrity: each sink file's SHA-256 covers its uncompressed bytes. The run's canonical digest
   covers the ordered list of sink digests. Gzip at rest is optional and outside the byte-identity
   guarantee.
6. Versioning: readers support every earlier `vcd/` version, and writers write only the current
   one. Format changes require an ADR.

## Alternatives considered

- **Write export formats directly from the engine.** Rejected: values could diverge between
  formats, and adding a format would require re-running simulations.
- **Columnar or binary storage** (Parquet, MessagePack). Smaller and faster, but less
  inspectable, and it adds dependencies to deterministic projects. It could be added later as an
  export format.
- **SQLite as the canonical store.** Rejected: slower sequential writes, files that are harder to
  diff, and the index has different needs. The index remains a derived artifact.

## Consequences

- Disk usage: canonical data plus exports. Mitigated by optional gzip at rest and by exporting
  only the formats a user asks for.
- New export formats can be added and applied to old runs without re-simulation.

## Verification

- EX-AT-02 (identical values across formats), EX-AT-03 (cross-platform digests), and VCD rule
  tests.
- Reader compatibility tests for every released `vcd/` version.
