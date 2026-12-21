# Export Formats and Run Layout

| | |
|---|---|
| Status | Proposed |
| Owners | AG-11 Exporters (formats, canonical dataset, bundles), AG-12 Application (run lifecycle, manifest), AG-13 Infrastructure (stores, catalog, index) |
| Decisions | [ADR-0012](../adr/0012-sqlite-persistence.md), [ADR-0020](../adr/0020-csv-with-sep.md), [ADR-0023](../adr/0023-canonical-dataset.md) |
| Related | [Telemetry sources](telemetry-sources.md), [event correlation](event-correlation.md), [module specifications M05](module-specifications.md#m05-export-system) |

---

## 1. Data directory

| Path (under the data directory) | Contents | Source of truth? |
|---|---|---|
| `settings.json` | User settings (`veyra.settings/1`) | Yes |
| `runs/` | One folder per run (§2) | **Yes** |
| `content/` | User-installed content packs | Yes |
| `catalog.db` | SQLite run catalog, tags, notes, challenge progress, saved replay targets | Index plus user data (tags, notes, progress) |
| `logs/` | Veyra's own operational logs, rolling | No |
| `cache/` | Rebuildable caches, such as compiled content | No |

The file system is the source of truth for runs. `catalog.db` can be rebuilt by scanning
`runs/*/run.json` (`veyra runs reindex`). User annotations such as tags, notes, and challenge
progress live only in the catalog, and the catalog backup is part of `veyra settings export`.

## 2. Run directory

Run folder name: `<yyyyMMdd-HHmm>-<blueprint>-<scenario or "baseline">-<short id>`, using the
creation time in the user's local time. Example:
`20261221-1432-small-business-rdp-password-spray-7f3a9c`.

```
<run>/
├── run.json                         # run manifest (§7)
├── spec.json                        # normalized run specification (§8)
├── content.lock.json                # exact packs and digests (content packs §4.4)
├── SYNTHETIC-DATA-NOTICE.txt
├── world/                           # instructor only
│   ├── world.json                   # world snapshot at warm-up start
│   ├── history.jsonl                # pre-T0 world changes
│   └── changes.jsonl                # world changes during the run
├── telemetry/
│   └── canonical/
│       ├── manifest.json            # sinks, counts, time ranges, digests
│       ├── sinks/<sink-file>.vcd.jsonl
│       └── provenance/              # instructor only
│           ├── actions.jsonl
│           ├── observations.jsonl
│           └── records.jsonl
├── exports/<profile>/<format>/...   # §4
├── evidence/<hostname>/...          # §5
├── learner/                         # briefing.md, questions.json
├── instructor/                      # answer-key.json, timeline.md, misconfigurations.json
├── validation/                      # schema.json, correlation.json, pivots.json, scenario.json, realism.json, safety.json
├── index/workbench.db               # optional SQLite index (rebuildable)
└── logs/run.log                     # operational log of this run
```

Sink file names are derived from sink names with path-unsafe characters replaced, plus the
sink ID to guarantee uniqueness: `HV-RDS-01_Security.sink-00057.vcd.jsonl`.

## 3. Canonical dataset (`vcd/1`)

The canonical dataset is the single persisted record stream of a run
([ADR-0023](../adr/0023-canonical-dataset.md)). Every export, the replay module, and the
workbench index read it. Nothing re-simulates.

### 3.1 Record lines

One JSON object per line, per sink, in write order:

```json
{"rid":"r-000039-00000a41f2","seq":672242,"src":"windows.security","t":"2026-03-03T14:52:07.4419027Z","rec":{"provider":{"name":"Microsoft-Windows-Security-Auditing","guid":"54849625-5478-4994-a5ba-3e3b0328c30d"},"eventId":4624,"version":2,"level":0,"task":12544,"opcode":0,"keywords":"0x8020000000000000","activityId":"0A4C6B2E-A97D-0002-3B6E-4C0A7DA9DC01","eventRecordId":4823117,"execution":{"processId":712,"threadId":5148},"channel":"Security","computer":"HV-RDS-01.corp.harborview.internal","userId":null,"data":[["SubjectUserSid","S-1-0-0"],["SubjectUserName","-"],["SubjectDomainName","-"],["SubjectLogonId","0x0"],["TargetUserSid","S-1-5-21-3218734502-1950394712-2849911187-1187"],["TargetUserName","maria.lopez"],["TargetDomainName","HARBORVIEW"],["TargetLogonId","0x1f3c9a2"],["LogonType","3"],["LogonProcessName","NtLmSsp "],["AuthenticationPackageName","NTLM"],["WorkstationName","-"],["LogonGuid","{00000000-0000-0000-0000-000000000000}"],["TransmittedServices","-"],["LmPackageName","NTLM V2"],["KeyLength","128"],["ProcessId","0x0"],["ProcessName","-"],["IpAddress","198.51.100.23"],["IpPort","0"],["ImpersonationLevel","%%1833"],["RestrictedAdminMode","-"],["TargetOutboundUserName","-"],["TargetOutboundDomainName","-"],["VirtualAccount","%%1843"],["TargetLinkedLogonId","0x0"],["ElevatedToken","%%1843"]]}}
```

| Field | Meaning |
|---|---|
| `rid` | `RecordId` ([event correlation §3.1](event-correlation.md#31-veyra-run-scoped-identifiers)) |
| `seq` | Sink sequence (0-based, including warm-up records that were counted but not written) |
| `src` | Source ID |
| `t` | Recorded timestamp in the source's precision, as UTC ISO 8601. It is used for merged ordering only. Exporters render the native timestamp from `rec` |
| `rec` | Family-specific canonical record. **Field values are stored in their native textual rendering** wherever the native format is textual. Exporters change containers (XML, JSON, CSV, text), never values. That guarantees ID-2 (identical values across formats) |

### 3.2 Rules

| Rule | Statement |
|---|---|
| VCD-1 | UTF-8 without BOM, LF line endings, no trailing whitespace, keys in the documented order |
| VCD-2 | Numbers are integers only. Values that are not integers are strings in native form |
| VCD-3 | Each sink file's SHA-256 is computed over its uncompressed bytes and stored in `manifest.json`. The canonical digest of a run is SHA-256 over the ordered list of `(sink file name, sink digest)` |
| VCD-4 | Optional gzip compression at rest (`.vcd.jsonl.gz`). Digests remain over the uncompressed content ([simulation engine §10, D-7](../architecture/04-simulation-engine.md#10-determinism-contract)) |
| VCD-5 | Provenance lives in separate files. Canonical record lines contain no labels or causal data |
| VCD-6 | Readers support every earlier `vcd/` version. Writers write only the current one |

### 3.3 Merged order

Exports and views that merge sinks order records by `(t, sink ordinal, seq)`. The order is
total and deterministic.

## 4. Export formats

### 4.1 Profiles

| Profile | Contents | Audience |
|---|---|---|
| `native` (default) | Native formats per source (§4.2). No Veyra fields | Learners, SIEM import, tool practice |
| `siem-jsonl` | One JSON-lines file per source family in an ECS-aligned shape (`@timestamp`, `event.code`, `host.name`, `winlog.*` for Windows sources, `source.ip`, …) | SIEM labs |
| `enriched` | `native` or `siem-jsonl` plus `veyra.record_id` and `veyra.sink` fields, for referencing answer keys. **Never labels** | Instructor-led labs |
| `instructor` | The canonical dataset, provenance, and labels | Instructors and developers |

### 4.2 Formats

| Format ID | Sources | Layout | Phase |
|---|---|---|---|
| `evtx-xml` | Windows channels | One file per host and channel: `<host>/<Channel>.xml` with an `<Events>` root wrapping `<Event>` elements | 1 |
| `winlog-jsonl` | Windows channels | JSON lines, ECS-aligned `winlog` shape | 1 |
| `csv-flat` | All | One CSV per source with a documented column set, written with Sep ([ADR-0020](../adr/0020-csv-with-sep.md)) | 1 |
| `syslog-file` | Syslog-based sources (`linux.auth`, `firewall.pfsense`, `firewall.netfilter`) | Native files per host, with realistic rotation names (`auth.log`, `auth.log.1`, `auth.log.2.gz`) when the window spans rotations | 1 (pfSense), 2 (Linux) |
| `zeek-tsv`, `zeek-json` | Zeek | `<sensor>/<log>.log`, hourly rotation names in the Zeek archive style when requested | 1 |
| `squid-native` | Squid | `access.log` | 2 |
| `w3c` | IIS | `W3SVC<id>/u_exYYMMDD.log` | 2 |
| `combined` | Apache, nginx | `access.log` with rotations | 2 |
| `ecs-jsonl` | `endpoint.ecs` (native), any source on request | JSON lines | 2 |
| `evtx-rendered-csv` | Windows | Event Viewer-style CSV with rendered en-US messages from manifest message tables | 2 |
| `evtx` | Windows | Binary EVTX files written by Veyra's own writer, after the XML and JSON forms are validated and parser conformance (E5) passes | 3 |
| `cloudtrail` | CloudTrail | AWS delivery tree with gzip JSON files | 4 |
| `graph-json`, `okta-json` | Entra, Okta | API-style paged JSON | 4 |
| `vcd-jsonl` | All | Canonical dataset copy (instructor) | 1 |

## 5. Evidence

Evidence is collected at acquisition time per host according to a **collection profile**
(`triage` or `full`). Paths mirror the host file system:

```
evidence/
└── HV-RDS-01/
    ├── _collection.json                     # profile, acquisition time (host clock and UTC), collected items, digests
    ├── C/Windows/System32/Tasks/...         # scheduled task XML files (Phase 3)
    ├── C/Users/maria.lopez/AppData/Roaming/Microsoft/Windows/PowerShell/PSReadLine/ConsoleHost_history.txt
    ├── _filesystem/bodyfile.txt             # file-system metadata in The Sleuth Kit body-file format
    ├── _registry/HKLM-SOFTWARE-Run.reg      # registry exports in regedit text format
    └── _eventlogs/Security.xml              # host-local copies of logs, honoring retention and wrap
```

| Evidence | Format | Phase |
|---|---|---|
| File-system metadata | TSK body file (`MD5\|name\|inode\|mode\|UID\|GID\|size\|atime\|mtime\|ctime\|crtime`) and CSV | 3 |
| Directory objects | LDIF (RFC 2849) | 3 |
| Registry keys | `Windows Registry Editor Version 5.00` text | 3 |
| Scheduled tasks | Task XML | 3 |
| Shell histories | Native files (PSReadLine, `.bash_history`) | 3 |
| Email | RFC 5322 `.eml` and mbox | 3 |
| Documents | Text, Markdown, HTML. Office formats later, subject to a dependency decision | 3 |
| Browser history | CSV and JSON views. Native SQLite databases later | 3+ |
| Host-local logs | Same as telemetry formats, truncated by retention and wrap settings | 3 |

Documents and other file contents are rendered **lazily**: only collected files get content.
Everything else exists as metadata in the timeline.

## 6. Bundles

| Bundle | Contents | Excludes |
|---|---|---|
| Learner (`<run>-learner.zip`) | Notice, briefing, questions, `exports/native` (or chosen profile without `instructor`), evidence | `world/`, provenance, `instructor/`, labels, answer keys, `spec.json` |
| Instructor (`<run>-instructor.zip`) | Everything in the run folder except `index/` and `logs/` | — |

ZIP files are written deterministically: entries sorted by ordinal path, fixed timestamps
(the run window start, in DOS time), and a fixed compression level. The bundle manifest
records the uncompressed digest of every entry.

## 7. Run manifest (`run.json`)

```json
{
  "format": "veyra.run/1",
  "runId": "01KQ7F3A9C0V5W2Y8T6R4M1N3B",
  "name": "Spray drill, week 1",
  "status": "Completed",
  "createdAt": "2026-12-21T14:32:05.118Z",
  "completedAt": "2026-12-21T14:33:41.902Z",
  "veyraVersion": "0.1.0",
  "generatorEpoch": 1,
  "digests": {
    "spec": "sha256:5f0c2e6b1a9d4f7e3c8b2a6d0e4f8a1c7b3e9d5f2a6c0b4e8d1f7a3c9e5b2d6f",
    "contentLock": "sha256:9a1e5c3b7d2f6a0e4c8b1d5f9a3e7c2b6d0f4a8e1c5b9d3f7a2e6c0b4d8f1a5e",
    "canonical": "sha256:2c7e1a5f9b3d6e0a4c8f2b6d1e5a9c3f7b0d4e8a2c6f1b5d9e3a7c0f4b8e2d6a"
  },
  "determinismKey": "sha256:c4b8e2d6a0f3c7b1e5d9a2f6c0b4e8d1a5f9c3e7b2d6a0f4c8e1b5d9a3f7c2e6",
  "statistics": {
    "simulatedDays": 7,
    "warmUpDays": 3,
    "people": 24,
    "hosts": 31,
    "actions": 1874412,
    "records": { "windows.security": 642118, "windows.sysmon": 391540, "windows.terminalservices": 1288, "windows.system": 2210, "dns.zeek": 210774, "firewall.pfsense": 48119 },
    "elapsedSeconds": 96.8
  },
  "validation": { "errors": 0, "warnings": 2, "notObservable": 0 },
  "outputs": ["exports/native/evtx-xml", "exports/native/zeek-tsv", "exports/native/syslog-file"],
  "learnerSafe": true
}
```

`determinismKey` is `SHA-256(generatorEpoch ‖ content lock digest ‖ spec digest)`. Two runs
with the same key must have the same canonical digest. CI checks this across operating
systems ([testing](../architecture/09-testing-and-validation.md)). The `runId` (a ULID),
names, and wall-clock times are metadata and never influence generated artifacts.

## 8. Run specification (`spec.json`)

```json
{
  "format": "veyra.spec/1",
  "seed": 3141592653,
  "blueprint": { "id": "veyra.core/small-business", "parameters": { "employees": 24, "locale": "en-US", "headquartersTimeZone": "America/Chicago" } },
  "scenarios": [ { "id": "veyra.core/rdp-password-spray", "parameters": { "nights": 2, "roundsPerNight": 4 } } ],
  "window": { "start": "2026-03-02T00:00:00-06:00", "days": 7, "warmUpDays": 3, "acquisition": "end" },
  "sensorPosture": "veyra.core/baseline-recommended",
  "noise": "realistic",
  "exports": [ { "profile": "native", "formats": ["evtx-xml", "zeek-tsv", "syslog-file"] } ],
  "evidence": { "collection": "none" },
  "options": { "allowProjectedVersions": false, "buildWorkbenchIndex": true }
}
```

The specification is normalized before hashing: defaults filled in, keys sorted, and
numbers canonical. Normalization is part of `GeneratorEpoch` semantics.

## 9. SQLite databases

| Database | Tables (main) | Rebuildable |
|---|---|---|
| `catalog.db` | `runs`, `run_tags`, `run_notes`, `comparisons`, `challenge_attempts`, `challenge_answers`, `replay_targets`, `schema_version` | Runs: yes, from `run.json`. Tags, notes, and progress: no (backed up by settings export) |
| `index/workbench.db` | `records` (rid, sink, source, host, time ticks, event code, extracted fields), `fields` (rid, name, value) for allow-listed fields, `keys` (kind, scope, value, rid), FTS5 virtual table over searchable text | Yes, from the canonical dataset |

Migrations are forward-only and run in Infrastructure at startup with a backup copy.
FTS5 availability in the bundled SQLite build is verified in the Phase 0 spike
([AOT report](../architecture/08-native-aot-compatibility.md)).

## 10. Contracts

```csharp
namespace Veyra.Exporters;

/// <summary>An export format that serializes canonical records.</summary>
public interface IExportFormat
{
    /// <summary>Format identifier, for example "evtx-xml".</summary>
    string Id { get; }

    /// <summary>Source families this format can write.</summary>
    ImmutableArray<SourceFamily> Families { get; }

    /// <summary>Creates a writer for one output partition (for example one host and channel).</summary>
    IExportWriter CreateWriter(ExportPartition partition, IOutputStore output, ExportOptions options);
}

/// <summary>Writes records of one partition in order. Single-threaded per instance.</summary>
public interface IExportWriter : IAsyncDisposable
{
    /// <summary>Writes one canonical record.</summary>
    ValueTask WriteAsync(CanonicalRecord record, CancellationToken cancellationToken);

    /// <summary>Flushes and finalizes the partition (trailers, rotation markers).</summary>
    ValueTask CompleteAsync(CancellationToken cancellationToken);
}

/// <summary>Port for creating output files. Implemented in Infrastructure.</summary>
public interface IOutputStore
{
    /// <summary>Creates a new file at a path relative to the output root. Fails if it exists.</summary>
    Stream Create(string relativePath);
}

/// <summary>Reads and writes the canonical dataset.</summary>
public interface ICanonicalDatasetWriter : IAsyncDisposable
{
    /// <summary>Appends one sequenced record to its sink file.</summary>
    ValueTask WriteAsync(SequencedRecord record, CancellationToken cancellationToken);

    /// <summary>Writes the manifest with per-sink digests.</summary>
    ValueTask<CanonicalManifest> CompleteAsync(CancellationToken cancellationToken);
}
```

## 11. Acceptance tests

| ID | Test |
|---|---|
| EX-AT-01 | Golden snapshot tests per format and source family ([testing §4.4](../architecture/09-testing-and-validation.md#44-snapshot-and-golden-tests)) |
| EX-AT-02 | Values identical across formats: for each golden record, every format's parsed values equal the canonical values |
| EX-AT-03 | Canonical digests are identical on Windows, Linux, and macOS for the same determinism key |
| EX-AT-04 | Learner bundle scanner finds no instructor files, labels, or `veyra.*` fields (unless the `enriched` profile was chosen explicitly) |
| EX-AT-05 | Catalog rebuild from run folders restores every run entry |
| EX-AT-06 | `evtx-xml` files are well-formed XML. Zeek TSV headers and field counts match `#fields`. CSV files round-trip through Sep |
| EX-AT-07 | Streaming: exporting a 30-day, 1,000-employee run stays within the memory target ([architecture §9.8](../architecture/01-architecture-overview.md#98-performance-and-memory-targets)) |
