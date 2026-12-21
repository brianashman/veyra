# QA-1 realism review package (Phase 1)

**Status: not reviewed.** QA-1 (acceptance criteria P1-4) needs an experienced analyst who did not implement the sources. Nothing in this folder is a pass.
Phase 1 cannot exit, and no source can be labeled *verified* (P1-9), until the reviewer returns the findings form at the end of this file and the thresholds in
[acceptance criteria §5](../../roadmap/acceptance-criteria.md#5-realism-review-rubric-qa-1) are met: **0 Critical, at most 2 Major, at most 10 Minor per source sample**.

## What to review

| Item | Where |
|---|---|
| 200 records per source from the golden run, stratified by event kind and time of day | `samples/golden-rdp-password-spray/exports/native/` (Windows XML per host and channel, `zeek-tsv`, `syslog-file`) |
| The same from a run with a different seed | `samples/other-seed-rdp-password-spray/` |
| Pivot walks for all three scenarios, first observable artifact to last | `samples/pivots/<scenario>/PIVOT-WALK.md` and the rendered records next to it |
| How each sample was chosen | `SELECTION.md` in each run folder; `samples/INDEX.md` lists seeds, sizes and digests |

Regenerate everything with
`dotnet run -c Release --project benchmarks/Veyra.Benchmarks -- review-package --out docs/review/qa-1/samples`
(output is deterministic: 25 employees, 7 days, seeds 20260101 and 20260202, posture `veyra.core/baseline-recommended`).
To review other postures or a larger run: `veyra generate -s <scenario> --seed <n> --posture windows-default|baseline-recommended|verbose-lab`.

## Scenarios (all synthetic; addresses 10.20.0.0/16, 192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24, 198.18.0.0/15; domains `.internal` and `.example`)

| Scenario | Kind | What the data should show | The reviewer decides |
|---|---|---|---|
| `rdp-password-spray` | Malicious | An external address makes ~280 NLA logon attempts over two evenings against about 35 account names, one weak account falls, the actor returns from a second address in the early hours, connects over RDP and runs `whoami /all`, `quser`, `net user /domain`, `net group "Domain Admins" /domain`, `nltest /dclist:`, `ipconfig /all` | Is the spray pace and shape believable? Are firewall, RDS Security, DC 4776 and TerminalServices records consistent with each other? |
| `stale-mobile-lockouts` | Benign twin | One internal phone retries an old password every 4 to 9 minutes for 10 hours on two days, the account locks repeatedly, the help desk unlocks it three times a day | Does it look different from the spray for the right reasons (internal source, one account, steady pace)? |
| `admin-discovery-troubleshooting` | Benign false positive | The IT administrator connects over RDP from their own workstation in business hours and runs the same discovery family | Would an analyst be able to tell it from the spray's discovery by context alone? |

## Per-source questions

Sources, versions and the verification items they block are in [telemetry sources §10](../../specifications/telemetry-sources.md#10-realism-verification-register).
Field sets, event versions and message formats were written from public documentation **without a reference system**; every VR item below is Open.

| Source | Check | VR items |
|---|---|---|
| `windows.security` | Field set, order and `Version` of 4608, 4624, 4625, 4634, 4647, 4672, 4688, 4740, 4767, 4768, 4771, 4776; `Status`/`SubStatus` per failure cause; `LogonType`, `LogonProcessName`, `AuthenticationPackageName`, `KeyLength`, `LmPackageName`; 4672 privilege list; 4688 `TokenElevationType`; plausible `EventRecordID` sizes; NLA sequence 4624 type 3 then type 10 | VR-001, 002, 003, 004, 005, 006, 007, 008, 009, 011 |
| `windows.sysmon` | EID 1, 5, 22 field sets and versions, `Hashes`, `LogonGuid`/`ProcessGuid` structure, `QueryResults`, which DNS lookups EID 22 records, `RuleName` | VR-013, 014, 015, 018, 023, 024, 025 |
| `windows.terminalservices` | RCM 261 and 1149, LSM 21, 22, 23, 24 sequence, fields and session IDs | VR-026 |
| `windows.system` | The few events present (6005, 6006, 12, 13): fields, ordering around reboots, provider names | VR-011, 030 |
| `dns.zeek` | `dns.log` fields and types for the pinned Zeek release, `uid` format, `rtt`, `TTLs`, `AAAA` handling, timestamp-at-query versus written-at-reply ordering | VR-032 |
| `firewall.pfsense` | `filterlog` CSV fields for TCP IPv4, rule numbers and tracker IDs, what a port-forwarded pass shows (external or internal address), device-local time in RFC 3164 | VR-035 |

Cross-source: host clocks are skewed by up to about 2 s (domain controller 0). The same events appear on different hosts at slightly different times; check that
no effect precedes its cause beyond that skew, and that the firewall pass, the 4625/4624 and the TerminalServices records line up on the same RDS host.

Realism tells to check explicitly: repeated values and visible patterns; perfect clocks and identical timing; missing background activity; identical behavior across users;
names that look generated; impossible host or role combinations; unrealistic paths and versions; noise that is random instead of caused.

## Weaknesses found while preparing this package (self-assessment, not a review; please confirm or reclassify)

| Area | Observation | Likely severity |
|---|---|---|
| DC Security volume | A domain controller logs only 4608, 4768, 4771 and 4776. Real DCs also log many 4624/4634 network logons (machine accounts, shares), 4769 service tickets and 4672 | Major (missing background activity, volume ratios) |
| System log | Four events per host per week (6005, 6006, 12, 13). No Service Control Manager, Time-Service or Kernel-General activity | Major (missing background activity) |
| Zeek DNS | Only `A` and `AAAA` queries with `NOERROR`; no `NXDOMAIN`, `PTR`, `SRV` or `TXT`; about 150 lookups per employee-day, all drawn from 40 browse names plus 4 platform names | Major |
| Sysmon | Only EID 1, 5, 22; no network connections (EID 3) or file events; none on workstations in the baseline posture | Minor to Major |
| Windows logon variants | No split-token 4624 pairs for administrators, no NPS/Wi-Fi path for the phone, no 4769/4770 | Minor |
| Name and data pools | 100 given names, 100 surnames, 40 browse destinations, uniform weights (no frequency evidence); names may look generated | Minor |
| Provider GUIDs, keywords, task numbers, Sysmon versions | Written from memory of public documentation | Unknown until checked against a reference system |

## Findings form

For each source: reviewer name and date, sample files reviewed, Critical / Major / Minor counts, one line per finding (record id, field, what is wrong, what a real
record looks like), and for each pivot walk whether every hop resolves. Return as `docs/review/qa-1/findings-<source>.md`; fixes and re-review follow before Phase 1 exits.
