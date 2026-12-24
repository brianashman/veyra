using System.Text.RegularExpressions;
using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>
/// A simulated Rocky Linux web server, for the problems about firewalld: zones with their own rules, the running rules
/// apart from the saved ones, and a network card that belongs to one zone. The saved rules are the zone files, the
/// running ones are under /run, so both are saved with the rest of the machine.
/// </summary>
public sealed partial class SimMachine
{
    internal const string Nic = "ens160";
    internal const string Address = "192.168.56.20";
    internal const string HttpdConf = "/etc/httpd/conf/httpd.conf";
    internal const string StatusPage = "/var/www/html/status.html";
    internal const string HttpdRunning = "/run/httpd/httpd.pid";
    internal const string FirewalldRunning = "/run/firewalld/runtime";
    internal const string Connection = "/etc/NetworkManager/system-connections/ens160.nmconnection";
    internal const string FirewalldConf = "/etc/firewalld/firewalld.conf";
    internal const string Permissive = "/run/selinux/permissive";
    private const string AskedPort = "/var/lib/veyralab/sim-port";

    public bool IsRocky => Files.TryGetValue("/etc/os-release", out var release) && release.Content.Contains("ID=\"rocky\"", StringComparison.Ordinal);

    internal sealed record FirewallZone(string Name, string Target, SortedSet<string> Services, SortedSet<string> Ports)
    {
        public bool Lets(int port) => Ports.Any(p =>
        {
            var parts = p.Split('/');
            var range = parts[0].Split('-');
            return parts is [_, "tcp"] && int.TryParse(range[0], out var from) && int.TryParse(range[^1], out var to) && port >= from && port <= to;
        });
    }

    internal static readonly string[] ZoneNames = ["block", "dmz", "drop", "external", "home", "internal", "public", "trusted", "work"];

    internal static string UnitLink(string unit) => $"/etc/systemd/system/multi-user.target.wants/{unit}.service";

    private void SetUpRocky(int port)
    {
        Put("/etc/os-release", "NAME=\"Rocky Linux\"\nVERSION=\"10.1 (simulated)\"\nID=\"rocky\"\nID_LIKE=\"rhel centos fedora\"\nPRETTY_NAME=\"Rocky Linux 10.1 (simulated)\"\n");
        Put("/etc/selinux/config", "SELINUX=enforcing\nSELINUXTYPE=targeted\n");
        Put(HttpdConf, $"ServerRoot \"/etc/httpd\"\nListen {port}\nServerName localhost\nDocumentRoot \"/var/www/html\"\n");
        Put(StatusPage, "<p>veyra-ok status page</p>\n");
        Put(AskedPort, $"{port}\n", "root", "root", "600");
        Put(Connection, $"[connection]\nid={Nic}\ninterface-name={Nic}\ntype=ethernet\n", "root", "root", "600");
        Put(FirewalldConf, "DefaultZone=public\n");
        foreach (var name in ZoneNames)
        {
            var services = name switch
            {
                "public" => new SortedSet<string> { "cockpit", "dhcpv6-client", "http", "ssh" },
                "internal" or "home" => ["cockpit", "dhcpv6-client", "mdns", "samba-client", "ssh"],
                "work" or "dmz" or "external" => ["ssh"],
                _ => [],
            };
            var ports = name == "internal" ? new SortedSet<string> { $"{port}/tcp" } : [];
            SaveZone(new(name, name switch { "trusted" => "ACCEPT", "drop" => "DROP", "block" => "%%REJECT%%", _ => "default" }, services, ports));
        }
        Put(UnitLink("firewalld"), "");
        Put(UnitLink("httpd"), "");
        ReloadFirewall();
        StartHttpd();
    }

    internal FirewallZone SavedZone(string name)
    {
        var xml = Files.GetValueOrDefault($"/etc/firewalld/zones/{name}.xml")?.Content ?? "";
        var target = Regex.Match(xml, "<zone[^>]*target=\"([^\"]+)\"").Groups[1].Value;
        return new(name, target.Length > 0 ? target : "default",
            [.. Regex.Matches(xml, "<service name=\"([^\"]+)\"").Select(m => m.Groups[1].Value)],
            [.. Regex.Matches(xml, "<port port=\"([0-9-]+)\" protocol=\"([a-z]+)\"").Select(m => $"{m.Groups[1].Value}/{m.Groups[2].Value}")]);
    }

    internal void SaveZone(FirewallZone zone)
    {
        var target = zone.Target == "default" ? "" : $" target=\"{zone.Target}\"";
        var lines = zone.Services.Select(s => $"  <service name=\"{s}\"/>")
            .Concat(zone.Ports.Select(p => p.Split('/')).Select(p => $"  <port port=\"{p[0]}\" protocol=\"{p[1]}\"/>"));
        Put($"/etc/firewalld/zones/{zone.Name}.xml",
            $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<zone{target}>\n  <short>{zone.Name}</short>\n{string.Concat(lines.Select(l => l + "\n"))}</zone>\n");
    }

    internal string DefaultZone => Regex.Match(Files.GetValueOrDefault(FirewalldConf)?.Content ?? "", "(?m)^DefaultZone=(\\w+)") is { Success: true } m && ZoneNames.Contains(m.Groups[1].Value)
        ? m.Groups[1].Value : "public";

    /// <summary>The zone NetworkManager puts the card in, which is the default zone unless the connection names one.</summary>
    internal string ConnectionZone => Regex.Match(Files.GetValueOrDefault(Connection)?.Content ?? "", "(?m)^zone=(\\w+)") is { Success: true } m && ZoneNames.Contains(m.Groups[1].Value)
        ? m.Groups[1].Value : DefaultZone;

    internal void SetConnectionZone(string zone)
    {
        var rest = Regex.Replace(Files.GetValueOrDefault(Connection)?.Content ?? "[connection]\n", "(?m)^zone=.*\n", "");
        Put(Connection, rest + (zone.Length > 0 ? $"zone={zone}\n" : ""), "root", "root", "600");
    }

    // The running rules: the card's zone on the first line, then one line for each zone.
    internal (string Card, Dictionary<string, FirewallZone> Zones) Running()
    {
        var lines = (Files.GetValueOrDefault(FirewalldRunning)?.Content ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var zones = lines.Skip(1).Select(l => l.Split('|')).ToDictionary(p => p[0],
            p => new FirewallZone(p[0], p[1], [.. p[2].Split(',', StringSplitOptions.RemoveEmptyEntries)], [.. p[3].Split(',', StringSplitOptions.RemoveEmptyEntries)]));
        return (lines.FirstOrDefault() ?? "public", zones);
    }

    internal void SaveRunning(string card, IEnumerable<FirewallZone> zones) =>
        Put(FirewalldRunning, card + "\n" + string.Concat(zones.Select(z => $"{z.Name}|{z.Target}|{string.Join(',', z.Services)}|{string.Join(',', z.Ports)}\n")), "root", "root", "600");

    internal void ReloadFirewall() => SaveRunning(ConnectionZone, ZoneNames.Select(SavedZone));

    internal void StartHttpd()
    {
        var port = Regex.Match(Files.GetValueOrDefault(HttpdConf)?.Content ?? "", "(?m)^Listen (\\d+)\\s*$");
        if (port.Success) Put(HttpdRunning, port.Groups[1].Value + "\n");
        else Files.Remove(HttpdRunning);
    }

    internal int? HttpdPort => int.TryParse(Files.GetValueOrDefault(HttpdRunning)?.Content.Trim(), out var port) ? port : null;

    /// <summary>Answers a Rocky check by looking at the machine, where a real VM would run its script.</summary>
    internal bool RockyHolds(string command)
    {
        if (!int.TryParse(Files.GetValueOrDefault(AskedPort)?.Content.Trim(), out var port)) return false;
        bool Is(string type) => command == RockyCatalog.Instance
            .Probe(new() { Type = type, Args = new() { ["port"] = port.ToString(), ["url"] = "/status.html" } }).Command;
        var on = Files.ContainsKey(FirewalldRunning);
        var (card, running) = Running();
        if (Is("rocky_port_open")) return on && running[card].Lets(port) && SavedZone(card).Lets(port);
        if (Is("rocky_page")) return HttpdPort == port && (Files.GetValueOrDefault(StatusPage)?.Content.Contains("veyra-ok", StringComparison.Ordinal) ?? false);
        if (Is("rocky_httpd_running")) return HttpdPort is not null && Files.ContainsKey(UnitLink("httpd"));
        if (Is("rocky_selinux_enforcing"))
            return !Files.ContainsKey(Permissive) && (Files.GetValueOrDefault("/etc/selinux/config")?.Content.Split('\n').Any(l => l.StartsWith("SELINUX=enforcing", StringComparison.Ordinal)) ?? false);
        if (Is("rocky_firewall_guards"))
            return on && Files.ContainsKey(UnitLink("firewalld")) && SavedZone(card).Target != "ACCEPT"
                && !running[card].Ports.Concat(SavedZone(card).Ports).Any(p => p.Split('/')[0].Split('-') is [var from, var to] && int.Parse(to) - int.Parse(from) > 1000);
        return false;
    }
}

public sealed partial class SimCommands
{
    /// <summary>The commands that differ on Rocky. Null leaves the command to the rest of the shell.</summary>
    private Result? Rocky(string command, List<string> args, string user) => command switch
    {
        "firewall-cmd" => FirewallCmd(args, user),
        "nmcli" => Nmcli(args, user),
        "systemctl" => RockyUnits(args, user),
        "ss" or "netstat" => new Result("State  Recv-Q Send-Q Local Address:Port  Peer Address:Port Process\n"
            + "LISTEN 0      128          0.0.0.0:22         0.0.0.0:*     users:((\"sshd\"))\n"
            + (machine.HttpdPort is { } at ? $"LISTEN 0      511{("*:" + at),17}{"*:*",14}     users:((\"httpd\"))\n" : "")),
        "curl" => RockyCurl(args),
        "ip" => new Result(args.Any(a => a.StartsWith('r'))
            ? $"default via 192.168.56.1 dev {SimMachine.Nic} proto static metric 100\n192.168.56.0/24 dev {SimMachine.Nic} proto kernel scope link src {SimMachine.Address}\n"
            : $"1: lo: <LOOPBACK,UP> mtu 65536\n    inet 127.0.0.1/8 scope host lo\n2: {SimMachine.Nic}: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500\n    inet {SimMachine.Address}/24 brd 192.168.56.255 scope global {SimMachine.Nic}\n"),
        "getenforce" => new Result(machine.Files.ContainsKey(SimMachine.Permissive) ? "Permissive\n" : "Enforcing\n"),
        "sestatus" => new Result($"SELinux status:                 enabled\nCurrent mode:                   {(machine.Files.ContainsKey(SimMachine.Permissive) ? "permissive" : "enforcing")}\nMode from config file:          enforcing\n"),
        "setenforce" => SetEnforce(args, user),
        "uname" => new Result(args.Contains("-r") ? "6.12.0-124.el10.x86_64\n" : args.Contains("-a") ? $"Linux {machine.Name} 6.12.0-124.el10.x86_64 #1 SMP x86_64 GNU/Linux\n" : "Linux\n"),
        "help" => new Result("A simulated Rocky Linux web server. These work here:\n"
            + "  firewall-cmd   zones and rules (--get-active-zones, --list-all, --add-port, --permanent, --reload)\n"
            + "  nmcli          the network connection and its zone\n  systemctl      httpd and firewalld\n"
            + "  ss, curl, ip   what is listening, what answers, addresses\n  getenforce     whether SELinux is enforcing\n"
            + "  sudo, cat, ls, grep, nano and the other everyday commands\n"),
        "ufw" or "nft" or "apt" or "apt-get" or "dpkg" => Fail($"bash: {command}: command not found", 127),
        _ => null,
    };

    private Result SetEnforce(List<string> args, string user)
    {
        if (user != "root") return Fail("setenforce:  security_setenforce() failed:  Permission denied");
        if (args is ["0" or "Permissive"]) machine.Put(SimMachine.Permissive, "");
        else if (args is ["1" or "Enforcing"]) machine.Files.Remove(SimMachine.Permissive);
        else return Fail("usage:  setenforce [ Enforcing | Permissive | 1 | 0 ]");
        return new Result("");
    }

    private Result RockyCurl(List<string> args)
    {
        var url = args.LastOrDefault(a => !a.StartsWith('-') && (a.Contains("localhost") || a.Contains('.') || a.Contains(':'))) ?? "";
        var parts = Regex.Match(url, @"^(?:http://)?([^/:]+)(?::(\d+))?(/.*)?$");
        var host = parts.Groups[1].Value;
        var port = parts.Groups[2].Success ? int.Parse(parts.Groups[2].Value) : 80;
        if (host is not ("localhost" or "127.0.0.1" or SimMachine.Address or SimMachine.HostName) && host != machine.Name)
            return Fail($"curl: (6) Could not resolve host: {host}", 6);
        if (machine.HttpdPort != port) return Fail($"curl: (7) Failed to connect to {host} port {port}: Couldn't connect to server", 7);
        var path = parts.Groups[3].Value is "" or "/" ? "/index.html" : parts.Groups[3].Value;
        return machine.Files.TryGetValue("/var/www/html" + path, out var page) && !page.IsDirectory
            ? new Result(page.Content)
            : new Result("<title>404 Not Found</title>\n<h1>Not Found</h1>\n");
    }

    private Result RockyUnits(List<string> args, string user)
    {
        var words = args.Where(a => !a.StartsWith('-')).ToList();
        if (words is ["daemon-reload"]) return user == "root" ? new Result("") : Fail("Failed to reload daemon: Interactive authentication required.");
        if (words is not [var verb, var name]) return Fail("The simulated server supports: systemctl status|start|stop|restart|reload|enable|disable|is-active|is-enabled UNIT");
        var unit = name.EndsWith(".service", StringComparison.Ordinal) ? name[..^8] : name;
        if (unit is not ("httpd" or "firewalld")) return Fail($"Unit {unit}.service could not be found.", 4);
        var web = unit == "httpd";
        var active = machine.Files.ContainsKey(web ? SimMachine.HttpdRunning : SimMachine.FirewalldRunning);
        var enabled = machine.Files.ContainsKey(SimMachine.UnitLink(unit));
        if (verb is "start" or "stop" or "restart" or "reload" or "enable" or "disable" && user != "root")
            return Fail($"Failed to {verb} {unit}.service: Interactive authentication required.");

        void Run(bool on)
        {
            if (!on) machine.Files.Remove(web ? SimMachine.HttpdRunning : SimMachine.FirewalldRunning);
            else if (web) machine.StartHttpd();
            else machine.ReloadFirewall();
        }
        switch (verb)
        {
            case "start":
                if (!active) Run(true);
                return new Result("");
            case "restart": Run(true); return new Result("");
            case "reload":
                if (!active) return Fail($"{unit}.service is not active, cannot reload.");
                Run(true);
                return new Result("");
            case "stop": Run(false); return new Result("");
            case "enable" or "disable":
                if (verb == "enable") machine.Put(SimMachine.UnitLink(unit), "");
                else machine.Files.Remove(SimMachine.UnitLink(unit));
                if (args.Contains("--now")) Run(verb == "enable");
                return new Result("");
            case "is-active": return new Result(active ? "active\n" : "inactive\n", active ? 0 : 3);
            case "is-enabled": return new Result(enabled ? "enabled\n" : "disabled\n", enabled ? 0 : 1);
            case "status":
                return new Result($"● {unit}.service - {(web ? "The Apache HTTP Server" : "firewalld - dynamic firewall daemon")}\n"
                    + $"     Loaded: loaded (/usr/lib/systemd/system/{unit}.service; {(enabled ? "enabled" : "disabled")})\n"
                    + $"     Active: {(active ? "active (running)" : "inactive (dead)")}\n"
                    + (web && machine.HttpdPort is { } at ? $"     Status: \"Server configured, listening on: port {at}\"\n" : ""), active ? 0 : 3);
            default: return Fail($"Unknown command verb {verb}.");
        }
    }

    private Result Nmcli(List<string> args, string user)
    {
        var line = string.Join(' ', args);
        const string nic = SimMachine.Nic;
        if (line is $"-g GENERAL.CONNECTION device show {nic}") return new Result(nic + "\n");
        if (line is "connection show" or "con show" or "c") return new Result($"NAME    UUID                                  TYPE      DEVICE\n{nic}  5b1e3c7a-9d4f-4a21-b6e8-1f0c2d9a7e31  ethernet  {nic}\n");
        if (line is "device status" or "device" or "d") return new Result($"DEVICE  TYPE      STATE      CONNECTION\n{nic}  ethernet  connected  {nic}\nlo      loopback  unmanaged  --\n");
        if (line == $"device show {nic}") return new Result($"GENERAL.DEVICE:                         {nic}\nGENERAL.STATE:                          100 (connected)\nGENERAL.CONNECTION:                     {nic}\nIP4.ADDRESS[1]:                         {SimMachine.Address}/24\n");
        if (line is $"connection show {nic}" or $"con show {nic}")
            return new Result($"connection.id:                          {nic}\nconnection.interface-name:              {nic}\nconnection.zone:                        {Regex.Match(machine.Files.GetValueOrDefault(SimMachine.Connection)?.Content ?? "", "(?m)^zone=(\\w+)").Groups[1].Value switch { "" => "--", var z => z }}\n");
        if (args is ["connection" or "con" or "c", "modify" or "mod", nic, "connection.zone", var zone])
        {
            if (user != "root") return Fail("Error: Failed to modify connection: Insufficient privileges", 1);
            if (zone.Length > 0 && !SimMachine.ZoneNames.Contains(zone)) return Fail($"Error: invalid zone '{zone}'.");
            machine.SetConnectionZone(zone);
            return new Result("");
        }
        if (line is $"device reapply {nic}" or $"connection up {nic}" or $"con up {nic}")
        {
            if (user != "root") return Fail("Error: Insufficient privileges", 1);
            if (machine.Files.ContainsKey(SimMachine.FirewalldRunning)) machine.SaveRunning(machine.ConnectionZone, machine.Running().Zones.Values);
            return new Result($"Connection successfully reapplied to device '{nic}'.\n");
        }
        return Fail($"The simulated server supports: nmcli connection show [{nic}], device status, device show {nic}, connection modify {nic} connection.zone ZONE, device reapply {nic}");
    }

    private Result FirewallCmd(List<string> args, string user)
    {
        if (args.Count == 0 || args.Contains("--help") || args.Contains("-h"))
            return new Result("Usage: firewall-cmd [--permanent] [--zone=ZONE] OPTION\n  --state  --reload  --runtime-to-permanent\n  --get-default-zone  --set-default-zone=ZONE  --get-zones  --get-active-zones  --get-zone-of-interface=IF\n"
                + "  --list-all  --list-all-zones  --list-ports  --list-services\n  --add-port=PORT/tcp  --remove-port=PORT/tcp  --query-port=PORT/tcp\n  --add-service=NAME  --remove-service=NAME  --query-service=NAME\n  --change-interface=IF  --get-target  --set-target=TARGET\n");
        var running = machine.Files.ContainsKey(SimMachine.FirewalldRunning);
        if (args is ["--state"]) return running ? new Result("running\n") : Fail("not running", 252);
        if (user != "root") return Fail("Authorization failed.\n    Make sure polkit agent is running or run the application as superuser.", 253);
        if (!running) return Fail("FirewallD is not running", 252);

        var permanent = args.Contains("--permanent");
        var quiet = args.Contains("--quiet") || args.Contains("-q");
        var chosen = args.FirstOrDefault(a => a.StartsWith("--zone=", StringComparison.Ordinal))?[7..];
        var todo = args.Where(a => a is not ("--permanent" or "--quiet" or "-q") && !a.StartsWith("--zone=", StringComparison.Ordinal)).ToList();
        if (chosen is not null && !SimMachine.ZoneNames.Contains(chosen)) return Fail($"Error: INVALID_ZONE: {chosen}", 112);
        if (todo.Count == 0) return Fail("usage: see firewall-cmd help", 2);

        var (card, live) = machine.Running();
        var name = chosen ?? machine.DefaultZone;
        var zone = permanent ? machine.SavedZone(name) : live[name];
        Result Say(string text, int code = 0) => new(quiet ? "" : text + "\n", code);
        Result Done() => Say("success");
        void Keep()
        {
            if (permanent) machine.SaveZone(zone);
            else machine.SaveRunning(card, live.Values);
        }
        string Heading(string z)
        {
            var marks = new[] { z == machine.DefaultZone ? "default" : null, !permanent && z == card ? "active" : null }.Where(m => m is not null).ToArray();
            return marks.Length > 0 ? $"{z} ({string.Join(", ", marks)})" : z;
        }
        string Listing(SimMachine.FirewallZone z) =>
            $"{Heading(z.Name)}\n  target: {z.Target}\n  ingress-priority: 0\n  egress-priority: 0\n  icmp-block-inversion: no\n"
            + $"  interfaces: {(z.Name == (permanent ? machine.ConnectionZone : card) ? SimMachine.Nic : "")}\n  sources: \n  services: {string.Join(' ', z.Services)}\n"
            + $"  ports: {string.Join(' ', z.Ports)}\n  protocols: \n  forward: yes\n  masquerade: no\n  forward-ports: \n  source-ports: \n  icmp-blocks: \n  rich rules: ";

        var results = new List<Result>();
        foreach (var option in todo)
        {
            var equals = option.IndexOf('=');
            var (verb, value) = equals < 0 ? (option, "") : (option[..equals], option[(equals + 1)..]);
            switch (verb)
            {
                case "--reload" or "--complete-reload": machine.ReloadFirewall(); (card, live) = machine.Running(); results.Add(Done()); break;
                case "--runtime-to-permanent":
                    foreach (var each in live.Values) machine.SaveZone(each);
                    machine.SetConnectionZone(card == machine.DefaultZone ? "" : card);
                    results.Add(Done());
                    break;
                case "--get-default-zone": results.Add(Say(machine.DefaultZone)); break;
                case "--set-default-zone":
                    if (!SimMachine.ZoneNames.Contains(value)) return Fail($"Error: INVALID_ZONE: {value}", 112);
                    machine.Put(SimMachine.FirewalldConf, $"DefaultZone={value}\n");
                    machine.SaveRunning(machine.ConnectionZone, live.Values);
                    results.Add(Done());
                    break;
                case "--get-zones": results.Add(Say(string.Join(' ', SimMachine.ZoneNames))); break;
                case "--get-active-zones": results.Add(Say($"{Heading(card).Replace(", active", "")}\n  interfaces: {SimMachine.Nic}")); break;
                case "--get-zone-of-interface":
                    results.Add(value == SimMachine.Nic ? Say(permanent ? machine.ConnectionZone : card) : Say("no zone", 2));
                    break;
                case "--list-all": results.Add(Say(Listing(zone))); break;
                case "--list-all-zones": results.Add(Say(string.Join("\n\n", SimMachine.ZoneNames.Select(z => Listing(permanent ? machine.SavedZone(z) : live[z]))))); break;
                case "--list-ports": results.Add(Say(string.Join(' ', zone.Ports))); break;
                case "--list-services": results.Add(Say(string.Join(' ', zone.Services))); break;
                case "--list-rich-rules": results.Add(Say("")); break;
                case "--get-target":
                    if (!permanent) return Fail("Error: --get-target is only available with --permanent", 2);
                    results.Add(Say(zone.Target));
                    break;
                case "--set-target":
                    if (!permanent) return Fail("Error: --set-target is only available with --permanent", 2);
                    if (value is not ("default" or "ACCEPT" or "DROP" or "%%REJECT%%")) return Fail($"Error: INVALID_TARGET: {value}", 109);
                    zone = zone with { Target = value };
                    Keep();
                    results.Add(Done());
                    break;
                case "--query-port": results.Add(zone.Ports.Contains(value) ? Say("yes") : Say("no", 1)); break;
                case "--query-service": results.Add(zone.Services.Contains(value) ? Say("yes") : Say("no", 1)); break;
                case "--add-port" or "--remove-port" or "--add-service" or "--remove-service":
                    var port = verb.EndsWith("port", StringComparison.Ordinal);
                    if (port && !Regex.IsMatch(value, @"^\d{1,5}(-\d{1,5})?/(tcp|udp|sctp|dccp)$"))
                        return Fail($"Error: INVALID_PORT: bad port (most likely missing protocol), correct syntax is portid[-portid]/protocol", 102);
                    if (!port && value is not ("cockpit" or "dhcpv6-client" or "dns" or "http" or "https" or "mdns" or "samba" or "samba-client" or "smtp" or "ssh"))
                        return Fail($"Error: INVALID_SERVICE: {value}", 101);
                    var set = port ? zone.Ports : zone.Services;
                    var add = verb.StartsWith("--add", StringComparison.Ordinal);
                    if (!(add ? set.Add(value) : set.Remove(value)))
                        results.Add(Say($"Warning: {(add ? "ALREADY_ENABLED" : "NOT_ENABLED")}: '{value.Replace('/', ':')}' {(add ? "already in" : "not in")} '{name}'\nsuccess"));
                    else
                    {
                        Keep();
                        results.Add(Done());
                    }
                    break;
                case "--change-interface" or "--add-interface":
                    if (value != SimMachine.Nic) return Fail($"Error: INVALID_INTERFACE: {value}", 108);
                    if (permanent)
                    {
                        // NetworkManager owns the card, so firewalld writes the zone into its connection, which applies at once.
                        machine.SetConnectionZone(name);
                        machine.SaveRunning(name, live.Values);
                        results.Add(Say($"The interface is under control of NetworkManager, setting zone to '{name}'.\nsuccess"));
                    }
                    else
                    {
                        card = name;
                        machine.SaveRunning(card, live.Values);
                        results.Add(Done());
                    }
                    break;
                case "--add-rich-rule" or "--remove-rich-rule" or "--new-service" or "--new-zone" or "--add-source" or "--add-forward-port":
                    return Fail($"{verb} is not part of the simulated server. Ports and services are.", 2);
                default: return Fail($"usage: see firewall-cmd help\nfirewall-cmd: error: unrecognized arguments: {option}", 2);
            }
        }
        return new Result(string.Concat(results.Select(r => r.Output)), results[^1].Code);
    }
}
