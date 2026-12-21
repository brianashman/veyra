#!/usr/bin/env bash
# Regenerates eng/determinism/golden-digests.txt and the export/CLI snapshot baselines after an intended change of generator output.
# Review the diff before committing: every changed digest is a change of canonical output.
set -euo pipefail
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1
dotnet build "${REPO_ROOT}/src/Veyra.Cli" -c Release --nologo -v q
CLI="${REPO_ROOT}/src/Veyra.Cli/bin/Release/net10.0/veyra"
[[ -f "${CLI}" ]] || CLI="${CLI}.exe"
DATA="$(mktemp -d)"
FILE="${REPO_ROOT}/eng/determinism/golden-digests.txt"
{
  grep '^#' "${FILE}"
  for SCENARIO in rdp-password-spray stale-mobile-lockouts admin-discovery-troubleshooting; do
    DIGEST="$("${CLI}" --data-dir "${DATA}" --progress none --output json generate -s "${SCENARIO}" --seed 20260101 --employees 12 --days 7 --warm-up-days 1 --export native:evtx-xml | grep '"canonicalDigest"' | sed -E 's/.*"(sha256:[0-9a-f]+)".*/\1/')"
    echo "${SCENARIO} 20260101 12 7 1 ${DIGEST}"
  done
} > "${FILE}.new"
mv "${FILE}.new" "${FILE}"
rm -rf "${DATA}"
dotnet build "${REPO_ROOT}/tests/Veyra.Tests" -c Release --nologo -v q
VEYRA_ACCEPT_SNAPSHOTS=1 dotnet test --project "${REPO_ROOT}/tests/Veyra.Tests" -c Release --no-build --filter-trait "Category=Snapshot" >/dev/null || true
VEYRA_ACCEPT_SNAPSHOTS=1 dotnet test --project "${REPO_ROOT}/tests/Veyra.Tests" -c Release --no-build --filter-class "*CommandTreeSnapshotTests" >/dev/null || true
cat "${FILE}"
