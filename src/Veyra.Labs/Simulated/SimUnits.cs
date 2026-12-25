using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>A unit the learner wrote, as systemd last read it: editing the file changes nothing until daemon-reload.</summary>
public sealed record SimUnit(string Text, bool Enabled = false, bool Active = false, bool Failed = false)
{
    /// <summary>What the unit's file held when systemd read it, to tell when it has been edited since.</summary>
    public string? Read { get; init; }
}

/// <summary>Services and timers the learner writes themselves.</summary>
public sealed partial class SimMachine
{
    public const string UnitFolder = "/etc/systemd/system/";

    /// <summary>Where "systemctl set-property" writes its lasting drop-ins.</summary>
    public const string ControlFolder = "/etc/systemd/system.control/";

    /// <summary>Keyed by full unit name, such as status-page.service.</summary>
    public readonly Dictionary<string, SimUnit> Units = new(StringComparer.Ordinal);
    public readonly HashSet<string> NamedGroups = new(StringComparer.Ordinal);

    // The units the exercises install are modelled on their own.
    public static bool IsOwnUnitName(string name) => (name.EndsWith(".service", StringComparison.Ordinal) || name.EndsWith(".timer", StringComparison.Ordinal))
        && !name.StartsWith(LabService.Unit, StringComparison.Ordinal) && !name.StartsWith(BackupJob.Name, StringComparison.Ordinal);

    public void ReloadUnits()
    {
        var written = Files.Where(f => !f.Value.IsDirectory && f.Key.StartsWith(UnitFolder, StringComparison.Ordinal)
                && IsOwnUnitName(f.Key[UnitFolder.Length..]))
            .ToDictionary(f => f.Key[UnitFolder.Length..], f => f.Value.Content);
        foreach (var name in Units.Keys.Where(n => !written.ContainsKey(n)).ToArray()) Units.Remove(name);
        foreach (var (name, file) in written)
        {
            // Drop-ins come after the unit, so a later setting wins.
            var text = file + string.Concat(new[] { UnitFolder + name + ".d/", ControlFolder + name + ".d/" }.SelectMany(folder => Files
                    .Where(f => !f.Value.IsDirectory && f.Key.StartsWith(folder, StringComparison.Ordinal) && f.Key.EndsWith(".conf", StringComparison.Ordinal))
                    .OrderBy(f => f.Key, StringComparer.Ordinal))
                .Select(f => $"\n# {f.Key}\n{f.Value.Content}"));
            Units[name] = (Units.TryGetValue(name, out var unit) ? unit with { Text = text } : new SimUnit(text)) with { Read = file };
        }
    }

    public static string? Setting(SimUnit unit, string key) => unit.Text.Split('\n').Select(l => l.Trim())
        .LastOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..].Trim();

    /// <summary>What a running web server of the learner's serves, from where.</summary>
    public sealed record WebServer(string Address, int Port, string Directory, string User);

    public IEnumerable<WebServer> WebServers() => Units.Values.Where(u => u.Active).Select(WebServerOf).OfType<WebServer>();

    /// <summary>Reads "python3 -m http.server [--bind A] [--directory D] [PORT]", or returns null for any other command.</summary>
    public static WebServer? WebServerOf(SimUnit unit)
    {
        var words = (Setting(unit, "ExecStart") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is not [var python, "-m", "http.server", ..] || python is not ("/usr/bin/python3" or "/bin/python3" or "python3")) return null;
        var (address, port, directory) = ("0.0.0.0", 8000, Setting(unit, "WorkingDirectory") ?? "/");
        for (var i = 3; i < words.Length; i++)
        {
            var next = i + 1 < words.Length ? words[i + 1] : "";
            if (words[i] is "--bind" or "-b") (address, i) = (next, i + 1);
            else if (words[i] is "--directory" or "-d") (directory, i) = (next, i + 1);
            else if (int.TryParse(words[i], out var number)) port = number;
            else return null;
        }
        return new(address, port, directory.TrimEnd('/'), Setting(unit, "User") ?? "root");
    }

    /// <summary>GET from one of the learner's web servers, or null when none listens on that port.</summary>
    public (int Status, string Body)? Fetch(string host, int port, string path)
    {
        if (WebServers().FirstOrDefault(s => s.Port == port) is not { } server || Resolve(host) is not { } address || !address.StartsWith("127."))
            return null;
        // Listening on the IPv6 loopback only, it cannot be reached at 127.0.0.1; "localhost" tries both.
        if (server.Address == "::1" && host is not ("localhost" or "::1")) return null;
        var file = server.Directory + (path.EndsWith('/') ? path + "index.html" : path);
        return !file.Contains("..", StringComparison.Ordinal) && CanReach(file, server.User)
            && Files.TryGetValue(file, out var found) && !found.IsDirectory && Allows(found, server.User, 4)
            ? (200, found.Content) : (404, "File not found\n");
    }

    public bool CanReach(string path, string user)
    {
        for (var at = path; at.LastIndexOf('/') > 0;)
        {
            at = at[..at.LastIndexOf('/')];
            if (Files.TryGetValue(at, out var folder) && !Allows(folder, user, 1)) return false;
        }
        return true;
    }
}
