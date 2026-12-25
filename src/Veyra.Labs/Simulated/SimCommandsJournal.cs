using System.Globalization;
using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>journalctl over the lines the machine has logged.</summary>
public sealed partial class SimCommands
{
    private static readonly string[] Priorities = ["emerg", "alert", "crit", "err", "warning", "notice", "info", "debug"];

    /// <summary>The journal lines of one unit: what systemd said about it, and what its own program printed.</summary>
    private IEnumerable<string> UnitLines(string given)
    {
        var name = given.EndsWith(".service", StringComparison.Ordinal) || given.EndsWith(".timer", StringComparison.Ordinal) ? given : given + ".service";
        var label = name[..name.LastIndexOf('.')];
        bool By(string line, string source) => Source(line) == source || Source(line).StartsWith(source + "[", StringComparison.Ordinal);
        if (label == LabService.Unit)
            return machine.Journal.Where(l => MentionsUnit(l, label) || By(l, "python3") || By(l, "(python3)"));
        if (label == BackupJob.Name) return machine.Journal.Where(l => MentionsUnit(l, label));
        return machine.Journal.Where(l => MentionsUnit(l, name) || By(l, label)
            || (name == Collector.ExportUnit && By(l, "cp") && l.Contains(Collector.Folder, StringComparison.Ordinal))
            || (name == Sessions.Unit && By(l, "touch") && l.Contains(Sessions.Folder, StringComparison.Ordinal)));
    }

    // Whether the line names this unit itself: "inventory" is not named by "veyra-inventory".
    private static bool MentionsUnit(string line, string unit)
    {
        static bool Part(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
        for (var at = line.IndexOf(unit, StringComparison.Ordinal); at >= 0; at = line.IndexOf(unit, at + 1, StringComparison.Ordinal))
            if ((at == 0 || !Part(line[at - 1])) && (at + unit.Length == line.Length || !Part(line[at + unit.Length]))) return true;
        return false;
    }

    // A line reads "MMM dd HH:mm:ss HOST SOURCE: MESSAGE".
    private static string Source(string line) => line.Split(' ', 6, StringSplitOptions.None) is { Length: >= 5 } parts ? parts[4].TrimEnd(':') : "";

    private static string Message(string line) => line.Split(' ', 6, StringSplitOptions.None) is { Length: 6 } parts ? parts[5] : line;

    /// <summary>The level journald would file a line under. What a service itself prints is "info", errors too.</summary>
    private static int Priority(string line)
    {
        if (!Source(line).StartsWith("systemd", StringComparison.Ordinal)) return 6;
        var message = Message(line);
        return message.StartsWith("Failed to ", StringComparison.Ordinal) || message.Contains(": Failed to ", StringComparison.Ordinal) ? 3
            : message.Contains(": Failed with result", StringComparison.Ordinal) ? 4
            : message.Contains("Main process exited", StringComparison.Ordinal) ? 5 : 6;
    }

    /// <summary>The time --since and --until name, or null when it is not one of the forms understood here.</summary>
    private DateTime? When(string text)
    {
        var now = machine.Now;
        text = text.Trim();
        if (text == "now") return now;
        if (text == "today") return now.Date;
        if (text == "yesterday") return now.Date.AddDays(-1);
        if (text == "tomorrow") return now.Date.AddDays(1);
        var ago = Regex.Match(text, @"\A(?:-(\d+)\s*(\w+)|(\d+)\s*(\w+)\s+ago)\z");
        if (ago.Success)
        {
            if (!int.TryParse(ago.Groups[1].Value + ago.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 100_000) return null;
            return (ago.Groups[2].Value + ago.Groups[4].Value) switch
            {
                "s" or "sec" or "second" or "seconds" => now.AddSeconds(-n),
                "m" or "min" or "minute" or "minutes" => now.AddMinutes(-n),
                "h" or "hr" or "hour" or "hours" => now.AddHours(-n),
                "d" or "day" or "days" => now.AddDays(-n),
                _ => null,
            };
        }
        if (DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        return TimeSpan.TryParseExact(text, [@"h\:mm", @"h\:mm\:ss"], CultureInfo.InvariantCulture, out var time) ? now.Date + time : null;
    }

    private bool Between(string line, DateTime? since, DateTime? until)
    {
        if (line.Length < 15 || !DateTime.TryParseExact($"{machine.Now.Year} {line[..15]}", "yyyy MMM dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return true;
        // The journal keeps whole seconds, so a moment within the same second still counts.
        return (since is null || at >= since.Value.AddSeconds(-1)) && (until is null || at <= until.Value);
    }

    /// <summary>journalctl with -u, -n, -p, -b, -e, -x, -r, -k, -f, -o cat, --since, --until and --no-pager.</summary>
    private Result Journalctl(List<string> args, string user)
    {
        var units = new List<string>();
        int? count = null;
        var level = 7;
        bool reverse = false, plain = false, follow = false, kernel = false;
        DateTime? since = null, until = null;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            var equals = a.StartsWith("--", StringComparison.Ordinal) ? a.IndexOf('=') : -1;
            var option = equals < 0 ? a : a[..equals];
            string? Next() => equals >= 0 ? a[(equals + 1)..] : i + 1 < args.Count ? args[++i] : null;
            // -n may stand alone, and then means ten.
            int? Lines(string attached)
            {
                if (attached.Length > 0) return int.TryParse(attached, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
                return i + 1 < args.Count && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var next) && i++ >= 0 ? next : 10;
            }
            Result? Level(string? value)
            {
                if (value is null) return Fail("journalctl: option requires an argument -- 'p'");
                var named = Array.IndexOf(Priorities, value);
                if (named < 0 && (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out named) || named > 7))
                    return Fail($"Unknown log level {value}");
                level = named;
                return null;
            }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                if (option == "--unit") { if (Next() is not { } unit) return Fail($"journalctl: option '{option}' requires an argument"); units.Add(unit); }
                else if (option == "--lines") count = Lines(equals < 0 ? "" : a[(equals + 1)..]);
                else if (option == "--priority") { if (Level(Next()) is { } wrong) return wrong; }
                else if (option is "--since" or "--until")
                {
                    var value = Next();
                    if (value is null || When(value) is not { } moment) return Fail($"Failed to parse timestamp: {value}");
                    if (option == "--since") since = moment; else until = moment;
                }
                else if (option == "--reverse") reverse = true;
                else if (option == "--follow") follow = true;
                else if (option == "--dmesg") kernel = true;
                else if (option == "--output") plain = Next() == "cat";
                else if (option is not ("--no-pager" or "--boot" or "--pager-end" or "--catalog" or "--quiet" or "--full" or "--no-hostname" or "--system"))
                    return Fail($"journalctl: unrecognized option '{a}'");
            }
            else if (a.Length > 1 && a[0] == '-')
            {
                for (var j = 1; j < a.Length; j++)
                {
                    var letter = a[j];
                    var rest = a[(j + 1)..];
                    string? Value() => rest.Length > 0 ? rest : i + 1 < args.Count ? args[++i] : null;
                    if (letter is 'e' or 'x' or 'q' or 'l' or 'a') continue;
                    if (letter == 'b')
                    {
                        // Only this boot is kept, so -b changes nothing; an earlier one is not there.
                        var back = rest.Length > 0 ? rest : i + 1 < args.Count && Regex.IsMatch(args[i + 1], @"\A-?\d+\z") ? args[++i] : "0";
                        if (back is not ("0" or "-0")) return Fail("Data from the specified boot is not available: the simulated server keeps only this one.");
                        break;
                    }
                    if (letter == 'r') reverse = true;
                    else if (letter == 'f') follow = true;
                    else if (letter == 'k') kernel = true;
                    else if (letter == 'u') { if (Value() is not { } unit) return Fail("journalctl: option requires an argument -- 'u'"); units.Add(unit); break; }
                    else if (letter == 'n') { count = Lines(rest); break; }
                    else if (letter == 'p') { if (Level(Value()) is { } wrong) return wrong; break; }
                    else if (letter == 'o') { plain = Value() == "cat"; break; }
                    else return Fail($"journalctl: invalid option -- '{letter}'");
                }
            }
            else return Fail($"Failed to add match '{a}': Invalid argument");
        }

        // Filtering the journal itself keeps a line that was written twice, as two runs of a job write it.
        var wanted = units.SelectMany(UnitLines).ToHashSet(StringComparer.Ordinal);
        var lines = units.Count == 0 ? machine.Journal.AsEnumerable() : machine.Journal.Where(wanted.Contains);
        // The simulated kernel writes nothing to the journal; see dmesg.
        if (kernel) lines = [];
        lines = lines.Where(l => Priority(l) <= level && Between(l, since, until));
        if (follow && count is null) count = 10;
        if (count is { } last) lines = lines.TakeLast(last);
        if (reverse) lines = lines.Reverse();
        var text = Join(plain ? lines.Select(Message) : lines);
        var note = follow ? "journalctl: the simulated server does not follow the log; this is what is in it now.\n" : "";
        return new Result(text.Length == 0 ? "-- No entries --\n" : text, 0, note);
    }
}
