using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>Commands for people, groups and the backup timer.</summary>
public sealed partial class SimCommands
{
    private static int Number(string name) => name switch
    {
        "root" => 0, "sudo" => 27, LabService.User => 998, BackupJob.User => 997, SimMachine.Learner => 1000,
        TeamShare.Group => 1100, _ => 1001 + Math.Max(0, Array.IndexOf(TeamShare.People, name)),
    };

    private Result Membership(string command, List<string> args, string user)
    {
        string? person = null, group = null;
        var add = true;
        if (command == "usermod" && args is ["-aG" or "-a", var g, var p]) (group, person) = (g, p);
        else if (command == "usermod" && args is ["-a", "-G", var g2, var p2]) (group, person) = (g2, p2);
        else if (command == "usermod" && args is ["-e", var until, var ep])
        {
            if (user != "root") return Fail("usermod: Permission denied.");
            if (!machine.Groups.ContainsKey(ep)) return Fail($"usermod: user '{ep}' does not exist", 6);
            return Run($"sudo chage -E {(until.Trim('"').Length == 0 ? "-1" : until)} {ep}");
        }
        else if (command == "usermod" && args is ["-s", var shell, var sp])
        {
            if (user != "root") return Fail("usermod: Permission denied.");
            if (!machine.Groups.ContainsKey(sp)) return Fail($"usermod: user '{sp}' does not exist", 6);
            machine.UserShells[sp] = shell;
            return new Result("");
        }
        else if (command == "usermod" && args is ["-L" or "-U", var lp])
        {
            if (user != "root") return Fail("usermod: Permission denied.");
            if (!machine.Groups.ContainsKey(lp)) return Fail($"usermod: user '{lp}' does not exist", 6);
            machine.LockedUsers[lp] = args[0] == "-L";
            return new Result("");
        }
        else if (command == "gpasswd" && args is ["-a" or "-d", var p3, var g3]) (person, group, add) = (p3, g3, args[0] == "-a");
        if (person is null || group is null)
            return Fail(command == "usermod" ? "usage here: usermod -aG GROUP USER" : "usage: gpasswd -a|-d USER GROUP");
        if (user != "root") return Fail($"{command}: Permission denied.");
        if (!machine.Groups.TryGetValue(person, out var groups)) return Fail($"{command}: user '{person}' does not exist", 6);
        if (!machine.GroupExists(group)) return Fail($"{command}: group '{group}' does not exist", 6);
        // gpasswd says what it does, and says it before it finds out that there was nothing to remove.
        var said = command == "gpasswd" ? $"{(add ? "Adding" : "Removing")} user {person} {(add ? "to" : "from")} group {group}\n" : "";
        if (add) groups.Add(group);
        else if (!groups.Remove(group)) return new Result(said, 3, $"gpasswd: user '{person}' is not a member of '{group}'\n");
        return new Result(said);
    }

    private Result Passwd(List<string> args, string user)
    {
        if (args is ["-S", var target])
        {
            if (!machine.UserExists(target)) return Fail($"passwd: user '{target}' does not exist", 1);
            bool locked = machine.LockedUsers.GetValueOrDefault(target);
            return new Result($"{target} {(locked ? "L" : "P")} 2026-01-01 0 99999 7 -1\n");
        }
        if (args is ["-l" or "-u", var target2])
        {
            if (user != "root") return Fail("passwd: Permission denied.");
            if (!machine.UserExists(target2)) return Fail($"passwd: user '{target2}' does not exist", 1);
            machine.LockedUsers[target2] = args[0] == "-l";
            return new Result("passwd: password changed.\n");
        }
        return Fail("usage: passwd -S|-l|-u USER");
    }

    private Result Chage(List<string> args, string user)
    {
        if (args is ["-l", var target])
        {
            if (!machine.UserExists(target)) return Fail($"chage: user '{target}' does not exist", 1);
            if (user != "root" && user != target) return Fail("chage: Permission denied.");
            int? day = machine.AccountExpiry.TryGetValue(target, out var set) ? set : machine.ExpiredUsers.GetValueOrDefault(target) ? 0 : null;
            var expires = day is { } d ? DateTime.UnixEpoch.AddDays(d).ToString("MMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture) : "never";
            var system = Number(target) < 1000 && target != "root";
            return new Result($"Last password change\t\t\t\t\t: Jan 01, 2026\nPassword expires\t\t\t\t\t: never\nPassword inactive\t\t\t\t\t: never\n"
                + $"Account expires\t\t\t\t\t\t: {expires}\nMinimum number of days between password change\t\t: {(system ? -1 : 0)}\n"
                + $"Maximum number of days between password change\t\t: {(system ? -1 : 99999)}\nNumber of days of warning before password expires\t: {(system ? -1 : 7)}\n");
        }
        if (args is ["-E", var when, var target2])
        {
            if (user != "root") return Fail("chage: Permission denied.");
            if (!machine.UserExists(target2)) return Fail($"chage: user '{target2}' does not exist", 1);
            // A number of days since 1970, a date, or -1 (or nothing) for never.
            int? day = when.Trim('"') is "" or "-1" ? null
                : int.TryParse(when, out var days) && days >= 0 ? days
                : DateTime.TryParseExact(when, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
                    ? (int)(date - DateTime.UnixEpoch).TotalDays : -2;
            if (day == -2) return Fail($"chage: invalid date '{when}'", 2);
            if (day is { } kept) machine.AccountExpiry[target2] = kept;
            else machine.AccountExpiry.Remove(target2);
            machine.ExpiredUsers[target2] = day is { } until && DateTime.UnixEpoch.AddDays(until) <= machine.Clock.GetUtcNow().UtcDateTime.Date;
            return new Result("");
        }
        return Fail("usage: chage -l|-E VALUE USER");
    }

    /// <summary>test and [, as the bash builtin reads one, two or three words, each of which may follow a !.</summary>
    private Result Test(List<string> args, string user, string name = "test")
    {
        if (name == "[")
        {
            if (args.Count == 0 || args[^1] != "]") return Fail("bash: [: missing `]'", 2);
            args = args[..^1];
        }
        var negate = false;
        while (args.Count > 1 && args[0] == "!") { negate = !negate; args = args[1..]; }
        bool? result;
        string? error = null;
        switch (args.Count)
        {
            case 0: result = false; break;
            case 1: result = args[0].Length > 0; break;
            case 2:
                result = Unary(args[0], args[1], user);
                if (result is null) error = $"{args[0]}: unary operator expected";
                break;
            case 3:
                (result, error) = Binary(args[0], args[1], args[2]);
                break;
            default: result = null; error = "too many arguments"; break;
        }
        if (result is null) return Fail($"bash: {name}: {error}", 2);
        return new Result("", result.Value != negate ? 0 : 1);
    }

    private bool? Unary(string flag, string operand, string user)
    {
        if (flag == "-z") return operand.Length == 0;
        if (flag == "-n") return operand.Length > 0;
        if (flag is not ("-r" or "-w" or "-x" or "-e" or "-f" or "-d" or "-s" or "-L" or "-h")) return null;
        var path = Full(operand);
        if (flag is "-L" or "-h") return machine.Files.TryGetValue(path, out var link) && link.Link is not null && Reachable(path, user);
        path = Follow(path);
        if (!machine.Files.TryGetValue(path, out var file) || !Reachable(path, user)) return false;
        return flag switch
        {
            "-r" => machine.Allows(file, user, 4),
            "-w" => machine.Allows(file, user, 2),
            // Even root can only run a file that has an execute bit.
            "-x" => machine.Allows(file, user, 1) && (file.IsDirectory || (file.Mode & 0b001_001_001) != 0),
            "-f" => !file.IsDirectory,
            "-d" => file.IsDirectory,
            "-s" => file.IsDirectory || file.Content.Length > 0,
            _ => true,
        };
    }

    private static (bool?, string?) Binary(string left, string op, string right)
    {
        if (op is "=" or "==") return (left == right, null);
        if (op == "!=") return (left != right, null);
        if (op is not ("-eq" or "-ne" or "-lt" or "-le" or "-gt" or "-ge")) return (null, $"{op}: binary operator expected");
        if (!long.TryParse(left.Trim(), out var a)) return (null, $"{left}: integer expression expected");
        if (!long.TryParse(right.Trim(), out var b)) return (null, $"{right}: integer expression expected");
        return (op switch { "-eq" => a == b, "-ne" => a != b, "-lt" => a < b, "-le" => a <= b, "-gt" => a > b, _ => a >= b }, null);
    }

    private Result Compare(List<string> operands, List<string> flags, string user)
    {
        if (operands.Count != 2) return Fail("usage: cmp [-s] FILE1 FILE2", 2);
        var contents = new string[2];
        for (var i = 0; i < 2; i++)
        {
            var path = Full(operands[i]);
            if (!machine.Files.TryGetValue(path, out var file) || file.IsDirectory) return Fail($"cmp: {operands[i]}: No such file or directory", 2);
            if (!Reachable(path, user) || !machine.Allows(file, user, 4)) return Fail($"cmp: {operands[i]}: Permission denied", 2);
            contents[i] = file.Content;
        }
        if (contents[0] == contents[1]) return new Result("");
        return new Result(flags.Contains("-s") ? "" : $"{operands[0]} {operands[1]} differ\n", 1);
    }

    private Result Touch(List<string> operands, string user)
    {
        if (operands.Count == 0) return Missing("touch", "missing file operand");
        foreach (var name in operands)
        {
            var path = Full(name);
            if (machine.Files.TryGetValue(Follow(path), out var existing))
            {
                if (user != "root" && existing.Owner != user && !machine.Allows(existing, user, 2)) return Fail($"touch: cannot touch '{name}': Permission denied");
                existing.Modified = machine.Now;
                continue;
            }
            if (Write(path, "", user) is { } why) return Fail($"touch: cannot touch '{name}': {why}");
        }
        return new Result("");
    }

    private Result Remove(List<string> operands, string user, bool force, bool recursive)
    {
        if (operands.Count == 0 && !force) return Missing("rm", "missing operand");
        foreach (var name in operands)
        {
            var path = Full(name);
            if (!machine.Files.TryGetValue(path, out var file))
            {
                if (force) continue;
                return Fail($"rm: cannot remove '{name}': No such file or directory");
            }
            if (file.IsDirectory && !recursive) return Fail($"rm: cannot remove '{name}': Is a directory");
            if (path == "/") return Fail("rm: it is dangerous to operate recursively on '/'");
            if (!Reachable(path, user) || !machine.Allows(machine.Files[Parent(path)], user, 2)) return Fail($"rm: cannot remove '{name}': Permission denied");
            var inside = machine.Files.Keys.Where(k => k.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
            // Emptying a folder needs the right to change each folder something is taken out of.
            if (inside.Any(k => !machine.Allows(machine.Files[Parent(k)], user, 2))) return Fail($"rm: cannot remove '{name}': Permission denied");
            foreach (var key in inside) machine.Files.Remove(key);
            machine.Files.Remove(path);
        }
        return new Result("");
    }

    // As systemd reads it: the last User= of the unit and its drop-ins, so an edit shows.
    private string BackupServiceUser() => machine.Files
        .Where(f => f.Key == BackupJob.ServicePath || f.Key.StartsWith(BackupJob.ServicePath + ".d/", StringComparison.Ordinal))
        .OrderBy(f => f.Key, StringComparer.Ordinal)
        .SelectMany(f => f.Value.Content.Split('\n'))
        .Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("User=", StringComparison.Ordinal))?[5..] ?? "";

    /// <summary>systemctl for the backup job, or null when the command is about something else.</summary>
    private Result? BackupUnit(List<string> operands, List<string> flags, List<string> args, string user)
    {
        if (!machine.Files.ContainsKey(BackupJob.TimerPath)) return null;
        var verb = operands[0];
        var next = machine.Files[BackupJob.TimerPath].Content.Contains("*-*-01 ")
            ? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1) : DateTime.Today.AddDays(1);
        if (verb == "list-timers")
            return new Result(machine.TimerActive
                ? $"NEXT                        UNIT                ACTIVATES\n{next.AddHours(2):ddd yyyy-MM-dd HH:mm:ss}     veyra-backup.timer  veyra-backup.service\n\n1 timers listed.\n"
                : "0 timers listed.\n");
        if ((verb == "--failed" || verb == "list-units" || flags.Contains("--failed")) && machine.BackupFailed && !machine.Failed)
            return new Result("● veyra-backup.service loaded failed failed Nightly data backup\n");
        var unit = operands.Skip(1).FirstOrDefault(o => o.StartsWith(BackupJob.Name, StringComparison.Ordinal));
        if (unit is null) return null;
        var timer = unit.EndsWith(".timer", StringComparison.Ordinal);
        if (unit is not (BackupJob.Name or BackupJob.Name + ".service" or BackupJob.Name + ".timer")) return Fail($"Unit {unit} could not be found.", 4);
        if (verb is "start" or "stop" or "restart" or "enable" or "disable" && user != "root")
            return Fail($"Failed to {verb} {unit}: Interactive authentication required.");
        var path = timer ? BackupJob.TimerPath : BackupJob.ServicePath;
        switch (verb)
        {
            case "start" or "restart" when timer: machine.TimerActive = true; return new Result("");
            case "start" or "restart":
                return machine.RunBackup() ? new Result("")
                    : Fail("Job for veyra-backup.service failed because the control process exited with error code.");
            case "stop":
                if (timer) machine.TimerActive = false;
                return new Result("");
            case "enable" or "disable":
                if (!timer) return Fail("The unit files have no installation config. The timer is what gets enabled.");
                machine.TimerEnabled = verb == "enable";
                if (flags.Contains("--now")) machine.TimerActive = machine.TimerEnabled;
                return new Result(machine.TimerEnabled
                    ? $"Created symlink /etc/systemd/system/timers.target.wants/{unit} → {path}.\n"
                    : $"Removed \"/etc/systemd/system/timers.target.wants/{unit}\".\n");
            case "is-active":
                var state = timer ? machine.TimerActive ? "active" : "inactive" : machine.BackupFailed ? "failed" : "inactive";
                return new Result(state + "\n", state == "active" ? 0 : 3);
            case "is-enabled":
                if (!timer) return new Result("static\n");
                return new Result(machine.TimerEnabled ? "enabled\n" : "disabled\n", machine.TimerEnabled ? 0 : 1);
            case "cat": return new Result($"# {path}\n{machine.Files[path].Content}"
                + string.Concat(machine.Files.Keys.Where(p => p.StartsWith(path + ".d/", StringComparison.Ordinal)).Order()
                    .Select(p => $"\n# {p}\n{machine.Files[p].Content}")));
            case "show" when args.Contains("-p"):
                var runsAs = BackupServiceUser();
                return new Result(args.Contains("--value") ? runsAs + "\n" : $"User={runsAs}\n");
            case "status":
                var active = timer
                    ? machine.TimerActive ? "active (waiting)" : "inactive (dead)"
                    : machine.BackupFailed ? "failed (Result: exit-code)" : "inactive (dead)";
                var loaded = timer ? $"{path}; {(machine.TimerEnabled ? "enabled" : "disabled")}" : $"{path}; static";
                var recent = timer ? "" : "\n" + Join(machine.Journal.Where(l => l.Contains(BackupJob.Name)).TakeLast(5));
                return new Result($"{(timer && machine.TimerActive ? "●" : "○")} {(timer ? unit : BackupJob.Name + ".service")}\n     Loaded: loaded ({loaded})\n     Active: {active}\n{recent}",
                    timer && machine.TimerActive ? 0 : 3);
            default: return Fail($"Unknown command verb {verb}.");
        }
    }
}
