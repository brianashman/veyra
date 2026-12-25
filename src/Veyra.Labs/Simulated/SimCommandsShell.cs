using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>What the shell does around a command (variables, patterns, redirection), and a few everyday commands.</summary>
public sealed partial class SimCommands
{
    private static bool IsListOperator(Token token) => token is { Operator: true, Text: ";" or "&&" or "||" };

    private static bool IsRedirection(Token token) => token.Operator && (token.Text.Contains('>') || token.Text is "<" or "<<<");

    /// <summary>What bash would say about a badly formed line, or null when it is well formed.</summary>
    private static string? SyntaxError(List<Token> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!tokens[i].Operator) continue;
            if (tokens[i].Text == "&") return "background jobs are not supported on the simulated server";
            var next = i + 1 < tokens.Count ? tokens[i + 1] : (Token?)null;
            if (IsRedirection(tokens[i]))
            {
                // 2>&1 and its like name a stream, so no file follows them.
                if (tokens[i].Text.Contains(">&", StringComparison.Ordinal)) continue;
                if (next is null) return "syntax error near unexpected token `newline'";
                if (next.Value.Operator) return $"syntax error near unexpected token `{next.Value.Text}'";
                i++;
                continue;
            }
            if (tokens[i].Text == ";;") return "syntax error near unexpected token `;;'";
            var before = i > 0 ? tokens[i - 1] : (Token?)null;
            if (before is null || (before.Value.Operator && !IsRedirection(before.Value)))
                return $"syntax error near unexpected token `{tokens[i].Text}'";
            // An interactive bash would wait for the rest of the line; the simulated one cannot.
            if (next is null && tokens[i].Text != ";") return "syntax error: unexpected end of file";
        }
        return null;
    }

    private enum Sink { Out, Error, File }

    private sealed record Stream(Sink Sink, string Path = "", bool Append = false);

    /// <summary>One command of a pipeline, with its redirections applied from left to right.</summary>
    private Result Guarded(List<string> args, string stdin, string user)
    {
        try
        {
            return Execute(args, stdin, user);
        }
#pragma warning disable CA1031 // A fault in one command is that command's error; the rest of the line still runs.
        catch (Exception fault)
#pragma warning restore CA1031
        {
            var name = args.Count > 1 && args[0] == "sudo" ? args[1] : args.Count > 0 ? args[0] : "bash";
            return Fail(Explain(name, fault), 2);
        }
    }

    private Result Stage(List<Token> tokens, string stdin, string user, bool piped = false)
    {
        var args = new List<string>();
        var output = new Stream(Sink.Out);
        var error = new Stream(Sink.Error);
        var opened = new List<(string Path, bool Append)>();
        var assignments = new List<(string Name, string Value)>();
        // What a $( ) on this command complains of is shown with the command's own complaints.
        var earlier = _substitutionErrors.Length;
        var substituted = tokens.Any(t => RunsCommand(t.Text));
        _sumFailed = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!token.Operator)
            {
                if (args.Count == 0 && Assigned(token.Text) is { } variable)
                    assignments.Add((variable, string.Concat(Expand(token.Text[(variable.Length + 1)..].Replace(SubMark, QuotedSubMark), user))));
                else args.AddRange(Expand(token.Text, user));
                continue;
            }
            var op = token.Text;
            if (op is ">&1" or "2>&2") continue;
            if (op == ">&2") { output = error; continue; }
            if (op == "2>&1") { error = output; continue; }
            var names = Expand(tokens[++i].Text, user);
            if (names.Count != 1) return Fail($"bash: {Show(tokens[i].Text)}: ambiguous redirect");
            var name = names[0];
            if (op == "<<<") { stdin = name + "\n"; continue; }
            var path = Full(name);
            if (op == "<")
            {
                var (content, why) = path == "/dev/null" ? ("", null) : Read(path, user);
                if (why is not null) return Fail($"bash: {name}: {why}");
                stdin = content!;
                continue;
            }
            // The redirection belongs to the calling shell, so sudo does not elevate it, and it is opened before the command runs.
            if (CannotWrite(path, user) is { } refused) return Fail($"bash: {name}: {refused}");
            var append = op.EndsWith(">>", StringComparison.Ordinal);
            opened.Add((path, append));
            var target = new Stream(Sink.File, path, append);
            if (op.StartsWith('&')) output = error = target;
            else if (op.StartsWith('2')) error = target;
            else output = target;
        }
        // Every file named is made, or emptied unless it is appended to, before the command runs.
        foreach (var (path, append) in opened)
            if (path == "/dev/null") continue;
            else if (!append) Write(path, "", user);
            else if (!machine.Files.ContainsKey(Follow(path))) Write(path, "", user, append: true);

        // NAME=value on its own sets a variable; before a command it is only for that command, which none here reads.
        if (args.Count == 0)
            foreach (var (name, value) in assignments)
                if (value.Length <= 100_000) _variables[name] = value;
                else _substitutionErrors.Append("bash: the simulated server stops a value this long\n");

        _toTerminal = Interactive && !piped && output.Sink == Sink.Out;
        // As bash, a command whose sum could not be worked out is not run.
        var result = _sumFailed ? new Result("", 1) : Guarded(args, stdin, user);
        _toTerminal = false;
        if (args.Count == 0 && substituted) result = result with { Code = _status };
        var shown = new StringBuilder();
        var complaints = new StringBuilder();
        var files = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        void Send(Stream to, string text)
        {
            if (to.Sink == Sink.Out) shown.Append(text);
            else if (to.Sink == Sink.Error) complaints.Append(text);
            else
            {
                if (!files.TryGetValue(to.Path, out var file)) files[to.Path] = file = new StringBuilder();
                file.Append(text);
            }
        }
        if (_substitutions == 0 || _substitutionErrors.Length > earlier)
        {
            complaints.Append(_substitutionErrors.ToString(earlier, _substitutionErrors.Length - earlier));
            _substitutionErrors.Length = earlier;
        }
        Send(error, result.Error);
        Send(output, result.Output);
        var code = result.Code;
        foreach (var (path, text) in files)
        {
            if (text.Length == 0 || Write(path, text.ToString(), user, append: true) is not { } why) continue;
            complaints.Append($"bash: {path}: {why}\n");
            code = 1;
        }
        return new Result(shown.ToString(), code, complaints.ToString());
    }

    private string? CannotWrite(string path, string user)
    {
        if (path == "/dev/null") return null;
        path = Follow(path);
        if (machine.Files.TryGetValue(path, out var file))
            return file.IsDirectory ? "Is a directory" : !Reachable(path, user) || !machine.Allows(file, user, 2) ? "Permission denied" : null;
        if (!machine.Files.TryGetValue(Parent(path), out var dir)) return "No such file or directory";
        if (!dir.IsDirectory) return "Not a directory";
        return !Reachable(path, user) || !machine.Allows(dir, user, 2) ? "Permission denied" : null;
    }

    private static string HomeOf(string user) => user == "root" ? "/root" : $"/home/{user}";

    /// <summary>The environment of a login shell on the simulated server.</summary>
    private List<(string Name, string Value)> Environment(string user) =>
    [
        ("SHELL", "/bin/bash"), ("PWD", Cwd), ("LOGNAME", user), ("HOME", HomeOf(user)), ("LANG", "C.UTF-8"), ("TERM", "xterm-256color"), ("USER", user),
        ("PATH", "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"),
        .. _exported.Where(_variables.ContainsKey).Order(StringComparer.Ordinal).Select(n => (n, _variables[n])),
    ];

    private string Value(string name, string user) => name switch
    {
        "?" => _status.ToString(CultureInfo.InvariantCulture),
        "$" => "2001",
        "0" => "-bash",
        "#" => "0",
        "HOSTNAME" => machine.Name,
        "UID" => Id(user).ToString(CultureInfo.InvariantCulture),
        // As in bash, a variable nobody set is empty.
        _ => _variables.GetValueOrDefault(name) ?? Environment(user).FirstOrDefault(v => v.Name == name).Value ?? "",
    };

    /// <summary>The word as it was typed, for messages.</summary>
    private static string Show(string word) =>
        Regex.Replace(word, $"{VarMark}([^{VarEnd}]*){VarEnd}", "$$$1").Replace(StarMark, '*').Replace(AnyMark, '?').Replace(SetMark, '[').Replace(HomeMark, '~');

    /// <summary>Fills in the variables and ~ of a word, then matches any unquoted * or ? against the files.</summary>
    /// <summary>Whether a word names files by pattern: an unquoted *, ? or a closed [set].</summary>
    private static bool IsPattern(string word)
    {
        if (word.Contains(StarMark) || word.Contains(AnyMark)) return true;
        var open = word.IndexOf(SetMark);
        return open >= 0 && open + 2 < word.Length && word.IndexOf(']', open + 2) >= 0;
    }

    private static Regex Pattern(string part)
    {
        var expression = new StringBuilder(@"\A");
        for (var i = 0; i < part.Length; i++)
        {
            var c = part[i];
            var close = c == SetMark && i + 2 < part.Length ? part.IndexOf(']', i + 2) : -1;
            if (close > 0)
            {
                var set = part[(i + 1)..close].Replace(SetMark, '[');
                var negated = set[0] is '!' or '^';
                expression.Append(negated ? "[^" : "[").Append(set[(negated ? 1 : 0)..].Replace(@"\", @"\\").Replace("[", @"\[")).Append(']');
                i = close;
            }
            else expression.Append(c == StarMark ? ".*" : c == AnyMark ? "." : Regex.Escape(c == SetMark ? "[" : c.ToString()));
        }
        return new(expression.Append(@"\z").ToString(), RegexOptions.Singleline, TimeSpan.FromMilliseconds(100));
    }

    private List<string> Expand(string word, string user)
    {
        if (word.Contains(SubMark) || word.Contains(QuotedSubMark))
        {
            var filled = Substitute(word, user, split: true);
            return [.. filled.Split(FieldBreak, StringSplitOptions.RemoveEmptyEntries).SelectMany(part => Expand(part, user))];
        }

        word = Regex.Replace(word, $"{VarMark}([^{VarEnd}]*){VarEnd}", m => Value(m.Groups[1].Value, user))
            .Replace(HomeMark.ToString(), HomeOf(user));
        if (!IsPattern(word)) return [word.Replace(SetMark, '[')];
        var found = new List<string> { word.StartsWith('/') ? "/" : "" };
        foreach (var part in word.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = new List<string>();
            foreach (var prefix in found)
            {
                var joined = prefix.Length == 0 || prefix.EndsWith('/') ? prefix : prefix + "/";
                if (!IsPattern(part)) { next.Add(joined + part.Replace(SetMark, '[')); continue; }
                var folder = Follow(Full(prefix.Length == 0 ? "." : prefix));
                // A folder the shell may not read matches nothing.
                if (!machine.Files.TryGetValue(folder, out var dir) || !dir.IsDirectory || !machine.Allows(dir, user, 4) || !Reachable(folder, user)) continue;
                var pattern = Pattern(part);
                // Hidden names only match a pattern that starts with a dot.
                next.AddRange(Children(folder).Select(p => p[(p.LastIndexOf('/') + 1)..])
                    .Where(n => (part.StartsWith('.') || !n.StartsWith('.')) && pattern.IsMatch(n)).Select(n => joined + n));
            }
            found = next;
        }
        found = word.EndsWith('/')
            ? found.Where(f => machine.Files.TryGetValue(Follow(Full(f)), out var d) && d.IsDirectory).Select(f => f + "/").ToList()
            : found.Where(f => machine.Files.ContainsKey(Full(f))).ToList();
        // With no match, bash hands the pattern on as it was typed.
        return found.Count == 0 ? [word.Replace(StarMark, '*').Replace(AnyMark, '?').Replace(SetMark, '[')] : found;
    }

    // ---- errors ------------------------------------------------------------------------------

    private static Result Missing(string command, string what, int code = 1) => Fail($"{command}: {what}\nTry '{command} --help' for more information.", code);

    /// <summary>The options GNU coreutils would refuse, for the commands that read their options loosely here.</summary>
    private static Result? UnknownOptions(string command, List<string> flags)
    {
        var known = command switch
        {
            "ls" => "1aAbBcCdDfFgGhHiIklLmnNopqQrRsStTuUvwxXZ",
            "cat" => "AbeEnstTuv",
            "rm" => "dfiIrRv",
            "cp" => "abdfHilLnpPrRstTuvxZ",
            "mv" => "bfinStTuvZ",
            "ln" => "bdfFinLPrsStTv",
            "mkdir" => "mpvZ",
            "touch" => "acdfhmrt",
            "rmdir" => "pv",
            _ => null,
        };
        if (known is null) return null;
        foreach (var flag in flags)
        {
            if (flag.StartsWith("--", StringComparison.Ordinal)) continue;
            // mkdir -m takes a value, which may be written against it.
            foreach (var letter in command == "mkdir" && flag.StartsWith("-m", StringComparison.Ordinal) ? "m" : flag[1..])
                if (!known.Contains(letter)) return Missing(command, $"invalid option -- '{letter}'", command == "ls" ? 2 : 1);
        }
        return null;
    }

    // ---- links -------------------------------------------------------------------------------

    /// <summary>Where a path ends up once its symbolic links are followed. A link to nothing leads to a missing path.</summary>
    public string Follow(string path)
    {
        for (var hops = 0; hops < 40 && machine.Files.TryGetValue(path, out var file) && file.Link is { } target; hops++)
            path = Full(target.StartsWith('/') ? target : Parent(path).TrimEnd('/') + "/" + target);
        return path;
    }

    private static string LastPart(string path) => path.TrimEnd('/')[(path.TrimEnd('/').LastIndexOf('/') + 1)..];

    private Result MakeLink(List<string> args, string user)
    {
        var symbolic = false;
        var force = false;
        var operands = new List<string>();
        foreach (var a in args)
        {
            if (a is "--symbolic") symbolic = true;
            else if (a is "--force") force = true;
            else if (a.Length > 1 && a[0] == '-')
            {
                symbolic |= a.Contains('s');
                force |= a.Contains('f');
            }
            else operands.Add(a);
        }
        if (operands.Count == 0) return Missing("ln", "missing file operand");
        if (operands.Count > 2) return Fail("ln: the simulated server makes one link at a time: ln [-s] TARGET LINK_NAME");
        var target = operands[0];
        var name = operands.Count == 2 ? operands[1] : LastPart(target);
        var path = Full(name);
        if (machine.Files.TryGetValue(Follow(path), out var into) && into.IsDirectory)
        {
            path = Follow(path).TrimEnd('/') + "/" + LastPart(target);
            name = (operands.Count == 2 ? name.TrimEnd('/') + "/" : "") + LastPart(target);
        }
        var kind = symbolic ? "symbolic link" : "hard link";
        if (!symbolic)
        {
            if (!machine.Files.TryGetValue(Follow(Full(target)), out var source)) return Fail($"ln: failed to access '{target}': No such file or directory");
            if (source.IsDirectory) return Fail($"ln: {target}: hard link not allowed for directory");
        }
        if (machine.Files.TryGetValue(path, out var there))
        {
            if (!force) return Fail($"ln: failed to create {kind} '{name}': File exists");
            if (there.IsDirectory) return Fail($"ln: cannot overwrite directory '{name}'");
        }
        if (!machine.Files.TryGetValue(Parent(path), out var dir) || !dir.IsDirectory) return Fail($"ln: failed to create {kind} '{name}': No such file or directory");
        if (!Reachable(path, user) || !machine.Allows(dir, user, 2)) return Fail($"ln: failed to create {kind} '{name}': Permission denied");
        if (!symbolic && Mount(Follow(Full(target))) != Mount(path)) return Fail($"ln: failed to create hard link '{name}' => '{target}': Invalid cross-device link");
        // A hard link is the same file under a second name, so a change through one shows through the other.
        machine.Files[path] = symbolic
            ? new SimFile { Link = target, Owner = user, Group = user, Mode = SimMachine.Octal("777"), Modified = machine.Now }
            : machine.Files[Follow(Full(target))];
        return new Result("");
    }

    private Result ReadLink(List<string> args)
    {
        var canonical = args.Any(a => a is "-f" or "-e" or "-m" or "--canonicalize");
        var names = args.Where(a => !a.StartsWith('-')).ToList();
        if (names.Count == 0) return Missing("readlink", "missing operand");
        var output = new StringBuilder();
        var code = 0;
        foreach (var name in names)
        {
            var path = Full(name);
            // -f needs every folder on the way to exist, -e the name too, -m nothing.
            var target = Follow(path);
            if (canonical && (args.Contains("-m") || (args.Contains("-e") ? machine.Files.ContainsKey(target)
                : machine.Files.TryGetValue(Parent(target), out var above) && above.IsDirectory))) output.Append(target).Append('\n');
            else if (canonical) code = 1;
            else if (machine.Files.TryGetValue(path, out var file) && file.Link is { } link) output.Append(link).Append('\n');
            else code = 1;
        }
        return new Result(output.ToString(), code);
    }

    // ---- listing -----------------------------------------------------------------------------

    /// <summary>A file's length. The leftover dump filled what was left of its 2 MiB disk, though the simulator holds only a few letters of it.</summary>
    private long Bytes(SimFile file) =>
        file.Link is { } link ? Encoding.UTF8.GetByteCount(link) : file.IsDirectory ? 4096
        : machine.Files.TryGetValue(BackupJob.Leftover, out var dump) && ReferenceEquals(dump, file) ? 2 * 1024 * 1024 - 4096
        : Encoding.UTF8.GetByteCount(file.Content);

    private static string Human(long bytes) =>
        bytes < 1024 ? bytes.ToString(CultureInfo.InvariantCulture)
        : bytes < 10 * 1024 ? (Math.Ceiling(bytes / 102.4) / 10).ToString("0.0", CultureInfo.InvariantCulture) + "K"
        : bytes < 1024 * 1024 ? Math.Ceiling(bytes / 1024.0).ToString(CultureInfo.InvariantCulture) + "K"
        : (Math.Ceiling(bytes / 104857.6) / 10).ToString("0.0", CultureInfo.InvariantCulture) + "M";

    /// <summary>A time as ls -l shows it: the hour within the last half year, the year otherwise.</summary>
    private string Stamp(DateTime at) => at > machine.Now.AddDays(-182) && at <= machine.Now.AddMinutes(1)
        ? at.ToString("MMM", CultureInfo.InvariantCulture) + $" {at.Day,2} " + at.ToString("HH:mm", CultureInfo.InvariantCulture)
        : at.ToString("MMM", CultureInfo.InvariantCulture) + $" {at.Day,2}  " + at.ToString("yyyy", CultureInfo.InvariantCulture);

    /// <summary>Names in columns, filled downwards, as ls lays them out for a terminal of the given width.</summary>
    private static string Columns(List<string> names, int width)
    {
        for (var columns = names.Count; columns > 1; columns--)
        {
            var rows = (names.Count + columns - 1) / columns;
            if ((names.Count + rows - 1) / rows != columns) continue;
            var widths = Enumerable.Range(0, columns).Select(c => names.Skip(c * rows).Take(rows).Max(n => n.Length) + 2).ToList();
            if (widths.Sum() - 2 > width) continue;
            var text = new StringBuilder();
            for (var r = 0; r < rows; r++)
            {
                var line = new StringBuilder();
                for (var c = 0; c < columns && c * rows + r < names.Count; c++)
                {
                    var name = names[c * rows + r];
                    line.Append(c + 1 < columns && (c + 1) * rows + r < names.Count ? name.PadRight(widths[c]) : name);
                }
                text.Append(line).Append('\n');
            }
            return text.ToString();
        }
        return Join(names);
    }

    private int LinkCount(string path, SimFile file) => file.IsDirectory
        ? 2 + Children(path).Count(c => machine.Files[c] is { IsDirectory: true, Link: null })
        : machine.Files.Values.Count(f => ReferenceEquals(f, file));

    /// <summary>ls of any number of names: the files first, then each folder under its own heading, as GNU ls does.</summary>
    private Result ListAll(List<string> operands, List<string> flags, string user)
    {
        bool Has(char c) => flags.Any(f => !f.StartsWith("--", StringComparison.Ordinal) && f.Contains(c))
            || (c == 'a' && flags.Contains("--all")) || (c == 'A' && flags.Contains("--almost-all"))
            || (c == 'd' && flags.Contains("--directory")) || (c == 'h' && flags.Contains("--human-readable"));
        var self = Has('d');
        var recurse = Has('R') || flags.Contains("--recursive");
        var names = operands.Count == 0 ? ["."] : operands;
        var errors = new StringBuilder();
        var code = 0;
        var files = new List<(string Name, string Path)>();
        var folders = new List<(string Name, string Path)>();
        foreach (var name in names)
        {
            var path = Full(name);
            if (name.Length == 0 || !machine.Files.ContainsKey(path) || !Reachable(path, user))
            {
                errors.Append($"ls: cannot access '{name}': {(name.Length > 0 && machine.Files.ContainsKey(path) ? "Permission denied" : "No such file or directory")}\n");
                code = 2;
                continue;
            }
            // A link to a folder is listed as the folder, unless -l asks about the link itself.
            var followed = Follow(path);
            if (!self && machine.Files.TryGetValue(followed, out var real) && real.IsDirectory && (machine.Files[path].Link is null || !Has('l')))
                folders.Add((name, followed));
            else files.Add((name, path));
        }
        var text = new StringBuilder();
        if (files.Count > 0) text.Append(Describe(Ordered(files, Has), Has, total: false));
        var waiting = new Stack<(string Name, string Path)>(Ordered(folders, Has).AsEnumerable().Reverse());
        while (waiting.TryPop(out var folder))
        {
            var (name, path) = folder;
            if (!machine.Allows(machine.Files[path], user, 4))
            {
                errors.Append($"ls: cannot open directory '{name}': Permission denied\n");
                code = 2;
                continue;
            }
            if (text.Length > 0) text.Append('\n');
            if (names.Count > 1 || recurse) text.Append(name).Append(":\n");
            var entries = Children(path).Select(c => (Name: c[(c.LastIndexOf('/') + 1)..], Path: c)).ToList();
            if (Has('a')) entries.InsertRange(0, [(".", path), ("..", Parent(path))]);
            else if (!Has('A')) entries.RemoveAll(e => e.Name.StartsWith('.'));
            entries = Ordered(entries, Has);
            text.Append(Describe(entries, Has, total: true));
            if (!recurse) continue;
            // Depth first, in the order just listed; links are not followed.
            foreach (var (child, at) in Enumerable.Reverse(entries))
                if (child is not ("." or "..") && machine.Files[at] is { IsDirectory: true, Link: null })
                    waiting.Push((name.TrimEnd('/') + "/" + child, at));
        }
        return new Result(text.ToString(), code, errors.ToString());
    }

    /// <summary>The order ls -t, -S and -r ask for; names are already in order.</summary>
    private List<(string Name, string Path)> Ordered(List<(string Name, string Path)> entries, Func<char, bool> has)
    {
        var sorted = has('S') ? entries.OrderByDescending(e => Bytes(machine.Files[e.Path]) is var size && machine.Files[e.Path].IsDirectory ? 4096 : size).ThenBy(e => e.Name, StringComparer.Ordinal).ToList()
            : has('t') ? entries.OrderByDescending(e => machine.Files[e.Path].Modified).ThenBy(e => e.Name, StringComparer.Ordinal).ToList()
            : entries.ToList();
        if (has('r')) sorted.Reverse();
        return sorted;
    }

    private string Describe(List<(string Name, string Path)> entries, Func<char, bool> has, bool total)
    {
        // On a terminal ls fills columns down an 80-character screen; into a pipe or a file it writes one name a line.
        // -F marks what each name is: a folder, a link or a program.
        string Marked((string Name, string Path) e) => !has('F') ? e.Name : e.Name + (machine.Files[e.Path] is { Link: not null } ? "@"
            : machine.Files[e.Path].IsDirectory ? "/" : (machine.Files[e.Path].Mode & 0b001_001_001) != 0 ? "*" : "");
        if (!has('l')) return entries.Count == 0 ? "" : has('1') || !_toTerminal ? Join(entries.Select(Marked)) : Columns(entries.Select(Marked).ToList(), 80);
        var text = new StringBuilder();
        var rows = entries.Select(e => (e.Name, e.Path, File: machine.Files[e.Path])).ToList();
        if (total)
            text.Append($"total {rows.Sum(r => r.File.Link is not null ? 0 : r.File.IsDirectory ? 4 : (Bytes(r.File) + 4095) / 4096 * 4)}\n");
        var sizes = rows.Select(r => has('h') ? Human(Bytes(r.File)) : Bytes(r.File).ToString(CultureInfo.InvariantCulture)).ToList();
        var width = sizes.Select(s => s.Length).DefaultIfEmpty(1).Max();
        var owners = rows.Select(r => r.File.Owner.Length).DefaultIfEmpty(1).Max();
        var groups = rows.Select(r => r.File.Group.Length).DefaultIfEmpty(1).Max();
        foreach (var ((name, path, file), size) in rows.Zip(sizes))
        {
            var shown = path == SimMachine.CollectorOutput ? $"{name} -> {Collector.Log} (deleted)" : file.Link is { } link ? $"{name} -> {link}" : name;
            text.Append($"{Symbolic(file)} {LinkCount(path, file)} {file.Owner.PadRight(owners)} {file.Group.PadRight(groups)} {size.PadLeft(width)} {Stamp(file.Modified)} {shown}\n");
        }
        return text.ToString();
    }

    // ---- moving and naming -------------------------------------------------------------------

    private Result StatAll(List<string> args, string user)
    {
        var at = args.IndexOf("-c");
        var options = at >= 0 && at + 1 < args.Count ? args.GetRange(at, 2) : [];
        var names = args.Where((_, i) => options.Count == 0 || (i != at && i != at + 1)).ToList();
        if (names.Count == 0) return Missing("stat", "missing operand");
        var results = names.Select(n => Stat([.. options, n], user)).ToList();
        return new Result(string.Concat(results.Select(r => r.Output)), results.Max(r => r.Code), string.Concat(results.Select(r => r.Error)));
    }

    /// <summary>Whether cp or mv may write over what is there: always, never (-n), or only on a yes (-i).</summary>
    private enum Replace { Yes, No, Ask }

    private sealed record Replacing(Replace Rule, bool Answered);

    // The last of -f, -i and -n counts.
    private static Replacing MayReplace(List<string> flags, string stdin)
    {
        var rule = Replace.Yes;
        foreach (var flag in flags)
            if (flag == "--no-clobber") rule = Replace.No;
            else if (flag == "--interactive") rule = Replace.Ask;
            else if (flag == "--force") rule = Replace.Yes;
            else if (!flag.StartsWith("--", StringComparison.Ordinal))
                foreach (var letter in flag[1..])
                    rule = letter switch { 'n' => Replace.No, 'i' => Replace.Ask, 'f' => Replace.Yes, _ => rule };
        return new(rule, stdin.TrimStart().StartsWith('y') || stdin.TrimStart().StartsWith('Y'));
    }

    /// <summary>Operands that -n or -i left alone in this command, so -v does not claim them.</summary>
    private readonly HashSet<string> _spared = new(StringComparer.Ordinal);

    /// <summary>True when what is at the target is to be kept. The error says so where real tools would have asked.</summary>
    private bool Keeps(Replacing how, string command, string name, string shown, out string? why)
    {
        why = null;
        if (how.Rule == Replace.Yes || (how.Rule == Replace.Ask && how.Answered)) return false;
        _spared.Add(name);
        // Nothing here can wait for an answer, so -i without one keeps the file.
        if (how.Rule == Replace.Ask) why = $"{command}: overwrite '{shown}'? Not answered, so it was kept.";
        return true;
    }

    private Result Move(List<string> operands, string user, Replacing how)
    {
        if (operands.Count == 0) return Missing("mv", "missing file operand");
        if (operands.Count == 1) return Missing("mv", $"missing destination file operand after '{operands[0]}'");
        var destination = operands[^1];
        var into = machine.Files.TryGetValue(Follow(Full(destination)), out var last) && last.IsDirectory;
        if (operands.Count > 2 && !into)
            return Fail($"mv: target '{destination}': {(machine.Files.ContainsKey(Full(destination)) ? "Not a directory" : "No such file or directory")}");
        var errors = new StringBuilder();
        foreach (var name in operands.Take(operands.Count - 1))
        {
            var from = Full(name);
            var to = into ? Follow(Full(destination)).TrimEnd('/') + "/" + LastPart(from) : Full(destination);
            var shown = into ? destination.TrimEnd('/') + "/" + LastPart(from) : destination;
            if (MoveOne(name, from, shown, to, user, how) is { } why) errors.Append(why + "\n");
        }
        return new Result("", errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    private string? MoveOne(string name, string from, string destination, string to, string user, Replacing how)
    {
        if (!machine.Files.TryGetValue(from, out var file)) return $"mv: cannot stat '{name}': No such file or directory";
        if (from == to || (machine.Files.TryGetValue(to, out var same) && ReferenceEquals(same, file))) return $"mv: '{name}' and '{destination}' are the same file";
        if (from == "/" || to.StartsWith(from + "/", StringComparison.Ordinal)) return $"mv: cannot move '{name}' to a subdirectory of itself, '{destination}'";
        if (!machine.Files.TryGetValue(Parent(to), out var above)) return $"mv: cannot move '{name}' to '{destination}': No such file or directory";
        if (!above.IsDirectory) return $"mv: cannot stat '{destination}': Not a directory";
        if (!Reachable(from, user) || !Reachable(to, user) || !machine.Allows(machine.Files[Parent(from)], user, 2) || !machine.Allows(above, user, 2))
            return $"mv: cannot move '{name}' to '{destination}': Permission denied";
        if (machine.Files.TryGetValue(to, out var there))
        {
            if (there.IsDirectory && !file.IsDirectory) return $"mv: cannot overwrite directory '{destination}' with non-directory";
            if (!there.IsDirectory && file.IsDirectory) return $"mv: cannot overwrite non-directory '{destination}' with directory '{name}'";
            if (there.IsDirectory && Children(to).Any()) return $"mv: cannot move '{name}' to '{destination}': Directory not empty";
            if (Keeps(how, "mv", name, destination, out var kept)) return kept;
        }
        // Across filesystems mv copies, so a full one refuses the move.
        if (Mount(from) != Mount(to) && machine.NoRoom(to, true)) return $"mv: error writing '{destination}': No space left on device";
        // A folder takes what is in it along.
        foreach (var path in machine.Files.Keys.Where(k => k == from || k.StartsWith(from + "/", StringComparison.Ordinal)).ToList())
        {
            var moved = machine.Files[path];
            machine.Files.Remove(path);
            machine.Files[to + path[from.Length..]] = moved;
        }
        return null;
    }

    /// <summary>The folder a path's filesystem is mounted on.</summary>
    private string Mount(string path) => new[]
        {
            machine.Files.ContainsKey(Collector.Script) ? Collector.Folder : null,
            machine.Files.ContainsKey(Sessions.Script) ? Sessions.Folder : null,
            HasSmallDisk ? BackupJob.Destination : null,
        }
        .OfType<string>()
        .FirstOrDefault(m => path == m || path.StartsWith(m + "/", StringComparison.Ordinal)) ?? "/";

    private Result RemoveFolder(List<string> args, string user)
    {
        var parents = args.Remove("-p") | args.Remove("--parents");
        if (args.Count == 0) return Missing("rmdir", "missing operand");
        var errors = new StringBuilder();
        foreach (var name in args)
        {
            var shown = name;
            for (var at = Full(name); ;)
            {
                string? why = !machine.Files.TryGetValue(at, out var dir) ? "No such file or directory"
                    : !dir.IsDirectory || dir.Link is not null ? "Not a directory"
                    : Children(at).Any() ? "Directory not empty"
                    : !Reachable(at, user) || !machine.Allows(machine.Files[Parent(at)], user, 2) ? "Permission denied"
                    : at == "/" || Mount(at) == at ? "Device or resource busy" : null;
                if (why is not null) { errors.Append($"rmdir: failed to remove '{shown}': {why}\n"); break; }
                machine.Files.Remove(at);
                // -p removes each folder named in the path, as far as the path goes.
                if (!parents || !shown.TrimEnd('/').Contains('/')) break;
                shown = shown.TrimEnd('/')[..shown.TrimEnd('/').LastIndexOf('/')];
                if (shown.Length == 0) break;
                at = Full(shown);
            }
        }
        return new Result("", errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    private Result Page(string command, List<string> operands, string user)
    {
        var result = ReadAll(operands, user, command);
        // less names the file without saying which program it is.
        return command == "less" ? result with { Error = result.Error.Replace("less: ", "", StringComparison.Ordinal) } : result;
    }

    private Result FileKind(List<string> operands, string user)
    {
        if (operands.Count == 0) return Fail("Usage: file [-bcCdEhikLlNnprsSvzZ0] [--apple] [--extension] [--mime-encoding]\n"
            + "            [--mime-type] [-e <testname>] [-F <separator>]  [-f <namefile>]\n"
            + "            [-m <magicfiles>] [-P <parameter=value>] [--exclude-quiet]\n            <file> ...\n"
            + "       file -C [-m <magicfiles>]\n       file [--help]");
        var width = operands.Max(o => o.Length) + 2;
        var output = new StringBuilder();
        foreach (var name in operands)
        {
            var path = Full(name);
            string kind;
            if (machine.Files.TryGetValue(path, out var link) && link.Link is { } target)
                kind = machine.Files.ContainsKey(Follow(path)) ? $"symbolic link to {target}" : $"broken symbolic link to {target}";
            else if (!machine.Files.TryGetValue(path, out var file) || !Reachable(path, user))
                kind = $"cannot open `{name}' ({(file is null ? "No such file or directory" : "Permission denied")})";
            else if (file.IsDirectory) kind = "directory";
            else if (!machine.Allows(file, user, 4)) kind = "regular file, no read permission";
            else if (file.Content.Length == 0) kind = "empty";
            else if (file.Content.StartsWith("#!", StringComparison.Ordinal))
            {
                var first = file.Content.Split('\n')[0];
                var language = first.Contains("python") ? "Python script" : first.Contains("bash") ? "Bourne-Again shell script" : "POSIX shell script";
                kind = $"{language}, ASCII text executable";
            }
            else kind = file.Content.All(char.IsAscii) ? "ASCII text" : "Unicode text, UTF-8 text";
            output.Append((name + ":").PadRight(width)).Append(kind).Append('\n');
        }
        return new Result(output.ToString());
    }

    private static Result BaseName(List<string> args)
    {
        string? suffix = null;
        var many = false;
        var operands = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "-a" or "--multiple") many = true;
            else if (args[i] == "-s" && i + 1 < args.Count) (suffix, many) = (args[++i], true);
            else if (args[i].StartsWith("--suffix=", StringComparison.Ordinal)) (suffix, many) = (args[i][9..], true);
            else operands.Add(args[i]);
        }
        if (operands.Count == 0) return Missing("basename", "missing operand");
        if (!many && operands.Count > 2) return Missing("basename", $"extra operand ‘{operands[2]}’");
        if (!many && operands.Count == 2) (suffix, operands) = (operands[1], [operands[0]]);
        return new Result(Join(operands.Select(o =>
        {
            var path = o.TrimEnd('/');
            var name = path.Length == 0 ? (o.Length == 0 ? "" : "/") : path[(path.LastIndexOf('/') + 1)..];
            return suffix is { Length: > 0 } && name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;
        })));
    }

    private static Result DirName(List<string> operands)
    {
        if (operands.Count == 0) return Missing("dirname", "missing operand");
        return new Result(Join(operands.Select(o =>
        {
            var path = o.TrimEnd('/');
            if (path.Length == 0) return o.StartsWith('/') ? "/" : ".";
            var slash = path.LastIndexOf('/');
            return slash < 0 ? "." : path[..slash].TrimEnd('/') is { Length: > 0 } parent ? parent : "/";
        })));
    }

    private static readonly string[] ShellBuiltins = ["cd", "command", "echo", "exit", "export", "false", "help", "history", "kill", "printf", "pwd", "test", "true", "type", "unset"];

    /// <summary>The permission bits "u+s", "o+w" or "go=r" name, or null when it is not written that way.</summary>
    private static int? SymbolicBits(string mode)
    {
        var total = 0;
        foreach (var clause in mode.Split(','))
        {
            var match = SymbolicMode().Match(clause);
            if (!match.Success || match.Groups[2].Value == "-") return null;
            var who = match.Groups[1].Value is "" or "a" ? "ugo" : match.Groups[1].Value;
            foreach (var what in match.Groups[3].Value)
                foreach (var whose in who)
                    total |= (what, whose) switch
                    {
                        ('s', 'u') => 0x800, ('s', 'g') => 0x400, ('t', _) => 0x200, ('s', _) => 0,
                        _ => (what == 'r' ? 4 : what == 'w' ? 2 : what == 'x' ? 1 : 0) << (whose == 'u' ? 6 : whose == 'g' ? 3 : 0),
                    };
        }
        return total;
    }

    /// <summary>"command -v": where each name is, and nothing for one that is not there.</summary>
    private Result CommandV(List<string> names, string user, bool wordy)
    {
        var output = new StringBuilder();
        var found = false;
        foreach (var name in names)
        {
            var at = ShellBuiltins.Contains(name) ? name : Program(name, user);
            if (at is null) continue;
            found = true;
            output.Append(!wordy ? at : at == name ? $"{name} is a shell builtin" : $"{name} is {at}").Append('\n');
        }
        return new Result(output.ToString(), found ? 0 : 1);
    }

    /// <summary>With -v, rm, mkdir, cp and mv say what they did.</summary>
    private Result Told(string command, List<string> flags, List<string> operands, Func<Result> act)
    {
        var verbose = flags.Any(f => f == "--verbose" || (!f.StartsWith("--", StringComparison.Ordinal) && f.Contains('v')));
        if (!verbose) return act();
        // What is there now is what a folder removal or creation is told against.
        _spared.Clear();
        var before = machine.Files.ToDictionary(f => f.Key, f => f.Value.IsDirectory, StringComparer.Ordinal);
        var targets = operands.Count > 1 ? operands[^1] : "";
        var into = targets.Length > 0 && machine.Files.TryGetValue(Full(targets), out var there) && there.IsDirectory;
        var result = act();
        var lines = new StringBuilder();
        string Named(string path, string given) => given.StartsWith('/') ? path : given.TrimEnd('/') + path[Full(given).Length..];
        if (command is "rm")
            foreach (var given in operands)
                foreach (var path in before.Keys.Where(p => p == Full(given) || p.StartsWith(Full(given) + "/", StringComparison.Ordinal))
                    .Where(p => !machine.Files.ContainsKey(p)).OrderDescending(StringComparer.Ordinal))
                    lines.Append(before[path] ? "removed directory " : "removed ").Append('\'').Append(Named(path, given)).Append("'\n");
        else if (command is "mkdir")
            foreach (var path in machine.Files.Keys.Where(p => !before.ContainsKey(p)).Order(StringComparer.Ordinal))
                lines.Append("mkdir: created directory '").Append(operands.Select(o => (Given: o, Full: Full(o))).Where(o => o.Full == path || o.Full.StartsWith(path + "/", StringComparison.Ordinal))
                    .Select(o => o.Given[..Math.Max(0, o.Given.Length - (o.Full.Length - path.Length))]).FirstOrDefault() ?? path).Append("'\n");
        else if (result.Code == 0)
            foreach (var source in operands.SkipLast(1).Where(o => !_spared.Contains(o)))
                lines.Append(command == "mv" ? "renamed '" : "'").Append(source).Append("' -> '")
                    .Append(into ? targets.TrimEnd('/') + "/" + LastPart(source) : targets).Append("'\n");
        return result with { Output = lines + result.Output };
    }

    private Result TypeOf(List<string> args, string user)
    {
        var terse = args.Remove("-t");
        var output = new StringBuilder();
        var errors = new StringBuilder();
        foreach (var name in args)
        {
            if (ShellBuiltins.Contains(name)) output.Append(terse ? "builtin\n" : $"{name} is a shell builtin\n");
            else if (Program(name, user) is { } path) output.Append(terse ? "file\n" : $"{name} is {path}\n");
            else if (!terse) errors.Append($"bash: type: {name}: not found\n");
        }
        var missing = args.Count(a => !ShellBuiltins.Contains(a) && Program(a, user) is null);
        return new Result(output.ToString(), args.Count > 0 && missing == 0 ? 0 : 1, errors.ToString());
    }

    // ---- echo and printf ---------------------------------------------------------------------

    private static Result Echo(List<string> args)
    {
        bool newline = true, escapes = false;
        var start = 0;
        // Only leading words made of n, e and E are options; anything else is printed.
        for (; start < args.Count && args[start].Length > 1 && args[start][0] == '-' && args[start][1..].All(c => c is 'n' or 'e' or 'E'); start++)
            foreach (var c in args[start][1..])
                if (c == 'n') newline = false;
                else escapes = c == 'e';
        var text = string.Join(' ', args.Skip(start));
        if (escapes)
        {
            var stop = text.IndexOf("\\c", StringComparison.Ordinal);
            if (stop >= 0) { text = text[..stop]; newline = false; }
            text = Unescape(text);
        }
        return new Result(text + (newline ? "\n" : ""));
    }

    private static string Unescape(string text)
    {
        var result = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 >= text.Length) { result.Append(text[i]); continue; }
            var c = text[++i];
            if (c == 'x' && i + 1 < text.Length && char.IsAsciiHexDigit(text[i + 1]))
            {
                var digits = i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 2]) ? 2 : 1;
                result.Append((char)Convert.ToInt32(text.Substring(i + 1, digits), 16));
                i += digits;
                continue;
            }
            result.Append(c switch { 'n' => "\n", 't' => "\t", 'r' => "\r", '\\' => "\\", 'a' => "\a", 'e' => "\x1b", '0' => "", _ => "\\" + c });
        }
        return result.ToString();
    }

    private static Result Printf(List<string> args)
    {
        if (args.Count == 0) return Fail("printf: usage: printf [-v var] format [arguments]", 2);
        var format = args[0];
        var values = args.Skip(1).ToList();
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var used = 0;
        // The format is used again until every argument has been printed.
        do
        {
            var took = 0;
            for (var i = 0; i < format.Length; i++)
            {
                if (format[i] == '\\' && i + 1 < format.Length)
                {
                    output.Append(Unescape(format.Substring(i, 2)));
                    i++;
                    continue;
                }
                if (format[i] != '%') { output.Append(format[i]); continue; }
                var spec = Regex.Match(format[(i + 1)..], @"\A([-0 +]*)(\d*)(\.\d*)?([sdibcxXo%])");
                if (!spec.Success) { output.Append('%'); continue; }
                i += spec.Length;
                var conversion = spec.Groups[4].Value[0];
                if (conversion == '%') { output.Append('%'); continue; }
                var value = used < values.Count ? values[used] : null;
                if (value is not null) { used++; took++; }
                string text;
                if (conversion is 'd' or 'i' or 'x' or 'X' or 'o')
                {
                    if (!long.TryParse(value ?? "0", NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                    {
                        errors.Append($"bash: printf: {value}: invalid number\n");
                        number = 0;
                    }
                    text = conversion switch
                    {
                        'x' => number.ToString("x", CultureInfo.InvariantCulture),
                        'X' => number.ToString("X", CultureInfo.InvariantCulture),
                        'o' => Convert.ToString(number, 8),
                        _ => number.ToString(CultureInfo.InvariantCulture),
                    };
                    if (spec.Groups[1].Value.Contains('0') && !spec.Groups[1].Value.Contains('-') && int.TryParse(spec.Groups[2].Value, out var zeros))
                        text = text.StartsWith('-') ? "-" + text[1..].PadLeft(Math.Max(0, zeros - 1), '0') : text.PadLeft(zeros, '0');
                }
                else if (conversion == 'c') text = value is { Length: > 0 } ? value[..1] : "";
                else
                {
                    text = conversion == 'b' ? Unescape(value ?? "") : value ?? "";
                    if (spec.Groups[3].Success && int.TryParse("0" + spec.Groups[3].Value[1..], out var precision) && precision < text.Length) text = text[..precision];
                }
                if (int.TryParse(spec.Groups[2].Value, out var width))
                    text = spec.Groups[1].Value.Contains('-') ? text.PadRight(width) : text.PadLeft(width);
                output.Append(text);
            }
            if (took == 0) break;
        }
        while (used < values.Count);
        return new Result(output.ToString(), errors.Length > 0 ? 1 : 0, errors.ToString());
    }
}
