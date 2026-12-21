# Pivot walk: Account lockouts from a stale mobile credential

Posture: `veyra.core/baseline-recommended`. Walk the steps in order from the first observable artifact to the last; record each break as a finding.

## Timeline

| Step | Label | Start (UTC) | End (UTC) | Outcome |
|---|---|---|---|---|
| retries (benign.stale-mobile-credentials) | BenignSuspicious | 2026-03-03T13:18:05.2089314Z | 2026-03-04T23:17:04.3263375Z | success |
| unlock (benign.helpdesk.account-unlock) | Benign | 2026-03-03T16:16:13.8346247Z | 2026-03-04T17:58:06.9116069Z | success |

## Expectations and the records that satisfy them

| Expectation | Source | Status | Count | First record | Last record |
|---|---|---|---|---|---|
| e-failed-validation (step retries) | windows.security | Met | 191 (gte 20) | `r-000000-000022f34e` | `r-000000-000022f52b` |
| e-lockout (step retries) | windows.security | Met | 10 (gte 1) | `r-000000-000022f365` | `r-000000-000022f515` |
| e-unlock (step unlock) | windows.security | Met | 6 (gte 1) | `r-000000-000022f3a6` | `r-000000-000022f4c3` |

## Questions and resolved answers

| Question | Answer | Evidence records |
|---|---|---|
| Which account was locked out repeatedly? | cyrus.iyer |  |
| What is the workstation name that the failing authentications report? | android-a7673dc5ce8b20f3 |  |
| Which internal address do the failing authentications come from? | 10.20.20.134 |  |
| Is this activity malicious? | b | r-000000-000022f365 |
| What configuration problem is behind the lockouts? | identity.stale-mobile-credential |  |
| Which account unlocked the affected account? | it.admin |  |

The records named above are rendered natively under `pivot-records/exports/native/`. Records are identified by `r-<sink>-<sequence>`; the native coordinates are the host, channel and `EventRecordID` (Windows), the `uid` (Zeek) or the line (filterlog).
