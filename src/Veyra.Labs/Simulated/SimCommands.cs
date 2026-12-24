using System.Text;
using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>Interprets the subset of shell and Linux tools the simulated server supports.</summary>
public sealed partial class SimCommands(SimMachine machine)
{
    public static readonly string[] Names =
    [
        "cat", "cd", "find", "truncate", "chage", "chgrp", "chmod", "chown", "clear", "curl", "df", "du", "echo", "exit", "getent", "gpasswd", "grep", "groups", "head",
        "cmp", "cp", "groupadd", "help", "history", "hostname", "id", "journalctl", "ls", "mkdir", "nano", "nft", "passwd", "ping", "printf", "pwd", "rm", "sed",
        "sha256sum", "stat", "sudo", "systemctl", "tail", "tee", "test", "touch", "useradd", "adduser", "deluser", "chsh", "visudo", "usermod", "whoami",
        "basename", "dirname", "false", "file", "less", "ln", "more", "mv", "readlink", "rmdir", "true", "type",
        "command", "diff", "export", "sleep", "unset", "xargs",
    ];

    /// <summary>Every command the simulated shell knows, in order, for help and tab completion.</summary>
    // Worked out when asked, since the lists live in several files whose static fields start in no set order.
    public static IReadOnlyList<string> AllNames => [.. Names.Concat(TextNames).Concat(SystemNames).Concat(NetworkNames).Distinct().Order(StringComparer.Ordinal)];

    public string Cwd { get; private set; } = $"/home/{SimMachine.Learner}";

    /// <summary>Whether what a command prints lands on a terminal, as it does for a learner, and not in a check's capture.</summary>
    public bool Interactive { get; init; } = true;

    // Whether the command running now writes to the terminal, and not into a pipe or a file.
    private bool _toTerminal;

    // Where "cd -" goes back to.
    private string _previous = $"/home/{SimMachine.Learner}";

    public sealed record Result(string Output, int Code = 0, string Error = "");

    private static Result Fail(string message, int code = 1) => new("", code, message + "\n");

    /// <summary>The exit status of the last pipeline, which $? shows.</summary>
    private int _status;

    /// <summary>Runs a command line with quoting, variables, globs, ';', '&amp;&amp;', '||', pipes and redirection.</summary>
    public Result Run(string line, string user = SimMachine.Learner)
    {
        lock (machine.Gate)
        {
            try
            {
                SyncAccountFiles();
                return Interpret(line, user);
            }
#pragma warning disable CA1031 // Whatever was typed, the learner gets a message and the next prompt.
            catch (Exception fault)
#pragma warning restore CA1031
            {
                _status = 2;
                return Fail(Explain("bash", fault), 2);
            }
        }
    }

    private static string Explain(string command, Exception fault) => fault switch
    {
        RegexMatchTimeoutException => $"{command}: this pattern takes too long to match on the simulated server",
        ArgumentException => $"{command}: invalid pattern or argument",
        OverflowException => $"{command}: number too large",
        _ => $"{command}: the simulated server cannot run this",
    };

    /// <summary>
    /// A shell script: one command to a line or between semicolons, with "if", "else" and "fi". No variables or loops.
    /// </summary>
    internal Result RunScript(string script, string user)
    {
        var lines = script.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToList();
        var stopOnError = lines.Any(l => l.StartsWith("set -e", StringComparison.Ordinal));
        if (lines.Any(l => l.Contains('$'))) return Fail("The simulated server cannot run variables or $( ). Write the paths out in full.", 2);

        var output = new StringBuilder();
        var errors = new StringBuilder();
        var code = 0;
        // For each open "if": whether the lines around it run, and whether its condition held.
        var open = new Stack<(bool Outer, bool Held)>();
        var active = true;
        foreach (var statement in lines.SelectMany(Statements))
        {
            var text = statement;
            if (text.StartsWith("if ", StringComparison.Ordinal))
            {
                var tried = active ? Run(text[3..], user) : null;
                output.Append(tried?.Output);
                errors.Append(tried?.Error);
                open.Push((active, tried?.Code == 0));
                continue;
            }
            if (text == "then" || text.StartsWith("then ", StringComparison.Ordinal))
            {
                if (open.Count == 0) return Fail("sh: syntax error near \"then\"", 2);
                active = open.Peek() is { Outer: true, Held: true };
                text = text[4..].Trim();
            }
            else if (text == "else" || text.StartsWith("else ", StringComparison.Ordinal))
            {
                if (open.Count == 0) return Fail("sh: syntax error near \"else\"", 2);
                active = open.Peek() is { Outer: true, Held: false };
                text = text[4..].Trim();
            }
            else if (text == "fi")
            {
                if (open.Count == 0) return Fail("sh: syntax error near \"fi\"", 2);
                active = open.Pop().Outer;
                continue;
            }
            if (!active || text.Length == 0 || text.StartsWith("set ", StringComparison.Ordinal)) continue;
            var result = Run(text, user);
            output.Append(result.Output);
            errors.Append(result.Error);
            code = result.Code;
            if (code != 0 && stopOnError) break;
        }
        return open.Count > 0 && !(stopOnError && code != 0)
            ? Fail("sh: syntax error: unexpected end of file (missing \"fi\")", 2)
            : new Result(output.ToString(), code, errors.ToString());
    }

    // A line split at its semicolons, leaving alone the ones inside quotes.
    private static IEnumerable<string> Statements(string line)
    {
        var from = 0;
        var quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            if (quote != '\0') quote = line[i] == quote ? '\0' : quote;
            else if (line[i] is '"' or '\'') quote = line[i];
            else if (line[i] == ';')
            {
                yield return line[from..i].Trim();
                from = i + 1;
            }
        }
        yield return line[from..].Trim();
    }

    private Result Interpret(string line, string user)
    {
            var output = new StringBuilder();
            var errors = new StringBuilder();
            var code = 0;
            var tokens = Tokenize(line);
            if (SyntaxError(tokens) is { } bad)
            {
                _status = 2;
                return Fail($"bash: {bad}", 2);
            }
            var start = 0;
            var run = true;
            for (var i = 0; i <= tokens.Count; i++)
            {
                if (i < tokens.Count && !IsListOperator(tokens[i])) continue;
                if (run && i > start)
                {
                    var result = Pipeline(tokens.GetRange(start, i - start), user);
                    output.Append(result.Output);
                    errors.Append(result.Error);
                    _status = code = result.Code;
                }
                // A skipped command leaves the status alone, so "a && b || c" reads left to right.
                if (i < tokens.Count) run = tokens[i].Text switch { "&&" => code == 0, "||" => code != 0, _ => true };
                start = i + 1;
            }
            return new Result(output.ToString(), code, errors.ToString());
    }

    private Result Pipeline(List<Token> tokens, string user)
    {
        var stdin = "";
        var errors = "";
        var result = new Result("");
        var start = 0;
        for (var i = 0; i <= tokens.Count; i++)
        {
            if (i < tokens.Count && tokens[i] is not { Operator: true, Text: "|" }) continue;
            result = Stage(tokens.GetRange(start, i - start), stdin, user, piped: i < tokens.Count);
            errors += result.Error;
            stdin = result.Output;
            start = i + 1;
        }
        return result with { Error = errors };
    }

    private Result Execute(List<string> args, string stdin, string user)
    {
        if (args.Count == 0) return new Result("");
        var command = args[0];
        var rest = args.Skip(1).ToList();
        var flags = rest.Where(a => a.StartsWith('-') && a.Length > 1).ToList();
        var operands = rest.Where(a => !a.StartsWith('-') || a.Length == 1).ToList();
        if (machine.IsRocky && Rocky(command, rest, user) is { } rocky) return rocky;
        if (UnknownOptions(command, flags) is { } refused) return refused;

        switch (command)
        {
            case "sudo":
                if (rest is ["-l", ..]) return SudoList(rest[1..], user);
                var runAs = "root";
                while (rest.Count > 0 && rest[0].StartsWith('-'))
                {
                    if (rest[0] == "-u" && rest.Count > 1) { runAs = rest[1]; rest.RemoveAt(0); }
                    rest.RemoveAt(0);
                }
                if (!machine.UserExists(runAs)) return Fail($"sudo: unknown user {runAs}");
                // Only the learner is in the sudo group.
                if (user is not ("root" or SimMachine.Learner)) return Fail($"{user} is not in the sudoers file.");
                return rest.Count == 0 ? Fail("usage: sudo [-u USER] command") : Execute(rest, stdin, runAs);
            case "help": return Help(operands);
            case "passwd":
                return Passwd(rest, user);
            case "chage":
                return Chage(rest, user);
            case "whoami": return new Result(user + "\n");
            case "id":
                var who = operands.FirstOrDefault() ?? user;
                if (!machine.UserExists(who)) return Fail($"id: ‘{who}’: no such user");
                if (flags.Contains("-nG") || flags.Contains("-Gn")) return new Result(string.Join(' ', machine.GroupsOf(who)) + "\n");
                if (flags.Contains("-G")) return new Result(string.Join(' ', machine.GroupsOf(who).Select(Id)) + "\n");
                if (flags.Contains("-u") || flags.Contains("-g")) return new Result($"{Id(who)}\n");
                if (flags.Contains("-un") || flags.Contains("-gn")) return new Result($"{who}\n");
                return new Result($"uid={Id(who)}({who}) gid={Id(who)}({who}) groups={string.Join(',', machine.GroupsOf(who).Select(g => $"{Id(g)}({g})"))}\n");
            case "groups":
                var member = operands.FirstOrDefault() ?? user;
                if (!machine.UserExists(member)) return Fail($"groups: ‘{member}’: no such user");
                // Asked about a name, groups says whose they are.
                return new Result((operands.Count > 0 ? $"{member} : " : "") + string.Join(' ', machine.GroupsOf(member)) + "\n");
            case "export": return Export(rest);
            case "diff": return Diff(rest, stdin, user);
            case "xargs": return Xargs(rest, stdin, user);
            case "unset": return Unset(rest);
            case "command" when rest is ["-v" or "-V", .. var asked]: return CommandV(asked, user, rest[0] == "-V");
            case "command": return rest.Count == 0 ? new Result("") : Execute(rest, stdin, user);
            case "sleep":
                if (rest.Count == 0) return Missing("sleep", "missing operand");
                // Nothing here takes time, so there is nothing to wait for.
                return rest.FirstOrDefault(a => !SleepTime().IsMatch(a)) is { } odd ? Missing("sleep", $"invalid time interval ‘{odd}’") : new Result("");
            case "usermod" or "gpasswd": return Membership(command, rest, user);
            case "chsh": return Chsh(rest, user);
            case "adduser": return AddUser(rest, user);
            case "deluser": return DelUser(rest, user);
            case "visudo": return Visudo(rest, user);
            case "test" or "[": return Test(rest, user, command);
            case "bash" or "sh" or "/bin/sh" or "/bin/bash" when rest is ["-c", var inner]:
                return new SimCommands(machine) { Interactive = false }.RunScript(inner, user);
            case "bash" or "sh" or "/bin/sh" or "/bin/bash" when rest is [var file]:
                var (body, unread) = Read(Full(file), user);
                return unread is null ? new SimCommands(machine) { Interactive = false }.RunScript(body ?? "", user) : Fail($"{command}: {file}: {unread}", 127);
            case "cmp": return Compare(operands, flags, user);
            case "touch": return Touch(operands, user);
            case "rm": return Told(command, flags, operands, () => Remove(operands, user, flags.Any(f => f.Contains('f')), flags.Any(f => f.Contains('r') || f.Contains('R'))));
            case "find": return Find(rest, user);
            case "truncate": return Truncate(rest, user);
            case "mkdir": return Told(command, flags, operands, () => MakeDirectory([.. rest.Where(a => a is not ("-v" or "--verbose")).Select(a => a is "-pv" or "-vp" ? "-p" : a)], user));
            case "cp": return Told(command, flags, operands, () => Copy(operands, user, flags.Any(f => f is "--recursive" || (!f.StartsWith("--") && (f.Contains('r') || f.Contains('R') || f.Contains('a'))))));
            case "groupadd": return GroupAdd(rest, user);
            case "useradd": return UserAdd(rest, user);
            case "hostname": return Hostname(rest);
            case "pwd": return new Result(Cwd + "\n");
            case "echo": return Echo(rest);
            case "printf": return Printf(rest);
            case "df": return Df(rest);
            case "du": return Du(rest, user);
            case "cd": return ChangeDirectory(operands.FirstOrDefault() ?? "~", user);
            case "ls": return ListAll(operands, flags, user);
            case "cat": return Cat(rest, stdin, user);
            case "head" or "tail": return HeadTail(command, rest, stdin, user);
            case "grep": return GrepCommand(rest, stdin, user);
            case "tee":
                var appendTee = flags.Contains("-a");
                foreach (var target in operands)
                    if (Write(Full(target), stdin, user, appendTee) is { } why) return Fail($"tee: {target}: {why}");
                return new Result(stdin);
            case "sed": return Sed(rest, stdin, user);
            case "chmod": return Chmod(rest, user);
            case "chown" or "chgrp": return Chown(command, operands, user, flags.Any(a => a == "--recursive" || (!a.StartsWith("--", StringComparison.Ordinal) && a.Contains('R'))));
            case "stat": return StatAll(rest, user);
            case "sha256sum": return Sha(operands, user);
            case "getent": return Getent(operands);
            case "ping": return Ping(operands);
            case "curl": return Curl(rest);
            case "nft": return Nft(rest, user);
            case "systemctl": return Systemctl(operands, flags, rest, user);
            case "journalctl": return Journalctl(rest, user);
            case "mv": return Told(command, flags, operands, () => Move(operands, user));
            case "true": return new Result("");
            case "false": return new Result("", 1);
            case "less" or "more": return operands.Count == 0 ? new Result(stdin) : Page(command, operands, user);
            case "file": return FileKind(operands, user);
            case "basename": return BaseName(rest);
            case "dirname": return DirName(operands);
            case "type": return TypeOf(rest, user);
            case "ln": return MakeLink(rest, user);
            case "readlink": return ReadLink(rest);
            case "rmdir": return RemoveFolder(rest, user);
            default:
                return TextTools(command, rest, stdin, user) ?? SystemTools(command, rest, stdin, user) ?? NetworkTools(command, rest, stdin, user)
                    ?? (command is "python3" or "python" or "sh" or "bash"
                        ? Fail($"{command}: the simulated server cannot run programs by hand. Start the service, then read its journal.", 126)
                        : Fail($"{command}: command not found", 127));
        }
    }

    // ---- files -------------------------------------------------------------------------------

    /// <summary>Names in indented lines that fit an 80-column terminal, so none is cut in two.</summary>
    public string Full(string path)
    {
        if (path == "~" || path.StartsWith("~/")) path = $"/home/{SimMachine.Learner}" + path[1..];
        if (!path.StartsWith('/')) path = Cwd.TrimEnd('/') + "/" + path;
        return Resolve(path, followLast: false);
    }

    /// <summary>
    /// An absolute path without "." and "..", with the symbolic links on the way followed as the kernel does it.
    /// The last name is followed only when asked, so rm, mv and ls -l can act on a link itself.
    /// </summary>
    private string Resolve(string path, bool followLast)
    {
        var ahead = new Stack<string>(path.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse());
        var at = "";
        var hops = 0;
        while (ahead.TryPop(out var part))
        {
            if (part == ".") continue;
            if (part == "..") { at = at.Length == 0 ? "" : at[..at.LastIndexOf('/')]; continue; }
            var next = at + "/" + part;
            if ((followLast || ahead.Count > 0) && hops < 40 && machine.Files.TryGetValue(next, out var file) && file.Link is { } target)
            {
                hops++;
                if (target.StartsWith('/')) at = "";
                foreach (var piece in target.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse()) ahead.Push(piece);
                continue;
            }
            at = next;
        }
        return at.Length == 0 ? "/" : at;
    }

    private bool Reachable(string path, string user)
    {
        for (var at = Parent(path); ; at = Parent(at))
        {
            if (machine.Files.TryGetValue(at, out var dir) && !machine.Allows(dir, user, 1)) return false;
            if (at == "/") return true;
        }
    }

    private static string Parent(string path) => path.LastIndexOf('/') <= 0 ? "/" : path[..path.LastIndexOf('/')];

    public (string? Content, string? Error) Read(string path, string user)
    {
        path = Follow(path);
        if (path == "/dev/null") return ("", null);
        if (!machine.Files.TryGetValue(path, out var file)) return (null, "No such file or directory");
        if (file.Link is not null && machine.Files.ContainsKey(Follow(path)) && machine.Files[Follow(path)].Link is not null)
            return (null, "Too many levels of symbolic links");
        if (file.IsDirectory) return (null, "Is a directory");
        if (!Reachable(path, user) || !machine.Allows(file, user, 4)) return (null, "Permission denied");
        return (file.Content, null);
    }

    /// <summary>Returns null on success, otherwise the reason.</summary>
    public string? Write(string path, string content, string user, bool append = false)
    {
        if (path == "/dev/null") return null;
        lock (machine.Gate)
        {
            path = Follow(path);
            if (IsAccountFile(path)) return "The simulated server writes this file itself. Change accounts with usermod, passwd, chsh or gpasswd, and keep sudo rules in /etc/sudoers.d";
            if (machine.NoRoom(path, !machine.Files.ContainsKey(path))) return "No space left on device";
            if (machine.Files.TryGetValue(path, out var file))
            {
                if (file.IsDirectory) return "Is a directory";
                if (!Reachable(path, user) || !machine.Allows(file, user, 2)) return "Permission denied";
                file.Content = append ? file.Content + content : content;
                file.Modified = machine.Now;
                return null;
            }
            if (!machine.Files.TryGetValue(Parent(path), out var dir)) return "No such file or directory";
            if (!dir.IsDirectory) return "Not a directory";
            if (!Reachable(path, user) || !machine.Allows(dir, user, 2)) return "Permission denied";
            // A setgid folder hands its group to what is made inside it.
            machine.Files[path] = new SimFile { Content = content, Owner = user, Group = (dir.Mode & SimMachine.SetGroupId) != 0 ? dir.Group : user, Modified = machine.Now };
            return null;
        }
    }

    private Result ReadAll(List<string> paths, string user, string tool, string stdin = "")
    {
        var output = new StringBuilder();
        var errors = new StringBuilder();
        foreach (var path in paths)
        {
            var (content, error) = path == "-" ? (stdin, null) : Read(Full(path), user);
            if (error is null) output.Append(content);
            else errors.Append($"{tool}: {path}: {error}\n");
        }
        return new Result(output.ToString(), errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    private Result ChangeDirectory(string target, string user)
    {
        var back = target == "-";
        if (back) target = _previous;
        var path = Follow(Full(target));
        if (!machine.Files.TryGetValue(path, out var dir)) return Fail($"bash: cd: {target}: No such file or directory");
        if (!dir.IsDirectory) return Fail($"bash: cd: {target}: Not a directory");
        if (!Reachable(path, user) || !machine.Allows(dir, user, 1)) return Fail($"bash: cd: {target}: Permission denied");
        _previous = Cwd;
        Cwd = path;
        return new Result(back ? path + "\n" : "");
    }

    /// <summary>The names in a folder, if this user could list it.</summary>
    public IEnumerable<(string Name, bool IsDirectory)> Listable(string directory, string user)
    {
        var path = Resolve(Full(directory), followLast: true);
        if (!machine.Files.TryGetValue(path, out var folder) || !folder.IsDirectory || !machine.Allows(folder, user, 4) || !Reachable(path, user)) return [];
        return Children(path).Select(p => (p[(p.LastIndexOf('/') + 1)..], machine.Files.GetValueOrDefault(Resolve(p, followLast: true)) is { IsDirectory: true }));
    }

    public IEnumerable<string> Children(string directory) => machine.Files.Keys
        .Where(k => k != directory && Parent(k) == directory).Order(StringComparer.Ordinal);

    private static string Symbolic(SimFile file)
    {
        var text = new StringBuilder(file.Link is not null ? "l" : file.IsDirectory ? "d" : "-");
        for (var bit = 8; bit >= 0; bit--) text.Append((file.Mode & (1 << bit)) != 0 ? "rwx"[(8 - bit) % 3] : '-');
        if ((file.Mode & SimMachine.SetGroupId) != 0) text[6] = (file.Mode & 8) != 0 ? 's' : 'S';
        return text.ToString();
    }

    /// <summary>The named files, and with -R everything inside the folders among them.</summary>
    private IEnumerable<(string Name, SimFile? File)> Targets(IEnumerable<string> names, bool recursive)
    {
        foreach (var name in names)
        {
            var path = Full(name);
            var file = machine.Files.GetValueOrDefault(path);
            yield return (name, file);
            if (!recursive || file is not { IsDirectory: true }) continue;
            var below = path.TrimEnd('/') + "/";
            foreach (var key in machine.Files.Keys.Where(k => k.StartsWith(below, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList())
                yield return (key, machine.Files[key]);
        }
    }

    private Result Chmod(List<string> args, string user)
    {
        // A mode such as -x starts with a dash too, so only the real options are taken out.
        var recursive = args.RemoveAll(a => a is "-R" or "--recursive" or "-Rv" or "-vR") > 0;
        args.RemoveAll(a => a is "-v" or "-f" or "--verbose");
        if (args.Count < 2) return Missing("chmod", args.Count == 0 ? "missing operand" : $"missing operand after ‘{args[0]}’");
        var spec = args[0];
        foreach (var (name, file) in Targets(args.Skip(1), recursive))
        {
            if (file is null) return Fail($"chmod: cannot access '{name}': No such file or directory");
            if (user != "root" && file.Owner != user) return Fail($"chmod: changing permissions of '{name}': Operation not permitted");
            if (OctalMode().IsMatch(spec))
            {
                // As GNU chmod does, a directory keeps its set-user-ID and set-group-ID bits unless a fifth digit clears them.
                var kept = file.IsDirectory && spec.Length < 5 ? file.Mode & 0b110_000_000_000 : 0;
                file.Mode = (SimMachine.Octal(spec) & 0xFFF) | kept;
                continue;
            }
            var mode = file.Mode;
            foreach (var clause in spec.Split(','))
            {
                var match = SymbolicMode().Match(clause);
                if (!match.Success) return Fail($"chmod: invalid mode: ‘{spec}’\nTry 'chmod --help' for more information.");
                var who = match.Groups[1].Value is "" or "a" ? "ugo" : match.Groups[1].Value;
                // X is execute for folders, and for files that someone may already run.
                var runs = file.IsDirectory || (mode & 0b001_001_001) != 0;
                var bits = match.Groups[3].Value.Sum(c => c == 'r' ? 4 : c == 'w' ? 2 : c == 'x' || (c == 'X' && runs) ? 1 : 0);
                if (who.Contains('g'))
                {
                    var setgid = match.Groups[3].Value.Contains('s');
                    if (setgid && match.Groups[2].Value != "-") mode |= SimMachine.SetGroupId;
                    else if ((setgid && match.Groups[2].Value == "-") || match.Groups[2].Value == "=") mode &= ~SimMachine.SetGroupId;
                }
                foreach (var w in who)
                {
                    var shift = w == 'u' ? 6 : w == 'g' ? 3 : 0;
                    mode = match.Groups[2].Value switch
                    {
                        "+" => mode | (bits << shift),
                        "-" => mode & ~(bits << shift),
                        _ => (mode & ~(7 << shift)) | (bits << shift),
                    };
                }
            }
            file.Mode = mode;
        }
        return new Result("");
    }

    private Result Chown(string command, List<string> operands, string user, bool recursive)
    {
        if (operands.Count < 2) return Missing(command, operands.Count == 0 ? "missing operand" : $"missing operand after '{operands[0]}'");
        var spec = operands[0].Split(':', 2);
        var owner = command == "chown" ? spec[0] : "";
        var group = command == "chgrp" ? operands[0] : spec.Length > 1 ? spec[1] : "";
        // "chown name:" gives the file that account's own group too.
        if (command == "chown" && spec.Length > 1 && group == "") group = owner;
        foreach (var id in new[] { owner, group }.Where(v => v != ""))
            if (!machine.GroupExists(id)) return Fail($"{command}: invalid {(id == group ? "group" : "user")}: ‘{operands[0]}’");
        foreach (var (name, file) in Targets(operands.Skip(1), recursive))
        {
            if (file is null) return Fail($"{command}: cannot access '{name}': No such file or directory");
            if (user != "root") return Fail($"{command}: changing ownership of '{name}': Operation not permitted");
            if (owner != "") file.Owner = owner;
            if (group != "") file.Group = group;
        }
        return new Result("");
    }

    /// <summary>
    /// A sed replacement as a .NET one: &amp; is the match, \1 to \9 are groups, and \n, \t, \&amp; and \\ are a new line, a tab,
    /// an ampersand and a backslash, as GNU sed reads them.
    /// </summary>
    private static string SedReplacement(string text)
    {
        var result = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                var next = text[++i];
                result.Append(next switch
                {
                    'n' => "\n",
                    't' => "\t",
                    >= '1' and <= '9' => "$" + next,
                    '$' => "$$",
                    _ => next.ToString(),
                });
            }
            else result.Append(c switch { '&' => "$0", '$' => "$$", _ => c.ToString() });
        }
        return result.ToString();
    }

    private Result Stat(List<string> args, string user)
    {
        string? format = null;
        var c = args.IndexOf("-c");
        if (c >= 0 && c + 1 < args.Count) { format = args[c + 1]; args.RemoveRange(c, 2); }
        if (args.Count == 0) return Fail("usage: stat [-c FORMAT] FILE");
        var path = Full(args[0]);
        if (!machine.Files.TryGetValue(path, out var file) || !Reachable(path, user))
            return Fail($"stat: cannot statx '{args[0]}': {(file is null ? "No such file or directory" : "Permission denied")}");
        var octal = Convert.ToString(file.Mode, 8);
        if (format is null) return new Result($"  File: {path}\nAccess: ({octal.PadLeft(4, '0')}/{Symbolic(file)})  Uid: {file.Owner}  Gid: {file.Group}\n");
        return new Result(format.Replace("%a", octal).Replace("%A", Symbolic(file)).Replace("%U", file.Owner).Replace("%G", file.Group).Replace("%n", path) + "\n");
    }

    private Result Sha(List<string> operands, string user)
    {
        var output = new StringBuilder();
        foreach (var name in operands)
        {
            var (content, error) = Read(Full(name), user);
            if (error is not null) return Fail($"sha256sum: {name}: {error}");
            output.Append($"{SimMachine.Sha256(content!)}  {name}\n");
        }
        return new Result(output.ToString());
    }

    // ---- network and services ----------------------------------------------------------------

    /// <summary>getent group, passwd and hosts: the named entries, or all of them when none is named.</summary>
    private Result Getent(List<string> operands)
    {
        if (operands is [var other, ..] && other is not ("group" or "passwd" or "hosts" or "services" or "shadow" or "gshadow" or "ahosts" or "ahostsv4"
            or "ahostsv6" or "aliases" or "ethers" or "initgroups" or "netgroup" or "networks" or "protocols" or "rpc"))
            return Fail($"Unknown database: {other}\nTry `getent --help' or `getent --usage' for more information.");
        if (operands is not [var database, .. var keys] || database is not ("group" or "passwd" or "hosts"))
            return Fail("usage: getent group [NAME...], getent passwd [USER...], or getent hosts [NAME...]");
        if (database == "hosts" && keys.Count == 0)
            return new Result(Join((machine.Files.GetValueOrDefault("/etc/hosts")?.Content ?? "").Split('\n')
                .Select(l => l.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Where(w => w.Length > 1).Select(w => $"{w[0],-15} {string.Join(' ', w.Skip(1))}")));

        // Every account and group the machine knows, in the order of their numbers.
        var known = new[] { "root", SimMachine.Learner, LabService.User, BackupJob.User, "nobody" }
            .Concat(machine.Groups.Keys);
        if (database == "group") known = known.Concat(machine.Groups.Values.SelectMany(g => g)).Concat(machine.NamedGroups);
        if (keys.Count == 0)
            keys = [.. known.Where(n => database == "group" ? machine.GroupExists(n) : machine.UserExists(n)).Distinct().OrderBy(Id).ThenBy(n => n, StringComparer.Ordinal)];

        var lines = new List<string>();
        var missing = false;
        foreach (var key in keys)
        {
            if (database == "hosts")
            {
                if (machine.Resolve(key) is { } address) lines.Add($"{address,-15} {key}");
                else missing = true;
            }
            else if (database == "group" ? !machine.GroupExists(key) : !machine.UserExists(key)) missing = true;
            else if (database == "group")
                lines.Add(GroupLine(key));
            else lines.Add(PasswdLine(key));
        }
        // getent answers 2 when a key was not found.
        return new Result(Join(lines), missing ? 2 : 0);
    }

    private Result Ping(List<string> operands)
    {
        var name = operands.LastOrDefault(o => !int.TryParse(o, out _));
        if (name is null) return Fail("usage: ping [-c N] HOST");
        var address = machine.Resolve(name);
        if (address is null) return Fail($"ping: {name}: Name or service not known", 2);
        var header = $"PING {name} ({address}) 56(84) bytes of data.\n";
        return address.StartsWith("127.")
            ? new Result(header + $"64 bytes from {address}: icmp_seq=1 ttl=64 time=0.031 ms\n\n--- {name} ping statistics ---\n1 packets transmitted, 1 received, 0% packet loss\n")
            : new Result(header + $"\n--- {name} ping statistics ---\n1 packets transmitted, 0 received, 100% packet loss\n", 1);
    }

    private Result Curl(List<string> args)
    {
        var url = args.FirstOrDefault(a => a.StartsWith("http://") || a.StartsWith("localhost") || a.StartsWith("127."));
        if (url is null) return Fail("curl: try 'curl http://127.0.0.1:PORT/health'", 2);
        if (!Uri.TryCreate(url.Contains("://") ? url : "http://" + url, UriKind.Absolute, out var uri)) return Fail("curl: (3) URL rejected", 3);
        // A dropped packet gets no answer at all, which is not the same as being refused.
        if (Veyra.Labs.Environments.NetworkFaults.Blocks(machine.Ruleset, uri.Port))
        {
            var at = args.IndexOf("-w");
            var written = at >= 0 && at + 1 < args.Count ? args[at + 1].Replace("%{http_code}", "000").Replace("\\n", "\n") : "";
            return new Result(written, 28, Quiet(args) ? "" : $"curl: (28) Failed to connect to {uri.Host} port {uri.Port}: Connection timed out\n");
        }
        var (status, body) = machine.Fetch(uri.Host, uri.Port, uri.AbsolutePath) ?? machine.Get(uri.Host, uri.Port);
        var format = args.IndexOf("-w");
        var discard = args.IndexOf("-o") >= 0;
        var head = args.Any(a => a is "-I" or "-i" or "--head" or "--include");
        var output = "";
        if (status != 0 && head) output += $"HTTP/1.0 {status} {(status == 200 ? "OK" : status == 404 ? "File not found" : "Service Unavailable")}\n\n";
        if (status != 0 && !discard && !args.Any(a => a is "-I" or "--head")) output += body;
        if (format >= 0 && format + 1 < args.Count) output += args[format + 1].Replace("%{http_code}", status.ToString("000")).Replace("\\n", "\n");
        return status != 0
            ? new Result(output)
            : new Result(output, 7, Quiet(args) ? "" : $"curl: (7) Failed to connect to {uri.Host} port {uri.Port}: Connection refused\n");
    }

    /// <summary>-s keeps curl's errors to itself, unless -S asks for them back.</summary>
    private static bool Quiet(List<string> args) =>
        args.Any(a => a == "--silent" || a.Length > 1 && a[0] == '-' && a[1] != '-' && a.Contains('s'))
        && !args.Any(a => a == "--show-error" || a.Length > 1 && a[0] == '-' && a[1] != '-' && a.Contains('S'));

    /// <summary>systemctl for the lab service, and daemon-reload.</summary>
    private Result LabUnit(List<string> operands, List<string> flags, List<string> args, string user)
    {
        var verb = operands[0];
        if (verb == "daemon-reload") return user == "root" ? new Result("") : Fail("Reload daemon failed: Interactive authentication required.");
        var property = args.IndexOf("-p");
        var names = operands.Skip(1).Where(o => property < 0 || o != args[property + 1]).ToList();
        if (names.Count == 0) return Fail("Too few arguments.");
        var name = names[0].EndsWith(".service") ? names[0][..^8] : names[0];
        if (name != LabService.Unit || !machine.Files.ContainsKey(LabService.UnitPath))
            return verb switch
            {
                "is-active" => new Result("inactive\n", 4),
                "is-enabled" => new Result("not-found\n", 4),
                "cat" => Fail($"No files found for {WithSuffix(name)}."),
                _ => Fail($"Unit {WithSuffix(name)} could not be found.", 4),
            };

        if (verb is "start" or "stop" or "restart" or "enable" or "disable" && user != "root")
            return Fail($"Failed to {verb} {name}.service: Interactive authentication required.");
        switch (verb)
        {
            case "start":
                if (machine.Active) return new Result("");
                machine.Start();
                return machine.StartError is { } refused ? Fail(refused, 5) : new Result("");
            case "restart":
                machine.Start();
                return machine.StartError is { } error ? Fail(error.Replace("to start", "to restart"), 5) : new Result("");
            case "stop": machine.Stop(); return new Result("");
            case "enable" or "disable":
                machine.Enabled = verb == "enable";
                var message = machine.Enabled
                    ? $"Created symlink /etc/systemd/system/multi-user.target.wants/{name}.service → {LabService.UnitPath}.\n"
                    : $"Removed \"/etc/systemd/system/multi-user.target.wants/{name}.service\".\n";
                if (flags.Contains("--now")) { if (machine.Enabled) machine.Start(); else machine.Stop(); }
                return new Result(message);
            case "is-active":
                var state = machine.Active ? "active" : machine.Failed ? "failed" : "inactive";
                return new Result(state + "\n", machine.Active ? 0 : 3);
            case "is-enabled": return new Result(machine.Enabled ? "enabled\n" : "disabled\n", machine.Enabled ? 0 : 1);
            case "cat": return new Result($"# {LabService.UnitPath}\n{machine.Files[LabService.UnitPath].Content}"
                + string.Concat(machine.DropIns().Select(p => $"\n# {p}\n{machine.Files[p].Content}")));
            case "show" when property >= 0:
                var unitUser = machine.ServiceSettings().GetValueOrDefault("User", "");
                return new Result(args.Contains("--value") ? unitUser + "\n" : $"User={unitUser}\n");
            case "status":
                var text = new StringBuilder();
                text.Append($"{(machine.Active ? "●" : machine.Failed ? "×" : "○")} {name}.service - Veyra inventory API\n");
                text.Append($"     Loaded: loaded ({LabService.UnitPath}; {(machine.Enabled ? "enabled" : "disabled")}; preset: enabled)\n");
                foreach (var dropIn in machine.DropIns()) text.Append($"    Drop-In: {dropIn}\n");
                text.Append($"     Active: {(machine.Active ? "active (running)" : machine.Failed ? $"failed (Result: {machine.FailureResult()})" : "inactive (dead)")}\n");
                text.Append(MainProcess(name + ".service"));
                text.Append('\n').Append(Join(UnitLines(name).TakeLast(6)));
                return new Result(text.ToString(), machine.Active ? 0 : 3);
            default: return Fail($"Unknown command verb {verb}.");
        }
    }

    // ---- parsing -----------------------------------------------------------------------------

    private readonly record struct Token(string Text, bool Operator, bool Quoted = false);

    // Marks the tokenizer leaves where the shell fills something in when the command runs; quoting is what stops a
    // mark being left. A variable is VarMark, its name, then VarEnd.
    private const char VarMark = '\u0001', VarEnd = '\u0002', HomeMark = '\u0003', StarMark = '\u0004', AnyMark = '\u0005', SetMark = '\u0006';

    private static List<Token> Tokenize(string line)
    {
        var tokens = new List<Token>();
        var word = new StringBuilder();
        var started = false;
        var quoted = false;
        void Flush()
        {
            if (started) tokens.Add(new Token(word.ToString(), false, quoted));
            word.Clear();
            started = quoted = false;
        }
        void Operator(string text) => tokens.Add(new Token(text, true));
        bool Next(int i, char c) => i + 1 < line.Length && line[i + 1] == c;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\'')
            {
                var end = line.IndexOf(c, i + 1);
                if (end < 0) end = line.Length;
                word.Append(line, i + 1, end - i - 1);
                started = quoted = true;
                i = end;
            }
            else if (c == '"')
            {
                for (i++; i < line.Length && line[i] != '"'; i++)
                {
                    if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\' or '$' or '`') word.Append(line[++i]);
                    else if (line[i] is '$' or '`' && Substitution(line, ref i, quoted: true) is { } command) word.Append(command);
                    else if (line[i] == '$' && Variable(line, ref i) is { } inside) word.Append(inside);
                    else word.Append(line[i]);
                }
                started = quoted = true;
            }
            else if (c == '\\' && i + 1 < line.Length) { word.Append(line[++i]); started = quoted = true; }
            else if (char.IsWhiteSpace(c)) Flush();
            else if (c == ';')
            {
                Flush();
                if (Next(i, ';')) { Operator(";;"); i++; }
                else Operator(";");
            }
            else if (c == '|')
            {
                Flush();
                if (Next(i, '|')) { Operator("||"); i++; }
                else Operator("|");
            }
            else if (c == '&' && Next(i, '&')) { Flush(); Operator("&&"); i++; }
            else if (c == '&' && Next(i, '>'))
            {
                Flush();
                i++;
                var twice = Next(i, '>');
                Operator(twice ? "&>>" : "&>");
                if (twice) i++;
            }
            else if (c == '>')
            {
                // A bare 1 or 2 written against the arrow names the stream, and is not an argument.
                var stream = "";
                if (started && !quoted && word.ToString() is "1" or "2") { stream = word.ToString(); word.Clear(); started = false; }
                Flush();
                if (stream == "1") stream = "";
                if (Next(i, '&') && i + 2 < line.Length && line[i + 2] is '1' or '2')
                {
                    Operator(stream + ">&" + line[i + 2]);
                    i += 2;
                    continue;
                }
                var twice = Next(i, '>');
                Operator(stream + (twice ? ">>" : ">"));
                if (twice) i++;
            }
            else if (c == '<')
            {
                Flush();
                if (Next(i, '<') && i + 2 < line.Length && line[i + 2] == '<') { Operator("<<<"); i += 2; }
                else Operator("<");
            }
            // A "&" standing alone starts a background job. One inside a word, as in a web address, stays as typed.
            else if (c == '&' && !started && (i + 1 >= line.Length || char.IsWhiteSpace(line[i + 1]))) Operator("&");
            else if (c == '#' && !started) break;
            else
            {
                if (c is '$' or '`' && Substitution(line, ref i, quoted: false) is { } command) word.Append(command);
                else if (c == '$' && Variable(line, ref i) is { } mark) word.Append(mark);
                else if (c == '*') word.Append(StarMark);
                else if (c == '?') word.Append(AnyMark);
                else if (c == '[') word.Append(SetMark);
                // ~ alone or at the start of a path is the home folder; anywhere else it is a plain letter.
                else if (c == '~' && !started && (i + 1 >= line.Length || line[i + 1] is '/' or ' ' or '\t' or ';' or '|' or '&' or '>' or '<')) word.Append(HomeMark);
                else word.Append(c);
                started = true;
            }
        }
        Flush();
        return tokens;
    }

    /// <summary>
    /// Reads $NAME, ${NAME} or $? at line[i], leaving i on its last character. Anything else after a $, such as
    /// $( ), stays as typed.
    /// </summary>
    private static string? Variable(string line, ref int i)
    {
        var rest = line.AsSpan(i + 1);
        if (rest.Length > 0 && rest[0] is '?' or '$' or '0' or '#')
        {
            i++;
            return $"{VarMark}{rest[0]}{VarEnd}";
        }
        var braced = rest.StartsWith("{");
        if (braced) rest = rest[1..];
        var length = 0;
        while (length < rest.Length && (char.IsAsciiLetterOrDigit(rest[length]) || rest[length] == '_') && !(length == 0 && char.IsAsciiDigit(rest[0]))) length++;
        if (length == 0 || (braced && (length >= rest.Length || rest[length] != '}'))) return null;
        var name = rest[..length].ToString();
        i += length + (braced ? 2 : 0);
        return $"{VarMark}{name}{VarEnd}";
    }

    private static List<string> Lines(string text) => text.Length == 0 ? [] : (text.EndsWith('\n') ? text[..^1] : text).Split('\n').ToList();
    private static string Join(IEnumerable<string> lines) => string.Concat(lines.Select(l => l + "\n"));

    [GeneratedRegex(@"\A\d+(\.\d+)?[smhd]?\z")] private static partial Regex SleepTime();
    [GeneratedRegex(@"\A[0-7]{3,5}\z")] private static partial Regex OctalMode();
    [GeneratedRegex(@"\A([ugo]*|a)([+\-=])([rwxXs]*)\z")] private static partial Regex SymbolicMode();
}
