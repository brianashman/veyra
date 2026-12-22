# Content Pack Specification

| | |
|---|---|
| Status | Proposed |
| Deliverable | 7. Content-pack specification |
| Owners | AG-09 Content System (format, loader, validation, compiler, schemas), AG-10 Content Authoring (built-in `veyra.core` pack) |
| Code home | `Veyra.Content` (DTOs, YAML profile, validation, safety lint, compiler, embedded built-in pack), ports implemented in `Veyra.Infrastructure` |
| Decisions | [ADR-0011](../adr/0011-yaml-authoring-profile.md), [ADR-0019](../adr/0019-reject-bogus-curated-datasets.md), [ADR-0021](../adr/0021-data-only-content-packs.md), [ADR-0022](../adr/0022-synthetic-data-policy.md) |

---

## 1. Principles

1. **Data only.** Packs contain YAML, JSON, TSV/CSV datasets, text templates, and inert
   assets. They never contain code, scripts that Veyra runs, binaries, or expressions with
   side effects ([ADR-0021](../adr/0021-data-only-content-packs.md)).
2. **Untrusted input.** Packs from users or third parties are parsed with strict limits and
   validated before use ([architecture §9.7](../architecture/01-architecture-overview.md#97-security-of-the-tool-itself)).
3. **Deterministic.** A pack's bytes fully determine its effect. A run locks exact pack
   versions and digests.
4. **Provenance.** Every dataset declares where its data came from and under what license.
5. **Realism through variety.** Content must meet measurable anti-repetition requirements
   (§8). Placeholder content fails validation.

## 2. Layout

A pack is a folder or a `.veyrapack` file (a ZIP archive of the same folder, with no
compression-specific semantics):

```
veyra.core/
├── pack.yaml                       # kind: ContentPack (manifest)
├── blueprints/                     # kind: EnvironmentBlueprint
├── behaviors/                      # kind: BehaviorProfile
├── platform/                       # kind: PlatformProfile (process lineage, baseline services, clock and network defaults)
├── sensors/                        # kind: SensorProfile, SensorPosture
├── catalogs/                       # kind: Catalog, TimeZoneCatalog, HolidayCalendar, MisconfigurationCatalog, AttackCatalog
├── datasets/                       # *.tsv + *.dataset.yaml (kind: Dataset)
├── templates/                      # kind: TemplateSet, Grammar + template text files
├── scenarios/<name>/               # kind: Scenario, QuestionSet, AnswerKey + assets/
└── LICENSES/                       # license texts for content and attributed datasets
```

File names are lower-case ASCII with `-`, `.`, and `/` only. Text files are UTF-8 without
BOM and use LF line endings. A CR byte in any text file is a validation error (VY1405),
because pack digests are byte-based
([simulation engine §10, D-9](../architecture/04-simulation-engine.md#10-determinism-contract)).

## 3. Manifest

```yaml
apiVersion: veyra/v1
kind: ContentPack
metadata:
  id: veyra.core
  version: 0.1.0
  title: Veyra core content
  description: Built-in blueprints, behaviors, catalogs, datasets, templates, and scenarios.
  authors: [Veyra content team]
  license: MIT                       # content license, decided by the repository owner on 2026-12-21
spec:
  requires:
    apiVersion: veyra/v1
    veyra: ">=0.1.0 <0.2.0"
  dependencies: []                    # for example { id: acme.healthcare-pack, version: "^1.2.0" }
  overrides: []                       # explicit list of content IDs from dependencies that this pack replaces
  attributions:
    - subject: MITRE ATT&CK technique catalog
      notice: "© The MITRE Corporation. Reproduced and distributed with the permission of The MITRE Corporation."   # exact wording per the ATT&CK terms of use
      license: LICENSES/attack-terms-of-use.txt
  locales: [en-US]
```

Rules: `metadata.id` matches `^[a-z0-9]+(\.[a-z0-9-]+)+$`. Pack IDs starting with `veyra.` are
reserved for built-in packs. `version` is SemVer. Dependency ranges use npm-style
comparators. A pack may override another pack's content ID only if it lists that ID in
`overrides`. Silent shadowing is error VY1410.

## 4. Resolution, identity, and locking

### 4.1 Discovery order

1. Built-in packs embedded in Veyra.Content.
2. User packs in `<data dir>/content/`.
3. Packs passed with `--content <path>` for one command.

Two packs with the same ID and version but different digests are error VY1411.
Version selection picks the highest version that satisfies all ranges. Ties are impossible
because IDs and versions are unique after the check above.

### 4.2 Content identity

Every content item has an ID `<pack id>/<name>`, for example
`veyra.core/office-worker-hybrid`. References use full IDs. Within a pack, the short form
`./<name>` is allowed. IDs are case-sensitive and ASCII.

### 4.3 Pack digest

```
fileHash(f)  = SHA-256(file bytes)
entry(f)     = UTF-8(relative path with '/') ‖ 0x00 ‖ fileHash(f)
packDigest   = SHA-256( concat of entry(f) for all files, sorted by ordinal path )
```

The digest is identical for a folder and its `.veyrapack` archive. Archive metadata
(timestamps, compression method, entry order) never affects it.

### 4.4 Content lock

Every run writes `content.lock.json`:

```json
{
  "format": "veyra.content-lock/1",
  "apiVersion": "veyra/v1",
  "packs": [
    {
      "id": "veyra.core",
      "version": "0.1.0",
      "digest": "sha256:0d6f3b0c2a7e4b51c8f9d2e6a1b7c3f05e9d8a4b2c6e1f7a3d5b9c0e2f4a6b8d",
      "source": "builtin"
    }
  ],
  "items": {
    "blueprint": "veyra.core/small-business",
    "scenarios": ["veyra.core/rdp-password-spray"],
    "sensorPosture": "veyra.core/baseline-recommended"
  }
}
```

`veyra run replay-spec <run>` (and the GUI's "Generate again") re-resolves exactly the
locked packs. A missing pack or a digest mismatch blocks regeneration with VY1412. It never
falls back silently.

## 5. Content kinds

| Kind | Purpose | Compiled into (Core) | Owner |
|---|---|---|---|
| `ContentPack` | Manifest (§3) | `ContentPackInfo` | AG-09 |
| `EnvironmentBlueprint` | Organization archetype: size bands, structure, sites, naming eras, required services, host mix, software sets, data taxonomy, misconfiguration probabilities, default sensor posture | `EnvironmentBlueprint` | AG-03, AG-10 |
| `BehaviorProfile` | Statistical behavior of a role ([simulation engine §5.2](../architecture/04-simulation-engine.md#52-behavior-profiles-and-behavior-code)) | `BehaviorProfile` | AG-04, AG-10 |
| `PlatformProfile` | Per-OS facts: baseline processes and services, process lineage rules, clock sync defaults, ephemeral port ranges, audit defaults | `PlatformProfile` | AG-05, AG-06, AG-07 |
| `SensorProfile` | One sensor's configuration: audit policy, Sysmon include and exclude rules, logging levels, field options, forwarding delays | `SensorProfile` | AG-05..07 |
| `SensorPosture` | Which sensor profiles are deployed on which host roles and network positions | `SensorPosture` | AG-05..07, AG-10 |
| `Catalog` | Typed catalogs with temporal validity: OS builds, software and versions, browsers and user agents, internet destinations, package versions (§7) | Typed catalog per `spec.type` | AG-10 |
| `TimeZoneCatalog` | Zones with IANA ID, Windows ID, and dated POSIX rules | `TimeZoneRules` | AG-02 |
| `HolidayCalendar` | Holiday rules per country or region | `BusinessCalendar` inputs | AG-10 |
| `MisconfigurationCatalog` | Misconfiguration kinds with descriptions, severity, evidence locations, and remediation text | `MisconfigurationKind` | AG-03, AG-10 |
| `AttackCatalog` | ATT&CK technique IDs, names, tactics, and status per release | `AttackCatalog` | AG-08 |
| `Dataset` | Tabular weighted data with provenance (§6) | `WeightedTable<T>` | AG-10 |
| `TemplateSet` | Text templates for documents, email, tickets, chat, scripts, configuration files, and code (§9) | `TemplateSet` | AG-18, AG-10 |
| `Grammar` | Weighted context-free grammars for varied text (§9) | `Grammar` | AG-18, AG-10 |
| `ActivityProfile` | Parameter presets for activities, for example adversary client fingerprints such as `rdp-spray-tool-a` | `ActivityProfile` | AG-08 |
| `Scenario`, `QuestionSet`, `AnswerKey` | [Scenario DSL](scenario-dsl.md) | `ScenarioDefinition`, `QuestionSet`, `AnswerKeyTemplate` | AG-08, AG-10 |

Every kind has a JSON Schema exported by `veyra content schema export`, a DTO in
Veyra.Content with a source-generated JSON context, and a compiler into an immutable Core
type. Core types never depend on DTOs.

### 5.1 Example: blueprint excerpt

```yaml
apiVersion: veyra/v1
kind: EnvironmentBlueprint
metadata:
  id: veyra.core/small-business
  title: Small professional-services business
spec:
  industry: professional-services
  size: { employees: { default: 24, min: 8, max: 60 } }
  sites:
    - { role: headquarters, timeZoneFrom: organizationLocale }
  identity:
    activeDirectory: { probability: 0.85, functionalLevel: { catalog: ad-functional-levels, recency: 0.7 } }
    cloud: { microsoft365: { probability: 0.8, synchronization: entra-connect } }
  namingEras:
    - { until: { yearsBeforeT0: 6 }, hosts: "DESKTOP-{random7}", users: "{first1}{last}" }
    - { from: { yearsBeforeT0: 6 }, hosts: "{org3}-WS-{seq4}", users: "{first}.{last}" }
  hosts:
    workstations: { perEmployee: 1.0, laptopShare: 0.55 }
    servers:
      - { roles: [DomainController, FileServer, RemoteDesktopHost], count: 1, os: { catalog: windows-server, recency: 0.5 } }
  software:
    sets: [office-productivity, accounting-small-business, pdf-tools, remote-support]
  data:
    shares: [{ name: Shared, taxonomy: small-business-shared }, { name: Finance, taxonomy: finance-small, access: finance }]
  misconfigurations:
    - { kind: host.shared-local-admin-password, probability: 0.6 }
    - { kind: identity.stale-account-not-disabled, probability: 0.5 }
    - { kind: net.rdp-exposed-to-internet, probability: 0.15 }
  sensorPosture: { default: veyra.core/windows-default }
```

## 6. Datasets

Datasets are tables with weights and provenance. Generators never invent names, titles, or
vocabulary from code or third-party fake-data libraries
([ADR-0019](../adr/0019-reject-bogus-curated-datasets.md)).

### 6.1 Format

```
datasets/
├── given-names.en-US.tsv
├── given-names.en-US.dataset.yaml
├── surnames.en-US.tsv
└── surnames.en-US.dataset.yaml
```

```yaml
apiVersion: veyra/v1
kind: Dataset
metadata:
  id: veyra.core/given-names.en-US
spec:
  file: given-names.en-US.tsv
  columns:
    - { name: value, type: string }
    - { name: weight, type: double }
    - { name: sex, type: enum, values: [F, M, U] }
    - { name: birthDecadeFrom, type: int, optional: true }
    - { name: birthDecadeTo, type: int, optional: true }
  weightColumn: weight
  provenance:
    source: Aggregated public-domain government name-frequency statistics
    license: Public domain (government work)
    retrieved: 2026-11-30
    transformation: Aggregated by decade; names below a minimum frequency removed; normalized weights
    reviewer: AG-10
  limits: { rows: { max: 200000 } }
```

The provenance values above illustrate the required fields. The actual source, license, and
retrieval date are recorded when the dataset is curated.

### 6.2 Rules

| Rule | Statement |
|---|---|
| DS-1 | Every dataset declares `source`, `license`, `retrieved`, and `transformation`. Missing provenance is error VY1420 |
| DS-2 | Licenses must permit redistribution inside Veyra. Unknown or non-redistributable licenses are rejected in review |
| DS-3 | No personal data about identifiable private individuals. Aggregate name-frequency lists are allowed. Generated people never combine a name with real-world identifying details (real employer, address, phone, account) |
| DS-4 | No real organization names except **platform-intrinsic** references allowed by the [synthetic data policy §4](synthetic-data-policy.md#4-real-world-references) |
| DS-5 | Sampling uses alias tables built in file order. Rows are never re-sorted by hash or culture |
| DS-6 | Weights are finite, non-negative, and not all zero |
| DS-7 | Temporal columns (`birthDecadeFrom`, `validFrom`) are honored by samplers. A person born in 1992 does not get a name that only became common after 2005 |

### 6.3 Built-in datasets (Phase 1 minimum)

Given names and surnames per locale (en-US first), job titles by industry and seniority,
department names by industry, fictional company-name grammar parts, fictional street and
city components, project code-name vocabularies, file and folder naming patterns per
department, email subject components, common account-name lists for spray scenarios, and
generic service-account naming patterns.

## 7. Catalogs with temporal validity

Real environments contain versions that existed at the time. A 2026 workstation does not
run a 2031 browser, and a 2019 server keeps its old OS build unless it was upgraded.

```yaml
apiVersion: veyra/v1
kind: Catalog
metadata:
  id: veyra.core/os-builds/windows-client
spec:
  type: osBuild
  horizon: 2026-12-31                  # last date for which the catalog is curated
  entries:
    - id: windows-11-24h2
      family: windows
      edition: [Pro, Enterprise, Education]
      displayVersion: 24H2
      build: 26100
      releasedOn: 2024-10-01
      servicingEnds: { Pro: 2026-10-13, Enterprise: 2027-10-12, Education: 2027-10-12 }
      revisions:                        # illustrative shape; real values are curated with sources
        - { ubr: 4652, releasedOn: 2025-07-08, kind: security }
      sources:
        - https://learn.microsoft.com/windows/release-health/
```

| Rule | Statement |
|---|---|
| CT-1 | Every entry has `releasedOn`. Entries may have `servicingEnds`, `supersededBy`, and dated revisions |
| CT-2 | Generators choose only entries released on or before the relevant date: install time for software, patch date for OS revisions (DM-INV-007, DM-INV-008) |
| CT-3 | Adoption follows a lag distribution per organization type (for example a hospital patches slower than a SaaS startup), so not everything is the newest |
| CT-4 | A run whose window ends after a catalog's `horizon` plus 90 days fails with VY2101, unless `--allow-projected-versions` is set. Projected entries are then synthesized and **labeled as projected** in the run manifest |
| CT-5 | Catalog facts carry sources. Facts used by telemetry rendering (OS builds, Sysmon versions, OpenSSH versions) also link to their VR item when unverified |
| CT-6 | User-agent strings are derived from the browser build catalog with the platform's reduced user-agent rules, never sampled as free text |

## 8. Anti-repetition requirements

Repetition is the fastest way for synthetic data to look fake. These requirements are
**measured** in the validation stage of every run and in content CI. Thresholds are
release-blocking for built-in content.

### 8.1 Metrics

| ID | Artifact | Metric | Threshold (built-in content) |
|---|---|---|---|
| AR-1 | People | Duplicate full names in one organization | ≤ the expected rate under the name frequency model (binomial bound, p < 0.01) |
| AR-2 | Documents and email bodies | Near-duplicate pairs (MinHash Jaccard ≥ 0.8 over 5-word shingles) among items of one template family | ≤ 2% of pairs |
| AR-3 | Email subjects, ticket titles, file names | Distinct ratio per 1,000 items | ≥ 0.85 for subjects and titles, ≥ 0.95 for file names within one share |
| AR-4 | Template usage | Share of items produced by the single most used template in a family | ≤ 10% for families with ≥ 20 templates |
| AR-5 | Generated text | Distinct 3-gram ratio per artifact family | Calibrated per family against a reference corpus. Minimum recorded in the family's `TemplateSet` |
| AR-6 | Commands typed by people (admins, adversaries) | Identical command lines in a session that real people would vary | Flagged when more than 3 identical consecutive commands occur without a behavior reason |
| AR-7 | Timing | Inter-event intervals with machine-like regularity where the source is human | Coefficient of variation ≥ 0.3 for human-driven activity |
| AR-8 | Placeholder vocabulary | Occurrences of banned placeholders: `lorem ipsum`, `John Doe`, `Jane Doe`, `foo`, `bar`, `test123`, `asdf`, `Acme`, `Example Corp`, `TODO`, `<insert …>` | 0 (error VY1430 in content and VY2400 in generated artifacts) |

### 8.2 Authoring requirements

| ID | Requirement |
|---|---|
| AQ-1 | Every artifact family used by a blueprint has at least 20 templates or a grammar whose expansion space exceeds 10⁶ distinct outputs before slot filling |
| AQ-2 | Templates draw names, projects, vendors, clients, and systems from the **organization knowledge graph** ([domain model §3.10](../architecture/03-domain-model.md#310-organization-knowledge-graph)), so content is specific to the organization and consistent across artifacts |
| AQ-3 | Persona traits (formality, verbosity, typo rate, signature style, working hours) change the rendering of text written by that person |
| AQ-4 | Department-specific vocabulary sets exist for every department type in a blueprint |
| AQ-5 | Templates are reviewed for realism by someone other than the author. AG-19 samples outputs during review |

## 9. Templates and grammars

- **Template engine**: a logic-less subset of Mustache. Variables, sections over lists,
  inverted sections, and comments are allowed. Partials are allowed only within the same
  pack. No lambdas, no file system access, no reflection, and no HTML escaping assumptions
  (each template declares its output format and escaping rules).
- **Grammars**: weighted context-free rules with slots filled from datasets and the knowledge
  graph. Expansion is deterministic given a random stream. Depth and output length are
  limited.
- **Output kinds** (by phase): plain text, Markdown, HTML, and EML in Phase 3; script and
  configuration files (inert, [synthetic data policy](synthetic-data-policy.md)); DOCX and
  XLSX later, subject to a dependency decision.

```yaml
apiVersion: veyra/v1
kind: TemplateSet
metadata:
  id: veyra.core/email/vendor-invoice
spec:
  outputFormat: email-body/text
  slots: [vendor, invoiceNumber, amount, dueDate, recipientFirstName, senderPersona]
  minimumDistinct3GramRatio: 0.55
  templates:
    - file: templates/email/vendor-invoice/01.mustache
      weight: 1.0
    - file: templates/email/vendor-invoice/02.mustache
      weight: 0.7
```

## 10. Validation pipeline

```
read (size and archive limits) → parse (restricted YAML profile) → schema (per kind)
→ references (IDs, files, dependencies) → semantics (per kind) → safety lint (VY15xx)
→ anti-repetition authoring checks → compile (immutable Core types)
```

| Range | Stage |
|---|---|
| VY1000–VY1099 | Reading and parsing (YAML profile violations, encodings, limits) |
| VY1100–VY1199 | Schema and reference resolution |
| VY1200–VY1299 | Scenario semantics ([scenario DSL §10](scenario-dsl.md#10-compilation-and-validation)) |
| VY1300–VY1399 | Blueprint, behavior, platform, sensor, and catalog semantics |
| VY1400–VY1499 | Pack manifest, dependencies, lock, digests, dataset provenance, authoring quality |
| VY1500–VY1599 | Safety lint ([synthetic data policy](synthetic-data-policy.md)) |

Every diagnostic carries the pack, file, line, column, content ID, and a fix hint.

**Limits** (defaults, configurable downward only for untrusted packs):

| Limit | Value |
|---|---|
| YAML file size | 4 MiB |
| Dataset file size | 64 MiB |
| Pack total uncompressed size | 512 MiB |
| Archive entries | 20,000 |
| Archive compression ratio per entry | 100:1 |
| YAML nesting depth | 64 |
| YAML nodes per file | 1,000,000 |
| Scalar length | 1 MiB |

## 11. Contracts

```csharp
namespace Veyra.Content;

/// <summary>A source of pack files (folder, archive, or embedded resources). Implemented in Infrastructure.</summary>
public interface IContentSource
{
    /// <summary>Describes the source for diagnostics, for example a folder path.</summary>
    string DisplayName { get; }

    /// <summary>Lists files with their relative paths (forward slashes) and sizes.</summary>
    IReadOnlyList<ContentFileInfo> ListFiles();

    /// <summary>Opens a file for reading.</summary>
    Stream OpenRead(string relativePath);
}

/// <summary>Loads, validates, and compiles packs into a content catalog.</summary>
public interface IContentLoader
{
    /// <summary>
    /// Resolves the given sources and their dependencies, validates everything, and compiles
    /// a catalog. Returns all diagnostics; the catalog is null when any error occurred.
    /// </summary>
    OperationResult<ContentCatalog> Load(
        IReadOnlyList<IContentSource> sources,
        ContentLoadOptions options,
        CancellationToken cancellationToken);

    /// <summary>Loads exactly the packs recorded in a content lock.</summary>
    OperationResult<ContentCatalog> LoadLocked(
        ContentLock contentLock,
        IReadOnlyList<IContentSource> sources,
        CancellationToken cancellationToken);
}

/// <summary>Options for loading content.</summary>
public sealed record ContentLoadOptions(
    ContentTrust Trust,                  // BuiltIn, User, Untrusted (stricter limits)
    bool IncludeAnswerKeys,              // false for learner-only contexts
    bool AllowProjectedVersions);
```

`ContentCatalog` (Core) exposes compiled items by typed ID, the content lock, and the pack
digests. It is immutable and safe to share across threads.

## 12. Acceptance tests

| ID | Test |
|---|---|
| CP-AT-01 | The built-in pack validates with zero diagnostics and compiles. Its digest is stable across Windows, Linux, and macOS checkouts |
| CP-AT-02 | Folder and `.veyrapack` forms of the same pack have identical digests |
| CP-AT-03 | Malicious-archive fixtures are rejected: path traversal, absolute paths, symbolic links, device names, oversize entries, compression bombs |
| CP-AT-04 | YAML profile fixtures are rejected with located diagnostics: anchors, aliases, merge keys, tags, duplicate keys, excessive depth |
| CP-AT-05 | Every diagnostic code has a triggering fixture with the expected location |
| CP-AT-06 | Anti-repetition metrics are computed on golden runs and meet §8 thresholds for every built-in blueprint |
| CP-AT-07 | Temporal validity: property tests confirm that no generated install uses a version released after its install date |
| CP-AT-08 | Lock replay: regenerating from a run's lock reproduces identical canonical digests |

## 13. Ownership

AG-09 owns the format, loader, limits, validation framework, schema export, and compiler
framework. Each kind's semantic validation and compiler belong to the agent that owns the
corresponding Core types (table in §5). AG-10 owns the content of `veyra.core`. Format changes
follow the [contract change process](../architecture/10-agent-ownership.md#5-contract-change-process).
