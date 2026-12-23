namespace Veyra.Labs.Environments;

/// <summary>The server is the DNS server for veyra.internal, and a record still points at a machine that was replaced.</summary>
internal static class WindowsDns
{
    private const string Zone = "veyra.internal";

    public static readonly WindowsPart Part = new(
        new()
        {
            ["win_dns_stale"] = $"""
                Install-WindowsFeature DNS -IncludeManagementTools | Out-Null
                Add-DnsServerPrimaryZone -Name '{Zone}' -ZoneFile '{Zone}.dns'
                Add-DnsServerResourceRecordA -ZoneName '{Zone}' -Name intranet -IPv4Address 10.66.1.10 -TimeToLive 01:00:00
                Add-DnsServerResourceRecordA -ZoneName '{Zone}' -Name files -IPv4Address 10.66.1.11
                Add-DnsServerResourceRecordA -ZoneName '{Zone}' -Name db -IPv4Address 10.66.1.12
                Add-DnsServerResourceRecordCName -ZoneName '{Zone}' -Name wiki -HostNameAlias 'intranet.{Zone}.'
                (Get-FileHash "$env:WINDIR\System32\drivers\etc\hosts").Hash | Set-Content '{WindowsCatalog.DataPath}\hosts.hash'
                """,
        },
        new()
        {
            ["win_dns_intranet"] = Answers("intranet", "10.66.1.25"),
            ["win_dns_alias"] = Answers("wiki", "10.66.1.25"),
            ["win_dns_others"] = Answers("files", "10.66.1.11") + " -and " + Answers("db", "10.66.1.12"),
            ["win_dns_hosts"] = $"(Get-FileHash \"$env:WINDIR\\System32\\drivers\\etc\\hosts\").Hash -eq (Get-Content '{WindowsCatalog.DataPath}\\hosts.hash')",
            ["win_dns_no_open_updates"] = $"\"$((Get-DnsServerZone -Name '{Zone}').DynamicUpdate)\" -ne 'NonsecureAndSecure'",
        });

    // Exactly that address and no other: a second record would send half the visitors to the old machine.
    private static string Answers(string name, string address) =>
        $"((@(Resolve-DnsName '{name}.{Zone}' -Type A -Server 127.0.0.1 -DnsOnly | Where-Object {{ $_.Type -eq 'A' }} | ForEach-Object IPAddress) -join ',') -eq '{address}')";
}
