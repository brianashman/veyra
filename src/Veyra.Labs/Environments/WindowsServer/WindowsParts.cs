namespace Veyra.Labs.Environments;

/// <summary>
/// One area of Windows Server problems: its fixed setup scripts and its checks, by name. A new area is one file with
/// one of these, listed below. A check is PowerShell whose last value says whether it holds.
/// </summary>
internal sealed record WindowsPart(Dictionary<string, string> Operations, Dictionary<string, string> Checks);

internal static class WindowsParts
{
    private static readonly WindowsPart[] All =
    [
        WindowsShares.Part, WindowsServices.Part, WindowsDisk.Part, WindowsAudit.Part, WindowsRemoting.Part,
        WindowsWeb.Part, WindowsDns.Part,
    ];

    public static readonly Dictionary<string, string> Operations = All.SelectMany(p => p.Operations).ToDictionary();
    public static readonly Dictionary<string, string> Checks = All.SelectMany(p => p.Checks).ToDictionary();

    /// <summary>A password for accounts made only so that checks can sign in as them. It guards nothing.</summary>
    public const string Password = "Lab-only-Passw0rd!";

    /// <summary>A local account in Users, and in the group if one is named.</summary>
    public static string NewUser(string name, string group = "") =>
        $"""
        if (-not (Get-LocalUser {name} -ErrorAction SilentlyContinue)) {Braced($"New-LocalUser {name} -Password (ConvertTo-SecureString '{Password}' -AsPlainText -Force) -PasswordNeverExpires | Out-Null; Add-LocalGroupMember -SID 'S-1-5-32-545' -Member {name}")}
        {(group.Length == 0 ? "" : $"if (-not (Get-LocalGroup '{group}' -ErrorAction SilentlyContinue)) {Braced($"New-LocalGroup '{group}' | Out-Null")}\nAdd-LocalGroupMember -Group '{group}' -Member {name}")}
        """;

    private static string Braced(string script) => "{ " + script + " }";

    /// <summary>Remembers when the problem was set up, for checks that only count what happened since.</summary>
    public const string Stamp = $"New-Item -ItemType Directory -Force '{WindowsCatalog.DataPath}' | Out-Null; (Get-Date).ToUniversalTime().ToString('o') | Set-Content '{WindowsCatalog.DataPath}\\prepared.txt'";

    public const string Since = $"[datetime]::Parse((Get-Content '{WindowsCatalog.DataPath}\\prepared.txt'), $null, 'RoundtripKind')";
}
