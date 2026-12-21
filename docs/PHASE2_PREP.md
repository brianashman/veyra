# Phase 2 preparation (no Phase 2 work has started)

## 1. Phase 1 status
Implemented and tested (421 tests; last green CI run 50907240358, commit a358d72, Windows/Linux/macOS, JIT and Native AOT): small-business blueprint, three scenarios, six sources
(windows.security, sysmon, terminalservices, system, dns.zeek, firewall.pfsense), canonical `vcd/1`, seven export formats, three profiles, learner/instructor bundles, six validation
reports, SQLite run catalog, 18 content kinds from the embedded `veyra.core` pack, scenario DSL compiler, safety lint VY1501-1517, CLI (generate, export, bundle, validate, runs, scenario,
blueprint, content, settings, doctor, completion, version). Details: `PROGRESS.md`, `HANDOFF.md`.

## 2. Outstanding Phase 1 blockers
1. QA-1 expert realism review (package in `docs/review/qa-1/`).
2. P1-6 throughput: deferred to the reference machine, **not waived**. Memory is verified.
3. All VR items Open, so no source is *verified* (P1-9).
4. Unfinished spec tests (EC-AT-03/04/07, M02-AT-4/5, M03-AT-2/4, help snapshots) and about 19 of ~30 correlation invariants.
5. Owner decisions: licenses (`TBD-by-owner`); real name/destination frequency data.
Phase 2 exit assumes Phase 1 exit; fixes take priority over Phase 2 scope (roadmap risk table).

## 3. Phase 2 features (from `docs/roadmap/roadmap.md` section 4)
GUI M07 (shell, Home, Generate wizard, Runs, Compare, Content, Settings, themes, accessibility); workbench M08 (index, query language, grid, inspector, pivots, timeline, bookmarks, CLI `workbench *`);
learning M09 (guided/challenge modes, hints, scoring, CLI `challenge *`); comparison M11 (`veyra compare`); blueprint `hybrid-ad-enterprise`; scenario families (suspicious credential use, lateral movement,
persistence, privilege escalation, each with a benign twin); sources windows.powershell, windows.dns-server, linux.auth, firewall.netfilter, network.zeek, proxy.squid, web.iis/apache/nginx, endpoint.ecs;
exports squid-native, w3c, combined, ecs-jsonl, evtx-rendered-csv, linux syslog, profile siem-jsonl.

## 4. Recommended order
1. Close Phase 1 blockers that need no person (missing invariants, DC/System background activity, remaining spec tests).
2. Comparison (`compare`, CausalPath alignment): smallest, unlocks EC-AT-07 and M11-AT-4.
3. Multi-pack resolution (user packs, dependencies, overrides) so blueprints and scenarios can ship as data.
4. Workbench index and query engine (CLI first), then learning on top.
5. New sources and exporters, one at a time with their VR items.
6. `hybrid-ad-enterprise` blueprint and the four scenario families.
7. GUI last (it consumes everything above).

## 5. First three independently testable tasks
1. `veyra compare <runA> <runB>`: align records by causal path, report diffs; test with two runs differing in one scenario parameter (>= 99% alignment of unaffected actors).
2. Invariants COR-030 (RDP sequence) and COR-040..042 (flows, firewall rule evaluation) in `CorrelationInvariants`, each with a mutation test like the existing ones.
3. SQLite workbench index builder over a canonical run with a deterministic-content rebuild test (M08-AT-1).

## 6. Architectural risks
- Provenance carries no action start times and `records.jsonl` only; compare and COR-004 need `actions.jsonl`/`observations.jsonl`.
- Platform handlers are in `Veyra.Core` and activities are an explicit catalog: Linux platforms must not reference Windows (layering tests enforce this).
- Content is single-pack and embedded; third-party packs need dependency resolution and must not weaken safety lists.
- Throughput is disk-bound on the dev machine; export formats multiply file handles at 1,000 employees.
- Every generator change shifts golden digests; use `eng/scripts/regenerate-goldens.sh` and review diffs; `GeneratorEpoch` is still 1.
- GUI (Avalonia) must stay out of AOT CLI closure; `Veyra.Gui` is untouched and unverified.
