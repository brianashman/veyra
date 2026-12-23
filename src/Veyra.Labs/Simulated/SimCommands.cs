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
        "cmp", "cp", "groupadd", "help", "history", "hostname", "id", "journalctl", "ls", "mkdir", "nano", "nft", "passwd", "ping", "printf", "ps", "pwd", "rm", "sed",
        "sha256sum", "ss", "stat", "sudo", "systemctl", "tail", "tee", "test", "touch", "useradd", "usermod", "whoami",
    ];

    public string Cwd { get; private set; } = $"/home/{SimMachine.Learner}";

    public sealed record Result(string Output, int Code = 0, string Error = "");

    private static Result Fail(string message, int code = 1) => new("", code, message + "\n");

    /// <summary>Runs a command line with quoting, ';', '&amp;&amp;', pipes and redirection.</summary>
    public Result Run(string line, string user = SimMachine.Learner)
    {
        lock (machine.Gate)
        {
            var output = new StringBuilder();
            var errors = new StringBuilder();
            var code = 0;
            var tokens = Tokenize(line);
            var start = 0;
            var skip = false;
            for (var i = 0; i <= tokens.Count; i++)
            {
                if (i < tokens.Count && tokens[i] is not ({ Operator: true, Text: ";" } or { Operator: true, Text: "&&" })) continue;
                if (!skip && i > start)
                {
                    var result = Pipeline(tokens.GetRange(start, i - start), user);
                    output.Append(result.Output);
                    errors.Append(result.Error);
                    code = result.Code;
                }
                if (i < tokens.Count) skip = tokens[i].Text == "&&" && code != 0;
                start = i + 1;
            }
            return new Result(output.ToString(), code, errors.ToString());
        }
    }

    private Result Pipeline(List<Token> tokens, string user)
    {
        var stdin = "";
        var errors = "";
        var result = new Result("");
        var segment = new List<string>();
        for (var i = 0; i <= tokens.Count; i++)
        {
            var op = i < tokens.Count && tokens[i].Operator ? tokens[i].Text : null;
            if (i < tokens.Count && op is null)
            {
                // As a shell does: an unquoted pattern becomes the names it matches, before the command sees it.
                if (tokens[i].Quoted) segment.Add(tokens[i].Text);
                else segment.AddRange(Expand(tokens[i].Text));
                continue;
            }
            if (op is ">" or ">>")
            {
                if (i + 1 >= tokens.Count) return Fail("bash: syntax error near unexpected token `newline'", 2);
                result = Execute(segment, stdin, user);
                // The redirection belongs to the calling shell, so sudo does not elevate it.
                var write = Write(Full(tokens[i + 1].Text), result.Output, user, op == ">>");
                return new Result("", write is null ? result.Code : 1, errors + result.Error + (write is null ? "" : $"bash: {tokens[i + 1].Text}: {write}\n"));
            }
            result = Execute(segment, stdin, user);
            errors += result.Error;
            if (op != "|") break;
            stdin = result.Output;
            segment = [];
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
            case "help":
                return new Result("Simulated shell. Available commands:\n  " + string.Join(' ', Names.Concat(TextNames).Concat(SystemNames).Concat(NetworkNames).Order()) +
                                  "\nPipes, >, >>, ; and && work. Edit files with: sudo nano FILE\n");
            case "passwd":
                return Passwd(rest, user);
            case "chage":
                return Chage(rest, user);
            case "whoami": return new Result(user + "\n");
            case "id":
                var who = operands.FirstOrDefault() ?? user;
                if (!machine.UserExists(who)) return Fail($"id: '{who}': no such user");
                if (flags.Contains("-nG")) return new Result(string.Join(' ', machine.GroupsOf(who)) + "\n");
                return new Result($"uid={Number(who)}({who}) gid={Number(who)}({who}) groups={string.Join(',', machine.GroupsOf(who).Select(g => $"{Number(g)}({g})"))}\n");
            case "groups":
                var member = operands.FirstOrDefault() ?? user;
                return machine.UserExists(member) ? new Result(string.Join(' ', machine.GroupsOf(member)) + "\n") : Fail($"groups: '{member}': no such user");
            case "usermod" or "gpasswd": return Membership(command, rest, user);
            case "test": return Test(rest, user);
            // Only the form the access checks use.
            case "bash" when rest is ["-c", var inner] && inner.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["[", var option, var target, "]"]:
                return Test([option, target], user);
            case "cmp": return Compare(operands, flags, user);
            case "touch": return Touch(operands, user);
            case "rm": return Remove(operands, user, flags.Any(f => f.Contains('f')), flags.Any(f => f.Contains('r') || f.Contains('R')));
            case "find": return Find(rest, user);
            case "truncate": return Truncate(rest, user);
            case "mkdir": return MakeDirectory(rest, user);
            case "cp": return Copy(operands, user);
            case "groupadd": return GroupAdd(rest, user);
            case "useradd": return UserAdd(rest, user);
            case "hostname": return new Result(SimMachine.HostName + "\n");
            case "pwd": return new Result(Cwd + "\n");
            case "echo": return new Result(string.Join(' ', rest.Where(a => a != "-e")) + "\n");
            // Only a plain format: enough to write a short file with a pipe into tee.
            case "printf": return new Result(rest.FirstOrDefault()?.Replace("\\n", "\n").Replace("\\t", "\t") ?? "");
            // Only the filesystem the backup copies are on has a size worth modelling.
            case "df":
                if (StorageDf(operands, flags) is { } storage) return storage;
                var full = machine.Files.ContainsKey(BackupJob.Leftover);
                return new Result("Filesystem      Size  Used Avail Use% Mounted on\n/dev/sda2        25G  6.1G   18G  26% /\n"
                    + (machine.Files.ContainsKey(BackupJob.Destination)
                        ? $"tmpfs           2.0M  {(full ? "2.0M     0 100%" : "4.0K  2.0M   1%")} {BackupJob.Destination}\n" : ""));
            case "du":
                var folder = Full(operands.LastOrDefault() ?? ".").TrimEnd('/');
                return new Result(Join(machine.Files.Where(f => !f.Value.IsDirectory && f.Key.StartsWith(folder + "/", StringComparison.Ordinal))
                    .Select(f => $"{(f.Key == BackupJob.Leftover ? "2.0M" : "4.0K")}\t{f.Key}")));
            case "cd": return ChangeDirectory(operands.FirstOrDefault() ?? "~", user);
            case "ls": return List(operands, flags, user);
            case "cat": return operands.Count == 0 ? new Result(stdin) : ReadAll(operands, user, "cat");
            case "head" or "tail":
                var count = 10;
                var n = rest.IndexOf("-n");
                if (n >= 0 && n + 1 < rest.Count) { _ = int.TryParse(rest[n + 1], out count); operands.Remove(rest[n + 1]); }
                var source = operands.Count == 0 ? new Result(stdin) : ReadAll(operands, user, command);
                var lines = Lines(source.Output);
                return source with { Output = Join(command == "head" ? lines.Take(count) : lines.TakeLast(count)) };
            case "grep": return Grep(operands, flags, stdin, user);
            case "tee":
                var appendTee = flags.Contains("-a");
                foreach (var target in operands)
                    if (Write(Full(target), stdin, user, appendTee) is { } why) return Fail($"tee: {target}: {why}");
                return new Result(stdin);
            case "sed": return Sed(rest, stdin, user);
            case "chmod": return Chmod(rest, user);
            case "chown" or "chgrp": return Chown(command, operands, user);
            case "stat": return Stat(rest, user);
            case "sha256sum": return Sha(operands, user);
            case "getent": return Getent(operands);
            case "ping": return Ping(operands);
            case "curl": return Curl(rest);
            case "nft": return Nft(rest, user);
            case "ss":
                return new Result("State   Local Address:Port   Process\nLISTEN  0.0.0.0:22           sshd\n" +
                                  (machine.Active ? $"LISTEN  127.0.0.1:{machine.ListeningPort}{new string(' ', 8)}{(user == "root" ? "python3" : "")}\n" : "") +
                                  Join(machine.WebServers().Select(s => $"LISTEN  {s.Address}:{s.Port}{new string(' ', 8)}{(user == "root" ? "python3" : "")}")));
            case "ps":
                return new Result("USER       PID COMMAND\nroot         1 /sbin/init\n" +
                                  (machine.Active ? $"{LabService.User}  1412 /usr/bin/python3 {LabService.ProgramPath}\n" : "") +
                                  Join(machine.WebServers().Select((s, i) => $"{s.User}     {1500 + i} /usr/bin/python3 -m http.server --bind {s.Address} --directory {s.Directory} {s.Port}")) +
                                  (machine.Units.GetValueOrDefault(Runaway.Unit) is { Active: true }
                                      ? $"nobody     1900 /bin/sh -c {Runaway.Loop}   (99% of a processor)\n" : "") +
                                  (machine.Units.GetValueOrDefault(Collector.Unit) is { Active: true } ? "root       2100 sleep infinity   (metrics-collector)\n" : "") +
                                  $"{SimMachine.Learner}    2001 -bash\n");
            case "systemctl": return Systemctl(operands, flags, rest, user);
            case "journalctl": return Journalctl(rest, user);
            default:
                return TextTools(command, rest, stdin, user) ?? SystemTools(command, rest, stdin, user) ?? NetworkTools(command, rest, stdin, user)
                    ?? Fail($"{command}: command not found", 127);
        }
    }

    // ---- files -------------------------------------------------------------------------------

    public string Full(string path)
    {
        if (path == "~" || path.StartsWith("~/")) path = $"/home/{SimMachine.Learner}" + path[1..];
        if (!path.StartsWith('/')) path = Cwd.TrimEnd('/') + "/" + path;
        var parts = new List<string>();
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (part != ".") parts.Add(part);
        }
        return "/" + string.Join('/', parts);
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
        if (!machine.Files.TryGetValue(path, out var file)) return (null, "No such file or directory");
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
            if (machine.NoRoom(path, !machine.Files.ContainsKey(path))) return "No space left on device";
            if (machine.Files.TryGetValue(path, out var file))
            {
                if (file.IsDirectory) return "Is a directory";
                if (!Reachable(path, user) || !machine.Allows(file, user, 2)) return "Permission denied";
                file.Content = append ? file.Content + content : content;
                return null;
            }
            if (!machine.Files.TryGetValue(Parent(path), out var dir) || !dir.IsDirectory) return "No such file or directory";
            if (!Reachable(path, user) || !machine.Allows(dir, user, 2)) return "Permission denied";
            // A setgid folder hands its group to what is made inside it.
            machine.Files[path] = new SimFile { Content = content, Owner = user, Group = (dir.Mode & SimMachine.SetGroupId) != 0 ? dir.Group : user };
            return null;
        }
    }

    private Result ReadAll(List<string> paths, string user, string tool)
    {
        var output = new StringBuilder();
        var errors = new StringBuilder();
        foreach (var path in paths)
        {
            var (content, error) = Read(Full(path), user);
            if (error is null) output.Append(content);
            else errors.Append($"{tool}: {path}: {error}\n");
        }
        return new Result(output.ToString(), errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    private Result ChangeDirectory(string target, string user)
    {
        var path = Full(target);
        if (!machine.Files.TryGetValue(path, out var dir)) return Fail($"cd: {target}: No such file or directory");
        if (!dir.IsDirectory) return Fail($"cd: {target}: Not a directory");
        if (!machine.Allows(dir, user, 1)) return Fail($"cd: {target}: Permission denied");
        Cwd = path;
        return new Result("");
    }

    public IEnumerable<string> Children(string directory) => machine.Files.Keys
        .Where(k => k != directory && Parent(k) == directory).Order(StringComparer.Ordinal);

    private Result List(List<string> operands, List<string> flags, string user)
    {
        var target = operands.FirstOrDefault() ?? ".";
        var path = Full(target);
        if (!machine.Files.TryGetValue(path, out var file)) return Fail($"ls: cannot access '{target}': No such file or directory", 2);
        var self = flags.Any(f => f.Contains('d'));
        // ls -d describes the folder itself, which needs no right to read what is in it.
        if (file.IsDirectory && !self && !machine.Allows(file, user, 4)) return Fail($"ls: cannot open directory '{target}': Permission denied", 2);
        var entries = file.IsDirectory && !self ? Children(path).ToList() : [path];
        string Name(string p) => file.IsDirectory && !self ? p[(p.LastIndexOf('/') + 1)..] : target;
        if (!flags.Any(f => f.Contains('l')))
            return new Result(entries.Count == 0 ? "" : string.Join("  ", entries.Select(Name)) + "\n");
        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            var item = machine.Files[entry];
            text.Append($"{Symbolic(item)} 1 {item.Owner,-8} {item.Group,-8} {(item.IsDirectory ? 4096 : Encoding.UTF8.GetByteCount(item.Content)),6} {Name(entry)}{(entry == SimMachine.CollectorOutput ? $" -> {Collector.Log} (deleted)" : "")}\n");
        }
        return new Result(text.ToString());
    }

    private static string Symbolic(SimFile file)
    {
        var text = new StringBuilder(file.IsDirectory ? "d" : "-");
        for (var bit = 8; bit >= 0; bit--) text.Append((file.Mode & (1 << bit)) != 0 ? "rwx"[(8 - bit) % 3] : '-');
        if ((file.Mode & SimMachine.SetGroupId) != 0) text[6] = (file.Mode & 8) != 0 ? 's' : 'S';
        return text.ToString();
    }

    private Result Grep(List<string> operands, List<string> flags, string stdin, string user)
    {
        if (operands.Count == 0) return Fail("usage: grep [-i] [-v] PATTERN [FILE...]", 2);
        var source = operands.Count == 1 ? new Result(stdin) : ReadAll(operands.Skip(1).ToList(), user, "grep");
        var comparison = flags.Any(f => f.Contains('i')) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var invert = flags.Any(f => f.Contains('v'));
        var hits = Lines(source.Output).Where(l => l.Contains(operands[0], comparison) != invert).ToList();
        return new Result(Join(hits), source.Code != 0 ? 2 : hits.Count > 0 ? 0 : 1, source.Error);
    }

    private Result Sed(List<string> args, string stdin, string user)
    {
        var inPlace = args.Remove("-i");
        args.Remove("-e");
        args.Remove("-E");
        if (args.Count == 0) return Fail("sed: missing script");
        var script = args[0];
        var delete = script.Length > 3 && script[0] == '/' && script.EndsWith("/d", StringComparison.Ordinal);
        if (!delete && (script.Length < 4 || script[0] != 's')) return Fail("sed: only s/old/new/[g] and /pattern/d are supported here");
        var parts = delete ? [script[1..^2], "", ""] : script[2..].Split(script[1]);
        if (parts.Length != 3) return Fail("sed: unterminated `s' command");
        Regex pattern;
        try { pattern = new Regex(parts[0], RegexOptions.None, TimeSpan.FromMilliseconds(100)); }
        catch (ArgumentException) { return Fail("sed: invalid regular expression"); }
        var replacement = parts[1].Replace("$", "$$").Replace("&", "$0");
        string Edit(string text)
        {
            var edited = delete ? Lines(text).Where(l => !pattern.IsMatch(l)) : Lines(text).Select(l => pattern.Replace(l, replacement, parts[2].Contains('g') ? -1 : 1));
            return Join(edited);
        }

        var files = args.Skip(1).ToList();
        if (files.Count == 0) return new Result(Edit(stdin));
        var output = new StringBuilder();
        foreach (var name in files)
        {
            var path = Full(name);
            var (content, error) = Read(path, user);
            if (error is not null) return Fail($"sed: can't read {name}: {error}", 2);
            if (!inPlace) output.Append(Edit(content!));
            else if (Write(path, Edit(content!), user) is { } why) return Fail($"sed: couldn't edit {name}: {why}", 4);
        }
        return new Result(output.ToString());
    }

    private Result Chmod(List<string> args, string user)
    {
        if (args.Count < 2) return Fail("usage: chmod MODE FILE...");
        foreach (var name in args.Skip(1))
        {
            if (!machine.Files.TryGetValue(Full(name), out var file)) return Fail($"chmod: cannot access '{name}': No such file or directory");
            if (user != "root" && file.Owner != user) return Fail($"chmod: changing permissions of '{name}': Operation not permitted");
            var spec = args[0];
            if (OctalMode().IsMatch(spec)) { file.Mode = SimMachine.Octal(spec) & 0xFFF; continue; }
            var mode = file.Mode;
            foreach (var clause in spec.Split(','))
            {
                var match = SymbolicMode().Match(clause);
                if (!match.Success) return Fail($"chmod: invalid mode: '{spec}'");
                var who = match.Groups[1].Value is "" or "a" ? "ugo" : match.Groups[1].Value;
                var bits = match.Groups[3].Value.Sum(c => c == 'r' ? 4 : c == 'w' ? 2 : c == 'x' ? 1 : 0);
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

    private Result Chown(string command, List<string> operands, string user)
    {
        if (operands.Count < 2) return Fail($"usage: {command} {(command == "chown" ? "OWNER[:GROUP]" : "GROUP")} FILE...");
        var spec = operands[0].Split(':', 2);
        var owner = command == "chown" ? spec[0] : "";
        var group = command == "chgrp" ? operands[0] : spec.Length > 1 ? spec[1] : "";
        foreach (var id in new[] { owner, group }.Where(v => v != ""))
            if (!machine.GroupExists(id)) return Fail($"{command}: invalid {(id == group ? "group" : "user")}: '{operands[0]}'");
        foreach (var name in operands.Skip(1))
        {
            if (!machine.Files.TryGetValue(Full(name), out var file)) return Fail($"{command}: cannot access '{name}': No such file or directory");
            if (user != "root") return Fail($"{command}: changing ownership of '{name}': Operation not permitted");
            if (owner != "") file.Owner = owner;
            if (group != "") file.Group = group;
        }
        return new Result("");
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

    private Result Getent(List<string> operands)
    {
        if (operands is ["group", var group])
            return machine.GroupExists(group)
                ? new Result($"{group}:x:{Number(group)}:{string.Join(',', machine.Groups.Where(g => g.Value.Contains(group)).Select(g => g.Key).Order())}\n")
                : new Result("", 2);
        if (operands is ["passwd", var person])
        {
            if (!machine.UserExists(person)) return new Result("", 2);
            var n = Number(person);
            var shell = machine.UserShells.GetValueOrDefault(person, person == SimMachine.Learner ? "/bin/bash" : "/usr/sbin/nologin");
            return new Result($"{person}:x:{n}:{n}::/home/{person}:{shell}\n");
        }
        if (operands.Count < 2 || operands[0] != "hosts") return Fail("usage: getent hosts NAME, getent group NAME, or getent passwd USER");
        var address = machine.Resolve(operands[1]);
        return address is null ? new Result("", 2) : new Result($"{address,-15} {operands[1]}\n");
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
            return new Result(written, 28, $"curl: (28) Failed to connect to {uri.Host} port {uri.Port}: Connection timed out\n");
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
            : new Result(output, 7, $"curl: (7) Failed to connect to {uri.Host} port {uri.Port}: Connection refused\n");
    }

    private Result Systemctl(List<string> operands, List<string> flags, List<string> args, string user)
    {
        if (operands.Count == 0) return Fail("usage: systemctl status|start|stop|restart|enable|disable|cat UNIT");
        var verb = operands[0];
        if (FirewallUnit(operands, flags, user) is { } firewall) return firewall;
        if (OwnUnit(operands, flags, args, user) is { } own) return own;
        if (BackupUnit(operands, flags, args, user) is { } backup) return backup;
        if (verb == "daemon-reload") return user == "root" ? new Result("") : Fail("Failed to reload daemon: Access denied");
        if (verb is "list-units" or "--failed")
            return new Result((machine.Failed ? $"● {LabService.Unit}.service loaded failed failed Veyra inventory API\n" : "")
                + (flags.Contains("--failed") || verb == "--failed" ? "" : Join(machine.Units.Where(u => u.Value.Active).Select(u => $"  {u.Key} loaded active running")))
                + (machine.Failed || machine.Units.Any(u => u.Value.Active) ? "" : "0 loaded units listed.\n"));
        var property = args.IndexOf("-p");
        var names = operands.Skip(1).Where(o => property < 0 || o != args[property + 1]).ToList();
        if (names.Count == 0)
            return flags.Contains("--failed") ? new Result(machine.Failed ? $"● {LabService.Unit}.service failed\n" : "0 loaded units listed.\n")
                : Fail($"systemctl {verb}: missing unit name");
        var name = names[0].EndsWith(".service") ? names[0][..^8] : names[0];
        if (name != LabService.Unit || !machine.Files.ContainsKey(LabService.UnitPath))
            return verb switch
            {
                "is-active" => new Result("inactive\n", 3),
                "is-enabled" => Fail($"Failed to get unit file state for {names[0]}.service: No such file or directory"),
                _ => Fail($"Unit {name}.service could not be found.", 4),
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
                text.Append('\n').Append(Join(machine.Journal.TakeLast(6)));
                return new Result(text.ToString(), machine.Active ? 0 : 3);
            default: return Fail($"Unknown command verb {verb}.");
        }
    }

    private Result Journalctl(List<string> args, string user)
    {
        var u = args.IndexOf("-u");
        var unit = u >= 0 && u + 1 < args.Count ? args[u + 1] : args.FirstOrDefault(a => a.StartsWith("--unit="))?[7..]
            ?? args.FirstOrDefault(a => a.Length > 2 && a.StartsWith("-u"))?[2..] ?? args.FirstOrDefault(a => a.StartsWith("-") && a.EndsWith('u') && a.Length > 2 && u < 0);
        IEnumerable<string> lines = unit is null ? machine.Journal
            : unit.StartsWith(LabService.Unit) ? machine.Journal.Where(l => !l.Contains(BackupJob.Name))
            : unit.StartsWith(BackupJob.Name) ? machine.Journal.Where(l => l.Contains(BackupJob.Name))
            : machine.Journal.Where(l => l.Contains(unit.Split('.')[0]));
        var n = args.IndexOf("-n");
        if (n >= 0) lines = lines.TakeLast(n + 1 < args.Count && int.TryParse(args[n + 1], out var count) ? count : 10);
        var text = Join(lines);
        return new Result(text.Length == 0 ? "-- No entries --\n" : text);
    }

    // ---- parsing -----------------------------------------------------------------------------

    private readonly record struct Token(string Text, bool Operator, bool Quoted = false);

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
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c is '\'' or '"')
            {
                var end = line.IndexOf(c, i + 1);
                if (end < 0) end = line.Length;
                word.Append(line, i + 1, end - i - 1);
                started = quoted = true;
                i = end;
            }
            else if (c == '\\' && i + 1 < line.Length) { word.Append(line[++i]); started = quoted = true; }
            else if (char.IsWhiteSpace(c)) Flush();
            else if (c is ';' or '|') { Flush(); tokens.Add(new Token(c.ToString(), true)); }
            else if (c == '&' && i + 1 < line.Length && line[i + 1] == '&') { Flush(); tokens.Add(new Token("&&", true)); i++; }
            else if (c == '>')
            {
                Flush();
                var twice = i + 1 < line.Length && line[i + 1] == '>';
                tokens.Add(new Token(twice ? ">>" : ">", true));
                if (twice) i++;
            }
            else if (c == '#' && !started) break;
            else { word.Append(c); started = true; }
        }
        Flush();
        return tokens;
    }

    private static List<string> Lines(string text) => text.Length == 0 ? [] : (text.EndsWith('\n') ? text[..^1] : text).Split('\n').ToList();
    private static string Join(IEnumerable<string> lines) => string.Concat(lines.Select(l => l + "\n"));

    [GeneratedRegex(@"\A[0-7]{3,5}\z")] private static partial Regex OctalMode();
    [GeneratedRegex(@"\A([ugo]*|a)([+\-=])([rwxs]+)\z")] private static partial Regex SymbolicMode();
}
