using System.Globalization;
using System.Text;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>Looking at the running system: processes, load, memory, devices, who is logged in.</summary>
public sealed partial class SimCommands
{
    private static readonly string[] SystemNames =
    [
        "date", "dmesg", "env", "free", "kill", "lsblk", "lsof", "man", "mount", "pgrep", "pidof", "pkill", "printenv", "ps",
        "top", "uname", "uptime", "w", "which", "who",
    ];

    private const string Kernel = "6.8.0-45-generic";
    private static readonly TimeSpan UpFor = new(3, 4, 12, 0);

    private Result? SystemTools(string command, List<string> args, string stdin, string user) => command switch
    {
        "uptime" => Uptime(args),
        "ps" => Ps(args, user),
        "free" => Free(args),
        "uname" => Uname(args),
        "top" => Top(args),
        "pgrep" or "pkill" => Pgrep(command, args, user),
        "pidof" => Pidof(args),
        "kill" => Kill(args, user),
        "lsof" => Lsof(args, user),
        "who" => new Result($"{SimMachine.Learner}  pts/0        {Stamp(LoggedIn, "yyyy-MM-dd HH:mm")} (10.0.2.2)\n"),
        "w" => new Result($"{UptimeLine()}\nUSER     TTY      FROM             LOGIN@   IDLE   JCPU   PCPU WHAT\n"
            + $"{SimMachine.Learner}  pts/0    10.0.2.2         {Stamp(LoggedIn, "HH:mm")}    0.00s  0.04s  0.00s w\n"),
        "date" => Date(args),
        "env" or "printenv" => Environ(command, args, user),
        "which" => Which(args, user),
        "man" => Man(args),
        "lsblk" => Lsblk(),
        "mount" => Mount(args, user),
        "dmesg" => Dmesg(args, user),
        _ => null,
    };

    // ---- processes ---------------------------------------------------------------------------

    private sealed record Process(int Pid, string User, string Name, string CommandLine, double Cpu, int Kib, string? Unit = null, string Tty = "?");

    // The same processes, with the same numbers, as "ps" shows; sshd is what "ss" shows on port 22.
    private List<Process> Processes(string user)
    {
        // Rocky has its own few, the ones its "ss" and "systemctl" speak of.
        if (machine.IsRocky) return RockyProcesses();
        var list = new List<Process>
        {
            new(1, "root", "systemd", "/sbin/init", 0, 12800),
            new(812, "root", "sshd", "sshd: /usr/sbin/sshd -D [listener] 0 of 10-100 startups", 0, 9200),
            new(600, "systemd-resolve", "systemd-resolve", "/usr/lib/systemd/systemd-resolved", 0, 12900),
        };
        if (machine.Active)
            list.Add(new(1412, LabService.User, "python3", $"/usr/bin/python3 {LabService.ProgramPath}", 0, 19800, LabService.Unit + ".service"));
        foreach (var (pid, name, s) in WebProcesses())
            list.Add(new(pid, s.User, "python3", $"/usr/bin/python3 -m http.server --bind {s.Address} --directory {s.Directory} {s.Port}", 0, 18400, name));
        if (machine.Units.GetValueOrDefault(Runaway.Unit) is { Active: true })
            list.Add(new(1900, "nobody", "sh", $"/bin/sh -c {Runaway.Loop}", RunawayCpu, 1900, Runaway.Unit));
        if (machine.Units.GetValueOrDefault(Collector.Unit) is { Active: true })
            list.Add(new(2100, "root", "sleep", "sleep infinity", 0, 1100, Collector.Unit));
        list.Add(new(2001, SimMachine.Learner, "bash", "-bash", 0, 5200, Tty: "pts/0"));
        return list;
    }

    private bool Busy => machine.Units.GetValueOrDefault(Runaway.Unit) is { Active: true };

    /// <summary>
    /// The learner's own web servers that are running. Each number comes from the unit's name, so stopping one does not
    /// hand its number to another.
    /// </summary>
    private IEnumerable<(int Pid, string Unit, SimMachine.WebServer Server)> WebProcesses()
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in machine.Units.Where(u => SimMachine.WebServerOf(u.Value) is not null).Select(u => u.Key).Order(StringComparer.Ordinal))
        {
            var pid = 1500 + name.Aggregate(0, (hash, c) => (hash * 31 + c) % 400);
            while (numbers.ContainsValue(pid)) pid++;
            numbers[name] = pid;
        }
        foreach (var (name, unit) in machine.Units)
            if (unit.Active && SimMachine.WebServerOf(unit) is { } server) yield return (numbers[name], name, server);
    }

    private List<Process> RockyProcesses()
    {
        var list = new List<Process> { new(1, "root", "systemd", "/usr/lib/systemd/systemd", 0, 13100) };
        if (machine.Files.ContainsKey(SimMachine.FirewalldRunning))
            list.Add(new(790, "root", "firewalld", "/usr/bin/python3 -s /usr/sbin/firewalld --nofork --nopid", 0, 41200));
        list.Add(new(812, "root", "sshd", "sshd: /usr/sbin/sshd -D [listener] 0 of 10-100 startups", 0, 9200));
        if (machine.HttpdPort is not null) list.Add(new(1300, "apache", "httpd", "/usr/sbin/httpd -DFOREGROUND", 0, 11800));
        list.Add(new(2001, SimMachine.Learner, "bash", "-bash", 0, 5200, Tty: "pts/0"));
        return list;
    }

    private static double? CpuQuota(SimUnit unit) =>
        double.TryParse(SimMachine.Setting(unit, "CPUQuota")?.TrimEnd('%'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var share) ? share : null;

    // A CPUQuota= on the unit holds the loop to that share of the processor.
    private double RunawayCpu => CpuQuota(machine.Units[Runaway.Unit]) is { } share ? Math.Min(share, 99.3) : 99.3;

    private DateTime LoggedIn => machine.Now.AddMinutes(-17);

    private static string Stamp(DateTime at, string format) => at.ToString(format, CultureInfo.InvariantCulture);

    private string Load => Busy ? "1.02, 0.97, 0.88" : "0.00, 0.01, 0.00";

    private string UptimeLine() =>
        $" {Stamp(machine.Now, "HH:mm:ss")} up {UpFor.Days} days, {UpFor.Hours,2}:{UpFor.Minutes:00},  1 user,  load average: {Load}";

    private Result Uptime(List<string> args) => args switch
    {
        [] => new Result(UptimeLine() + "\n"),
        ["-p" or "--pretty"] => new Result($"up {UpFor.Days} days, {UpFor.Hours} hours, {UpFor.Minutes} minutes\n"),
        ["-s" or "--since"] => new Result(Stamp(machine.Now - UpFor, "yyyy-MM-dd HH:mm:ss") + "\n"),
        _ => Fail($"uptime: invalid option -- '{args[0].TrimStart('-')}'"),
    };

    // total, used, free, shared, buff/cache, available, in KiB.
    private static readonly int[] Memory = [2014208, 412672, 1024000, 1280, 577536, 1601536];
    private const int Swap = 2097148;

    private Result Free(List<string> args)
    {
        if (args.FirstOrDefault(a => a is not ("-h" or "--human" or "-m" or "--mebi" or "-g" or "--gibi" or "-k" or "--kibi")) is { } bad)
            return Fail($"free: invalid option -- '{bad.TrimStart('-')}'");
        string Size(int kib) => args.LastOrDefault() switch
        {
            "-h" or "--human" => kib == 0 ? "0B"
                : kib >= 10 * 1048576 ? $"{kib / 1048576}Gi"
                : kib >= 1048576 ? (kib / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + "Gi"
                : kib >= 10240 ? $"{kib / 1024}Mi" : (kib / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + "Mi",
            "-m" or "--mebi" => (kib / 1024).ToString(CultureInfo.InvariantCulture),
            "-g" or "--gibi" => (kib / 1048576).ToString(CultureInfo.InvariantCulture),
            _ => kib.ToString(CultureInfo.InvariantCulture),
        };
        string Row(string label, params int[] values) => $"{label,-8}" + string.Concat(values.Select((v, i) => i == 0 ? $"{Size(v),12}" : $"{Size(v),12}")) + "\n";
        return new Result("               total        used        free      shared  buff/cache   available\n"
            + Row("Mem:", Memory) + Row("Swap:", Swap, 0, Swap));
    }

    private Result Uname(List<string> args)
    {
        var letters = string.Concat(args.Select(a => a switch
        {
            "--all" => "a", "--kernel-name" => "s", "--nodename" => "n", "--kernel-release" => "r", "--machine" => "m", "--operating-system" => "o",
            _ => a.StartsWith('-') ? a[1..] : "?",
        }));
        if (letters.Length == 0) letters = "s";
        if (letters.Any(c => !"asnrvmpio".Contains(c))) return Fail($"uname: invalid option -- '{letters.First(c => !"asnrvmpio".Contains(c))}'\nTry 'uname --help' for more information.");
        const string version = "#45-Ubuntu SMP PREEMPT_DYNAMIC Fri Aug 30 12:02:04 UTC 2024";
        var all = letters.Contains('a');
        (char Flag, string Value)[] parts =
            [('s', "Linux"), ('n', machine.Name), ('r', Kernel), ('v', version), ('m', "x86_64"), ('p', "x86_64"), ('i', "x86_64"), ('o', "GNU/Linux")];
        return new Result(string.Join(' ', parts.Where(p => all || letters.Contains(p.Flag)).Select(p => p.Value)) + "\n");
    }

    private Result Top(List<string> args)
    {
        var processes = Processes("root").OrderByDescending(p => p.Cpu).ThenBy(p => p.Pid).ToList();
        var running = Busy ? 2 : 1;
        var text = new StringBuilder()
            .Append($"top - {UptimeLine().TrimStart()}\n")
            .Append($"Tasks: {processes.Count,3} total, {running,3} running, {processes.Count - running,3} sleeping,   0 stopped,   0 zombie\n")
            .Append(Busy ? string.Create(CultureInfo.InvariantCulture, $"%Cpu(s): {RunawayCpu,4:0.0} us,  0.7 sy,  0.0 ni, {99.3 - RunawayCpu,4:0.0} id,  0.0 wa,  0.0 hi,  0.0 si,  0.0 st\n")
                : "%Cpu(s):  0.0 us,  0.3 sy,  0.0 ni, 99.7 id,  0.0 wa,  0.0 hi,  0.0 si,  0.0 st\n")
            .Append("MiB Mem :   1967.0 total,   1000.0 free,    403.0 used,    564.0 buff/cache\n")
            .Append("MiB Swap:   2048.0 total,   2048.0 free,      0.0 used.   1564.0 avail Mem\n\n")
            .Append("    PID USER      PR  NI    VIRT    RES    SHR S  %CPU  %MEM     TIME+ COMMAND\n");
        foreach (var p in processes)
        {
            var owner = p.User.Length > 8 ? p.User[..7] + "+" : p.User;
            text.Append(CultureInfo.InvariantCulture,
                $"{p.Pid,7} {owner,-8}  20   0 {p.Kib * 4,7} {p.Kib,6} {p.Kib / 2,6} {(p.Cpu > 0 ? 'R' : 'S')} {p.Cpu,5:0.0} {p.Kib * 100.0 / Memory[0],5:0.0} {(p.Cpu > 0 ? "42:07.31" : " 0:00.12"),9} {p.Name}\n");
        }
        return new Result(text.ToString());
    }

    private Result Pgrep(string command, List<string> args, string user)
    {
        var signal = 15;
        if (command == "pkill" && args.Count > 0 && args[0].Length > 1 && args[0][0] == '-' && Signal(args[0][1..]) is { } given)
        {
            signal = given;
            args = args.Skip(1).ToList();
        }
        bool full = false, names = false, lines = false, exact = false;
        string? owner = null, pattern = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "-u" && i + 1 < args.Count) owner = args[++i];
            else if (args[i].Length > 1 && args[i][0] == '-')
            {
                foreach (var c in args[i][1..])
                {
                    if (c == 'f') full = true;
                    else if (c == 'l') names = true;
                    else if (c == 'a') lines = true;
                    else if (c == 'x') exact = true;
                    else return Fail($"{command}: invalid option -- '{c}'", 2);
                }
            }
            else if (pattern is null) pattern = args[i];
            else return Fail($"{command}: only one pattern can be provided\nTry `{command} --help' for more information.", 2);
        }
        if (pattern is null && owner is null) return Fail($"{command}: no matching criteria specified\nTry `{command} --help' for more information.", 2);
        System.Text.RegularExpressions.Regex match;
        try { match = new(exact ? $@"\A(?:{pattern})\z" : pattern ?? "", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)); }
        catch (ArgumentException) { return Fail($"{command}: regex error", 2); }
        var found = Processes(user).Where(p => (owner is null || p.User == owner) && match.IsMatch(full ? p.CommandLine : p.Name)).ToList();
        if (found.Count == 0) return new Result("", 1);
        if (command == "pgrep")
            return new Result(Join(found.Select(p => lines ? $"{p.Pid} {p.CommandLine}" : names ? $"{p.Pid} {p.Name}" : $"{p.Pid}")));
        var errors = new StringBuilder();
        foreach (var p in found)
            if (Send(p, signal, user) is { } why) errors.Append($"pkill: killing pid {p.Pid} failed: {why}\n");
        return new Result("", errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    private Result Pidof(List<string> args)
    {
        var names = args.Where(a => !a.StartsWith('-')).Select(a => a[(a.LastIndexOf('/') + 1)..]).ToList();
        var pids = Processes("root").Where(p => names.Contains(p.Name)).Select(p => p.Pid).OrderDescending().ToList();
        return pids.Count == 0 ? new Result("", 1) : new Result(string.Join(' ', args.Contains("-s") ? pids.Take(1) : pids) + "\n");
    }

    private static readonly string[] SignalNames =
    [
        "", "HUP", "INT", "QUIT", "ILL", "TRAP", "ABRT", "BUS", "FPE", "KILL", "USR1", "SEGV", "USR2", "PIPE", "ALRM", "TERM",
        "STKFLT", "CHLD", "CONT", "STOP", "TSTP", "TTIN", "TTOU", "URG", "XCPU", "XFSZ", "VTALRM", "PROF", "WINCH", "IO", "PWR", "SYS",
    ];

    private static string SignalName(int number) => number < SignalNames.Length ? SignalNames[number]
        : number == 34 ? "RTMIN" : number == 64 ? "RTMAX" : number < 50 ? $"RTMIN+{number - 34}" : $"RTMAX-{64 - number}";

    private static int? Signal(string name)
    {
        if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return number is (>= 0 and <= 31) or (>= 34 and <= 64) ? number : null;
        var bare = name.ToUpperInvariant() is var upper && upper.StartsWith("SIG", StringComparison.Ordinal) ? upper[3..] : name.ToUpperInvariant();
        var at = Array.IndexOf(SignalNames, bare);
        return at > 0 ? at : null;
    }

    /// <summary>kill -l, as bash lays it out, or the name or number of one signal.</summary>
    private static Result SignalList(List<string> names)
    {
        if (names.Count == 0)
        {
            var all = Enumerable.Range(1, 64).Where(n => n is not (32 or 33)).Select(n => $"{n,2}) SIG{SignalName(n)}").ToList();
            return new Result(Join(all.Chunk(5).Select(row => string.Join('\t', row) + (row.Length < 5 ? "\t" : ""))));
        }
        var output = new StringBuilder();
        foreach (var name in names)
        {
            if (Signal(name) is not { } found) return Fail($"bash: kill: {name}: invalid signal specification");
            output.Append(int.TryParse(name, out _) ? SignalName(found) : found.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        return new Result(output.ToString());
    }

    private Result Kill(List<string> args, string user)
    {
        const string usage = "kill: usage: kill [-s sigspec | -n signum | -sigspec] pid | jobspec ... or kill -l [sigspec]";
        if (args is ["-l" or "-L", .. var names]) return SignalList(names);
        var signal = 15;
        if (args.Count > 1 && args[0] is "-s" or "-n")
        {
            if (Signal(args[1]) is not { } named) return Fail($"bash: kill: {args[1]}: invalid signal specification");
            (signal, args) = (named, args.Skip(2).ToList());
        }
        else if (args.Count > 0 && args[0].Length > 1 && args[0][0] == '-')
        {
            if (Signal(args[0][1..]) is not { } named) return Fail($"bash: kill: {args[0][1..]}: invalid signal specification");
            (signal, args) = (named, args.Skip(1).ToList());
        }
        if (args.Count == 0) return Fail(usage, 2);
        var errors = new StringBuilder();
        foreach (var target in args)
        {
            if (!int.TryParse(target, out var pid)) errors.Append($"bash: kill: {target}: arguments must be process or job IDs\n");
            else if (Processes(user).FirstOrDefault(p => p.Pid == pid) is not { } process) errors.Append($"bash: kill: ({pid}) - No such process\n");
            else if (Send(process, signal, user) is { } why) errors.Append($"bash: kill: ({pid}) - {why}\n");
        }
        return new Result("", errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    /// <summary>Delivers a signal and lets systemd react. Returns null on success, otherwise the reason.</summary>
    private string? Send(Process process, int signal, string user)
    {
        if (user != "root" && process.User != user) return "Operation not permitted";
        // init ignores what it has no handler for, and these signals stop, wake or tell a process something without ending it.
        if (signal is 0 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 28 || process.Pid == 1) return null;
        if (process.Pid == 2001) return signal == 9 ? "the simulated server keeps your own shell open; type exit to leave" : null;
        if (process.Unit is null) return "the simulated server keeps sshd and its other system services running, so that you are not locked out";

        // To systemd, SIGTERM, SIGHUP, SIGINT and SIGPIPE are a clean stop; any other signal is a failure.
        var failed = signal is not (1 or 2 or 13 or 15);
        var own = machine.Units.GetValueOrDefault(process.Unit);
        var restart = own is not null ? SimMachine.Setting(own, "Restart")
            : machine.ServiceSettings().GetValueOrDefault("Restart");
        var comesBack = restart == "always" || (failed && restart is "on-failure" or "on-abnormal" or "on-abort");
        machine.Log("systemd[1]", $"{process.Unit}: Main process exited, code=killed, status={signal}/{SignalName(signal)}");
        if (failed) machine.Log("systemd[1]", $"{process.Unit}: Failed with result 'signal'.");
        else machine.Log("systemd[1]", $"{process.Unit}: Deactivated successfully.");
        if (comesBack)
        {
            machine.Log("systemd[1]", $"{process.Unit}: Scheduled restart job, restart counter is at 1.");
            if (own is null) machine.Start();
            else machine.Log("systemd[1]", $"Started {process.Unit}.");
        }
        else if (own is null) (machine.Active, machine.Failed, machine.ListeningPort) = (false, failed, 0);
        // The collector's deleted log goes once the process holding it open has gone.
        else if (process.Unit == Collector.Unit) { machine.Units[process.Unit] = own with { Active = false, Failed = failed }; machine.Files.Remove(SimMachine.CollectorOutput); }
        else machine.Units[process.Unit] = own with { Active = false, Failed = failed };
        return null;
    }

    private Result Lsof(List<string> args, string user)
    {
        bool internet = false, numericPorts = false, numericHosts = false, listen = false, terse = false, unlinked = false;
        int? port = null, pid = null;
        string? path = null, command = null, owner = null;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith("-i", StringComparison.Ordinal))
            {
                internet = true;
                var spec = a.Length > 2 ? a[2..] : i + 1 < args.Count && args[i + 1].Contains(':') ? args[++i] : "";
                if (spec.Contains(':'))
                {
                    if (!int.TryParse(spec[(spec.IndexOf(':') + 1)..], out var p)) return Fail($"lsof: unacceptable port specification in: -i {spec}");
                    port = p;
                }
            }
            else if (a == "-sTCP:LISTEN") listen = true;
            else if (a == "+L1") unlinked = true;
            else if (a.StartsWith('+')) return Fail($"lsof: the simulated server only has +L1, not {a}");
            else if (a == "-c" && i + 1 < args.Count) command = args[++i];
            else if (a == "-u" && i + 1 < args.Count) owner = args[++i];
            else if (a == "-p" && i + 1 < args.Count && int.TryParse(args[i + 1], out var p)) { pid = p; i++; }
            else if (a.StartsWith('-') && a.Length > 1 && a[1..].All(c => c is 'n' or 'P' or 't'))
            {
                numericHosts |= a.Contains('n');
                numericPorts |= a.Contains('P');
                terse |= a.Contains('t');
            }
            else if (a.StartsWith('-')) return Fail($"lsof: illegal option character: {a.TrimStart('-')}");
            else path = a;
        }
        if (path is not null && !machine.Files.ContainsKey(Full(path)))
            return Fail($"lsof: status error on {path}: No such file or directory");

        if (owner is not null && Getent(["passwd", owner]).Code != 0)
            return Fail($"lsof: can't get UID for {owner}");

        // Without sudo, only your own processes can be looked into.
        var visible = Processes(user).Where(p => (user == "root" || p.User == user) && (pid is null || p.Pid == pid)
            && (owner is null || p.User == owner) && (command is null || p.Name.StartsWith(command, StringComparison.Ordinal))).ToList();
        var rows = new List<(Process Owner, string Fd, string Type, string Node, string Name, int? Deleted)>();
        // The collector's log: deleted, but still open as its standard output, so its space is not free.
        var held = machine.Files.GetValueOrDefault(SimMachine.CollectorOutput) is { } open && !internet
            && (path is null || Full(path) == Collector.Folder)
            ? open.Content.Length > 0 ? 4 * 1024 * 1024 : 0 : (int?)null;
        foreach (var p in visible)
        {
            if (p.Unit == Collector.Unit && held is { } bytes)
                rows.Add((p, "1w", "REG", "", Collector.Log + " (deleted)", bytes));
            if (unlinked || path is not null && Full(path) == Collector.Folder) continue;
            (string Address, int Port)? socket = p.Name == "sshd" ? ("*", 22)
                : p.Name == "httpd" && machine.HttpdPort is { } served ? ("*", served)
                : p.Pid == 1412 ? ("127.0.0.1", machine.ListeningPort)
                : p.Unit is not null && machine.Units.GetValueOrDefault(p.Unit) is { } unit && SimMachine.WebServerOf(unit) is { } web
                    ? (web.Address == "0.0.0.0" ? "*" : web.Address, web.Port) : null;
            var script = p.Pid == 1412 ? LabService.ProgramPath : null;
            if (!internet)
            {
                if (path is not null)
                {
                    // Only a running program's own file stays open.
                    if (Full(path) == script) rows.Add((p, "3r", "REG", "", script, null));
                    continue;
                }
                var home = p.Pid == 2001 ? Cwd : p.Unit is not null && machine.Units.GetValueOrDefault(p.Unit) is { } u && SimMachine.WebServerOf(u) is { } w ? w.Directory : "/";
                var program = p.Name switch { "python3" => "/usr/bin/python3.12", "sh" => "/usr/bin/dash", "bash" => "/usr/bin/bash", "sshd" => "/usr/sbin/sshd", _ => "/usr/lib/systemd/systemd" };
                rows.Add((p, "cwd", "DIR", "", home.Length == 0 ? "/" : home, null));
                rows.Add((p, "txt", "REG", "", program, null));
            }
            if (socket is not { } s || (port is not null && s.Port != port) || path is not null) continue;
            var host = !numericHosts && s.Address == "127.0.0.1" ? "localhost" : s.Address == "::1" ? "[::1]" : s.Address;
            var service = numericPorts ? $"{s.Port}" : s.Port switch { 22 => "ssh", 80 => "http", 8080 => "http-alt", _ => $"{s.Port}" };
            rows.Add((p, "3u", s.Address == "::1" ? "IPv6" : "IPv4", "TCP", $"{host}:{service} (LISTEN)", null));
        }
        _ = listen; // every socket modelled here is a listening one
        // +L1 on its own names nothing to search for, so finding nothing is not a failure.
        if (rows.Count == 0) return new Result("", unlinked && !internet && pid is null && command is null && owner is null && path is null ? 0 : 1);
        if (terse) return new Result(Join(rows.Select(r => $"{r.Owner.Pid}").Distinct()));
        string Row((Process Owner, string Fd, string Type, string Node, string Name, int? Deleted) r)
        {
            var device = r.Node == "TCP" ? "0t0" : r.Deleted is null ? "8,2" : "0,44";
            var size = r.Node == "TCP" ? "0t0" : (r.Deleted ?? 4096).ToString(CultureInfo.InvariantCulture);
            // +L1 adds the number of names each file still has.
            var links = unlinked ? $" {(r.Deleted is null ? 1 : 0),5}" : "";
            return $"{r.Owner.Name,-8} {r.Owner.Pid,5} {r.Owner.User,9} {r.Fd,4} {r.Type,6} {device,6} {size,8}{links} {r.Node,4} {r.Name}";
        }
        return new Result($"COMMAND    PID      USER   FD   TYPE DEVICE SIZE/OFF{(unlinked ? " NLINK" : "")} NODE NAME\n" + Join(rows.Select(Row)));
    }

    // ---- ps ----------------------------------------------------------------------------------

    private static readonly string[] PsColumns = ["pid", "ppid", "user", "uid", "comm", "cmd", "args", "command", "%cpu", "pcpu", "%mem", "pmem", "stat", "tty", "rss", "vsz", "etime", "time", "start"];

    private const string PsUsage = "\n\nUsage:\n ps [options]\n\n Try 'ps --help <simple|list|output|threads|misc|all>'\n  or 'ps --help <s|l|o|t|m|a>'\n for additional help text.\n\nFor more details see ps(1).";

    /// <summary>ps in its everyday forms: plain, aux, -ef, -e, with -u, -p, -C, -o, --sort and --no-headers.</summary>
    private Result Ps(List<string> args, string user)
    {
        bool all = false, bsd = false, full = false, headers = true, anyTty = false;
        bool? bare = null;
        string? sort = null;
        List<string>? columns = null;
        List<string>? users = null, pids = null, names = null;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            string? Next()
            {
                if (a.Length > 2 && a[0] == '-' && a[1] != '-') return a[2..];
                return i + 1 < args.Count ? args[++i] : null;
            }
            if (a.StartsWith("--sort", StringComparison.Ordinal)) { sort = a.Contains('=') ? a[(a.IndexOf('=') + 1)..] : Next(); continue; }
            if (a is "--no-headers" or "--no-heading") { headers = false; continue; }
            if (a.StartsWith("--", StringComparison.Ordinal)) return Fail($"error: unknown gnu long option\n\nUsage:\n ps [options]\n\n Try 'ps --help <simple|list|output|threads|misc|all>'\n  or 'ps --help <s|l|o|t|m|a>'\n for additional help text.\n\nFor more details see ps(1).");
            if (!a.StartsWith('-'))
            {
                // BSD options come without a dash: a, u, x and their like.
                foreach (var c in a)
                {
                    if (c is 'a' or 'x') { all = all || c == 'a' || c == 'x'; anyTty |= c == 'x'; }
                    else if (c == 'u') bsd = true;
                    else if (c is 'w' or 'f' or 'e') continue;
                    else return Fail($"error: unsupported option (BSD syntax)\n\nUsage:\n ps [options]\n\n Try 'ps --help <simple|list|output|threads|misc|all>'\n  or 'ps --help <s|l|o|t|m|a>'\n for additional help text.\n\nFor more details see ps(1).");
                }
                if (a.Contains('a') || a.Contains('x')) all = a.Contains('x') || all;
                continue;
            }
            switch (a[1])
            {
                case 'e' or 'A': all = true; full |= a.Contains('f') || a.Contains('F'); break;
                case 'f' or 'F': full = true; all |= a.Contains('e'); break;
                case 'a' or 'x': all |= a[1] == 'x'; break;
                case 'u' or 'U': users = Next()?.Split(',').ToList(); if (users is null) return Fail("error: list of users must follow -u"); break;
                case 'p' or 'q': pids = Next()?.Split(',').ToList(); if (pids is null) return Fail($"error: List of process IDs must follow -{a[1]}.{PsUsage}"); break;
                case 'C': names = Next()?.Split(',').ToList(); if (names is null) return Fail("error: list of command names must follow -C"); break;
                case 'o':
                    var list = Next();
                    if (list is null) return Fail("error: improper format list");
                    columns ??= [];
                    columns.AddRange(list.Split(',').Select(c => c.Split('=')[0]));
                    // "comm=" gives a column an empty heading, and no heading line is printed when all are empty.
                    bare = (bare ?? true) && list.Split(',').All(c => c.EndsWith('='));
                    break;
                default:
                    return Fail($"error: unsupported SysV option\n\nUsage:\n ps [options]\n\n Try 'ps --help <simple|list|output|threads|misc|all>'\n  or 'ps --help <s|l|o|t|m|a>'\n for additional help text.\n\nFor more details see ps(1).");
            }
        }
        if (columns?.FirstOrDefault(c => !PsColumns.Contains(c)) is { } unknown) return Fail($"error: unknown user-defined format specifier \"{unknown}\"\n\nUsage:\n ps [options]\n\n Try 'ps --help <simple|list|output|threads|misc|all>'\n  or 'ps --help <s|l|o|t|m|a>'\n for additional help text.\n\nFor more details see ps(1).");

        var processes = Processes(user);
        // ps itself is running too, from the learner's shell.
        processes.Add(new(2002, user, "ps", "ps " + string.Join(' ', args), 0, 4100, Tty: "pts/0"));
        IEnumerable<Process> chosen = processes.OrderBy(p => p.Pid);
        var selected = users is not null || pids is not null || names is not null;
        if (selected)
            chosen = chosen.Where(p => (users?.Contains(p.User) ?? false) || (pids?.Contains(p.Pid.ToString(CultureInfo.InvariantCulture)) ?? false) || (names?.Contains(p.Name) ?? false));
        else if (!all) chosen = chosen.Where(p => p.Tty == "pts/0" && (p.User == user || bsd));
        columns ??= bsd ? ["user", "pid", "%cpu", "%mem", "vsz", "rss", "tty", "stat", "start", "time", "command"]
            : full ? ["uid", "pid", "ppid", "c", "stime", "tty", "time", "cmd"]
            : all && anyTty ? ["pid", "tty", "stat", "time", "command"]
            : ["pid", "tty", "time", "cmd-short"];
        var rows = chosen.ToList();
        if (sort is not null)
        {
            foreach (var key in sort.Split(',').Reverse())
            {
                var descending = key.StartsWith('-');
                var name = key.TrimStart('-', '+');
                Func<Process, IComparable> by = name switch
                {
                    "%cpu" or "pcpu" => p => p.Cpu, "%mem" or "pmem" or "rss" or "vsz" => p => p.Kib, "pid" => p => p.Pid,
                    "user" => p => p.User, "comm" or "cmd" => p => p.Name, _ => p => p.Pid,
                };
                rows = (descending ? rows.OrderByDescending(by) : rows.OrderBy(by)).ToList();
            }
        }
        string Cell(Process p, string column) => column switch
        {
            "pid" => p.Pid.ToString(CultureInfo.InvariantCulture),
            "ppid" => (p.Pid == 1 ? 0 : p.Pid is 2001 or 2002 ? (p.Pid == 2002 ? 2001 : 812) : 1).ToString(CultureInfo.InvariantCulture),
            "user" => p.User.Length > 8 ? p.User[..7] + "+" : p.User,
            "uid" => p.User.Length > 8 ? p.User[..7] + "+" : p.User,
            "comm" or "cmd-short" => p.Name,
            "cmd" or "args" or "command" => p.CommandLine,
            "%cpu" or "pcpu" => p.Cpu.ToString("0.0", CultureInfo.InvariantCulture),
            "%mem" or "pmem" => (p.Kib * 100.0 / Memory[0]).ToString("0.0", CultureInfo.InvariantCulture),
            "vsz" => (p.Kib * 4).ToString(CultureInfo.InvariantCulture),
            "rss" => p.Kib.ToString(CultureInfo.InvariantCulture),
            "tty" => p.Tty,
            "stat" => p.Cpu > 0 ? "R" : p.Pid == 2002 ? "R+" : p.Pid == 2001 ? "Ss" : "Ss",
            "start" or "stime" => Stamp(machine.Now - (p.Pid < 1000 ? UpFor : TimeSpan.FromMinutes(17)), "HH:mm"),
            "time" => full || columns.Contains("cmd-short") ? (p.Cpu > 0 ? "00:42:07" : "00:00:00") : p.Cpu > 0 ? "42:07" : "0:00",
            "c" => ((int)p.Cpu).ToString(CultureInfo.InvariantCulture),
            "etime" => p.Pid < 1000 ? $"{UpFor.Days}-{UpFor.Hours:00}:{UpFor.Minutes:00}:00" : "17:00",
            _ => "",
        };
        static string Title(string column) => column switch
        {
            "cmd-short" or "cmd" => "CMD", "args" or "command" or "comm" => "COMMAND", "%cpu" or "pcpu" => "%CPU", "%mem" or "pmem" => "%MEM", "stime" => "STIME",
            _ => column.ToUpperInvariant(),
        };
        static bool Left(string column) => column is "user" or "uid" or "comm" or "cmd" or "args" or "command" or "cmd-short" or "tty" or "stat" or "start" or "stime";
        var table = rows.Select(p => columns.Select(c => Cell(p, c)).ToArray()).ToList();
        var widths = columns.Select((c, i) => Math.Max(c switch { "pid" or "ppid" => 5, "user" or "uid" => 8, "tty" => 8, "vsz" => 6, "rss" => 5, "c" => 2, "stat" => 4, "start" or "stime" => 5, "time" => full || columns.Contains("cmd-short") ? 8 : 6, _ => Title(c).Length },
            table.Select(r => r[i].Length).DefaultIfEmpty(0).Max())).ToList();
        var text = new StringBuilder();
        void Line(IReadOnlyList<string> cells)
        {
            var line = new StringBuilder();
            for (var i = 0; i < cells.Count; i++)
            {
                if (i > 0) line.Append(' ');
                var last = i == cells.Count - 1;
                line.Append(last && Left(columns[i]) ? cells[i] : Left(columns[i]) ? cells[i].PadRight(widths[i]) : cells[i].PadLeft(widths[i]));
            }
            text.Append(line.ToString().TrimEnd()).Append('\n');
        }
        if (headers && bare != true) Line(columns.Select(Title).ToList());
        foreach (var row in table) Line(row);
        return new Result(text.ToString(), rows.Count == 0 && selected ? 1 : 0);
    }

    // ---- the session and the commands themselves ---------------------------------------------

    private Result Date(List<string> args)
    {
        var utc = args.Remove("-u") | args.Remove("--utc");
        var instant = machine.Clock.GetUtcNow();
        var offset = machine.Clock.LocalTimeZone.GetUtcOffset(instant);
        var now = utc ? instant.UtcDateTime : machine.Now;
        var zone = utc || machine.Clock.LocalTimeZone.BaseUtcOffset == TimeSpan.Zero ? "UTC"
            : (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hh", CultureInfo.InvariantCulture);
        string Part(char c) => c switch
        {
            'Y' => Stamp(now, "yyyy"), 'm' => Stamp(now, "MM"), 'd' => Stamp(now, "dd"), 'H' => Stamp(now, "HH"),
            'M' => Stamp(now, "mm"), 'S' => Stamp(now, "ss"), 'F' => Stamp(now, "yyyy-MM-dd"), 'T' => Stamp(now, "HH:mm:ss"),
            'a' => Stamp(now, "ddd"), 'b' => Stamp(now, "MMM"), 'e' => $"{now.Day,2}", 'Z' => zone, '%' => "%",
            's' => instant.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            _ => "%" + c,
        };
        string Format(string pattern)
        {
            var text = new StringBuilder();
            for (var i = 0; i < pattern.Length; i++)
                text.Append(pattern[i] == '%' && i + 1 < pattern.Length ? Part(pattern[++i]) : pattern[i].ToString());
            return text.Append('\n').ToString();
        }
        return args switch
        {
            [] => new Result(Format("%a %b %e %T %Z %Y")),
            [var f] when f.StartsWith('+') => new Result(Format(f[1..])),
            ["-I"] => new Result(Format("%F")),
            [var f, ..] when f.StartsWith('-') => Fail($"date: invalid option -- '{f.TrimStart('-')}'\nTry 'date --help' for more information."),
            _ => Fail($"date: invalid date '{args[0]}'"),
        };
    }

    private Result Environ(string command, List<string> args, string user)
    {
        var variables = Environment(user);
        if (args.Count == 0) return new Result(Join(variables.Select(v => $"{v.Name}={v.Value}")));
        if (command == "env") return Fail("env: the simulated server only lists the environment");
        var values = args.Select(a => variables.FirstOrDefault(v => v.Name == a).Value).ToList();
        return new Result(Join(values.OfType<string>()), values.Any(v => v is null) ? 1 : 0);
    }

    // Part of the shell, so there is no file to find.
    private static readonly string[] Builtins = ["cd", "exit", "help", "history"];

    private string? Program(string name, string user)
    {
        if (name is "useradd" or "usermod" or "groupadd" or "nft") return "/usr/sbin/" + name;
        if (name is "python3" or "bash" or "sh" or "sleep" || (!Builtins.Contains(name)
                && Names.Concat(TextNames).Concat(SystemNames).Concat(NetworkNames).Contains(name)))
            return "/usr/bin/" + name;
        foreach (var path in name.Contains('/') ? [Full(name)] : new[] { "/usr/local/bin/" + name })
            if (machine.Files.TryGetValue(path, out var file) && !file.IsDirectory && (file.Mode & 0b001_001_001) != 0 && machine.Allows(file, user, 1))
                return name.Contains('/') ? name : path;
        return null;
    }

    private Result Which(List<string> args, string user)
    {
        var found = args.Where(a => !a.StartsWith('-')).Select(a => Program(a, user)).ToList();
        return new Result(Join(found.OfType<string>()), found.Count == 0 || found.Any(p => p is null) ? 1 : 0);
    }

    private static readonly Dictionary<string, (string Summary, string Synopsis, string Text)> Manuals = new(StringComparer.Ordinal)
    {
        ["cat"] = ("concatenate files and print on the standard output", "cat [FILE]...", "Shows what is in files."),
        ["chmod"] = ("change file mode bits", "chmod MODE FILE...", "MODE is octal (640) or symbolic (u+x, g-w). 4 is read, 2 write, 1 execute."),
        ["chown"] = ("change file owner and group", "chown OWNER[:GROUP] FILE...", "Changing an owner needs root."),
        ["curl"] = ("transfer a URL", "curl [options] URL", "-i includes the response headers, -I asks for headers only."),
        ["df"] = ("report file system disk space usage", "df [OPTION]... [FILE]...", "-h shows sizes people can read."),
        ["du"] = ("estimate file space usage", "du [OPTION]... [FILE]...", "-h shows sizes people can read, -s only a total."),
        ["grep"] = ("print lines that match patterns", "grep [-i] [-v] PATTERN [FILE...]", "-i ignores case, -v shows the lines that do not match."),
        ["journalctl"] = ("print log entries from the systemd journal", "journalctl [-u UNIT] [-n LINES] [-p LEVEL] [--since TIME] [-r] [-o cat]", "-u limits the output to one unit, -p err to errors, --since \"10 minutes ago\" to what is recent."),
        ["kill"] = ("send a signal to a process", "kill [-SIGNAL] PID...", "The default is TERM, which asks a process to end. KILL (9) cannot be refused. A service that systemd manages is better stopped with systemctl."),
        ["ls"] = ("list directory contents", "ls [-l] [-a] [-d] [FILE]...", "-l shows owner, group, mode and size."),
        ["lsof"] = ("list open files", "lsof [-i [:PORT]] [-p PID] [-c NAME] [-u USER] [+L1] [FILE]", "-i lists network sockets, +L1 files that were deleted while still open. Use sudo to see other users' processes."),
        ["pgrep"] = ("look up processes by name", "pgrep [-a] [-l] [-f] [-u USER] PATTERN", "-f matches the whole command line."),
        ["ps"] = ("report a snapshot of the current processes", "ps [aux]", "Shows what is running, and as which user."),
        ["ss"] = ("investigate sockets", "ss -ltnp", "-l listening, -t TCP, -n numbers, -p the process (needs root for others')."),
        ["systemctl"] = ("control the systemd system and service manager", "systemctl COMMAND UNIT", "status, start, stop, restart, enable, disable, cat, daemon-reload."),
        ["top"] = ("display Linux processes", "top [-b] [-n COUNT]", "Shows processes by processor use."),
    };

    private static Result Man(List<string> args)
    {
        if (args.LastOrDefault() is not { } name) return Fail("What manual page do you want?\nFor example, try 'man man'.");
        if (!Manuals.TryGetValue(name, out var page)) return Fail($"No manual entry for {name}", 16);
        var title = name.ToUpperInvariant() + "(1)";
        return new Result($"{title}\n\nNAME\n       {name} - {page.Summary}\n\nSYNOPSIS\n       {page.Synopsis}\n\nDESCRIPTION\n       {page.Text}\n");
    }

    // ---- devices and the kernel --------------------------------------------------------------

    private bool HasSmallDisk => machine.Files.ContainsKey(BackupJob.Destination);

    // The backup folder, when there is one, is memory-backed, so it is no block device: see mount and df.
    private Result Lsblk() => new(
        "NAME   MAJ:MIN RM SIZE RO TYPE MOUNTPOINTS\n"
        + "sda      8:0    0  25G  0 disk \n"
        + "├─sda1   8:1    0   1M  0 part \n"
        + "└─sda2   8:2    0  25G  0 part /\n");

    private Result Mount(List<string> args, string user)
    {
        if (args.Count > 0 && args is not ["-l"])
            return Fail(user == "root" ? "mount: the simulated server only lists what is mounted" : "mount: only root can use these options", user == "root" ? 1 : 32);
        return new Result("sysfs on /sys type sysfs (rw,nosuid,nodev,noexec,relatime)\n"
            + "proc on /proc type proc (rw,nosuid,nodev,noexec,relatime)\n"
            + "/dev/sda2 on / type ext4 (rw,relatime)\n"
            + Join(Filesystems().Skip(1).Select(f => $"{f.Source} on {f.Target} type {f.Type} (rw,relatime{(f.Type == "tmpfs" ? $",size={f.Kib}k" : "")})")));
    }

    private Result Dmesg(List<string> args, string user)
    {
        if (user != "root") return Fail("dmesg: read kernel buffer failed: Operation not permitted");
        var human = args.Remove("-T") | args.Remove("--ctime");
        if (args.Count > 0) return Fail($"dmesg: invalid option -- '{args[0].TrimStart('-')}'");
        var boot = machine.Now - UpFor;
        (double At, string Text)[] messages =
        [
            (0, $"Linux version {Kernel} (buildd@lcy02-amd64-075) #45-Ubuntu SMP PREEMPT_DYNAMIC"),
            (0, $"Command line: BOOT_IMAGE=/vmlinuz-{Kernel} root=/dev/sda2 ro"),
            (0.184223, "Memory: 1998212K/2096624K available"),
            (1.402118, "sd 0:0:0:0: [sda] 52428800 512-byte logical blocks: (26.8 GB/25.0 GiB)"),
            (1.911870, "EXT4-fs (sda2): mounted filesystem with ordered data mode. Quota mode: none."),
            (2.530901, "systemd[1]: Detected virtualization kvm."),
            (2.633004, $"systemd[1]: Hostname set to <{machine.Name}>."),
        ];
        return new Result(Join(messages.Select(m => human
            ? $"[{Stamp(boot.AddSeconds(m.At), "ddd MMM d HH:mm:ss yyyy")}] {m.Text}"
            : string.Create(CultureInfo.InvariantCulture, $"[{m.At,12:0.000000}] {m.Text}"))));
    }
}
