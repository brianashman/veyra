using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Text;
using Veyra.Core.Time;
using Veyra.Core.World;

namespace Veyra.Core.Environment;

/// <summary>
/// Generates a world from an <see cref="EnvironmentBlueprint"/>: one site, a domain controller, a remote desktop host, network appliances and one
/// workstation per employee. Names, versions, addresses and misconfigurations all come from content; this class only samples them.
/// </summary>
internal static class SmallBusinessGenerator
{
    /// <summary>Gets the time zone rules of a blueprint's site.</summary>
    public static TimeZoneRules TimeZoneOf(ContentModelParts parts, string blueprintId)
    {
        EnvironmentBlueprint blueprint = Blueprint(parts, blueprintId);
        TimeZoneEntry zone = parts.TimeZones[blueprint.TimeZoneId];
        return TimeZoneRules.FromPosix(new TimeZoneId(zone.Id), zone.Posix);
    }

    public static EnvironmentBlueprint Blueprint(ContentModelParts parts, string blueprintId)
        => parts.Blueprints.TryGetValue(blueprintId, out EnvironmentBlueprint? blueprint) ? blueprint : throw new ArgumentException("Unknown blueprint: " + blueprintId, nameof(blueprintId));

    /// <summary>Generates a world for <paramref name="seed"/> with <paramref name="employees"/> people, installed relative to <paramref name="windowStart"/>.</summary>
    public static WorldModel Generate(ulong seed, int employees, ContentModelParts parts, string blueprintId, SimInstant windowStart)
    {
        EnvironmentBlueprint blueprint = Blueprint(parts, blueprintId);
        ArgumentOutOfRangeException.ThrowIfLessThan(employees, blueprint.EmployeesMin);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(employees, blueprint.EmployeesMax);
        var random = DeterministicRandom.Open(RandomStreamKey.Root(seed) / "world" / "small-business");
        DatasetTables data = parts.Datasets;
        WeightedTable Table(string key) => data.Weighted[blueprint.Datasets[key]];
        ImmutableArray<string> List(string key) => data.Lists[blueprint.Datasets[key]];

        TimeZoneEntry zoneEntry = parts.TimeZones[blueprint.TimeZoneId];
        var zone = TimeZoneRules.FromPosix(new TimeZoneId(zoneEntry.Id), zoneEntry.Posix);
        var windowDate = DateOnly.FromDateTime(windowStart.ToDateTimeUtc());

        string prefix = Table("organizationPrefixes").Sample(random);
        string suffix = Table("organizationSuffixes").Sample(random);
        string name = prefix + " " + suffix;
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["slug"] = prefix.ToLowerInvariant(),
            ["netbios"] = prefix.ToUpperInvariant(),
            ["org3"] = prefix[..3].ToUpperInvariant(),
        };
        string slug = tokens["slug"];
        string domain = NamePattern.Apply(blueprint.DomainPattern, tokens);

        string domainSid = string.Create(
            CultureInfo.InvariantCulture,
            $"S-1-5-21-{random.NextInt64(1_000_000_000, 4_000_000_000)}-{random.NextInt64(1_000_000_000, 4_000_000_000)}-{random.NextInt64(1_000_000_000, 4_000_000_000)}");

        List<WorldHost> hosts = [];
        foreach (HostBlueprint server in blueprint.Servers)
        {
            (string os, string build, DateOnly installed) = PickOs(parts, blueprint, server.OsCatalog, server.OsRecency, windowDate, random);
            string hostName = NamePattern.Apply(server.NamePattern, tokens);
            hosts.Add(new WorldHost(new HostId((uint)hosts.Count), hostName, hostName + "." + domain, server.Address, server.Role, os, build, RandomMac(random), installed));
        }

        foreach (HostBlueprint device in blueprint.NetworkDevices)
        {
            string hostName = NamePattern.Apply(device.NamePattern, tokens);
            string fqdn = device.Role == HostRole.Firewall ? hostName + "." + slug + ".internal" : hostName + "." + domain;
            hosts.Add(new WorldHost(new HostId((uint)hosts.Count), hostName, fqdn, device.Address, device.Role, device.Product ?? string.Empty, device.Build ?? string.Empty, RandomMac(random), windowDate.AddYears(-3)));
        }

        List<WorldAccount> accounts = [];
        HashSet<string> usedSam = new(StringComparer.OrdinalIgnoreCase);
        uint nextRid = 1105;
        for (int i = 0; i < employees; i++)
        {
            string first;
            string last;
            string sam;
            do
            {
                first = Table("givenNames").Sample(random);
                last = Table("surnames").Sample(random);
                tokens["first"] = first;
                tokens["last"] = last;
                sam = NamePattern.Apply(blueprint.UserNamePattern, tokens).ToLowerInvariant();
            }
            while (!usedSam.Add(sam));

            tokens["seq4"] = (i + 1).ToString("D4", CultureInfo.InvariantCulture);
            string wsName = NamePattern.Apply(blueprint.WorkstationNamePattern, tokens);
            (string os, string build, DateOnly installed) = PickOs(parts, blueprint, blueprint.WorkstationOsCatalog, blueprint.WorkstationOsRecency, windowDate, random);
            HostId workstation = new((uint)hosts.Count);
            hosts.Add(new WorldHost(workstation, wsName, wsName + "." + domain, WorkstationAddress(blueprint.Network, i), HostRole.Workstation, os, build, RandomMac(random), installed));

            bool admin = i == 0;
            accounts.Add(new WorldAccount(
                new AccountId((uint)accounts.Count),
                admin ? "it.admin" : sam,
                admin ? "IT Administrator" : first + " " + last,
                domainSid + "-" + nextRid.ToString(CultureInfo.InvariantCulture),
                admin ? "IT" : Table("departments").Sample(random),
                admin ? "IT Administrator" : Table("jobTitles").Sample(random),
                admin,
                workstation,
                PasswordPattern.Strong,
                HasStaleMobileDevice: false));
            nextRid += (uint)random.NextInt32(1, 4);
        }

        // Misconfigurations declared by the blueprint.
        List<WorldAccount> finalAccounts = new(accounts);
        bool rdpExposed = false;
        foreach (MisconfigurationSpec spec in blueprint.Misconfigurations)
        {
            switch (spec.Kind)
            {
                case "identity.weak-password-pattern":
                    {
                        int count = Math.Max(1, (int)Math.Round(spec.Share * employees, MidpointRounding.AwayFromZero));
                        for (int k = 0; k < count; k++)
                        {
                            int index = 1 + random.NextInt32(0, employees - 1);
                            finalAccounts[index] = finalAccounts[index] with { Password = PasswordPattern.SeasonYear };
                        }

                        break;
                    }

                case "identity.stale-mobile-credential":
                    for (int k = 0; k < spec.Count; k++)
                    {
                        int staleIndex;
                        do
                        {
                            staleIndex = 1 + random.NextInt32(0, employees - 1);
                        }
                        while (finalAccounts[staleIndex].Password == PasswordPattern.SeasonYear || finalAccounts[staleIndex].HasStaleMobileDevice);

                        finalAccounts[staleIndex] = finalAccounts[staleIndex] with { HasStaleMobileDevice = true };
                    }

                    break;
                case "net.rdp-exposed-to-internet":
                    rdpExposed = random.NextBoolean(spec.Probability);
                    break;
            }
        }

        NetworkPlan network = blueprint.Network;
        string Address(string prefixText, int min, int max) => prefixText + random.NextInt32(min, max + 1).ToString(CultureInfo.InvariantCulture);
        string Internet() => string.Create(CultureInfo.InvariantCulture, $"{network.InternetPrefixA}{random.NextInt32(0, 255)}.{random.NextInt32(1, 255)}");

        List<ExternalDestination> internet = [];
        foreach (string destination in List("internetDestinations"))
        {
            internet.Add(new ExternalDestination(destination, Internet(), Browsable: true));
        }

        foreach (string endpoint in List("platformEndpoints"))
        {
            internet.Add(new ExternalDestination(endpoint, Internet(), Browsable: false));
        }

        ImmutableArray<string> adversary = [Address(network.AdversaryPrefix, 2, 249), Address(network.AdversaryPrefix, 2, 249)];
        string publicAddress = Address(network.PublicFirewallPrefix, network.PublicFirewallMin, network.PublicFirewallMax);
        string remoteWorker = finalAccounts[1 + random.NextInt32(0, employees - 1)].SamAccountName;
        string remoteAddress = Address(network.RemoteWorkerPrefix, network.RemoteWorkerMin, network.RemoteWorkerMax);

        return new WorldModel(
            name,
            tokens["netbios"],
            domain,
            slug + ".example",
            domainSid,
            zone,
            publicAddress,
            [.. hosts],
            [.. finalAccounts],
            [.. internet],
            adversary,
            network.MobilePrefix,
            remoteWorker,
            remoteAddress)
        {
            Holidays = parts.Holidays[blueprint.HolidayCalendarId],
            RdpExposed = rdpExposed,
            Blueprint = blueprint,
        };
    }

    /// <summary>Addresses start at the plan's first host and continue into the next /24 when a subnet is full (large organizations).</summary>
    private static string WorkstationAddress(NetworkPlan network, int index)
    {
        int slot = network.WorkstationFirstHost + index - 1;
        int subnet = slot / 253;
        int host = (slot % 253) + 1;
        string[] octets = network.WorkstationPrefix.TrimEnd('.').Split('.');
        int third = int.Parse(octets[2], CultureInfo.InvariantCulture) + subnet;
        return string.Create(CultureInfo.InvariantCulture, $"{octets[0]}.{octets[1]}.{third}.{host}");
    }

    private static (string Os, string Build, DateOnly Installed) PickOs(ContentModelParts parts, EnvironmentBlueprint blueprint, string catalogId, double recency, DateOnly windowDate, DeterministicRandom random)
    {
        OsBuildCatalog catalog = parts.OsCatalogs[catalogId];
        double ageDays = Math.Max(30, blueprint.InstallAgeDays.Sample(random));
        DateOnly installed = windowDate.AddDays(-(int)ageDays);
        DateOnly earliest = catalog.Entries[0].ReleasedOn;
        foreach (OsBuildEntry entry in catalog.Entries)
        {
            if (entry.ReleasedOn < earliest)
            {
                earliest = entry.ReleasedOn;
            }
        }

        // A host cannot have been installed before its first possible OS existed.
        if (installed < earliest)
        {
            installed = earliest;
        }

        OsBuildEntry pick = catalog.Pick(installed, recency, random);
        string edition = pick.Editions[random.NextInt32(0, pick.Editions.Length)];
        string os = pick.Product.Contains("Server", StringComparison.Ordinal) ? pick.Product + " " + edition : pick.Product + " " + edition + " " + pick.DisplayVersion;
        return (os, "10.0." + pick.Build.ToString(CultureInfo.InvariantCulture), installed);
    }

    private static string RandomMac(DeterministicRandom random)
    {
        // Locally administered unicast addresses (virtual machines): second hex digit is 2, 6, A or E.
        var builder = new StringBuilder();
        Span<byte> bytes = stackalloc byte[6];
        random.NextBytes(bytes);
        bytes[0] = (byte)((bytes[0] & 0xFC) | 0x02);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(':');
            }

            builder.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
