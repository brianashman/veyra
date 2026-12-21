# ADR-0005: Action → observation → sensor simulation pipeline

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Simulation engine](../architecture/04-simulation-engine.md), [event correlation](../specifications/event-correlation.md), [architecture overview §6](../architecture/01-architecture-overview.md#6-the-generation-pipeline) |

## Context

Realism is Veyra's first priority. In real systems, one user or attacker action produces
causally related artifacts in many sources: a remote logon appears in the firewall log, the
host's Security log, the DC's Kerberos events, process telemetry, and later in forensic
evidence. These artifacts share identifiers, timestamps, process trees, and sessions. The brief
forbids generating unrelated random events to increase volume.

## Decision

1. **Actions are the only origin of events.** Behaviors of simulated actors (employees,
   administrators, automation, services, attackers) schedule `ActionRequest`s on a
   discrete-event scheduler.
2. **Action handlers** model the real system's behavior. They update world and host state and
   emit typed, source-neutral **observations**: what happened, when, on which host, with which
   identities and native identifiers.
3. **Sensors** subscribe to observation types. Each sensor renders observations into records
   in its source's exact schema and timing: audit policy, sensor posture, the host clock with
   skew, and generation and write latency. Sensors never invoke behavior.
4. **Evidence stores** accumulate artifact state (registry, prefetch, browser history, file
   system timelines) from the same observations, and snapshot it at acquisition time.
5. Every action, observation, and record carries **provenance** (causal context and labels),
   stored separately from learner-visible output, so correlation and scenario expectations can
   be validated mechanically.
6. Noise and false positives are produced by **benign actions** that genuinely look suspicious,
   never by random record injection.

## Alternatives considered

- **Per-source templates filled with random values** (the common log-generator approach).
  Rejected: sources do not agree with each other (IDs, timing, sessions), which is exactly what
  investigators notice. It also violates the brief.
- **Emulating real systems** (virtual machines running a scripted lab). Rejected: expensive,
  not deterministic, hard to scale to weeks of data or hundreds of hosts, and real attack
  tooling would conflict with the no-capability rules.
- **Replaying captured real logs.** Rejected: privacy and licensing problems, and not synthetic.

## Consequences

- More up-front modeling: each source needs a handler and sensor specification
  ([simulation engine §6.5](../architecture/04-simulation-engine.md#65-handler-specification-format)).
- Cross-source correlation holds by construction and is checked by invariants COR-001 to COR-092.
- Adding a source means adding a sensor for observations that already exist. Adding a technique
  means adding actions and handlers, not a new log template.
- Throughput depends on the engine's efficiency. Budgets are in
  [architecture §9.8](../architecture/01-architecture-overview.md#98-performance-and-memory-targets).

## Verification

- Correlation validation of every run ([event correlation §8](../specifications/event-correlation.md#8-validation-process)).
- An architecture test that every record type is produced only by sensors, and that sensors
  reference no platform namespace ([solution dependencies §6](../architecture/02-solution-dependencies.md#6-layering-inside-veyracore)).
- Provenance completeness: every record has a provenance chain to an action, and every action
  to an activity with an actor (COR-001, severity Error).
