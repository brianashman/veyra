using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>The settings of the practice unit that can stop it before its program ever runs.</summary>
public sealed partial class SimMachine
{
    /// <summary>What systemctl says when start or restart is refused outright, or null.</summary>
    public string? StartError { get; private set; }

    /// <summary>A unit the practice service requires that is not installed. systemd adds these up, file by file.</summary>
    private string? MissingRequirement() => new[] { LabService.UnitPath }.Concat(DropIns()).Where(Files.ContainsKey)
        .SelectMany(p => Files[p].Content.Split('\n'))
        .Where(l => l.StartsWith("Requires=", StringComparison.Ordinal))
        .SelectMany(l => l["Requires=".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .FirstOrDefault(u => !u.EndsWith(".target", StringComparison.Ordinal) && !Files.ContainsKey(UnitFolder + u));

    /// <summary>Fails the start the way systemd does when it cannot set up the process. True when it did.</summary>
    private bool SetupFails(Dictionary<string, string> unit)
    {
        const string name = LabService.Unit + ".service";
        var environment = unit.GetValueOrDefault("EnvironmentFile", "");
        var folder = unit.GetValueOrDefault("WorkingDirectory", "");
        string result;
        if (environment.Length > 0 && environment[0] != '-' && !Files.ContainsKey(environment))
        {
            Log("systemd[1]", $"{name}: Failed to load environment files: No such file or directory");
            Log("systemd[1]", $"{name}: Failed to spawn 'start' task: No such file or directory");
            result = "resources";
            StartError = $"Job for {name} failed because of unavailable resources or another system error.\nSee \"systemctl status {name}\" and \"journalctl -xeu {name}\" for details.";
        }
        else if (folder.Length > 0 && folder[0] is not ('-' or '~') && !(Files.TryGetValue(folder.TrimEnd('/'), out var found) && found.IsDirectory))
        {
            Log("(python3)[1412]", $"{name}: Changing to the requested working directory failed: No such file or directory");
            Log("(python3)[1412]", $"{name}: Failed at step CHDIR spawning /usr/bin/python3: No such file or directory");
            Log("systemd[1]", $"{name}: Main process exited, code=exited, status=200/CHDIR");
            result = "exit-code";
        }
        else return false;
        Failed = true;
        Log("systemd[1]", $"{name}: Failed with result '{result}'.");
        return true;
    }

    public string FailureResult() => Journal.LastOrDefault(l => l.Contains(LabService.Unit + ".service: Failed with result", StringComparison.Ordinal))
        is { } line && line.Contains("'resources'", StringComparison.Ordinal) ? "resources" : "exit-code";
}
