# Phased Roadmap

| | |
|---|---|
| Status | Proposed |
| Deliverable | 14. Phased roadmap |
| Owner | Project owner, with AG-01 (delivery) and AG-19 (quality gates) |
| Related | [Acceptance criteria](acceptance-criteria.md), [agent ownership](../architecture/10-agent-ownership.md), [module specifications](../specifications/module-specifications.md) |

---

## 1. Strategy

1. **Small, realistic, fully functional first.** Phase 1 delivers one organization type, one
   attack family with its benign twin, and six sources, complete end to end: generation,
   validation, export, bundles, determinism, and a polished Native AOT CLI. Breadth comes later.
2. **Every phase ships a usable product.** Each phase ends with a release that a learner or
   instructor can use for real exercises.
3. **Gates, not dates.** Phases end when their exit criteria in
   [acceptance criteria](acceptance-criteria.md) are met. No calendar dates are given, because
   they depend on team capacity, which the owner sets.
4. **Realism before volume.** A source, scenario, or blueprint enters a release only when it
   meets its definition of done. Unfinished items stay behind a preview flag or out of the build.
5. **Parallel by contract.** Within a phase, agents work in parallel against frozen contracts
   ([agent ownership](../architecture/10-agent-ownership.md)).

```mermaid
flowchart LR
    P0["Phase 0<br/>Foundations and<br/>verification gates"] --> P1["Phase 1<br/>Minimal realistic product<br/>(CLI)"]
    P1 --> P2["Phase 2<br/>GUI, workbench, learning,<br/>Linux and network"]
    P2 --> P3["Phase 3<br/>Evidence, email, replay,<br/>impact scenarios"]
    P3 --> P4["Phase 4<br/>Cloud and SaaS"]
    P4 --> P5["Phase 5<br/>Breadth, hardening, 1.0"]
```

## 2. Phase 0: Foundations and verification gates

**Goal:** prove that the toolchain and dependencies work as designed, and build the foundations
every later phase depends on. **No user-facing features.**

| Workstream | Deliverables | Agents |
|---|---|---|
| Environment and gates | G0.1 SDK 10.0.405 installed (owner action). G0.2 restore, NuGet audit, transitive and license listing. G0.3 AOT spike. G0.4 GUI spike. G0.5 test-stack spike. Evidence records in `docs/architecture/aot-evidence/` | AG-01 |
| Repository and CI | Solution with the ten projects. Public API files. Banned-symbol additions (`RegexOptions.Compiled`, YamlDotNet serializer types). `eng/dev-env.*` (TEL-2), `eng/scripts/` (AOT smoke, determinism matrix, schema sync). Pull-request and nightly pipelines with telemetry opt-out (TEL-1, TEL-3). Documentation link checker | AG-01 |
| Architecture tests | `ProjectReferences`, `AssemblyReferences`, `CoreLayering`, `BannedMembers`, `ProjectPolicy`, `ExplicitRegistries` | AG-01, AG-19 |
| Core foundations | `SimInstant`, identifiers, diagnostics model. `DeterministicRandom` with golden vectors. `DeterministicMath` with accuracy tests. `TimeZoneRules` with the NodaTime oracle | AG-02 |
| Content foundations | Restricted YAML front end with limits and diagnostics. Pack reading, digest, and lock. Schema export skeleton | AG-09 |
| Test infrastructure | Snapshot helper, fixture layout, trait conventions, seeded property-test generators | AG-19 |

**Exit:** [Phase 0 exit criteria](acceptance-criteria.md#41-phase-0-foundations-and-verification-gates).
Owner decisions are required before Phase 1 starts:

- OD-DEP-1 to OD-DEP-3;
- ADR-0022 §4.3 (background Internet destinations);
- the license for code and content;
- AOT-OI-6 (release runtime identifiers).

Phase 0 needs the owner's approval to run restore and build tooling.

## 3. Phase 1: Minimal realistic product (CLI)

**Goal:** a learner or instructor can generate a realistic small-business environment with an
exposed-RDP password spray, investigate the exported logs in their own tools, and check answers
with the instructor bundle, entirely from the CLI.

| Area | In scope |
|---|---|
| Blueprint | `small-business` with all its distinguishing features |
| Scenario families | Password spraying (exposed RDP spray) with its benign twin (stale mobile credentials causing lockouts). Benign false positives (administrator discovery during troubleshooting) |
| Sources | `windows.security`, `windows.sysmon`, `windows.terminalservices`, `windows.system` (boot, shutdown, time change, service install), `dns.zeek`, `firewall.pfsense` |
| Engine (M01) | Discrete-event scheduler, warm-up, behaviors (employees, administrators, Phase 1 automation), the Phase 1 action and observation catalogs, sensors with audit policy and posture, host clocks with skew, noise by construction |
| Generators (M02, M03) | World generation for the blueprint. Scenario DSL compiler, timelines, expectations, detections, question sets, answer keys |
| Content | `veyra.core` Phase 1 datasets and catalogs meeting AR and AQ requirements |
| Export (M05) | Canonical dataset `vcd/1`. Formats `evtx-xml`, `winlog-jsonl`, `csv-flat`, `syslog-file` (pfSense), `zeek-tsv`, `zeek-json`, `vcd-jsonl`. Profiles `native`, `enriched`, `instructor`. Learner and instructor bundles |
| Validation | Full validation stage and reports. `veyra validate` |
| CLI (M06) | `generate`, `export`, `bundle`, `validate`, `runs *`, `content *`, `blueprint *`, `scenario *`, `settings *`, `doctor`, `version`, `completion`. Published with Native AOT for the release runtime identifiers |
| Run history (M11) | Catalog, run listing, verification, regeneration. Comparison comes in Phase 2 |

**Explicitly out of scope:**

- the GUI, workbench, challenge mode, replay, and run comparison;
- Linux and cloud sources, and evidence collection;
- binary EVTX export.

**Exit:** [Phase 1 exit criteria](acceptance-criteria.md#42-phase-1-minimal-realistic-product),
including the first expert realism review (QA-1) and the full determinism matrix (QA-2).

## 4. Phase 2: GUI, workbench, learning, Linux and network

**Goal:** the desktop experience and the investigation workflow, plus the first non-Windows
platform.

| Area | In scope |
|---|---|
| GUI (M07) | Shell, design system and tokens, Home, Generate wizard, Runs, run detail, Compare, Content, Settings. Light, dark, and high-contrast themes. Accessibility requirements, including the Linux AT-SPI verification |
| Workbench (M08) | Index build, query language, results grid, inspector (native view with AvaloniaEdit), keys and pivots, timeline (ScottPlot), docking layouts (Dock), bookmarks and notes, scenario detections. CLI `workbench *` |
| Learning (M09) | Learn catalog, guided and challenge modes, hints, scoring, results. CLI `challenge *` |
| Comparison (M11) | `veyra compare` and the GUI Compare screen |
| Blueprint | `hybrid-ad-enterprise` |
| Scenario families | Suspicious credential use, lateral movement, persistence, privilege escalation, each with a benign twin |
| Sources | `windows.powershell`, `windows.dns-server`, `linux.auth`, `firewall.netfilter`, `network.zeek`, `proxy.squid`, `web.iis`, `web.apache`, `web.nginx`, `endpoint.ecs` |
| Export | `squid-native`, `w3c`, `combined`, `ecs-jsonl`, `evtx-rendered-csv`, `syslog-file` for Linux, profile `siem-jsonl` |

**Exit:** [Phase 2 exit criteria](acceptance-criteria.md#43-phase-2-gui-workbench-learning-linux-and-network).

## 5. Phase 3: Evidence, email, replay, and impact scenarios

| Area | In scope |
|---|---|
| Evidence (M04) | Collection profiles; file-system body files; registry, task XML, LDIF, and shell histories; host-local logs with retention; documents (text, Markdown, HTML); email (`.eml`, mbox) |
| Replay (M10) | File, stdout, syslog (UDP, TCP, TLS), and HTTP targets with pacing, rebasing, and safety guards. GUI Replay screen |
| Blueprints | `law-firm`, `school` |
| Scenario families | Staging and exfiltration, ransomware-like activity, insider threat, phishing, web application incident, each with a benign twin |
| Sources | `windows.taskscheduler`, `windows.defender` (inert surrogate detections only), `linux.auditd`, `mail.gateway` |
| Export | Binary `evtx` after E5 conformance |
| Dependency decisions | MimeKit (email construction) and Office document formats, by ADR if needed |

**Exit:** [Phase 3 exit criteria](acceptance-criteria.md#44-phase-3-evidence-email-replay-and-impact-scenarios).

## 6. Phase 4: Cloud and SaaS

| Area | In scope |
|---|---|
| Blueprints | `hospital`, `manufacturer`, `saas-startup`, `cloud-first` |
| Scenario families | Cloud account compromise, supply chain, each with a benign twin |
| Sources | `cloud.aws.cloudtrail`, `cloud.entra.signin`, `cloud.entra.audit`, `cloud.m365.audit`, `cloud.okta.systemlog` |
| Export | `cloudtrail`, `graph-json`, `okta-json` |

**Exit:** [Phase 4 exit criteria](acceptance-criteria.md#45-phase-4-cloud-and-saas).

## 7. Phase 5: Breadth, hardening, and 1.0

| Area | In scope |
|---|---|
| Blueprint | `managed-service-provider` (with multi-tenant client directories) |
| Hardening | Performance at the largest blueprint sizes, fuzzing coverage, security review of the tool itself, long-run stability |
| Authoring | Content authoring guide, schema documentation, sample third-party pack, `veyra content` workflow polish |
| Evaluations | GUI Native AOT spike (ADR-0016), additional artifact locales (planning), System.CommandLine 3.x |
| Release | Version 1.0: all stable contracts frozen at their current major versions |

**Exit:** [Phase 5 exit criteria](acceptance-criteria.md#46-phase-5-breadth-hardening-and-10).

## 8. Dependencies introduced by phase

| Phase | Packages |
|---|---|
| 0 | All CLI-closure and test packages (after G0.2 to G0.5). GUI packages only in the G0.4 spike, not in product projects |
| 1 | None new |
| 2 | Avalonia family, Semi, Ursa, CommunityToolkit.Mvvm, DataGrid, Dock, AvaloniaEdit with TextMate, ScottPlot |
| 3 | Possibly MimeKit or Office document libraries, by ADR |
| 4 | None planned (cloud formats are JSON written by Veyra) |
| 5 | Only by ADR |

## 9. Risks to the plan

| Risk | Early signal | Response |
|---|---|---|
| A CLI-closure package fails the AOT gate | G0.3 warnings | Documented fallbacks ([AOT report §4](../architecture/08-native-aot-compatibility.md#4-package-status)) before Phase 1 starts |
| Realism review finds systemic issues | Phase 1 QA-1 review exceeds thresholds | Phase 1 does not exit. Fixes take priority over Phase 2 scope |
| Phase 2 is broad | Workstreams slip | GUI and platform workstreams are independent. Scenario families can move to Phase 3 without affecting the GUI |
| Format facts change with OS updates | VR items reopen | Sensor profiles keyed by OS build; affected sources marked preview until re-verified |
| Contributor capacity | Unstaffed agents | Phases are cut by family and source; the minimal product (Phase 1) is self-contained |
