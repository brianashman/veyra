using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Simulated;

/// <summary>
/// Networking commands as Ubuntu prints them, read from the same sockets, rules and hosts file that
/// ss, curl and ping use.
/// </summary>
public sealed partial class SimCommands
{
    private static readonly string[] NetworkNames =
        ["dig", "host", "hostnamectl", "ip", "nc", "netstat", "nslookup", "resolvectl", "ss", "ufw", "wget"];

    private const string OwnAddress = "10.0.2.15";
    private const string Gateway = "10.0.2.2";
    private const string UpstreamDns = "10.0.2.3";
    private const string StubDns = "127.0.0.53";

    private Result? NetworkTools(string command, List<string> args, string stdin, string user) => command switch
    {
        "ip" => Ip(args, user),
        "ss" => Ss(args, user),
        "hostnamectl" => HostnameControl(args),
        "netstat" => Netstat(args, user),
        "nc" or "netcat" => Netcat(args),
        "dig" => Dig(args),
        "nslookup" => Nslookup(args),
        "host" => HostLookup(args),
        "resolvectl" => Resolvectl(args),
        "wget" => Wget(args, user),
        "ufw" => Ufw(args, user),
        _ => null,
    };

    // ---- addresses and the host name ---------------------------------------------------------

    private Result Hostname(List<string> args) => new(args switch
    {
        ["-I" or "--all-ip-addresses"] => OwnAddress + " \n",
        ["-i" or "--ip-address"] => "127.0.1.1\n",
        _ => machine.Name + "\n",
    });

    private Result HostnameControl(List<string> args)
    {
        if (args.Count > 0 && args is not ["status"]) return Fail("The simulated server supports: hostnamectl [status]");
        var system = machine.Files.GetValueOrDefault("/etc/os-release")?.Content.Split('\n')
            .FirstOrDefault(l => l.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))?[12..].Trim('"');
        return new Result($" Static hostname: {machine.Name}\n       Icon name: computer-vm\n         Chassis: vm\n"
            + "  Virtualization: kvm\n" + $"Operating System: {system}\n          Kernel: Linux {(machine.IsRocky ? "6.12.0-124.el10.x86_64" : Kernel)}\n    Architecture: x86-64\n");
    }

    private sealed record Link(int Index, string Name, string Flags, string Properties, string State, string Hardware, string[] Addresses);

    private static readonly Link[] Links =
    [
        new(1, "lo", "LOOPBACK,UP,LOWER_UP", "mtu 65536 qdisc noqueue state UNKNOWN", "UNKNOWN",
            "link/loopback 00:00:00:00:00:00 brd 00:00:00:00:00:00",
            ["inet 127.0.0.1/8 scope host lo", "inet6 ::1/128 scope host noprefixroute"]),
        new(2, "enp0s3", "BROADCAST,MULTICAST,UP,LOWER_UP", "mtu 1500 qdisc fq_codel state UP", "UP",
            "link/ether 08:00:27:4e:66:a1 brd ff:ff:ff:ff:ff:ff",
            [$"inet {OwnAddress}/24 metric 100 brd 10.0.2.255 scope global dynamic enp0s3", "inet6 fe80::a00:27ff:fe4e:66a1/64 scope link"]),
    ];

    private Result Ip(List<string> args, string user)
    {
        var brief = false;
        var oneLine = false;
        var family = "";
        var rest = args.ToList();
        while (rest.Count > 0 && rest[0].StartsWith('-'))
        {
            if (rest[0] is "-br" or "-brief") brief = true;
            else if (rest[0] is "-o" or "-oneline") oneLine = true;
            else if (rest[0] == "-4") family = "inet ";
            else if (rest[0] == "-6") family = "inet6 ";
            else if (rest[0] is not ("-c" or "-color")) return Fail($"Option \"{rest[0]}\" is unknown, try \"ip -help\".", 255);
            rest.RemoveAt(0);
        }
        if (rest.Count == 0) return Fail("Usage: ip [ OPTIONS ] OBJECT { COMMAND | help }\n       where OBJECT := { address | link | route }", 255);
        var what = rest[0];
        var kind = "address".StartsWith(what, StringComparison.Ordinal) ? "address"
            : "route".StartsWith(what, StringComparison.Ordinal) ? "route"
            : "link".StartsWith(what, StringComparison.Ordinal) ? "link" : null;
        if (kind is null) return Fail($"Object \"{what}\" is unknown, try \"ip help\".");
        rest.RemoveAt(0);
        if (rest.Count > 0 && rest[0] is "add" or "del" or "delete" or "set" or "change" or "replace" or "flush")
            return user != "root" ? Fail("RTNETLINK answers: Operation not permitted", 2)
                : Fail("The simulated server's network settings cannot be changed with ip.");
        if (rest.Count > 0 && rest[0] is "show" or "list" or "ls" or "lst") rest.RemoveAt(0);
        if (rest.Count > 0 && rest[0] == "dev") rest.RemoveAt(0);

        if (kind == "route" && rest is ["get", ..]) return RouteGet(rest[1..], user);
        if (kind == "route" && rest.Contains("default"))
            return new Result(family == "inet6 " ? "" : $"default via {Gateway} dev enp0s3 proto dhcp src {OwnAddress} metric 100 \n");
        if (kind == "route")
            return new Result(family == "inet6 " ? "::1 dev lo proto kernel metric 256 pref medium\nfe80::/64 dev enp0s3 proto kernel metric 256 pref medium\n"
                : $"default via {Gateway} dev enp0s3 proto dhcp src {OwnAddress} metric 100 \n10.0.2.0/24 dev enp0s3 proto kernel scope link src {OwnAddress} metric 100 \n");

        var links = Links;
        if (rest.Count > 0)
        {
            links = [.. Links.Where(l => l.Name == rest[0])];
            if (links.Length == 0) return Fail($"Device \"{rest[0]}\" does not exist.");
        }
        var text = new StringBuilder();
        foreach (var link in links)
        {
            var addresses = link.Addresses.Where(a => a.StartsWith(family, StringComparison.Ordinal)).ToList();
            if (brief)
            {
                var shown = kind == "link"
                    ? $"{link.Hardware.Split(' ')[1]} <{link.Flags}> "
                    : string.Concat(addresses.Select(a => a.Split(' ')[1] + " "));
                text.Append($"{link.Name,-16} {link.State,-14} {shown}\n");
                continue;
            }
            if (oneLine)
            {
                // One line for each address, the rest of it after a backslash.
                if (kind == "link") text.Append($"{link.Index}: {link.Name}: <{link.Flags}> {link.Properties} mode DEFAULT group default qlen 1000\\    {link.Hardware}\n");
                else foreach (var address in addresses)
                    text.Append($"{link.Index}: {link.Name}    {address}\\       valid_lft forever preferred_lft forever\n");
                continue;
            }
            text.Append($"{link.Index}: {link.Name}: <{link.Flags}> {link.Properties}{(kind == "link" ? " mode DEFAULT" : "")} group default qlen 1000\n");
            text.Append($"    {link.Hardware}\n");
            if (kind == "link") continue;
            foreach (var address in addresses)
                text.Append($"    {address}\n       valid_lft forever preferred_lft forever\n");
        }
        return new Result(text.ToString());
    }

    private static string Service(int port) => port switch { 22 => "ssh", 53 => "domain", 80 => "http", 443 => "https", 8080 => "http-alt", _ => port.ToString(CultureInfo.InvariantCulture) };

    /// <summary>ss for sockets: -t, -u, -l, -a, -n, -p, -4, -6, -H and "sport = :PORT", laid out as iproute2 prints them.</summary>
    private Result Ss(List<string> args, string user)
    {
        var letters = "";
        // What is left after the options is a filter on ports, which may come as one quoted word or several.
        var words = new List<string>();
        foreach (var a in args)
        {
            if (words.Count > 0 || a.Length == 0 || a[0] != '-') words.AddRange(a.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            else if (a is "--no-header") letters += "H";
            else if (a is "--tcp") letters += "t";
            else if (a is "--udp") letters += "u";
            else if (a is "--listening") letters += "l";
            else if (a is "--numeric") letters += "n";
            else if (a is "--processes") letters += "p";
            else if (a is "--all") letters += "a";
            else if (a.Length > 1 && a[0] == '-' && a[1] != '-') letters += a[1..];
            else return Fail($"ss: unrecognized option '{a}'");
        }
        var filter = string.Concat(words.Where(w => w is not ("(" or ")")));
        var wanted = Regex.Match(filter, @"\A(sport|dport)(?:=|==|eq):([a-z0-9-]+)\z");
        int? port = null;
        if (filter.Length > 0)
        {
            var given = wanted.Groups[2].Value;
            port = int.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number
                : given switch { "ssh" => 22, "domain" => 53, "http" => 80, "https" => 443, "http-alt" => 8080, _ => null };
            if (!wanted.Success || port is null)
                return Fail($"ss: the simulated server only filters on one port, such as 'sport = :22', not '{string.Join(' ', words)}'");
        }
        if (letters.FirstOrDefault(c => !"tulnpa46xHrseo".Contains(c)) is var bad and not '\0')
            return Fail($"ss: invalid option -- '{bad}'\nUsage: ss [ OPTIONS ]\n       ss [ OPTIONS ] [ FILTER ]");
        if (letters.Contains('s'))
            return new Result("Total: 12\nTCP:   " + Sockets().Count() + " (estab 1, closed 0, orphaned 0, timewait 0)\n\nTransport Total     IP        IPv6\nRAW\t  0         0         0        \nUDP\t  2         2         0        \n"
                + $"TCP\t  {Sockets().Count(),-10}{Sockets().Count(s => !s.Address.Contains(':')),-10}{Sockets().Count(s => s.Address.Contains(':')),-9}\nINET\t  {Sockets().Count() + 2,-10}{Sockets().Count(s => !s.Address.Contains(':')) + 2,-10}{Sockets().Count(s => s.Address.Contains(':')),-9}\nFRAG\t  0         0         0        \n\n");
        var tcp = letters.Contains('t') || !letters.Contains('u');
        var udp = letters.Contains('u');
        // Only listening sockets are modelled; ss shows connected ones unless asked for -l or -a, so it lists none.
        var listening = letters.Contains('l') || letters.Contains('a');
        var rows = new List<(string Net, string State, string Queue, string Local, string Port, string Peer, string PeerPort, string Process)>();
        {
            foreach (var s in listening ? Sockets() : [])
            {
                if (port is { } only && (wanted.Groups[1].Value == "dport" || s.Port != only)) continue;
                if ((letters.Contains('4') && s.Address.Contains(':')) || (letters.Contains('6') && !s.Address.Contains(':'))) continue;
                var local = s.Address == "127.0.0.53" ? "127.0.0.53%lo" : s.Address.Contains(':') ? $"[{s.Address}]" : s.Address;
                var shown = letters.Contains('n') ? s.Port.ToString(CultureInfo.InvariantCulture) : Service(s.Port);
                var process = letters.Contains('p') && (user == "root" || Processes(user).Any(p => p.Pid == s.Pid && p.User == user))
                    ? $"users:((\"{Processes("root").First(p => p.Pid == s.Pid).Name}\",pid={s.Pid},fd={(s.Pid == 812 ? 3 : s.Pid == 600 ? 14 : 3)}))" : "";
                if (udp && s.Pid == 600) rows.Add(("udp", "UNCONN", "0", local, shown, "0.0.0.0", "*", process));
                if (tcp) rows.Add(("tcp", "LISTEN", s.Pid == 812 ? "128" : "4096", local, shown, s.Address.Contains(':') ? "[::]" : "0.0.0.0", "*", process));
            }
            // ss lists the UDP sockets before the TCP ones.
            rows = [.. rows.OrderBy(r => r.Net == "tcp")];
        }
        var showNet = tcp && udp;
        var localWidth = Math.Max(13, rows.Select(r => r.Local.Length).DefaultIfEmpty(0).Max());
        var portWidth = Math.Max(4, rows.Select(r => r.Port.Length).DefaultIfEmpty(0).Max()) + 1;
        var text = new StringBuilder();
        if (!letters.Contains('H'))
            text.Append(showNet ? "Netid " : "").Append($"State  Recv-Q Send-Q {"Local Address".PadLeft(localWidth)}:{"Port".PadRight(portWidth)} Peer Address:Port{(letters.Contains('p') ? "Process" : "")}\n");
        foreach (var r in rows)
            text.Append(showNet ? $"{r.Net,-5} " : "").Append($"{r.State,-6} {"0",-6} {(r.State == "LISTEN" ? r.Queue : "0"),-6} {r.Local.PadLeft(localWidth)}:{r.Port.PadRight(portWidth)} {r.Peer.PadLeft(12)}:{r.PeerPort,-5} {r.Process}".TrimEnd()).Append('\n');
        return new Result(text.ToString());
    }

    /// <summary>"ip route get ADDRESS": the route the kernel would pick.</summary>
    private Result RouteGet(List<string> rest, string user)
    {
        if (rest.Count == 0) return Fail("need at least a destination address");
        var target = rest[0] == "to" && rest.Count > 1 ? rest[1] : rest[0];
        if (!System.Net.IPAddress.TryParse(target, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return Fail($"Error: any valid prefix is expected rather than \"{target}\".");
        var uid = Id(user).ToString(CultureInfo.InvariantCulture);
        if (target.StartsWith("127.", StringComparison.Ordinal)) return new Result($"local {target} dev lo src 127.0.0.1 uid {uid} \n    cache <local> \n");
        if (target == OwnAddress) return new Result($"local {target} dev lo src {OwnAddress} uid {uid} \n    cache <local> \n");
        return new Result(target.StartsWith("10.0.2.", StringComparison.Ordinal)
            ? $"{target} dev enp0s3 src {OwnAddress} uid {uid} \n    cache \n"
            : $"{target} via {Gateway} dev enp0s3 src {OwnAddress} uid {uid} \n    cache \n");
    }

    // ---- sockets -----------------------------------------------------------------------------

    private sealed record Socket(string Address, int Port, int Pid, string Program);

    /// <summary>The same listeners ss reports.</summary>
    private IEnumerable<Socket> Sockets()
    {
        yield return new("0.0.0.0", 22, 812, "sshd: /usr/sbin");
        if (machine.IsRocky)
        {
            if (machine.HttpdPort is { } served) yield return new("0.0.0.0", served, 1300, "httpd");
            yield break;
        }
        // systemd-resolved, the local name server that /etc/resolv.conf points to.
        yield return new("127.0.0.53", 53, 600, "systemd-resolve");
        yield return new("127.0.0.54", 53, 600, "systemd-resolve");
        if (machine.Active) yield return new("127.0.0.1", machine.ListeningPort, 1412, "python3");
        foreach (var (pid, _, server) in WebProcesses())
            yield return new(server.Address, server.Port, pid, "python3");
    }

    private Result Netstat(List<string> args, string user)
    {
        var letters = string.Concat(args.Where(a => a.StartsWith('-') && !a.StartsWith("--", StringComparison.Ordinal)).Select(a => a[1..]));
        if (args.Any(a => !a.StartsWith('-')) || letters.Any(c => !"tulnpa46e".Contains(c)) || !(letters.Contains('l') || letters.Contains('a')))
            return Fail("The simulated server supports: netstat -tlnp (listening sockets)");
        var programs = letters.Contains('p');
        var numeric = letters.Contains('n');
        var text = new StringBuilder($"Active Internet connections ({(letters.Contains('a') ? "servers and established" : "only servers")})\n");
        text.Append($"Proto Recv-Q Send-Q {"Local Address",-23} {"Foreign Address",-23} {"State",-11}{(programs ? " PID/Program name    " : "")}\n");
        // Only TCP listens here, so -u on its own has nothing to list.
        if (letters.Contains('t') || !letters.Contains('u'))
            foreach (var socket in Sockets())
            {
                var v6 = socket.Address.Contains(':');
                var address = !numeric && socket.Address == "127.0.0.1" ? "localhost" : socket.Address;
                var port = !numeric && socket.Port == 22 ? "ssh" : socket.Port.ToString(CultureInfo.InvariantCulture);
                text.Append($"{(v6 ? "tcp6" : "tcp"),-5} {0,6} {0,6} {address + ":" + port,-23} {(v6 ? ":::*" : "0.0.0.0:*"),-23} {"LISTEN",-11}");
                if (programs) text.Append($" {(user == "root" ? $"{socket.Pid}/{socket.Program}" : "-"),-20}");
                text.Append('\n');
            }
        var warning = programs && user != "root"
            ? "(Not all processes could be identified, non-owned process info\n will not be shown, you would have to be root to see it all.)\n" : "";
        return new Result(text.ToString(), 0, warning);
    }

    private enum Reach { Open, Refused, TimedOut }

    private Reach Connect(string host, string address, int port)
    {
        if (Veyra.Labs.Environments.NetworkFaults.Blocks(machine.Ruleset, port)) return Reach.TimedOut;
        var loopback = address == "::1" || address.StartsWith("127.", StringComparison.Ordinal);
        // Nothing beyond this machine answers, as with ping.
        if (!loopback && address != OwnAddress) return Reach.TimedOut;
        return Sockets().Any(s => s.Port == port && (s.Address == address
            || (s.Address == "0.0.0.0" && address != "::1")
            || (s.Address == "127.0.0.1" && loopback && address != "::1")
            || (s.Address == "::1" && host == "localhost"))) ? Reach.Open : Reach.Refused;
    }

    private Result Netcat(List<string> args)
    {
        var letters = "";
        var operands = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "-w") i++;
            else if (args[i].StartsWith('-')) letters += args[i].TrimStart('-').TrimEnd("0123456789".ToCharArray());
            else operands.Add(args[i]);
        }
        if (!letters.Contains('z') || letters.Any(c => !"zvnw4".Contains(c))) return Fail("The simulated server supports: nc -zv HOST PORT");
        if (operands is not [var host, var number] || !int.TryParse(number, out var port) || port is < 1 or > 65535)
            return Fail("usage: nc [-46CDdFhklNnrStUuvZz] [-w timeout] [destination] [port]");
        var address = machine.Resolve(host);
        if (address is null) return Fail($"nc: getaddrinfo for host \"{host}\" port {port}: Name or service not known");
        var reach = Connect(host, address, port);
        if (reach != Reach.Open)
            return letters.Contains('v')
                ? Fail($"nc: connect to {(host == address ? host : $"{host} ({address})")} port {port} (tcp) failed: Connection {(reach == Reach.Refused ? "refused" : "timed out")}")
                : new Result("", 1);
        var service = letters.Contains('n') ? "*" : port switch { 22 => "ssh", 80 => "http", 443 => "https", 8080 => "http-alt", _ => "*" };
        var named = host == address ? host : $"{host} ({address})";
        return new Result("", 0, letters.Contains('v') ? $"Connection to {named} {port} port [tcp/{service}] succeeded!\n" : "");
    }

    // ---- names -------------------------------------------------------------------------------

    /// <summary>
    /// What systemd-resolved answers on 127.0.0.53. It reads /etc/hosts itself, whatever nsswitch.conf
    /// says, so dig can find a name that getent and ping cannot.
    /// </summary>
    private List<string> Addresses(string name)
    {
        name = name.TrimEnd('.');
        var found = (machine.Files.GetValueOrDefault("/etc/hosts")?.Content.Split('\n') ?? [])
            .Select(l => l.Split('#')[0].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length > 1 && !p[0].Contains(':') && p.Skip(1).Contains(name, StringComparer.OrdinalIgnoreCase))
            .Select(p => p[0]).Distinct().ToList();
        if (found.Count == 0 && name == "localhost") found.Add("127.0.0.1");
        if (found.Count == 0 && (name == machine.Name || name == SimMachine.HostName)) found.Add("127.0.1.1");
        return found;
    }

    private static readonly string[] RecordTypes = ["A", "AAAA", "CNAME", "MX", "NS", "PTR", "SOA", "TXT", "ANY"];

    /// <summary>The records of one type for a name. Only addresses, and their reverse, come out of /etc/hosts.</summary>
    private List<(string Type, string Value)> Records(string name, string type)
    {
        var hosts = (machine.Files.GetValueOrDefault("/etc/hosts")?.Content.Split('\n') ?? [])
            .Select(l => l.Split('#')[0].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length > 1).ToList();
        if (type == "A") return [.. Addresses(name).Select(a => ("A", a))];
        if (type == "AAAA")
            return [.. hosts.Where(p => p[0].Contains(':') && p.Skip(1).Contains(name.TrimEnd('.'), StringComparer.OrdinalIgnoreCase)).Select(p => ("AAAA", p[0]))];
        if (type != "PTR" || !name.TrimEnd('.').EndsWith(".in-addr.arpa", StringComparison.Ordinal)) return [];
        var address = string.Join('.', name.TrimEnd('.')[..^".in-addr.arpa".Length].Split('.').Reverse());
        return [.. hosts.Where(p => p[0] == address).Take(1).Select(p => ("PTR", p[1] + "."))];
    }

    private Result Dig(List<string> args)
    {
        const string usage = "The simulated server supports: dig [+short] [@SERVER] NAME [A|AAAA|MX|NS|TXT|PTR] and dig -x ADDRESS";
        string? server = null, name = null, type = null;
        bool brief = false, all = true, answer = true;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith('@')) server = a[1..];
            else if (a == "-x")
            {
                if (i + 1 >= args.Count || !System.Net.IPAddress.TryParse(args[i + 1], out var reverse) || reverse.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                    return Fail("Invalid IP address " + (i + 1 < args.Count ? args[i + 1] : ""));
                name = string.Join('.', args[++i].Split('.').Reverse()) + ".in-addr.arpa";
                type ??= "PTR";
            }
            else if (a == "-t" && i + 1 < args.Count) type = args[++i].ToUpperInvariant();
            else if (a == "+short") brief = true;
            else if (a == "+noall") all = answer = false;
            else if (a == "+answer") answer = true;
            else if (a.StartsWith('+') || a.StartsWith('-')) return Fail($"dig: the simulated server does not have the option '{a}'\n{usage}");
            else if (name is not null && RecordTypes.Contains(a, StringComparer.OrdinalIgnoreCase)) type = a.ToUpperInvariant();
            else if (!a.Equals("IN", StringComparison.OrdinalIgnoreCase)) name ??= a;
        }
        if (name is null) return Fail(usage);
        type ??= "A";
        if (!RecordTypes.Contains(type))
        {
            // Real dig warns about a word that is no record type and asks for the address. A real type it has and
            // this server lacks is refused instead, so that it is not answered with the wrong records.
            if (type is "SOA" or "CNAME" or "ANY" or "SRV" or "CAA" or "AXFR" or "DNSKEY" or "DS" or "NAPTR") return Fail($"dig: the simulated server does not have {type} records\n{usage}");
            var flag = args.IndexOf("-t");
            var asked = Dig([.. args.Take(flag), .. args.Skip(flag + 2)]);
            return asked with { Output = $";; Warning, ignoring invalid type {args[flag + 1]}\n" + asked.Output };
        }

        const string banner = "\n; <<>> DiG 9.18.39-0ubuntu0.24.04.9-Ubuntu <<>> ";
        // A server that is not this machine's own resolver gets no answer, as on a lab network with no way out.
        if (server is not (null or StubDns or "127.0.0.54" or UpstreamDns))
        {
            var tries = string.Concat(Enumerable.Repeat($";; communications error to {server}#53: timed out\n", 3));
            return new Result(brief ? tries + ";; no servers could be reached\n"
                : $"{tries}{banner}{string.Join(' ', args)}\n;; global options: +cmd\n;; no servers could be reached\n", 9);
        }
        var found = Records(name, type);
        if (brief) return new Result(Join(found.Select(r => r.Value)));
        var full = name.TrimEnd('.') + ".";
        var records = Join(found.Select(r => $"{full}\t\t0\tIN\t{r.Type}\t{r.Value}"));
        if (!all) return new Result(answer ? records : "");
        // A name that has other records, only not this type, is no NXDOMAIN.
        var known = found.Count > 0 || Addresses(name).Count > 0;
        var text = new StringBuilder($"{banner}{string.Join(' ', args)}\n;; global options: +cmd\n;; Got answer:\n");
        text.Append($";; ->>HEADER<<- opcode: QUERY, status: {(known ? "NOERROR" : "NXDOMAIN")}, id: 41207\n");
        text.Append($";; flags: qr rd ra; QUERY: 1, ANSWER: {found.Count}, AUTHORITY: 0, ADDITIONAL: 1\n\n");
        text.Append($";; OPT PSEUDOSECTION:\n; EDNS: version: 0, flags:; udp: 65494\n;; QUESTION SECTION:\n;{full}\t\t\tIN\t{type}\n\n");
        if (found.Count > 0) text.Append(";; ANSWER SECTION:\n" + records + "\n");
        var at = server ?? StubDns;
        text.Append($";; Query time: 0 msec\n;; SERVER: {at}#53({at}) (UDP)\n");
        text.Append($";; WHEN: {machine.Clock.GetUtcNow().UtcDateTime.ToString("ddd MMM dd HH:mm:ss 'UTC' yyyy", CultureInfo.InvariantCulture)}\n");
        text.Append($";; MSG SIZE  rcvd: {12 + full.Length + 5 + found.Count * 16 + 11}\n\n");
        return new Result(text.ToString());
    }

    private Result Nslookup(List<string> args)
    {
        if (args.Count is not (1 or 2) || args[0].StartsWith('-')) return Fail("The simulated server supports: nslookup NAME [SERVER]");
        var server = args.Count == 2 ? args[1] : StubDns;
        if (server is not (StubDns or "127.0.0.54" or UpstreamDns))
            return new Result(string.Concat(Enumerable.Repeat($";; communications error to {server}#53: timed out\n", 3)) + ";; no servers could be reached\n\n", 1);
        var head = $"Server:\t\t{server}\nAddress:\t{server}#53\n\n";
        var found = Addresses(args[0]);
        return found.Count == 0
            ? new Result(head + $"** server can't find {args[0]}: NXDOMAIN\n\n", 1)
            : new Result(head + "Non-authoritative answer:\n" + string.Concat(found.Select(a => $"Name:\t{args[0]}\nAddress: {a}\n")) + "\n");
    }

    private Result HostLookup(List<string> args)
    {
        if (args is [var asked, var other] && !asked.StartsWith('-') && other is not (StubDns or "127.0.0.54" or UpstreamDns))
            return new Result(string.Concat(Enumerable.Repeat($";; communications error to {other}#53: timed out\n", 2)) + ";; no servers could be reached\n", 1);
        if (args is not [var name, ..] || args.Count > 2 || name.StartsWith('-')) return Fail("Usage: host [-W time] NAME [SERVER]");
        var found = Addresses(name);
        return found.Count == 0 ? new Result($"Host {name} not found: 3(NXDOMAIN)\n", 1)
            : new Result(Join(found.Select(a => $"{name} has address {a}")));
    }

    private Result Resolvectl(List<string> args)
    {
        if (args.Count > 0 && args is not ["status"]) return Fail("The simulated server supports: resolvectl status");
        return new Result("Global\n         Protocols: -LLMNR -mDNS -DNSOverTLS DNSSEC=no/unsupported\n  resolv.conf mode: stub\n\n"
            + "Link 2 (enp0s3)\n    Current Scopes: DNS\n         Protocols: +DefaultRoute -LLMNR -mDNS -DNSOverTLS DNSSEC=no/unsupported\n"
            + $"Current DNS Server: {UpstreamDns}\n       DNS Servers: {UpstreamDns}\n");
    }

    // ---- wget and ufw ------------------------------------------------------------------------

    private Result Wget(List<string> args, string user)
    {
        var quiet = false;
        var spider = false;
        string? target = null, url = null;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "--spider") spider = true;
            else if (a == "--quiet") quiet = true;
            else if (a.StartsWith("--output-document=", StringComparison.Ordinal)) target = a[18..];
            else if (a.StartsWith('-') && a.Length > 1)
            {
                for (var j = 1; j < a.Length; j++)
                {
                    if (a[j] == 'q') quiet = true;
                    else if (a[j] == 'O')
                    {
                        target = j + 1 < a.Length ? a[(j + 1)..] : i + 1 < args.Count ? args[++i] : null;
                        break;
                    }
                    else return Fail($"wget: invalid option -- '{a[j]}'", 2);
                }
            }
            else url = a;
        }
        if (url is null) return Fail("wget: missing URL\nUsage: wget [OPTION]... [URL]...");
        if (!Uri.TryCreate(url.Contains("://") ? url : "http://" + url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return Fail($"{url}: Invalid URL.");

        string Now() => machine.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var log = new StringBuilder($"--{Now()}--  {uri.AbsoluteUri}\n");
        Result End(int code, string body = "") => new(body, code, quiet ? "" : log.ToString());

        var address = machine.Resolve(uri.Host);
        var literal = System.Net.IPAddress.TryParse(uri.Host, out _);
        if (!literal) log.Append($"Resolving {uri.Host} ({uri.Host})... {address ?? "failed: Name or service not known."}\n");
        if (address is null)
        {
            log.Append($"wget: unable to resolve host address ‘{uri.Host}’\n");
            return End(4);
        }
        log.Append($"Connecting to {(literal ? $"{uri.Host}:{uri.Port}" : $"{uri.Host} ({uri.Host})|{address}|:{uri.Port}")}... ");
        var blocked = Veyra.Labs.Environments.NetworkFaults.Blocks(machine.Ruleset, uri.Port);
        // Asked of the same servers as curl.
        var (status, content) = blocked ? (0, "") : machine.Fetch(uri.Host, uri.Port, uri.AbsolutePath) ?? machine.Get(uri.Host, uri.Port);
        if (status == 0)
        {
            log.Append($"failed: Connection {(blocked ? "timed out.\nGiving up." : "refused.")}\n");
            return End(4);
        }
        var reason = status == 200 ? "OK" : status == 404 ? "File not found" : "Service Unavailable";
        log.Append($"connected.\nHTTP request sent, awaiting response... {status} {reason}\n");
        if (status != 200)
        {
            log.Append($"{Now()} ERROR {status}: {reason}.\n\n");
            return End(8);
        }
        var size = Encoding.UTF8.GetByteCount(content);
        log.Append($"Length: {size} [text/plain]\n");
        if (spider)
        {
            log.Append("Remote file exists.\n\n");
            return End(0);
        }
        if (target == "-")
        {
            log.Append($"Saving to: ‘STDOUT’\n\n{Now()} - written to stdout [{size}/{size}]\n\n");
            return End(0, content);
        }
        var name = target ?? uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf('/') + 1)..];
        if (name.Length == 0) name = "index.html";
        if (target is null)
        {
            var first = name;
            for (var n = 1; machine.Files.ContainsKey(Full(name)); n++) name = $"{first}.{n}";
        }
        if (Write(Full(name), content, user) is { } why)
        {
            // wget reports this even when quiet.
            return new Result("", 3, (quiet ? "" : log.ToString()) + $"{name}: {why}\n");
        }
        log.Append($"Saving to: ‘{name}’\n\n{Now()} - ‘{name}’ saved [{size}/{size}]\n\n");
        return End(0);
    }

    /// <summary>
    /// The simulated firewalls are plain nftables rules, never ufw's, and ufw does not see rules it did
    /// not make: on a real Ubuntu server it says inactive here too.
    /// </summary>
    private Result Ufw(List<string> args, string user)
    {
        if (user != "root") return Fail("ERROR: You need to be root to run this script");
        return args is ["status"] or ["status", "verbose" or "numbered"] ? new Result("Status: inactive\n")
            : Fail("ERROR: The simulated server supports: ufw status. Its firewall is managed with nft.");
    }
}
