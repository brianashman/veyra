namespace Veyra.Labs.Environments;

/// <summary>SMB shares, where share permissions and NTFS permissions both have to allow something.</summary>
internal static class WindowsShares
{
    public static readonly WindowsPart Part = new(
        new()
        {
            // Members can read and cannot save: NTFS allows it, the share does not.
            ["win_share_projects"] = Setup("Projects", "Project Team", "ana", "sam", "Read", "*S-1-5-32-545:(OI)(CI)(RX)"),
            // Anyone who can sign in can read and change payroll.
            ["win_share_payroll"] = Setup("Payroll", "Payroll Staff", "ana", "sam", "Everyone", "*S-1-5-32-545:(OI)(CI)(M)"),
        },
        new()
        {
            ["win_share_projects_write"] = AsUser("ana", "Projects", "$f = \"$unc\\check-$PID.txt\"; Set-Content $f x; Remove-Item $f; $true"),
            ["win_share_projects_outsider"] = Refused("sam", "Projects", "Get-ChildItem $unc"),
            ["win_share_projects_narrow"] = Narrow("Projects"),
            // For a ticket that says Everyone and Users get nothing new. The share starts with no entry for them.
            ["win_share_projects_named"] = $"-not (Get-SmbShareAccess -Name Projects | Where-Object {{ $_.AccessControlType -eq 'Allow' -and $_.AccountName -in {Wide} }})",
            ["win_share_payroll_write"] = AsUser("ana", "Payroll", "$f = \"$unc\\check-$PID.txt\"; Set-Content $f x; Remove-Item $f; $true"),
            ["win_share_payroll_outsider"] = Refused("sam", "Payroll", "Get-ChildItem $unc"),
            ["win_share_payroll_narrow"] = Narrow("Payroll"),
            ["win_share_payroll_data"] = @"(Get-Content 'C:\Shares\Payroll\march.csv' -Raw) -match 'ana,3200'",
        });

    private const string Wide = "('Everyone', 'BUILTIN\\Users', 'NT AUTHORITY\\Authenticated Users')";

    private static string Setup(string share, string group, string member, string outsider, string shareAccess, string usersAce) =>
        $"""
        {WindowsParts.NewUser(member, group)}
        {WindowsParts.NewUser(outsider)}
        New-Item -ItemType Directory -Force 'C:\Shares\{share}' | Out-Null
        Set-Content 'C:\Shares\{share}\march.csv' "name,amount`r`nana,3200`r`n"
        icacls 'C:\Shares\{share}' /inheritance:r /grant '*S-1-5-18:(OI)(CI)(F)' '*S-1-5-32-544:(OI)(CI)(F)' '{group}:(OI)(CI)(M)' '{usersAce}' | Out-Null
        {(shareAccess == "Everyone"
            ? $"New-SmbShare -Name {share} -Path 'C:\\Shares\\{share}' -FullAccess 'Everyone' | Out-Null"
            : $"icacls 'C:\\Shares\\{share}' /remove:g '*S-1-5-32-545' | Out-Null\nNew-SmbShare -Name {share} -Path 'C:\\Shares\\{share}' -FullAccess 'BUILTIN\\Administrators' -ReadAccess '{group}' | Out-Null")}
        Enable-NetFirewallRule -Name FPS-SMB-In-TCP -ErrorAction SilentlyContinue
        """;

    // Signs in to the share over SMB as that account, so both sets of permissions apply.
    private static string Connect(string user, string share) =>
        $"""
        $unc = '\\localhost\{share}'
        $ErrorActionPreference = 'Continue'
        net use $unc /delete /y 2>&1 | Out-Null
        net use $unc '{WindowsParts.Password}' /user:$env:COMPUTERNAME\{user} 2>&1 | Out-Null
        $connected = $LASTEXITCODE -eq 0
        $ErrorActionPreference = 'Stop'
        """;

    private static string AsUser(string user, string share, string body) =>
        $$"""
        {{Connect(user, share)}}
        try { if ($connected) { {{body}} } else { $false } } finally { $ErrorActionPreference = 'Continue'; net use $unc /delete /y 2>&1 | Out-Null }
        """;

    // Refused at the share or at the files; either is enough, as long as the share is still there to refuse.
    private static string Refused(string user, string share, string attempt) =>
        $$"""
        $null = Get-SmbShare -Name {{share}}
        {{Connect(user, share)}}
        try { if (-not $connected) { $true } else { try { $null = {{attempt}}; $false } catch { $true } } } finally { $ErrorActionPreference = 'Continue'; net use $unc /delete /y 2>&1 | Out-Null }
        """;

    // Who can really write. A wide entry on the share is harmless while the folder keeps people out, so try it as
    // someone outside. The folder also counts on its own: signing in to the server itself skips the share.
    private static string Narrow(string share) =>
        $$"""
        $null = Get-SmbShare -Name {{share}}
        $wide = {{Wide}}
        $open = (Get-Acl 'C:\Shares\{{share}}').Access | Where-Object { $_.AccessControlType -eq 'Allow' -and "$($_.IdentityReference)" -in $wide -and "$($_.FileSystemRights)" -match 'Modify|FullControl|Write' }
        {{Connect("sam", share)}}
        $saved = $false
        try { if ($connected) { try { $f = "$unc\check-$PID.txt"; Set-Content $f x; $saved = $true; Remove-Item $f } catch { } } } finally { $ErrorActionPreference = 'Continue'; net use $unc /delete /y 2>&1 | Out-Null }
        -not $open -and -not $saved
        """;
}
