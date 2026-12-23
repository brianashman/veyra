using System.Text;

namespace Veyra.Labs.Simulated;

public sealed class SimulatedLab : ILab
{
    public SimMachine Machine { get; } = new();
    /// <summary>Called after anything the learner does that may have changed the machine.</summary>
    public Action? Changed { get; set; }

    public Task<string[]> RunChecksAsync(IReadOnlyList<string> commands, CancellationToken cancel) =>
        Task.FromResult(commands.Select(c => new SimCommands(Copy()) { Interactive = false }.Run(c, "root").Output).ToArray());

    // Checks look at a copy, so that running them leaves no trace for the learner to trip over.
    private SimMachine Copy()
    {
        var copy = new SimMachine();
        lock (Machine.Gate) copy.Import(Machine.Export());
        return copy;
    }

    public Task<ITerminalSession> OpenTerminalAsync(int columns, int rows, Action<string> output, Action closed, CancellationToken cancel) =>
        Task.FromResult<ITerminalSession>(new SimTerminal(Machine, columns, rows, output, closed, Changed));
}

/// <summary>Line editing, history, tab completion and a small nano for the simulated shell.</summary>
public sealed class SimTerminal : ITerminalSession
{
    private readonly SimCommands _commands;
    private readonly Action<string> _output;
    private readonly Action _closed;
    private readonly Action? _changed;
    private readonly StringBuilder _line = new();
    private readonly List<string> _history = [];
    private readonly Lock _gate = new();
    private int _cursor;
    private int _historyAt;
    private int _columns;
    private int _rows;
    private Editor? _editor;
    private bool _done;
    private char _previous;

    public SimTerminal(SimMachine machine, int columns, int rows, Action<string> output, Action closed, Action? changed = null)
    {
        _changed = changed;
        _commands = new SimCommands(machine);
        (_columns, _rows, _output, _closed) = (columns, rows, output, closed);
        _output("\x1b[33mSimulated server.\x1b[0m This is not a real machine. Type \x1b[1mhelp\x1b[0m to see what works.\r\n\r\n" + Prompt());
    }

    private string Prompt()
    {
        var home = $"/home/{SimMachine.Learner}";
        var cwd = _commands.Cwd.StartsWith(home) ? "~" + _commands.Cwd[home.Length..] : _commands.Cwd;
        return $"\x1b[1;32m{SimMachine.Learner}@{SimMachine.HostName}\x1b[0m:\x1b[1;34m{cwd}\x1b[0m$ ";
    }

    public void Resize(int columns, int rows)
    {
        lock (_gate)
        {
            (_columns, _rows) = (columns, rows);
            _editor?.Draw();
        }
    }

    public void Write(string data)
    {
        lock (_gate)
        {
            for (var i = 0; i < data.Length && !_done; i++)
            {
                var c = data[i];
                var key = c.ToString();
                if (c == '\x1b' && i + 2 < data.Length && data[i + 1] is '[' or 'O')
                {
                    var end = i + 2;
                    while (end < data.Length - 1 && !(char.IsLetter(data[end]) || data[end] == '~')) end++;
                    key = data[i..(end + 1)];
                    i = end;
                }
                // Pasted text can use CRLF; treat it as one Enter.
                if (c == '\n' && _previous == '\r') { _previous = c; continue; }
                _previous = c;
                if (_editor is not null) _editor.Key(key);
                else Key(key);
            }
        }
    }

    private void Key(string key)
    {
        switch (key)
        {
            case "\r" or "\n": Submit(); break;
            case "\x7f" or "\b":
                if (_cursor > 0) { _line.Remove(--_cursor, 1); Redraw(); }
                break;
            case "\x1b[3~":
                if (_cursor < _line.Length) { _line.Remove(_cursor, 1); Redraw(); }
                break;
            case "\x1b[D": if (_cursor > 0) { _cursor--; Redraw(); } break;
            case "\x1b[C": if (_cursor < _line.Length) { _cursor++; Redraw(); } break;
            case "\x1b[H" or "\x01": _cursor = 0; Redraw(); break;
            case "\x1b[F" or "\x05": _cursor = _line.Length; Redraw(); break;
            case "\x1b[A": Recall(_historyAt - 1); break;
            case "\x1b[B": Recall(_historyAt + 1); break;
            case "\x03": _line.Clear(); _cursor = 0; _output("^C\r\n" + Prompt()); break;
            case "\x0c": _output("\x1b[2J\x1b[H"); Redraw(); break;
            case "\x15": _line.Remove(0, _cursor); _cursor = 0; Redraw(); break;
            case "\t": Complete(); break;
            default:
                if (key.Length == 1 && !char.IsControl(key[0]) && _line.Length < 1000)
                {
                    _line.Insert(_cursor++, key);
                    if (_cursor == _line.Length) _output(key);
                    else Redraw();
                }
                break;
        }
    }

    private void Redraw()
    {
        var back = _line.Length - _cursor;
        _output("\r" + Prompt() + _line + "\x1b[K" + (back > 0 ? $"\x1b[{back}D" : ""));
    }

    private void Recall(int index)
    {
        if (index < 0 || index > _history.Count) return;
        _historyAt = index;
        _line.Clear().Append(index == _history.Count ? "" : _history[index]);
        _cursor = _line.Length;
        Redraw();
    }

    private void Complete()
    {
        var before = _line.ToString(0, _cursor);
        var start = before.LastIndexOf(' ') + 1;
        var word = before[start..];
        IEnumerable<string> candidates;
        if (start == 0) candidates = SimCommands.AllNames.Where(n => n.StartsWith(word));
        else if (before.Contains("systemctl ") || before.EndsWith("-u " + word))
            candidates = new[] { "veyra-inventory", "veyra-backup.timer", "veyra-backup.service", "status", "start", "stop", "restart", "enable", "disable" }.Where(n => word.Length > 0 && n.StartsWith(word));
        else
        {
            var slash = word.LastIndexOf('/');
            var directory = slash < 0 ? "." : slash == 0 ? "/" : word[..slash];
            var stem = word[(slash + 1)..];
            candidates = _commands.Children(_commands.Full(directory))
                .Select(p => p[(p.LastIndexOf('/') + 1)..]).Where(n => n.StartsWith(stem, StringComparison.Ordinal))
                .Select(n => word[..(slash + 1)] + n);
        }
        var matches = candidates.ToList();
        if (matches.Count == 0) return;
        var common = matches.Aggregate((a, b) => a[..a.Zip(b).TakeWhile(p => p.First == p.Second).Count()]);
        if (common.Length > word.Length)
        {
            _line.Insert(_cursor, common[word.Length..]);
            _cursor += common.Length - word.Length;
            Redraw();
        }
        else if (matches.Count > 1)
        {
            _output("\r\n" + string.Join("  ", matches) + "\r\n");
            Redraw();
        }
    }

    private void Submit()
    {
        var line = _line.ToString().Trim();
        _line.Clear();
        _cursor = 0;
        _output("\r\n");
        if (line.Length > 0) _history.Add(line);
        _historyAt = _history.Count;

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sudo = words.Length > 0 && words[0] == "sudo";
        var rest = words.Skip(sudo ? 1 : 0).ToArray();
        if (rest is ["nano" or "vim" or "vi", var file])
        {
            var user = sudo ? "root" : SimMachine.Learner;
            var path = _commands.Full(file);
            var (content, error) = _commands.Read(path, user);
            if (error is not null and not "No such file or directory") { _output($"nano: {file}: {error}\r\n{Prompt()}"); return; }
            _editor = new Editor(this, path, user, content ?? "");
            _editor.Draw();
            return;
        }
        switch (line)
        {
            case "exit" or "logout":
                _done = true;
                _output("logout\r\n");
                _closed();
                return;
            case "clear": _output("\x1b[2J\x1b[3J\x1b[H" + Prompt()); return;
            case "history":
                _output(string.Concat(_history.Select((h, n) => $"{n + 1,5}  {h}\r\n")) + Prompt());
                return;
        }
        var result = _commands.Run(line);
        _changed?.Invoke();
        _output((result.Output + result.Error).Replace("\n", "\r\n") + Prompt());
    }

    public void Dispose() => _done = true;

    /// <summary>A minimal full-screen editor: arrows move, ^O saves, ^X leaves.</summary>
    private sealed class Editor
    {
        private readonly SimTerminal _terminal;
        private readonly string _path;
        private readonly string _user;
        private readonly List<StringBuilder> _lines;
        private int _row, _column, _top;
        private bool _dirty, _confirmExit;
        private string _status = "";

        public Editor(SimTerminal terminal, string path, string user, string content)
        {
            (_terminal, _path, _user) = (terminal, path, user);
            _lines = content.TrimEnd('\n').Split('\n').Select(l => new StringBuilder(l)).ToList();
        }

        public void Key(string key)
        {
            var line = _lines[_row];
            if (_confirmExit)
            {
                if (key is "y" or "Y") { if (Save()) { Leave(); return; } _confirmExit = false; }
                else if (key is "n" or "N") { Leave(); return; }
                else if (key == "\x03") _confirmExit = false;
                Draw();
                return;
            }
            _status = "";
            switch (key)
            {
                case "\x18": if (!_dirty) { Leave(); return; } _confirmExit = true; break;
                case "\x0f" or "\x13": Save(); break;
                case "\x1b[A": _row = Math.Max(0, _row - 1); break;
                case "\x1b[B": _row = Math.Min(_lines.Count - 1, _row + 1); break;
                case "\x1b[D":
                    if (_column > 0) _column--;
                    else if (_row > 0) { _row--; _column = _lines[_row].Length; }
                    break;
                case "\x1b[C":
                    if (_column < line.Length) _column++;
                    else if (_row < _lines.Count - 1) { _row++; _column = 0; }
                    break;
                case "\x1b[H" or "\x01": _column = 0; break;
                case "\x1b[F" or "\x05": _column = line.Length; break;
                case "\r" or "\n":
                    _lines.Insert(_row + 1, new StringBuilder(line.ToString(_column, line.Length - _column)));
                    line.Length = _column;
                    _row++; _column = 0; _dirty = true;
                    break;
                case "\x7f" or "\b":
                    if (_column > 0) { line.Remove(--_column, 1); _dirty = true; }
                    else if (_row > 0)
                    {
                        _column = _lines[_row - 1].Length;
                        _lines[_row - 1].Append(line);
                        _lines.RemoveAt(_row--);
                        _dirty = true;
                    }
                    break;
                case "\x1b[3~":
                    if (_column < line.Length) { line.Remove(_column, 1); _dirty = true; }
                    break;
                default:
                    if (key == "\t" || (key.Length == 1 && !char.IsControl(key[0]))) { line.Insert(_column++, key == "\t" ? " " : key); _dirty = true; }
                    break;
            }
            _column = Math.Min(_column, _lines[_row].Length);
            Draw();
        }

        private bool Save()
        {
            var error = _terminal._commands.Write(_path, string.Join('\n', _lines) + "\n", _user);
            _status = error is null ? $"[ Wrote {_lines.Count} lines ]" : $"[ Error writing {_path}: {error} ]";
            if (error is null) _dirty = false;
            _terminal._changed?.Invoke();
            return error is null;
        }

        private void Leave()
        {
            _terminal._editor = null;
            _terminal._output("\x1b[?1049l" + _terminal.Prompt());
        }

        public void Draw()
        {
            var height = Math.Max(3, _terminal._rows - 3);
            var width = Math.Max(20, _terminal._columns);
            if (_row < _top) _top = _row;
            if (_row >= _top + height) _top = _row - height + 1;
            var left = Math.Max(0, _column - width + 1);
            var screen = new StringBuilder("\x1b[?1049h\x1b[2J\x1b[H");
            screen.Append($"\x1b[7m nano  {_path}{(_dirty ? "  (modified)" : "")} \x1b[0m\r\n");
            foreach (var line in _lines.Skip(_top).Take(height))
            {
                var text = line.ToString();
                if (text.Length > left) screen.Append(text.AsSpan(left, Math.Min(width, text.Length - left)));
                screen.Append("\r\n");
            }
            screen.Append($"\x1b[{height + 2};1H{(_confirmExit ? "Save modified buffer? (y/n, ^C cancels)" : _status)}");
            screen.Append($"\x1b[{height + 3};1H\x1b[7m^O\x1b[0m Save   \x1b[7m^X\x1b[0m Exit");
            screen.Append($"\x1b[{_row - _top + 2};{_column - left + 1}H");
            _terminal._output(screen.ToString());
        }
    }
}
