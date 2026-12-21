#!/usr/bin/env bash
set -euo pipefail

RID="${1:-linux-x64}"
CONFIGURATION="${2:-Release}"
PROJECT_PATH="${3:-src/Veyra.Cli/Veyra.Cli.csproj}"
WARMUP_RUNS="${WARMUP_RUNS:-3}"
MEASURE_RUNS="${MEASURE_RUNS:-20}"

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export TESTINGPLATFORM_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

OUTPUT_DIR="${REPO_ROOT}/artifacts/aot/${RID}"
rm -rf "${OUTPUT_DIR}"
mkdir -p "${OUTPUT_DIR}"

SDK_VERSION="$(dotnet --version)"
echo "Restoring in locked mode: ${PROJECT_PATH}"
dotnet restore "${REPO_ROOT}/${PROJECT_PATH}" --locked-mode

echo "Publishing Native AOT binary: ${PROJECT_PATH} (${RID}, ${CONFIGURATION})"
dotnet publish "${REPO_ROOT}/${PROJECT_PATH}" \
  -c "${CONFIGURATION}" \
  -r "${RID}" \
  --no-restore \
  -p:PublishAot=true \
  -p:TrimmerSingleWarn=false \
  -o "${OUTPUT_DIR}"

if [[ "${RID}" == win-* ]]; then
  EXE_NAME="veyra.exe"
else
  EXE_NAME="veyra"
fi

BINARY_PATH="${OUTPUT_DIR}/${EXE_NAME}"
if [[ ! -f "${BINARY_PATH}" ]]; then
  echo "Expected published binary not found at ${BINARY_PATH}." >&2
  exit 1
fi

BINARY_BYTES="$(wc -c < "${BINARY_PATH}" | tr -d ' ')"

for ((i = 1; i <= WARMUP_RUNS; i++)); do
  "${BINARY_PATH}" version >/dev/null
done

SMOKE_DATA="${OUTPUT_DIR}/smoke-data"
"${BINARY_PATH}" --data-dir "${SMOKE_DATA}" generate -s admin-discovery-troubleshooting --days 3 --employees 8 --warm-up-days 0 --seed 1 --bundle learner >/dev/null
"${BINARY_PATH}" --data-dir "${SMOKE_DATA}" validate last >/dev/null
rm -rf "${SMOKE_DATA}"

# Determinism (QA-2): the Native AOT binary must reproduce the pinned canonical digests.
while read -r SCENARIO SEED EMPLOYEES DAYS WARMUP EXPECTED; do
  [[ -z "${SCENARIO}" || "${SCENARIO}" == \#* ]] && continue
  DET_DATA="${OUTPUT_DIR}/determinism-data"
  ACTUAL="$("${BINARY_PATH}" --data-dir "${DET_DATA}" --output json --progress none generate -s "${SCENARIO}" --seed "${SEED}" --employees "${EMPLOYEES}" --days "${DAYS}" --warm-up-days "${WARMUP}" --export native:evtx-xml | grep '"canonicalDigest"' | sed -E 's/.*"(sha256:[0-9a-f]+)".*/\1/')"
  if [[ "${ACTUAL}" != "${EXPECTED}" ]]; then
    echo "Determinism check failed for ${SCENARIO}: expected ${EXPECTED} but got ${ACTUAL}." >&2
    exit 1
  fi
  rm -rf "${DET_DATA}"
done < "${REPO_ROOT}/eng/determinism/golden-digests.txt"

SAMPLES_FILE="$(mktemp)"
trap 'rm -f "${SAMPLES_FILE}"' EXIT

for ((i = 1; i <= MEASURE_RUNS; i++)); do
  START_NS="$(date +%s%N 2>/dev/null || true)"
  if [[ -n "${START_NS}" && "${START_NS}" =~ ^[0-9]+$ ]]; then
    "${BINARY_PATH}" version >/dev/null
    END_NS="$(date +%s%N)"
    ELAPSED_MS="$(awk -v s="${START_NS}" -v e="${END_NS}" 'BEGIN { printf "%.2f", (e - s) / 1000000.0 }')"
  else
    "${BINARY_PATH}" version >/dev/null
    ELAPSED_MS="n/a"
  fi
  echo "${ELAPSED_MS}" >> "${SAMPLES_FILE}"
done

if grep -q 'n/a' "${SAMPLES_FILE}"; then
  MEDIAN_MS="n/a"
else
  MEDIAN_MS="$(sort -n "${SAMPLES_FILE}" | awk '{ a[NR] = $1 } END { if (NR % 2 == 1) print a[(NR + 1) / 2]; else printf "%.2f\n", (a[NR / 2] + a[NR / 2 + 1]) / 2.0 }')"
fi

SUMMARY_PATH="${OUTPUT_DIR}/summary.txt"
cat > "${SUMMARY_PATH}" <<EOF
rid: ${RID}
sdk: ${SDK_VERSION}
configuration: ${CONFIGURATION}
project: ${PROJECT_PATH}
binary: ${EXE_NAME}
binary_bytes: ${BINARY_BYTES}
cold_start_median_ms: ${MEDIAN_MS}
samples: ${MEASURE_RUNS}
phase1_smoke: passed (version, generate, validate, golden digests)
EOF

cat "${SUMMARY_PATH}"
