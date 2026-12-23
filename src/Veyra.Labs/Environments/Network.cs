using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>The firewall rules used by the networking problems, and how the checks read them.</summary>
public static partial class NetworkFaults
{
    public const string ConfigPath = "/etc/nftables.conf";
    public const string Unit = "nftables";
    public const string NameServicePath = "/etc/nsswitch.conf";

    /// <summary>"block" drops the service's port; "allowlist" drops everything and lets the wrong port through.</summary>
    public static string Ruleset(int port, string mode)
    {
        var (policy, rules) = mode == "allowlist"
            ? ("drop", $"\t\tct state established,related accept\n\t\ttcp dport 22 accept\n\t\ttcp dport {port - 1} accept\n")
            : ("accept", $"\t\ttcp dport 23 drop\n\t\ttcp dport {port} drop\n");
        return "#!/usr/sbin/nft -f\n\nflush ruleset\n\ntable inet inventory_fw {\n\tchain input {\n"
            + $"\t\ttype filter hook input priority 0; policy {policy};\n{rules}\t}}\n}}\n";
    }

    /// <summary>Whether these rules stop a new connection to the port.</summary>
    public static bool Blocks(string ruleset, int port)
    {
        var lines = Rules(ruleset);
        // As the firewall does it: the first rule that decides about the port wins, and the policy covers the rest.
        foreach (var line in lines)
        {
            var accepts = line.EndsWith("accept", StringComparison.Ordinal);
            var refuses = line.EndsWith("drop", StringComparison.Ordinal) && !line.Contains("policy", StringComparison.Ordinal)
                          || line.Contains("reject", StringComparison.Ordinal);
            if (!accepts && !refuses) continue;
            if (accepts && Loopback().IsMatch(line)) return false;
            if (DestinationPort().Match(line) is { Success: true } match && Covers(match.Groups[1].Value, port)) return refuses;
        }
        return lines.Any(l => l.Contains("policy drop", StringComparison.Ordinal));
    }

    // A comment or a trailing semicolon does not change what a rule does.
    private static string[] Rules(string ruleset) =>
        [.. ruleset.Split('\n').Select(l => Regex.Replace(l.Split('#')[0], @"\s+comment\s+""[^""]*""", "").Trim().TrimEnd(';').Trim())];

    /// <summary>One port, a range like 8000-9000, or a set of either: { 22, 8000-9000 }.</summary>
    private static bool Covers(string ports, int port) => ports.Trim('{', '}').Split(',', StringSplitOptions.TrimEntries).Any(part =>
        part.Split('-') is var ends && int.TryParse(ends[0], out var low)
        && int.TryParse(ends[^1], out var high) && port >= low && port <= high);

    [GeneratedRegex(@"\b(?:tcp|th) dport (\{[^}]*\}|\d+(?:-\d+)?)")] private static partial Regex DestinationPort();

    [GeneratedRegex(@"\A(iif|iifname) ""?lo""? accept\z")] private static partial Regex Loopback();

    /// <summary>
    /// Whether these rules, a file or what "nft list ruleset" prints, let only SSH in from the network. An input chain
    /// of a table for both IPv4 and IPv6 (inet), or one each for ip and ip6, drops by default, and its rules accept no
    /// more than replies, loopback, ICMP and port 22. No input chain refuses SSH, and the given port stays closed.
    /// </summary>
    public static bool OnlySshGetsIn(string ruleset, int port)
    {
        var chains = Chains(ServiceNames(ruleset));
        var inputs = chains.Where(c => c.Hook == "input").ToArray();
        if (inputs.Length == 0 || inputs.Any(c => Refuses(c, 22, chains))) return false;
        var guarded = inputs.Where(c => c.Policy == "drop" && Narrow(c, chains, 0) && Refuses(c, 23, chains) && Refuses(c, port, chains))
            .Select(c => c.Family).ToHashSet();
        return guarded.Contains("inet") || guarded.Contains("ip") && guarded.Contains("ip6");
    }

    public sealed record Chain(string Family, string Table, string Name, string? Hook, string? Policy, string[] Rules);

    /// <summary>The chains of a ruleset written as nested blocks, which both a file and "nft list ruleset" use.</summary>
    public static List<Chain> Chains(string ruleset)
    {
        var chains = new List<Chain>();
        // Braces of a set, such as "{ 22, 80 }", stay inside their rule.
        var text = Regex.Replace(string.Join('\n', Rules(ruleset)), @"(?<!\b(?:chain \S+|table \S+ \S+|table \S+) )\{([^{};\n]*)\}", m => "<" + m.Groups[1].Value + ">");
        foreach (Match table in TableBlock().Matches(text))
            foreach (Match chain in ChainBlock().Matches(table.Groups["body"].Value))
            {
                var lines = chain.Groups["body"].Value.Split((char[])['\n', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Replace('<', '{').Replace('>', '}')).ToArray();
                var hook = lines.Select(l => Regex.Match(l, @"\bhook (\w+)")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
                var policy = lines.Select(l => Regex.Match(l, @"\Apolicy (\w+)\z")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
                var rules = lines.Where(l => !l.StartsWith("type ", StringComparison.Ordinal) && !l.StartsWith("policy ", StringComparison.Ordinal)
                    && !l.StartsWith("comment ", StringComparison.Ordinal)).ToArray();
                chains.Add(new(table.Groups["family"].Value, table.Groups["name"].Value, chain.Groups["name"].Value, hook, policy ?? (hook is null ? null : "accept"), rules));
            }
        return chains;
    }

    // Port names that nft also accepts, written as the numbers "nft list ruleset" prints.
    private static string ServiceNames(string ruleset) => Regex.Replace(ruleset, @"\b(ssh|telnet|https?)\b(?=[^\n]*\b(accept|drop|reject)\b)",
        m => m.Value switch { "ssh" => "22", "telnet" => "23", "http" => "80", _ => "443" });

    private static string Verdictless(string rule) => Regex.Replace(rule, @"\bcounter( packets \d+ bytes \d+)?\s*", "").Trim();

    /// <summary>Whether a new connection to the port is turned away, as the firewall decides: the first rule that settles it wins.</summary>
    private static bool Refuses(Chain chain, int port, List<Chain> all) => Verdict(chain, port, all, 0) ?? chain.Policy == "drop";

    /// <summary>What the first rule that settles the port decides, following jumps, or null when none does.</summary>
    private static bool? Verdict(Chain chain, int port, List<Chain> all, int depth)
    {
        foreach (var rule in chain.Rules.Select(Verdictless))
        {
            var decided = Jump(rule, chain, all) is { } target
                ? depth < 4 ? Verdict(target, port, all, depth + 1) : true
                : Decides(rule, port);
            if (decided is not null) return decided;
        }
        return null;
    }

    private static Chain? Jump(string rule, Chain from, List<Chain> all) =>
        Regex.Match(rule, @"\A(?:jump|goto) (\S+)\z") is { Success: true } jump
            ? all.FirstOrDefault(c => c.Table == from.Table && c.Family == from.Family && c.Name == jump.Groups[1].Value) : null;

    /// <summary>True for a rule that refuses the port, false for one that lets it in, null for one that does not say.</summary>
    private static bool? Decides(string rule, int port)
    {
        if (Regex.Match(rule, @"\b(?:tcp|th) dport vmap \{([^}]*)\}") is { Success: true } map)
            foreach (var entry in map.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries))
                if (entry.Split(':', StringSplitOptions.TrimEntries) is [var ports, var verdict] && Covers(ports, port))
                    return verdict != "accept";
        var accepts = rule.EndsWith("accept", StringComparison.Ordinal);
        var refuses = rule.EndsWith("drop", StringComparison.Ordinal) || rule.Contains("reject", StringComparison.Ordinal);
        if (!accepts && !refuses || FromLoopback().IsMatch(rule)) return null;
        if (DestinationPort().Match(rule) is { Success: true } match) return Covers(match.Groups[1].Value, port) ? refuses : null;
        // A rule about replies, loopback or ICMP is not about a new connection from the network.
        if (Harmless(rule)) return null;
        // Anything else that accepts lets everything it matches in, which is more than SSH.
        return accepts ? false : null;
    }

    /// <summary>Every rule that accepts is about replies, loopback, ICMP or port 22 alone, also in the chains it jumps to.</summary>
    private static bool Narrow(Chain chain, List<Chain> all, int depth)
    {
        foreach (var rule in chain.Rules.Select(Verdictless))
        {
            if (rule.StartsWith("jump ", StringComparison.Ordinal) || rule.StartsWith("goto ", StringComparison.Ordinal))
            {
                if (depth >= 4 || Jump(rule, chain, all) is not { } target || !Narrow(target, all, depth + 1)) return false;
                continue;
            }
            if (Regex.Match(rule, @"\b(?:tcp|th) dport vmap \{([^}]*)\}") is { Success: true } map)
            {
                if (map.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Any(e => e.EndsWith("accept", StringComparison.Ordinal) && e.Split(':')[0].Trim() != "22"))
                    return false;
                continue;
            }
            if (Regex.Match(rule, @"\Act state vmap \{([^}]*)\}") is { Success: true } states)
            {
                if (states.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Any(e => e.EndsWith("accept", StringComparison.Ordinal)
                    && e.Split(':')[0].Trim() is not ("established" or "related"))) return false;
                continue;
            }
            if (!rule.EndsWith("accept", StringComparison.Ordinal) || Harmless(rule)) continue;
            if (DestinationPort().Match(rule) is not { Success: true } ports || ports.Groups[1].Value.Trim('{', '}').Split(',', StringSplitOptions.TrimEntries) is not ["22"]
                || rule.Contains("udp", StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static bool Harmless(string rule) => FromLoopback().IsMatch(rule) || Replies().IsMatch(rule) || Icmp().IsMatch(rule);

    [GeneratedRegex(@"\btable (?<family>ip|ip6|inet) (?<name>\S+) \{(?<body>(?:[^{}]|\{(?:[^{}])*\})*)\}")] private static partial Regex TableBlock();
    [GeneratedRegex(@"\bchain (?<name>\S+) \{(?<body>[^{}]*)\}")] private static partial Regex ChainBlock();
    [GeneratedRegex(@"\Act state \{? ?(established|related)( ?, ?(established|related))? ?\}?( accept)?\z")] private static partial Regex Replies();
    [GeneratedRegex(@"\b(?:meta )?(iif|iifname) ""?lo""?(\s|\z)")] private static partial Regex FromLoopback();
    [GeneratedRegex(@"\A(?:meta l4proto (?:icmp|ipv6-icmp|icmpv6|\{ ?icmp, ?ipv6-icmp ?\})|ip protocol icmp|ip6 nexthdr (?:icmpv6|ipv6-icmp)|icmp type .+|icmpv6 type .+)( accept)?\z")] private static partial Regex Icmp();

    /// <summary>The fix opened one door: the protection that was there before is still there.</summary>
    public static bool StillGuards(string ruleset) =>
        Rules(ruleset).Any(l => l.Contains("tcp dport 23 drop", StringComparison.Ordinal) || l.Contains("policy drop", StringComparison.Ordinal));
}

public static partial class OperationCatalog
{
    public const string Firewall = "set_firewall";

    /// <summary>Takes /etc/hosts out of the places names are looked up.</summary>
    public const string NameSources = "set_name_sources";

    private static bool ValidateNetwork(StepSpec step)
    {
        if (step.Op == NameSources)
        {
            Arg(step, "sources", NameSourcePattern());
            return true;
        }
        if (step.Op != Firewall) return false;
        Arg(step, "port", PortPattern());
        Arg(step, "mode", FirewallModePattern());
        return true;
    }

    private static string FirewallScript(int port, string mode) => string.Join('\n',
        "set -e",
        Put(NetworkFaults.ConfigPath, NetworkFaults.Ruleset(port, mode)),
        $"systemctl enable {NetworkFaults.Unit}",
        $"systemctl restart {NetworkFaults.Unit}");

    private static string NameSourceScript(string sources) => string.Join('\n',
        "set -e",
        $"sed -i 's/^hosts:.*/hosts:          {sources}/' {NetworkFaults.NameServicePath}");

    [GeneratedRegex(@"\Amyhostname\z")] private static partial Regex NameSourcePattern();
    [GeneratedRegex(@"\A(block|allowlist)\z")] private static partial Regex FirewallModePattern();
}
