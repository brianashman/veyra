# Scenario DSL Specification

| | |
|---|---|
| Status | Proposed |
| Deliverable | 6. Scenario DSL specification |
| Owners | AG-08 Scenarios (semantics, adversary activities, compiler), AG-09 Content System (parsing, schema, validation), AG-10 Content Authoring (scenario content) |
| Code home | DTOs and validation in `Veyra.Content.Scenarios`, compiled model and execution in `Veyra.Core.Scenarios` |
| Related | [Content packs](content-packs.md), [simulation engine §9](../architecture/04-simulation-engine.md#9-scenario-execution), [event correlation](event-correlation.md), [synthetic data policy](synthetic-data-policy.md) |

---

## 1. Goals and non-goals

A scenario is **data** that tells Veyra what happened, to whom, and when, in terms of
simulated activities. Veyra turns it into telemetry and evidence through the same action
handlers that produce benign activity.

Goals:

- Authors write scenarios without code, using a catalog of adversary, insider, and benign
  activities.
- Each scenario is self-describing: narrative, difficulty, preconditions, world
  modifications, timeline, ATT&CK mappings, expected telemetry, detection opportunities,
  hints, questions, and a **separate** answer key.
- Scenarios are testable: `veyra scenario test` proves that a scenario produces the telemetry
  it promises under each supported sensor posture.

Non-goals:

- The DSL cannot express arbitrary code, file contents that execute, network payloads, or
  exploit logic. Activities are implemented in Veyra source code, reviewed under the
  [synthetic data policy](synthetic-data-policy.md). Scenario files only select and
  parameterize them.
- It is not an exam-security system. Learner bundles exclude instructor material, but anyone
  with the content pack can read its answer-key templates (§11).

## 2. Files

A scenario is a folder inside a content pack:

```
scenarios/rdp-password-spray/
├── scenario.yaml        # kind: Scenario. Narrative, preconditions, bindings, timeline, expectations, detections
├── questions.yaml       # kind: QuestionSet. Learner-facing questions and hints (no answers)
├── answer-key.yaml      # kind: AnswerKey. Instructor-only templates, resolved after a run
└── assets/              # inert templates referenced by activities (documents, emails, script surrogates)
```

All files use `apiVersion: veyra/v1` and the restricted YAML profile
([ADR-0011](../adr/0011-yaml-authoring-profile.md)): no anchors, aliases, merge keys, or
custom tags. JSON is accepted with identical structure.

## 3. Language elements

### 3.1 Values

| Element | Syntax | Example |
|---|---|---|
| Duration | ISO 8601 duration | `PT15M`, `P2D` |
| Local time | Quoted `"HH:mm"` | `"22:30"` |
| Distribution | Same notation as behavior profiles ([simulation engine §4.4](../architecture/04-simulation-engine.md#44-distributions)) | `{ dist: lognormal, median: PT40S, sigma: 0.5 }` |
| Range | `{ min, max }`, uniform unless `dist` is given | `{ min: 12, max: 30 }` |
| Reference | `binding:<name>`, `step:<id>`, `param:<name>` | `binding:target` |
| Template | `"{{ path }}"`. Logic-less, only in text fields and the answer key | `"{{ bindings.attacker.address }}"` |

### 3.2 Time expressions

A step's `at` field accepts exactly one of:

| Form | Meaning |
|---|---|
| `{ day: <int>, local: <window> }` | Day offset from the window start (0-based), at a time inside the local window of the bound site, for example `{ day: 2, local: { between: ["01:00", "04:30"] } }` |
| `{ after: step:<id>, delay: <duration or distribution>, local: <window>? }` | Relative to the end of another step. With `local`, the first instant at or after that time that falls inside the window |
| `{ anchor: window.start \| window.end, offset: <duration> }` | Absolute offset |
| `{ when: <condition> }` | First time the condition holds, for example `{ when: { binding:victim, event: nextInteractiveLogon } }` |

Local windows resolve with the [time-zone rules](../architecture/04-simulation-engine.md#32-time-zones)
of the bound site, including DST gap and overlap policy. Business-calendar keywords are
allowed: `businessHours`, `afterHours`, `weekend`, `workdays`.

### 3.3 Selectors

Selectors pick world entities. They are maps of attribute tests over the
[domain model](../architecture/03-domain-model.md):

```yaml
select: account
where:
  directory: { kind: ActiveDirectoryDomain }
  kind: User
  enabled: true
  owner: { department: { not: IT } }
  password: { strength: { in: [KnownWeak, Weak] } }
pick: { count: 1, weightBy: tenureYears }
```

Operators: equality, `in`, `not`, `exists`, `gte`, `lte`, `matches` (anchored glob, not
regular expressions), and nested entity navigation. `pick` uses the scenario's binding
random stream (`scenario/<instance>/bindings/<name>`), so the selection is deterministic.

## 4. `kind: Scenario`

### 4.1 Top-level structure

| Field | Required | Purpose |
|---|---|---|
| `metadata.id` | Yes | `<pack>/<name>`, for example `veyra.core/rdp-password-spray` |
| `metadata.version` | Yes | SemVer of this scenario |
| `metadata.title`, `summary`, `tags` | Yes | Catalog display |
| `spec.family` | Yes | One of the families in §8 |
| `spec.difficulty` | Yes | Base level 1–5 and the factors that change it (§9) |
| `spec.objectives` | Yes | Learning objectives |
| `spec.narrative` | Yes | `briefing` (learner-visible) and `background` (instructor-only) |
| `spec.attack` | Yes | Pinned ATT&CK release (`version`) |
| `spec.compatibility` | Yes | Required world features, supported blueprints, supported sensor postures |
| `spec.parameters` | No | Tunables with defaults, ranges, and descriptions |
| `spec.bindings` | Yes | Named entities and synthetic external parties |
| `spec.worldModifications` | No | Changes applied before warm-up or at a scheduled time |
| `spec.timeline` | Yes | Steps: activities with timing, outcome handling, and ATT&CK techniques |
| `spec.noise` | No | Benign-suspicious behaviors to enable for this scenario |
| `spec.expectations` | Yes | Telemetry and evidence the scenario must produce |
| `spec.detections` | Yes | Detection opportunities, expressed as structured queries |
| `spec.tests` | Yes | Test matrix for `veyra scenario test` |

### 4.2 Activities

Each timeline step runs one **activity** from the activity catalog. Activities are code
(`Veyra.Core.Scenarios.Activities`). Each publishes a parameter schema, the actions it may
invoke, the ATT&CK techniques it can represent, and the artifacts it can produce. Examples:

| Activity ID | Description | Typical techniques |
|---|---|---|
| `adversary.credential-spray.rdp-nla` | Paced password attempts over RDP with NLA from an external host, with a user list, rounds, and per-tool client fingerprint | T1110.003 |
| `adversary.remote-session.rdp` | Interactive RDP session using valid credentials | T1133, T1021.001, T1078.002 |
| `adversary.discovery.commands` | A sequence of built-in discovery commands in a session, with human typing and think-time | T1033, T1087.002, T1069.002, T1018, T1016, T1082 |
| `adversary.persistence.scheduled-task` | Registers a scheduled task whose action points at an **inert surrogate** | T1053.005 |
| `adversary.staging.archive` | Creates an archive of selected files with a built-in or catalog archiver | T1560.001 |
| `adversary.exfiltration.web-upload` | Uploads through the proxy to a synthetic cloud-storage service | T1567.002 |
| `insider.bulk-share-access` | Off-hours bulk reads from shares the person can access | T1039 |
| `adversary.persistence.local-account`, `benign.identity.local-account` | Creates a local account with `net user` and adds it to Administrators, in an open session; writes events 4720 and 4732 | T1136.001 |
| `adversary.defense-evasion.log-clear`, `benign.maintenance.log-clear` | Empties the Security log with `wevtutil cl` in an open session; writes event 1102. Earlier records stay in the output, as they would on a log collector | T1070.001 |
| `adversary.persistence.service` | Registers a Windows service with `sc create` in an open session; writes event 7045 | T1543.003 |
| `adversary.command-and-control.dns-beacon` | Looks up one outside name at a steady interval, seen in DNS records | T1071.004 |
| `benign.software.service-install` | The same actions by an administrator installing software | — |
| `benign.software.update-check` | Installed software asking its vendor for updates on a long interval | — |
| `benign.helpdesk.account-unlock` | Help-desk unlocks an account after a call | — |
| `benign.scanner.authenticated-scan` | Vulnerability scanner sweep with a scan account | — |

Activities never produce records directly. They invoke actions, such as
`windows.credential.validate` or `windows.process.start`, through `ActionContext`
([simulation engine §6](../architecture/04-simulation-engine.md#6-actions-observations-and-causality)).

### 4.3 Steps

```yaml
- id: spray                                  # unique within the scenario
  activity: adversary.credential-spray.rdp-nla
  actor: binding:attacker
  at: { day: 1, local: { between: ["19:30", "23:00"] } }
  with:                                      # activity parameters, schema-checked
    target: binding:target
    users: binding:sprayList
    nights: param:nights
    roundsPerNight: param:roundsPerNight
    passwordsPerRound: 1
    roundInterval: { dist: lognormal, median: PT40M, sigma: 0.4 }
    attemptInterval: { dist: lognormal, median: PT2S, sigma: 0.6 }
    clientWorkstationName: ""                # what the tool claims in NTLM messages
  attack: [T1110.003]
  outcomes:                                  # optional branching on the activity's outcome
    success: { emit: { credential: binding:victim } }
    exhausted: { goto: end }
```

Step rules:

- Steps form a directed acyclic graph through `after` references and `goto`. Cycles are a
  VY1230 error. Repetition belongs inside activities (`roundsPerNight`) or in `repeat:` with a bounded count.
- `actor` must be a binding of a compatible actor kind (adversary, insider, employee, or
  automation).
- `within: step:<id>` runs the step inside the session that another step opened (same
  logon session and terminal session). It must finish before that session ends.
- `requires` makes a step conditional on another step's outcome. A step whose requirement
  fails is skipped, and so are the steps that depend on it.
- Adversary and insider steps are labeled `Malicious`. Steps in `noise` and `benign.*`
  activities are labeled `BenignSuspicious` or `Benign`.
- Every step lists the ATT&CK techniques it represents, if any, checked against the pinned
  release (§4.5).

### 4.4 Expectations and detections

**Expectations** assert what a run must contain. A matcher selects records by source,
sink host, native fields, and time:

```yaml
expectations:
  - id: e-spray-failures
    step: spray
    source: windows.security
    host: binding:target
    match: { eventId: 4625, fields: { LogonType: "3", IpAddress: "{{ bindings.attacker.address }}" } }
    count: { gte: 40 }
```

An expectation is evaluated only when the run's sensor posture deploys that source where it
would see the activity. Otherwise it is reported as **not observable**, which tells
instructors which postures support the exercise.

**Detection opportunities** are structured queries that the workbench can run. They use
the same matcher model plus aggregation:

```yaml
detections:
  - id: d-spray-volume
    title: One external address fails network logons for many accounts
    techniques: [T1110.003]
    sources: [windows.security]
    match: { eventId: 4625, fields: { LogonType: "3" } }
    aggregate: { groupBy: [IpAddress], window: PT15M, distinctCount: TargetUserName, threshold: { gte: 10 } }
    expect: { hits: { gte: 1 } }
```

### 4.5 ATT&CK mapping

- `spec.attack.version` pins an ATT&CK Enterprise release, for example `"20"`.
- The content pack ships a technique catalog dataset for each supported release: IDs,
  names, tactics, and revoked or deprecated flags, with attribution under MITRE's ATT&CK
  terms of use.
- Validation fails for unknown IDs (VY1220) and for revoked or deprecated techniques
  (VY1221). Tactics are derived from the catalog. Scenarios never hard-code tactic names,
  because releases change them. ATT&CK v19, for example, split Defense Evasion into Stealth
  and Defense Impairment.

## 5. Complete example: `scenario.yaml`

```yaml
apiVersion: veyra/v1
kind: Scenario
metadata:
  id: veyra.core/rdp-password-spray
  version: 1.0.0
  title: Password spray against an exposed remote desktop
  summary: >-
    An internet-exposed remote desktop host is password-sprayed over two evenings.
    One weak password falls, and the intruder logs on and runs discovery commands.
  tags: [initial-access, credential-access, windows, active-directory]
spec:
  family: password-spraying
  difficulty:
    base: 2
    factors: [noise, sensorPosture, windowLength]
  objectives:
    - Recognize a password spray in Windows authentication logs and distinguish it from user error.
    - Pivot from a firewall entry to logon events and the resulting session.
    - Identify the compromised account and the first actions taken with it.
  narrative:
    briefing: >-
      The office manager reports that a colleague's account was locked out twice this week,
      and the front-desk computer felt slow on Thursday morning. Review the logs and explain
      what happened.
    background: >-
      An IT contractor forwarded the remote desktop port to the front-desk server months
      ago for remote support. An opportunistic actor sprays common passwords across likely
      usernames in evening rounds. A seasonal password on one account succeeds. The actor
      connects, runs discovery commands, and disconnects. Lockouts of other accounts are
      side effects of the spray.
  attack:
    version: "20"
  compatibility:
    requires:
      directory: { kind: ActiveDirectoryDomain }
      hosts:
        - { role: RemoteDesktopHost, os: { family: windows } }
      lockoutPolicy: { threshold: { gte: 5 } }
    blueprints: [veyra.core/small-business, veyra.core/hybrid-ad-enterprise]
    sensorPostures:
      supported: [windows-default, baseline-recommended, verbose-lab]
      recommended: baseline-recommended
  parameters:
    nights: { default: 2, min: 1, max: 4, description: Evenings on which the actor sprays }
    roundsPerNight: { default: 4, min: 2, max: 8 }
    sprayListSize: { default: 45, min: 15, max: 120 }
    includeUnknownUsers: { default: true, description: Mix in names that do not exist in the directory }
  bindings:
    target:
      select: host
      where: { roles: { contains: RemoteDesktopHost } }
      pick: { count: 1 }
    victim:
      select: account
      where:
        kind: User
        enabled: true
        owner: { exists: true }
        password: { strength: { in: [KnownWeak, Weak] } }
        entitlements: { contains: { userRight: SeRemoteInteractiveLogonRight, on: binding:target } }
      pick: { count: 1 }
      fallback:                              # no weak password with RDP rights in this world
        select: account
        where:
          kind: User
          enabled: true
          owner: { exists: true }
          entitlements: { contains: { userRight: SeRemoteInteractiveLogonRight, on: binding:target } }
        pick: { count: 1 }
        then: m-weak-password
    sprayList:
      usernames:
        fromDirectory: { naming: currentEra, count: { fraction: 0.7, of: param:sprayListSize } }
        generic: { catalog: wordlists/common-account-names, count: { fraction: 0.3, of: param:sprayListSize } }
        include: [binding:victim]
        unknownUsers: param:includeUnknownUsers
    attacker:
      external:
        kind: adversary
        infrastructure: { addressFrom: synthetic-internet, hosting: vps }
        clientProfile: rdp-spray-tool-a
  worldModifications:
    - id: m-expose-rdp
      when: { before: warmUp, effectiveFrom: { anchor: window.start, offset: -P240D } }
      change:
        natPortForward:
          device: { edgeOf: binding:target }
          externalPort: 3389
          internal: { host: binding:target, port: 3389 }
          createdBy: { externalParty: it-contractor }
      misconfiguration: net.rdp-exposed-to-internet
    - id: m-weak-password
      when: { before: warmUp, effectiveFrom: { anchor: window.start, offset: -P60D } }
      appliesIf: { bindingUsedFallback: victim }
      change:
        password: { account: binding:victim, strength: KnownWeak, patternFamily: SeasonYear }
  timeline:
    - id: spray
      activity: adversary.credential-spray.rdp-nla
      actor: binding:attacker
      at: { day: 1, local: { between: ["19:30", "23:00"] } }
      with:
        target: binding:target
        users: binding:sprayList
        nights: param:nights
        roundsPerNight: param:roundsPerNight
        passwordsPerRound: 1
        roundInterval: { dist: lognormal, median: PT40M, sigma: 0.4 }
        attemptInterval: { dist: lognormal, median: PT2S, sigma: 0.6 }
        successOn: { account: binding:victim, night: last }
      attack: [T1110.003]
      outcomes:
        success: { emit: { credential: binding:victim } }
        exhausted: { goto: end }
    - id: initial-access
      activity: adversary.remote-session.rdp
      actor: binding:attacker
      at: { after: step:spray, delay: { dist: lognormal, median: PT20H, sigma: 0.3 }, local: { between: ["01:00", "03:30"] } }
      requires: { outcome: { step: spray, is: success } }
      with:
        target: binding:target
        credential: binding:victim
        sessionLength: { dist: lognormal, median: PT18M, sigma: 0.5 }
      attack: [T1133, T1078.002, T1021.001]
    - id: discovery
      activity: adversary.discovery.commands
      actor: binding:attacker
      at: { after: step:initial-access, delay: { dist: lognormal, median: PT50S, sigma: 0.4 } }
      within: step:initial-access
      with:
        shell: cmd
        commands:
          - { tool: whoami, args: "/all" }
          - { tool: quser }
          - { tool: net, args: "user /domain" }
          - { tool: net, args: "group \"Domain Admins\" /domain" }
          - { tool: nltest, args: "/dclist:" }
          - { tool: ipconfig, args: "/all" }
        thinkTime: { dist: lognormal, median: PT12S, sigma: 0.7 }
      attack: [T1033, T1087.002, T1069.002, T1018, T1016]
  noise:
    - behavior: benign.stale-mobile-credentials
      probability: 0.6
    - behavior: benign.helpdesk.account-unlock
      when: lockoutObserved
  expectations:
    - id: e-firewall-inbound
      step: spray
      source: firewall.pfsense
      match: { fields: { action: pass, direction: in, destinationPort: 3389, sourceAddress: "{{ bindings.attacker.address }}" } }
      count: { gte: 1 }
    - id: e-spray-failures
      step: spray
      source: windows.security
      host: binding:target
      match: { eventId: 4625, fields: { LogonType: "3", IpAddress: "{{ bindings.attacker.address }}" } }
      count: { gte: 40 }
    - id: e-dc-validation
      step: spray
      source: windows.security
      host: { role: DomainController }
      match: { eventId: 4776 }
      count: { gte: 30 }
    - id: e-remote-logon
      step: initial-access
      source: windows.security
      host: binding:target
      match: { eventId: 4624, fields: { LogonType: "10", IpAddress: "{{ bindings.attacker.address }}" } }
      count: { eq: 1 }
    - id: e-rdp-session
      step: initial-access
      source: windows.terminalservices
      host: binding:target
      match: { eventId: 21 }
      count: { eq: 1 }
    - id: e-discovery-processes
      step: discovery
      source: windows.sysmon
      host: binding:target
      match: { eventId: 1, fields: { OriginalFileName: { in: [whoami.exe, quser.exe, net.exe, nltest.exe, ipconfig.exe] } } }
      count: { gte: 6 }
  detections:
    - id: d-spray-volume
      title: One external address fails network logons for many accounts
      techniques: [T1110.003]
      sources: [windows.security]
      match: { eventId: 4625, fields: { LogonType: "3" } }
      aggregate: { groupBy: [IpAddress], window: PT15M, distinctCount: TargetUserName, threshold: { gte: 10 } }
      expect: { hits: { gte: 1 } }
    - id: d-success-after-failures
      title: Successful remote logon from an address that previously failed
      techniques: [T1110.003, T1078.002]
      sources: [windows.security]
      sequence:
        - { match: { eventId: 4625 }, as: failures, groupBy: [IpAddress], count: { gte: 10 } }
        - { match: { eventId: 4624, fields: { LogonType: "10" } }, sameKey: IpAddress, within: P3D }
      expect: { hits: { eq: 1 } }
    - id: d-discovery-burst
      title: Several discovery utilities started from one session within minutes
      techniques: [T1033, T1087.002, T1069.002]
      sources: [windows.sysmon, windows.security]
      match: { processStart: { originalFileName: { in: [whoami.exe, net.exe, nltest.exe, quser.exe, ipconfig.exe] } } }
      aggregate: { groupBy: [host, logonSession], window: PT10M, count: { gte: 3 } }
      expect: { hits: { gte: 1 } }
  tests:
    - blueprint: veyra.core/small-business
      seeds: [101, 202, 303]
      window: P7D
      postures: [windows-default, baseline-recommended, verbose-lab]
```

Notes on the example:

- The spray itself produces the lockouts. They are not scripted. The help-desk unlock
  happens because the benign behavior reacts to an observed lockout.
- With `windows-default`, no process-creation events exist, so `e-discovery-processes` and
  `d-discovery-burst` report **not observable** for that posture. This is intended and
  teaches visibility gaps.
- No password text appears anywhere. The weak password is a `PasswordState` with a pattern
  family ([synthetic data policy §6](synthetic-data-policy.md#6-credentials-and-secrets)).

## 6. `kind: QuestionSet`

```yaml
apiVersion: veyra/v1
kind: QuestionSet
metadata:
  id: veyra.core/rdp-password-spray/questions
  scenario: veyra.core/rdp-password-spray
spec:
  scoring: { pointsDefault: 10, hintCostDefault: 2 }
  questions:
    - id: q-attacker-address
      prompt: Which external IP address conducted the password spray?
      answer: { type: ipAddress, ref: attackerAddress }
      hints:
        - { level: 1, text: Failed logons over the network record the source address. }
        - { level: 2, text: "Filter the target server's Security log to event 4625 and group by IpAddress." }
    - id: q-target-count
      prompt: How many distinct account names were attempted against the server?
      answer: { type: integer, ref: attemptedAccountCount, tolerance: 0 }
      hints:
        - { level: 1, text: Count distinct TargetUserName values for the attacking address. }
    - id: q-compromised-account
      prompt: Which account was compromised?
      answer: { type: account, ref: compromisedAccount, accept: [samAccountName, downLevelLogonName, userPrincipalName] }
    - id: q-first-logon
      prompt: Select the event that records the intruder's first successful remote interactive logon.
      answer: { type: recordSelection, ref: firstRemoteLogon }
    - id: q-first-action
      prompt: What did the intruder do first after logging on?
      answer:
        type: singleChoice
        ref: firstAction
        options:
          - { id: a, text: Created a new local administrator account }
          - { id: b, text: Checked the account's identity and privileges }
          - { id: c, text: Copied files from a network share }
          - { id: d, text: Cleared the Security event log }
    - id: q-root-cause
      prompt: Which configuration weakness made the intrusion possible?
      answer: { type: misconfiguration, ref: rootCause, choicesFrom: catalog }
    - id: q-technique
      prompt: Which ATT&CK technique best describes the credential attack?
      answer:
        type: singleChoice
        ref: credentialTechnique
        options:
          - { id: t1, text: T1110.001 Password Guessing }
          - { id: t2, text: T1110.003 Password Spraying }
          - { id: t3, text: T1110.004 Credential Stuffing }
          - { id: t4, text: T1110.002 Password Cracking }
    - id: q-lockouts
      prompt: Were the lockouts reported by the office manager caused by the intrusion, by user error, or by both?
      answer: { type: singleChoice, ref: lockoutCause, options: [{ id: i, text: The intrusion }, { id: u, text: User error }, { id: b, text: Both }] }
```

Questions never contain answers. Each `ref` must exist in the answer key (VY1250).

## 7. `kind: AnswerKey`

The answer key is a **template**. After a run, Veyra resolves it against bindings,
provenance, and the written records, and writes `instructor/answer-key.json`
([export and run layout](export-and-run-layout.md)).

```yaml
apiVersion: veyra/v1
kind: AnswerKey
metadata:
  id: veyra.core/rdp-password-spray/answer-key
  scenario: veyra.core/rdp-password-spray
spec:
  answers:
    attackerAddress: { value: "{{ bindings.attacker.address }}" }
    attemptedAccountCount: { value: "{{ steps.spray.outputs.distinctUsernames }}" }
    compromisedAccount: { account: binding:victim }
    firstRemoteLogon:
      record:
        expectation: e-remote-logon
        select: first
    firstAction:
      choice: b
      evidence: { expectation: e-discovery-processes, select: first }
      explanation: "The first process in the session is {{ steps.discovery.outputs.firstCommandLine }}."
    rootCause: { misconfiguration: net.rdp-exposed-to-internet }
    credentialTechnique: { choice: t2 }
    lockoutCause:
      choice: "{{ outcome.lockouts.cause }}"     # resolved: i, u, or b, depending on noise draws
      explanation: "{{ outcome.lockouts.explanation }}"
  timeline:
    include: [spray, initial-access, discovery]
    granularity: step
  instructorNotes: >-
    Expect learners to confuse the spray lockouts with the stale mobile-credential
    lockouts that occur in some seeds. Their records differ in source address, logon type,
    and timing pattern.
```

The resolved answer key contains concrete values and record references both as `RecordId`
and as native coordinates (sink, `Computer`, channel, `EventRecordID` or file and line), so
instructors can find them in any export.

## 8. Scenario families

Every family has at least one scenario and one **benign twin**, a non-malicious
situation with similar telemetry. The twin trains judgment, not just detection.

| Family | Phase | Example scenario (techniques) | Main sources | Benign twin |
|---|---|---|---|---|
| Password spraying | 1 | Exposed RDP spray (T1110.003, T1133) | Security, TS, firewall | Stale mobile credentials causing lockouts |
| Benign false positives | 1 | Administrator runs discovery tools during troubleshooting | Security, Sysmon | — |
| Suspicious credential use | 2 | Service-ticket requests with weak encryption for service accounts (T1558.003), NTLM network logons from a workstation to many servers (T1550.002) | DC Security, Security | Monitoring service authenticating to all servers |
| Lateral movement | 2 | Admin-share copy plus remote service creation (T1021.002, T1569.002), WinRM (T1021.006) | Security, Sysmon, System | Software deployment by the IT team |
| Persistence | 2 | Scheduled task and run key pointing at a surrogate (T1053.005, T1547.001), new local account (T1136.001) | Security, Sysmon, TaskScheduler, evidence | Legitimate updater tasks |
| Privilege escalation | 2 | Group membership change through misdelegated rights (T1098, T1078.002) | DC Security | Help-desk group change through a ticket |
| Staging and exfiltration | 3 | Archive of finance shares, upload to synthetic cloud storage (T1560.001, T1567.002) | Sysmon, proxy, firewall, evidence | Backup job and sanctioned file sharing |
| Ransomware-like activity | 3 | Mass inert file rewriting and renaming, recovery inhibition commands, service stops (T1486, T1490, T1489) | Sysmon, Security, System, evidence | Bulk file migration by a script |
| Insider threat | 3 | Departing employee bulk-downloads client files after hours (T1039, T1567) | Security (5140/5145), proxy, evidence | Employee working late before a deadline |
| Phishing | 3 | Credential-harvest link to a look-alike domain of the fictional company, and a document surrogate whose opening is followed by suspicious child processes (T1566.002, T1566.001, T1204.002) | Mail, proxy, Sysmon | Legitimate vendor invoice email |
| Web application incident | 3 | Enumeration and generic injection probes against the fictional web app, then an inert web-shell surrogate file (T1190, T1505.003) | Web logs, Sysmon, evidence | Authorized vulnerability scan |
| Cloud account compromise | 4 | MFA fatigue, sign-in from an unusual location, inbox rule creation (T1621, T1564.008), OAuth consent (T1528) | Entra, M365 audit, Okta | Travelling employee with a new phone |
| Supply chain | 4 | Build agent pulls a typosquatted package from a synthetic registry, followed by unusual outbound connections (T1195.001) | Endpoint, proxy, CI logs | Planned dependency upgrade |

Technique IDs above are validated against the pinned ATT&CK release when the scenarios are
built.

## 9. Difficulty

The effective difficulty is computed per run and shown in the CLI and GUI:

| Factor | Effect |
|---|---|
| Base (1–5) | Set by the author: 1 Foundational, 2 Developing, 3 Intermediate, 4 Advanced, 5 Expert |
| Noise level (`low`, `realistic`, `high`) | Raises difficulty by up to 1 level as benign-suspicious behaviors increase |
| Sensor posture | Lower visibility raises difficulty when detections remain observable. A posture that makes required expectations unobservable is rejected for that scenario |
| Window length and organization size | More background volume raises difficulty |
| Hints used | Reduces the score, not the difficulty |

## 10. Compilation and validation

`IScenarioCompiler` turns definitions into an executable plan against a generated world:

```csharp
namespace Veyra.Core.Scenarios;

/// <summary>Compiles scenario definitions into executable plans for one world.</summary>
public interface IScenarioCompiler
{
    /// <summary>
    /// Checks compatibility, resolves bindings, applies world modifications to a world
    /// builder, and resolves the timeline into scheduled steps. Deterministic.
    /// </summary>
    OperationResult<ScenarioPlan> Compile(
        ScenarioDefinition definition,
        ScenarioParameterValues parameters,
        WorldSnapshot world,
        RandomStreamKey scenarioStream);
}

/// <summary>A scenario ready to execute: bindings, modifications, and scheduled steps.</summary>
public sealed record ScenarioPlan(
    ScenarioInstanceId Instance,
    ImmutableArray<ResolvedBinding> Bindings,
    ImmutableArray<WorldChange> Modifications,
    ImmutableArray<PlannedStep> Steps,
    ImmutableArray<ExpectationDefinition> Expectations,
    ImmutableArray<DetectionDefinition> Detections);
```

Diagnostics (VY1200–VY1299) include:

| Code | Condition |
|---|---|
| VY1201 | Unknown activity ID |
| VY1202 | Activity parameter fails its schema |
| VY1210 | Unknown binding, step, or parameter reference |
| VY1211 | A selector refers to an unknown attribute |
| VY1220 | Unknown ATT&CK technique for the pinned release |
| VY1221 | Revoked or deprecated technique |
| VY1230 | Timeline cycle, or a `goto` to an unknown step |
| VY1240 | An expectation names a source that no step's actions can produce |
| VY1250 | A question references a missing answer, or an answer is never asked |
| VY1260 | The scenario declares no benign twin and no family exemption |
| VY1270 | A template refers to an unknown path |

At run planning time (VY3xxx): unmet compatibility requirements (with the list of compatible
blueprints), an empty binding with no fallback, or a sensor posture that makes required
expectations unobservable.

## 11. Learner and instructor separation

| Material | Learner bundle | Instructor bundle |
|---|---|---|
| Briefing, objectives, questions, hints | Yes | Yes |
| Generated telemetry and evidence | Yes | Yes |
| Background narrative, timeline, bindings | No | Yes |
| Resolved answer key, provenance, labels | No | Yes |

The GUI hides instructor material unless the user switches to instructor mode. Instructors
who need stronger separation give learners a **learner bundle** of a pre-generated run
rather than the content pack.

## 12. Schema excerpt (JSON Schema 2020-12)

Veyra.Content exports JSON Schemas for all content kinds (`veyra content schema export`). An
excerpt for timeline steps:

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "https://schemas.veyra.invalid/v1/scenario-step.json",
  "title": "Scenario timeline step",
  "type": "object",
  "required": ["id", "activity", "actor", "at"],
  "additionalProperties": false,
  "properties": {
    "id": { "type": "string", "pattern": "^[a-z][a-z0-9-]{1,62}$" },
    "activity": { "type": "string", "pattern": "^(adversary|insider|benign)\\.[a-z0-9.-]+$" },
    "actor": { "type": "string", "pattern": "^binding:[a-zA-Z][a-zA-Z0-9]*$" },
    "at": {
      "oneOf": [
        { "$ref": "#/$defs/dayLocal" },
        { "$ref": "#/$defs/afterStep" },
        { "$ref": "#/$defs/anchorOffset" },
        { "$ref": "#/$defs/whenCondition" }
      ]
    },
    "within": { "type": "string", "pattern": "^step:[a-z][a-z0-9-]*$" },
    "requires": { "type": "object" },
    "with": { "type": "object" },
    "attack": {
      "type": "array",
      "items": { "type": "string", "pattern": "^T[0-9]{4}(\\.[0-9]{3})?$" },
      "uniqueItems": true
    },
    "outcomes": { "type": "object", "additionalProperties": { "$ref": "#/$defs/outcome" } }
  },
  "$defs": {
    "dayLocal": {
      "type": "object",
      "required": ["day", "local"],
      "additionalProperties": false,
      "properties": {
        "day": { "type": "integer", "minimum": 0 },
        "local": { "$ref": "#/$defs/localWindow" }
      }
    },
    "afterStep": {
      "type": "object",
      "required": ["after"],
      "additionalProperties": false,
      "properties": {
        "after": { "type": "string", "pattern": "^step:[a-z][a-z0-9-]*$" },
        "delay": { "$ref": "#/$defs/durationOrDistribution" },
        "local": { "$ref": "#/$defs/localWindow" }
      }
    },
    "anchorOffset": {
      "type": "object",
      "required": ["anchor"],
      "additionalProperties": false,
      "properties": {
        "anchor": { "enum": ["window.start", "window.end"] },
        "offset": { "type": "string" }
      }
    },
    "whenCondition": {
      "type": "object",
      "required": ["when"],
      "additionalProperties": false,
      "properties": { "when": { "type": "object" } }
    },
    "localWindow": {
      "type": "object",
      "properties": {
        "between": {
          "type": "array",
          "items": { "type": "string", "pattern": "^([01][0-9]|2[0-3]):[0-5][0-9]$" },
          "minItems": 2,
          "maxItems": 2
        },
        "calendar": { "enum": ["businessHours", "afterHours", "weekend", "workdays"] }
      },
      "additionalProperties": false
    },
    "durationOrDistribution": {
      "oneOf": [
        { "type": "string", "pattern": "^P(?!$)(\\d+D)?(T(?=\\d)(\\d+H)?(\\d+M)?(\\d+(\\.\\d+)?S)?)?$" },
        { "type": "object", "required": ["dist"] }
      ]
    },
    "outcome": {
      "type": "object",
      "additionalProperties": false,
      "properties": {
        "emit": { "type": "object" },
        "goto": { "type": "string" }
      }
    }
  }
}
```

## 13. Acceptance tests

| ID | Test |
|---|---|
| SD-AT-01 | Every built-in scenario parses, validates with zero diagnostics, and round-trips YAML → DTO → JSON → DTO without loss |
| SD-AT-02 | Each diagnostic in §10 has a fixture that triggers it, with the correct file, line, and column |
| SD-AT-03 | `veyra scenario test` passes every entry of each built-in scenario's test matrix: expectations met or correctly reported as not observable, and detections hit as declared |
| SD-AT-04 | The resolved answer key references existing records, and every question resolves to an answer |
| SD-AT-05 | Binding selection and step timing are identical across runs with the same inputs, and change when only the scenario seed changes |
| SD-AT-06 | Learner bundles contain no instructor material (scanner over bundle contents) |
| SD-AT-07 | Safety lint (VY15xx) passes for every scenario asset |
