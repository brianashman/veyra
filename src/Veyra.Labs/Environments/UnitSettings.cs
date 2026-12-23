using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>A left-over drop-in on the practice service: one setting that stops systemd from starting it.</summary>
public static class UnitSettings
{
    public const string WorkingDirectory = "workdir", EnvironmentFile = "envfile", Requires = "requires";

    public const string MissingFolder = "/opt/veyralab/releases/2024-11";
    public const string MissingEnvironmentFile = "/etc/veyralab/inventory.env";
    public const string MissingUnit = "veyra-db.service";

    public static string Path(string setting) => UnitFaults.DropInFolder + setting switch
    {
        WorkingDirectory => "/10-release.conf",
        EnvironmentFile => "/20-environment.conf",
        _ => "/30-database.conf",
    };

    public static string DropIn(string setting) => setting switch
    {
        WorkingDirectory => $"# Run from the release folder.\n[Service]\nWorkingDirectory={MissingFolder}\n",
        EnvironmentFile => $"# Proxy and logging options.\n[Service]\nEnvironmentFile={MissingEnvironmentFile}\n",
        _ => $"# Start after the local database.\n[Unit]\nRequires={MissingUnit}\nAfter={MissingUnit}\n",
    };
}

public static partial class OperationCatalog
{
    public const string UnitSetting = "add_unit_setting";

    private static bool ValidateSetting(StepSpec step)
    {
        if (step.Op != UnitSetting) return false;
        Arg(step, "setting", UnitSettingPattern());
        return true;
    }

    private static string UnitSettingScript(string setting) => string.Join('\n',
        "set -e",
        // Stopped first: systemd refuses to restart a service with a missing requirement, and leaves the old one running.
        $"systemctl stop {LabService.Unit}",
        $"install -d -m 755 {UnitFaults.DropInFolder}",
        Put(UnitSettings.Path(setting), UnitSettings.DropIn(setting)),
        "systemctl daemon-reload",
        $"systemctl start {LabService.Unit} || true");

    [GeneratedRegex(@"\A(workdir|envfile|requires)\z")] private static partial Regex UnitSettingPattern();
}
