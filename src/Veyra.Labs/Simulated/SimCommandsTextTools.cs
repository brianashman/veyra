using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Simulated;

public sealed partial class SimCommands
{
    private static readonly string[] TextNames = ["awk", "column", "cut", "find", "nl", "rev", "sort", "tac", "tr", "uniq", "wc"];

    private Result? TextTools(string command, List<string> args, string stdin, string user) => command switch
    {
        "wc" => Wc(args, stdin, user),
        "sort" => Sort(args, stdin, user),
        "uniq" => Uniq(args, stdin, user),
        "cut" => Cut(args, stdin, user),
        "tr" => Tr(args, stdin),
        "find" => Find(args, user),
        "awk" => Awk(args, stdin, user),
        "nl" => Nl(args, stdin, user),
        "tac" => Filter(args, stdin, user, n => $"tac: failed to open '{n}' for reading", l => l.AsEnumerable().Reverse()),
        "rev" => Filter(args, stdin, user, n => $"rev: cannot open {n}", l => l.Select(s => new string(s.Reverse().ToArray()))),
        "column" => Column(args, stdin, user),
        _ => null,
    };

    private static Result BadOption(string tool, char option, int code = 1) =>
        Fail($"{tool}: invalid option -- '{option}'\nTry '{tool} --help' for more information.", code);

    /// <summary>The text of every named file ('-' or none means standard input), with one error line per unreadable file.</summary>
    private Result Input(List<string> files, string stdin, string user, Func<string, string> prefix, int failCode = 1)
    {
        if (files.Count == 0) return new Result(stdin);
        var output = new StringBuilder();
        var errors = new StringBuilder();
        foreach (var name in files)
        {
            var (content, error) = name == "-" ? (stdin, null) : Read(Full(name), user);
            if (error is null) output.Append(content);
            else errors.Append($"{prefix(name)}: {error}\n");
        }
        return new Result(output.ToString(), errors.Length > 0 ? failCode : 0, errors.ToString());
    }

    private Result Filter(List<string> files, string stdin, string user, Func<string, string> prefix, Func<List<string>, IEnumerable<string>> change)
    {
        var source = Input(files, stdin, user, prefix);
        return source with { Output = Join(change(Lines(source.Output))) };
    }

    // ---- head, tail, grep ----------------------------------------------------------------------

    private Result HeadTail(string command, List<string> args, string stdin, string user)
    {
        var head = command == "head";
        var spec = "10";
        var bytes = false;
        bool? headers = null;
        var files = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is "-n" or "-c" or "--lines" or "--bytes")
            {
                if (i + 1 >= args.Count) return Fail($"{command}: option requires an argument -- '{(a is "-c" or "--bytes" ? 'c' : 'n')}'\nTry '{command} --help' for more information.");
                bytes = a is "-c" or "--bytes";
                spec = args[++i];
            }
            else if (a.StartsWith("--lines=", StringComparison.Ordinal)) spec = a[8..];
            else if (a.StartsWith("--bytes=", StringComparison.Ordinal)) (bytes, spec) = (true, a[8..]);
            else if (a is "-q" or "--quiet" or "--silent") headers = false;
            else if (a is "-v" or "--verbose") headers = true;
            // Following a file never ends on a real server; here it shows what is there now.
            else if (!head && a is "-f" or "-F" or "--follow") continue;
            else if (a.StartsWith("-n", StringComparison.Ordinal) || a.StartsWith("-c", StringComparison.Ordinal)) { bytes = a[1] == 'c'; spec = a[2..]; }
            else if (a.Length > 1 && a[0] == '-' && char.IsAsciiDigit(a[1])) spec = a[1..];
            else if (a.Length > 1 && a[0] == '-') return Fail($"{command}: invalid option -- '{a[1]}'\nTry '{command} --help' for more information.");
            else files.Add(a);
        }
        var sign = spec.Length > 0 && spec[0] is '+' or '-' ? spec[0] : ' ';
        if (!int.TryParse(sign == ' ' ? spec : spec[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            return Fail($"{command}: invalid number of {(bytes ? "bytes" : "lines")}: ‘{spec}’");
        IEnumerable<T> Take<T>(IReadOnlyCollection<T> all) =>
            head ? sign == '-' ? all.SkipLast(count) : all.Take(count)
                 : sign == '+' ? all.Skip(Math.Max(0, count - 1)) : all.TakeLast(count);
        string Cut(string text)
        {
            if (bytes) return Encoding.UTF8.GetString(Take(Encoding.UTF8.GetBytes(text)).ToArray());
            var lines = Lines(text);
            var kept = Join(Take(lines));
            // A last line with no newline keeps having none.
            return !text.EndsWith('\n') && kept.Length > 0 && (head ? Take(lines).Count() == lines.Count : true) ? kept[..^1] : kept;
        }
        if (files.Count == 0) return new Result(Cut(stdin));
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var titled = headers ?? files.Count > 1;
        foreach (var name in files)
        {
            var (content, error) = name == "-" ? (stdin, null) : Read(Full(name), user);
            if (error is not null)
            {
                errors.Append(error == "Is a directory" ? $"{command}: error reading '{name}': Is a directory\n" : $"{command}: cannot open '{name}' for reading: {error}\n");
                continue;
            }
            if (titled) output.Append(output.Length > 0 ? "\n" : "").Append($"==> {(name == "-" ? "standard input" : name)} <==\n");
            output.Append(Cut(content!));
        }
        return new Result(output.ToString(), errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    private Result Cat(List<string> args, string stdin, string user)
    {
        bool number = false, nonBlank = false, ends = false, tabs = false, squeeze = false, show = false;
        var files = new List<string>();
        foreach (var a in args)
        {
            if (a.Length > 1 && a[0] == '-' && a[1] != '-')
            {
                foreach (var c in a[1..])
                    switch (c)
                    {
                        case 'n': number = true; break;
                        case 'b': nonBlank = true; break;
                        case 'E': ends = true; break;
                        case 'T': tabs = true; break;
                        case 's': squeeze = true; break;
                        case 'v': show = true; break;
                        case 'A': (show, ends, tabs) = (true, true, true); break;
                        case 'e': (show, ends) = (true, true); break;
                        case 't': (show, tabs) = (true, true); break;
                        case 'u': break;
                        default: return Fail($"cat: invalid option -- '{c}'\nTry 'cat --help' for more information.");
                    }
            }
            else if (a is "--number") number = true;
            else if (a is "--number-nonblank") nonBlank = true;
            else if (a is "--show-all") (show, ends, tabs) = (true, true, true);
            else if (a is "--squeeze-blank") squeeze = true;
            else files.Add(a);
        }
        var source = files.Count == 0 ? new Result(stdin) : ReadAll(files.Select(f => f).ToList(), user, "cat", stdin);
        if (!(number || nonBlank || ends || tabs || squeeze || show)) return source;
        var text = new StringBuilder();
        var counter = 0;
        var blank = false;
        var content = source.Output;
        var lines = content.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var last = i == lines.Length - 1;
            if (last && lines[i].Length == 0) break;
            var line = lines[i];
            if (squeeze && line.Length == 0 && blank) continue;
            blank = line.Length == 0;
            if (show) line = string.Concat(line.Select(c => c < ' ' && c != '\t' ? "^" + (char)(c + 64) : c == '\x7f' ? "^?" : c.ToString()));
            if (tabs) line = line.Replace("\t", "^I");
            if (nonBlank ? line.Length > 0 : number) text.Append($"{++counter,6}\t");
            text.Append(line);
            if (!last) text.Append(ends ? "$\n" : "\n");
        }
        return source with { Output = text.ToString() };
    }

    private Result GrepCommand(List<string> args, string stdin, string user)
    {
        const string Usage = "Usage: grep [OPTION]... PATTERNS [FILE]...\nTry 'grep --help' for more information.";
        var options = new HashSet<char>();
        var patterns = new List<string>();
        var operands = new List<string>();
        int after = 0, before = 0;
        var limit = int.MaxValue;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "--") { operands.AddRange(args.Skip(i + 1)); break; }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var (name, value) = a.Contains('=') ? (a[..a.IndexOf('=')], a[(a.IndexOf('=') + 1)..]) : (a, null);
                var letter = name switch
                {
                    "--ignore-case" => 'i', "--invert-match" => 'v', "--count" => 'c', "--line-number" => 'n', "--recursive" => 'r',
                    "--extended-regexp" => 'E', "--fixed-strings" => 'F', "--word-regexp" => 'w', "--line-regexp" => 'x', "--quiet" or "--silent" => 'q',
                    "--files-with-matches" => 'l', "--files-without-match" => 'L', "--only-matching" => 'o', "--with-filename" => 'H',
                    "--no-filename" => 'h', "--no-messages" => 's', "--color" or "--colour" => ' ', "--regexp" => 'e', _ => '?',
                };
                if (letter == '?') return Fail($"grep: unrecognized option '{a}'\n{Usage}", 2);
                if (letter == 'e') patterns.Add(value ?? (i + 1 < args.Count ? args[++i] : ""));
                else if (letter != ' ') options.Add(letter);
                continue;
            }
            if (a.Length < 2 || a[0] != '-') { operands.Add(a); continue; }
            for (var j = 1; j < a.Length; j++)
            {
                var o = a[j];
                if (o is 'e' or 'A' or 'B' or 'C' or 'm')
                {
                    var value = j + 1 < a.Length ? a[(j + 1)..] : i + 1 < args.Count ? args[++i] : null;
                    if (value is null) return Fail($"grep: option requires an argument -- '{o}'\n{Usage}", 2);
                    if (o == 'e') patterns.Add(value);
                    else if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                        return Fail(o == 'm' ? $"grep: invalid max count" : $"grep: {value}: invalid context length argument", 2);
                    else if (o == 'A') after = n;
                    else if (o == 'B') before = n;
                    else if (o == 'C') after = before = n;
                    else limit = n;
                    break;
                }
                if (!"ivcnrREFwxqlLoHhsPGI".Contains(o)) return Fail($"grep: invalid option -- '{o}'\n{Usage}", 2);
                options.Add(o == 'R' ? 'r' : o);
            }
        }
        if (patterns.Count == 0)
        {
            if (operands.Count == 0) return Fail(Usage, 2);
            patterns.Add(operands[0]);
            operands.RemoveAt(0);
        }

        var recursive = options.Contains('r');
        var regexOptions = (options.Contains('i') ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.CultureInvariant;
        var tests = new List<Regex>();
        // Each pattern may itself hold several, one per line.
        foreach (var pattern in patterns.SelectMany(p => p.Split('\n')))
        {
            var problem = "";
            var source = options.Contains('F') ? Regex.Escape(pattern) : PosixRegex(pattern, extended: options.Contains('E'), out problem);
            if (source is null) return Fail($"grep: {problem}", 2);
            if (options.Contains('x')) source = $"^(?:{source})$";
            else if (options.Contains('w')) source = $@"(?<![\w])(?:{source})(?![\w])";
            try { tests.Add(new Regex(source, regexOptions, TimeSpan.FromMilliseconds(100))); }
            catch (ArgumentException) { return Fail("grep: Invalid regular expression", 2); }
        }

        var sources = new List<(string Name, string Content)>();
        var errors = new StringBuilder();
        var quietErrors = options.Contains('s');
        void Add(string name, string path)
        {
            var real = Follow(path);
            if (machine.Files.TryGetValue(real, out var dir) && dir.IsDirectory)
            {
                if (!recursive) { errors.Append($"grep: {name}: Is a directory\n"); return; }
                if (!Reachable(real, user) || !machine.Allows(dir, user, 5)) { errors.Append($"grep: {name}: Permission denied\n"); return; }
                foreach (var child in Children(real).ToList())
                    if (machine.Files[child].Link is null)
                        Add((name == "." && operands.Count == 0 ? "" : name.TrimEnd('/') + "/") + child[(child.LastIndexOf('/') + 1)..], child);
                return;
            }
            var (content, error) = Read(path, user);
            if (error is null) sources.Add((name, content!));
            else errors.Append($"grep: {name}: {error}\n");
        }
        if (operands.Count == 0 && recursive) Add(".", Full("."));
        else if (operands.Count == 0) sources.Add(("(standard input)", stdin));
        foreach (var name in operands)
        {
            if (name == "-") sources.Add(("(standard input)", stdin));
            else Add(name, Full(name));
        }
        var named = (operands.Count > 1 || recursive || options.Contains('H')) && !options.Contains('h');

        var output = new StringBuilder();
        var found = false;
        foreach (var (name, content) in sources)
        {
            var lines = Lines(content);
            var hits = new List<int>();
            for (var n = 0; n < lines.Count && hits.Count < limit; n++)
                if (tests.Any(t => t.IsMatch(lines[n])) != options.Contains('v')) hits.Add(n);
            found |= hits.Count > 0;
            if (options.Contains('q')) continue;
            if (options.Contains('l')) { if (hits.Count > 0) output.Append(name).Append('\n'); continue; }
            if (options.Contains('L')) { if (hits.Count == 0) output.Append(name).Append('\n'); continue; }
            if (options.Contains('c')) { output.Append(named ? name + ":" : "").Append(hits.Count).Append('\n'); continue; }
            var shown = new SortedSet<int>();
            foreach (var hit in hits)
                for (var n = Math.Max(0, hit - before); n <= Math.Min(lines.Count - 1, hit + after); n++) shown.Add(n);
            var last = -2;
            foreach (var n in shown)
            {
                if ((after > 0 || before > 0) && last >= 0 && n > last + 1) output.Append("--\n");
                last = n;
                var match = hits.Contains(n);
                var label = (named ? name + (match ? ":" : "-") : "") + (options.Contains('n') ? $"{n + 1}{(match ? ":" : "-")}" : "");
                if (options.Contains('o') && !options.Contains('v'))
                {
                    if (!match) continue;
                    foreach (var piece in Longest(tests, lines[n]))
                        output.Append(label).Append(piece).Append('\n');
                }
                else output.Append(label).Append(lines[n]).Append('\n');
            }
        }
        // grep -q stops at the first match, so an unreadable file after it does not count.
        var code = found && options.Contains('q') ? 0 : errors.Length > 0 ? 2 : found ? 0 : 1;
        return new Result(output.ToString(), code, quietErrors ? "" : errors.ToString());
    }

    /// <summary>
    /// A POSIX basic or extended regular expression, as GNU grep, sed and awk read it, turned into a .NET one.
    /// Returns null, with the reason, when GNU would refuse it.
    /// </summary>
    private static string? PosixRegex(string pattern, bool extended, out string problem)
    {
        problem = "";
        var result = new StringBuilder();
        var groups = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            var atStart = result.Length == 0 || result[^1] == '(' || result[^1] == '|' || (result.Length == 1 && result[0] == '^');
            if (c == '[')
            {
                var end = BracketEnd(pattern, i);
                if (end < 0) { problem = "Unmatched [, [^, [:, [., or [="; return null; }
                result.Append(Bracket(pattern[(i + 1)..end]));
                i = end;
                continue;
            }
            if (c == '\\' && i + 1 < pattern.Length)
            {
                var next = pattern[++i];
                if (!extended && next is '(' or ')' or '{' or '}' or '|' or '+' or '?')
                {
                    if (next == '(') groups++;
                    if (next == ')' && --groups < 0) { problem = "Unmatched ) or \\)"; return null; }
                    result.Append(next);
                }
                else if (next == '<') result.Append(@"\b(?=\w)");
                else if (next == '>') result.Append(@"\b(?<=\w)");
                else if (next is 'w' or 'W' or 's' or 'S' or 'b' or 'B' || char.IsAsciiDigit(next)) result.Append('\\').Append(next);
                else result.Append(Regex.Escape(next.ToString()));
                continue;
            }
            if (c == '^') { result.Append(extended || atStart ? "^" : @"\^"); continue; }
            if (c == '$') { result.Append(extended || i == pattern.Length - 1 || (!extended && pattern[(i + 1)..].StartsWith("\\)", StringComparison.Ordinal)) ? "$" : @"\$"); continue; }
            if (c == '*') { result.Append(atStart ? @"\*" : "*"); continue; }
            if (extended && c is '+' or '?' && atStart) { result.Append('\\').Append(c); continue; }
            if (extended && c == '(') groups++;
            if (extended && c == ')' && --groups < 0) { problem = "Unmatched ) or \\)"; return null; }
            if (extended && c is '(' or ')' or '|' or '+' or '?' or '{' or '}' or '.') { result.Append(c); continue; }
            result.Append(c == '.' ? "." : Regex.Escape(c.ToString()));
        }
        if (groups > 0) { problem = "Unmatched ( or \\("; return null; }
        return result.ToString();
    }

    private static int BracketEnd(string pattern, int open)
    {
        var i = open + 1;
        if (i < pattern.Length && pattern[i] == '^') i++;
        if (i < pattern.Length && pattern[i] == ']') i++;
        for (; i < pattern.Length; i++)
        {
            if (pattern[i] == '[' && i + 1 < pattern.Length && pattern[i + 1] is ':' or '.' or '=')
            {
                var close = pattern.IndexOf(pattern[i + 1] + "]", i + 2, StringComparison.Ordinal);
                if (close < 0) return -1;
                i = close + 1;
            }
            else if (pattern[i] == ']') return i;
        }
        return -1;
    }

    /// <summary>The inside of a POSIX bracket expression as a .NET character class.</summary>
    private static string Bracket(string inside)
    {
        var text = new StringBuilder("[");
        var i = 0;
        if (inside.StartsWith('^')) { text.Append('^'); i = 1; }
        for (; i < inside.Length; i++)
        {
            if (inside[i] == '[' && i + 1 < inside.Length && inside[i + 1] == ':')
            {
                var close = inside.IndexOf(":]", i + 2, StringComparison.Ordinal);
                text.Append(inside[(i + 2)..close] switch
                {
                    "digit" => "0-9", "alpha" => "A-Za-z", "alnum" => "A-Za-z0-9", "upper" => "A-Z", "lower" => "a-z",
                    "space" => @"\s", "blank" => @" \t", "punct" => @"!-/:-@\[-`{-~", "xdigit" => "0-9A-Fa-f", "print" => @" -~", "graph" => @"!-~",
                    "cntrl" => @"\x00-\x1f\x7f", _ => "",
                });
                i = close + 1;
                continue;
            }
            text.Append(inside[i] is '\\' or '[' or ']' ? "\\" + inside[i] : inside[i] == '^' ? @"\^" : inside[i].ToString());
        }
        return text.Append(']').ToString();
    }

    // ---- counting and ordering -----------------------------------------------------------------

    private Result Wc(List<string> args, string stdin, string user)
    {
        var chosen = new HashSet<char>();
        var files = new List<string>();
        foreach (var a in args)
        {
            if (a is "--lines") chosen.Add('l');
            else if (a is "--words") chosen.Add('w');
            else if (a is "--bytes") chosen.Add('c');
            else if (a.Length > 1 && a[0] == '-')
                foreach (var o in a[1..])
                {
                    if (!"lwcmL".Contains(o)) return BadOption("wc", o);
                    chosen.Add(o);
                }
            else files.Add(a);
        }
        if (chosen.Count == 0) chosen.UnionWith("lwc");
        var columns = "lwmcL".Where(chosen.Contains).ToList();
        int[] Count(string text) => columns.Select(c => c switch
        {
            'l' => text.Count(x => x == '\n'),
            'w' => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length,
            'm' => text.EnumerateRunes().Count(),
            'c' => Encoding.UTF8.GetByteCount(text),
            _ => Lines(text).Select(l => l.Length).DefaultIfEmpty().Max(),
        }).ToArray();

        var rows = new List<(int[] Counts, string Name)>();
        var errors = new StringBuilder();
        long size = 0;
        foreach (var name in files.Count == 0 ? ["-"] : files)
        {
            var (content, error) = name == "-" ? (stdin, null) : Read(Full(name), user);
            if (error is not null) { errors.Append($"wc: {name}: {error}\n"); continue; }
            size += Encoding.UTF8.GetByteCount(content!);
            rows.Add((Count(content!), files.Count == 0 ? "" : name));
        }
        var width = columns.Count == 1 && files.Count <= 1 ? 1
            : files.Count == 0 || files.Contains("-") ? 7 : size.ToString(CultureInfo.InvariantCulture).Length;
        if (files.Count > 1)
            rows.Add((columns.Select((c, i) => c == 'L' ? rows.Select(r => r.Counts[i]).DefaultIfEmpty().Max() : rows.Sum(r => r.Counts[i])).ToArray(), "total"));
        var output = Join(rows.Select(r => string.Join(' ', r.Counts.Select(n => n.ToString(CultureInfo.InvariantCulture).PadLeft(width))) + (r.Name == "" ? "" : " " + r.Name)));
        return new Result(output, errors.Length > 0 ? 1 : 0, errors.ToString());
    }

    // GNU grep -o takes the longest match that starts leftmost. .NET takes the first alternative that fits, so try each
    // longer end, saying how much of the line must be left over: that way $ and \b still see the whole line.
    private static IEnumerable<string> Longest(List<Regex> tests, string line)
    {
        for (var at = 0; at < line.Length;)
        {
            var first = tests.Select(t => (Test: t, Match: t.Match(line, at))).Where(x => x.Match.Success && x.Match.Length > 0)
                .OrderBy(x => x.Match.Index).ToList();
            if (first.Count == 0) yield break;
            var start = first[0].Match.Index;
            var end = first.Where(x => x.Match.Index == start).Max(x => start + x.Match.Length);
            // Lines this long are not what the longer search is for.
            if (line.Length <= 500)
                foreach (var test in tests)
                    for (var rest = 0; rest < line.Length - end; rest++)
                    {
                        var whole = new Regex($@"\G(?:{test})(?=[\s\S]{{{rest}}}\z)", test.Options, test.MatchTimeout);
                        if (!whole.IsMatch(line, start)) continue;
                        end = line.Length - rest;
                        break;
                    }
            yield return line[start..end];
            at = end;
        }
    }

    private sealed record SortKey(int First, int Last, bool Numeric, bool Human, bool Fold, bool Reverse, bool Blanks,
        int From = 1, int To = 0);

    private Result Sort(List<string> args, string stdin, string user)
    {
        bool reverse = false, numeric = false, unique = false, fold = false, human = false, blanks = false;
        string? separator = null;
        var keys = new List<string>();
        var files = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.Length < 2 || a[0] != '-') { files.Add(a); continue; }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                switch (a)
                {
                    case "--reverse": reverse = true; continue;
                    case "--unique": unique = true; continue;
                    case "--numeric-sort": numeric = true; continue;
                    case "--human-numeric-sort": human = true; continue;
                    case "--ignore-case": fold = true; continue;
                }
                if (a.StartsWith("--key=", StringComparison.Ordinal)) { keys.Add(a[6..]); continue; }
                if (a.StartsWith("--field-separator=", StringComparison.Ordinal)) { separator = a[18..]; continue; }
                return Fail($"sort: unrecognized option '{a}'\nTry 'sort --help' for more information.", 2);
            }
            for (var j = 1; j < a.Length; j++)
            {
                if (a[j] == 'r') reverse = true;
                else if (a[j] == 'n') numeric = true;
                else if (a[j] == 'u') unique = true;
                else if (a[j] == 'f') fold = true;
                else if (a[j] == 'h') human = true;
                else if (a[j] == 'b') blanks = true;
                else if (a[j] is 't' or 'k')
                {
                    var value = j + 1 < a.Length ? a[(j + 1)..] : i + 1 < args.Count ? args[++i] : null;
                    if (value is null) return Fail($"sort: option requires an argument -- '{a[j]}'\nTry 'sort --help' for more information.", 2);
                    if (a[j] == 't') separator = value; else keys.Add(value);
                    break;
                }
                else return BadOption("sort", a[j], 2);
            }
        }
        if (separator is { Length: > 1 } && separator != "\\0") return Fail($"sort: multi-character tab ‘{separator}’", 2);
        var parsed = new List<SortKey>();
        foreach (var key in keys)
        {
            var match = Regex.Match(key, @"\A(\d+)(?:\.(\d+))?([bfhnr]*)(?:,(\d+)(?:\.(\d+))?([bfhnr]*))?\z");
            if (!match.Success) return Fail($"sort: invalid number at field start: invalid count at start of ‘{key}’", 2);
            static int FieldNumber(string digits) => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
            var first = FieldNumber(match.Groups[1].Value);
            if (first < 1) return Fail($"sort: field number is zero: invalid field specification ‘{key}’", 2);
            var last = match.Groups[4].Success ? FieldNumber(match.Groups[4].Value) : int.MaxValue;
            var from = match.Groups[2].Success ? FieldNumber(match.Groups[2].Value) : 1;
            var to = match.Groups[5].Success ? FieldNumber(match.Groups[5].Value) : 0;
            if (from < 1) return Fail($"sort: character offset is zero: invalid field specification ‘{key}’", 2);
            var modifiers = match.Groups[3].Value + match.Groups[6].Value;
            // A key with modifiers of its own ignores the global ones, as GNU sort does.
            parsed.Add(modifiers.Length == 0
                ? new SortKey(first - 1, last, numeric, human, fold, reverse, blanks)
                : new SortKey(first - 1, last, modifiers.Contains('n'), modifiers.Contains('h'), modifiers.Contains('f'), modifiers.Contains('r'), modifiers.Contains('b')));
            parsed[^1] = parsed[^1] with { From = from, To = to };
        }
        var source = Input(files, stdin, user, n => $"sort: cannot read: {n}", 2);
        if (source.Code != 0) return source with { Output = "" };

        string Field(string line, SortKey key)
        {
            var fields = separator is null ? Regex.Matches(line, @"\s*\S+").Select(m => m.Value).ToArray() : line.Split(separator);
            // Where each field begins in the line, so that a key can start or end part way into one.
            var starts = new int[fields.Length + 1];
            for (var f = 0; f < fields.Length; f++) starts[f + 1] = starts[f] + fields[f].Length + (separator?.Length ?? 0);
            int Within(int field, int characters)
            {
                var at = starts[field];
                if (key.Blanks) while (at < line.Length && char.IsWhiteSpace(line[at])) at++;
                return (int)Math.Min(line.Length, (long)at + characters);
            }
            var begin = key.First < fields.Length ? Within(key.First, key.From - 1) : line.Length;
            var end = key.Last > fields.Length ? line.Length
                : key.To > 0 ? Within(key.Last - 1, key.To)
                : Math.Min(line.Length, starts[key.Last - 1] + fields[key.Last - 1].Length);
            var text = end > begin ? line[begin..end] : "";
            return key.Blanks || separator is null && (key.Numeric || key.Human) ? text.TrimStart() : text;
        }
        // As GNU sort -h does it: the sign and the suffix decide first, the number only between equals.
        static (int Unit, double Value) Number(string text, bool human)
        {
            var m = Regex.Match(text, @"\A\s*(-?(?:\d+(?:\.\d*)?|\.\d+))([kKMGTPE]?)");
            if (!m.Success) return (0, 0);
            var n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var suffix = m.Groups[2].Value;
            var unit = !human || suffix.Length == 0 || n == 0 ? 0 : "KMGTPE".IndexOf(char.ToUpperInvariant(suffix[0])) + 1;
            return (Math.Sign(n) * unit, n);
        }
        int Compare(string x, string y, SortKey key)
        {
            var (a, b) = (Field(x, key), Field(y, key));
            var c = key.Numeric || key.Human ? Number(a, key.Human).CompareTo(Number(b, key.Human))
                : string.Compare(a, b, key.Fold ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            return key.Reverse ? -c : c;
        }
        var all = parsed.Count > 0 ? parsed : [new SortKey(0, int.MaxValue, numeric, human, fold, reverse, blanks) with { First = -1 }];
        int ByKeys(string x, string y)
        {
            foreach (var key in all)
            {
                var c = key.First < 0
                    ? (key.Numeric || key.Human ? Number(x, key.Human).CompareTo(Number(y, key.Human)) : string.Compare(x, y, key.Fold ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) * (key.Reverse ? -1 : 1)
                    : Compare(x, y, key);
                if (c != 0) return c;
            }
            return 0;
        }
        // When the keys tie, the whole lines decide, unless -u keeps only one of them.
        var comparer = Comparer<string>.Create((x, y) =>
        {
            var c = ByKeys(x, y);
            return c != 0 || unique ? c : reverse ? -string.CompareOrdinal(x, y) : string.CompareOrdinal(x, y);
        });
        var sorted = Lines(source.Output).Order(comparer).ToList();
        if (unique) sorted = sorted.Where((l, i) => i == 0 || ByKeys(sorted[i - 1], l) != 0).ToList();
        return new Result(Join(sorted));
    }

    private Result Uniq(List<string> args, string stdin, string user)
    {
        bool count = false, repeated = false, single = false, ignore = false;
        var files = new List<string>();
        foreach (var a in args)
        {
            if (a.Length < 2 || a[0] != '-') { files.Add(a); continue; }
            if (a == "--count") { count = true; continue; }
            foreach (var o in a[1..])
            {
                if (o == 'c') count = true;
                else if (o == 'd') repeated = true;
                else if (o == 'u') single = true;
                else if (o == 'i') ignore = true;
                else return BadOption("uniq", o);
            }
        }
        if (files.Count > 1) return Fail("uniq: writing to an output file is not supported here");
        var source = Input(files, stdin, user, n => $"uniq: {n}");
        var runs = new List<(string Line, int Count)>();
        foreach (var line in Lines(source.Output))
        {
            if (runs.Count > 0 && string.Equals(runs[^1].Line, line, ignore ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                runs[^1] = (runs[^1].Line, runs[^1].Count + 1);
            else runs.Add((line, 1));
        }
        return source with
        {
            Output = Join(runs.Where(r => (!repeated || r.Count > 1) && (!single || r.Count == 1))
                .Select(r => count ? $"{r.Count,7} {r.Line}" : r.Line)),
        };
    }

    // ---- cutting and translating ---------------------------------------------------------------

    private Result Cut(List<string> args, string stdin, string user)
    {
        const string Help = "\nTry 'cut --help' for more information.";
        string? delimiter = null, list = null;
        var mode = ' ';
        var onlyDelimited = false;
        var files = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal) && a.IndexOf('=') is var equals and > 0)
                a = a[..equals] switch { "--delimiter" => "-d", "--fields" => "-f", "--characters" => "-c", "--bytes" => "-b", _ => a[..equals] } + a[(equals + 1)..];
            else if (a == "--only-delimited") a = "-s";
            if (a.Length < 2 || a[0] != '-') { files.Add(a); continue; }
            if (a == "-s") { onlyDelimited = true; continue; }
            var o = a[1];
            if (o is not ('d' or 'f' or 'c' or 'b')) return BadOption("cut", o);
            var value = a.Length > 2 ? a[2..] : i + 1 < args.Count ? args[++i] : null;
            if (value is null) return Fail($"cut: option requires an argument -- '{o}'{Help}");
            if (o == 'd') delimiter = value;
            else if (mode != ' ') return Fail("cut: only one list may be specified" + Help);
            else (mode, list) = (o, value);
        }
        if (list is null) return Fail("cut: you must specify a list of bytes, characters, or fields" + Help);
        if (delimiter is not null && mode != 'f') return Fail("cut: an input delimiter may be specified only when operating on fields" + Help);
        if (delimiter is { Length: > 1 }) return Fail("cut: the delimiter must be a single character" + Help);
        var ranges = new List<(int From, int To)>();
        foreach (var part in list.Split(','))
        {
            var m = Regex.Match(part, @"\A(\d*)(-?)(\d*)\z");
            if (!m.Success || (m.Groups[1].Value == "" && m.Groups[3].Value == ""))
                return Fail($"cut: invalid {(mode == 'f' ? "field value" : "byte or character position")} ‘{part}’{Help}");
            int Value(string v, int fallback) => v == "" ? fallback : int.TryParse(v, out var n) ? n : int.MaxValue;
            var from = Value(m.Groups[1].Value, 1);
            var to = m.Groups[2].Value == "" ? from : Value(m.Groups[3].Value, int.MaxValue);
            if (from == 0) return Fail($"cut: {(mode == 'f' ? "fields are" : "byte/character positions are")} numbered from 1{Help}");
            if (to < from) return Fail("cut: invalid decreasing range" + Help);
            ranges.Add((from, to));
        }
        bool Wanted(int n) => ranges.Any(r => n >= r.From && n <= r.To);
        var split = delimiter is null ? '\t' : delimiter.Length == 0 ? '\0' : delimiter[0];
        var source = Input(files, stdin, user, n => $"cut: {n}");
        var lines = Lines(source.Output);
        var picked = mode != 'f'
            ? lines.Select(l => new string(l.Where((_, i) => Wanted(i + 1)).ToArray()))
            : lines.Where(l => !onlyDelimited || l.Contains(split))
                .Select(l => !l.Contains(split) ? l : string.Join(split, l.Split(split).Where((_, i) => Wanted(i + 1))));
        return source with { Output = Join(picked) };
    }

    private static Result Tr(List<string> args, string stdin)
    {
        const string Help = "\nTry 'tr --help' for more information.";
        bool delete = false, squeeze = false, complement = false;
        var sets = new List<string>();
        foreach (var a in args)
        {
            if (a.Length < 2 || a[0] != '-' || sets.Count > 0) { sets.Add(a); continue; }
            foreach (var o in a[1..])
            {
                if (o == 'd') delete = true;
                else if (o == 's') squeeze = true;
                else if (o is 'c' or 'C') complement = true;
                else return BadOption("tr", o);
            }
        }
        if (sets.Count == 0) return Fail("tr: missing operand" + Help);
        if (sets.Count == 1 && delete == squeeze)
            return Fail($"tr: missing operand after ‘{sets[0]}’\nTwo strings must be given when {(delete ? "both deleting and squeezing repeats" : "translating")}.{Help}");
        if (sets.Count > 2 || (sets.Count == 2 && delete && !squeeze)) return Fail($"tr: extra operand ‘{sets[^1]}’{Help}");
        var from = TrSet(sets[0]);
        var to = sets.Count > 1 ? TrSet(sets[1]) : "";
        bool First(char c) => from.Contains(c) != complement;
        IEnumerable<char> text = stdin;
        if (delete) text = text.Where(c => !First(c));
        else if (sets.Count > 1)
        {
            if (to.Length == 0) return Fail("tr: when not truncating set1, string2 must be non-empty");
            text = text.Select(c => !First(c) ? c : complement ? to[^1] : to[Math.Min(from.LastIndexOf(c), to.Length - 1)]);
        }
        if (!squeeze) return new Result(new string(text.ToArray()));
        var squeezed = new StringBuilder();
        var repeats = sets.Count > 1 ? to : from;
        var negate = sets.Count == 1 && complement;
        foreach (var c in text)
            if (squeezed.Length == 0 || squeezed[^1] != c || repeats.Contains(c) == negate) squeezed.Append(c);
        return new Result(squeezed.ToString());
    }

    /// <summary>Expands the ranges, classes and escapes of a tr set.</summary>
    private static string TrSet(string set)
    {
        var ascii = Enumerable.Range(0, 128).Select(i => (char)i).ToList();
        set = Regex.Replace(set, @"\[:(upper|lower|digit|alpha|alnum|space|punct|blank|cntrl|xdigit|graph|print):\]", m => new string(ascii.Where(c => m.Groups[1].Value switch
        {
            "upper" => char.IsAsciiLetterUpper(c),
            "lower" => char.IsAsciiLetterLower(c),
            "digit" => char.IsAsciiDigit(c),
            "alpha" => char.IsAsciiLetter(c),
            "alnum" => char.IsAsciiLetterOrDigit(c),
            "space" => c is ' ' or >= '\t' and <= '\r',
            "blank" => c is ' ' or '\t',
            "cntrl" => char.IsControl(c),
            "xdigit" => char.IsAsciiHexDigit(c),
            "graph" => c is > ' ' and < '\x7f',
            "print" => c is >= ' ' and < '\x7f',
            _ => char.IsPunctuation(c) || char.IsSymbol(c),
        }).ToArray()).Replace("\\", "\\\\").Replace("-", "\\-"));
        var chars = new List<(char Value, bool Escaped)>();
        for (var i = 0; i < set.Length; i++)
        {
            if (set[i] != '\\' || i + 1 >= set.Length) { chars.Add((set[i], false)); continue; }
            var c = set[++i];
            chars.Add((c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => c }, true));
        }
        var result = new StringBuilder();
        for (var i = 0; i < chars.Count; i++)
        {
            if (i + 2 < chars.Count && chars[i + 1] == ('-', false) && chars[i + 2].Value >= chars[i].Value)
            {
                for (int c = chars[i].Value; c <= chars[i + 2].Value; c++) result.Append((char)c);
                i += 2;
            }
            else result.Append(chars[i].Value);
        }
        return result.ToString();
    }

    // ---- find ----------------------------------------------------------------------------------

    private sealed record Found(string Path, string Shown, string Name, SimFile File, int Depth);

    /// <summary>
    /// find with its expression read as GNU find does: tests and actions joined by -a (or nothing), -o, ! and
    /// parentheses, left to right. Without an action, what matches is printed.
    /// </summary>
    private Result Find(List<string> args, string user)
    {
        var starts = args.TakeWhile(a => !(a.StartsWith('-') && a.Length > 1) && a is not ("!" or "(" or ")")).ToList();
        var words = args.Skip(starts.Count).ToList();
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var maxDepth = int.MaxValue;
        var minDepth = 0;
        var hasAction = false;
        var depthFirst = false;
        var batches = new List<(List<string> Command, List<string> Paths)>();
        var at = 0;
        string? problem = null;

        Func<Found, bool>? Expression()
        {
            var left = AndChain();
            while (left is not null && at < words.Count && words[at] is "-o" or "-or")
            {
                at++;
                var right = AndChain();
                if (right is null) return null;
                var (l, r) = (left, right);
                left = f => l(f) || r(f);
            }
            return left;
        }
        Func<Found, bool>? AndChain()
        {
            var left = Unary();
            while (left is not null && at < words.Count && words[at] is not ("-o" or "-or" or ")"))
            {
                if (words[at] is "-a" or "-and") at++;
                var right = Unary();
                if (right is null) return null;
                var (l, r) = (left, right);
                left = f => l(f) && r(f);
            }
            return left;
        }
        Func<Found, bool>? Unary()
        {
            if (at >= words.Count) { problem ??= $"find: expected an expression after '{words[^1]}'"; return null; }
            if (words[at] is "!" or "-not")
            {
                at++;
                var inner = Unary();
                return inner is null ? null : f => !inner(f);
            }
            if (words[at] == "(")
            {
                at++;
                var inner = Expression();
                if (inner is null) return null;
                if (at >= words.Count || words[at] != ")") { problem ??= "find: invalid expression; I was expecting to find a ')' somewhere but did not see one."; return null; }
                at++;
                return inner;
            }
            return Primary();
        }
        string? Value(string option)
        {
            if (at + 1 >= words.Count) { problem ??= $"find: missing argument to `{option}'"; return null; }
            at += 2;
            return words[at - 1];
        }
        Func<Found, bool>? Primary()
        {
            var option = words[at];
            if (!option.StartsWith('-')) { problem ??= $"find: paths must precede expression: `{option}'"; return null; }
            switch (option)
            {
                case "-print": at++; hasAction = true; return f => { output.Append(f.Shown).Append('\n'); return true; };
                case "-print0": at++; hasAction = true; return f => { output.Append(f.Shown).Append('\0'); return true; };
                case "-true": at++; return _ => true;
                case "-false": at++; return _ => false;
                case "-depth": at++; depthFirst = true; return _ => true;
                case "-empty": at++; return f => f.File.IsDirectory ? !Children(f.Path).Any() : f.File.Link is null && f.File.Content.Length == 0;
                case "-readable" or "-writable" or "-executable":
                    at++;
                    var bit = option == "-readable" ? 4 : option == "-writable" ? 2 : 1;
                    return f => machine.Allows(f.File, user, bit) && (bit != 1 || f.File.IsDirectory || (f.File.Mode & 0b001_001_001) != 0);
                case "-delete":
                    at++;
                    hasAction = depthFirst = true;
                    return f =>
                    {
                        if (f.Depth == 0 && f.Shown == ".") return true;
                        var why = f.File.IsDirectory && f.File.Link is null && Children(f.Path).Any() ? "Directory not empty"
                            : !machine.Allows(machine.Files[Parent(f.Path)], user, 2) ? "Permission denied"
                            : f.File.IsDirectory && f.File.Link is null && (f.Path == "/" || Mount(f.Path) == f.Path) ? "Device or resource busy" : null;
                        if (why is not null) { errors.Append($"find: cannot delete ‘{f.Shown}’: {why}\n"); return false; }
                        machine.Files.Remove(f.Path);
                        return true;
                    };
                case "-exec" or "-execdir" or "-ok":
                {
                    var end = words.FindIndex(at + 1, w => w is ";" or "+");
                    if (end < 0 || end == at + 1 || (words[end] == "+" && words[end - 1] != "{}")) { problem ??= $"find: missing argument to `{option}'"; return null; }
                    if (option == "-ok") { problem ??= "find: the simulated server cannot ask questions; use -exec"; return null; }
                    var command = words.GetRange(at + 1, end - at - 1);
                    var batched = words[end] == "+";
                    at = end + 1;
                    hasAction = true;
                    if (batched)
                    {
                        var batch = (command[..^1], new List<string>());
                        batches.Add(batch);
                        return f => { batch.Item2.Add(f.Shown); return true; };
                    }
                    return f =>
                    {
                        var result = Execute(command.Select(w => w.Replace("{}", f.Shown, StringComparison.Ordinal)).ToList(), "", user);
                        output.Append(result.Output);
                        errors.Append(result.Error);
                        return result.Code == 0;
                    };
                }
            }
            if (option is not ("-maxdepth" or "-mindepth" or "-name" or "-iname" or "-path" or "-wholename" or "-ipath" or "-type" or "-user" or "-group"
                or "-perm" or "-size" or "-mtime" or "-mmin" or "-atime" or "-amin" or "-ctime" or "-cmin" or "-newer"))
            {
                problem ??= $"find: unknown predicate `{option}'";
                return null;
            }
            var value = Value(option);
            if (value is null) return null;
            switch (option)
            {
                case "-maxdepth" or "-mindepth":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var depth))
                    {
                        problem ??= $"find: Expected a positive decimal integer argument to {option}, but got ‘{value}’";
                        return null;
                    }
                    if (option == "-maxdepth") maxDepth = depth; else minDepth = depth;
                    return _ => true;
                case "-name" or "-iname" or "-path" or "-wholename" or "-ipath":
                {
                    var glob = Glob(value, option is "-iname" or "-ipath");
                    return option is "-name" or "-iname" ? f => glob.IsMatch(f.Name) : f => glob.IsMatch(f.Shown);
                }
                case "-type":
                    if (value is not ("f" or "d" or "l")) { problem ??= $"find: Unknown argument to -type: {value}"; return null; }
                    return f => value == "l" ? f.File.Link is not null : f.File.Link is null && f.File.IsDirectory == (value == "d");
                case "-user" or "-group":
                {
                    var owner = option == "-user";
                    if (owner ? !machine.UserExists(value) : !machine.GroupExists(value))
                    {
                        problem ??= owner ? $"find: ‘{value}’ is not the name of a known user" : $"find: ‘{value}’ is not the name of an existing group";
                        return null;
                    }
                    return f => (owner ? f.File.Owner : f.File.Group) == value;
                }
                case "-perm":
                {
                    var kind = value.Length > 0 && value[0] is '-' or '/' ? value[0] : ' ';
                    var digits = kind == ' ' ? value : value[1..];
                    // "-o+w" and its like name the bits by letter.
                    if (SymbolicBits(digits) is { } named) digits = Convert.ToString(named, 8);
                    if (!Regex.IsMatch(digits, @"\A[0-7]{1,4}\z")) { problem ??= $"find: invalid mode ‘{value}’"; return null; }
                    var mode = SimMachine.Octal(digits);
                    return f => kind == '-' ? (f.File.Mode & mode) == mode : kind == '/' ? mode == 0 || (f.File.Mode & mode) != 0 : (f.File.Mode & 0xFFF) == mode;
                }
                case "-size":
                {
                    var m = Regex.Match(value, @"\A([+-]?)(\d+)([cwbkMG]?)\z");
                    if (!m.Success)
                    {
                        problem ??= Regex.IsMatch(value, @"\A[+-]?\d+.\z") ? $"find: invalid -size type `{value[^1]}'" : $"find: invalid argument `{value}' to `-size'";
                        return null;
                    }
                    var unit = m.Groups[3].Value switch { "c" => 1L, "w" => 2L, "k" => 1024L, "M" => 1L << 20, "G" => 1L << 30, _ => 512L };
                    var count = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    return f =>
                    {
                        var units = (Bytes(f.File) + unit - 1) / unit;
                        return m.Groups[1].Value switch { "+" => units > count, "-" => units < count, _ => units == count };
                    };
                }
                case "-mtime" or "-mmin" or "-atime" or "-amin" or "-ctime" or "-cmin" or "-newer":
                    problem ??= $"find: {option} is not supported on the simulated server";
                    return null;
                default:
                    problem ??= $"find: unknown predicate `{option}'";
                    return null;
            }
        }

        var test = words.Count == 0 ? (_ => true) : Expression();
        if (problem is null && at < words.Count) problem = words[at] == ")" ? "find: invalid expression; you have too many ')'" : $"find: paths must precede expression: `{words[at]}'";
        if (test is null || problem is not null) return Fail(problem ?? "find: invalid expression");
        var print = !hasAction;

        void Walk(string path, string shown, int depth)
        {
            var file = machine.Files[path];
            var name = shown.TrimEnd('/');
            name = name.Length == 0 ? "/" : name[(name.LastIndexOf('/') + 1)..];
            var found = new Found(path, shown, name, file, depth);
            bool Visit()
            {
                if (depth < minDepth || !test(found)) return false;
                if (print) output.Append(shown).Append('\n');
                return true;
            }
            if (!depthFirst) Visit();
            if (file.IsDirectory && file.Link is null && depth < maxDepth)
            {
                if (!machine.Allows(file, user, 4) || !machine.Allows(file, user, 1)) errors.Append($"find: ‘{shown}’: Permission denied\n");
                else
                    foreach (var child in Children(path).ToList())
                        if (machine.Files.ContainsKey(child))
                            Walk(child, (shown == "/" ? "" : shown.TrimEnd('/')) + "/" + child[(child.LastIndexOf('/') + 1)..], depth + 1);
            }
            if (depthFirst) Visit();
        }
        foreach (var start in starts.Count == 0 ? ["."] : starts)
        {
            var path = Full(start);
            if (!machine.Files.ContainsKey(path)) errors.Append($"find: ‘{start}’: No such file or directory\n");
            else if (!Reachable(path, user)) errors.Append($"find: ‘{start}’: Permission denied\n");
            else Walk(path, start, 0);
        }
        var batchFailed = false;
        foreach (var (command, paths) in batches.Where(b => b.Paths.Count > 0))
        {
            var result = Execute([.. command, .. paths], "", user);
            output.Append(result.Output);
            errors.Append(result.Error);
            batchFailed |= result.Code != 0;
        }
        // A command run with "-exec ... +" that fails makes find fail too.
        return new Result(output.ToString(), errors.Length > 0 || batchFailed ? 1 : 0, errors.ToString());
    }

    private static Regex Glob(string pattern, bool ignoreCase)
    {
        var expression = new StringBuilder(@"\A");
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            // A "]" right after the opening bracket belongs to the set; a "[" that is never closed is itself.
            var close = c == '[' && i + 2 < pattern.Length ? pattern.IndexOf(']', i + 2) : -1;
            if (close > 0)
            {
                var set = pattern[(i + 1)..close];
                var negated = set[0] is '!' or '^';
                expression.Append(negated ? "[^" : "[").Append(set[(negated ? 1 : 0)..].Replace(@"\", @"\\").Replace("[", @"\[")).Append(']');
                i = close;
            }
            else expression.Append(c == '*' ? ".*" : c == '?' ? "." : Regex.Escape(c.ToString()));
        }
        return new(expression.Append(@"\z").ToString(),
            (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.Singleline, TimeSpan.FromMilliseconds(100));
    }

    // ---- awk, nl, column -----------------------------------------------------------------------

    private Result Awk(List<string> args, string stdin, string user)
    {
        string? separator = null;
        var i = 0;
        for (; i < args.Count && args[i].StartsWith("-F", StringComparison.Ordinal); i++)
            separator = args[i].Length > 2 ? args[i][2..] : ++i < args.Count ? args[i] : "";
        if (i >= args.Count) return Fail("Usage: mawk [Options] [Program] [file ...]", 2);
        var program = Regex.Match(args[i].Trim(),
            @"\A(?<pattern>BEGIN|END|/(?:\\.|[^/])*/|(?:NR|NF|\$\d+)\s*(?:==|!=|>=|<=|>|<)\s*(?:""[^""]*""|\d+))?\s*(?:\{\s*(?<print>print)\b(?<items>[^{}]*?);?\s*\})?\z");
        const string Unsupported = "awk: only [/regex/ | NR==n | $1==\"text\" | BEGIN | END] {print $1, $NF} is supported here";
        if (!program.Success || args[i].Trim().Length == 0) return Fail(Unsupported, 2);
        var items = new List<List<string>>();
        var list = program.Groups["items"].Value.Trim();
        if (list.Length > 0)
        {
            const string Term = @"""(?:\\.|[^""\\])*""|\$\(NF-\d+\)|\$NF|\$\d+|NR|NF|\d+";
            if (!Regex.IsMatch(list, $@"\A(?:{Term})(?:\s*,?\s*(?:{Term}))*\z")) return Fail(Unsupported, 2);
            items.Add([]);
            foreach (Match token in Regex.Matches(list, $"{Term}|,"))
                if (token.Value == ",") items.Add([]);
                else items[^1].Add(token.Value);
        }
        // A BEGIN block alone reads no input at all.
        if (program.Groups["pattern"].Value == "BEGIN")
            return new Result(program.Groups["print"].Success ? string.Join(' ', items.Select(g => string.Concat(g.Select(t => t[0] == '"' ? t[1..^1].Replace("\\t", "\t").Replace("\\n", "\n") : t is "NR" or "NF" ? "0" : t[0] == '$' ? "" : t)))) + "\n" : "");
        var source = Input(args.Skip(i + 1).ToList(), stdin, user, n => $"awk: cannot open {n}", 2);
        var errors = source.Error.Replace(": No such", " (No such").Replace("directory\n", "directory)\n");

        string[] Fields(string line) => separator is null or " " ? line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            : line.Length == 0 ? []
            : separator.Length == 1 || separator == "\\t" ? line.Split(separator == "\\t" ? '\t' : separator[0])
            : Regex.Split(line, PosixRegex(separator, true, out _) ?? Regex.Escape(separator), RegexOptions.None, TimeSpan.FromMilliseconds(100));
        string Value(string term, string line, string[] fields, int number)
        {
            if (term[0] == '"') return term[1..^1].Replace("\\t", "\t").Replace("\\n", "\n").Replace("\\\"", "\"");
            if (term == "NR") return number.ToString(CultureInfo.InvariantCulture);
            if (term == "NF") return fields.Length.ToString(CultureInfo.InvariantCulture);
            if (term[0] != '$') return term;
            var at = term == "$NF" ? fields.Length
                : term.StartsWith("$(NF-", StringComparison.Ordinal) ? fields.Length - (int.TryParse(term[5..^1], out var back) ? back : 0)
                : int.TryParse(term[1..], out var n) ? n : int.MaxValue;
            return at == 0 ? line : at > 0 && at <= fields.Length ? fields[at - 1] : "";
        }
        var pattern = program.Groups["pattern"].Value;
        Regex? regex = null;
        if (pattern.StartsWith('/'))
        {
            try { regex = new Regex(PosixRegex(pattern[1..^1], extended: true, out _) ?? throw new ArgumentException(), RegexOptions.None, TimeSpan.FromMilliseconds(100)); }
            catch (ArgumentException) { return Fail("awk: regular expression compile failed", 2); }
        }
        var comparison = Regex.Match(pattern, @"\A(NR|NF|\$\d+)\s*(==|!=|>=|<=|>|<)\s*(.+)\z");
        bool Selected(string line, string[] fields, int number)
        {
            if (regex is not null) return regex.IsMatch(line);
            if (!comparison.Success) return true;
            var left = Value(comparison.Groups[1].Value, line, fields, number);
            var right = comparison.Groups[3].Value;
            var order = right[0] != '"' && double.TryParse(left, CultureInfo.InvariantCulture, out var l)
                ? l.CompareTo(double.Parse(right, CultureInfo.InvariantCulture))
                : string.CompareOrdinal(left, right.Trim('"'));
            return comparison.Groups[2].Value switch
            {
                "==" => order == 0, "!=" => order != 0, ">=" => order >= 0, "<=" => order <= 0, ">" => order > 0, _ => order < 0,
            };
        }
        string Print(string line, string[] fields, int number) => !program.Groups["print"].Success || items.Count == 0 ? line
            : string.Join(' ', items.Select(group => string.Concat(group.Select(t => Value(t, line, fields, number)))));

        var lines = Lines(source.Output);
        if (pattern == "END")
        {
            var final = lines.LastOrDefault() ?? "";
            return new Result(program.Groups["print"].Success ? Print(final, Fields(final), lines.Count) + "\n" : "", source.Code, errors);
        }
        var output = lines.Select((line, n) => (Line: line, Fields: Fields(line), Number: n + 1))
            .Where(r => Selected(r.Line, r.Fields, r.Number))
            .Select(r => Print(r.Line, r.Fields, r.Number));
        return new Result(Join(output), source.Code, errors);
    }

    private Result Nl(List<string> args, string stdin, string user)
    {
        var all = args.Remove("-ba");
        var bad = args.FirstOrDefault(a => a.Length > 1 && a[0] == '-');
        if (bad is not null) return BadOption("nl", bad[1]);
        var number = 0;
        return Filter(args, stdin, user, n => $"nl: {n}",
            lines => lines.Select(l => all || l.Length > 0 ? $"{++number,6}\t{l}" : "       ").ToList());
    }

    private Result Column(List<string> args, string stdin, string user)
    {
        var table = false;
        string? separators = null;
        var files = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is "-t" or "--table") table = true;
            else if (a.StartsWith("-s") || a.StartsWith("-ts"))
            {
                table |= a.StartsWith("-ts");
                var value = a[(a.IndexOf('s') + 1)..];
                if (value == "" && ++i >= args.Count) return Fail("column: option requires an argument -- 's'\nTry 'column --help' for more information.");
                separators = value == "" ? args[i] : value;
            }
            else if (a.Length > 1 && a[0] == '-') return BadOption("column", a[1]);
            else files.Add(a);
        }
        var source = Input(files, stdin, user, n => $"column: {n}");
        var lines = Lines(source.Output).Where(l => l.Trim().Length > 0).ToList();
        if (table)
        {
            var rows = lines.Select(l => separators is null
                ? l.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
                : l.Split(separators.ToCharArray())).ToList();
            var widths = Enumerable.Range(0, rows.Select(r => r.Length).DefaultIfEmpty().Max())
                .Select(c => rows.Max(r => c < r.Length ? r[c].Length : 0)).ToList();
            return source with { Output = Join(rows.Select(r => string.Concat(r.Select((v, c) => c == r.Length - 1 ? v : v.PadRight(widths[c] + 2))))) };
        }
        if (lines.Count == 0) return source with { Output = "" };
        // Without -t the lines fill an 80 column screen downwards, padded with tabs.
        var width = (lines.Max(l => l.Length) / 8 + 1) * 8;
        var across = Math.Max(1, 80 / width);
        var down = (lines.Count + across - 1) / across;
        return source with
        {
            Output = Join(Enumerable.Range(0, down).Select(row =>
            {
                var cells = lines.Where((_, i) => i % down == row).ToList();
                return string.Concat(cells.Select((v, c) => c == cells.Count - 1 ? v : v + new string('\t', (width - v.Length + 7) / 8)));
            })),
        };
    }
}
