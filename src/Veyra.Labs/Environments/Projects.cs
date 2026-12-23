using System.Globalization;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>Fixed names and files that projects start from and are checked against.</summary>
public static class ProjectNames
{
    public static readonly string[] Units = ["status-page", "nightly-backup"];
    public const string PageSource = "/srv/incoming/index.html";
    public static string TeamFolder(string team) => $"/srv/teams/{team}";
    public static string PageHeading(string team) => $"{team} status: all systems normal";
    public static string Page(string team) => $"<h1>{PageHeading(team)}</h1>\n";
    public const string SiteUser = "webpage";
    public const string SiteUnitPath = "/etc/systemd/system/status-page.service";
    public static string SiteUnit(string port, string bind) =>
        $"[Unit]\nDescription=Team status page\n\n[Service]\nUser={SiteUser}\nExecStart=/usr/bin/python3 -m http.server --bind {bind} --directory /srv/www {port}\n\n[Install]\nWantedBy=multi-user.target\n";
    public static string Script(string data) => $"/usr/local/bin/backup-{data}.sh";
    public static string Copy(string data) => $"/var/backups/{data}/{data}.csv";
}

public static partial class OperationCatalog
{
    public const string InstallTeam = "install_team";
    public const string InstallPage = "install_page_source";
    public const string InstallData = "install_data_export";
    /// <summary>The team's page already served by a service, listening where "bind" says.</summary>
    public const string InstallSite = "install_status_site";

    private static bool ValidateProject(StepSpec step)
    {
        switch (step.Op)
        {
            case InstallTeam: break;
            case InstallPage: Arg(step, "team", TeamPattern()); break;
            case InstallSite:
                Arg(step, "team", TeamPattern());
                Arg(step, "port", SitePort());
                Arg(step, "bind", SiteBind());
                break;
            case InstallData: Arg(step, "data", DataPattern()); break;
            default: return false;
        }
        return true;
    }

    private static string ProjectScript(StepSpec step) => step.Op switch
    {
        InstallTeam => string.Join('\n', new[] { "set -e" }
            .Concat(TeamShare.People.Select(p => $"id {p} >/dev/null 2>&1 || useradd --user-group --no-create-home --shell /usr/sbin/nologin {p}"))),
        InstallPage => string.Join('\n', "set -e", "install -d -m 755 /srv/incoming",
            Put(ProjectNames.PageSource, ProjectNames.Page(step.Args["team"])), $"chmod 644 {ProjectNames.PageSource}"),
        InstallSite => string.Join('\n', "set -e",
            $"id {ProjectNames.SiteUser} >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin {ProjectNames.SiteUser}",
            "install -d -m 755 /srv/www",
            Put("/srv/www/index.html", ProjectNames.Page(step.Args["team"])), "chmod 644 /srv/www/index.html",
            Put(ProjectNames.SiteUnitPath, ProjectNames.SiteUnit(step.Args["port"], step.Args["bind"])),
            "systemctl daemon-reload", "systemctl enable --now status-page"),
        InstallData => string.Join('\n', "set -e", "install -d -m 755 /srv/data",
            Put(BackupJob.Source(step.Args["data"]), BackupJob.CurrentData), $"chmod 644 {BackupJob.Source(step.Args["data"])}"),
        _ => throw new InvalidDataException(step.Op),
    };

    [GeneratedRegex(@"\A(design|finance|support)\z")] private static partial Regex TeamPattern();
    [GeneratedRegex(@"\A80[89][0-9]\z")] private static partial Regex SitePort();
    // Only the IPv6 loopback: the fault of a service that answers one kind of address and not the other.
    [GeneratedRegex(@"\A::1\z")] private static partial Regex SiteBind();
}

public static partial class CheckCatalog
{
    private static CheckProbe ProjectProbe(ConditionSpec check)
    {
        string Arg(string name, params string[] allowed) => check.Args.GetValueOrDefault(name, "") is var value && allowed.Contains(value)
            ? value : throw new InvalidDataException($"{check.Type} has a missing or unsupported '{name}'.");
        string Person() => Arg("user", TeamShare.People);
        string Team() => Arg("team", "design", "finance", "support");
        string Data() => Arg("data", "orders", "invoices", "customers");
        string Unit() => Arg("unit", ProjectNames.Units);
        string PortArg() => check.Args.GetValueOrDefault("port", "") is var port && Port().IsMatch(port)
            ? port : throw new InvalidDataException($"{check.Type} needs a valid port.");
        static string[] Words(string output) => output.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        static bool Yes(string output) => output.Trim() == "yes";
        // "group mode" as stat prints them, such as "design 2770".
        CheckProbe Folder(Func<string, bool> mode)
        {
            var team = Team();
            return new($"stat -c '%G %a' {ProjectNames.TeamFolder(team)}",
                o => Words(o) is [var group, var bits] && group == team && mode(bits));
        }

        switch (check.Type)
        {
            case "user_in_group":
            {
                var team = Team();
                return new($"id -nG {Person()}", o => Words(o).Contains(team));
            }
            case "user_not_in_group":
            {
                var team = Team();
                // It only means something once the team's group exists.
                return new($"getent group {team} && id -nG {Person()}", o => o.Contains(':') && !Words(o).Skip(1).Contains(team));
            }
            case "team_folder": return Folder(bits => bits.Length >= 3 && bits[^2] == '7' && bits[^1] == '0');
            case "team_folder_setgid": return Folder(bits => bits.Length == 4 && bits[0] is '2' or '3' or '6' or '7');
            case "user_can_add":
                return new($"sudo -u {Person()} bash -c '[ -w {ProjectNames.TeamFolder(Team())} ]' && echo yes", Yes);
            case "page_published":
            {
                var heading = ProjectNames.PageHeading(Team());
                return new($"curl -s --max-time 5 http://127.0.0.1:{PortArg()}/index.html", o => o.Contains(heading, StringComparison.Ordinal));
            }
            case "page_source_kept":
            {
                var page = ProjectNames.Page(Team()).Trim();
                return new($"cat {ProjectNames.PageSource}", o => o.Trim() == page);
            }
            // Calm means not running, or held to half a processor at most.
            case "runaway_calm":
                return new($"systemctl is-active {Runaway.Unit}; systemctl show -p CPUQuotaPerSecUSec --value {Runaway.Unit}", o =>
                {
                    var lines = o.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    return lines.Length == 0 || lines[0] != "active"
                        || lines.Length > 1 && Regex.Match(lines[^1], @"\A(\d+)ms\z") is { Success: true } m && int.Parse(m.Groups[1].Value) <= 500;
                });
            // The service has to stay installed: deleting it takes it away from whoever owns it.
            case "runaway_calm_at_boot":
                return new($"test -f {Runaway.Path} && echo kept; systemctl is-enabled {Runaway.Unit}; systemctl cat {Runaway.Unit}", o =>
                {
                    var lines = o.Split('\n', StringSplitOptions.TrimEntries);
                    return lines is ["kept", var state, ..] && (state != "enabled" || LastingQuota(o) is <= 50);
                });
            // An old copy is overwritten first, so only what the job does now can pass. Not removed: a report file
            // created for the job and given to its account is a sound fix, and has to stay theirs.
            case "report_written":
                return new($"test -f {ReportJob.Target} && printf stale > {ReportJob.Target}; systemctl start {ReportJob.Unit} && cmp -s {ReportJob.Source} {ReportJob.Target} && echo yes", Yes);
            case "report_account":
                return new($"systemctl show -p User --value {ReportJob.Unit}", o => o.Trim() == ReportJob.User);
            case "report_folder_guarded":
                return new($"stat -c %a {ReportJob.Folder}", o => o.Trim() is { Length: >= 3 } m && m[^1] is '0' or '1' or '4' or '5');
            case "unit_active": return new($"systemctl is-active {Unit()}", o => o.Trim() == "active");
            case "unit_enabled": return new($"systemctl is-enabled {Unit()}", o => o.Trim() == "enabled");
            case "timer_unit_active": return new($"systemctl is-active {Unit()}.timer", o => o.Trim() == "active");
            case "timer_unit_enabled": return new($"systemctl is-enabled {Unit()}.timer", o => o.Trim() == "enabled");
            case "timer_unit_daily":
                return new($"systemctl cat {Unit()}.timer",
                    o => Regex.IsMatch(o, @"^OnCalendar=(daily|\*-\*-\* \d{1,2}:\d\d(:\d\d)?)[ \t\r]*$", RegexOptions.Multiline));
            case "unit_not_root":
                return new($"systemctl show -p User --value {Unit()}", o => o.Trim() is { Length: > 0 } user && user is not ("root" or "0"));
            case "script_executable": return new($"bash -c '[ -x {ProjectNames.Script(Data())} ]' && echo yes", Yes);
            case "unit_copies":
            {
                var data = Data();
                // The copy is removed first, so only what the service does now can pass.
                return new($"rm -f {ProjectNames.Copy(data)} && systemctl start {Unit()} && cmp -s {BackupJob.Source(data)} {ProjectNames.Copy(data)} && echo yes", Yes);
            }
            default: throw new InvalidDataException($"Check '{check.Type}' is not in the approved catalog.");
        }
    }

    /// <summary>
    /// The CPUQuota= percentage that will still be there after a restart, from what "systemctl cat" prints. Files
    /// under /run, where "set-property --runtime" writes, are gone by then.
    /// </summary>
    private static double? LastingQuota(string cat)
    {
        var (temporary, quota) = (false, (double?)null);
        foreach (var line in cat.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("# /", StringComparison.Ordinal)) temporary = line.StartsWith("# /run/", StringComparison.Ordinal);
            else if (!temporary && line.StartsWith("CPUQuota=", StringComparison.Ordinal))
                // systemd writes it back with decimals: CPUQuota=20.00%.
                quota = double.TryParse(line["CPUQuota=".Length..].TrimEnd('%'), CultureInfo.InvariantCulture, out var share) ? share : null;
        }
        return quota;
    }
}
