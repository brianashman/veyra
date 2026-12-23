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

public static partial class OperationCatalog
{
    public const string InstallRival = "install_rival_service";
    public const string UnitDropIn = "add_unit_dropin";
    public const string UnitProgram = "set_unit_program";

    private static bool ValidateUnit(StepSpec step)
    {
        switch (step.Op)
        {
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
