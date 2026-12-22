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
    public static string Script(string data) => $"/usr/local/bin/backup-{data}.sh";
    public static string Copy(string data) => $"/var/backups/{data}/{data}.csv";
}

public static partial class OperationCatalog
{
    public const string InstallTeam = "install_team";
    public const string InstallPage = "install_page_source";
    public const string InstallData = "install_data_export";

    private static bool ValidateProject(StepSpec step)
    {
        switch (step.Op)
        {
            case InstallTeam: break;
            case InstallPage: Arg(step, "team", TeamPattern()); break;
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
        InstallData => string.Join('\n', "set -e", "install -d -m 755 /srv/data",
            Put(BackupJob.Source(step.Args["data"]), BackupJob.CurrentData), $"chmod 644 {BackupJob.Source(step.Args["data"])}"),
        _ => throw new InvalidDataException(step.Op),
    };

    [GeneratedRegex(@"\A(design|finance|support)\z")] private static partial Regex TeamPattern();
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
}
