using System.Globalization;
using System.Text;

namespace Veyra.Labs.Simulated;

/// <summary>Shell scripts, and "if", "for" and $(( )) at the prompt. A small part of bash, not all of it.</summary>
public sealed partial class SimCommands
{
    private abstract record Node;
    private sealed record Simple(string Text) : Node;
    private sealed record Choice(List<(List<Node> Condition, List<Node> Body)> Arms, List<Node> Otherwise) : Node;
    private sealed record Loop(string Name, string Words, List<Node> Body) : Node;

    private const int MostRounds = 1000, MostDeep = 20, MostCommands = 5000, MostNested = 8;

    // How many shells stand inside one another, and what they have run between them.
    private int Nesting { get; init; }
    private int[] Spent { get; init; } = [0];
    private bool _exiting, _sumFailed;

    private SimCommands Child() => new(machine) { Interactive = false, Nesting = Nesting + 1, Spent = Spent };
    private static readonly string[] Keywords = ["if", "then", "elif", "else", "fi", "for", "do", "done"];

    // What a line or a script has run up so far.
    private sealed class Outcome
    {
        public readonly StringBuilder Output = new(), Errors = new();
        public int Code, Rounds;
        public bool Stop, StopOnError;
    }

    /// <summary>
    /// A shell script: one command to a line or between semicolons, with variables, "if" and "for".
    /// </summary>
    internal Result RunScript(string script, string user)
    {
        var lines = script.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToList();
        if (Nesting > MostNested) return Fail("The simulated server stops scripts that call one another this deep.", 2);
        if (lines.Any(Unrun))
            return Fail("The simulated server cannot run script arguments or ${name:...}. Write the values out in full.", 2);
        var outcome = new Outcome { StopOnError = lines.Any(l => l.StartsWith("set -e", StringComparison.Ordinal)) };
        return Compound([.. lines.SelectMany(Statements)], user, outcome, "sh: syntax error", script: true);
    }

    private static bool IsCompound(string line) => Statements(line).Any(s => Keywords.Contains(FirstWord(s)));

    private static string FirstWord(string statement)
    {
        var end = statement.IndexOfAny([' ', '\t']);
        return end < 0 ? statement : statement[..end];
    }

    // Single quotes keep a "$1" for awk; anywhere else the shell would have to fill it in.
    private static bool Unrun(string line) => UnrunParameter().IsMatch(Quoted().Replace(line, "''"));

    private Result Compound(List<string> statements, string user, Outcome outcome, string complaint, bool script)
    {
        // What is not here says so, rather than running on and giving a wrong answer.
        foreach (var statement in statements)
        {
            var text = statement;
            while (FirstWord(text) is "if" or "elif" or "then" or "do" or "else" or "!" && text.Length > FirstWord(text).Length)
                text = text[FirstWord(text).Length..].Trim();
            var lacking = FirstWord(text) is "while" or "until" or "case" or "select" or "function" or "break" or "continue" ? FirstWord(text)
                : text.StartsWith("[[", StringComparison.Ordinal) ? "[[ ]]" : text.StartsWith("((", StringComparison.Ordinal) ? "(( ))"
                : !script && Unrun(text) ? "${name:...}" : null;
            if (lacking is null && JoinedCompound().IsMatch(Quoted().Replace(statement, "''"))) lacking = "for or if after &&, || or |";
            if (lacking is null) continue;
            _status = 2;
            return Fail($"The simulated server does not have {lacking} in a shell line. It has for, if, [ ] and $(( )).", 2);
        }

        // "then echo yes" is the word "then" and a command after it.
        var words = new List<string>();
        foreach (var statement in statements)
        {
            var text = statement;
            while (FirstWord(text) is "then" or "do" or "else" && text.Length > FirstWord(text).Length)
            {
                words.Add(FirstWord(text));
                text = text[FirstWord(text).Length..].Trim();
            }
            if (text.Length > 0) words.Add(text);
        }

        var at = 0;
        string? problem = null;
        var nodes = Parse(words, ref at, [], 0, ref problem);
        if (problem is null && at < words.Count) problem = $"near \"{FirstWord(words[at])}\"";
        if (problem is not null)
        {
            _status = 2;
            return Fail(complaint + (problem.StartsWith(':') ? "" : " ") + problem, 2);
        }
        RunNodes(nodes, user, outcome, script);
        _status = outcome.Code;
        return new Result(outcome.Output.ToString(), outcome.Code, outcome.Errors.ToString());
    }

    private static List<Node> Parse(List<string> words, ref int at, string[] until, int depth, ref string? problem)
    {
        var nodes = new List<Node>();
        if (depth > MostDeep) problem = "too deeply nested";
        while (problem is null && at < words.Count)
        {
            var text = words[at];
            var first = FirstWord(text);
            if (until.Contains(first)) return nodes;
            if (first == "if")
            {
                var arms = new List<(List<Node>, List<Node>)>();
                var otherwise = new List<Node>();
                words[at] = text[2..].Trim();
                if (words[at].Length == 0) at++;
                while (problem is null)
                {
                    var condition = Parse(words, ref at, ["then"], depth + 1, ref problem);
                    if (!Take(words, ref at, "then", ref problem)) break;
                    var body = Parse(words, ref at, ["elif", "else", "fi"], depth + 1, ref problem);
                    arms.Add((condition, body));
                    if (at < words.Count && FirstWord(words[at]) == "elif")
                    {
                        words[at] = words[at][4..].Trim();
                        if (words[at].Length == 0) at++;
                        continue;
                    }
                    if (at < words.Count && words[at] == "else")
                    {
                        at++;
                        otherwise = Parse(words, ref at, ["fi"], depth + 1, ref problem);
                    }
                    Take(words, ref at, "fi", ref problem);
                    break;
                }
                nodes.Add(new Choice(arms, otherwise));
            }
            else if (first == "for")
            {
                var head = text.Split((char[])[' ', '\t'], 4, StringSplitOptions.RemoveEmptyEntries);
                if (head.Length < 3 || Assigned(head[1] + "=") is null || head[2] != "in")
                {
                    problem = "near \"for\"";
                    break;
                }
                at++;
                if (!Take(words, ref at, "do", ref problem)) break;
                var body = Parse(words, ref at, ["done"], depth + 1, ref problem);
                Take(words, ref at, "done", ref problem);
                nodes.Add(new Loop(head[1], head.Length > 3 ? head[3] : "", body));
            }
            else if (Keywords.Contains(first)) problem = $"near \"{first}\"";
            else
            {
                nodes.Add(new Simple(text));
                at++;
            }
        }
        return nodes;
    }

    // The word that must come next, on its own.
    private static bool Take(List<string> words, ref int at, string word, ref string? problem)
    {
        if (problem is not null) return false;
        if (at < words.Count && words[at] == word)
        {
            at++;
            return true;
        }
        problem = at < words.Count && FirstWord(words[at]) == word ? $"near \"{word}\": the simulated server cannot pipe or redirect after it"
            : at < words.Count ? $"near \"{FirstWord(words[at])}\"" : $": unexpected end of file (missing \"{word}\")";
        return false;
    }

    private void RunNodes(List<Node> nodes, string user, Outcome outcome, bool script, bool condition = false)
    {
        foreach (var node in nodes)
        {
            if (outcome.Stop || _exiting) return;
            switch (node)
            {
                case Simple simple:
                    if (script && simple.Text.StartsWith("set ", StringComparison.Ordinal)) break;
                    if (++Spent[0] > MostCommands)
                    {
                        outcome.Errors.Append("The simulated server stops a script that runs this many commands.\n");
                        outcome.Code = 1;
                        outcome.Stop = true;
                        return;
                    }
                    var result = Interpret(simple.Text, user);
                    outcome.Output.Append(result.Output);
                    outcome.Errors.Append(result.Error);
                    outcome.Code = result.Code;
                    // "set -e" does not stop for the command an "if" asks about.
                    if (result.Code != 0 && outcome.StopOnError && !condition) outcome.Stop = true;
                    break;
                case Choice choice:
                    var chosen = false;
                    foreach (var (test, body) in choice.Arms)
                    {
                        RunNodes(test, user, outcome, script, condition: true);
                        if (outcome.Code != 0) continue;
                        chosen = true;
                        RunNodes(body, user, outcome, script);
                        break;
                    }
                    if (!chosen)
                    {
                        outcome.Code = 0;
                        RunNodes(choice.Otherwise, user, outcome, script);
                    }
                    break;
                case Loop loop:
                    var earlier = _substitutionErrors.Length;
                    var values = Tokenize(loop.Words).Where(t => !t.Operator).SelectMany(t => Expand(t.Text, user)).SelectMany(Counted)
                        // Only as many as could be run, or a few braces side by side fill the memory.
                        .Take(MostRounds + 1).ToList();
                    outcome.Errors.Append(_substitutionErrors.ToString(earlier, _substitutionErrors.Length - earlier));
                    _substitutionErrors.Length = earlier;
                    outcome.Code = 0;
                    foreach (var value in values)
                    {
                        if (outcome.Stop || _exiting) break;
                        if (++outcome.Rounds > MostRounds || outcome.Output.Length > 200_000)
                        {
                            outcome.Errors.Append("The simulated server stops a loop this long.\n");
                            outcome.Code = 1;
                            outcome.Stop = true;
                            break;
                        }
                        _variables[loop.Name] = value;
                        RunNodes(loop.Body, user, outcome, script);
                    }
                    break;
            }
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(&&|\|)\s*(if|for)\s")]
    private static partial System.Text.RegularExpressions.Regex JoinedCompound();

    [System.Text.RegularExpressions.GeneratedRegex(@"'[^']*'")]
    private static partial System.Text.RegularExpressions.Regex Quoted();

    [System.Text.RegularExpressions.GeneratedRegex(@"\A(.*)\{([^{}]*,[^{}]*)\}(.*)\z")]
    private static partial System.Text.RegularExpressions.Regex Choices();

    // "{1..5}" in the list of a "for" counts from the one to the other.
    private static IEnumerable<string> Counted(string word)
    {
        if (Choices().Match(word) is { Success: true } choices)
            return choices.Groups[2].Value.Split(',').Take(MostRounds).SelectMany(c => Counted(choices.Groups[1].Value + c + choices.Groups[3].Value));
        var match = Range().Match(word);
        if (!match.Success || !int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var from)
            || !int.TryParse(match.Groups[3].Value, CultureInfo.InvariantCulture, out var to) || Math.Abs((long)to - from) > MostRounds)
            return [word];
        return Enumerable.Range(0, Math.Abs(to - from) + 1)
            .Select(n => match.Groups[1].Value + (from + (to < from ? -n : n)).ToString(CultureInfo.InvariantCulture) + match.Groups[4].Value);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\A(.*)\{(\d+)\.\.(\d+)\}(.*)\z")]
    private static partial System.Text.RegularExpressions.Regex Range();

    // A line split at its semicolons and line ends, leaving alone the ones inside quotes and $( ).
    private static IEnumerable<string> Statements(string line)
    {
        var from = 0;
        var depth = 0;
        var quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\' && quote != '\'') i++;
            else if (quote != '\0') quote = c == quote ? '\0' : quote;
            else if (c is '"' or '\'' or '`') quote = c;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
            {
                var end = line.IndexOf('\n', i);
                yield return line[from..i].Trim();
                if (end < 0) yield break;
                from = end + 1;
                i = end;
            }
            else if (c is ';' or '\n' && depth <= 0)
            {
                var piece = line[from..i].Trim();
                if (piece.Length > 0) yield return piece;
                from = i + 1;
            }
        }
        if (from < line.Length && line[from..].Trim() is { Length: > 0 } last) yield return last;
    }

    /// <summary>The value of the sum inside $(( )): whole numbers, the usual operators and variables.</summary>
    private string Arithmetic(string expression, string user)
    {
        var at = 0;
        // Counted across brackets as well, so no line can run the whole app out of stack.
        var depth = 0;
        string? problem = null;
        string Next(params string[] operators)
        {
            while (at < expression.Length && char.IsWhiteSpace(expression[at])) at++;
            foreach (var op in operators)
                if (string.CompareOrdinal(expression, at, op, 0, op.Length) == 0)
                {
                    at += op.Length;
                    return op;
                }
            return "";
        }
        string[][] levels = [["||"], ["&&"], ["==", "!="], ["<=", ">=", "<", ">"], ["+", "-"], ["*", "/", "%"]];
        long Binary(int level)
        {
            if (level == levels.Length) return Unary();
            var left = Binary(level + 1);
            while (problem is null && Next(levels[level]) is { Length: > 0 } op)
            {
                var right = Binary(level + 1);
                if (op is "/" or "%" && right == 0)
                {
                    problem = "division by 0";
                    break;
                }
                left = op switch
                {
                    "||" => left != 0 || right != 0 ? 1 : 0,
                    "&&" => left != 0 && right != 0 ? 1 : 0,
                    "==" => left == right ? 1 : 0,
                    "!=" => left != right ? 1 : 0,
                    "<=" => left <= right ? 1 : 0,
                    ">=" => left >= right ? 1 : 0,
                    "<" => left < right ? 1 : 0,
                    ">" => left > right ? 1 : 0,
                    "+" => unchecked(left + right),
                    "-" => unchecked(left - right),
                    "*" => unchecked(left * right),
                    "/" => right == -1 ? unchecked(-left) : left / right,
                    _ => right == -1 ? 0 : left % right,
                };
            }
            return left;
        }
        long Unary()
        {
            if (depth > MostDeep) { problem ??= "expression too deeply nested"; return 0; }
            depth++;
            try { return Operand(); }
            finally { depth--; }
        }
        long Operand()
        {
            if (Next("-") != "") return unchecked(-Unary());
            if (Next("!") != "") return Unary() == 0 ? 1 : 0;
            if (Next("+") != "") return Unary();
            if (Next("(") != "")
            {
                var inside = Binary(0);
                if (Next(")") == "") problem ??= "missing `)'";
                return inside;
            }
            Next("$");
            var braced = Next("{") != "";
            var start = at;
            while (at < expression.Length && (char.IsAsciiLetterOrDigit(expression[at]) || expression[at] is '_' or '?')) at++;
            var word = expression[start..at];
            if (braced) Next("}");
            if (word.Length == 0) { problem ??= "syntax error: operand expected"; return 0; }
            if (word.Length > 1 && word[0] == '0') { problem ??= $"{word}: octal and hexadecimal numbers are not supported here"; return 0; }
            var text = char.IsAsciiDigit(word[0]) ? word : Value(word, user);
            if (text.Length == 0) return 0;
            if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) return number;
            problem ??= $"{text}: syntax error in expression";
            return 0;
        }

        var value = Binary(0);
        if (problem is null && expression.AsSpan(at).Trim().Length > 0) problem = "syntax error in expression";
        if (problem is null) return value.ToString(CultureInfo.InvariantCulture);
        _sumFailed = true;
        _substitutionErrors.Append($"bash: {expression.Trim()}: {problem}\n");
        return "";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\$[1-9@*]|\$\{(?!([A-Za-z_]\w*|\?)\})")]
    private static partial System.Text.RegularExpressions.Regex UnrunParameter();
}
