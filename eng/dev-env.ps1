# Configures toolchain telemetry opt-out variables for Veyra development (TEL-2).
# Dot-source in PowerShell: . ./eng/dev-env.ps1

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
