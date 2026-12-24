namespace Veyra.Labs.Environments;

/// <summary>A full data volume. It is a small virtual disk file inside the lab VM, so filling it harms nothing.</summary>
internal static class WindowsDisk
{
    public static readonly WindowsPart Part = new(
        new()
        {
            ["win_disk_full"] = $$"""
                New-Item -ItemType Directory -Force 'C:\VeyraLab\disks', 'C:\VeyraLab\scripts' | Out-Null
                Set-Content "$env:TEMP\disk.txt" "create vdisk file=C:\VeyraLab\disks\data.vhdx maximum=400 type=expandable`r`nattach vdisk`r`ncreate partition primary`r`nformat fs=ntfs label=Data quick`r`nassign letter=V" -Encoding ascii
                diskpart /s "$env:TEMP\disk.txt" | Out-Null
                for ($i = 0; $i -lt 40 -and -not (Test-Path 'V:\'); $i++) { Start-Sleep -Milliseconds 500 }
                # Attached again after a restart, as a real disk would be.
                Set-Content 'C:\VeyraLab\scripts\attach.txt' "select vdisk file=C:\VeyraLab\disks\data.vhdx`r`nattach vdisk" -Encoding ascii
                Register-ScheduledTask -TaskName 'Attach data disk' -TaskPath '\Lab\' -Action (New-ScheduledTaskAction -Execute diskpart.exe -Argument '/s C:\VeyraLab\scripts\attach.txt') -Trigger (New-ScheduledTaskTrigger -AtStartup) -User SYSTEM | Out-Null
                New-Item -ItemType Directory -Force 'V:\Orders', 'V:\Logs', 'V:\Audit' | Out-Null
                Set-Content 'V:\Orders\orders.db' (1..2000 | ForEach-Object { "order,$_" })
                (Get-FileHash 'V:\Orders\orders.db').Hash | Set-Content '{{WindowsCatalog.DataPath}}\orders.hash'
                fsutil file createnew 'V:\Audit\audit-2026.log' 20971520 | Out-Null
                foreach ($age in 45, 38, 31, 24, 17) {
                    $f = "V:\Logs\app-$((Get-Date).AddDays(-$age).ToString('yyyy-MM-dd')).log"
                    fsutil file createnew $f 62914560 | Out-Null
                    (Get-Item $f).LastWriteTime = (Get-Date).AddDays(-$age)
                }
                $today = "V:\Logs\app-$((Get-Date).ToString('yyyy-MM-dd')).log"
                Set-Content $today 'service started'
                $free = (Get-PSDrive V).Free
                fsutil file createnew 'V:\Logs\app-debug.log' ($free - 1048576) | Out-Null
                (Get-Item 'V:\Logs\app-debug.log').LastWriteTime = (Get-Date).AddDays(-16)
                Set-Content 'C:\VeyraLab\scripts\cleanup.ps1' 'Get-ChildItem V:\Logs -Filter *.log | Where-Object LastWriteTime -lt (Get-Date).AddDays(-14) | Remove-Item'
                Register-ScheduledTask -TaskName 'Veyra Log Cleanup' -Action (New-ScheduledTaskAction -Execute powershell.exe -Argument '-NoProfile -ExecutionPolicy Bypass -File C:\VeyraLab\scripts\cleanup.ps1') -Trigger (New-ScheduledTaskTrigger -Daily -At 1am) -User SYSTEM | Out-Null
                Disable-ScheduledTask -TaskName 'Veyra Log Cleanup' | Out-Null
                """,
        },
        new()
        {
            ["win_disk_space"] = "$d = Get-PSDrive V; $d.Free / ($d.Free + $d.Used) -ge 0.5",
            ["win_disk_orders"] = $"(Get-FileHash 'V:\\Orders\\orders.db').Hash -eq (Get-Content '{WindowsCatalog.DataPath}\\orders.hash')",
            ["win_disk_audit"] = @"(Get-Item 'V:\Audit\audit-2026.log').Length -eq 20971520",
            // The newest dated log, whichever day the problem was set up on.
            ["win_disk_today"] = @"[bool](Get-ChildItem 'V:\Logs' -Filter 'app-????-??-??.log' | Where-Object LastWriteTime -gt (Get-Date).AddDays(-7))",
            ["win_disk_cleanup_on"] = @"
                $t = Get-ScheduledTask -TaskName 'Veyra Log Cleanup'
                $t.State -ne 'Disabled' -and @($t.Triggers | Where-Object Enabled).Count -gt 0",
        });
}
