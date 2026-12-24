using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>Fixed names of the team folder that the shared-folder problems break.</summary>
public static class TeamShare
{
    public const string Folder = "/srv/reports";
    public const string File = "/srv/reports/summary.txt";
    public const string Group = "reports";
    public static readonly string[] People = ["maria", "sam", "priya"];
}

/// <summary>Fixed names and files of the nightly copy job that the backup problems break.</summary>
public static class BackupJob
{
    public const string Name = "veyra-backup";
    public const string User = "backupsvc";
    public const string Script = "/opt/veyralab/backup/backup.sh";
    public const string Destination = "/var/backups/veyra";
    public const string ServicePath = "/etc/systemd/system/veyra-backup.service";
    public const string TimerPath = "/etc/systemd/system/veyra-backup.timer";

    public static string Source(string data) => $"/srv/data/{data}.csv";
    public static string ScriptText(string data) => $"#!/bin/sh\n# Nightly copy of the {data} export.\ncp {Source(data)} {Destination}/{data}.csv\n";

    public const string ServiceText = "[Unit]\nDescription=Nightly data backup\n\n[Service]\nType=oneshot\nUser=backupsvc\nExecStart=/opt/veyralab/backup/backup.sh\n";
    public const string TimerText = "[Unit]\nDescription=Run the data backup every night\n\n[Timer]\nOnCalendar=*-*-* 02:00:00\nPersistent=true\n\n[Install]\nWantedBy=timers.target\n";
    public static readonly string MonthlyTimerText = TimerText.Replace("*-*-* 02:00:00", "*-*-01 02:00:00");

    public static string OldSource(string data) => $"/srv/data/{data}-old.csv";
    /// <summary>A leftover file that fills the small filesystem the copies are kept on.</summary>
    public const string Leftover = Destination + "/debug-dump.bin";
    public const string CurrentData = "id,total\n1,120\n2,75\n";
    public const string OldData = "id,total\n1,95\n2,60\n";
}

/// <summary>Fixed names of the lab user account that the user-accounts problems break.</summary>
public static class LabUser
{
    public const string Name = "labuser";
    public const string Home = "/home/labuser";
    public const string Group = "labops";
    public const string BashShell = "/bin/bash";
    public const string NoLoginShell = "/usr/sbin/nologin";
}

public static partial class OperationCatalog
{
    public const string InstallShare = "install_shared_folder";
    public const string GroupMember = "set_group_member";
    public const string FolderAccess = "set_folder_access";
    public const string InstallBackup = "install_backup_job";
    public const string TimerState = "set_timer_state";
    public const string ScriptMode = "set_script_mode";
    public const string BackupOwner = "set_backup_owner";
    public const string ReportMode = "set_report_mode";
    public const string TimerSchedule = "set_timer_schedule";
    public const string ScriptSource = "set_script_source";
    public const string BackupMode = "set_backup_mode";
    public const string InstallLabUser = "install_lab_user";
    public const string FillBackupDisk = "fill_backup_disk";
    public const string RunBackupJob = "run_backup_job";
    public const string SetUserLocked = "set_user_locked";
    public const string SetUserExpired = "set_user_expired";
    public const string SetUserShell = "set_user_shell";
    public const string SetLabUserGroup = "set_lab_user_group";

    private static bool ValidateFamily(StepSpec step)
    {
        switch (step.Op)
        {
            case InstallShare: break;
            case GroupMember:
                Arg(step, "user", PersonPattern());
                Arg(step, "member", BoolPattern());
                break;
            case FolderAccess:
                Arg(step, "group", FolderGroupPattern());
                Arg(step, "mode", FolderModePattern());
                break;
            case InstallBackup:
                Arg(step, "data", DataPattern());
                break;
            case TimerState:
                Arg(step, "running", BoolPattern());
                Arg(step, "enabled", BoolPattern());
                break;
            case ScriptMode:
                Arg(step, "mode", ScriptModePattern());
                break;
            case BackupOwner:
                Arg(step, "owner", BackupOwnerPattern());
                break;
            case ReportMode:
                Arg(step, "mode", ReportModePattern());
                break;
            case TimerSchedule:
                Arg(step, "when", SchedulePattern());
                break;
            case ScriptSource:
                Arg(step, "data", DataPattern());
                Arg(step, "source", SourcePattern());
                break;
            case BackupMode:
                Arg(step, "mode", BackupModePattern());
                break;
            case FillBackupDisk or RunBackupJob: break;
            case InstallLabUser:
                Arg(step, "user", LabUserPattern());
                Arg(step, "group", LabGroupPattern());
                break;
            case SetUserLocked:
                Arg(step, "user", LabUserPattern());
                Arg(step, "locked", BoolPattern());
                break;
            case SetUserExpired:
                Arg(step, "user", LabUserPattern());
                Arg(step, "expired", BoolPattern());
                break;
            case SetUserShell:
                Arg(step, "user", LabUserPattern());
                Arg(step, "shell", ShellPattern());
                break;
            case SetLabUserGroup:
                Arg(step, "user", LabUserPattern());
                Arg(step, "group", LabGroupPattern());
                Arg(step, "member", BoolPattern());
                break;
            default: return false;
        }
        return true;
    }

    private static string FamilyScript(StepSpec step)
    {
        var a = step.Args;
        return step.Op switch
        {
            InstallShare => string.Join('\n', new[] { "set -e", $"getent group {TeamShare.Group} >/dev/null || groupadd {TeamShare.Group}" }
                .Concat(TeamShare.People.Select(p => $"id {p} >/dev/null 2>&1 || useradd --user-group --no-create-home --shell /usr/sbin/nologin {p}"))
                .Concat(TeamShare.People.Select(p => $"usermod -aG {TeamShare.Group} {p}"))
                .Concat([
                    $"install -d -m 2770 -o root -g {TeamShare.Group} {TeamShare.Folder}",
                    Put(TeamShare.File, "Quarterly summary (practice data).\n"),
                    $"chown root:{TeamShare.Group} {TeamShare.File}",
                    $"chmod 660 {TeamShare.File}",
                ])),
            GroupMember => a["member"] == "true" ? $"set -e\nusermod -aG {TeamShare.Group} {a["user"]}" : $"gpasswd -d {a["user"]} {TeamShare.Group} || true",
            // Five digits make GNU chmod clear the setgid bit on a folder when it is not asked for.
            FolderAccess => $"set -e\nchgrp {a["group"]} {TeamShare.Folder}\nchmod {a["mode"].PadLeft(5, '0')} {TeamShare.Folder}",
            InstallBackup => string.Join('\n',
                "set -e",
                $"id {BackupJob.User} >/dev/null 2>&1 || useradd --user-group --system --no-create-home --shell /usr/sbin/nologin {BackupJob.User}",
                "install -d -m 755 /srv/data /opt/veyralab/backup /var/backups",
                $"install -d -m 750 -o {BackupJob.User} -g {BackupJob.User} {BackupJob.Destination}",
                Put(BackupJob.Source(a["data"]), BackupJob.CurrentData),
                Put(BackupJob.Script, BackupJob.ScriptText(a["data"])),
                $"chmod 755 {BackupJob.Script}",
                Put(BackupJob.ServicePath, BackupJob.ServiceText),
                Put(BackupJob.TimerPath, BackupJob.TimerText),
                "systemctl daemon-reload",
                $"systemctl start {BackupJob.Name}.service", // one earlier copy, and its trace in the journal
                $"systemctl enable --now {BackupJob.Name}.timer"),
            TimerState => string.Join('\n',
                "set -e",
                $"systemctl {(a["enabled"] == "true" ? "enable" : "disable")} {BackupJob.Name}.timer",
                $"systemctl {(a["running"] == "true" ? "start" : "stop")} {BackupJob.Name}.timer"),
            ScriptMode => $"set -e\nchmod {a["mode"]} {BackupJob.Script}",
            BackupOwner => $"set -e\nchown {a["owner"]}:{a["owner"]} {BackupJob.Destination}",
            ReportMode => $"set -e\nchmod {a["mode"]} {TeamShare.File}",
            TimerSchedule => string.Join('\n',
                "set -e",
                Put(BackupJob.TimerPath, a["when"] == "monthly" ? BackupJob.MonthlyTimerText : BackupJob.TimerText),
                "systemctl daemon-reload",
                $"systemctl try-restart {BackupJob.Name}.timer"),
            ScriptSource => string.Join('\n',
                "set -e",
                Put(BackupJob.OldSource(a["data"]), BackupJob.OldData),
                Put(BackupJob.Script, SourceScript(a["data"], a["source"])),
                $"systemctl start {BackupJob.Name}.service"),
            BackupMode => $"set -e\nchmod {a["mode"]} {BackupJob.Destination}",
            // The copies get a filesystem of their own, two megabytes of it, and a forgotten file takes all of it.
            FillBackupDisk => string.Join('\n',
                "set -e",
                $"echo \"tmpfs {BackupJob.Destination} tmpfs size=2m,uid=$(id -u {BackupJob.User}),gid=$(id -g {BackupJob.User}),mode=755 0 0\" >> /etc/fstab",
                $"mount {BackupJob.Destination}",
                $"dd if=/dev/zero of={BackupJob.Leftover} bs=1M count=2 2>/dev/null || true",
                // So the job's last run is the failed one the ticket speaks of.
                $"systemctl start {BackupJob.Name}.service || true"),
            // So a broken job has a failed run to show, as the one that runs every night would.
            RunBackupJob => $"systemctl start {BackupJob.Name}.service || true",
            InstallLabUser => string.Join('\n',
                "set -e",
                $"getent group {a["group"]} >/dev/null || groupadd {a["group"]}",
                $"id {a["user"]} >/dev/null 2>&1 || useradd -m -s {LabUser.BashShell} {a["user"]}",
                $"usermod -aG {a["group"]} {a["user"]}",
                // A new account counts as locked until it has a password, so give it one that nobody knows.
                $"echo \"{a["user"]}:$(head -c 24 /dev/urandom | base64)\" | chpasswd",
                $"usermod -s {LabUser.BashShell} -e \"\" {a["user"]}"),
            SetUserLocked => $"set -e\npasswd {(a["locked"] == "true" ? "-l" : "-u")} {a["user"]}",
            SetUserExpired => $"set -e\nchage -E {(a["expired"] == "true" ? "0" : "-1")} {a["user"]}",
            SetUserShell => $"set -e\nusermod -s {a["shell"]} {a["user"]}",
            SetLabUserGroup => a["member"] == "true"
                ? $"set -e\nusermod -aG {a["group"]} {a["user"]}"
                : $"gpasswd -d {a["user"]} {a["group"]} || true",
            _ => ProjectScript(step),
        };
    }

    internal static string SourceScript(string data, string source) => source == "old"
        ? BackupJob.ScriptText(data).Replace(BackupJob.Source(data), BackupJob.OldSource(data))
        : BackupJob.ScriptText(data);

    [GeneratedRegex(@"\A(640|660)\z")] private static partial Regex ReportModePattern();
    [GeneratedRegex(@"\A(nightly|monthly)\z")] private static partial Regex SchedulePattern();
    [GeneratedRegex(@"\A(current|old)\z")] private static partial Regex SourcePattern();
    [GeneratedRegex(@"\A(750|777)\z")] private static partial Regex BackupModePattern();
    [GeneratedRegex(@"\A(maria|sam|priya)\z")] private static partial Regex PersonPattern();
    [GeneratedRegex(@"\A(root|reports)\z")] private static partial Regex FolderGroupPattern();
    [GeneratedRegex(@"\A(700|750|770|2770|2777)\z")] private static partial Regex FolderModePattern();
    [GeneratedRegex(@"\A(orders|invoices|customers)\z")] private static partial Regex DataPattern();
    [GeneratedRegex(@"\A(644|755)\z")] private static partial Regex ScriptModePattern();
    [GeneratedRegex(@"\A(root|backupsvc)\z")] private static partial Regex BackupOwnerPattern();
    [GeneratedRegex(@"\Alabuser\z")] private static partial Regex LabUserPattern();
    [GeneratedRegex(@"\Alabops\z")] private static partial Regex LabGroupPattern();
    [GeneratedRegex(@"\A(/bin/bash|/usr/sbin/nologin)\z")] private static partial Regex ShellPattern();
}

public static partial class CheckCatalog
{
    /// <summary>The "Account expires" date that chage -l prints, such as "Jan 01, 1970" or "never".</summary>
    private static string? Expiry(string chage) => chage.Split('\n')
        .FirstOrDefault(l => l.StartsWith("Account expires", StringComparison.Ordinal))?.Split(':', 2)[^1].Trim();

    // An account stops working on the day it expires.
    private static bool Passed(string date) => DateTime.TryParseExact(date, "MMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.None, out var day) && day <= DateTime.UtcNow.Date;

    // Each is one command, or one command and "&& echo", because a real VM runs it behind a single sudo.
    // Access is tested with bash's own "[": the test program in Ubuntu 26.04 ignores a person's extra groups.
    private static CheckProbe FamilyProbe(ConditionSpec check)
    {
        string Person() => check.Args.GetValueOrDefault("user", "") is var user && TeamShare.People.Contains(user)
            ? user : throw new InvalidDataException($"{check.Type} needs a known user.");
        string Data() => check.Args.GetValueOrDefault("data", "") is "orders" or "invoices" or "customers"
            ? check.Args["data"] : throw new InvalidDataException($"{check.Type} needs a known data set.");
        static string Sha(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        static bool Yes(string output) => output.Trim() == "yes";
        static string Mode(string output) => output.Trim();

        string LabAccount() => check.Args.GetValueOrDefault("user", LabUser.Name) is var u && u == LabUser.Name
            ? u : throw new InvalidDataException($"{check.Type} needs a valid user name.");
        string LabGrp() => check.Args.GetValueOrDefault("group", LabUser.Group) is var g && g == LabUser.Group
            ? g : throw new InvalidDataException($"{check.Type} needs a valid group name.");
        return check.Type switch
        {
            "user_can_read" => new($"sudo -u {Person()} bash -c '[ -r {TeamShare.File} ]' && echo yes", Yes),
            "user_can_write" => new($"sudo -u {Person()} bash -c '[ -w {TeamShare.Folder} ]' && echo yes", Yes),
            "report_editable" => new($"sudo -u {Person()} bash -c '[ -w {TeamShare.File} ]' && echo yes", Yes),
            "folder_private" => new($"stat -c %a {TeamShare.Folder}", o => Mode(o) is { Length: >= 3 } m && m[^1] == '0'),
            "folder_setgid" => new($"stat -c %a {TeamShare.Folder}", o => Mode(o) is { Length: 4 } m && m[0] is '2' or '3' or '6' or '7'),
            "timer_active" => new($"systemctl is-active {BackupJob.Name}.timer", o => o.Trim() == "active"),
            "timer_enabled" => new($"systemctl is-enabled {BackupJob.Name}.timer", o => o.Trim() == "enabled"),
            "backup_runs" => new($"systemctl start {BackupJob.Name}.service && echo yes", Yes),
            "backup_script_unchanged" => new($"sha256sum {BackupJob.Script}", o => o.TrimStart().StartsWith(Sha(BackupJob.ScriptText(Data())), StringComparison.Ordinal)),
            // Any time of night will do, as long as it is every day.
            // Through systemctl, so a drop-in made with "systemctl edit" counts as much as editing the unit.
            "timer_nightly" => new($"systemctl cat {BackupJob.Name}.timer", o => Regex.IsMatch(o, @"^OnCalendar=(daily|\*-\*-\* \d{1,2}:\d\d(:\d\d)?)[ \t\r]*$", RegexOptions.Multiline)),
            "backup_current" => new($"cmp -s {BackupJob.Source(Data())} {BackupJob.Destination}/{Data()}.csv && echo yes", Yes),
            // Runs the job first, so a copy made by hand does not count for a job that still saves the wrong thing.
            "backup_job_current" => new($"bash -c 'systemctl start {BackupJob.Name}.service && cmp -s {BackupJob.Source(Data())} {BackupJob.Destination}/{Data()}.csv' && echo yes", Yes),
            "backup_user" => new($"systemctl show -p User --value {BackupJob.Name}.service", o => o.Trim() == BackupJob.User),
            "backup_not_writable_by_all" => new($"stat -c %a {BackupJob.Destination}", o => Mode(o) is { Length: >= 3 } m && m[^1] is '0' or '1' or '4' or '5'),
            // Expired, not only locked: a locked password still lets an SSH key in.
            "account_expired" => new($"chage -l {Person()}", o => Expiry(o) is { } when && when != "never" && Passed(when)),
            "account_not_expired" => new($"chage -l {Person()}", o => Expiry(o) is { } when && (when == "never" || !Passed(when))),
            "left_share_group" => new($"id -nG {Person()}", o => o.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } groups
                && !groups.Contains(TeamShare.Group)),
            "user_unlocked" => new($"passwd -S {LabAccount()}", o => o.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var status, ..] && status != "L"),
            "user_not_expired" => new($"chage -l {LabAccount()}", o => o.Split('\n').Any(l => l.StartsWith("Account expires", StringComparison.Ordinal) && l.Contains("never", StringComparison.Ordinal))),
            "user_shell_bash" => new($"getent passwd {LabAccount()}", o => o.Trim().Split(':') is { Length: >= 7 } parts && parts[6] == LabUser.BashShell),
            "lab_user_in_group" => new($"id -nG {LabAccount()}", o => o.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(LabGrp(), StringComparer.Ordinal)),
            _ => ProjectProbe(check),
        };
    }
}
