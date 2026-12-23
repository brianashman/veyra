using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>df, find, truncate and wildcards, for the problems about full filesystems.</summary>
public sealed partial class SimCommands
{
    /// <summary>df for the collector's and the shop's filesystems, or null when neither is on this machine.</summary>
    private Result? StorageDf(List<string> operands, List<string> flags)
    {
        var collector = machine.Files.ContainsKey(Collector.Script);
        var shop = machine.Files.ContainsKey(Sessions.Script);
        if (!collector && !shop) return null;
        var held = machine.CollectorHoldsSpace;
        var used = collector ? (held ? 4096 : 4) : 8;
        var free = shop ? Math.Max(0, Sessions.Inodes - machine.ShopInodes) : 0;
        var mount = collector ? Collector.Folder : Sessions.Folder;
        // The forms the checks use.
        if (flags.Contains("--output=used")) return new Result($" Used\n{used,5}\n");
        if (flags.Contains("--output=iavail")) return new Result($"IFree\n{(shop ? free : 100000),5}\n");
        var onlyOne = operands.Count > 0;
        var inodes = flags.Any(f => !f.StartsWith("--") && f.Contains('i'));
        var header = inodes ? "Filesystem     Inodes  IUsed  IFree IUse% Mounted on\n" : "Filesystem      Size  Used Avail Use% Mounted on\n";
        var root = inodes ? "/dev/sda2        1.6M   98K   1.5M    7% /\n" : "/dev/sda2        25G  6.1G   18G  26% /\n";
        var line = collector
            ? inodes ? $"tmpfs            500K      2   500K    1% {mount}\n"
                : $"tmpfs           4.0M  {(held ? "4.0M     0 100%" : "4.0K  4.0M   1%")} {mount}\n"
            : inodes ? $"/dev/loop0        {Sessions.Inodes,3}    {Sessions.Inodes - free,3}    {free,3}  {(Sessions.Inodes - free) * 100 / Sessions.Inodes,3}% {mount}\n"
                : $"/dev/loop0      8.0M  8.0K  8.0M   1% {mount}\n";
        return new Result(header + (onlyOne ? "" : root) + line);
    }

    /// <summary>Only "find FOLDER [-type f] [-name PATTERN] [-delete]", and the count through "wc -l".</summary>
    private Result Find(List<string> args, string user)
    {
        var folder = args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".";
        var path = Full(folder);
        if (!machine.Files.ContainsKey(path)) return Fail($"find: '{folder}': No such file or directory");
        var n = args.IndexOf("-name");
        var pattern = n >= 0 && n + 1 < args.Count ? args[n + 1] : "*";
        var found = machine.Files.Where(f => !f.Value.IsDirectory && f.Key.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal)
                && Matches(f.Key[(f.Key.LastIndexOf('/') + 1)..], pattern))
            .Select(f => f.Key).Order(StringComparer.Ordinal).ToList();
        if (!args.Contains("-delete")) return new Result(Join(found));
        var errors = found.Select(f => Remove([f], user, false, false).Error).Where(e => e.Length > 0).ToList();
        return new Result("", errors.Count == 0 ? 0 : 1, string.Concat(errors));
    }

    private static bool Matches(string name, string pattern) =>
        Regex.IsMatch(name, "\\A" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "\\z");

    /// <summary>A * in the last part of a path, as the shell would expand it. Nothing found leaves it as written.</summary>
    private IEnumerable<string> Expand(string name)
    {
        if (!name.Contains('*')) return [name];
        var path = Full(name);
        var slash = path.LastIndexOf('/');
        var pattern = path[(slash + 1)..];
        // Hidden names only match a pattern that starts with a dot.
        var found = Children(slash == 0 ? "/" : path[..slash]).Where(c => c[(c.LastIndexOf('/') + 1)..] is var n
            && (pattern.StartsWith('.') || !n.StartsWith('.')) && Matches(n, pattern)).ToList();
        return found.Count > 0 ? found : [name];
    }

    private Result Truncate(List<string> args, string user)
    {
        if (args is not ["-s", "0", var target]) return Fail("usage here: truncate -s 0 FILE");
        return Write(Full(target), "", user) is { } why ? Fail($"truncate: cannot open '{target}' for writing: {why}") : new Result("");
    }
}
