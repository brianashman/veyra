namespace Veyra.Labs.Environments;

/// <summary>Sign-in auditing: what gets written to the Security log, and how much of it is kept.</summary>
internal static class WindowsAudit
{
    // The Logon subcategory, by its GUID because its name is translated.
    private const string Logon = "{0CCE9215-69AE-11D9-BED3-505054503030}";

    public static readonly WindowsPart Part = new(
        new()
        {
            ["win_audit_off"] = $$"""
                auditpol /set /subcategory:'{{Logon}}' /success:disable /failure:disable | Out-Null
                wevtutil sl Security /ms:1052672
                {{WindowsParts.Stamp}}
                """,
        },
        new()
        {
            // Tries a sign-in with a wrong password, then looks for it in the log.
            ["win_audit_failures"] = """
                $name = 'probe' + (Get-Random -Maximum 999999)
                $ErrorActionPreference = 'Continue'
                net use \\127.0.0.1\IPC$ 'wrong-password' /user:$env:COMPUTERNAME\$name 2>&1 | Out-Null
                $ErrorActionPreference = 'Stop'
                Start-Sleep 2
                [bool](Get-WinEvent -FilterHashtable @{ LogName = 'Security'; Id = 4625; StartTime = (Get-Date).AddMinutes(-1) } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match $name })
                """,
            ["win_audit_successes"] = $"(auditpol /get /subcategory:'{Logon}' /r | ConvertFrom-Csv).'Inclusion Setting' -match 'Success'",
            ["win_audit_size"] = "(Get-WinEvent -ListLog Security).MaximumSizeInBytes -ge 67108864",
            ["win_audit_not_cleared"] = $"-not (Get-WinEvent -FilterHashtable @{{ LogName = 'Security'; Id = 1102; StartTime = ({WindowsParts.Since}).ToLocalTime() }} -ErrorAction SilentlyContinue)",
        });
}
