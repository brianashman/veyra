using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>Fixed names and files of the practice service that exercises break.</summary>
public static class LabService
{
    public const string Unit = "veyra-inventory";
    public const string User = "veyrasvc";
    public const string ConfigPath = "/etc/veyralab/inventory.conf";
    public const string ProgramPath = "/opt/veyralab/inventory/server.py";
    public const string UnitPath = "/etc/systemd/system/veyra-inventory.service";
    public const string DbHost = "db.veyra.internal";

    public static readonly string UnitFile = Lf($"""
        [Unit]
        Description=Veyra inventory API
        After=network.target

        [Service]
        User={User}
        ExecStart=/usr/bin/python3 {ProgramPath}
        Restart=no

        [Install]
        WantedBy=multi-user.target
        """);

    public static readonly string Program = Lf($$""""
        #!/usr/bin/env python3
        """Practice inventory API. Reads its settings, then serves /health."""
        import socket
        from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

        CONFIG = "{{ConfigPath}}"

        with open(CONFIG, encoding="utf-8") as handle:
            settings = dict(line.strip().split("=", 1) for line in handle
                            if "=" in line and not line.startswith("#"))
        PORT = int(settings["PORT"])
        DB_HOST = settings["DB_HOST"]

        def database_reachable():
            try:
                socket.create_connection((DB_HOST, PORT), timeout=2).close()
                return True
            except OSError as error:
                print(f"database {DB_HOST} unreachable: {error}", flush=True)
                return False

        class Handler(BaseHTTPRequestHandler):
            def do_GET(self):
                ok = database_reachable()
                body = b"ok\n" if ok else b"database unreachable\n"
                self.send_response(200 if ok else 503)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        print(f"listening on {PORT}", flush=True)
        ThreadingHTTPServer(("127.0.0.1", PORT), Handler).serve_forever()
        """");

    public static string Config(int port) => Lf($"""
        # Inventory API settings
        PORT={port}
        DB_HOST={DbHost}
        API_TOKEN=lab-only-not-a-real-secret
        """);

    private static string Lf(string text) => text.ReplaceLineEndings("\n") + "\n";
}

/// <summary>
/// The only ways an exercise can change a lab machine. Every argument is checked against a strict
/// pattern before it reaches a shell script; adding an operation is a code change that gets reviewed.
/// </summary>
public static partial class OperationCatalog
{
    public const string InstallService = "install_lab_service";
    public const string ConfigAccess = "set_config_access";
    public const string ServiceState = "set_service_state";
    public const string HostsEntry = "set_hosts_entry";
    public const string ConfigValue = "set_config_value";
    public const string ProgramAccess = "set_program_access";

    public static void Validate(StepSpec step)
    {
        switch (step.Op)
        {
            case InstallService:
                Arg(step, "port", PortPattern());
                break;
            case ConfigAccess:
                Arg(step, "owner", AccountPattern());
                Arg(step, "group", AccountPattern());
                Arg(step, "mode", ModePattern());
                break;
            case ServiceState:
                Arg(step, "running", BoolPattern());
                Arg(step, "enabled", BoolPattern());
                break;
            case HostsEntry:
                Arg(step, "name", InternalNamePattern());
                Arg(step, "address", PrivateAddressPattern());
                break;
            case ConfigValue:
                Arg(step, "key", ConfigKeyPattern());
                Arg(step, "value", step.Args["key"] == "PORT" ? PortPattern() : InternalNamePattern());
                break;
            case ProgramAccess:
                Arg(step, "mode", ProgramModePattern());
                break;
            default:
                if (ValidateFamily(step) || ValidateProject(step) || ValidateUnit(step) || ValidateNetwork(step) || ValidateStorage(step) || ValidateAccess(step) || ValidateSetting(step)) break;
                throw new InvalidDataException($"Operation '{step.Op}' is not in the approved catalog.");
        }
    }

    /// <summary>Builds the root shell script that applies a validated step to a real Ubuntu lab VM.</summary>
    public static string ToScript(StepSpec step)
    {
        Validate(step);
        var a = step.Args;
        return step.Op switch
        {
            InstallService => string.Join('\n',
                "set -e",
                $"id {LabService.User} >/dev/null 2>&1 || useradd --user-group --system --no-create-home --shell /usr/sbin/nologin {LabService.User}",
                "install -d -m 755 /opt/veyralab/inventory /etc/veyralab",
                Put(LabService.ProgramPath, LabService.Program),
                Put(LabService.ConfigPath, LabService.Config(int.Parse(a["port"]))),
                Put(LabService.UnitPath, LabService.UnitFile),
                $"chown root:{LabService.User} {LabService.ConfigPath}",
                $"chmod 640 {LabService.ConfigPath}",
                $"sed -i '/ {LabService.DbHost.Replace(".", "\\.")}$/d' /etc/hosts",
                $"echo '127.0.0.1 {LabService.DbHost}' >> /etc/hosts",
                "systemctl daemon-reload",
                $"systemctl enable --now {LabService.Unit}"),
            ConfigAccess => $"set -e\nchown {a["owner"]}:{a["group"]} {LabService.ConfigPath}\nchmod {a["mode"]} {LabService.ConfigPath}",
            ServiceState => string.Join('\n',
                "set -e",
                $"systemctl {(a["enabled"] == "true" ? "enable" : "disable")} {LabService.Unit}",
                // A restart can fail on purpose: a broken service is often the exercise.
                a["running"] == "true" ? $"systemctl restart {LabService.Unit} || true" : $"systemctl stop {LabService.Unit}"),
            HostsEntry => $"set -e\nsed -i '/ {a["name"].Replace(".", "\\.")}$/d' /etc/hosts\necho '{a["address"]} {a["name"]}' >> /etc/hosts",
            // sed -i keeps the file's owner and mode.
            ConfigValue => $"set -e\nsed -i 's/^{a["key"]}=.*/{a["key"]}={a["value"]}/' {LabService.ConfigPath}",
            ProgramAccess => $"set -e\nchmod {a["mode"]} {LabService.ProgramPath}",
            InstallRival => RivalScript(int.Parse(a["port"])),
            NameSources => NameSourceScript(a["sources"]),
            Firewall => FirewallScript(int.Parse(a["port"]), a["mode"]),
            UnitDropIn => DropInScript(a["user"]),
            UnitProgram => UnitProgramScript(a["program"]),
            InstallRunaway => RunawayScript(),
            InstallReport => ReportScript(),
            UnitSetting => UnitSettingScript(a["setting"]),
            _ => AccessScript(step) ?? FamilyScript(step),
        };
    }

    // Base64 keeps file content out of shell parsing entirely.
    private static string Put(string path, string content) =>
        $"echo {Convert.ToBase64String(Encoding.UTF8.GetBytes(content))} | base64 -d > {path}";

    private static void Arg(StepSpec step, string name, Regex pattern)
    {
        if (!step.Args.TryGetValue(name, out var value) || !pattern.IsMatch(value))
            throw new InvalidDataException($"Operation '{step.Op}' has a missing or unsupported '{name}'.");
    }

    [GeneratedRegex(@"\A[89][0-9]{3}\z")] private static partial Regex PortPattern();
    [GeneratedRegex(@"\A(root|veyrasvc)\z")] private static partial Regex AccountPattern();
    [GeneratedRegex(@"\A(600|640|644|400)\z")] private static partial Regex ModePattern();
    [GeneratedRegex(@"\A(PORT|DB_HOST)\z")] private static partial Regex ConfigKeyPattern();
    [GeneratedRegex(@"\A(600|644)\z")] private static partial Regex ProgramModePattern();
    [GeneratedRegex(@"\A(true|false)\z")] private static partial Regex BoolPattern();
    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,20}\.veyra\.internal\z")] private static partial Regex InternalNamePattern();
    [GeneratedRegex(@"\A10\.66\.[0-9]{1,2}\.[0-9]{1,2}\z")] private static partial Regex PrivateAddressPattern();
}

public sealed record CheckProbe(string Command, Func<string, bool> Passes);

/// <summary>Objective success conditions. Each is a fixed read-only command plus a rule for its output.</summary>
public static partial class CheckCatalog
{
    public static void Validate(ConditionSpec check) => Probe(check);

    public static CheckProbe Probe(ConditionSpec check)
    {
        switch (check.Type)
        {
            case "service_active":
                return new($"systemctl is-active {LabService.Unit}", o => o.Trim() == "active");
            case "service_enabled":
                return new($"systemctl is-enabled {LabService.Unit}", o => o.Trim() == "enabled");
            case "http_health":
                var port = check.Args.GetValueOrDefault("port", "");
                if (!Port().IsMatch(port)) throw new InvalidDataException("http_health needs a valid port.");
                return new($"curl -s -o /dev/null -w '%{{http_code}}' --max-time 5 http://127.0.0.1:{port}/health", o => o.Trim() == "200");
            case "service_user":
                return new($"systemctl show -p User --value {LabService.Unit}", o => o.Trim() == LabService.User);
            case "config_private":
                return new($"stat -c %a {LabService.ConfigPath}", o => o.Trim() is { Length: >= 3 } m && m[^1] == '0');
            case "program_unchanged":
                var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(LabService.Program)));
                return new($"sha256sum {LabService.ProgramPath}", o => o.TrimStart().StartsWith(expected, StringComparison.Ordinal));
            case "rival_stopped":
                return RivalGone(check, "is-active", o => o is "inactive" or "failed");
            case "port_open_at_boot" or "firewall_kept":
                var watched = check.Args.GetValueOrDefault("port", "");
                if (check.Type == "port_open_at_boot" && !Port().IsMatch(watched)) throw new InvalidDataException("port_open_at_boot needs a valid port.");
                var rules = $"systemctl is-enabled {NetworkFaults.Unit}; cat {NetworkFaults.ConfigPath}";
                // A firewall that does not start at boot blocks nothing then, and guards nothing either.
                static bool AtBoot(string o) => o.Split('\n')[0].Trim() == "enabled";
                return check.Type == "firewall_kept"
                    ? new(rules, o => AtBoot(o) && NetworkFaults.StillGuards(o))
                    : new(rules, o => !AtBoot(o) || !NetworkFaults.Blocks(o, int.Parse(watched)));
            // The secret is closed to others, and still open to the account that needs it.
            case "config_readable_by_service":
                return new($"sudo -u {LabService.User} bash -c '[ -r {LabService.ConfigPath} ]' && echo yes", o => o.Trim() == "yes");
            // What starts at boot, the saved rules and the rules in force now all have to let only SSH in.
            case "firewall_default_drop":
                var closed = check.Args.GetValueOrDefault("port", "");
                if (!Port().IsMatch(closed)) throw new InvalidDataException("firewall_default_drop needs a valid port.");
                return new($"systemctl is-enabled {NetworkFaults.Unit}; sudo cat {NetworkFaults.ConfigPath}; echo {RulesDivider}; sudo nft list ruleset", o =>
                    o.Split(RulesDivider) is [var saved, var live] && saved.TrimStart().StartsWith("enabled", StringComparison.Ordinal)
                    && NetworkFaults.OnlySshGetsIn(saved, int.Parse(closed)) && NetworkFaults.OnlySshGetsIn(live, int.Parse(closed)));
            case "rival_not_at_boot":
                return RivalGone(check, "is-enabled", o => o != "enabled");
            case "name_resolves_locally":
                return new($"getent hosts {LabService.DbHost}", o => o.TrimStart().StartsWith("127.", StringComparison.Ordinal));
            default:
                return AccessProbe(check) ?? FamilyProbe(check);
        }
    }

    /// <summary>
    /// Without a port the old server must be gone. With one, it only has to leave that port alone: moving it elsewhere
    /// is as good a fix as turning it off.
    /// </summary>
    private static CheckProbe RivalGone(ConditionSpec check, string verb, Func<string, bool> gone)
    {
        var port = check.Args.GetValueOrDefault("port", "");
        if (port.Length == 0) return new($"systemctl {verb} {UnitFaults.RivalUnit}", o => gone(o.Trim()));
        if (!Port().IsMatch(port)) throw new InvalidDataException($"{check.Type} needs a valid port.");
        return new($"systemctl {verb} {UnitFaults.RivalUnit}; systemctl cat {UnitFaults.RivalUnit}", o =>
            gone(o.Split('\n')[0].Trim())
            || o.Split('\n').LastOrDefault(l => l.StartsWith("ExecStart=", StringComparison.Ordinal)) is { } start
            && !Regex.IsMatch(start, $@"\b{port}\b"));
    }

    private const string RulesDivider = "==== rules in force ====";

    [GeneratedRegex(@"\A[0-9]{2,5}\z")] private static partial Regex Port();
}
