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
            if (!OctalMode().IsMatch(args[m + 1])) return Fail($"mkdir: invalid mode '{args[m + 1]}'");
            mode = SimMachine.Octal(args[m + 1]) & 0xFFF;
            args.RemoveRange(m, 2);
        }
        if (args.Count == 0) return Fail("usage: mkdir [-p] [-m MODE] FOLDER...");
        foreach (var name in args)
        {
            var path = Full(name);
            if (machine.Files.TryGetValue(path, out var existing))
            {
                if (parents && existing.IsDirectory) continue;
                return Fail($"mkdir: cannot create directory '{name}': File exists");
            }
            var missing = new Stack<string>();
            for (var at = path; !machine.Files.ContainsKey(at); at = Parent(at)) missing.Push(at);
            if (!parents && missing.Count > 1) return Fail($"mkdir: cannot create directory '{name}': No such file or directory");
            while (missing.TryPop(out var next))
            {
                var above = machine.Files[Parent(next)];
                if (!above.IsDirectory || !Reachable(next, user) || !machine.Allows(above, user, 2))
                    return Fail($"mkdir: cannot create directory '{name}': Permission denied");
                var inherits = above.Mode & SimMachine.SetGroupId;
                machine.Files[next] = new SimFile
                {
                    IsDirectory = true, Owner = user, Group = inherits != 0 ? above.Group : user,
                    Mode = (next == path ? mode : SimMachine.Octal("755")) | inherits,
                };
            }
        }
        return new Result("");
    }

    private Result Copy(List<string> operands, string user)
    {
        if (operands.Count != 2) return Fail("usage: cp SOURCE DESTINATION");
        var (content, error) = Read(Full(operands[0]), user);
        if (error is not null) return Fail($"cp: cannot open '{operands[0]}': {error}");
        var target = Full(operands[1]);
        if (machine.Files.TryGetValue(target, out var at) && at.IsDirectory)
            target = target.TrimEnd('/') + "/" + Full(operands[0]).Split('/')[^1];
        return Write(target, content!, user) is { } why ? Fail($"cp: cannot create regular file '{operands[1]}': {why}") : new Result("");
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

    /// <summary>systemctl for units the learner wrote, or null when the command is about something else.</summary>
    private Result? OwnUnit(List<string> operands, List<string> flags, List<string> args, string user)
    {
        var verb = operands[0];
        if (verb == "daemon-reload")
        {
            if (user != "root") return Fail("Failed to reload daemon: Access denied");
            machine.ReloadUnits();
            return new Result("");
        }
        var property = args.IndexOf("-p");
        var given = operands.Skip(1).FirstOrDefault(o => property < 0 || o != args[property + 1]);
        if (given is null) return null;
        var name = given.EndsWith(".service") || given.EndsWith(".timer") ? given : given + ".service";
        if (!SimMachine.IsOwnUnitName(name)) return null;
        if (!machine.Units.TryGetValue(name, out var unit))
        {
            var written = machine.Files.ContainsKey(SimMachine.UnitFolder + name);
            return verb switch
            {
                "is-active" => new Result("inactive\n", 3),
                "is-enabled" => Fail($"Failed to get unit file state for {name}: No such file or directory"),
                _ => Fail($"Unit {name} could not be found." + (written ? " Run: systemctl daemon-reload" : ""), 4),
            };
        }
        if (verb is "start" or "stop" or "restart" or "enable" or "disable" && user != "root")
            return Fail($"Failed to {verb} {name}: Interactive authentication required.");
        var path = SimMachine.UnitFolder + name;
        switch (verb)
        {
            // Kept in the unit itself, where the simulator reads it; a real system writes a drop-in.
            case "set-property" when args[^1].StartsWith("CPUQuota=", StringComparison.Ordinal):
                if (user != "root") return Fail($"Failed to set unit properties on {name}: Interactive authentication required.");
                // With --runtime it goes to a file under /run, shown apart by "cat" and gone after a restart.
                machine.Units[name] = unit with
                {
                    Text = flags.Contains("--runtime")
                        ? $"{unit.Text.TrimEnd('\n')}\n\n# /run/systemd/system.control/{name}.d/50-CPUQuota.conf\n[Service]\n{args[^1]}\n"
                        : unit.Text.Replace("[Service]", "[Service]\n" + args[^1]),
                };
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
            case "is-active":
                var state = unit.Active ? "active" : unit.Failed ? "failed" : "inactive";
                return new Result(state + "\n", unit.Active ? 0 : 3);
            case "is-enabled": return new Result(unit.Enabled ? "enabled\n" : "disabled\n", unit.Enabled ? 0 : 1);
            case "cat": return new Result($"# {path}\n{unit.Text.TrimEnd('\n')}\n");
            case "show" when property >= 0:
                // A share of one processor, as systemd reports the CPUQuota= setting.
                var value = args[property + 1] == "CPUQuotaPerSecUSec"
                    ? int.TryParse(SimMachine.Setting(unit, "CPUQuota")?.TrimEnd('%'), out var share) ? $"{share * 10}ms" : "infinity"
                    : SimMachine.Setting(unit, args[property + 1]) ?? "";
                return new Result(args.Contains("--value") ? value + "\n" : $"{args[property + 1]}={value}\n");
            case "status":
                var shown = unit.Active ? name.EndsWith(".timer") ? "active (waiting)" : "active (running)"
                    : unit.Failed ? "failed (Result: exit-code)" : "inactive (dead)";
                return new Result($"{(unit.Active ? "●" : unit.Failed ? "×" : "○")} {name}\n     Loaded: loaded ({path}; {(unit.Enabled ? "enabled" : "disabled")})\n     Active: {shown}\n\n"
                    + Join(machine.Journal.Where(l => l.Contains(name.Split('.')[0])).TakeLast(6)), unit.Active ? 0 : 3);
            default: return Fail($"Unknown command verb {verb}.");
        }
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
        if (!interpreter && !words[0].StartsWith('/')) return $"{words[0]}: ExecStart= needs a full path.";
        if (!interpreter && words[0] is "/bin/cp" or "/usr/bin/cp") return RunAs("cp " + string.Join(' ', words.Skip(1)), user);

        var path = interpreter ? words[1] : words[0];
        if (!machine.Files.TryGetValue(path, out var script) || script.IsDirectory) return $"Failed at step EXEC spawning {path}: No such file or directory";
        if (!machine.CanReach(path, user) || !machine.Allows(script, user, interpreter ? 4 : 5) || (!interpreter && (script.Mode & 0b001_001_001) == 0))
            return $"Failed at step EXEC spawning {path}: Permission denied";
        if (!interpreter && !script.Content.StartsWith("#!")) return $"Failed at step EXEC spawning {path}: Exec format error";

        var stopOnError = script.Content.Split('\n').Any(l => l.Trim().StartsWith("set -e"));
        string? fault = null;
        foreach (var line in script.Content.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#' && !l.StartsWith("set ")))
        {
            if (line.Contains('$')) return "The simulated server cannot run variables or $( ). Write the paths out in full.";
            fault = RunAs(line, user);
            if (fault is not null && stopOnError) break;
        }
        return fault;
    }

    private string? RunAs(string line, string user)
    {
        var result = new SimCommands(machine).Run(line, user);
        return result.Code == 0 ? null : result.Error.Length > 0 ? result.Error.Trim() : $"{line}: exit status {result.Code}";
    }

    [GeneratedRegex(@"\A[a-z_][a-z0-9_-]{0,30}\z")] private static partial Regex AccountName();
}
