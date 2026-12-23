using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>The sudo rule of the lab user's team, which the sudo problems break.</summary>
public static class OpsSudo
{
    public const string Path = "/etc/sudoers.d/labops";
    /// <summary>The one command the team is meant to run as root.</summary>
    public const string Restart = "/usr/bin/systemctl restart cron";

    /// <summary>kind: restart (as it should be), everything, or misspelt (the group's name is wrong).</summary>
    public static string Rule(string kind) => "# The operations team restarts the scheduler.\n" + kind switch
    {
        "everything" => $"%{LabUser.Group} ALL=(ALL) NOPASSWD: ALL\n",
        "misspelt" => $"%{LabUser.Group[..^1]} ALL=(root) NOPASSWD: {Restart}\n",
        _ => $"%{LabUser.Group} ALL=(root) NOPASSWD: {Restart}\n",
    };
}

/// <summary>A folder of team documents inside a second folder, so that both have to let the team through.</summary>
public static class Handbook
{
    public const string Folder = "/srv/handbook";
    public const string Guides = Folder + "/guides";
    public const string File = Guides + "/onboarding.txt";
}

public static partial class OperationCatalog
{
    /// <summary>Needs the lab user to be installed first.</summary>
    public const string OpsRule = "install_ops_sudo_rule";
    public const string InstallHandbook = "install_handbook";

    private static bool ValidateAccess(StepSpec step)
    {
        switch (step.Op)
        {
            case OpsRule: Arg(step, "rule", RulePattern()); break;
            case InstallHandbook: Arg(step, "mode", HandbookModePattern()); break;
            default: return false;
        }
        return true;
    }

    private static string? AccessScript(StepSpec step) => step.Op switch
    {
        // sudo reads nothing in this folder that others may write, so the mode matters as much as the text.
        OpsRule => string.Join('\n', "set -e",
            Put(OpsSudo.Path, OpsSudo.Rule(step.Args["rule"])), $"chmod 440 {OpsSudo.Path}"),
        InstallHandbook => string.Join('\n', "set -e",
            $"install -d -m 750 -o root -g {LabUser.Group} {Handbook.Folder} {Handbook.Guides}",
            Put(Handbook.File, "Welcome to the team (practice data).\n"),
            $"chown root:{LabUser.Group} {Handbook.File}",
            $"chmod 640 {Handbook.File}",
            $"chmod {step.Args["mode"]} {Handbook.Folder} {Handbook.Guides}"),
        _ => null,
    };

    [GeneratedRegex(@"\A(restart|everything|misspelt)\z")] private static partial Regex RulePattern();
    [GeneratedRegex(@"\A(640|750)\z")] private static partial Regex HandbookModePattern();
}

public static partial class CheckCatalog
{
    private static CheckProbe? AccessProbe(ConditionSpec check)
    {
        // "sudo -l COMMAND" runs nothing: it says whether the rules would let that user run it.
        static string May(string command) => $"sudo -l -U {LabUser.Name} {command} && echo yes";
        static bool Yes(string output) => output.TrimEnd().Split('\n')[^1].Trim() == "yes";
        static bool No(string output) => !Yes(output);
        return check.Type switch
        {
            "ops_can_restart" => new(May(OpsSudo.Restart), Yes),
            "ops_no_root_shell" => new(May("/usr/bin/bash"), No),
            "ops_no_other_service" => new(May("/usr/bin/systemctl stop cron"), No),
            "handbook_readable" => new($"sudo -u {LabUser.Name} bash -c '[ -r {Handbook.File} ]' && echo yes", Yes),
            "handbook_private" => new($"sudo -u nobody bash -c '[ -r {Handbook.File} ]' && echo yes", No),
            _ => null,
        };
    }
}
