namespace Veyra.Labs.Simulated;

/// <summary>
/// What Tab would fill in, and the same shown faintly while typing. It offers only what the learner could find
/// out: command names, the files they may list, the machine's unit names and lines they typed themselves.
/// </summary>
public sealed partial class SimTerminal
{
    private static readonly string[] Commands = [.. SimCommands.AllNames.Concat(["clear", "exit", "history", "nano"]).Distinct().Order(StringComparer.Ordinal)];
    private static readonly string[] Verbs = ["cat", "daemon-reload", "disable", "enable", "is-active", "is-enabled", "kill", "list-timers", "list-units",
        "reset-failed", "restart", "show", "start", "status", "stop"];

    /// <summary>Whether to show the faint suggestion. A real server has none, so it can be turned off.</summary>
    public Func<bool> Suggest { get; set; } = () => false;

    /// <summary>The word before the cursor and everything it could become.</summary>
    private (string Word, List<string> Matches) Completions(string before)
    {
        var start = before.LastIndexOfAny([' ', '|', ';', '&', '<', '>']) + 1;
        var word = before[start..];

        // The words of the command being typed, without "sudo" and its options.
        var typed = before[..start];
        var words = typed[(typed.LastIndexOfAny(['|', ';', '&']) + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var sudo = words is ["sudo", ..];
        if (sudo)
        {
            words.RemoveAt(0);
            while (words is [var option, ..] && option.StartsWith('-'))
                words.RemoveRange(0, option is "-u" && words.Count > 1 ? 2 : 1);
        }

        IEnumerable<string> found;
        if (words.Count == 0 && !word.Contains('/')) found = word.Length == 0 ? [] : Commands;
        else if (words is ["systemctl"]) found = Verbs;
        else if (words is ["systemctl", ..] && !word.StartsWith('-') || words is [.., "-u"] && words[0] == "journalctl") found = UnitNames();
        else found = Paths(word, sudo);
        return (word, [.. found.Where(n => n.StartsWith(word, StringComparison.Ordinal))]);
    }

    private IEnumerable<string> UnitNames() => _machine.Units.Keys
        .Concat(_machine.Files.Keys.Where(k => k.StartsWith(SimMachine.UnitFolder, StringComparison.Ordinal)).Select(k => k[SimMachine.UnitFolder.Length..]))
        .Where(n => n.EndsWith(".service", StringComparison.Ordinal) || n.EndsWith(".timer", StringComparison.Ordinal))
        .Where(n => !n.Contains('/'))
        .Distinct().Order(StringComparer.Ordinal);

    private IEnumerable<string> Paths(string word, bool sudo)
    {
        var slash = word.LastIndexOf('/');
        var directory = slash < 0 ? "." : slash == 0 ? "/" : word[..slash];
        var stem = word[(slash + 1)..];
        // Root's view only for someone whose sudo rules would let them look.
        var user = sudo && _machine.MaySudo(SimMachine.Learner, "/usr/bin/ls") ? "root" : SimMachine.Learner;
        return _commands.Listable(directory, user)
            .Where(e => stem.StartsWith('.') || !e.Name.StartsWith('.'))
            .Select(e => word[..(slash + 1)] + e.Name + (e.IsDirectory ? "/" : ""));
    }

    private static string Common(List<string> matches) =>
        matches.Aggregate((a, b) => a[..a.Zip(b).TakeWhile(p => p.First == p.Second).Count()]);

    /// <summary>The text Tab would add at the end of the line, or nothing.</summary>
    private string Suggestion()
    {
        if (!Suggest() || _cursor != _line.Length || _line.Length == 0) return "";
        var line = _line.ToString();
        string ghost;
        lock (_machine.Gate)
        {
            var (word, matches) = Completions(line);
            // With several matches Tab fills what they share, as bash does, so only that is shown.
            if (matches.Count > 1) ghost = Common(matches)[word.Length..];
            else if (_history.LastOrDefault(h => h.Length > line.Length && h.StartsWith(line, StringComparison.Ordinal)) is { } earlier) ghost = earlier[line.Length..];
            else ghost = matches.Count == 1 ? matches[0][word.Length..] : "";
        }
        // One that would run onto the next row is not shown: the cursor could not be put back.
        return PromptWidth() + line.Length + ghost.Length < _columns ? ghost : "";
    }

    /// <summary>Draws the suggestion after the cursor, which is at the end of the line, and steps back over it.</summary>
    private string Ghost() => Suggestion() is { Length: > 0 } ghost ? $"\x1b[90m{ghost}\x1b[0m\x1b[{ghost.Length}D" : "";

    /// <summary>Removes a suggestion before the line is left behind.</summary>
    private void ClearGhost()
    {
        if (Suggest() && _cursor == _line.Length) _output("\x1b[K");
    }

    private void Complete()
    {
        List<string> matches;
        string word;
        lock (_machine.Gate) (word, matches) = Completions(_line.ToString(0, _cursor));
        // What is shown faintly is what Tab takes.
        if (matches.Count <= 1 && Suggestion() is { Length: > 0 } shown)
        {
            Insert(shown);
            return;
        }
        if (matches.Count == 0) return;
        var common = Common(matches);
        if (common.Length > word.Length) Insert(common[word.Length..]);
        else if (matches.Count > 1)
        {
            ClearGhost();
            _output("\r\n" + string.Join("  ", matches) + "\r\n");
            Redraw();
        }
    }

    private void Insert(string text)
    {
        _line.Insert(_cursor, text);
        _cursor += text.Length;
        Redraw();
    }
}
