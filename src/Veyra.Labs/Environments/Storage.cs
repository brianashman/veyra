namespace Veyra.Labs.Environments;

/// <summary>A collector whose log was deleted while it still had it open, so the space never came back.</summary>
public static class Collector
{
    public const string Unit = "metrics-collector.service";
    public const string ExportUnit = "metrics-export.service";
    public const string Folder = "/var/log/collector";
    public const string Log = Folder + "/debug.log";
    public const string Config = "/etc/collector/collector.conf";
    public const string Source = "/etc/collector/export.csv";
    public const string Script = "/opt/veyralab/collector/collector.sh";
    public const string ExportScript = "/opt/veyralab/collector/export.sh";
    public const string ScriptText = "#!/bin/sh\n. " + Config + "\nexec >>" + Log + "\necho collector started\n"
        + "if [ \"$DEBUG\" = 1 ]; then head -c 8000000 /dev/zero || true; fi\nexec sleep infinity\n";
    public const string ExportScriptText = "#!/bin/sh\ncp " + Source + " " + Folder + "/export.csv\n";
    public const string UnitText = "[Unit]\nDescription=Metrics collector\n\n[Service]\nExecStart=" + Script + "\n\n[Install]\nWantedBy=multi-user.target\n";
    public const string ExportText = "[Unit]\nDescription=Metrics export\n\n[Service]\nType=oneshot\nExecStart=" + ExportScript + "\n";
    public static string ConfigText(bool debug) => $"# Set DEBUG=1 to log everything. It is very noisy.\nDEBUG={(debug ? 1 : 0)}\n";
}

/// <summary>A shop whose small filesystem has room but no inodes left, filled with old session files.</summary>
public static class Sessions
{
    public const string Unit = "shop-checkout.service";
    public const string Folder = "/var/lib/shop";
    public const string Image = "/var/lib/veyralab/shop.img";
    public const string Store = Folder + "/sessions";
    public const string Settings = Folder + "/settings.ini";
    public const string Script = "/opt/veyralab/shop/checkout.sh";
    public const string ScriptText = "#!/bin/sh\nset -e\ntouch " + Store + "/checkout-test\nrm " + Store + "/checkout-test\n";
    public const string UnitText = "[Unit]\nDescription=Shop checkout self-test\n\n[Service]\nType=oneshot\nExecStart=" + Script + "\n";
    public const string SettingsText = "currency=EUR\ntax_rate=21\n";
    /// <summary>The filesystem's own top folder counts as one.</summary>
    public const int Inodes = 128;
}

public static partial class OperationCatalog
{
    public const string InstallCollector = "install_collector";
    public const string InstallShop = "install_session_store";

    private static bool ValidateStorage(StepSpec step) => step.Op is InstallCollector or InstallShop;

    private static string StorageScript(StepSpec step) => step.Op switch
    {
        InstallCollector => string.Join('\n',
            "set -e",
            "install -d -m 755 /etc/collector /opt/veyralab/collector " + Collector.Folder,
            $"echo 'tmpfs {Collector.Folder} tmpfs size=4m,mode=755 0 0' >> /etc/fstab",
            $"mount {Collector.Folder}",
            Put(Collector.Config, Collector.ConfigText(true)),
            Put(Collector.Source, BackupJob.CurrentData),
            Put(Collector.Script, Collector.ScriptText),
            Put(Collector.ExportScript, Collector.ExportScriptText),
            $"chmod 755 {Collector.Script} {Collector.ExportScript}",
            Put("/etc/systemd/system/" + Collector.Unit, Collector.UnitText),
            Put("/etc/systemd/system/" + Collector.ExportUnit, Collector.ExportText),
            "systemctl daemon-reload",
            $"systemctl enable --now {Collector.Unit}",
            "sleep 2",
            // Debug was switched off and the log deleted, but the collector was never restarted.
            Put(Collector.Config, Collector.ConfigText(false)),
            $"rm {Collector.Log}",
            $"systemctl start {Collector.ExportUnit} || true"),
        InstallShop => string.Join('\n',
            "set -e",
            "install -d -m 755 /opt/veyralab/shop " + Sessions.Folder,
            // Kept in a file, not in memory: a restart must not empty the shop.
            "install -d -m 755 /var/lib/veyralab",
            $"truncate -s 8M {Sessions.Image}",
            $"mkfs.ext4 -q -F -m 0 -N {Sessions.Inodes} -O ^has_journal {Sessions.Image}",
            $"echo '{Sessions.Image} {Sessions.Folder} ext4 loop 0 0' >> /etc/fstab",
            $"mount {Sessions.Folder}",
            "install -d -m 755 " + Sessions.Store,
            Put(Sessions.Settings, Sessions.SettingsText),
            Put(Sessions.Script, Sessions.ScriptText),
            $"chmod 755 {Sessions.Script}",
            Put("/etc/systemd/system/" + Sessions.Unit, Sessions.UnitText),
            "systemctl daemon-reload",
            $"i=1; while touch {Sessions.Store}/sess_$i 2>/dev/null; do i=$((i+1)); done",
            $"systemctl start {Sessions.Unit} || true"),
        _ => throw new InvalidDataException(step.Op),
    };
}

public static partial class CheckCatalog
{
    private static CheckProbe StorageProbe(ConditionSpec check)
    {
        // The last line of "df --output=NAME", under its heading.
        static long Number(string output) => long.TryParse(output.Trim().Split('\n')[^1].Trim(), out var n) ? n : -1;
        static bool Yes(string output) => output.Trim() == "yes";
        return check.Type switch
        {
            "collector_running" => new($"systemctl is-active {Collector.Unit}", o => o.Trim() == "active"),
            "collector_at_boot" => new($"systemctl is-enabled {Collector.Unit}", o => o.Trim() == "enabled"),
            "collector_space_freed" => new($"df -k --output=used {Collector.Folder}", o => Number(o) is >= 0 and < 1024),
            "export_runs" => new($"systemctl start {Collector.ExportUnit} && echo yes", Yes),
            "shop_has_inodes" => new($"df --output=iavail {Sessions.Folder}", o => Number(o) >= 40),
            "shop_checkout_runs" => new($"systemctl start {Sessions.Unit} && echo yes", Yes),
            "shop_settings_kept" => new($"sha256sum {Sessions.Settings}", o => o.TrimStart().StartsWith(
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Sessions.SettingsText))), StringComparison.Ordinal)),
            _ => throw new InvalidDataException($"Check '{check.Type}' is not in the approved catalog."),
        };
    }
}
