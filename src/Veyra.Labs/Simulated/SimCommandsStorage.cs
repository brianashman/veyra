using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>df, du and truncate, for the problems about full filesystems.</summary>
public sealed partial class SimCommands
{
    // ---- df ----------------------------------------------------------------------------------

    private sealed record Filesystem(string Source, string Type, string Target, long Kib, long UsedKib, long Inodes, long UsedInodes);

    /// <summary>The filesystems on this machine, the root one first. Its figures are fixed; the small ones add up their files.</summary>
    private List<Filesystem> Filesystems()
    {
        var list = new List<Filesystem> { new("/dev/sda2", "ext4", "/", 25_600_000, 6_350_000, 1_638_400, 100_000) };
        long Inodes(string target) => machine.Files.Keys.Count(p => p == target || p.StartsWith(target + "/", StringComparison.Ordinal));
        long Used(string target) => machine.Files.Where(f => f.Key == target || f.Key.StartsWith(target + "/", StringComparison.Ordinal))
            .Sum(f => Allocated(f.Key, f.Value)) / 1024;
        if (machine.Files.ContainsKey(Collector.Script))
            // The deleted log is in no folder, so du cannot see it, but its blocks are still taken.
            list.Add(new("tmpfs", "tmpfs", Collector.Folder, 4096, machine.CollectorHoldsSpace ? 4096 : Used(Collector.Folder), 512_000, Inodes(Collector.Folder)));
        if (machine.Files.ContainsKey(Sessions.Script))
            list.Add(new("/dev/loop0", "ext4", Sessions.Folder, 8192, Used(Sessions.Folder), Sessions.Inodes, machine.ShopInodes));
        if (HasSmallDisk)
            list.Add(new("tmpfs", "tmpfs", BackupJob.Destination, 2048,
                machine.Files.ContainsKey(BackupJob.Leftover) ? 2048 : Math.Min(2048, Used(BackupJob.Destination)), 512_000, Inodes(BackupJob.Destination)));
        return list;
    }

    /// <summary>df with -h, -i, -T, -k, -t TYPE, -x TYPE, --output=FIELDS and paths.</summary>
    private Result Df(List<string> args)
    {
        bool human = false, inodes = false, types = false;
        string[]? fields = null;
        var only = new List<string>();
        var without = new List<string>();
        var names = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.Length < 2 || a[0] != '-') { names.Add(a); continue; }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                if (a == "--human-readable") human = true;
                else if (a == "--inodes") inodes = true;
                else if (a == "--print-type") types = true;
                else if (a.StartsWith("--output=", StringComparison.Ordinal)) fields = a["--output=".Length..].Split(',');
                else if (a.StartsWith("--type=", StringComparison.Ordinal)) only.Add(a["--type=".Length..]);
                else if (a.StartsWith("--exclude-type=", StringComparison.Ordinal)) without.Add(a["--exclude-type=".Length..]);
                else return Fail($"df: the simulated server does not have the option '{a}'\nTry 'df --help' for more information.");
                continue;
            }
            for (var j = 1; j < a.Length; j++)
            {
                var letter = a[j];
                if (letter == 'h') human = true;
                else if (letter == 'i') inodes = true;
                else if (letter == 'T') types = true;
                else if (letter is 'k' or 'P') human = false;
                else if (letter is 't' or 'x')
                {
                    var value = j + 1 < a.Length ? a[(j + 1)..] : i + 1 < args.Count ? args[++i] : null;
                    if (value is null) return Missing("df", $"option requires an argument -- '{letter}'");
                    (letter == 't' ? only : without).Add(value);
                    break;
                }
                else return Missing("df", $"invalid option -- '{letter}'");
            }
        }
        if (fields is not null && fields.FirstOrDefault(f => f is not ("source" or "fstype" or "size" or "used" or "avail" or "pcent"
            or "itotal" or "iused" or "iavail" or "ipcent" or "target")) is { } unknown)
            return Fail($"df: option --output: field ‘{unknown}’ unknown\nTry 'df --help' for more information.");
        fields ??= inodes ? ["source", "itotal", "iused", "iavail", "ipcent", "target"] : ["source", "size", "used", "avail", "pcent", "target"];
        if (types) fields = [fields[0], "fstype", .. fields[1..]];

        var all = Filesystems();
        var errors = new StringBuilder();
        var shown = new List<Filesystem>();
        foreach (var name in names)
        {
            var path = Full(name);
            if (!machine.Files.ContainsKey(path)) errors.Append($"df: {name}: No such file or directory\n");
            else shown.Add(all.First(f => f.Target == Mount(Follow(path))));
        }
        if (names.Count == 0) shown = all;
        shown = shown.Where(f => (only.Count == 0 || only.Contains(f.Type)) && !without.Contains(f.Type)).ToList();
        if (shown.Count == 0)
            return new Result("", 1, errors.Length > 0 ? errors.ToString() : "df: no file systems processed\n");

        // Sizes are in KiB unless -h; counts of files are plain numbers unless -h.
        string Size(long kib) => human ? DuHuman(kib * 1024) : kib.ToString(CultureInfo.InvariantCulture);
        string Count(long n) => !human || n < 1024 ? n.ToString(CultureInfo.InvariantCulture) : DuHuman(n);
        static string Percent(long used, long total) => total == 0 ? "-" : $"{(used * 100 + total - 1) / total}%";
        string Title(string field) => field switch
        {
            "source" => "Filesystem", "fstype" => "Type", "size" => human ? "Size" : "1K-blocks", "used" => "Used",
            "avail" => human ? "Avail" : "Available", "pcent" => "Use%", "itotal" => "Inodes", "iused" => "IUsed",
            "iavail" => "IFree", "ipcent" => "IUse%", _ => "Mounted on",
        };
        // Some of the root filesystem is kept back, so what is used and what is left do not add up to its size.
        long Available(Filesystem f) => f.Target == "/" ? 18_100_000 : f.Kib - f.UsedKib;
        string Value(Filesystem f, string field) => field switch
        {
            "source" => f.Source, "fstype" => f.Type, "size" => Size(f.Kib), "used" => Size(f.UsedKib), "avail" => Size(Available(f)),
            "pcent" => Percent(f.UsedKib, f.UsedKib + Available(f)), "itotal" => Count(f.Inodes), "iused" => Count(f.UsedInodes),
            "iavail" => Count(f.Inodes - f.UsedInodes), "ipcent" => Percent(f.UsedInodes, f.Inodes), _ => f.Target,
        };
        var rows = shown.Select(f => fields.Select(field => Value(f, field)).ToArray()).Prepend(fields.Select(Title).ToArray()).ToList();
        var widths = fields.Select((field, c) => Math.Max(field is "source" ? 14 : field is "fstype" ? 4 : field is "pcent" or "ipcent" ? 4 : 5,
            rows.Max(r => r[c].Length))).ToArray();
        var text = rows.Select(r => string.Join(' ', r.Select((cell, c) => fields[c] is "source" or "fstype" ? cell.PadRight(widths[c])
            : fields[c] == "target" ? cell : cell.PadLeft(widths[c]))));
        return new Result(Join(text), errors.Length > 0 ? 1 : 0, errors.ToString());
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
        var create = true;
        var names = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "-s" or "--size" && i + 1 < args.Count) size = args[++i];
            else if (args[i].StartsWith("--size=", StringComparison.Ordinal)) size = args[i][7..];
            else if (args[i].StartsWith("-s", StringComparison.Ordinal) && args[i].Length > 2) size = args[i][2..];
            else if (args[i] == "-c" || args[i] == "--no-create") create = false;
            else if (args[i].StartsWith('-')) return Fail($"truncate: invalid option -- '{args[i].TrimStart('-')[..1]}'\nTry 'truncate --help' for more information.");
            else names.Add(args[i]);
        }
        if (size is null) return Fail("truncate: you must specify either '--size' or '--reference'\nTry 'truncate --help' for more information.");
        if (names.Count == 0) return Fail("truncate: missing file operand\nTry 'truncate --help' for more information.");
        if (!int.TryParse(size, out var bytes) || bytes < 0) return Fail($"truncate: Invalid number: '{size}'");
        foreach (var name in names)
        {
            var path = Full(name);
            if (!create && !machine.Files.ContainsKey(Follow(path))) continue;
            var (content, _) = Read(path, user);
            var kept = content is null ? "" : System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(content).Take(bytes).ToArray());
            // A file grown with truncate is padded with zero bytes; the simulator keeps it as it was.
            if (Write(path, kept, user) is { } why) return Fail($"truncate: cannot open '{name}' for writing: {why}");
        }
        return new Result("");
    }
}
