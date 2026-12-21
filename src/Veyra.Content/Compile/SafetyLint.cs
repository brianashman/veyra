using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Veyra.Core.Validation;

namespace Veyra.Content.Compile;

/// <summary>Safety lint (VY15xx, synthetic data policy): IPv4 literals in content must be private or documentation addresses.</summary>
internal static partial class SafetyLint
{
    public static void CheckAddresses(string path, string text, List<Diagnostic> diagnostics)
    {
        foreach (Match match in Ipv4().Matches(text))
        {
            if (!IsSynthetic(match))
            {
                int line = 1;
                for (int i = 0; i < match.Index; i++)
                {
                    if (text[i] == '\n')
                    {
                        line++;
                    }
                }

                diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.AddressNotSynthetic, $"The address {match.Value} is outside the private and documentation ranges.", new DiagnosticLocation(File: path, Line: line), "Use 10.0.0.0/8, 192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24 or 198.18.0.0/15."));
            }
        }
    }

    public static bool IsSyntheticAddress(string address) => Ipv4().Match(address) is { Success: true } m && IsSynthetic(m);

    private static bool IsSynthetic(Match m)
    {
        int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        int b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        int c = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        return a == 10 || (a == 192 && b == 0 && c == 2) || (a == 198 && b == 51 && c == 100) || (a == 203 && b == 0 && c == 113) || (a == 198 && b is 18 or 19) || a == 0 || a == 127 || a >= 224;
    }

    [GeneratedRegex(@"(?<![0-9.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![0-9])")]
    private static partial Regex Ipv4();
}
