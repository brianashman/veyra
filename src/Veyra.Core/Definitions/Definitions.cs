using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Veyra.Core.Randomness;
using Veyra.Core.Text;
using Veyra.Core.World;

namespace Veyra.Core.Definitions;

/// <summary>An entry of a <c>TimeZoneCatalog</c>.</summary>
internal sealed record TimeZoneEntry(string Id, string WindowsId, string Posix);

internal enum HolidayRuleKind
{
    Fixed,
    NthWeekday,
}

/// <summary>A holiday rule: a fixed date (optionally observed on the nearest weekday) or the n-th (or last, -1) weekday of a month.</summary>
internal sealed record HolidayRule(string Name, HolidayRuleKind Kind, int Month, int Day, DayOfWeek Weekday, int Nth, bool Observed);

/// <summary>A <c>HolidayCalendar</c>.</summary>
internal sealed class HolidayCalendar
{
    public HolidayCalendar(string id, string region, ImmutableArray<HolidayRule> rules)
    {
        Id = id;
        Region = region;
        Rules = rules;
    }

    public string Id { get; }

    public string Region { get; }

    public ImmutableArray<HolidayRule> Rules { get; }

    public bool IsHoliday(DateOnly date) => NameOf(date) is not null;

    public string? NameOf(DateOnly date)
    {
        foreach (HolidayRule rule in Rules)
        {
            // A fixed holiday observed on a weekday can fall in the neighbouring year (1 January on a Saturday is observed on 31 December).
            for (int year = date.Year; year <= date.Year + 1; year++)
            {
                if (Resolve(rule, year) == date)
                {
                    return rule.Name;
                }
            }
        }

        return null;
    }

    private static DateOnly Resolve(HolidayRule rule, int year)
    {
        if (rule.Kind == HolidayRuleKind.Fixed)
        {
            var date = new DateOnly(year, rule.Month, rule.Day);
            if (!rule.Observed)
            {
                return date;
            }

            return date.DayOfWeek switch
            {
                DayOfWeek.Saturday => date.AddDays(-1),
                DayOfWeek.Sunday => date.AddDays(1),
                _ => date,
            };
        }

        if (rule.Nth > 0)
        {
            var first = new DateOnly(year, rule.Month, 1);
            int offset = ((int)rule.Weekday - (int)first.DayOfWeek + 7) % 7;
            return first.AddDays(offset + (7 * (rule.Nth - 1)));
        }

        var last = new DateOnly(year, rule.Month, DateTime.DaysInMonth(year, rule.Month));
        int back = ((int)last.DayOfWeek - (int)rule.Weekday + 7) % 7;
        return last.AddDays(-back);
    }
}

/// <summary>A released OS build (content packs §7).</summary>
internal sealed record OsBuildEntry(string Id, string Family, string Product, ImmutableArray<string> Editions, string DisplayVersion, int Build, DateOnly ReleasedOn, DateOnly? ServicingEnds);

/// <summary>A typed catalog of OS builds with temporal validity (CT-1, CT-2, CT-3).</summary>
internal sealed class OsBuildCatalog
{
    public OsBuildCatalog(string id, string type, DateOnly horizon, ImmutableArray<OsBuildEntry> entries)
    {
        Id = id;
        Type = type;
        Horizon = horizon;
        Entries = entries;
    }

    public string Id { get; }

    public string Type { get; }

    public DateOnly Horizon { get; }

    public ImmutableArray<OsBuildEntry> Entries { get; }

    /// <summary>Entries released on or before <paramref name="date"/>, newest first.</summary>
    public ImmutableArray<OsBuildEntry> ReleasedBy(DateOnly date)
    {
        List<OsBuildEntry> list = [];
        foreach (OsBuildEntry entry in Entries)
        {
            if (entry.ReleasedOn <= date)
            {
                list.Add(entry);
            }
        }

        list.Sort((a, b) => b.ReleasedOn.CompareTo(a.ReleasedOn));
        return [.. list];
    }

    /// <summary>
    /// Picks the build installed on <paramref name="installDate"/>: walking from the newest released entry, each entry is taken with
    /// probability <paramref name="recency"/>, otherwise the next older one (an adoption lag). Never returns an entry released after the date.
    /// </summary>
    public OsBuildEntry Pick(DateOnly installDate, double recency, DeterministicRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        ImmutableArray<OsBuildEntry> eligible = ReleasedBy(installDate);
        if (eligible.IsEmpty)
        {
            throw new InvalidOperationException($"Catalog {Id} has no build released by {installDate:yyyy-MM-dd}.");
        }

        for (int i = 0; i < eligible.Length - 1; i++)
        {
            if (random.NextBoolean(recency))
            {
                return eligible[i];
            }
        }

        return eligible[^1];
    }
}

/// <summary>An ATT&amp;CK technique of the pinned release.</summary>
internal sealed record AttackTechnique(string Id, string Name, ImmutableArray<string> Tactics, bool Revoked, bool Deprecated);

/// <summary>An <c>AttackCatalog</c> for one release.</summary>
internal sealed class AttackCatalog
{
    private readonly Dictionary<string, AttackTechnique> _byId = new(StringComparer.Ordinal);

    public AttackCatalog(string version, ImmutableArray<AttackTechnique> techniques)
    {
        Version = version;
        Techniques = techniques;
        foreach (AttackTechnique technique in techniques)
        {
            _byId[technique.Id] = technique;
        }
    }

    public string Version { get; }

    public ImmutableArray<AttackTechnique> Techniques { get; }

    public AttackTechnique? Find(string id) => _byId.GetValueOrDefault(id);
}

/// <summary>Parameter presets for an activity, for example an adversary client fingerprint.</summary>
internal sealed record ActivityProfile(string Id, string Activity, ImmutableDictionary<string, Distribution> Distributions, ImmutableDictionary<string, string> Text);

/// <summary>Windows advanced audit settings of a sensor profile.</summary>
internal sealed record AuditSettings(
    bool LogonSuccess,
    bool LogonFailure,
    bool Logoff,
    bool SpecialLogon,
    bool CredentialValidation,
    bool KerberosAuthentication,
    bool AccountManagement,
    bool ProcessCreation,
    bool ProcessCommandLine);

/// <summary>A sensor profile: which source it configures, and its settings.</summary>
internal sealed record SensorProfile(string Id, string Source, AuditSettings? Audit, ImmutableArray<int> SysmonEvents);

/// <summary>Where a posture deploys sensor profiles: on every host of a role.</summary>
internal sealed record SensorDeployment(HostRole Role, ImmutableArray<string> Profiles);

/// <summary>A <c>SensorPosture</c>: which sensor profiles run on which host roles.</summary>
internal sealed record SensorPosture(string Id, string Title, ImmutableArray<SensorDeployment> Deployments)
{
    public ImmutableArray<SensorProfile> ProfilesFor(HostRole role, IReadOnlyDictionary<string, SensorProfile> all)
    {
        ImmutableArray<SensorProfile>.Builder list = ImmutableArray.CreateBuilder<SensorProfile>();
        foreach (SensorDeployment deployment in Deployments)
        {
            if (deployment.Role == role)
            {
                foreach (string profile in deployment.Profiles)
                {
                    list.Add(all[profile]);
                }
            }
        }

        return list.ToImmutable();
    }
}

/// <summary>An executable of a platform profile.</summary>
internal sealed record ImageSpec(string Key, string Path, string FileVersion, string Description, string Product, string Company, string OriginalFileName);

/// <summary>Allowed process parents and children (platform lineage rules).</summary>
internal sealed record LineageRule(string Parent, ImmutableArray<string> Children);

/// <summary>A <c>PlatformProfile</c> for one OS family.</summary>
internal sealed record PlatformProfile(
    string Id,
    string Family,
    int EphemeralPortMin,
    int EphemeralPortMax,
    Distribution ClockDriftPpm,
    Distribution ClockOffsetSeconds,
    int LsassProcessIdMin,
    int LsassProcessIdMax,
    ImmutableArray<ImageSpec> Images,
    ImmutableArray<LineageRule> Lineage);

/// <summary>An optional program an employee launches during the day.</summary>
internal sealed record LaunchSpec(string Image, double ProbabilityPerDay, Distribution StartAfterLogon, Distribution? Lifetime);

/// <summary>Employee behavior parameters (simulation engine §5.2 subset).</summary>
internal sealed record EmployeeBehavior(
    double WorkingDayAttendance,
    Distribution ArrivalLocal,
    Distribution WorkDuration,
    Distribution WebSessionsPerHour,
    Distribution PagesPerSession,
    double PasswordTypoProbability,
    ImmutableArray<LaunchSpec> Launches);

/// <summary>A person who works through the Internet-exposed remote desktop service.</summary>
internal sealed record RemoteWorkerBehavior(double ProbabilityPerWorkday, Distribution ArrivalLocal, Distribution SessionLength);

/// <summary>Unsolicited Internet traffic at the edge.</summary>
internal sealed record ScannerBehavior(Distribution ProbesPerDay, ImmutableArray<int> Ports);

/// <summary>A periodic name lookup by a system service.</summary>
internal sealed record ServiceLookup(string Name, double EveryHours);

/// <summary>System behavior: periodic lookups and the weekly reboot window.</summary>
internal sealed record SystemBehavior(ImmutableArray<ServiceLookup> Lookups, DayOfWeek RebootDay, Distribution RebootStartLocal, Distribution RebootDowntime);

/// <summary>A <c>BehaviorProfile</c>. Exactly one section is present, matching <see cref="Base"/>.</summary>
internal sealed record BehaviorProfile(string Id, string Base, EmployeeBehavior? Employee, RemoteWorkerBehavior? RemoteWorker, ScannerBehavior? Scanner, SystemBehavior? System);

/// <summary>A host to create: a name pattern, role, address and OS catalog.</summary>
internal sealed record HostBlueprint(string NamePattern, HostRole Role, string Address, string OsCatalog, double OsRecency, string? Product, string? Build);

/// <summary>A blueprint misconfiguration with its probability or share.</summary>
internal sealed record MisconfigurationSpec(string Kind, double Probability, double Share, int Count, string? PatternFamily);

/// <summary>The addresses a blueprint draws from. All lie in private or documentation ranges (synthetic data policy).</summary>
internal sealed record NetworkPlan(
    string WorkstationPrefix,
    int WorkstationFirstHost,
    string MobilePrefix,
    string PublicFirewallPrefix,
    int PublicFirewallMin,
    int PublicFirewallMax,
    string AdversaryPrefix,
    string RemoteWorkerPrefix,
    int RemoteWorkerMin,
    int RemoteWorkerMax,
    string ScannerPrefix,
    int ScannerMin,
    int ScannerMax,
    string InternetPrefixA,
    string InternetPrefixB);

/// <summary>An <c>EnvironmentBlueprint</c> (Phase 1 subset).</summary>
internal sealed record EnvironmentBlueprint(
    string Id,
    string Title,
    int EmployeesDefault,
    int EmployeesMin,
    int EmployeesMax,
    string TimeZoneId,
    string HolidayCalendarId,
    string PlatformProfileId,
    string WorkstationNamePattern,
    string UserNamePattern,
    string DomainPattern,
    string WorkstationOsCatalog,
    double WorkstationOsRecency,
    Distribution InstallAgeDays,
    ImmutableArray<HostBlueprint> Servers,
    ImmutableArray<HostBlueprint> NetworkDevices,
    NetworkPlan Network,
    ImmutableDictionary<string, string> Datasets,
    ImmutableArray<MisconfigurationSpec> Misconfigurations,
    string EmployeeBehaviorId,
    string RemoteWorkerBehaviorId,
    string ScannerBehaviorId,
    string SystemBehaviorId,
    string DefaultPosture);

/// <summary>A template of a <c>TemplateSet</c>.</summary>
internal sealed record TemplateEntry(string Id, string Text, double Weight);

/// <summary>A <c>TemplateSet</c>: logic-less templates with a declared output format.</summary>
internal sealed record TemplateSet(string Id, string OutputFormat, ImmutableArray<string> Slots, ImmutableArray<TemplateEntry> Templates)
{
    public string Render(string templateId, IReadOnlyDictionary<string, object?> context)
    {
        foreach (TemplateEntry template in Templates)
        {
            if (template.Id == templateId)
            {
                return Mustache.Render(template.Text, context);
            }
        }

        throw new InvalidOperationException($"Template set {Id} has no template {templateId}.");
    }
}

/// <summary>The tables of a world: weighted datasets and plain lists, keyed by dataset name.</summary>
internal sealed record DatasetTables(ImmutableDictionary<string, WeightedTable> Weighted, ImmutableDictionary<string, ImmutableArray<string>> Lists);
