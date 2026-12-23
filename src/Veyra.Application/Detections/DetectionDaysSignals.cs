using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Telemetry;

namespace Veyra.Application.Detections;

public static partial class DetectionDaysLibrary
{
    private const string Server = "FS01";

    private static readonly int[] _helpDeskDays = [1, 3, 4];
    private static readonly int[] _pauses = [20, 45, 90, 240, 600, 1500, 3600];
    private static readonly (int Person, string Site)[] _browsed =
        [(1, "news.dailyherald.example"), (2, "mail.postbox.example"), (3, "shop.cornermarket.example"), (4, "docs.teamshare.example")];
    private static readonly string[] _fiveMinuteNames = ["cdn-metrics", "img-cache", "api-telemetry"];
    private static readonly string[] _hourlyNames = ["node-health", "edge-check", "pixel-host"];
    private static readonly string[] _patientNames = ["parked-pages", "domain-holding", "zone-files"];

    private static void BuildLogons(Days d)
    {
        string host = Server + "." + d.Domain;
        ImmutableArray<string> users = d.Users;
        string Inside(int i) => string.Create(CultureInfo.InvariantCulture, $"10.20.{1 + (i / 200)}.{20 + (i % 200)}");
        string Station(int i) => string.Create(CultureInfo.InvariantCulture, $"WS{i + 1:D2}");
        string outsideA = "203.0.113." + d.Between(10, 80).ToString(CultureInfo.InvariantCulture);
        string outsideB = "198.51.100." + d.Between(10, 80).ToString(CultureInfo.InvariantCulture);
        string outsideC = "203.0.113." + d.Between(100, 200).ToString(CultureInfo.InvariantCulture);

        string Fail(DateTime at, string account, string address, string station, bool known = true) =>
            d.Add(at, SourceIds.WindowsSecurity, host, 4625,
                ("SubjectUserSid", "S-1-0-0"), ("SubjectUserName", "-"), ("SubjectDomainName", "-"), ("SubjectLogonId", "0x0"),
                ("TargetUserSid", "S-1-0-0"), ("TargetUserName", account), ("TargetDomainName", d.NetBios),
                ("Status", "0xc000006d"), ("FailureReason", "%%2313"), ("SubStatus", known ? "0xc000006a" : "0xc0000064"),
                ("LogonType", "3"), ("LogonProcessName", "NtLmSsp "), ("AuthenticationPackageName", "NTLM"), ("WorkstationName", station),
                ("IpAddress", address), ("IpPort", d.Between(49200, 65500).ToString(CultureInfo.InvariantCulture)));

        string Success(DateTime at, string account, string address, string station) =>
            d.Add(at, SourceIds.WindowsSecurity, host, 4624,
                ("SubjectUserSid", "S-1-0-0"), ("SubjectUserName", "-"), ("SubjectDomainName", "-"), ("SubjectLogonId", "0x0"),
                ("TargetUserSid", d.Sid(account)), ("TargetUserName", account), ("TargetDomainName", d.NetBios),
                ("TargetLogonId", "0x" + d.Number().ToString("x", CultureInfo.InvariantCulture)), ("LogonType", "3"),
                ("LogonProcessName", "NtLmSsp "), ("AuthenticationPackageName", "NTLM"), ("WorkstationName", station),
                ("LmPackageName", "NTLM V2"), ("IpAddress", address), ("IpPort", d.Between(49200, 65500).ToString(CultureInfo.InvariantCulture)));

        // Ordinary work: people opening their files.
        for (int day = 1; day <= DayCount; day++)
        {
            for (int i = 0; i < 24; i++)
            {
                Success(d.At(day, d.Between(8, 16), d.Between(0, 59)), users[i], Inside(i), Station(i));
            }

            // A wrong password or three, then the right one.
            for (int n = 0; n < 3; n++)
            {
                int i = d.Between(0, 23);
                DateTime at = d.At(day, 8 + (n * 3), d.Between(0, 50));
                var records = new List<string>();
                int tries = d.Between(2, 3);
                for (int t = 0; t < tries; t++)
                {
                    records.Add(Fail(at = at.AddSeconds(d.Between(6, 20)), users[i], Inside(i), Station(i)));
                }

                records.Add(Success(at.AddSeconds(d.Between(8, 30)), users[i], Inside(i), Station(i)));
                d.Episode(false, $"{users[i]} mistyped their password {tries} times, then got it right.", records);
            }
        }

        // A new starter who has not learned their password yet.
        {
            DateTime at = d.At(2, 9, d.Between(5, 40));
            var records = new List<string>();
            for (int t = 0; t < 6; t++)
            {
                records.Add(Fail(at = at.AddSeconds(d.Between(15, 35)), users[24], Inside(24), Station(24)));
            }

            records.Add(Success(at.AddSeconds(90), users[24], Inside(24), Station(24)));
            d.Episode(false, $"{users[24]} is new and needed six tries at their first password.", records);
        }

        // Working from home, with a sticky keyboard.
        {
            DateTime at = d.At(4, 19, d.Between(5, 40));
            var records = new List<string>();
            for (int t = 0; t < 4; t++)
            {
                records.Add(Fail(at = at.AddSeconds(d.Between(10, 30)), users[5], outsideC, "LAPTOP-" + users[5].ToUpperInvariant()));
            }

            records.Add(Success(at.AddSeconds(30), users[5], outsideC, "LAPTOP-" + users[5].ToUpperInvariant()));
            d.Episode(false, $"{users[5]}, working from home, mistyped four times before signing in.", records);
        }

        // A phone on the office network that still has the old password.
        {
            var records = new List<string>();
            for (DateTime at = d.At(2, 8, 5); at.Hour < 17; at = at.AddMinutes(d.Around(15, 0.1)))
            {
                records.Add(Fail(at, users[8], "10.20.9.41", "PHONE"));
            }

            d.Episode(false, $"{users[8]}'s phone kept trying an old password all day.", records);
        }

        // A scheduled job nobody updated after a password change.
        {
            var records = new List<string>();
            DateTime at = d.At(4, 1, 0);
            for (int t = 0; t < 30; t++)
            {
                records.Add(Fail(at, "svc-backup", "10.20.0.15", "BKP01"));
                at = at.AddMinutes(d.Around(5, 0.02));
            }

            d.Episode(false, "A backup job ran with an expired service password, every five minutes.", records);
        }

        // Attack: many names, one guess each, as fast as the tool goes.
        {
            DateTime at = d.At(1, 22, d.Between(0, 40));
            var records = new List<string>();
            int count = d.Between(32, 40);
            for (int t = 0; t < count; t++)
            {
                records.Add(Fail(at = at.AddSeconds(d.Between(3, 7)), users[t], outsideA, "WORKSTATION", t % 5 != 4));
            }

            d.Episode(true, $"Password spray from {outsideA}: one guess each at {count} names in a few minutes.", records);
        }

        // Attack: the same, slowed down to stay under thresholds.
        {
            DateTime at = d.At(3, 10, d.Between(0, 30));
            var records = new List<string>();
            int count = d.Between(15, 17);
            for (int t = 0; t < count; t++)
            {
                records.Add(Fail(at, users[t + 10], outsideB, "WORKSTATION"));
                at = at.AddMinutes(d.Around(3.8, 0.04));
            }

            d.Episode(true, $"Slow password spray from {outsideB}: {count} names, one every few minutes.", records);
        }

        // Attack: one account, guess after guess, and in.
        {
            DateTime at = d.At(4, 23, d.Between(0, 30));
            var records = new List<string>();
            int count = d.Between(50, 70);
            for (int t = 0; t < count; t++)
            {
                records.Add(Fail(at = at.AddSeconds(d.Between(5, 10)), "administrator", outsideA, "WORKSTATION"));
            }

            records.Add(Success(at.AddSeconds(6), "administrator", outsideA, "WORKSTATION"));
            d.Episode(true, $"{count} guesses at the administrator password from {outsideA}, and then a successful logon.", records);
        }

        // Attack: from a computer already inside the office.
        {
            string address = Inside(30);
            DateTime at = d.At(5, 12, d.Between(0, 30));
            var records = new List<string>();
            for (int t = 0; t < 16; t++)
            {
                records.Add(Fail(at = at.AddSeconds(d.Between(55, 80)), users[t % 8], address, Station(30)));
            }

            records.Add(Success(at.AddSeconds(40), users[7], address, Station(30)));
            d.Episode(true, $"A taken-over office computer ({Station(30)}) tried two passwords on eight colleagues and got into one.", records);
        }
    }

    private static readonly Dictionary<string, string> _toolArguments = new(StringComparer.Ordinal)
    {
        ["whoami"] = " /all",
        ["ipconfig"] = " /all",
        ["net"] = " user /domain",
        ["nltest"] = " /dclist:",
        ["quser"] = string.Empty,
        ["systeminfo"] = string.Empty,
    };

    private static void BuildCommands(Days d)
    {
        ImmutableArray<string> users = d.Users;
        string admin = "adm-" + users[0];
        string Station(int i) => string.Create(CultureInfo.InvariantCulture, $"WS{i + 1:D2}");

        string Start(DateTime at, string computer, string account, string image, string commandLine, string parent)
        {
            string path = "C:\\Windows\\System32\\" + image + ".exe";
            return d.Add(at, SourceIds.WindowsSysmon, computer + "." + d.Domain, 1,
                ("UtcTime", at.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)),
                ("ProcessId", d.Between(1000, 30000).ToString(CultureInfo.InvariantCulture)),
                ("Image", path), ("OriginalFileName", image + ".exe"), ("CommandLine", commandLine),
                ("User", d.NetBios + "\\" + account), ("ParentImage", "C:\\Windows\\System32\\" + parent),
                ("ParentProcessId", d.Between(1000, 30000).ToString(CultureInfo.InvariantCulture)));
        }

        // One run of commands, the given number of seconds apart.
        List<string> Run(DateTime at, string computer, string account, string parent, int minSeconds, int maxSeconds, params string[] tools)
        {
            var records = new List<string>();
            foreach (string tool in tools)
            {
                records.Add(Start(at, computer, account, tool, tool + _toolArguments[tool], parent));
                at = at.AddSeconds(d.Between(minSeconds, maxSeconds));
            }

            return records;
        }

        // Every morning the logon script looks up who and where.
        for (int day = 1; day <= DayCount; day++)
        {
            for (int n = 0; n < 4; n++)
            {
                int i = d.Between(1, 20);
                d.Episode(false, $"The logon script ran for {users[i]}.",
                    Run(d.At(day, 8, d.Between(0, 40)), Station(i), users[i], "cmd.exe", 1, 3, "whoami", "net"));
            }
        }

        foreach (int day in _helpDeskDays)
        {
            int i = d.Between(1, 20);
            d.Episode(false, $"{users[i]} checked the network settings while on the phone with the help desk.",
                Run(d.At(day, d.Between(9, 16), d.Between(0, 50)), Station(i), users[i], "cmd.exe", 30, 90, "ipconfig", "whoami"));
        }

        d.Episode(false, $"{users[21]} collected system details for a support ticket.",
            Run(d.At(2, 14, d.Between(0, 50)), Station(21), users[21], "cmd.exe", 40, 70, "systeminfo", "ipconfig", "whoami"));

        d.Episode(false, $"IT administrator {admin} was tracking down a sign-in problem.",
            Run(d.At(2, 11, d.Between(0, 30)), "RDS01", admin, "powershell.exe", 20, 45, "whoami", "quser", "net", "nltest"));
        d.Episode(false, $"IT administrator {admin} was checking a server after patching.",
            Run(d.At(4, 16, d.Between(0, 30)), "RDS01", admin, "powershell.exe", 30, 90, "whoami", "quser", "ipconfig", "systeminfo", "nltest"));

        d.Episode(true, $"An intruder with {users[22]}'s password ran a script that listed everything within seconds.",
            Run(d.At(1, 14, d.Between(0, 50)), "RDS01", users[22], "cmd.exe", 3, 12, "whoami", "quser", "net", "nltest", "ipconfig", "systeminfo"));
        d.Episode(true, $"An intruder on {users[23]}'s computer typed one command every few minutes to stay unnoticed.",
            Run(d.At(3, 10, d.Between(0, 30)), Station(23), users[23], "cmd.exe", 320, 380, "whoami", "ipconfig", "net", "nltest", "quser"));
        d.Episode(true, $"An intruder signed in as the administrator {admin} in the middle of the night.",
            Run(d.At(5, 2, d.Between(0, 40)), "RDS01", admin, "cmd.exe", 40, 90, "whoami", "net", "nltest", "quser"));
    }

    private static void BuildLookups(Days d)
    {
        ImmutableArray<string> users = d.Users;
        const string Resolver = "10.20.0.2";
        string Client(int i) => string.Create(CultureInfo.InvariantCulture, $"10.20.1.{20 + i}");

        string Ask(DateTime at, string client, string name) =>
            d.Add(at, SourceIds.DnsZeek, "ZEEK01", 0,
                ("id.orig_h", client), ("id.orig_p", d.Between(49200, 65500).ToString(CultureInfo.InvariantCulture)),
                ("id.resp_h", Resolver), ("query", name), ("qtype_name", "A"), ("rcode_name", "NOERROR"),
                ("answers", "192.0.2." + (name.Length % 200).ToString(CultureInfo.InvariantCulture)));

        // Lookups at intervals that differ from the given minutes by up to the given share.
        void Timer(bool attack, string title, DateTime at, DateTime until, double minutes, double jitter, string client, string name)
        {
            var records = new List<string>();
            while (at < until)
            {
                records.Add(Ask(at, client, name));
                at = at.AddMinutes(d.Around(minutes, jitter));
            }

            d.Episode(attack, title, records);
        }

        // People browsing: bursts and long pauses.
        foreach ((int i, string site) in _browsed)
        {
            var records = new List<string>();
            for (int day = 1; day <= DayCount; day++)
            {
                DateTime at = d.At(day, 8, d.Between(0, 59));
                for (int t = d.Between(10, 16); t > 0 && at.Hour < 19; t--)
                {
                    records.Add(Ask(at, Client(i), site));
                    at = at.AddSeconds(d.Pick(_pauses) * (0.5 + (d.Between(0, 100) / 100.0)));
                }
            }

            d.Episode(false, $"{users[i]} using {site} through the week.", records);
        }

        DateTime start = d.At(1, 0, 3);
        DateTime end = d.At(DayCount, 23, 40);
        Timer(false, "An antivirus program checking its vendor's cloud every ten minutes.", d.At(2, 7, 0), d.At(2, 19, 0), 10, 0.02, Client(5), "cloud.sentinelav.example");
        Timer(false, "A software updater asking its vendor for new versions every hour.", start, end, 60, 0.01, Client(6), "updates.vendorsoft.example");
        Timer(false, "A clock keeping time with a public time server.", start, end, 34, 0.01, Client(7), "time.pooltime.example");
        Timer(false, "The company's own monitoring agent reporting to a hosted service every five minutes.", d.At(3, 0, 1), d.At(3, 23, 55), 5, 0.01, Client(8), "agent.watchpost.example");

        Timer(true, "Malware calling home every five minutes.", d.At(2, 9, 10), d.At(2, 16, 0), 5, 0.03, Client(9), "sync." + d.Pick(_fiveMinuteNames) + ".example");
        Timer(true, "Malware calling home about once an hour, with a random wait so that it is not exactly even.", d.At(3, 6, 0), d.At(5, 6, 0), 60, 0.36, Client(10), "status." + d.Pick(_hourlyNames) + ".example");
        Timer(true, "Patient malware calling home every three hours, all week.", start, end, 180, 0.15, Client(11), "ns1." + d.Pick(_patientNames) + ".example");
    }
}
