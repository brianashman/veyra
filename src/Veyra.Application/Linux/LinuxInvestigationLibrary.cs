using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Application.Investigations;
using Veyra.Core.Randomness;

namespace Veyra.Application.Linux;

/// <summary>
/// Investigations on one Ubuntu 24.04 server, made from its SSH, sudo and service logs. Self-contained and deterministic:
/// the same scenario and seed give the same logs.
/// </summary>
/// <remarks>
/// Message formats checked against source: the sshd "Accepted/Failed ... ssh2" and "Invalid user" lines (OpenSSH
/// V_9_6_P1 auth.c), pam_unix session opened and closed (Linux-PAM v1.5.3 pam_unix_sess.c), and the useradd "new user",
/// "new group" and "add to group" lines (shadow 4.13 useradd.c).
/// Written from knowledge and not checked: the sudo command line, usermod's "add to group", the passwd "password
/// changed" line, CRON sessions, systemd "Starting/Started/Finished/Reloading" and the UFW kernel line.
/// </remarks>
public static class LinuxInvestigationLibrary
{
    private const string Guessed = "linux-web-server-morning";
    private const string Stolen = "linux-file-server-night";
    private const string Harmless = "linux-build-server-failures";

    /// <summary>Gets the identifiers of the Linux investigations.</summary>
    public static ImmutableArray<string> ScenarioIds { get; } = [Guessed, Stolen, Harmless];

    /// <summary>Generates one Linux investigation.</summary>
    /// <param name="scenarioId">One of <see cref="ScenarioIds"/>.</param>
    /// <param name="seed">Deterministic root seed.</param>
    /// <returns>The generated investigation, three days long.</returns>
    public static Investigation Generate(string scenarioId, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(scenarioId);
        if (!ScenarioIds.Contains(scenarioId))
        {
            throw new ArgumentException("Unknown Linux scenario: " + scenarioId, nameof(scenarioId));
        }

        var world = new World(DeterministicRandom.Open(RandomStreamKey.Root(seed).Child("linux").Child(scenarioId)), scenarioId);
        world.Background();
        return scenarioId switch
        {
            Guessed => GuessedPassword(world),
            Stolen => StolenPassword(world),
            _ => FailedDeploy(world),
        };
    }

    private static Investigation GuessedPassword(World w)
    {
        string attacker = w.External();
        string victim = w.Weak;
        string added = w.Pick("sysupdate", "support2", "dbadmin", "svc-monitor");
        DateTime t = World.FirstDay.AddDays(1).AddHours(2).AddMinutes(w.Number(5, 50));
        DateTime start = t;
        List<Line> bad = [];

        foreach (string name in new[] { "admin", "test", "oracle", "ubuntu" })
        {
            t = t.AddSeconds(w.Number(2, 6));
            int port = w.Port();
            int pid = w.Pid();
            bad.Add(w.Sshd(t, pid, $"Invalid user {name} from {attacker} port {port}", name, attacker));
            bad.Add(w.Sshd(t.AddSeconds(2), pid, $"Failed password for invalid user {name} from {attacker} port {port} ssh2", name, attacker));
            t = t.AddSeconds(2);
        }

        List<Line> guesses = [];
        int tries = w.Number(14, 31);
        for (int i = 0; i < tries; i++)
        {
            t = t.AddSeconds(w.Number(3, 9));
            guesses.Add(w.Sshd(t, w.Pid(), $"Failed password for {victim} from {attacker} port {w.Port()} ssh2", victim, attacker));
        }

        bad.AddRange(guesses);
        t = t.AddSeconds(w.Number(4, 10));
        Line accepted = w.SignIn(t, victim, attacker, "password", bad);
        bad.Add(w.Sudo(t = t.AddSeconds(40), victim, "/usr/bin/id"));
        bad.Add(w.Sudo(t = t.AddSeconds(25), victim, "/usr/bin/cat /etc/shadow"));
        Line addCommand = w.Sudo(t = t.AddSeconds(55), victim, $"/usr/sbin/useradd -m -s /bin/bash {added}");
        bad.Add(addCommand);
        bad.Add(w.Log(t.AddMilliseconds(40), "linux.auth", "useradd", w.Pid(), $"new group: name={added}, GID=1010", ("User", added)));
        Line newUser = w.Log(t.AddMilliseconds(60), "linux.auth", "useradd", w.Pid(),
            $"new user: name={added}, UID=1010, GID=1010, home=/home/{added}, shell=/bin/bash, from=/dev/pts/1", ("User", added));
        bad.Add(newUser);
        bad.Add(w.Sudo(t = t.AddSeconds(30), victim, $"/usr/sbin/usermod -aG sudo {added}"));
        Line grouped = w.Log(t.AddMilliseconds(30), "linux.auth", "usermod", w.Pid(), $"add '{added}' to group 'sudo'", ("User", added));
        bad.Add(grouped);
        Line key = w.Sudo(t = t.AddSeconds(50), victim, $"/usr/bin/tee -a /home/{added}/.ssh/authorized_keys");
        bad.Add(key);
        w.SignOut(t = t.AddSeconds(45), accepted, bad);
        DateTime later = t.AddHours(w.Number(20, 30));
        Line back = w.SignIn(later, added, attacker, "publickey", bad);
        w.SignOut(later.AddMinutes(3), back, bad);

        ImmutableArray<QuestionDraft> questions =
        [
            new("q-attacker-address", "Which outside address got into the server?", "ipAddress", [],
                ["Failed sign-ins come from many places. Look for an address that also has an Accepted line.", "Search for \"Accepted password\" and check each address against the office and VPN ranges."],
                attacker, $"{attacker} failed again and again and then signed in as {victim}.", [accepted, guesses[0]]),
            new("q-compromised-account", "Whose password did they guess?", "account", [],
                ["Find the sign-in that worked from that address."], victim, $"The password for {victim} was accepted after {tries} failures.", [accepted]),
            new("q-failures", "How many times did that address fail on the account it got into, before it worked?", "integer", [],
                ["Filter to the address and the account name.", "Count the Failed password lines for that one account, not the made-up names."],
                tries.ToString(CultureInfo.InvariantCulture), $"There are {tries} failed passwords for {victim} from {attacker}.", [.. guesses]),
            new("q-new-account", "Which account did they create?", "account", [],
                ["sudo records every command run with it.", "Look for useradd after the sign-in."], added,
                $"{added} was created, added to the sudo group, given an SSH key and used again the next day.", [newUser, grouped, addCommand]),
            new("q-response", "Is changing the guessed password enough to shut them out?", "singleChoice",
                [new("a", "Yes, that password was their only way in."), new("b", "No, the account they made and its key still work."), new("c", "No action is needed; the attempts failed.")],
                ["Look at how they signed in the second time."], "b",
                "The second sign-in used a public key for the new account, so the old password no longer matters. Remove the account and rebuild or check the server.", [back, key]),
        ];

        return w.Finish(
            "The team that runs the web server noticed an account in /etc/passwd that nobody remembers asking for. Work out from the logs whether anything happened, and what.",
            $"Passwords for {victim} were guessed over SSH from {attacker}. The intruder used sudo, created {added} with sudo rights and an SSH key, and came back with it.",
            "SSH open to the internet with password sign-in lets anyone try passwords. Keys only, and a ban on repeated failures, would have stopped this.",
            ["Tell background guessing from a guess that worked", "Follow sudo commands after a sign-in", "Find what was left behind"],
            questions, bad, [], [("password-guessing", "Malicious", start, accepted.Time, "T1110.001"), ("new-account", "Malicious", addCommand.Time, back.Time, "T1136.001")]);
    }

    private static Investigation StolenPassword(World w)
    {
        string attacker = w.External();
        string callsTo = w.External();
        string victim = w.Admins[0];
        string unit = w.Pick("system-health", "cache-sync", "net-agent", "log-shipper") + ".service";
        DateTime t = World.FirstDay.AddDays(1).AddHours(1).AddMinutes(w.Number(10, 55));
        DateTime start = t;
        List<Line> bad = [];

        Line accepted = w.SignIn(t, victim, attacker, "password", bad);
        bad.Add(w.Sudo(t = t.AddSeconds(70), victim, "/usr/bin/ss -tlnp"));
        bad.Add(w.Sudo(t = t.AddSeconds(65), victim, "/usr/bin/find /srv -name *.kdbx"));
        Line written = w.Sudo(t = t.AddSeconds(120), victim, $"/usr/bin/tee /etc/systemd/system/{unit}");
        bad.Add(written);
        bad.Add(w.Sudo(t = t.AddSeconds(20), victim, "/usr/bin/systemctl daemon-reload"));
        bad.Add(w.Log(t.AddMilliseconds(80), "linux.syslog", "systemd", 1, "Reloading...", ("Unit", string.Empty)));
        Line enable = w.Sudo(t = t.AddSeconds(15), victim, $"/usr/bin/systemctl enable --now {unit}");
        bad.Add(enable);
        Line started = w.Log(t.AddMilliseconds(300), "linux.syslog", "systemd", 1, $"Started {unit} - System background task.", ("Unit", unit));
        bad.Add(started);
        w.SignOut(t.AddSeconds(90), accepted, bad);

        List<Line> calls = [];
        for (DateTime call = t.AddSeconds(5); call < World.FirstDay.AddDays(3); call = call.AddMinutes(30).AddSeconds(w.Number(0, 20)))
        {
            calls.Add(w.Outbound(call, callsTo, 8443));
        }

        bad.AddRange(calls);

        ImmutableArray<QuestionDraft> questions =
        [
            new("q-attacker-address", "Which address did the sign-in that does not fit come from?", "ipAddress", [],
                ["Compare where each person usually signs in from, and how.", "One account normally uses a key from inside. Once it did not."],
                attacker, $"{victim} always signs in with a key from inside; this one used a password from {attacker} in the middle of the night.", [accepted]),
            new("q-compromised-account", "Whose account was used?", "account", [],
                ["Find the night-time sign-in."], victim, $"The password for {victim} was right the first time, so it was known already.", [accepted]),
            new("q-service", "Which service was added to the server?", "text", [],
                ["Follow the sudo commands after that sign-in.", "Look for a file written under /etc/systemd/system."], unit,
                $"{unit} was written, enabled and started, so it runs again after every restart.", [written, enable, started]),
            new("q-destination", "Which outside address does the server now keep calling?", "ipAddress", [],
                ["The firewall logs new outgoing connections.", "Group the outgoing connections by destination and look for a steady beat that starts that night."],
                callsTo, $"Every half hour after the service started, the server connected to {callsTo} port 8443.", [calls[0], calls[^1]]),
            new("q-how", "How did they get in?", "singleChoice",
                [new("a", "By guessing many passwords until one worked."), new("b", "With a password they already had."), new("c", "With a stolen SSH key.")],
                ["Count the failures from that address before it got in."], "b",
                "There is not one failure from that address. The password was taken somewhere else, so look for how, and change it everywhere it was used.", [accepted]),
        ];

        return w.Finish(
            "The network team asks why the file server has started making connections to the internet that nobody can explain. Find out from its logs what changed.",
            $"Someone used {victim}'s password from {attacker} at night, then added {unit}, which calls {callsTo}.",
            "A password alone opened the account. A first sign-in from a new place at an odd hour is the clue when there are no failures to see.",
            ["Spot a sign-in that does not fit a person's habits", "Recognise a service added for persistence", "Find a beacon in firewall records"],
            questions, bad, [], [("stolen-password", "Malicious", start, start, "T1078.003"), ("systemd-service", "Malicious", written.Time, started.Time, "T1543.002"), ("beacon", "Malicious", calls[0].Time, calls[^1].Time, "T1071.001")]);
    }

    private static Investigation FailedDeploy(World w)
    {
        string admin = w.Admins[0];
        const string Job = "deploy";
        DateTime t = World.FirstDay.AddDays(1).AddHours(23).AddMinutes(w.Number(2, 25));
        List<Line> odd = [];

        Line accepted = w.SignIn(t, admin, w.Vpn(admin), "publickey", odd);
        odd.Add(w.Sudo(t = t.AddSeconds(60), admin, "/usr/bin/apt-get upgrade -y"));
        odd.Add(w.Sudo(t = t.AddMinutes(6), admin, "/usr/bin/journalctl --vacuum-time=14d"));
        Line passwd = w.Sudo(t = t.AddMinutes(2), admin, $"/usr/bin/passwd {Job}");
        odd.Add(passwd);
        Line changed = w.Log(t = t.AddSeconds(20), "linux.auth", "passwd", w.Pid(), $"pam_unix(passwd:chauthtok): password changed for {Job}", ("User", Job));
        odd.Add(changed);
        odd.Add(w.Sudo(t = t.AddMinutes(1), admin, "/usr/bin/systemctl restart nginx"));
        w.SignOut(t.AddMinutes(4), accepted, odd);

        List<Line> failures = [];
        for (int run = 0; run < 4; run++)
        {
            DateTime at = World.FirstDay.AddDays(1).AddHours(23).AddMinutes(45 + (run * 15));
            for (int i = 0; i < 3; i++)
            {
                failures.Add(w.Sshd(at.AddSeconds(i * 3), w.Pid(), $"Failed password for {Job} from {World.Runner} port {w.Port()} ssh2", Job, World.Runner));
            }
        }

        odd.AddRange(failures);
        DateTime morning = World.FirstDay.AddDays(2).AddHours(8).AddMinutes(w.Number(20, 50));
        Line fixedUp = w.SignIn(morning, Job, World.Runner, "password", odd);
        w.SignOut(morning.AddMinutes(2), fixedUp, odd);

        ImmutableArray<QuestionDraft> questions =
        [
            new("q-failing-address", "Where do the repeated night-time failures for one account come from?", "ipAddress", [],
                ["Outside addresses try made-up names. Look for one address failing on a real account in bursts."], World.Runner,
                $"{World.Runner} is the build runner inside the network, which signs in as {Job} on the other days too.", [failures[0]]),
            new("q-failing-account", "Which account is failing?", "account", [],
                ["Filter to that address."], Job, $"All the failures are for {Job}.", [failures[0]]),
            new("q-changed-by", "Who changed that account's password shortly before?", "account", [],
                ["sudo records who ran each command.", "Search for passwd."], admin, $"{admin} ran passwd {Job} with sudo during late maintenance.", [passwd, changed]),
            new("q-cause", "What best explains the failures?", "singleChoice",
                [new("a", "An intruder on the build runner is guessing passwords."), new("b", "A scheduled job still used the old password."), new("c", "Someone on the internet is guessing the password.")],
                ["Look at the timing of the bursts, and what that address does the next morning."], "b",
                "The bursts are evenly spaced like a schedule, start after the change, and stop once the job signs in with the new password.", [changed, failures[0], fixedUp]),
            new("q-response", "What should happen next?", "singleChoice",
                [new("a", "Declare an incident and isolate the server."), new("b", "Block the build runner."), new("c", "Close it, and move the job to a key so a password change cannot break it.")],
                ["Is anything here unexplained?"], "c",
                "The sign-in came over the VPN with the admin's own key, and every command is ordinary maintenance.", [accepted, fixedUp]),
        ];

        return w.Finish(
            "Monitoring flagged a late-night sudo session and a run of failed passwords on the build server. Decide whether this needs an incident response.",
            $"{admin} did late maintenance and changed the {Job} password. The deploy job kept using the old one until it was updated in the morning.",
            "Late hours and failed passwords look alarming. Where they came from, what ran and how it ended settle it.",
            ["Check an alarming pattern against its cause", "Read sudo history", "Know when not to escalate"],
            questions, [], odd, [("late-maintenance", "BenignSuspicious", accepted.Time, fixedUp.Time, string.Empty)]);
    }

    private sealed class Line(DateTime time, string source, int pid, (string Name, string Value)[] fields)
    {
        public DateTime Time { get; } = time;

        public string Source { get; } = source;

        public int Pid { get; } = pid;

        public (string Name, string Value)[] Fields { get; } = fields;

        public string Id { get; set; } = string.Empty;
    }

    private sealed record QuestionDraft(string Id, string Prompt, string Type, ImmutableArray<InvestigationOption> Options,
        ImmutableArray<string> Hints, string Answer, string Explanation, ImmutableArray<Line> Evidence);

    private sealed class World
    {
        public const string Runner = "10.20.5.20";
        public static readonly DateTime FirstDay = new(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        private readonly DeterministicRandom _random;
        private readonly List<Line> _lines = [];

        public World(DeterministicRandom random, string scenarioId)
        {
            _random = random;
            string[] names = ["amira", "tom", "priya", "daniel", "sofia", "kenji", "lucia", "marek"];
            int first = Number(0, names.Length);
            Admins = [names[first], names[(first + 3) % names.Length]];
            Weak = Pick("backup", "webmaster", "ftpuser");
            Organization = Pick("Northwind Freight", "Bluepine Studio", "Harbor Dental", "Meridian Survey");
            Host = scenarioId switch { Guessed => "web01", Stolen => "files01", _ => "build01" };
        }

        public string[] Admins { get; }

        public string Weak { get; }

        public string Organization { get; }

        public string Host { get; }

        public int Number(int from, int to) => _random.NextInt32(from, to);

        public string Pick(params string[] values) => values[Number(0, values.Length)];

        public int Pid() => Number(1200, 64000);

        public int Port() => Number(32768, 60999);

        // Documentation ranges, so no generated address is anyone's.
        public string External() => Pick("203.0.113.", "198.51.100.", "192.0.2.") + Number(2, 254).ToString(CultureInfo.InvariantCulture);

        public string Vpn(string admin) => "10.20.8." + (20 + Array.IndexOf(Admins, admin)).ToString(CultureInfo.InvariantCulture);

        public Line Log(DateTime time, string source, string program, int pid, string message, params (string Name, string Value)[] more)
        {
            var line = new Line(time, source, pid, [("Program", program), ("PID", pid.ToString(CultureInfo.InvariantCulture)), ("Message", message),
                .. more.Where(f => f.Value.Length > 0)]);
            _lines.Add(line);
            return line;
        }

        public Line Sshd(DateTime time, int pid, string message, string user, string address) =>
            Log(time, "linux.auth", "sshd", pid, message, ("User", user), ("IpAddress", address));

        public Line SignIn(DateTime time, string user, string address, string method, List<Line> into)
        {
            int pid = Pid();
            string key = method == "publickey" ? ": ED25519 SHA256:" + Fingerprint(user) : string.Empty;
            Line accepted = Sshd(time, pid, $"Accepted {method} for {user} from {address} port {Port()} ssh2{key}", user, address);
            into.Add(accepted);
            into.Add(Log(time.AddMilliseconds(30), "linux.auth", "sshd", pid, $"pam_unix(sshd:session): session opened for user {user}(uid={Uid(user)}) by {user}(uid=0)", ("User", user)));
            return accepted;
        }

        public void SignOut(DateTime time, Line signIn, List<Line> into)
        {
            string user = signIn.Fields.First(f => f.Name == "User").Value;
            into.Add(Log(time, "linux.auth", "sshd", signIn.Pid, $"pam_unix(sshd:session): session closed for user {user}", ("User", user)));
        }

        public Line Sudo(DateTime time, string user, string command) =>
            Log(time, "linux.auth", "sudo", Pid(), $"   {user} : TTY=pts/1 ; PWD=/home/{user} ; USER=root ; COMMAND={command}", ("User", user), ("CommandLine", command));

        public Line Outbound(DateTime time, string address, int port)
        {
            string to = port.ToString(CultureInfo.InvariantCulture);
            return Log(time, "linux.kernel", "kernel", 0, $"[UFW ALLOW] IN= OUT=eth0 SRC=10.20.1.15 DST={address} PROTO=TCP SPT={Port()} DPT={to} SYN",
                ("DestinationAddress", address), ("DestinationPort", to));
        }

        /// <summary>Three ordinary days: people at work, the deploy job, scheduled tasks and strangers trying the door.</summary>
        public void Background()
        {
            List<Line> ignored = [];
            for (int day = 0; day < 3; day++)
            {
                DateTime date = FirstDay.AddDays(day);
                for (int hour = 0; hour < 24; hour++)
                {
                    DateTime at = date.AddHours(hour).AddMinutes(17).AddSeconds(1);
                    int pid = Pid();
                    Log(at, "linux.auth", "CRON", pid, "pam_unix(cron:session): session opened for user root(uid=0) by root(uid=0)", ("User", "root"));
                    Log(at.AddSeconds(Number(1, 20)), "linux.auth", "CRON", pid, "pam_unix(cron:session): session closed for user root", ("User", "root"));
                }

                foreach (string admin in Admins)
                {
                    DateTime at = date.AddHours(Number(8, 11)).AddMinutes(Number(0, 60));
                    Line signIn = SignIn(at, admin, Vpn(admin), "publickey", ignored);
                    Sudo(at = at.AddMinutes(Number(2, 30)), admin, Pick("/usr/bin/apt-get update", "/usr/bin/systemctl status nginx", "/usr/bin/journalctl -u nginx -n 100"));
                    Sudo(at = at.AddMinutes(Number(2, 40)), admin, Pick("/usr/bin/systemctl restart nginx", "/usr/bin/tail -n 50 /var/log/syslog", "/usr/bin/df -h"));
                    SignOut(at.AddMinutes(Number(5, 60)), signIn, ignored);
                }

                foreach (int hour in new[] { 10, 15 })
                {
                    DateTime at = date.AddHours(hour).AddMinutes(Number(0, 20));
                    SignOut(at.AddMinutes(2), SignIn(at, "deploy", Runner, "password", ignored), ignored);
                }

                int strangers = Number(6, 12);
                for (int i = 0; i < strangers; i++)
                {
                    DateTime at = date.AddSeconds(Number(0, 86000));
                    string address = External();
                    string name = Pick("admin", "root", "test", "user", "pi", "git", "postgres");
                    int pid = Pid();
                    int port = Port();
                    bool real = name == "root";
                    if (!real)
                    {
                        Sshd(at, pid, $"Invalid user {name} from {address} port {port}", name, address);
                    }

                    Sshd(at.AddSeconds(2), pid, $"Failed password for {(real ? string.Empty : "invalid user ")}{name} from {address} port {port} ssh2", name, address);
                }

                for (int i = 0; i < 6; i++)
                {
                    Outbound(date.AddSeconds(Number(0, 86000)), Pick("91.189.91.81", "185.125.190.36"), 443);
                }

                DateTime rotate = date.AddMinutes(0).AddSeconds(Number(10, 50));
                Log(rotate, "linux.syslog", "systemd", 1, "Starting logrotate.service - Rotate log files...", ("Unit", "logrotate.service"));
                Log(rotate.AddSeconds(1), "linux.syslog", "systemd", 1, "Finished logrotate.service - Rotate log files.", ("Unit", "logrotate.service"));
            }
        }

        public Investigation Finish(string briefing, string summary, string background, ImmutableArray<string> objectives,
            ImmutableArray<QuestionDraft> questions, List<Line> malicious, List<Line> suspicious,
            (string Id, string Label, DateTime Start, DateTime End, string Attack)[] steps)
        {
            // OrderBy is stable, so lines written at one instant keep the order they were made in.
            Line[] ordered = [.. _lines.OrderBy(l => l.Time)];
            ImmutableArray<InvestigationRecord>.Builder records = ImmutableArray.CreateBuilder<InvestigationRecord>(ordered.Length);
            for (int i = 0; i < ordered.Length; i++)
            {
                Line line = ordered[i];
                line.Id = "lx-" + (i + 1).ToString("D5", CultureInfo.InvariantCulture);
                records.Add(new InvestigationRecord(line.Id, Instant(line.Time), line.Source, Host, 0,
                    [.. line.Fields.Select(f => new InvestigationField(f.Name, f.Value))]));
            }

            string domain = string.Concat(Organization.Split(' ')[0], ".internal");
            return new Investigation(briefing, Organization, domain, "UTC", Instant(FirstDay), 3, summary, background, objectives,
                [.. questions.Select(q => new InvestigationQuestion(q.Id, q.Prompt, q.Type, q.Options, q.Hints, q.Answer, q.Explanation,
                    [.. q.Evidence.Select(e => e.Id)]))],
                records.ToImmutable())
            {
                MaliciousRecordIds = [.. malicious.OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => l.Id)],
                SuspiciousRecordIds = [.. suspicious.OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => l.Id)],
                Steps = [.. steps.Select(s => new InvestigationStep(s.Id, s.Label, Instant(s.Start), Instant(s.End), "succeeded",
                    s.Attack.Length == 0 ? [] : [s.Attack]))],
            };
        }

        private static string Instant(DateTime time) => time.ToString("O", CultureInfo.InvariantCulture);

        private int Uid(string user) => user == "deploy" ? 1001 : Array.IndexOf(Admins, user) is >= 0 and int at ? 1002 + at : user == Weak ? 1005 : 1010;

        // Stable per account on one server: the same person shows the same key every time.
        private string Fingerprint(string user) =>
            Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Host + "/" + user)))[..43];
    }
}
