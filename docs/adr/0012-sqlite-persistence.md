# ADR-0012: SQLite for the catalog and workbench index

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Export and run layout §9](../specifications/export-and-run-layout.md#9-sqlite-databases), [module M08](../specifications/module-specifications.md#m08-analysis-workbench), [dependency evaluation §3.3](../architecture/07-dependency-evaluation.md#33-persistence) |

## Context

Veyra needs local persistence for two purposes:

- a **catalog** of runs, tags, notes, comparisons, challenge progress, and replay targets;
- a per-run **workbench index** over millions of records, supporting field filters,
  full-text search, time ranges, and pivots by correlation key.

It must work offline, need no server, and run inside the Native AOT CLI.

## Decision

1. Use **SQLite** through **Microsoft.Data.Sqlite 10.0.16** (bundled e_sqlite3 via SQLitePCLRaw
   2.1.14), with handwritten ADO.NET mapping and no ORM.
2. Two kinds of database:
   - `catalog.db` in the data directory;
   - `index/workbench.db` inside each run folder.

   **Run folders are the source of truth.** Run entries in the catalog and the entire workbench
   index can be rebuilt from them. Tags, notes, and progress are backed up by settings export.
3. Workbench search uses an **FTS5** virtual table if gate G0.3 confirms FTS5 in the bundled
   build. Otherwise it uses token tables with B-tree indexes, which give the same results more
   slowly.
4. All SQL is parameterized. Workbench queries compile from an allow-listed field set. User
   text never becomes SQL.
5. Schema versions are tracked in a `schema_version` table. Migrations are forward-only, run at
   startup in Infrastructure, and take a backup copy first.
6. One writer connection per database. The catalog uses WAL mode for concurrent GUI reads
   during jobs.

## Alternatives considered

- **Entity Framework Core.** Too heavy for this use. AOT support depends on precompiled
  queries, and the current 11.x package targets net11.0.
- **LiteDB or other embedded document stores.** Weaker full-text search, and AOT status
  unverified.
- **Flat files only.** Fine for the canonical dataset, but too slow for interactive queries over
  ten million records.
- **DuckDB.** Excellent for analytics, but it adds a large native dependency, and its .NET
  provider's AOT status is unverified. It could be reconsidered for very large runs.

## Consequences

- The CLI ships a native SQLite library beside the executable unless static linking proves
  practical (AOT-OI-5).
- Index builds are a separate, cancellable job. Deleting an index never loses data.

## Verification

- G0.3: an FTS5 query in the AOT binary on each runtime identifier.
- Migration tests from every released schema version; catalog rebuild test (EX-AT-05).
- M08-AT-2 (no SQL from user text) and M08-AT-4 (query latency).
