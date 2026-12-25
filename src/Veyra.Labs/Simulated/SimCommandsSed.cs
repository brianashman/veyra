using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Simulated;

/// <summary>sed with the commands people type: s, d, p and q, with line, $ and pattern addresses.</summary>
public sealed partial class SimCommands
{
    private sealed record SedAddress(int Line, bool Last, Regex? Pattern);

    private sealed class SedStep
    {
        public SedAddress? From, To;
        public bool Negated, Inside, Global, Print;
        public char Command;
        public Regex? Find;
        public string Replacement = "";
        public int Nth = 1;
        // For "{": where its "}" stands.
        public int End;
    }

    private Result Sed(List<string> args, string stdin, string user)
    {
        bool quiet = false, extended = false, inPlace = false;
        var scripts = new List<string>();
        var files = new List<string>();
        string? backup = null;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is "-n" or "--quiet" or "--silent") quiet = true;
            else if (a is "-E" or "-r" or "--regexp-extended") extended = true;
            else if (a.StartsWith("-i", StringComparison.Ordinal)) { inPlace = true; backup = a.Length > 2 ? a[2..] : null; }
            else if (a == "-e" && i + 1 < args.Count) scripts.Add(args[++i]);
            else if (a is "-ne" or "-nE") { quiet = true; if (a == "-nE") extended = true; else if (i + 1 < args.Count) scripts.Add(args[++i]); }
            else if (a.Length > 1 && a[0] == '-') return Fail($"sed: invalid option -- '{a.TrimStart('-')[..1]}'");
            else files.Add(a);
        }
        if (scripts.Count == 0)
        {
            if (files.Count == 0) return Fail("sed: no script given");
            scripts.Add(files[0]);
            files.RemoveAt(0);
        }

        var (steps, problem) = SedParse(string.Join('\n', scripts), extended);
        if (problem is not null) return Fail($"sed: -e expression #1, {problem}");

        if (files.Count == 0) return new Result(SedRun(steps, Lines(stdin), quiet));
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var code = 0;
        // Line numbers and $ run on across the files, unless each is edited where it is.
        var all = new List<string>();
        foreach (var name in files)
        {
            var path = Full(name);
            var (content, error) = Read(path, user);
            if (error is not null) { errors.Append($"sed: can't read {name}: {error}\n"); code = 2; continue; }
            if (!inPlace) { all.AddRange(Lines(content!)); continue; }
            foreach (var step in steps) step.Inside = false;
            var edited = SedRun(steps, Lines(content!), quiet);
            if (backup is not null && Write(path + backup, content!, user) is { } no) return Fail($"sed: cannot rename {name}: {no}", 4);
            if (Write(path, edited, user) is { } why) return Fail($"sed: couldn't edit {name}: {why}", 4);
        }
        if (!inPlace) output.Append(SedRun(steps, all, quiet));
        return new Result(output.ToString(), code, errors.ToString());
    }

    private static string SedRun(List<SedStep> steps, List<string> lines, bool quiet)
    {
        var output = new StringBuilder();
        for (var n = 0; n < lines.Count; n++)
        {
            var line = lines[n];
            bool deleted = false, quit = false;
            for (var at = 0; at < steps.Count; at++)
            {
                var step = steps[at];
                if (step.Command == '}') continue;
                if (SedSelects(step, line, n + 1, n == lines.Count - 1) == step.Negated)
                {
                    if (step.Command == '{') at = step.End;
                    continue;
                }
                switch (step.Command)
                {
                    case 'd': deleted = true; break;
                    case 'p': output.Append(line).Append('\n'); break;
                    case 'q': quit = true; break;
                    case 's':
                        var seen = 0;
                        var changed = false;
                        line = step.Find!.Replace(line, m =>
                        {
                            seen++;
                            if (seen < step.Nth || (seen > step.Nth && !step.Global)) return m.Value;
                            changed = true;
                            return m.Result(step.Replacement);
                        });
                        if (changed && step.Print) output.Append(line).Append('\n');
                        break;
                }
                if (deleted || quit) break;
            }
            if (!deleted && !quiet) output.Append(line).Append('\n');
            if (quit) break;
        }
        return output.ToString();
    }

    private static bool SedSelects(SedStep step, string line, int number, bool last)
    {
        bool Is(SedAddress a) => a.Pattern?.IsMatch(line) ?? (a.Last ? last : a.Line == number);
        if (step.From is null) return true;
        if (step.To is null) return Is(step.From);
        if (step.Inside)
        {
            // A range ends on the line that matches its second address, or at once if that line number has gone by.
            if (step.To is { Pattern: null, Last: false } to && number >= to.Line) step.Inside = false;
            else if (Is(step.To)) step.Inside = false;
            return true;
        }
        if (!Is(step.From)) return false;
        step.Inside = !(step.To is { Pattern: null, Last: false } end && end.Line <= number);
        return true;
    }

    private static (List<SedStep> Steps, string? Problem) SedParse(string script, bool extended)
    {
        var steps = new List<SedStep>();
        var open = new Stack<SedStep>();
        var i = 0;
        string At(string what) => $"char {i.ToString(CultureInfo.InvariantCulture)}: {what}";
        void Spaces() { while (i < script.Length && script[i] is ' ' or '\t') i++; }

        // Reads up to the next delimiter that has no backslash before it, leaving i after it.
        string? Until(char delimiter)
        {
            var text = new StringBuilder();
            while (i < script.Length)
            {
                var c = script[i++];
                if (c == delimiter) return text.ToString();
                if (c == '\\' && i < script.Length)
                {
                    if (script[i] != delimiter) text.Append(c);
                    c = script[i++];
                }
                text.Append(c);
            }
            return null;
        }

        Regex? Compile(string pattern, bool anyCase)
        {
            try
            {
                return new Regex(extended ? pattern : BasicToExtended(pattern), anyCase ? RegexOptions.IgnoreCase : RegexOptions.None, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException) { return null; }
        }

        SedAddress? Address()
        {
            if (i >= script.Length) return null;
            if (script[i] == '$') { i++; return new(0, true, null); }
            if (char.IsAsciiDigit(script[i]))
            {
                var start = i;
                while (i < script.Length && char.IsAsciiDigit(script[i])) i++;
                return int.TryParse(script[start..i], NumberStyles.None, CultureInfo.InvariantCulture, out var line) ? new(line, false, null) : null;
            }
            if (script[i] != '/') return null;
            i++;
            return Until('/') is { } pattern && Compile(pattern, false) is { } regex ? new(0, false, regex) : null;
        }

        while (true)
        {
            while (i < script.Length && script[i] is ' ' or '\t' or ';' or '\n') i++;
            if (i >= script.Length) break;
            var step = new SedStep { From = Address() };
            if (step.From is not null && i < script.Length && script[i] == ',')
            {
                i++;
                step.To = Address();
                if (step.To is null) return (steps, At("unexpected `,'"));
            }
            Spaces();
            if (i < script.Length && script[i] == '!') { step.Negated = true; i++; Spaces(); }
            if (i >= script.Length) return (steps, At("missing command"));
            step.Command = script[i++];
            if (step.Command == '{')
            {
                open.Push(step);
                steps.Add(step);
                continue;
            }
            if (step.Command == '}')
            {
                if (step.From is not null || !open.TryPop(out var block)) return (steps, At("unexpected `}'"));
                block.End = steps.Count;
            }
            if (step.Command == 's')
            {
                if (i >= script.Length || script[i] is '\n' or '\\') return (steps, At("unterminated `s' command"));
                var delimiter = script[i++];
                if (Until(delimiter) is not { } find || Until(delimiter) is not { } with) return (steps, At("unterminated `s' command"));
                var anyCase = false;
                while (i < script.Length && script[i] is not (';' or '\n' or ' ' or '}'))
                {
                    var flag = script[i++];
                    if (flag == 'g') step.Global = true;
                    else if (flag == 'p') step.Print = true;
                    else if (flag is 'i' or 'I') anyCase = true;
                    else if (flag is >= '1' and <= '9') step.Nth = flag - '0';
                    else return (steps, At("unknown option to `s'"));
                }
                if (Compile(find, anyCase) is not { } regex) return (steps, At("Unmatched ( or \\("));
                step.Find = regex;
                step.Replacement = SedReplacement(with);
            }
            else if (step.Command is not ('d' or 'p' or 'q' or '}'))
                return (steps, At($"unknown command: `{step.Command}'"));
            Spaces();
            if (i < script.Length && script[i] is not (';' or '\n' or '}')) return (steps, At("extra characters after command"));
            steps.Add(step);
        }
        if (open.Count > 0) return (steps, At("unmatched `{'"));
        return (steps, steps.Count == 0 ? At("no previous regular expression") : null);
    }

    /// <summary>A basic regular expression, where ( ) { } + ? | are plain letters until a backslash makes them special.</summary>
    private static string BasicToExtended(string pattern)
    {
        var result = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '\\' && i + 1 < pattern.Length)
            {
                var next = pattern[++i];
                if (next is not ('(' or ')' or '{' or '}' or '+' or '?' or '|')) result.Append('\\');
                result.Append(next);
            }
            else if (c == '[')
            {
                // What stands in a bracket is left as it is.
                var end = pattern.IndexOf(']', Math.Min(i + 2, pattern.Length));
                if (end < 0) { result.Append(c); continue; }
                result.Append(pattern, i, end - i + 1);
                i = end;
            }
            else
            {
                if (c is '(' or ')' or '{' or '}' or '+' or '?' or '|') result.Append('\\');
                result.Append(c);
            }
        }
        return result.ToString();
    }
}
