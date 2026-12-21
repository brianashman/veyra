#!/usr/bin/env bash
set -euo pipefail

CHECK=0
if [[ "${1:-}" == "--check" ]]; then
  CHECK=1
fi

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export TESTINGPLATFORM_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

SCHEMAS_DIR="${REPO_ROOT}/schemas"
if [[ ! -d "${SCHEMAS_DIR}" ]]; then
  echo "schemas/ does not exist yet (Phase 0 skeleton; schema export CLI command lands in Phase 1)."
  exit 0
fi

if [[ "${CHECK}" -eq 1 ]]; then
  STATUS="$(git -C "${REPO_ROOT}" status --porcelain -- schemas/)"
  if [[ -n "${STATUS}" ]]; then
    echo "schemas/ has uncommitted changes:" >&2
    echo "${STATUS}" >&2
    exit 1
  fi
  echo "schemas/ is clean."
else
  echo "Phase 0: schema regeneration command is not yet wired in Veyra.Cli (lands in Phase 1)."
fi
