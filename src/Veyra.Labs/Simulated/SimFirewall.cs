using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

public sealed partial class SimMachine
{
    /// <summary>The rules in force now. Kept as a file so it is saved with the rest of the machine.</summary>
    private const string LiveRules = "/run/nftables.live";

    public string Ruleset => Files.TryGetValue(LiveRules, out var live) ? live.Content : "";
    private const string AtBoot = "/etc/systemd/system/multi-user.target.wants/nftables.service";

    public bool FirewallEnabled => Files.ContainsKey(AtBoot);

    public void EnableFirewall(bool enabled)
    {
        if (enabled) Put(AtBoot, "", "root", "root", "644");
        else Files.Remove(AtBoot);
    }

    public void LoadRules(string rules) => Put(LiveRules, rules, "root", "root", "600");
}

public sealed partial class SimCommands
{
    private Result Nft(List<string> args, string user)
    {
        if (user != "root") return Fail("Error: Operation not permitted (you must be root)", 1);
        var line = string.Join(' ', args);
        if (line is "list ruleset" or "-a list ruleset") return new Result(machine.Ruleset.Replace("#!/usr/sbin/nft -f\n\nflush ruleset\n\n", "", StringComparison.Ordinal));
        if (line == "flush ruleset") { machine.LoadRules(""); return new Result(""); }
        if (args is ["-f", var path] && machine.Files.TryGetValue(Full(path), out var file)) { machine.LoadRules(file.Content); return new Result(""); }
        return Fail("The simulated server supports: nft list ruleset, nft flush ruleset, nft -f FILE", 1);
    }

    private Result? FirewallUnit(List<string> operands, List<string> flags, string user)
    {
        if (operands is not [var verb, var name] || name is not (NetworkFaults.Unit or NetworkFaults.Unit + ".service")) return null;
        if (!machine.Files.ContainsKey(NetworkFaults.ConfigPath)) return null;
        if (verb is "start" or "stop" or "restart" or "reload" or "enable" or "disable" && user != "root")
            return Fail($"Failed to {verb} {name}: Interactive authentication required.");
        var on = machine.FirewallEnabled;
        switch (verb)
        {
            case "start" or "restart" or "reload":
                machine.LoadRules(machine.Files[NetworkFaults.ConfigPath].Content);
                return new Result("");
            case "stop": machine.LoadRules(""); return new Result("");
            case "enable" or "disable":
                machine.EnableFirewall(verb == "enable");
                if (flags.Contains("--now")) machine.LoadRules(verb == "enable" ? machine.Files[NetworkFaults.ConfigPath].Content : "");
                return new Result("");
            case "is-enabled": return new Result(on ? "enabled\n" : "disabled\n", on ? 0 : 1);
            case "is-active": return new Result(machine.Ruleset.Length > 0 ? "active\n" : "inactive\n", machine.Ruleset.Length > 0 ? 0 : 3);
            case "status":
                return new Result($"● nftables.service - nftables\n     Loaded: loaded ({(on ? "enabled" : "disabled")})\n     Active: {(machine.Ruleset.Length > 0 ? "active (exited)" : "inactive (dead)")}\n");
            default: return null;
        }
    }
}
