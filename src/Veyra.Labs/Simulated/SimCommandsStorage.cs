using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>df, du and truncate, for the problems about full filesystems.</summary>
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

// ---- du ----------------------------------------------------------------------------------

    /// <summary>
    /// The space a file takes on its filesystem: whole 4 KiB blocks. A folder takes one block, except on the
    /// memory-backed filesystems, where it takes none. /proc and /sys take none either.
    /// </summary>
    private long Allocated(string path, SimFile file)
    {
        if (path.StartsWith("/proc/", StringComparison.Ordinal) || path is "/proc" or "/sys") return 0;
        if (file.Link is not null) return 0;
        if (file.IsDirectory) return Mount(path) == "/" || Mount(path) == Sessions.Folder ? 4096 : 0;
        return (Bytes(file) + 4095) / 4096 * 4096;
    }

    /// <summary>A size as du -h prints it: rounded up, with one decimal below ten.</summary>
    private static string DuHuman(long bytes)
    {
        if (bytes == 0) return "0";
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture);
        var value = bytes / 1024.0;
        var unit = 0;
        while (value >= 1024 && unit < 2) { value /= 1024; unit++; }
        var shown = value < 10 ? (Math.Ceiling(value * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture)
            : Math.Ceiling(value).ToString(CultureInfo.InvariantCulture);
        return shown + "KMG"[unit];
    }

    /// <summary>du with -s -a -h -k -m -b -c -x, --apparent-size and -d N.</summary>
    private Result Du(List<string> args, string user)
    {
        bool summary = false, all = false, human = false, total = false, oneSystem = false, apparent = false;
        var unit = 1024L;
        int? depth = null;
        var names = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.Length < 2 || a[0] != '-') { names.Add(a); continue; }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                if (a == "--summarize") summary = true;
                else if (a == "--all") all = true;
                else if (a == "--human-readable") human = true;
                else if (a == "--total") total = true;
                else if (a == "--one-file-system") oneSystem = true;
                else if (a == "--apparent-size") apparent = true;
                else if (a == "--bytes") (apparent, unit, human) = (true, 1, false);
                else if (a.StartsWith("--max-depth=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(a["--max-depth=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var level))
                        return Fail($"du: invalid maximum depth ‘{a["--max-depth=".Length..]}’\nTry 'du --help' for more information.");
                    depth = level;
                }
                else return Fail($"du: the simulated server does not have the option '{a}'\nTry 'du --help' for more information.");
                continue;
            }
            for (var j = 1; j < a.Length; j++)
            {
                var letter = a[j];
                if (letter == 's') summary = true;
                else if (letter == 'a') all = true;
                else if (letter == 'h') human = true;
                else if (letter == 'c') total = true;
                else if (letter == 'x') oneSystem = true;
                else if (letter == 'k') (unit, human) = (1024, false);
                else if (letter == 'm') (unit, human) = (1024 * 1024, false);
                else if (letter == 'b') (apparent, unit, human) = (true, 1, false);
                else if (letter == 'd')
                {
                    var value = j + 1 < a.Length ? a[(j + 1)..] : i + 1 < args.Count ? args[++i] : null;
                    if (value is null) return Missing("du", "option requires an argument -- 'd'");
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var level))
                        return Fail($"du: invalid maximum depth ‘{value}’\nTry 'du --help' for more information.");
                    depth = level;
                    break;
                }
                else return Missing("du", $"invalid option -- '{letter}'");
            }
        }
        if (summary && all) return Missing("du", "cannot both summarize and show all entries");
        if (summary && depth is > 0) return Missing("du", $"warning: summarizing conflicts with --max-depth={depth}");
        if (summary) depth = 0;
        if (names.Count == 0) names.Add(".");

        var output = new StringBuilder();
        var errors = new StringBuilder();
        var sum = 0L;
        string Line(long bytes, string name) => $"{(human ? DuHuman(bytes) : ((bytes + unit - 1) / unit).ToString(CultureInfo.InvariantCulture))}\t{name}\n";

        long Walk(string path, string shown, int level, string system)
        {
            var file = machine.Files[path];
            var size = apparent ? file.IsDirectory ? 4096 : Bytes(file) : Allocated(path, file);
            if (file.IsDirectory && file.Link is null)
            {
                if (!machine.Allows(file, user, 4) || !machine.Allows(file, user, 1))
                    errors.Append($"du: cannot read directory '{shown}': Permission denied\n");
                else
                    foreach (var child in Children(path).ToList())
                    {
                        if (oneSystem && Mount(child) != system) continue;
                        size += Walk(child, shown.TrimEnd('/') + "/" + LastPart(child), level + 1, system);
                    }
            }
            // Folders are printed after what they hold, and files only when -a asks or they were named.
            if (level == 0 || (file.IsDirectory || all) && (depth is null || level <= depth)) output.Append(Line(size, shown));
            return size;
        }

        foreach (var name in names)
        {
            var path = Full(name);
            var there = machine.Files.ContainsKey(path);
            if (name.Length == 0 || !there || !Reachable(path, user))
            {
                errors.Append($"du: cannot access '{name}': {(name.Length > 0 && there ? "Permission denied" : "No such file or directory")}\n");
                continue;
            }
            // A link named with a slash at the end is followed; otherwise du counts the link itself.
            if (name.EndsWith('/')) path = Follow(path);
            sum += Walk(path, name, 0, Mount(path));
        }
        if (total) output.Append(Line(sum, "total"));
        return new Result(output.ToString(), errors.Length > 0 ? 1 : 0, errors.ToString());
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
