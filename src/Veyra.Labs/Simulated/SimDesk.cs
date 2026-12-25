namespace Veyra.Labs.Simulated;

/// <summary>What the machine's desktop shows. It is read from the same places the shell's commands read.</summary>
public sealed record DeskProcess(int Pid, string User, string Name, string Command, double Cpu, int Kib, string? Unit);
public sealed record DeskUnit(string Name, string Description, string Active, string Sub, string Enabled);
public sealed record DeskDisk(string Device, string Folder, long Kib, long UsedKib);
public sealed record DeskUser(string Name, int Uid, string Home, string Shell, string[] Groups, bool Locked);
public sealed record DeskListener(string Address, int Port, string Program, int Pid);
public sealed record DeskNetwork(string Interface, string Address, string Gateway, DeskListener[] Listening);
public sealed record DeskMachine(string Name, string System, string Kernel, long UpSeconds, string Load, double CpuPercent,
    long MemoryKib, long UsedKib, long AvailableKib, long SwapKib, DeskProcess[] Processes, DeskUnit[] Units, DeskDisk[] Disks,
    DeskUser[] Users, DeskNetwork Network, string[] Journal);

public sealed record DeskEntry(string Name, bool Folder, string Permissions, int Mode, string Owner, string Group, long Size, DateTime Modified, string? Link);
/// <summary>The entries of one folder, or why they cannot be listed.</summary>
public sealed record DeskFolder(string Path, DeskEntry[] Entries, string? Error);
public sealed record DeskText(string Path, string? Text, string? Error);

public sealed partial class SimCommands
{
    /// <summary>How the whole machine stands, seen by an administrator.</summary>
    public DeskMachine Desk()
    {
        lock (machine.Gate)
        {
            var rocky = machine.IsRocky;
            var processes = Processes("root").Select(p => new DeskProcess(p.Pid, p.User, p.Name, p.CommandLine, p.Cpu, p.Kib, p.Unit)).ToList();
            var listening = Sockets().Select(s => new DeskListener(s.Address, s.Port, s.Program.Split(':')[0], s.Pid)).ToList();
            if (rocky && machine.HttpdPort is { } port) listening.Add(new("0.0.0.0", port, "httpd", 0));
            var units = rocky
                ? new[] { RockyUnit("firewalld", "firewalld - dynamic firewall daemon", SimMachine.FirewalldRunning), RockyUnit("httpd", "The Apache HTTP Server", SimMachine.HttpdRunning) }
                : AllUnits().Select(u => new DeskUnit(u.Name, u.Description, u.Active, u.Sub, u.Enabled)).ToArray();
            var users = Getent(["passwd"]).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(':'))
                .Select(w => new DeskUser(w[0], int.Parse(w[2], System.Globalization.CultureInfo.InvariantCulture), w[5], w[6],
                    [.. machine.GroupsOf(w[0])], machine.LockedUsers.GetValueOrDefault(w[0]))).ToArray();
            var network = rocky
                ? new DeskNetwork(SimMachine.Nic, SimMachine.Address + "/24", "192.168.56.1", [.. listening])
                : new DeskNetwork("enp0s3", OwnAddress + "/24", Gateway, [.. listening]);
            return new(machine.Name, rocky ? "Rocky Linux" : "Ubuntu Server", rocky ? "6.12.0-124.el10.x86_64" : Kernel,
                (long)UpFor.TotalSeconds, Load, Busy ? 99.3 : 0.3, Memory[0], Memory[1], Memory[5], Swap,
                [.. processes], units, [.. Filesystems().Select(f => new DeskDisk(f.Source, f.Target, f.Kib, f.UsedKib))],
                users, network, [.. machine.Journal.TakeLast(400)]);
        }
    }

    private DeskUnit RockyUnit(string name, string description, string running)
    {
        var active = machine.Files.ContainsKey(running);
        return new(name + ".service", description, active ? "active" : "inactive", active ? "running" : "dead",
            machine.Files.ContainsKey(SimMachine.UnitLink(name)) ? "enabled" : "disabled");
    }

    /// <summary>What is in a folder, if this user may list it. Folders come first.</summary>
    public DeskFolder DeskList(string folder, string user)
    {
        lock (machine.Gate)
        {
            var path = Resolve(Full(folder), followLast: true);
            string? error = !machine.Files.TryGetValue(path, out var dir) ? "No such file or directory"
                : !dir.IsDirectory ? "Not a directory"
                : !Reachable(path, user) || !machine.Allows(dir, user, 4) ? "Permission denied" : null;
            if (error is not null) return new(path, [], error);
            var entries = Children(path).Select(p =>
            {
                var file = machine.Files[p];
                var target = file.Link is null ? file : machine.Files.GetValueOrDefault(Resolve(p, followLast: true));
                return new DeskEntry(p[(p.LastIndexOf('/') + 1)..], target is { IsDirectory: true }, Symbolic(file), file.Mode,
                    file.Owner, file.Group, file.IsDirectory ? 4096 : System.Text.Encoding.UTF8.GetByteCount(file.Content), file.Modified, file.Link);
            });
            return new(path, [.. entries.OrderByDescending(e => e.Folder).ThenBy(e => e.Name, StringComparer.Ordinal)], null);
        }
    }

    /// <summary>A file's text, or why this user cannot read it.</summary>
    public DeskText DeskRead(string file, string user)
    {
        lock (machine.Gate)
        {
            var path = Full(file);
            var (text, error) = Read(path, user);
            return new(path, text, error);
        }
    }
}
