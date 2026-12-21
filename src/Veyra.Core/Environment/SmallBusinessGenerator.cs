using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Time;
using Veyra.Core.World;

namespace Veyra.Core.Environment;

/// <summary>
/// Generates the Phase 1 <c>small-business</c> blueprint: one site, one domain controller, one
/// remote desktop host exposed through a port forward, and one workstation per employee.
/// </summary>
internal static class SmallBusinessGenerator
{
    public static readonly TimeZoneRules HeadquartersTimeZone = TimeZoneRules.FromPosix(new TimeZoneId("America/Chicago"), "CST6CDT,M3.2.0,M11.1.0");

    private static readonly string[] _firstNames =
    [
        "Maria", "James", "Priya", "Daniel", "Aisha", "Thomas", "Elena", "Marcus", "Sofia", "Kevin",
        "Hannah", "Omar", "Rachel", "Victor", "Grace", "Andre", "Linh", "Patrick", "Naomi", "Samuel",
        "Isabel", "Derek", "Fatima", "Colin", "Yuki", "Ahmed", "Claire", "Raj", "Beatrice", "Tomas",
        "Alicia", "Jonas", "Mei", "Brandon", "Amara", "Luis", "Olivia", "Hugo", "Dina", "Felix",
        "Nadia", "Trevor", "Ingrid", "Caleb", "Rosa", "Dmitri", "Leah", "Anton", "Camille", "Wesley",
    ];

    private static readonly string[] _lastNames =
    [
        "Lopez", "Whitaker", "Raman", "Okafor", "Brennan", "Castillo", "Novak", "Hughes", "Lindqvist", "Tanaka",
        "Mbeki", "Foster", "Haddad", "Petrov", "Sullivan", "Ibarra", "Nguyen", "Kowalski", "Adeyemi", "Fischer",
        "Moreau", "Delgado", "Ashworth", "Kaplan", "Reyes", "Sorensen", "Bianchi", "Oyelaran", "Pruitt", "Varga",
        "Mendoza", "Halloran", "Chaudhry", "Dubois", "Eriksen", "Navarro", "Quigley", "Rosen", "Takahashi", "Underhill",
    ];

    private static readonly string[] _orgPrefix = ["Harbor", "Cedar", "Summit", "Lakeshore", "Maple", "Granite", "Willow", "Copper", "Juniper", "Alder"];

    private static readonly string[] _orgSuffix = ["Dental Partners", "Accounting Group", "Design Studio", "Engineering Associates", "Insurance Agency", "Veterinary Clinic"];

    private static readonly string[] _departments = ["Operations", "Finance", "Sales", "Design", "Administration", "Support"];

    private static readonly string[] _titles =
    [
        "Office Manager", "Accountant", "Account Executive", "Designer", "Coordinator", "Support Specialist", "Analyst", "Associate",
    ];

    private static readonly string[] _internetNames =
    [
        "dailyledger-news.example", "vendorhub.example", "tradeportal.example", "mapworks-city.example", "officesupplies-direct.example",
        "freightwatch.example", "learnbase.example", "paycycle-online.example", "partsfinder.example", "cityweather.example",
    ];

    /// <summary>Generates a world for <paramref name="seed"/> with <paramref name="employees"/> people.</summary>
    public static WorldModel Generate(ulong seed, int employees)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(employees, 8);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(employees, 60);
        var random = DeterministicRandom.Open(RandomStreamKey.Root(seed) / "world" / "small-business");

        string prefix = _orgPrefix[random.NextInt32(0, _orgPrefix.Length)];
        string suffix = _orgSuffix[random.NextInt32(0, _orgSuffix.Length)];
        string name = prefix + " " + suffix;
        string slug = prefix.ToLowerInvariant();
        string netBios = prefix.ToUpperInvariant();
        string org3 = prefix[..3].ToUpperInvariant();

        string domainSid = string.Create(
            CultureInfo.InvariantCulture,
            $"S-1-5-21-{random.NextInt64(1_000_000_000, 4_000_000_000)}-{random.NextInt64(1_000_000_000, 4_000_000_000)}-{random.NextInt64(1_000_000_000, 4_000_000_000)}");

        List<WorldHost> hosts = [];
        hosts.Add(new WorldHost(new HostId(0), org3 + "-DC01", $"{org3}-DC01.corp.{slug}.internal", "10.20.1.10", HostRole.DomainController, "Windows Server 2022 Standard", "10.0.20348", RandomMac(random)));
        hosts.Add(new WorldHost(new HostId(1), org3 + "-RDS01", $"{org3}-RDS01.corp.{slug}.internal", "10.20.1.15", HostRole.RemoteDesktopServer, "Windows Server 2022 Standard", "10.0.20348", RandomMac(random)));
        hosts.Add(new WorldHost(new HostId(2), "fw-edge-01", $"fw-edge-01.{slug}.internal", "10.20.1.1", HostRole.Firewall, "pfSense CE 2.7", "2.7.2", RandomMac(random)));
        hosts.Add(new WorldHost(new HostId(3), "zeek-01", $"zeek-01.corp.{slug}.internal", "10.20.1.30", HostRole.NetworkSensor, "Ubuntu 22.04 LTS", "6.2", RandomMac(random)));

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
                first = _firstNames[random.NextInt32(0, _firstNames.Length)];
                last = _lastNames[random.NextInt32(0, _lastNames.Length)];
                sam = (first + "." + last).ToLowerInvariant();
            }
            while (!usedSam.Add(sam));

            HostId workstation = new((uint)hosts.Count);
            string wsName = string.Create(CultureInfo.InvariantCulture, $"{org3}-WS-{i + 1:D4}");
            hosts.Add(new WorldHost(
                workstation,
                wsName,
                $"{wsName}.corp.{slug}.internal",
                string.Create(CultureInfo.InvariantCulture, $"10.20.10.{100 + i}"),
                HostRole.Workstation,
                random.NextBoolean(0.35) ? "Windows 10 Enterprise 22H2" : "Windows 11 Pro 24H2",
                "10.0.22631",
                RandomMac(random)));

            bool admin = i == 0;
            accounts.Add(new WorldAccount(
                new AccountId((uint)accounts.Count),
                admin ? "it.admin" : sam,
                admin ? "IT Administrator" : first + " " + last,
                domainSid + "-" + nextRid.ToString(CultureInfo.InvariantCulture),
                admin ? "IT" : _departments[random.NextInt32(0, _departments.Length)],
                admin ? "IT Administrator" : _titles[random.NextInt32(0, _titles.Length)],
                admin,
                workstation,
                PasswordPattern.Strong,
                HasStaleMobileDevice: false));
            nextRid += (uint)random.NextInt32(1, 4);
        }

        // Misconfigurations from the blueprint: a weak password on a few accounts, and a stale phone.
        List<WorldAccount> finalAccounts = new(accounts);
        int weakCount = Math.Max(1, employees / 12);
        for (int k = 0; k < weakCount; k++)
        {
            int index = 1 + random.NextInt32(0, employees - 1);
            finalAccounts[index] = finalAccounts[index] with { Password = PasswordPattern.SeasonYear };
        }

        int staleIndex;
        do
        {
            staleIndex = 1 + random.NextInt32(0, employees - 1);
        }
        while (finalAccounts[staleIndex].Password == PasswordPattern.SeasonYear);

        finalAccounts[staleIndex] = finalAccounts[staleIndex] with { HasStaleMobileDevice = true };

        List<ExternalDestination> internet = [];
        for (int i = 0; i < _internetNames.Length; i++)
        {
            internet.Add(new ExternalDestination(_internetNames[i], string.Create(CultureInfo.InvariantCulture, $"198.18.{random.NextInt32(0, 255)}.{random.NextInt32(1, 255)}")));
        }

        // Platform-intrinsic endpoints (ADR-0022 option A): real names, synthetic addresses.
        string[] intrinsic = ["time.windows.com", "ctldl.windowsupdate.com", "login.microsoftonline.com", "settings-win.data.microsoft.com"];
        foreach (string n in intrinsic)
        {
            internet.Add(new ExternalDestination(n, string.Create(CultureInfo.InvariantCulture, $"198.18.{random.NextInt32(0, 255)}.{random.NextInt32(1, 255)}")));
        }

        ImmutableArray<string> adversary =
        [
            string.Create(CultureInfo.InvariantCulture, $"198.51.100.{random.NextInt32(2, 250)}"),
            string.Create(CultureInfo.InvariantCulture, $"198.51.100.{random.NextInt32(2, 250)}"),
        ];

        return new WorldModel(
            name,
            netBios,
            $"corp.{slug}.internal",
            $"{slug}.example",
            domainSid,
            HeadquartersTimeZone,
            string.Create(CultureInfo.InvariantCulture, $"203.0.113.{random.NextInt32(20, 200)}"),
            [.. hosts],
            [.. finalAccounts],
            [.. internet],
            adversary,
            "10.20.20.",
            finalAccounts[1 + random.NextInt32(0, employees - 1)].SamAccountName,
            string.Create(CultureInfo.InvariantCulture, $"192.0.2.{random.NextInt32(2, 120)}"));
    }

    private static string RandomMac(DeterministicRandom random)
    {
        // Locally administered unicast addresses (virtual machines): second hex digit is 2, 6, A or E.
        StringBuilder builder = new();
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
