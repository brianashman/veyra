namespace Veyra.Labs.Environments;

/// <summary>PowerShell remoting over WinRM, switched off and closed off.</summary>
internal static class WindowsRemoting
{
    public static readonly WindowsPart Part = new(
        new()
        {
            ["win_remoting_off"] = """
                Get-NetFirewallRule -Name 'WINRM-HTTP-In-TCP*' | Disable-NetFirewallRule
                Remove-Item WSMan:\localhost\Listener\* -Recurse -Force
                Stop-Service WinRM -Force
                Set-Service WinRM -StartupType Disabled
                """,
        },
        new()
        {
            ["win_remoting_answers"] = "[bool](Test-WSMan -ComputerName localhost)",
            ["win_remoting_automatic"] = "(Get-CimInstance Win32_Service -Filter \"Name='WinRM'\").StartMode -eq 'Auto'",
            ["win_remoting_reachable"] = """
                $profiles = @(Get-NetConnectionProfile | ForEach-Object { "$($_.NetworkCategory)" -replace 'DomainAuthenticated', 'Domain' })
                if (-not $profiles) { $profiles = @('Public') }
                [bool](Get-NetFirewallRule -PolicyStore ActiveStore -Direction Inbound -Enabled True -Action Allow | Where-Object {
                    $r = $_; ("$($r.Profile)" -eq 'Any' -or @($profiles | Where-Object { "$($r.Profile)" -match $_ }).Count) -and (@(($r | Get-NetFirewallPortFilter).LocalPort) -contains '5985') })
                """,
            // Reading these needs the service running; a stopped service fails the check.
            ["win_remoting_safe"] = """
                (Get-Item WSMan:\localhost\Service\Auth\Basic).Value -eq 'false' -and
                (Get-Item WSMan:\localhost\Service\AllowUnencrypted).Value -eq 'false' -and
                (Get-Item WSMan:\localhost\Client\TrustedHosts).Value -ne '*'
                """,
        });
}
