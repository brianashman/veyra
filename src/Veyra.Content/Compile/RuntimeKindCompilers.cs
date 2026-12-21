using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Veyra.Content.Model;
using Veyra.Core.Definitions;
using Veyra.Core.World;

namespace Veyra.Content.Compile;

/// <summary>Compilers for the kinds that configure the simulation: platform, sensors, behaviors and the blueprint.</summary>
internal static class RuntimeKindCompilers
{
    public static PlatformProfile? Platform(KindReader r, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["family", "ephemeralPorts", "clock", "lsassProcessId", "images", "lineage"], []))
        {
            return null;
        }

        ContentNode ports = spec.Get("ephemeralPorts")!;
        ContentNode clock = spec.Get("clock")!;
        ContentNode lsass = spec.Get("lsassProcessId")!;
        r.Object(ports, "ephemeralPorts", ["min", "max"], []);
        r.Object(clock, "clock", ["driftPpm", "offsetSeconds"], []);
        r.Object(lsass, "lsassProcessId", ["min", "max"], []);
        int portMin = r.Int(ports, "min") ?? 49152;
        int portMax = r.Int(ports, "max") ?? 65535;
        if (portMin < 1024 || portMax > 65535 || portMin >= portMax)
        {
            r.Schema(ports, "Ephemeral ports must satisfy 1024 <= min < max <= 65535.");
        }

        ImmutableArray<ImageSpec>.Builder images = ImmutableArray.CreateBuilder<ImageSpec>();
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (ContentNode image in r.List(spec, "images"))
        {
            if (!r.Object(image, "image", ["key", "path", "fileVersion", "description", "product", "company", "originalFileName"], []))
            {
                continue;
            }

            string key = r.Str(image, "key") ?? string.Empty;
            if (!keys.Add(key))
            {
                r.Error(ContentDiagnosticCodes.DuplicateId, image, "Duplicate image key: " + key);
                continue;
            }

            images.Add(new ImageSpec(key, r.Str(image, "path") ?? string.Empty, r.Str(image, "fileVersion") ?? string.Empty, r.Str(image, "description") ?? string.Empty, r.Str(image, "product") ?? string.Empty, r.Str(image, "company") ?? string.Empty, r.Str(image, "originalFileName") ?? string.Empty));
        }

        ImmutableArray<LineageRule>.Builder lineage = ImmutableArray.CreateBuilder<LineageRule>();
        foreach (ContentNode rule in r.List(spec, "lineage"))
        {
            if (!r.Object(rule, "lineage rule", ["parent", "children"], []))
            {
                continue;
            }

            string parent = r.Str(rule, "parent") ?? string.Empty;
            ImmutableArray<string> children = r.StringList(rule, "children");
            foreach (string child in children.Add(parent))
            {
                if (!keys.Contains(child))
                {
                    r.Error(ContentDiagnosticCodes.ReferenceNotFound, rule, "Lineage refers to an unknown image: " + child);
                }
            }

            lineage.Add(new LineageRule(parent, children));
        }

        Distribution drift = r.Dist(clock, "driftPpm") ?? Distribution.Fixed(0);
        Distribution offset = r.Dist(clock, "offsetSeconds") ?? Distribution.Fixed(0);
        return new PlatformProfile(id, r.Str(spec, "family") ?? string.Empty, portMin, portMax, drift, offset, r.Int(lsass, "min") ?? 600, r.Int(lsass, "max") ?? 1100, images.ToImmutable(), lineage.ToImmutable());
    }

    public static SensorProfile? Sensor(KindReader r, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["source"], ["audit", "events"]))
        {
            return null;
        }

        string source = r.Str(spec, "source") ?? string.Empty;
        string[] known = ["windows.security", "windows.sysmon", "windows.terminalservices", "windows.system", "dns.zeek", "firewall.pfsense"];
        if (Array.IndexOf(known, source) < 0)
        {
            r.Schema(spec.Get("source"), "Unknown source: " + source);
            return null;
        }

        AuditSettings? audit = null;
        if (spec.Get("audit") is { } auditNode && r.Object(auditNode, "audit", ["logonSuccess", "logonFailure", "logoff", "specialLogon", "credentialValidation", "kerberosAuthentication", "accountManagement", "processCreation", "processCommandLine"], []))
        {
            bool Flag(string name) => r.Bool(auditNode, name) ?? false;
            audit = new AuditSettings(Flag("logonSuccess"), Flag("logonFailure"), Flag("logoff"), Flag("specialLogon"), Flag("credentialValidation"), Flag("kerberosAuthentication"), Flag("accountManagement"), Flag("processCreation"), Flag("processCommandLine"));
        }

        if (source == "windows.security" && audit is null)
        {
            r.Schema(spec, "A windows.security profile needs an audit section.");
        }

        ImmutableArray<int>.Builder events = ImmutableArray.CreateBuilder<int>();
        foreach (ContentNode e in r.List(spec, "events", required: false))
        {
            if (e.Kind == NodeKind.Whole && e.IntegerValue is >= 1 and <= 255)
            {
                events.Add((int)e.IntegerValue);
            }
            else
            {
                r.Schema(e, "Sysmon event ids are integers 1 to 255.");
            }
        }

        return new SensorProfile(id, source, audit, events.ToImmutable());
    }

    public static SensorPosture? Posture(KindReader r, string id, ContentNode root, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["deployments"], []))
        {
            return null;
        }

        ImmutableArray<SensorDeployment>.Builder deployments = ImmutableArray.CreateBuilder<SensorDeployment>();
        foreach (ContentNode deployment in r.List(spec, "deployments"))
        {
            if (!r.Object(deployment, "deployment", ["role", "profiles"], []))
            {
                continue;
            }

            string roleText = r.Str(deployment, "role") ?? string.Empty;
            if (!Enum.TryParse(roleText, out HostRole role) || !Enum.IsDefined(role))
            {
                r.Schema(deployment.Get("role"), "Unknown host role: " + roleText);
                continue;
            }

            deployments.Add(new SensorDeployment(role, r.StringList(deployment, "profiles")));
        }

        return new SensorPosture(id, root.Get("metadata")?.Get("title")?.StringValue ?? id, deployments.ToImmutable());
    }

    public static BehaviorProfile? Behavior(KindReader r, string id, ContentNode spec)
    {
        string baseKind = spec.Get("base")?.StringValue ?? string.Empty;
        switch (baseKind)
        {
            case "employee":
                {
                    if (!r.Object(spec, "spec", ["base", "presence", "day", "web", "errors", "launches"], []))
                    {
                        return null;
                    }

                    ContentNode presence = spec.Get("presence")!;
                    ContentNode day = spec.Get("day")!;
                    ContentNode web = spec.Get("web")!;
                    ContentNode errors = spec.Get("errors")!;
                    r.Object(presence, "presence", ["workingDayAttendance"], []);
                    r.Object(day, "day", ["arrivalLocal", "workDuration"], []);
                    r.Object(web, "web", ["sessionsPerHour", "pagesPerSession"], []);
                    r.Object(errors, "errors", ["passwordTypoProbability"], []);
                    ImmutableArray<LaunchSpec>.Builder launches = ImmutableArray.CreateBuilder<LaunchSpec>();
                    foreach (ContentNode launch in r.List(spec, "launches"))
                    {
                        if (r.Object(launch, "launch", ["image", "probabilityPerDay", "startAfterLogon"], ["lifetime"]))
                        {
                            launches.Add(new LaunchSpec(r.Str(launch, "image") ?? string.Empty, Probability(r, launch, "probabilityPerDay"), r.Dist(launch, "startAfterLogon") ?? Distribution.Fixed(0), r.Dist(launch, "lifetime", required: false)));
                        }
                    }

                    var employee = new EmployeeBehavior(
                        Probability(r, presence, "workingDayAttendance"),
                        r.Dist(day, "arrivalLocal") ?? Distribution.Fixed(8 * 3600),
                        r.Dist(day, "workDuration") ?? Distribution.Fixed(8 * 3600),
                        r.Dist(web, "sessionsPerHour") ?? Distribution.Fixed(1),
                        r.Dist(web, "pagesPerSession") ?? Distribution.Fixed(3),
                        Probability(r, errors, "passwordTypoProbability"),
                        launches.ToImmutable());
                    return new BehaviorProfile(id, baseKind, employee, null, null, null);
                }

            case "remote-worker":
                {
                    if (!r.Object(spec, "spec", ["base", "presence", "day"], []))
                    {
                        return null;
                    }

                    ContentNode presence = spec.Get("presence")!;
                    ContentNode day = spec.Get("day")!;
                    r.Object(presence, "presence", ["probabilityPerWorkday"], []);
                    r.Object(day, "day", ["arrivalLocal", "sessionLength"], []);
                    var worker = new RemoteWorkerBehavior(Probability(r, presence, "probabilityPerWorkday"), r.Dist(day, "arrivalLocal") ?? Distribution.Fixed(9 * 3600), r.Dist(day, "sessionLength") ?? Distribution.Fixed(4 * 3600));
                    return new BehaviorProfile(id, baseKind, null, worker, null, null);
                }

            case "external-scanner":
                {
                    if (!r.Object(spec, "spec", ["base", "scanner"], []))
                    {
                        return null;
                    }

                    ContentNode scanner = spec.Get("scanner")!;
                    r.Object(scanner, "scanner", ["probesPerDay", "ports"], []);
                    ImmutableArray<int>.Builder ports = ImmutableArray.CreateBuilder<int>();
                    foreach (ContentNode p in r.List(scanner, "ports"))
                    {
                        if (p.Kind == NodeKind.Whole && p.IntegerValue is >= 1 and <= 65535)
                        {
                            ports.Add((int)p.IntegerValue);
                        }
                        else
                        {
                            r.Schema(p, "Ports are integers 1 to 65535.");
                        }
                    }

                    return new BehaviorProfile(id, baseKind, null, null, new ScannerBehavior(r.Dist(scanner, "probesPerDay") ?? Distribution.Fixed(0), ports.ToImmutable()), null);
                }

            case "system":
                {
                    if (!r.Object(spec, "spec", ["base", "lookups", "reboot"], []))
                    {
                        return null;
                    }

                    ImmutableArray<ServiceLookup>.Builder lookups = ImmutableArray.CreateBuilder<ServiceLookup>();
                    foreach (ContentNode lookup in r.List(spec, "lookups"))
                    {
                        if (r.Object(lookup, "lookup", ["name", "everyHours"], []))
                        {
                            double every = r.Double(lookup, "everyHours") ?? 24;
                            if (every is <= 0 or > 168)
                            {
                                r.Schema(lookup, "everyHours must be in (0, 168].");
                                continue;
                            }

                            lookups.Add(new ServiceLookup(r.Str(lookup, "name") ?? string.Empty, every));
                        }
                    }

                    ContentNode reboot = spec.Get("reboot")!;
                    r.Object(reboot, "reboot", ["day", "startLocal", "downtime"], []);
                    string dayText = r.Str(reboot, "day") ?? "sunday";
                    if (!Enum.TryParse(dayText, ignoreCase: true, out DayOfWeek rebootDay))
                    {
                        r.Schema(reboot.Get("day"), "day must be a weekday name.");
                    }

                    var system = new SystemBehavior(lookups.ToImmutable(), rebootDay, r.Dist(reboot, "startLocal") ?? Distribution.Fixed(3 * 3600), r.Dist(reboot, "downtime") ?? Distribution.Fixed(120));
                    return new BehaviorProfile(id, baseKind, null, null, null, system);
                }

            default:
                r.Schema(spec.Get("base"), "base must be employee, remote-worker, external-scanner or system.");
                return null;
        }
    }

    public static EnvironmentBlueprint? Blueprint(KindReader r, string id, ContentNode root, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["industry", "size", "site", "naming", "platform", "hosts", "network", "datasets", "misconfigurations", "behaviors", "sensorPosture"], []))
        {
            return null;
        }

        bool valid = true;
        ContentNode size = spec.Get("size")!.Get("employees") ?? spec.Get("size")!;
        valid &= r.Object(spec.Get("size"), "size", ["employees"], []);
        valid &= r.Object(size, "employees", ["default", "min", "max"], []);
        int min = r.Int(size, "min") ?? 8;
        int max = r.Int(size, "max") ?? 60;
        int dflt = r.Int(size, "default") ?? 25;
        if (min < 1 || max < min || dflt < min || dflt > max)
        {
            r.Schema(size, "employees must satisfy min <= default <= max.");
        }

        ContentNode site = spec.Get("site")!;
        valid &= r.Object(site, "site", ["timeZone", "holidayCalendar"], []);
        ContentNode naming = spec.Get("naming")!;
        valid &= r.Object(naming, "naming", ["workstations", "users", "domain"], []);
        ContentNode hosts = spec.Get("hosts")!;
        valid &= r.Object(hosts, "hosts", ["workstations", "servers", "network"], []);
        ContentNode workstations = hosts.Get("workstations")!;
        valid &= r.Object(workstations, "workstations", ["os", "installAgeDays"], []);
        ContentNode os = workstations.Get("os")!;
        valid &= r.Object(os, "os", ["catalog", "recency"], []);

        foreach ((string label, string? pattern) in new[] { ("naming.workstations", r.Str(naming, "workstations")), ("naming.users", r.Str(naming, "users")), ("naming.domain", r.Str(naming, "domain")) })
        {
            if (pattern is not null && Veyra.Core.Text.NamePattern.FindProblem(pattern) is { } problem)
            {
                r.Schema(naming, $"{label}: {problem}.");
            }
        }

        ImmutableArray<HostBlueprint> servers = ReadHosts(r, hosts, "servers", true);
        ImmutableArray<HostBlueprint> devices = ReadHosts(r, hosts, "network", false);

        ContentNode network = spec.Get("network")!;
        valid &= r.Object(network, "network", ["workstations", "mobile", "publicFirewall", "adversary", "remoteWorker", "scanner", "internet"], []);
        ContentNode ws = network.Get("workstations")!;
        ContentNode fw = network.Get("publicFirewall")!;
        ContentNode rw = network.Get("remoteWorker")!;
        ContentNode sc = network.Get("scanner")!;
        ContentNode inet = network.Get("internet")!;
        valid &= r.Object(ws, "network.workstations", ["prefix", "firstHost"], []);
        valid &= r.Object(network.Get("mobile"), "network.mobile", ["prefix"], []);
        valid &= r.Object(fw, "network.publicFirewall", ["prefix", "min", "max"], []);
        valid &= r.Object(network.Get("adversary"), "network.adversary", ["prefix"], []);
        valid &= r.Object(rw, "network.remoteWorker", ["prefix", "min", "max"], []);
        valid &= r.Object(sc, "network.scanner", ["prefix", "min", "max"], []);
        valid &= r.Object(inet, "network.internet", ["prefixA", "prefixB"], []);
        if (!valid)
        {
            return null;
        }

        var plan = new NetworkPlan(
            r.Str(ws, "prefix") ?? string.Empty,
            r.Int(ws, "firstHost") ?? 100,
            r.Str(network.Get("mobile")!, "prefix") ?? string.Empty,
            r.Str(fw, "prefix") ?? string.Empty,
            r.Int(fw, "min") ?? 2,
            r.Int(fw, "max") ?? 250,
            r.Str(network.Get("adversary")!, "prefix") ?? string.Empty,
            r.Str(rw, "prefix") ?? string.Empty,
            r.Int(rw, "min") ?? 2,
            r.Int(rw, "max") ?? 250,
            r.Str(sc, "prefix") ?? string.Empty,
            r.Int(sc, "min") ?? 2,
            r.Int(sc, "max") ?? 250,
            r.Str(inet, "prefixA") ?? string.Empty,
            r.Str(inet, "prefixB") ?? string.Empty);

        ContentNode datasets = spec.Get("datasets")!;
        string[] datasetKeys = ["givenNames", "surnames", "organizationPrefixes", "organizationSuffixes", "departments", "jobTitles", "internetDestinations", "platformEndpoints", "sprayAccountNames"];
        valid &= r.Object(datasets, "datasets", datasetKeys, []);
        ImmutableDictionary<string, string>.Builder datasetMap = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (string key in datasetKeys)
        {
            datasetMap[key] = r.Str(datasets, key) ?? string.Empty;
        }
        ContentNode behaviors = spec.Get("behaviors")!;
        valid &= r.Object(behaviors, "behaviors", ["employee", "remoteWorker", "scanner", "system"], []);
        ContentNode posture = spec.Get("sensorPosture")!;
        valid &= r.Object(posture, "sensorPosture", ["default"], []);

        ImmutableArray<MisconfigurationSpec>.Builder misconfigurations = ImmutableArray.CreateBuilder<MisconfigurationSpec>();
        foreach (ContentNode m in r.List(spec, "misconfigurations"))
        {
            if (r.Object(m, "misconfiguration", ["kind"], ["probability", "share", "count", "patternFamily"]))
            {
                misconfigurations.Add(new MisconfigurationSpec(r.Str(m, "kind") ?? string.Empty, r.Double(m, "probability", required: false) ?? 0, r.Double(m, "share", required: false) ?? 0, r.Int(m, "count", required: false) ?? 0, r.Str(m, "patternFamily", required: false)));
            }
        }

        return new EnvironmentBlueprint(
            id,
            root.Get("metadata")?.Get("title")?.StringValue ?? id,
            dflt,
            min,
            max,
            r.Str(site, "timeZone") ?? string.Empty,
            r.Str(site, "holidayCalendar") ?? string.Empty,
            r.Str(spec, "platform") ?? string.Empty,
            r.Str(naming, "workstations") ?? string.Empty,
            r.Str(naming, "users") ?? string.Empty,
            r.Str(naming, "domain") ?? string.Empty,
            r.Str(os, "catalog") ?? string.Empty,
            r.Double(os, "recency") ?? 0.5,
            r.Dist(workstations, "installAgeDays") ?? Distribution.Fixed(365),
            servers,
            devices,
            plan,
            datasetMap.ToImmutable(),
            misconfigurations.ToImmutable(),
            r.Str(behaviors, "employee") ?? string.Empty,
            r.Str(behaviors, "remoteWorker") ?? string.Empty,
            r.Str(behaviors, "scanner") ?? string.Empty,
            r.Str(behaviors, "system") ?? string.Empty,
            r.Str(posture, "default") ?? string.Empty);
    }

    private static ImmutableArray<HostBlueprint> ReadHosts(KindReader r, ContentNode hosts, string key, bool servers)
    {
        ImmutableArray<HostBlueprint>.Builder list = ImmutableArray.CreateBuilder<HostBlueprint>();
        foreach (ContentNode host in r.List(hosts, key))
        {
            string[] optional = servers ? ["os"] : ["product", "build"];
            string[] required = servers ? ["name", "role", "address"] : ["name", "role", "address", "product", "build"];
            if (!r.Object(host, "host", required, optional))
            {
                continue;
            }

            if (r.Str(host, "name") is { } hostName && Veyra.Core.Text.NamePattern.FindProblem(hostName) is { } hostProblem)
            {
                r.Schema(host.Get("name"), "name: " + hostProblem + ".");
            }

            string roleText = r.Str(host, "role") ?? string.Empty;
            if (!Enum.TryParse(roleText, out HostRole role) || !Enum.IsDefined(role))
            {
                r.Schema(host.Get("role"), "Unknown host role: " + roleText);
                continue;
            }

            string catalog = string.Empty;
            double recency = 0;
            if (servers)
            {
                ContentNode os = host.Get("os") ?? ContentNode.Null();
                if (r.Object(os, "os", ["catalog", "recency"], []))
                {
                    catalog = r.Str(os, "catalog") ?? string.Empty;
                    recency = r.Double(os, "recency") ?? 0.5;
                }
            }

            list.Add(new HostBlueprint(r.Str(host, "name") ?? string.Empty, role, r.Str(host, "address") ?? string.Empty, catalog, recency, r.Str(host, "product", required: false), r.Str(host, "build", required: false)));
        }

        return list.ToImmutable();
    }

    private static double Probability(KindReader r, ContentNode node, string key)
    {
        double value = r.Double(node, key) ?? 0;
        if (value is < 0 or > 1)
        {
            r.Schema(node.Get(key), $"'{key}' must be between 0 and 1.");
        }

        return value;
    }
}
