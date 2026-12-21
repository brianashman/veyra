# Configures toolchain telemetry opt-out variables for Veyra development (TEL-2).
# Source in a POSIX shell: . ./eng/dev-env.sh

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export TESTINGPLATFORM_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
