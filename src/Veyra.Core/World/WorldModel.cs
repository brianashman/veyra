using System;
using System.Collections.Immutable;
using System.Linq;
using Veyra.Core.Primitives;
using Veyra.Core.Time;

namespace Veyra.Core.World;

/// <summary>Role of a host in the small-business network.</summary>
internal enum HostRole
{
    DomainController,
    RemoteDesktopHost,
    Workstation,
    Firewall,
    NetworkSensor,
}

/// <summary>Pattern family of an account's password. No password text is ever stored.</summary>
internal enum PasswordPattern
{
    /// <summary>A strong, unique passphrase.</summary>
    Strong,

    /// <summary>A season-and-year pattern, guessable by a spray of that family.</summary>
    SeasonYear,
}

/// <summary>A machine, appliance or sensor.</summary>
internal sealed record WorldHost(
    HostId Id,
    string Name,
    string Fqdn,
    string IpAddress,
    HostRole Role,
    string OsProduct,
    string OsBuild,
    string MacAddress,
    DateOnly InstallDate);

/// <summary>A domain account (person or service).</summary>
internal sealed record WorldAccount(
    AccountId Id,
    string SamAccountName,
    string DisplayName,
    string Sid,
    string Department,
    string Title,
    bool IsAdministrator,
    HostId? Workstation,
    PasswordPattern Password,
    bool HasStaleMobileDevice);

/// <summary>A synthetic external party (adversary hosting or Internet service).</summary>
internal sealed record ExternalDestination(string DomainName, string IpAddress, bool Browsable);

/// <summary>An immutable generated organization.</summary>
internal sealed class WorldModel
{
    public WorldModel(
        string organizationName,
        string netBiosDomain,
        string dnsDomain,
        string publicDomain,
        string domainSid,
        TimeZoneRules timeZone,
        string publicFirewallAddress,
        ImmutableArray<WorldHost> hosts,
        ImmutableArray<WorldAccount> accounts,
        ImmutableArray<ExternalDestination> internet,
        ImmutableArray<string> adversaryAddresses,
        string mobileSubnetPrefix,
        string remoteWorkerAccount,
        string remoteWorkerAddress)
    {
        OrganizationName = organizationName;
        NetBiosDomain = netBiosDomain;
        DnsDomain = dnsDomain;
        PublicDomain = publicDomain;
        DomainSid = domainSid;
        TimeZone = timeZone;
        PublicFirewallAddress = publicFirewallAddress;
        Hosts = hosts;
        Accounts = accounts;
        Internet = internet;
        AdversaryAddresses = adversaryAddresses;
        MobileSubnetPrefix = mobileSubnetPrefix;
        RemoteWorkerAccount = remoteWorkerAccount;
        RemoteWorkerAddress = remoteWorkerAddress;
    }

    public string OrganizationName { get; }

    public string NetBiosDomain { get; }

    public string DnsDomain { get; }

    public string PublicDomain { get; }

    public string DomainSid { get; }

    public TimeZoneRules TimeZone { get; }

    /// <summary>Gets the public address of the edge firewall; RDP is forwarded from it.</summary>
    public string PublicFirewallAddress { get; }

    public ImmutableArray<WorldHost> Hosts { get; }

    public ImmutableArray<WorldAccount> Accounts { get; internal set; }

    public ImmutableArray<ExternalDestination> Internet { get; }

    public ImmutableArray<ExternalDestination> BrowseDestinations => [.. Internet.Where(d => d.Browsable)];

    /// <summary>Gets synthetic adversary-hosting addresses from documentation ranges.</summary>
    public ImmutableArray<string> AdversaryAddresses { get; }

    /// <summary>Gets the Wi-Fi subnet prefix used by employee phones, for example <c>10.20.20.</c>.</summary>
    public string MobileSubnetPrefix { get; }

    /// <summary>Gets the account of an employee who legitimately works through the exposed RDP gateway.</summary>
    public string RemoteWorkerAccount { get; }

    /// <summary>Gets the home ISP address of that employee (documentation range).</summary>
    public string RemoteWorkerAddress { get; }

    /// <summary>Gets the holiday calendar of the organization.</summary>
    public Veyra.Core.Definitions.HolidayCalendar? Holidays { get; init; }

    /// <summary>Gets a value indicating whether the remote desktop port is forwarded from the Internet.</summary>
    public bool RdpExposed { get; set; }

    /// <summary>Gets the blueprint the world was generated from.</summary>
    public Veyra.Core.Definitions.EnvironmentBlueprint? Blueprint { get; init; }

    public WorldHost DomainController => FirstOf(HostRole.DomainController);

    public WorldHost RemoteDesktopHost => FirstOf(HostRole.RemoteDesktopHost);

    public WorldHost Firewall => FirstOf(HostRole.Firewall);

    public WorldHost NetworkSensor => FirstOf(HostRole.NetworkSensor);

    public WorldHost GetHost(HostId id) => Hosts[(int)id.Value];

    public WorldAccount? FindAccount(string samAccountName)
    {
        foreach (WorldAccount account in Accounts)
        {
            if (string.Equals(account.SamAccountName, samAccountName, System.StringComparison.OrdinalIgnoreCase))
            {
                return account;
            }
        }

        return null;
    }

    private WorldHost FirstOf(HostRole role)
    {
        foreach (WorldHost host in Hosts)
        {
            if (host.Role == role)
            {
                return host;
            }
        }

        throw new System.InvalidOperationException($"The world has no host with role {role}.");
    }
}
