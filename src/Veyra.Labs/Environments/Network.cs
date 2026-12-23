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
        var lines = ruleset.Split('\n').Select(l => l.Split('#')[0].Trim()).ToArray();
        // A port can be named alone or inside a set: tcp dport { 22, 8081 } accept.
        var named = new Regex($@"\btcp dport (?:{port}\b|\{{[^}}]*\b{port}\b[^}}]*\}})");
        if (lines.Any(l => named.IsMatch(l) && (l.EndsWith("drop", StringComparison.Ordinal) || l.Contains("reject", StringComparison.Ordinal)))) return true;
        return lines.Any(l => l.Contains("policy drop", StringComparison.Ordinal))
            && !lines.Any(l => l.EndsWith("accept", StringComparison.Ordinal) && (named.IsMatch(l) || Loopback().IsMatch(l)));
    }

    [GeneratedRegex(@"\A(iif|iifname) ""?lo""? accept\z")] private static partial Regex Loopback();

    /// <summary>The fix opened one door: the protection that was there before is still there.</summary>
    public static bool StillGuards(string ruleset) =>
        ruleset.Contains("tcp dport 23 drop", StringComparison.Ordinal) || ruleset.Contains("policy drop", StringComparison.Ordinal);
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
