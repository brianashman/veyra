using System;

namespace Veyra.Core.Time;

/// <summary>
/// A dated POSIX TZ rule segment describing the time-zone rule active from <paramref name="ValidFrom"/> onward.
/// </summary>
/// <param name="ValidFrom">The first UTC calendar date on which <paramref name="PosixTz"/> applies.</param>
/// <param name="PosixTz">A POSIX.1-2017 §8.3 <c>TZ</c> string (for example <c>"CST6CDT,M3.2.0,M11.1.0"</c>).</param>
public readonly record struct TimeZoneRuleSegment(DateOnly ValidFrom, string PosixTz);
