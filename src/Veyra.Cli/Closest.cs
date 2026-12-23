using System;
using System.Collections.Generic;
using System.Linq;

namespace Veyra.Cli;

/// <summary>Finds the name someone probably meant, for "did you mean" help.</summary>
internal static class Closest
{
    /// <summary>A name containing what was typed, or one at most two slips away. Null when none is that near.</summary>
    public static string? To(string typed, IEnumerable<string> names)
    {
        string[] all = names.ToArray();
        return (typed.Length >= 3 ? all.FirstOrDefault(n => n.Contains(typed, StringComparison.OrdinalIgnoreCase)) : null)
            ?? all.Select(n => (Name: n, Slips: Distance(typed, n))).Where(c => c.Slips <= 2 && c.Slips < typed.Length)
                  .OrderBy(c => c.Slips).Select(c => c.Name).FirstOrDefault();
    }

    /// <summary>Edits needed to turn one word into the other (Levenshtein), ignoring case.</summary>
    private static int Distance(string a, string b)
    {
        int[] row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int replaced = diagonal + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(replaced, Math.Min(row[j] + 1, row[j - 1] + 1));
            }
        }

        return row[b.Length];
    }
}
