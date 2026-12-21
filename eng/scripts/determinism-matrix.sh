#!/usr/bin/env bash
set -euo pipefail

RID="${1:-linux-x64}"
CONFIGURATION="${2:-Release}"

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export TESTINGPLATFORM_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

TEST_PROJECT="${REPO_ROOT}/tests/Veyra.Tests/Veyra.Tests.csproj"
OUTPUT_DIR="${REPO_ROOT}/artifacts/determinism"
mkdir -p "${OUTPUT_DIR}"

CULTURES=("en-US" "tr-TR" "de-DE" "ja-JP")
TIMEZONES=("UTC" "America/New_York" "Asia/Tokyo")
SDK_VERSION="$(dotnet --version)"

RUNS_JSON=""
for culture in "${CULTURES[@]}"; do
  for tz in "${TIMEZONES[@]}"; do
    echo "Determinism run: rid=${RID} culture=${culture} tz=${tz}"
    LC_ALL="${culture}" LANG="${culture}" TZ="${tz}" \
      dotnet test --project "${TEST_PROJECT}" --no-build -c "${CONFIGURATION}" -- --filter-trait "Category=Determinism"
    if [[ -n "${RUNS_JSON}" ]]; then
      RUNS_JSON="${RUNS_JSON},"
    fi
    RUNS_JSON="${RUNS_JSON}{\"culture\":\"${culture}\",\"tz\":\"${tz}\",\"exitCode\":0}"
  done
done

REPORT_PATH="${OUTPUT_DIR}/${RID}.json"
cat > "${REPORT_PATH}" <<EOF
{
  "rid": "${RID}",
  "configuration": "${CONFIGURATION}",
  "sdk": "${SDK_VERSION}",
  "runs": [${RUNS_JSON}]
}
EOF
echo "Wrote determinism matrix report to ${REPORT_PATH}"
