using System.Globalization;
using System.Text;

namespace Veyra.Labs.Simulated;

/// <summary>diff in its plain form, and xargs.</summary>
public sealed partial class SimCommands
{
    private Result Diff(List<string> args, string stdin, string user)
    {
        var quiet = args.Remove("-q") | args.Remove("--brief");
        if (args.FirstOrDefault(a => a.Length > 1 && a[0] == '-') is { } option)
            return Fail($"diff: the simulated server only has plain diff and -q, not {option}", 2);
        if (args.Count < 2) return Fail($"diff: missing operand after '{(args.Count == 0 ? "diff" : args[0])}'\ndiff: Try 'diff --help' for more information.", 2);
        var sides = new List<List<string>>();
        var errors = new StringBuilder();
        foreach (var name in args.Take(2))
        {
            var (content, why) = name == "-" ? (stdin, null) : Read(Full(name), user);
            if (why is not null) errors.Append($"diff: {name}: {why}\n");
            sides.Add(why is null ? Lines(content!) : []);
        }
        if (errors.Length > 0) return new Result("", 2, errors.ToString());
        var (left, right) = (sides[0], sides[1]);
        if (left.SequenceEqual(right)) return new Result("");
        if (quiet) return new Result($"Files {args[0]} and {args[1]} differ\n", 1);
        if ((long)left.Count * right.Count > 4_000_000) return Fail("diff: these files are too large for the simulated server", 2);

        // The longest run of lines the two share, worked out from the ends.
        var common = new int[left.Count + 1, right.Count + 1];
        for (var i = left.Count - 1; i >= 0; i--)
            for (var j = right.Count - 1; j >= 0; j--)
                common[i, j] = left[i] == right[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);

        static string Span(int from, int to) => from == to ? from.ToString(CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{from},{to}");
        var output = new StringBuilder();
        int a = 0, b = 0;
        while (a < left.Count || b < right.Count)
        {
            if (a < left.Count && b < right.Count && left[a] == right[b]) { a++; b++; continue; }
            int fromA = a, fromB = b;
            while ((a < left.Count || b < right.Count) && !(a < left.Count && b < right.Count && left[a] == right[b]))
                if (b >= right.Count || (a < left.Count && common[a + 1, b] >= common[a, b + 1])) a++;
                else b++;
            var removed = a > fromA;
            var added = b > fromB;
            output.Append(removed ? Span(fromA + 1, a) : Span(fromA, fromA))
                .Append(removed && added ? 'c' : removed ? 'd' : 'a')
                .Append(added ? Span(fromB + 1, b) : Span(fromB, fromB)).Append('\n');
            for (var i = fromA; i < a; i++) output.Append("< ").Append(left[i]).Append('\n');
            if (removed && added) output.Append("---\n");
            for (var j = fromB; j < b; j++) output.Append("> ").Append(right[j]).Append('\n');
        }
        return new Result(output.ToString(), 1);
    }

    /// <summary>"xargs COMMAND": the command once, with the words of its input added.</summary>
    private Result Xargs(List<string> args, string stdin, string user)
    {
        var words = stdin.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var one = args is ["-n", "1", ..] or ["-n1", ..];
        if (one) args = args[(args[0] == "-n1" ? 1 : 2)..];
        var none = args.Remove("-r") | args.Remove("--no-run-if-empty");
        if (args.Count > 0 && args[0].StartsWith('-')) return Fail($"xargs: the simulated server only has -r and -n 1, not {args[0]}");
        if (args.Count == 0) args = ["echo"];
        if (words.Length > 1000) return Fail("xargs: the simulated server stops at 1000 words");
        if (words.Length == 0 && none) return new Result("");
        var batches = one && words.Length > 0 ? words.Select(w => new[] { w }) : [words];
        var output = new StringBuilder();
        var errors = new StringBuilder();
        var code = 0;
        foreach (var batch in batches)
        {
            var result = Execute([.. args, .. batch], "", user);
            output.Append(result.Output);
            errors.Append(result.Error);
            // xargs answers 123 when a command it ran failed.
            if (result.Code != 0) code = 123;
        }
        return new Result(output.ToString(), code, errors.ToString());
    }
}
