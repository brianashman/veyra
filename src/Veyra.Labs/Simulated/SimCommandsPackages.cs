using System.Globalization;
using System.Text;

namespace Veyra.Labs.Simulated;

/// <summary>tar, su and apt, as far as a server with no network and no real archives can go.</summary>
public sealed partial class SimCommands
{
    private const string TarHead = "VLTAR1\n", ZipHead = "VLTGZ1\n";

    private Result Tar(List<string> args, string user)
    {
        const string Try = "\nTry 'tar --help' or 'tar --usage' for more information.";
        char mode = '\0';
        bool verbose = false, zip = false;
        string? archive = null, into = null;
        var names = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            // The first word may be the letters with no dash, as in "tar xvf".
            if (a == "-C" && i + 1 < args.Count) into = args[++i];
            else if (a.StartsWith("--file=", StringComparison.Ordinal)) archive = a[7..];
            else if (a is "--create" or "--list" or "--extract") mode = a == "--create" ? 'c' : a == "--list" ? 't' : 'x';
            else if (a == "--verbose") verbose = true;
            else if (a == "--gzip") zip = true;
            else if (a.StartsWith("--", StringComparison.Ordinal)) return Fail($"tar: the simulated server does not have {a}", 2);
            else if ((a.Length > 1 && a[0] == '-') || (i == 0 && a.Length > 0))
            {
                foreach (var letter in a.TrimStart('-'))
                    if (letter is 'c' or 't' or 'x') mode = letter;
                    else if (letter == 'v') verbose = true;
                    else if (letter == 'z') zip = true;
                    else if (letter == 'p') continue;
                    else if (letter == 'f' && i + 1 < args.Count) archive = args[++i];
                    else if (letter == 'C' && i + 1 < args.Count) into = args[++i];
                    else return Fail($"tar: invalid option -- '{letter}'{Try}", 2);
            }
            else names.Add(a);
        }
        if (mode == '\0') return Fail("tar: You must specify one of the '-Acdtrux', '--delete' or '--test-label' options" + Try, 2);
        if (archive is null or "-") return Fail("tar: the simulated server only reads and writes an archive file, named with -f", 2);
        return mode == 'c' ? Pack(archive, into, names, verbose, zip, user) : Unpack(mode, archive, into, names, verbose, zip, user);
    }

    private Result Pack(string archive, string? into, List<string> names, bool verbose, bool zip, string user)
    {
        if (names.Count == 0) return Fail("tar: Cowardly refusing to create an empty archive\nTry 'tar --help' or 'tar --usage' for more information.", 2);
        var from = Cwd;
        if (into is not null)
        {
            from = Full(into);
            if (!machine.Files.TryGetValue(from, out var there) || !there.IsDirectory)
                return Fail($"tar: {into}: Cannot open: No such file or directory\ntar: Error is not recoverable: exiting now", 2);
        }
        var packed = new StringBuilder(zip ? ZipHead : TarHead);
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var failed = false;
        var target = Full(archive);
        foreach (var name in names)
        {
            var path = name.StartsWith('/') ? Full(name) : Full(from.TrimEnd('/') + "/" + name);
            if (!machine.Files.ContainsKey(path) || !Reachable(path, user))
            {
                errors.Append($"tar: {name}: Cannot stat: No such file or directory\n");
                failed = true;
                continue;
            }
            var member = name.TrimStart('/').TrimEnd('/');
            if (name.StartsWith('/')) errors.Append("tar: Removing leading `/' from member names\n");
            var below = path.TrimEnd('/') + "/";
            foreach (var at in machine.Files.Keys.Where(k => k == path || k.StartsWith(below, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList())
            {
                if (at == target) continue;
                var file = machine.Files[at];
                var shown = member + at[path.Length..] + (file.IsDirectory ? "/" : "");
                var content = file.Link ?? "";
                if (!file.IsDirectory && file.Link is null)
                {
                    var (read, why) = Read(at, user);
                    if (why is not null)
                    {
                        errors.Append($"tar: {shown}: Cannot open: {why}\n");
                        failed = true;
                        continue;
                    }
                    content = read!;
                }
                var kind = file.IsDirectory ? 'd' : file.Link is not null ? 'l' : 'f';
                packed.Append(CultureInfo.InvariantCulture, $"{kind} {file.Mode} {file.Owner} {file.Group} {file.Modified.Ticks} {content.Length} {shown}\n{content}\n");
                if (verbose) output.Append(shown).Append('\n');
            }
        }
        if (Write(target, packed.ToString(), user) is { } no)
            return Fail($"tar: {archive}: Cannot open: {no}\ntar: Error is not recoverable: exiting now", 2);
        if (failed) errors.Append("tar: Exiting with failure status due to previous errors\n");
        return new Result(output.ToString(), failed ? 2 : 0, errors.ToString());
    }

    private sealed record Member(char Kind, int Mode, string Owner, string Group, DateTime Modified, string Name, string Content);

    private static List<Member>? Members(string packed)
    {
        var members = new List<Member>();
        for (var at = TarHead.Length; at < packed.Length;)
        {
            var end = packed.IndexOf('\n', at);
            if (end < 0) return null;
            var head = packed[at..end].Split(' ', 7);
            if (head.Length != 7 || head[0].Length != 1
                || !int.TryParse(head[1], CultureInfo.InvariantCulture, out var mode)
                || !long.TryParse(head[4], CultureInfo.InvariantCulture, out var ticks) || ticks < 0 || ticks > DateTime.MaxValue.Ticks
                || !int.TryParse(head[5], NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > packed.Length - end - 1)
                return null;
            members.Add(new Member(head[0][0], mode, head[2], head[3], new DateTime(ticks), head[6], packed.Substring(end + 1, length)));
            at = end + 1 + length + 1;
        }
        return members;
    }

    private Result Unpack(char mode, string archive, string? into, List<string> names, bool verbose, bool zip, string user)
    {
        const string Stop = "\ntar: Error is not recoverable: exiting now";
        var (packed, why) = Read(Full(archive), user);
        if (why is not null) return Fail($"tar: {archive}: Cannot open: {why}{Stop}", 2);
        var zipped = packed!.StartsWith(ZipHead, StringComparison.Ordinal);
        if (zip && !zipped) return Fail($"\ngzip: stdin: not in gzip format\ntar: Child returned status 1{Stop}", 2);
        if ((!zipped && !packed.StartsWith(TarHead, StringComparison.Ordinal)) || Members(packed) is not { } members)
            return Fail("tar: This does not look like a tar archive\ntar: Exiting with failure status due to previous errors", 2);

        var root = Cwd;
        if (into is not null)
        {
            root = Full(into);
            if (!machine.Files.TryGetValue(root, out var there) || !there.IsDirectory)
                return Fail($"tar: {into}: Cannot open: No such file or directory{Stop}", 2);
        }
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in members)
        {
            var name = member.Name.TrimEnd('/');
            if (names.Count > 0)
            {
                var asked = names.FirstOrDefault(n => name == n.TrimEnd('/') || name.StartsWith(n.TrimEnd('/') + "/", StringComparison.Ordinal));
                if (asked is null) continue;
                found.Add(asked);
            }
            if (mode == 't')
            {
                if (!verbose) output.Append(member.Name).Append('\n');
                else output.Append(CultureInfo.InvariantCulture,
                    $"{Letters(member)} {member.Owner}/{member.Group} {(member.Kind == 'f' ? member.Content.Length : 0),9} {member.Modified:yyyy-MM-dd HH:mm} {member.Name}\n");
                continue;
            }
            if (name.Split('/').Contains(".."))
            {
                errors.Append($"tar: {member.Name}: Member name contains '..'\n");
                continue;
            }
            var path = Full(root.TrimEnd('/') + "/" + name);
            if (member.Kind == 'd')
            {
                if (!machine.Files.ContainsKey(path) && MakeDirectory(["-p", path], user) is { Code: not 0 })
                {
                    errors.Append($"tar: {name}: Cannot mkdir: Permission denied\n");
                    continue;
                }
            }
            else
            {
                if (Parent(path) is var above && !machine.Files.ContainsKey(above)) MakeDirectory(["-p", above], user);
                // A link is put back as the link it was.
                if (Write(path, member.Kind == 'l' ? "" : member.Content, user) is { } no)
                {
                    errors.Append($"tar: {name}: Cannot open: {no}\n");
                    continue;
                }
                if (member.Kind == 'l') machine.Files[path].Link = member.Content;
            }
            var file = machine.Files[path];
            if (user == "root" || file.Owner == user) file.Mode = member.Mode;
            if (user == "root") (file.Owner, file.Group) = (member.Owner, member.Group);
            file.Modified = member.Modified;
            if (verbose) output.Append(member.Name).Append('\n');
        }
        foreach (var name in names.Where(n => !found.Contains(n))) errors.Append($"tar: {name}: Not found in archive\n");
        var failed = errors.Length > 0;
        if (failed) errors.Append("tar: Exiting with failure status due to previous errors\n");
        return new Result(output.ToString(), failed ? 2 : 0, errors.ToString());
    }

    private static string Letters(Member member)
    {
        var text = new StringBuilder(member.Kind == 'd' ? "d" : member.Kind == 'l' ? "l" : "-");
        for (var bit = 8; bit >= 0; bit--) text.Append((member.Mode & (1 << bit)) != 0 ? "rwx"[(8 - bit) % 3] : '-');
        return text.ToString();
    }

    /// <summary>"su NAME -c COMMAND". There is no second shell to step into.</summary>
    private Result Su(List<string> args, string user)
    {
        string? name = null, command = null;
        for (var i = 0; i < args.Count; i++)
            if (args[i] is "-" or "-l" or "--login") continue;
            else if (args[i] is "-c" or "--command" && i + 1 < args.Count) command = args[++i];
            else name ??= args[i];
        name ??= "root";
        if (!machine.UserExists(name)) return Fail($"su: user {name} does not exist or the user entry does not contain all the required fields");
        if (user != "root") return Fail("su: Authentication failure");
        if (command is null)
            return Fail($"su: the simulated server cannot open a second shell. Run one command with: sudo -u {name} COMMAND");
        if (Nesting > MostNested) return Fail("su: the simulated server stops shells this deep");
        return Child().Run(command, name);
    }

    private Result Apt(string command, List<string> args, string user)
    {
        var words = args.Where(a => !a.StartsWith('-')).ToList();
        if (words.Count == 0) return new Result($"Usage: {command} [options] command\n");
        if (words[0] is not ("update" or "install" or "remove" or "purge" or "upgrade" or "full-upgrade" or "autoremove"))
            return Fail($"{command}: the simulated server has no package lists, so it cannot {words[0]}. A lab VM can.", 100);
        if (user != "root")
        {
            var (file, what) = words[0] == "update" ? ("/var/lib/apt/lists/lock", "lock directory /var/lib/apt/lists/")
                : ("/var/lib/dpkg/lock-frontend", "the dpkg frontend lock (/var/lib/dpkg/lock-frontend), are you root?");
            return Fail($"E: Could not open lock file {file} - open (13: Permission denied)\nE: Unable to {(words[0] == "update" ? "" : "acquire ")}{what}", 100);
        }
        return Fail($"E: The simulated server has no network and no package lists, so it cannot {words[0]}. A lab VM can.", 100);
    }
}
