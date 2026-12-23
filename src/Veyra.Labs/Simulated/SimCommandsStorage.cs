using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>df and truncate, for the problems about full filesystems.</summary>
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

    /// <summary>truncate -s SIZE FILE..., with SIZE 0 or a number of bytes to cut a file down to.</summary>
    private Result Truncate(List<string> args, string user)
    {
        string? size = null;
        var names = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "-s" or "--size" && i + 1 < args.Count) size = args[++i];
            else if (args[i].StartsWith("--size=", StringComparison.Ordinal)) size = args[i][7..];
            else if (args[i].StartsWith("-s", StringComparison.Ordinal) && args[i].Length > 2) size = args[i][2..];
            else if (args[i] == "-c" || args[i] == "--no-create") continue;
            else if (args[i].StartsWith('-')) return Fail($"truncate: invalid option -- '{args[i].TrimStart('-')[..1]}'\nTry 'truncate --help' for more information.");
            else names.Add(args[i]);
        }
        if (size is null) return Fail("truncate: you must specify either '--size' or '--reference'\nTry 'truncate --help' for more information.");
        if (names.Count == 0) return Fail("truncate: missing file operand\nTry 'truncate --help' for more information.");
        if (!int.TryParse(size, out var bytes) || bytes < 0) return Fail($"truncate: Invalid number: '{size}'");
        foreach (var name in names)
        {
            var path = Full(name);
            var (content, _) = Read(path, user);
            var kept = content is null ? "" : System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(content).Take(bytes).ToArray());
            // A file grown with truncate is padded with zero bytes; the simulator keeps it as it was.
            if (Write(path, kept, user) is { } why) return Fail($"truncate: cannot open '{name}' for writing: {why}");
        }
        return new Result("");
    }
}
