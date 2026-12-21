using System;
using System.Globalization;

namespace Veyra.Core.Definitions;

/// <summary>Parsers for the value notations of content files (scenario DSL §3.1).</summary>
internal static class ValueParsers
{
    /// <summary>Parses an ISO 8601 duration (<c>PT15M</c>, <c>P2D</c>, <c>PT8H20M</c>, <c>PT0.5S</c>) into seconds.</summary>
    public static bool TryParseDurationSeconds(string text, out double seconds)
    {
        seconds = 0;
        if (text.Length < 3 || text[0] != 'P')
        {
            return false;
        }

        bool inTime = false;
        int start = 1;
        double total = 0;
        bool any = false;
        for (int i = 1; i < text.Length; i++)
        {
            char c = text[i];
            if (c == 'T')
            {
                if (inTime || i != start)
                {
                    return false;
                }

                inTime = true;
                start = i + 1;
                continue;
            }

            if (char.IsAsciiDigit(c) || c == '.')
            {
                continue;
            }

            if (!double.TryParse(text.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                return false;
            }

            double unit = (c, inTime) switch
            {
                ('D', false) => 86400,
                ('H', true) => 3600,
                ('M', true) => 60,
                ('S', true) => 1,
                ('W', false) => 604800,
                _ => -1,
            };
            if (unit < 0)
            {
                return false;
            }

            total += value * unit;
            any = true;
            start = i + 1;
        }

        seconds = total;
        return any && start == text.Length;
    }

    /// <summary>Parses a local time of day <c>HH:mm</c> into seconds since midnight.</summary>
    public static bool TryParseTimeOfDaySeconds(string text, out double seconds)
    {
        seconds = 0;
        if (text.Length != 5 || text[2] != ':' || !int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int hours) || !int.TryParse(text.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) || hours > 23 || minutes > 59)
        {
            return false;
        }

        seconds = (hours * 3600) + (minutes * 60);
        return true;
    }

    /// <summary>Parses a number, a duration or a time of day into a double (seconds for the latter two).</summary>
    public static bool TryParseQuantity(string text, out double value)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || TryParseDurationSeconds(text, out value) || TryParseTimeOfDaySeconds(text, out value);
}
