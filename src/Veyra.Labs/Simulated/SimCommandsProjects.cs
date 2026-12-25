using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>Making folders, accounts and units, which building a project needs.</summary>
public sealed partial class SimCommands
{
    private Result MakeDirectory(List<string> args, string user)
    {
        var parents = args.Remove("-p");
        var mode = SimMachine.Octal("755");
        var m = args.IndexOf("-m");
        if (m >= 0 && m + 1 < args.Count)
        {
            if (!OctalMode().IsMatch(args[m + 1])) return Fail($"mkdir: invalid mode ‘{args[m + 1]}’");
            mode = SimMachine.Octal(args[m + 1]) & 0xFFF;
            args.RemoveRange(m, 2);
        }
        if (args.Count == 0) return Missing("mkdir", "missing operand");
        foreach (var name in args)
        {
            var path = Full(name);
            if (machine.Files.TryGetValue(path, out var existing))
            {
                if (parents && existing.IsDirectory) continue;
                return Fail($"mkdir: cannot create directory ‘{name}’: File exists");
            }
            var missing = new Stack<string>();
            for (var at = path; !machine.Files.ContainsKey(at); at = Parent(at)) missing.Push(at);
            if (!parents && missing.Count > 1) return Fail($"mkdir: cannot create directory ‘{name}’: No such file or directory");
            while (missing.TryPop(out var next))
            {
                var above = machine.Files[Parent(next)];
                if (!above.IsDirectory || !Reachable(next, user) || !machine.Allows(above, user, 2))
                    return Fail($"mkdir: cannot create directory ‘{name}’: Permission denied");
                var inherits = above.Mode & SimMachine.SetGroupId;
                machine.Files[next] = new SimFile
                {
                    Modified = machine.Now,
                    IsDirectory = true, Owner = user, Group = inherits != 0 ? above.Group : user,
                    Mode = (next == path ? mode : SimMachine.Octal("755")) | inherits,
                };
            }
        }
        return new Result("");
    }

    private sealed record CopyHow(bool Recursive, bool Preserve, Replacing Replacing);

    private Result Copy(List<string> operands, string user, CopyHow how)
    {
        if (operands.Count == 0) return Missing("cp", "missing file operand");
        if (operands.Count == 1) return Missing("cp", $"missing destination file operand after '{operands[0]}'");
        if (operands.Count > 2)
        {
            if (!machine.Files.TryGetValue(Follow(Full(operands[^1])), out var folder) || !folder.IsDirectory)
                return Fail($"cp: target '{operands[^1]}': {(folder is null ? "No such file or directory" : "Not a directory")}");
            var each = operands.Take(operands.Count - 1).Select(o => Copy([o, operands[^1]], user, how)).ToList();
            return new Result("", each.Max(r => r.Code), string.Concat(each.Select(r => r.Error)));
        }
        var source = Follow(Full(operands[0]));
        if (machine.Files.TryGetValue(source, out var folderSource) && folderSource.IsDirectory)
        {
            if (!how.Recursive) return Fail($"cp: -r not specified; omitting directory '{operands[0]}'");
            var into = Follow(Full(operands[1]));
            if (machine.Files.TryGetValue(into, out var existing) && existing.IsDirectory) into = into.TrimEnd('/') + "/" + source.Split('/')[^1];
            if (into == source || into.StartsWith(source + "/", StringComparison.Ordinal))
                return Fail($"cp: cannot copy a directory, '{operands[0]}', into itself, '{operands[1]}'");
            var fresh = !machine.Files.ContainsKey(into);
            if (MakeDirectory(["-p", into], user) is { Code: not 0 } made) return Fail($"cp: cannot create directory '{operands[1]}': {made.Error.Split(": ")[^1].Trim()}");
            var errors = new StringBuilder();
            foreach (var child in Children(source).ToList())
                errors.Append(Copy([child, into + "/" + child.Split('/')[^1]], user, how).Error);
            // Last, so a folder that may not be written to can still be filled.
            if (fresh || how.Preserve) Carry(folderSource, into, user, how.Preserve);
            return new Result("", errors.Length > 0 ? 1 : 0, errors.ToString());
        }
        var (content, error) = Read(source, user);
        if (error == "No such file or directory") return Fail($"cp: cannot stat '{operands[0]}': {error}");
        if (error is not null) return Fail($"cp: cannot open '{operands[0]}' for reading: {error}");
        var target = Full(operands[1]);
        if (machine.Files.TryGetValue(Follow(target), out var at) && at.IsDirectory)
            target = Follow(target).TrimEnd('/') + "/" + source.Split('/')[^1];
        if (Follow(target) == source) return Fail($"cp: '{operands[0]}' and '{operands[1]}' are the same file");
        var there = machine.Files.ContainsKey(Follow(target));
        if (there && Keeps(how.Replacing, "cp", operands[0], target, out var kept)) return kept is null ? new Result("") : Fail(kept);
        if (Write(target, content!, user) is { } why) return Fail($"cp: cannot create regular file '{operands[1]}': {why}");
        if (target != "/dev/null" && (!there || how.Preserve)) Carry(machine.Files[source], Follow(target), user, how.Preserve);
        return new Result("");
    }

    /// <summary>
    /// Gives a copy what cp gives it: the source's permissions less the umask of 022, or with -p all of them and the time,
    /// and for root the owner and group too.
    /// </summary>
    private void Carry(SimFile from, string to, string user, bool preserve)
    {
        if (!machine.Files.TryGetValue(to, out var copy)) return;
        if (!preserve)
        {
            copy.Mode = (from.Mode & SimMachine.Octal("755")) | (copy.Mode & SimMachine.SetGroupId);
            return;
        }
        if (user != "root" && copy.Owner != user) return;
        copy.Mode = from.Mode;
        copy.Modified = from.Modified;
        if (user == "root") (copy.Owner, copy.Group) = (from.Owner, from.Group);
    }

    private Result GroupAdd(List<string> args, string user)
    {
        if (args.Count == 0 || !AccountName().IsMatch(args[^1])) return Fail("usage: groupadd NAME");
        if (user != "root") return Fail("groupadd: Permission denied.");
        if (machine.GroupExists(args[^1])) return Fail($"groupadd: group '{args[^1]}' already exists", 9);
        machine.NamedGroups.Add(args[^1]);
        return new Result("");
    }

    private Result UserAdd(List<string> args, string user)
    {
        // The options that only shape a real account are accepted and have nothing to do here.
        var name = args.Count == 0 ? "" : args[^1];
        if (!AccountName().IsMatch(name)) return Fail("usage: useradd [--system] [--no-create-home] [--shell SHELL] NAME");
        if (user != "root") return Fail("useradd: Permission denied.");
        if (machine.UserExists(name)) return Fail($"useradd: user '{name}' already exists", 9);
        machine.Groups[name] = [];
        return new Result("");
    }

    /// <summary>systemd's warning when a unit's file was edited after it was last read, or nothing.</summary>
    private string ChangedOnDisk(List<string> operands)
    {
        if (operands is not [("start" or "stop" or "restart" or "status" or "enable"), var given, ..]) return "";
        var name = given.EndsWith(".service", StringComparison.Ordinal) || given.EndsWith(".timer", StringComparison.Ordinal) ? given : given + ".service";
        return machine.Units.GetValueOrDefault(name) is { Read: { } read }
            && machine.Files.TryGetValue(SimMachine.UnitFolder + name, out var file) && file.Content != read
                ? $"Warning: The unit file, source configuration file or drop-ins of {name} changed on disk. Run 'systemctl daemon-reload' to reload units.\n"
                : "";
    }

    /// <summary>"systemctl status PID" shows the unit the process belongs to. Null when the operand is no number.</summary>
    private Result? StatusOfProcess(List<string> operands, List<string> flags, List<string> args, string user)
    {
        if (operands is not ["status", var given] || !int.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out var pid)) return null;
        if (Processes("root").FirstOrDefault(p => p.Pid == pid) is not { } process)
            return Fail($"Failed to open PID {pid}: No such process");
        if (process.Unit is { } unit) return Systemctl(["status", unit], flags, args, user);
        var (name, description) = pid switch
        {
            1 => ("init.scope", "System and Service Manager"),
            812 => ("ssh.service", "OpenBSD Secure Shell server"),
            600 => ("systemd-resolved.service", "Network Name Resolution"),
            _ => ("session-1.scope", $"Session 1 of User {process.User}"),
        };
        return new Result($"● {name} - {description}\n     Active: active (running)\n   Main PID: {pid} ({process.Name})\n");
    }

    /// <summary>The main process of a running unit, as status prints it.</summary>
    private string MainProcess(string unit) => Processes("root").FirstOrDefault(p => p.Unit == unit) is { } main
        ? $"   Main PID: {main.Pid} ({main.Name})\n     CGroup: /system.slice/{unit}\n             └─{main.Pid} {main.CommandLine}\n"
        : "";

    /// <summary>The unit a name means: a name with no type is a service.</summary>
    private static string WithSuffix(string name) =>
        new[] { ".service", ".timer", ".socket", ".target", ".mount", ".path" }.Any(s => name.EndsWith(s, StringComparison.Ordinal)) ? name : name + ".service";

    /// <summary>What "systemctl show" says of a unit that does not exist.</summary>
    private static string? MissingProperty(string property) => property switch
    {
        "MainPID" => "MainPID=0",
        "LoadState" => "LoadState=not-found",
        "ActiveState" => "ActiveState=inactive",
        "SubState" => "SubState=dead",
        _ => null,
    };

    /// <summary>systemctl for units the learner wrote, or null when the command is about something else.</summary>
    private Result? OwnUnit(List<string> operands, List<string> flags, List<string> args, string user)
    {
        var verb = operands[0];
        if (verb == "daemon-reload")
        {
            if (user != "root") return Fail("Reload daemon failed: Interactive authentication required.");
            machine.ReloadUnits();
            return new Result("");
        }
        var property = args.IndexOf("-p");
        var signal = args.FindIndex(a => a is "-s" or "--signal");
        var given = operands.Skip(1).FirstOrDefault(o => (property < 0 || o != args[property + 1]) && (signal < 0 || signal + 1 >= args.Count || o != args[signal + 1]));
        if (given is null) return null;
        var name = WithSuffix(given);
        if (!SimMachine.IsOwnUnitName(name)) return null;
        if (!machine.Units.TryGetValue(name, out var unit))
        {
            var written = machine.Files.ContainsKey(SimMachine.UnitFolder + name);
            return verb switch
            {
                "is-active" => new Result("inactive\n", 4),
                "is-enabled" => new Result("not-found\n", 4),
                "cat" => Fail($"No files found for {name}."),
                "show" when property >= 0 && property + 1 < args.Count => new Result(Join(args[property + 1].Split(',').Select(MissingProperty).OfType<string>())),
                "kill" => Fail($"Failed to kill unit {name}: Unit {name} not loaded."),
                "reset-failed" => Fail($"Failed to reset failed state of unit {name}: Unit {name} not loaded."),
                _ => Fail($"Unit {name} could not be found." + (written ? " Run: systemctl daemon-reload" : ""), 4),
            };
        }
        if (verb is "start" or "stop" or "restart" or "enable" or "disable" && user != "root")
            return Fail($"Failed to {verb} {name}: Interactive authentication required.");
        if (verb is "kill" or "reset-failed" && user != "root")
            return Fail($"Failed to {(verb == "kill" ? "kill unit" : "reset failed state of unit")} {name}: Interactive authentication required.");
        var path = SimMachine.UnitFolder + name;
        switch (verb)
        {
            case "set-property" when args[^1].StartsWith("CPUQuota=", StringComparison.Ordinal):
                if (user != "root") return Fail($"Failed to set unit properties on {name}: Interactive authentication required.");
                // A drop-in, shown apart by "cat". With --runtime it goes under /run and is gone after a restart.
                var runtime = flags.Contains("--runtime");
                var dropIn = $"{(runtime ? "/run/systemd/system.control/" : SimMachine.ControlFolder)}{name}.d/50-CPUQuota.conf";
                var limit = $"[Service]\n{args[^1]}\n";
                if (!runtime) machine.Put(dropIn, limit);
                machine.Units[name] = unit with { Text = $"{unit.Text.TrimEnd('\n')}\n\n# {dropIn}\n{limit}" };
                return new Result("");
            case "start" or "restart":
                return verb == "start" && unit.Active ? new Result("")
                    : StartUnit(name) ? new Result("") : Fail($"Job for {name} failed. See: journalctl -u {name}");
            case "stop":
                machine.Units[name] = unit with { Active = false, Failed = false };
                return new Result("");
            case "enable" or "disable":
                if (SimMachine.Setting(unit, "WantedBy") is null)
                    return Fail("The unit files have no installation config (WantedBy=). This means they cannot be enabled.");
                var enable = verb == "enable";
                machine.Units[name] = unit with { Enabled = enable };
                if (flags.Contains("--now"))
                {
                    if (!enable) machine.Units[name] = machine.Units[name] with { Active = false, Failed = false };
                    else if (!StartUnit(name)) return Fail($"Job for {name} failed. See: journalctl -u {name}");
                }
                return new Result(enable ? $"Created symlink /etc/systemd/system/{SimMachine.Setting(unit, "WantedBy")}.wants/{name} → {path}.\n"
                    : $"Removed \"/etc/systemd/system/{SimMachine.Setting(unit, "WantedBy")}.wants/{name}\".\n");
            case "kill": return KillUnit(name, unit, args);
            case "reset-failed":
                machine.Units[name] = unit with { Failed = false };
                return new Result("");
            case "is-active":
                var state = unit.Active ? "active" : unit.Failed ? "failed" : "inactive";
                return new Result(state + "\n", unit.Active ? 0 : 3);
            case "is-enabled": return new Result(unit.Enabled ? "enabled\n" : "disabled\n", unit.Enabled ? 0 : 1);
            case "cat": return new Result($"# {path}\n{unit.Text.TrimEnd('\n')}\n");
            case "show" when property >= 0:
                // A share of one processor, as systemd reports the CPUQuota= setting.
                var value = args[property + 1] == "CPUQuotaPerSecUSec"
                    ? CpuQuota(unit) is { } share ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{share * 10:0.###}ms") : "infinity"
                    : SimMachine.Setting(unit, args[property + 1]) ?? args[property + 1] switch
                    {
                        // What systemd reports for a setting the unit leaves out.
                        "Restart" => "no",
                        "RestartUSec" => SimMachine.Setting(unit, "RestartSec") is { } wait ? TimeSpanText(wait) : "100ms",
                        "Type" => "simple",
                        _ => "",
                    };
                return new Result(args.Contains("--value") ? value + "\n" : $"{args[property + 1]}={value}\n");
            case "status":
                var shown = unit.Active ? name.EndsWith(".timer") ? "active (waiting)" : "active (running)"
                    : unit.Failed ? "failed (Result: exit-code)" : "inactive (dead)";
                var about = SimMachine.Setting(unit, "Description") is { Length: > 0 } text ? $" - {text}" : "";
                return new Result($"{(unit.Active ? "●" : unit.Failed ? "×" : "○")} {name}{about}\n     Loaded: loaded ({path}; {(unit.Enabled ? "enabled" : "disabled")})\n     Active: {shown}\n{MainProcess(name)}\n"
                    + Join(UnitLines(name).TakeLast(6)), unit.Active ? 0 : 3);
            default: return Fail($"Unknown command verb {verb}.");
        }
    }

    /// <summary>
    /// Sends a signal to a running service, as "systemctl kill" does. TERM, HUP, INT and PIPE count as a clean stop and
    /// others as a failure, and Restart= decides whether systemd starts it again.
    /// </summary>
    private Result KillUnit(string name, SimUnit unit, List<string> args)
    {
        var at = args.FindIndex(a => a is "-s" or "--signal");
        var given = args.FirstOrDefault(a => a.StartsWith("--signal=", StringComparison.Ordinal))?["--signal=".Length..]
            ?? (at >= 0 && at + 1 < args.Count ? args[at + 1] : "TERM");
        var signal = given.StartsWith("SIG", StringComparison.Ordinal) ? given[3..] : given;
        signal = signal switch { "9" => "KILL", "15" => "TERM", "1" => "HUP", "2" => "INT", "13" => "PIPE", _ => signal };
        if (signal is not ("KILL" or "TERM" or "HUP" or "INT" or "PIPE" or "QUIT" or "ABRT" or "USR1" or "USR2" or "SEGV"))
            return Fail($"Failed to parse signal string {given}.");
        // Nothing runs, so there is nothing to signal: systemd says nothing either.
        if (!unit.Active || name.EndsWith(".timer", StringComparison.Ordinal)) return new Result("");
        var clean = signal is "TERM" or "HUP" or "INT" or "PIPE";
        var restart = SimMachine.Setting(unit, "Restart") ?? "no";
        var again = restart == "always" || (clean ? restart == "on-success" : restart is "on-failure" or "on-abnormal" or "on-abort");
        var number = signal switch { "KILL" => 9, "TERM" => 15, "HUP" => 1, "INT" => 2, "PIPE" => 13, "QUIT" => 3, "ABRT" => 6, "SEGV" => 11, "USR1" => 10, _ => 12 };
        machine.Log("systemd[1]", $"{name}: Main process exited, code=killed, status={number}/{signal}");
        if (!clean) machine.Log("systemd[1]", $"{name}: Failed with result 'signal'.");
        if (again)
        {
            machine.Log("systemd[1]", $"{name}: Scheduled restart job, restart counter is at 1.");
            machine.Units[name] = unit with { Active = false, Failed = false };
            if (!StartUnit(name)) return new Result("");
        }
        else machine.Units[name] = unit with { Active = false, Failed = !clean };
        return new Result("");
    }

    /// <summary>A time span as systemctl show prints it: 100ms, 10s, 2.500000s or 1min 30s.</summary>
    private static string TimeSpanText(string span)
    {
        var total = 0.0;
        foreach (Match part in Regex.Matches(span, @"([0-9]+(?:\.[0-9]+)?)\s*([a-z]*)"))
            total += double.Parse(part.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * part.Groups[2].Value switch
            {
                "ms" or "msec" => 0.001, "m" or "min" or "minute" or "minutes" => 60, "h" or "hr" or "hour" or "hours" => 3600, _ => 1,
            };
        if (total < 1) return $"{Math.Round(total * 1000)}ms";
        var minutes = (int)(total / 60);
        var seconds = total - minutes * 60;
        var rest = seconds == Math.Floor(seconds) ? $"{seconds}s" : seconds.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) + "s";
        return minutes == 0 ? rest : seconds == 0 ? $"{minutes}min" : $"{minutes}min {rest}";
    }

    /// <summary>Starts a loaded unit, and records in the journal why it could not.</summary>
    private bool StartUnit(string name)
    {
        var unit = machine.Units[name];
        var oneShot = SimMachine.Setting(unit, "Type") == "oneshot";
        // A new collector process opens a new file, and the deleted one is gone with the old process.
        if (name == Collector.Unit) machine.Files.Remove(SimMachine.CollectorOutput);
        var fault = name == Collector.Unit ? null : name.EndsWith(".timer") ? TimerFault(name, unit) : ServiceFault(unit, oneShot);
        machine.Units[name] = unit with { Active = fault is null && !oneShot, Failed = fault is not null };
        var label = name.Split('.')[0];
        if (fault is null) machine.Log("systemd[1]", $"{(oneShot ? "Finished" : "Started")} {name}.");
        else
        {
            if (SimMachine.Setting(unit, "StandardError") is { } sink && sink.StartsWith("append:", StringComparison.Ordinal))
            {
                var path = sink["append:".Length..];
                machine.Put(path, (machine.Files.GetValueOrDefault(path)?.Content ?? "") + fault + "\n");
            }
            else machine.Log(label, fault);
            machine.Log("systemd[1]", $"{name}: Failed with result 'exit-code'.");
            machine.Log("systemd[1]", $"Failed to start {name} - {SimMachine.Setting(unit, "Description") ?? name}.");
        }
        return fault is null;
    }

    private string? TimerFault(string name, SimUnit timer)
    {
        if (SimMachine.Setting(timer, "OnCalendar") is null && SimMachine.Setting(timer, "OnBootSec") is null)
            return $"{name}: Timer unit lacks value setting. Refusing.";
        var service = SimMachine.Setting(timer, "Unit") ?? name[..^".timer".Length] + ".service";
        return machine.Units.ContainsKey(service) ? null : $"{name}: Refusing to start, unit {service} to trigger not loaded.";
    }

    private string? ServiceFault(SimUnit unit, bool oneShot)
    {
        var user = SimMachine.Setting(unit, "User") ?? "root";
        if (!machine.UserExists(user)) return $"Failed at step USER: no user named {user}";
        var command = SimMachine.Setting(unit, "ExecStart");
        if (string.IsNullOrEmpty(command)) return "Service lacks an ExecStart= setting.";

        if (SimMachine.WebServerOf(unit) is { } server)
        {
            if (oneShot) return "A web server never finishes, so Type=oneshot would wait for it for ever.";
            if (server.Port < 1024 && user != "root") return "PermissionError: [Errno 13] Permission denied (ports below 1024 need root)";
            if (machine.WebServers().Any(s => s.Port == server.Port && s != server) || (machine.Active && machine.ListeningPort == server.Port))
                return "OSError: [Errno 98] Address already in use";
            return machine.Files.TryGetValue(server.Directory.Length == 0 ? "/" : server.Directory, out var folder) && folder.IsDirectory
                && machine.CanReach(server.Directory + "/", user) ? null : $"FileNotFoundError or PermissionError: {server.Directory}";
        }

        if (command.Contains(Runaway.Loop, StringComparison.Ordinal)) return null;
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var interpreter = words[0] is "/bin/sh" or "/bin/bash" or "/usr/bin/bash";
        if (interpreter && words.Length < 2) return "Nothing for the shell to run.";
        if (interpreter && words[1] == "-c") return words.Length < 3 ? "-c: option requires an argument"
            : RunAs($"sh -c {command[(command.IndexOf(" -c ", StringComparison.Ordinal) + 4)..]}", user);
        if (!interpreter && !words[0].StartsWith('/')) return $"{words[0]}: ExecStart= needs a full path.";
        if (!interpreter && words[0] is "/bin/cp" or "/usr/bin/cp") return RunAs("cp " + string.Join(' ', words.Skip(1)), user);

        var path = interpreter ? words[1] : words[0];
        if (!machine.Files.TryGetValue(path, out var script) || script.IsDirectory) return $"Failed at step EXEC spawning {path}: No such file or directory";
        if (!machine.CanReach(path, user) || !machine.Allows(script, user, interpreter ? 4 : 5) || (!interpreter && (script.Mode & 0b001_001_001) == 0))
            return $"Failed at step EXEC spawning {path}: Permission denied";
        if (!interpreter && !script.Content.StartsWith("#!")) return $"Failed at step EXEC spawning {path}: Exec format error";

        var ran = Child().RunScript(script.Content, user);
        return ran.Code == 0 ? null : ran.Error.Length > 0 ? ran.Error.Trim().Split('\n')[^1] : $"{path}: exit status {ran.Code}";
    }

    private string? RunAs(string line, string user)
    {
        var result = new SimCommands(machine).Run(line, user);
        return result.Code == 0 ? null : result.Error.Length > 0 ? result.Error.Trim() : $"{line}: exit status {result.Code}";
    }

    [GeneratedRegex(@"\A[a-z_][a-z0-9_-]{0,30}\z")] private static partial Regex AccountName();
}
