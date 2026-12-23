using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>Names and files for the problems about unit files, drop-ins and two services wanting one port.</summary>
public static class UnitFaults
{
    public const string RivalUnit = "inventory-legacy.service";
    public const string RivalPath = "/etc/systemd/system/" + RivalUnit;
    public const string DropInFolder = LabService.UnitPath + ".d";
    public const string DropInPath = DropInFolder + "/override.conf";

    /// <summary>The old web server somebody left behind. It answers on the port, but knows nothing about /health.</summary>
    public static string Rival(int port) =>
        $"[Unit]\nDescription=Old inventory pages\n\n[Service]\nUser=nobody\nExecStart=/usr/bin/python3 -m http.server --bind 127.0.0.1 --directory /srv {port}\n\n[Install]\nWantedBy=multi-user.target\n";

    public static string DropIn(string user) => $"# Added during the security review.\n[Service]\nUser={user}\n";

    public static string UnitWithProgram(string program) => LabService.UnitFile.Replace(LabService.ProgramPath,
        LabService.ProgramPath.Replace("server.py", program), StringComparison.Ordinal);
}

/// <summary>A service that does nothing but spin, holding a whole processor.</summary>
public static class Runaway
{
    public const string Unit = "search-indexer.service";
    public const string Path = "/etc/systemd/system/" + Unit;
    public const string Loop = "while :; do :; done";
    public const string Text = "[Unit]\nDescription=Search indexer\n\n[Service]\nUser=nobody\nExecStart=/bin/sh -c '" + Loop + "'\n\n[Install]\nWantedBy=multi-user.target\n";
}

/// <summary>A nightly report whose errors go to its own file, so the journal only says that it failed.</summary>
public static class ReportJob
{
    public const string Unit = "veyra-report.service";
    public const string UnitPath = "/etc/systemd/system/" + Unit;
    public const string User = "reportsvc";
    public const string Source = "/srv/data/sales.csv";
    public const string Folder = "/var/reports";
    public const string Target = Folder + "/sales.csv";
    public const string Log = "/var/log/veyra-report.log";
    public const string Script = "/opt/veyralab/report/report.sh";
    public const string ScriptText = "#!/bin/sh\ncp " + Source + " " + Target + "\n";
    public const string UnitText = "[Unit]\nDescription=Nightly sales report\n\n[Service]\nType=oneshot\nUser=" + User
        + "\nExecStart=" + Script + "\nStandardError=append:" + Log + "\n";
}

public static partial class OperationCatalog
{
    public const string InstallRival = "install_rival_service";
    public const string UnitDropIn = "add_unit_dropin";
    public const string UnitProgram = "set_unit_program";
    public const string InstallRunaway = "install_runaway_process";
    public const string InstallReport = "install_report_job";

    private static bool ValidateUnit(StepSpec step)
    {
        switch (step.Op)
        {
            case InstallRunaway: case InstallReport: break;
            case InstallRival: Arg(step, "port", PortPattern()); break;
            case UnitDropIn: Arg(step, "user", DropInUserPattern()); break;
            case UnitProgram: Arg(step, "program", MissingProgramPattern()); break;
            default: return false;
        }
        return true;
    }

    private static string RivalScript(int port) => string.Join('\n',
        "set -e",
        // The practice service lets go of the port, and the old one takes it.
        $"systemctl stop {LabService.Unit}",
        Put(UnitFaults.RivalPath, UnitFaults.Rival(port)),
        "systemctl daemon-reload",
        $"systemctl enable --now {UnitFaults.RivalUnit}",
        "sleep 1");

    private static string RunawayScript() => string.Join('\n',
        "set -e",
        Put(Runaway.Path, Runaway.Text),
        "systemctl daemon-reload",
        $"systemctl enable --now {Runaway.Unit}");

    private static string ReportScript() => string.Join('\n',
        "set -e",
        $"id {ReportJob.User} >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin {ReportJob.User}",
        "install -d -m 755 /srv/data /opt/veyralab/report",
        Put(ReportJob.Source, BackupJob.CurrentData), $"chmod 644 {ReportJob.Source}",
        // The folder the report goes to belongs to root, so the job cannot write there.
        $"install -d -m 755 -o root -g root {ReportJob.Folder}",
        Put(ReportJob.Script, ReportJob.ScriptText), $"chmod 755 {ReportJob.Script}",
        Put(ReportJob.UnitPath, ReportJob.UnitText),
        "systemctl daemon-reload",
        // It has already failed once, as it would have overnight.
        $"systemctl start {ReportJob.Unit} || true");

    private static string DropInScript(string user) => string.Join('\n',
        "set -e",
        $"install -d -m 755 {UnitFaults.DropInFolder}",
        Put(UnitFaults.DropInPath, UnitFaults.DropIn(user)),
        "systemctl daemon-reload");

    private static string UnitProgramScript(string program) => string.Join('\n',
        "set -e",
        Put(LabService.UnitPath, UnitFaults.UnitWithProgram(program)),
        "systemctl daemon-reload");

    [GeneratedRegex(@"\Anobody\z")] private static partial Regex DropInUserPattern();
    [GeneratedRegex(@"\A(app|main|inventory)\.py\z")] private static partial Regex MissingProgramPattern();
}
