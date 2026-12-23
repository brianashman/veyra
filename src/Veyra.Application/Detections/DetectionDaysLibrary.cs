using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Application.Investigations;
using Veyra.Core.Randomness;

namespace Veyra.Application.Detections;

/// <summary>One thing that happened in generated days: an attack, or normal activity that can look like one.</summary>
/// <param name="Id">Episode identifier, unique within the days.</param>
/// <param name="Day">Day of the window it starts on, from 1.</param>
/// <param name="Attack">Whether an intruder caused it.</param>
/// <param name="Title">What it was, in one sentence.</param>
/// <param name="RecordIds">The records it caused.</param>
public sealed record DetectionEpisode(string Id, int Day, bool Attack, string Title, ImmutableArray<string> RecordIds);

/// <summary>Several days of one kind of signal, with what really happened, for trying detection rules against.</summary>
/// <param name="Organization">Generated organization name.</param>
/// <param name="DnsDomain">Generated domain.</param>
/// <param name="WindowStart">Start of the first day, ISO 8601 UTC. Working hours are in UTC.</param>
/// <param name="Days">Number of days.</param>
/// <param name="Records">Records ordered by time then id.</param>
/// <param name="Episodes">What happened, ordered by the first record.</param>
public sealed record DetectionDays(
    string Organization,
    string DnsDomain,
    string WindowStart,
    int Days,
    ImmutableArray<InvestigationRecord> Records,
    ImmutableArray<DetectionEpisode> Episodes);

/// <summary>
/// Generates days that hold several attacks of one kind, done in different ways, among normal activity that resembles
/// them. A scenario tells one story; a detection rule needs many, close enough together that no setting is free.
/// Field names and values follow the records of the scenario engine. The same signal and seed give the same days.
/// </summary>
public static partial class DetectionDaysLibrary
{
    /// <summary>Failed and successful network logons on a file server (4625 and 4624).</summary>
    public const string FailedLogons = "failed-logons";

    /// <summary>Process starts from Sysmon (event 1) with the commands that list users, groups and the network.</summary>
    public const string DiscoveryCommands = "discovery-commands";

    /// <summary>DNS lookups as Zeek records them.</summary>
    public const string RegularLookups = "regular-lookups";

    private const int DayCount = 5;
    private static readonly DateTime _start = new(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Gets the signals that days can be generated for.</summary>
    public static ImmutableArray<string> Signals { get; } = [FailedLogons, DiscoveryCommands, RegularLookups];

    /// <summary>Generates the days for one signal.</summary>
    /// <param name="signal">One of <see cref="Signals"/>.</param>
    /// <param name="seed">Deterministic seed.</param>
    /// <returns>The records and what really happened.</returns>
    /// <exception cref="ArgumentException">The signal is not known.</exception>
    public static DetectionDays Generate(string signal, ulong seed)
    {
        var world = new Days(signal, seed);
        switch (signal)
        {
            case FailedLogons: BuildLogons(world); break;
            case DiscoveryCommands: BuildCommands(world); break;
            case RegularLookups: BuildLookups(world); break;
            default: throw new ArgumentException("Unknown signal: " + signal, nameof(signal));
        }

        return world.Finish();
    }

    /// <summary>The records and episodes being written.</summary>
    private sealed class Days
    {
        private static readonly string[] _companies = ["Alder", "Birchfield", "Cobalt", "Dunmore", "Elmstead", "Fairview", "Glenrock", "Harbor"];
        private static readonly string[] _trades = ["Accounting", "Logistics", "Dental", "Engineering", "Legal", "Supply", "Design", "Realty"];
        private static readonly string[] _given = ["amy", "ben", "carla", "david", "elena", "farid", "grace", "hugo", "ines", "jon", "kira", "liam", "mona", "nils", "olga", "pavel", "rosa", "sam", "tara", "victor"];
        private static readonly string[] _family = ["adams", "brandt", "costa", "duarte", "evans", "fischer", "garcia", "hughes", "ito", "jensen", "kovac", "lopez", "meyer", "novak", "owens", "perez", "quinn", "rossi", "silva", "tanaka"];

        private readonly DeterministicRandom _random;
        private readonly List<InvestigationRecord> _records = [];
        private readonly List<DetectionEpisode> _episodes = [];
        private readonly ulong _domain1, _domain2, _domain3;
        private int _next;

        public Days(string signal, ulong seed)
        {
            _random = DeterministicRandom.Open(RandomStreamKey.Root(seed).Child("detection-days").Child(signal));
            string company = Pick(_companies);
            string trade = Pick(_trades);
            Organization = company + " " + trade;
            NetBios = company.ToUpperInvariant();
            Domain = "ad." + company.ToLowerInvariant() + trade.ToLowerInvariant() + ".example";
            _domain1 = (ulong)Between(1_000_000_000, 2_000_000_000);
            _domain2 = (ulong)Between(1_000_000_000, 2_000_000_000);
            _domain3 = (ulong)Between(1_000_000_000, 2_000_000_000);

            var names = new List<string>();
            while (names.Count < 40)
            {
                string name = Pick(_given)[0] + Pick(_family);
                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            }

            Users = [.. names];
        }

        public string Organization { get; }

        public string NetBios { get; }

        public string Domain { get; }

        /// <summary>Gets the people of the company, all different.</summary>
        public ImmutableArray<string> Users { get; }

        public int Between(int min, int max) => _random.NextInt32(min, max + 1);

        public T Pick<T>(IReadOnlyList<T> from) => from[_random.NextInt32(0, from.Count)];

        public double Around(double value, double share) => value * (1 + (share * ((2 * _random.NextDouble()) - 1)));

        public DateTime At(int day, int hour, int minute) => _start.AddDays(day - 1).AddHours(hour).AddMinutes(minute).AddSeconds(Between(0, 59));

        public string Sid(string account)
        {
            int rid = 1100;
            foreach (char c in account)
            {
                rid = ((rid * 31) + c) % 8000;
            }

            return string.Create(CultureInfo.InvariantCulture, $"S-1-5-21-{_domain1}-{_domain2}-{_domain3}-{rid + 1100}");
        }

        public ulong Number() => (ulong)Between(0x100000, 0xffffff);

        public string Add(DateTime time, string source, string host, int eventId, params (string Name, string Value)[] fields)
        {
            _next++;
            string id = string.Create(CultureInfo.InvariantCulture, $"dd-{_next:D6}");
            _records.Add(new InvestigationRecord(
                id,
                time.ToString("O", CultureInfo.InvariantCulture),
                source,
                host,
                eventId,
                [.. fields.Select(f => new InvestigationField(f.Name, f.Value))]));
            return id;
        }

        public void Episode(bool attack, string title, List<string> records)
        {
            if (records.Count == 0)
            {
                throw new InvalidOperationException("An episode needs records: " + title);
            }

            _episodes.Add(new DetectionEpisode(string.Empty, 0, attack, title, [.. records]));
        }

        public DetectionDays Finish()
        {
            var records = _records.OrderBy(r => r.Time, StringComparer.Ordinal).ThenBy(r => r.Id, StringComparer.Ordinal).ToImmutableArray();
            var times = records.ToDictionary(r => r.Id, r => r.Time, StringComparer.Ordinal);
            var episodes = _episodes
                .OrderBy(e => times[e.RecordIds[0]], StringComparer.Ordinal)
                .Select((e, i) => e with
                {
                    Id = string.Create(CultureInfo.InvariantCulture, $"e{i + 1}"),
                    Day = (DateTime.Parse(times[e.RecordIds[0]], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) - _start).Days + 1,
                })
                .ToImmutableArray();
            return new DetectionDays(Organization, Domain, _start.ToString("O", CultureInfo.InvariantCulture), DayCount, records, episodes);
        }
    }
}
