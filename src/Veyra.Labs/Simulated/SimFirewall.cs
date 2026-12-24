using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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
        if (line == "list ruleset") return new Result(Listed(machine.Ruleset));
        if (line is "-a list ruleset" or "list ruleset -a" or "--handle list ruleset")
        {
            NumberRules();
            return new Result(Listed(machine.Ruleset, handles: true));
        }
        if (args is ["add" or "insert" or "delete", "rule", var family, var table, var chain, .. var rest] && rest.Count > 0)
            return ChangeRule(args[0], family, table, chain, rest);
        if (line == "flush ruleset") { machine.LoadRules(""); return new Result(""); }
        if (args is ["-f", var path] && machine.Files.TryGetValue(Full(path), out var file)) { machine.LoadRules(file.Content); return new Result(""); }
        return Fail("The simulated server supports: nft [-a] list ruleset, nft flush ruleset, nft -f FILE, nft add|insert|delete rule FAMILY TABLE CHAIN ...", 1);
    }

    private static bool IsRule(string line) => line.Split('#')[0].Trim() is { Length: > 0 } text && !text.EndsWith('{') && text != "}"
        && text != "flush ruleset" && !text.StartsWith("type ", StringComparison.Ordinal) && !text.StartsWith("policy ", StringComparison.Ordinal);

    [GeneratedRegex(@"# handle (\d+)\s*\z")] private static partial Regex Handle();

    // A rule keeps its number until it is deleted, so it is written beside the rule as a comment.
    private void NumberRules()
    {
        if (machine.Ruleset.Length == 0) return;
        var lines = machine.Ruleset.Split('\n');
        var next = lines.Select(l => Handle().Match(l)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Append(3).Max();
        for (var i = 0; i < lines.Length; i++)
            if (IsRule(lines[i]) && !Handle().IsMatch(lines[i])) lines[i] = $"{lines[i].TrimEnd()} # handle {++next}";
        machine.LoadRules(string.Join('\n', lines));
    }

    private Result ChangeRule(string verb, string family, string table, string chain, List<string> rest)
    {
        const string Missing = "Error: Could not process rule: No such file or directory";
        NumberRules();
        var lines = machine.Ruleset.Split('\n').ToList();
        var (inTable, start, end) = (false, -1, -1);
        for (var i = 0; i < lines.Count && end < 0; i++)
        {
            var text = lines[i].Split('#')[0].Trim();
            if (text.StartsWith("table ", StringComparison.Ordinal)) inTable = text.TrimEnd('{').Trim() == $"table {family} {table}";
            else if (inTable && text.TrimEnd('{').Trim() == $"chain {chain}") start = i;
            else if (start >= 0 && text == "}") end = i;
        }
        if (end < 0) return Fail(Missing, 1);

        if (verb == "delete")
        {
            if (rest is not ["handle", var number]) return Fail("Error: syntax error, expecting handle", 1);
            var at = lines.FindIndex(start, end - start, l => Handle().Match(l) is { Success: true } m && m.Groups[1].Value == number);
            if (at < 0) return Fail(Missing, 1);
            lines.RemoveAt(at);
        }
        else
        {
            // "insert" goes before the first rule, "add" after the last.
            var first = lines.FindIndex(start, end - start, IsRule);
            lines.Insert(verb == "insert" && first >= 0 ? first : end, "    " + string.Join(' ', rest));
        }
        machine.LoadRules(string.Join('\n', lines));
        NumberRules();
        return new Result("");
    }

    /// <summary>
    /// Rules as "nft list ruleset" prints them: without comments, the flush and blank lines, indented by tabs, with
    /// port names as numbers, the priority by name, the policy always shown and counters with their counts.
    /// </summary>
    public static string Listed(string rules, bool handles = false)
    {
        var output = new StringBuilder();
        var (depth, closed) = (0, -1);
        foreach (var raw in rules.Split('\n'))
        {
            var text = raw.Split('#')[0].Trim();
            if (text.Length == 0 || text == "flush ruleset") continue;
            if (text.StartsWith('}')) depth = Math.Max(0, depth - 1);
            if (text.StartsWith("type ", StringComparison.Ordinal))
            {
                var parts = text.TrimEnd(';').Split(';', StringSplitOptions.TrimEntries);
                var type = Regex.Replace(parts[0], @"\bpriority 0\b", parts[0].StartsWith("type filter", StringComparison.Ordinal) ? "priority filter" : "priority 0");
                var policy = parts.Skip(1).FirstOrDefault(p => p.StartsWith("policy ", StringComparison.Ordinal)) ?? "policy accept";
                text = parts[0].Contains(" hook ", StringComparison.Ordinal) ? $"{type}; {policy};" : type + ";";
            }
            else if (!text.EndsWith('{') && text != "}")
            {
                text = text.TrimEnd(';').TrimEnd();
                text = Regex.Replace(text, @"\b(ssh|telnet|https?)\b", m => m.Value switch { "ssh" => "22", "telnet" => "23", "http" => "80", _ => "443" });
                text = Regex.Replace(text, @"\b(iif|iifname|oif|oifname) (\w+)\b", m => $"{m.Groups[1].Value} \"{m.Groups[2].Value}\"");
                text = text.Replace("ct state related,established", "ct state established,related", StringComparison.Ordinal);
                text = Regex.Replace(text, @"\bcounter\b(?! packets)", "counter packets 0 bytes 0");
            }
            // A chain or table after another one at the same level has an empty line before it.
            if (text != "}" && closed == depth) output.Append('\n');
            closed = text == "}" ? depth : -1;
            var handle = handles && IsRule(raw) && Handle().Match(raw) is { Success: true } numbered ? " # handle " + numbered.Groups[1].Value : "";
            output.Append('\t', depth).Append(text).Append(handle).Append('\n');
            if (text.EndsWith('{')) depth++;
        }
        return output.ToString();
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
                // Ubuntu's unit is wanted by sysinit.target, so that the rules are in place before the network comes up.
                return new Result(on == (verb == "enable") ? ""
                    : verb == "enable" ? "Created symlink '/etc/systemd/system/sysinit.target.wants/nftables.service' → '/usr/lib/systemd/system/nftables.service'.\n"
                    : "Removed '/etc/systemd/system/sysinit.target.wants/nftables.service'.\n");
            case "is-enabled": return new Result(on ? "enabled\n" : "disabled\n", on ? 0 : 1);
            case "is-active": return new Result(machine.Ruleset.Length > 0 ? "active\n" : "inactive\n", machine.Ruleset.Length > 0 ? 0 : 3);
            case "status":
                return new Result($"● nftables.service - nftables\n     Loaded: loaded ({(on ? "enabled" : "disabled")})\n     Active: {(machine.Ruleset.Length > 0 ? "active (exited)" : "inactive (dead)")}\n");
            default: return null;
        }
    }
}
