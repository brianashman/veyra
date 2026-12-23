namespace Veyra.Labs.Environments;

/// <summary>Faults around the practice service: the account it signs in with, and something that keeps stopping it.</summary>
internal static class WindowsServices
{
    private const string Name = WindowsCatalog.ServiceName;
    private const string Data = WindowsCatalog.DataPath;

    public static readonly WindowsPart Part = new(
        new()
        {
            // Runs the service as a local account, then changes that account's password without telling the service.
            ["win_service_stale_password"] = $$"""
                $password = '{{WindowsParts.Password}}'
                New-LocalUser svc_inventory -Password (ConvertTo-SecureString $password -AsPlainText -Force) -PasswordNeverExpires -Description 'Runs the inventory API' | Out-Null
                icacls '{{WindowsCatalog.ConfigPath}}' /grant 'svc_inventory:(R)' | Out-Null
                $sid = (Get-LocalUser svc_inventory).SID.Value
                secedit /export /areas USER_RIGHTS /cfg "$env:TEMP\rights.inf" | Out-Null
                $line = @(Get-Content "$env:TEMP\rights.inf" | Where-Object { $_ -like 'SeServiceLogonRight*' })[0]
                Set-Content "$env:TEMP\rights.inf" "[Unicode]`r`nUnicode=yes`r`n[Version]`r`nsignature=`"`$CHICAGO`$`"`r`n[Privilege Rights]`r`n$line,*$sid" -Encoding Unicode
                secedit /configure /db "$env:TEMP\rights.sdb" /cfg "$env:TEMP\rights.inf" /areas USER_RIGHTS | Out-Null
                Remove-Item "$env:TEMP\rights.*"
                Stop-Service {{Name}} -Force
                sc.exe config {{Name}} obj= '.\svc_inventory' password= $password | Out-Null
                Start-Service {{Name}}
                Stop-Service {{Name}} -Force
                Set-LocalUser svc_inventory -Password (ConvertTo-SecureString ('R0tated-' + [guid]::NewGuid()) -AsPlainText -Force)
                try { Start-Service {{Name}} } catch { }
                """,
            // A maintenance job that rightly trims a log, and also stops the service and leaves it stopped.
            ["win_service_maintenance"] = $$"""
                New-Item -ItemType Directory -Force 'C:\VeyraLab\scripts', 'C:\VeyraLab\logs' | Out-Null
                Set-Content 'C:\VeyraLab\scripts\maintenance.ps1' @'
                # Maintenance: keeps the request log short.
                $log = 'C:\VeyraLab\logs\requests.log'
                Stop-Service VeyraInventory -Force
                $keep = Get-Content $log -Tail 100
                Set-Content $log $keep
                Set-Content 'C:\VeyraLab\logs\maintenance-ran.txt' (Get-Date -Format o)
                '@
                Set-Content 'C:\VeyraLab\logs\requests.log' (1..500 | ForEach-Object { "request $_" })
                icacls 'C:\VeyraLab' /inheritance:r /grant '*S-1-5-18:(OI)(CI)(F)' '*S-1-5-32-544:(OI)(CI)(F)' | Out-Null
                $action = New-ScheduledTaskAction -Execute powershell.exe -Argument '-NoProfile -ExecutionPolicy Bypass -File C:\VeyraLab\scripts\maintenance.ps1'
                $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 3)
                Register-ScheduledTask -TaskName 'Veyra Maintenance' -Action $action -Trigger $trigger -User 'SYSTEM' | Out-Null
                Start-ScheduledTask 'Veyra Maintenance'
                for ($i = 0; $i -lt 40 -and (Get-Service {{Name}}).Status -ne 'Stopped'; $i++) { Start-Sleep -Milliseconds 500 }
                """,
        },
        new()
        {
            // Its own virtual account or the account made for it; never SYSTEM or an administrator.
            ["win_service_limited"] = $$"""
                $who = (Get-CimInstance Win32_Service -Filter "Name='{{Name}}'").StartName
                $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { ($_.Name -split '\\')[-1] })
                ($who -eq '{{WindowsCatalog.ServiceAccount}}') -or (($who -split '\\')[-1] -eq 'svc_inventory' -and 'svc_inventory' -notin $admins)
                """,
            // Runs every job made on this server once, and sees that the service is still up afterwards.
            ["win_service_survives_jobs"] = $$"""
                Get-ScheduledTask -TaskPath '\' | Where-Object State -ne 'Disabled' | Where-Object TaskName -like 'Veyra*' | Start-ScheduledTask
                Start-Sleep 6
                (Get-Service {{Name}}).Status -eq 'Running'
                """,
            ["win_maintenance_kept"] = @"
                $t = Get-ScheduledTask -TaskName 'Veyra Maintenance'
                $t.State -ne 'Disabled' -and @($t.Triggers | Where-Object Enabled).Count -gt 0",
            ["win_maintenance_trims"] = @"
                Set-Content 'C:\VeyraLab\logs\requests.log' (1..500 | ForEach-Object { ""request $_"" })
                Start-ScheduledTask 'Veyra Maintenance'
                for ($i = 0; $i -lt 30 -and @(Get-Content 'C:\VeyraLab\logs\requests.log').Count -gt 100; $i++) { Start-Sleep -Milliseconds 500 }
                @(Get-Content 'C:\VeyraLab\logs\requests.log').Count -le 100",
        });
}
