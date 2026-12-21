using System;
using System.Collections.Generic;
using System.Text;

namespace Veyra.Core.Text;

/// <summary>Naming patterns such as <c>{org3}-WS-{seq4}</c>. Only the documented tokens are allowed.</summary>
internal static class NamePattern
{
    private static readonly string[] _tokens = ["org3", "slug", "netbios", "seq4", "first", "last"];

    /// <summary>Returns the first unknown or malformed token of <paramref name="pattern"/>, or null when the pattern is valid.</summary>
    public static string? FindProblem(string pattern)
    {
        int i = 0;
        while (i < pattern.Length)
        {
            if (pattern[i] == '{')
            {
                int close = pattern.IndexOf('}', i);
                if (close < 0)
                {
                    return "unterminated token";
                }

                string token = pattern[(i + 1)..close];
                if (Array.IndexOf(_tokens, token) < 0)
                {
                    return "unknown token {" + token + "}";
                }

                i = close + 1;
            }
            else if (pattern[i] == '}')
            {
                return "unmatched }";
            }
            else
            {
                i++;
            }
        }

        return null;
    }

    public static string Apply(string pattern, IReadOnlyDictionary<string, string> values)
    {
        var output = new StringBuilder(pattern.Length + 16);
        int i = 0;
        while (i < pattern.Length)
        {
            if (pattern[i] == '{')
            {
                int close = pattern.IndexOf('}', i);
                string token = pattern[(i + 1)..close];
                output.Append(values.TryGetValue(token, out string? value) ? value : throw new InvalidOperationException("No value for token {" + token + "} in pattern " + pattern));
                i = close + 1;
            }
            else
            {
                output.Append(pattern[i]);
                i++;
            }
        }

        return output.ToString();
    }
}
