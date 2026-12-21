# ADR-0020: CSV with Sep

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Export and run layout §4](../specifications/export-and-run-layout.md#4-export-formats), [content packs §6](../specifications/content-packs.md#6-datasets), [dependency evaluation §3.6](../architecture/07-dependency-evaluation.md#36-csv) |

## Context

Veyra reads tab-separated datasets in content packs and writes CSV exports: `csv-flat` per
source, Event Viewer-style CSV, evidence views, and workbench selections. These run inside the
Native AOT CLI and in deterministic projects (Content, Exporters), and they handle large
volumes.

## Decision

1. Use **Sep 0.19.0** (MIT, no dependencies, declares AOT and trim compatibility) for reading
   TSV datasets in Veyra.Content and writing CSV in Veyra.Exporters.
2. **Dialect** for Veyra-defined CSV:
   - a header row, the field separator, and RFC 4180 quoting: fields containing the separator,
     a double quote, CR, or LF are quoted, with embedded quotes doubled;
   - UTF-8 without BOM and LF line endings (determinism rule D-6).

   Formats that mimic a specific tool's CSV (for example Event Viewer style) define their own
   encoding, BOM, and line endings in their format specification.
3. **Datasets** are TSV with a header row, UTF-8 without BOM, and LF line endings. Values may not
   contain tabs or line breaks, and no quoting is used. Violations are validation errors.
4. Numbers are written with the invariant culture and the format each column specifies. They
   are never culture-formatted.
5. Fallback if Sep fails G0.3: a handwritten CSV writer (Veyra writes far more CSV than it
   reads) and a handwritten TSV reader for the dataset subset.

## Alternatives considered

- **CsvHelper.** Reflection and expression-tree mapping conflict with AOT.
- **Handwritten from the start.** Feasible, but Sep is fast, AOT-declared, and well maintained,
  so writing our own adds risk for no gain.

## Consequences

- One small dependency in two deterministic projects. It is listed in their package policy and
  covered by G0.3.

## Verification

- EX-AT-06: CSV files round-trip through Sep. Golden snapshot tests per CSV format.
- Dataset parsing tests for every rule violation (embedded tabs, CR, BOM).
