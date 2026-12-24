using System.Text;

namespace Veyra.Labs.Simulated;

/// <summary>Variables the learner sets, and $( ) or backquotes, which stand for what a command prints.</summary>
public sealed partial class SimCommands
{
    // A substitution is SubMark or QuotedSubMark (inside quotes, so not split into words), the command, then SubEnd.
    // FieldBreak marks where unquoted output is split.
    private const char SubMark = '\u000E', QuotedSubMark = '\u000F', SubEnd = '\u0010', FieldBreak = '\u0011';

    private readonly Dictionary<string, string> _variables = new(StringComparer.Ordinal);
    private readonly HashSet<string> _exported = new(StringComparer.Ordinal);
    private int _substitutions;
    private readonly StringBuilder _substitutionErrors = new();

    /// <summary>Reads $(command) or `command` at line[i], leaving i on its last character.</summary>
    private static string? Substitution(string line, ref int i, bool quoted)
    {
        var mark = quoted ? QuotedSubMark : SubMark;
        if (line[i] == '`')
        {
            var close = line.IndexOf('`', i + 1);
            if (close < 0) return null;
            var inner = line[(i + 1)..close];
            i = close;
            return $"{mark}{inner}{SubEnd}";
        }
        // $(( )) is arithmetic, which is left as typed.
        if (i + 2 >= line.Length || line[i + 1] != '(' || line[i + 2] == '(') return null;
        var depth = 0;
        for (var at = i + 1; at < line.Length; at++)
        {
            var c = line[at];
            if (c == '\\') at++;
            else if (c is '\'' or '"')
            {
                var end = line.IndexOf(c, at + 1);
                if (end < 0) return null;
                at = end;
            }
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0)
            {
                var inner = line[(i + 2)..at];
                i = at;
                return $"{mark}{inner}{SubEnd}";
            }
        }
        return null;
    }

    /// <summary>The word with each substitution replaced by what its command printed.</summary>
    private string Substitute(string word, string user, bool split)
    {
        var result = new StringBuilder();
        for (var i = 0; i < word.Length; i++)
        {
            if (word[i] is not (SubMark or QuotedSubMark)) { result.Append(word[i]); continue; }
            var end = word.IndexOf(SubEnd, i + 1);
            var text = Capture(word[(i + 1)..end], user);
            if (word[i] == SubMark && split)
                foreach (var c in text) result.Append(c is ' ' or '\t' or '\n' ? FieldBreak : c);
            else result.Append(text);
            i = end;
        }
        return result.ToString();
    }

    private string Capture(string command, string user)
    {
        if (_substitutions >= 4) return "";
        _substitutions++;
        var (cwd, previous, terminal) = (Cwd, _previous, _toTerminal);
        _toTerminal = false;
        var result = Interpret(command, user);
        (Cwd, _previous, _toTerminal) = (cwd, previous, terminal);
        _substitutions--;
        _substitutionErrors.Append(result.Error);
        return result.Output.TrimEnd('\n');
    }

    /// <summary>The name in "NAME=value", or null when the word is no assignment.</summary>
    private static string? Assigned(string word)
    {
        var equals = word.IndexOf('=');
        if (equals <= 0 || char.IsAsciiDigit(word[0])) return null;
        var name = word[..equals];
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? name : null;
    }

    private Result Export(List<string> args)
    {
        foreach (var arg in args)
        {
            var name = Assigned(arg) ?? arg;
            if (Assigned(name + "=") is null) return Fail($"bash: export: `{arg}': not a valid identifier");
            if (Assigned(arg) is not null) _variables[name] = arg[(name.Length + 1)..];
            _exported.Add(name);
        }
        return new Result(args.Count > 0 ? "" : Join(_exported.Order(StringComparer.Ordinal).Select(n => $"declare -x {n}=\"{_variables.GetValueOrDefault(n, "")}\"")));
    }

    private Result Unset(List<string> args)
    {
        foreach (var name in args)
        {
            _variables.Remove(name);
            _exported.Remove(name);
        }
        return new Result("");
    }
}
