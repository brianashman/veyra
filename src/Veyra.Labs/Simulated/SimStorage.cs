using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>The collector's deleted log and the shop's inodes on the simulated server.</summary>
public sealed partial class SimMachine
{
    /// <summary>The collector's open file. While it has content, the deleted log still takes up the filesystem.</summary>
    public const string CollectorOutput = "/proc/2100/fd/1";

    private void ApplyStorage(StepSpec step)
    {
        if (step.Op == OperationCatalog.InstallCollector)
        {
            Put(Collector.Config, Collector.ConfigText(false));
            Put(Collector.Source, BackupJob.CurrentData);
            Put(Collector.Script, Collector.ScriptText, mode: "755");
            Put(Collector.ExportScript, Collector.ExportScriptText, mode: "755");
            Put(UnitFolder + Collector.Unit, Collector.UnitText);
            Put(UnitFolder + Collector.ExportUnit, Collector.ExportText);
            Put(Collector.Folder + "/.keep", "");
            Files.Remove(Collector.Folder + "/.keep");
            Put(CollectorOutput, "(8 MB of debug messages)\n", mode: "200");
            Files["/proc/2100/fd"].Mode = Octal("500");
            ReloadUnits();
            Units[Collector.Unit] = Units[Collector.Unit] with { Enabled = true, Active = true };
            Units[Collector.ExportUnit] = Units[Collector.ExportUnit] with { Failed = true };
            Log("cp", $"error writing '{Collector.Folder}/export.csv': No space left on device");
            Log("systemd[1]", $"{Collector.ExportUnit}: Failed with result 'exit-code'.");
        }
        else if (step.Op == OperationCatalog.InstallShop)
        {
            Put(Sessions.Settings, Sessions.SettingsText);
            Put(Sessions.Script, Sessions.ScriptText, mode: "755");
            Put(UnitFolder + Sessions.Unit, Sessions.UnitText);
            // The top folder, "sessions" and the settings file take the other three.
            for (var i = 1; i <= Sessions.Inodes - 3; i++) Put($"{Sessions.Store}/sess_{i}", "");
            ReloadUnits();
            Units[Sessions.Unit] = Units[Sessions.Unit] with { Failed = true };
            Log("touch", $"cannot touch '{Sessions.Store}/checkout-test': No space left on device");
            Log("systemd[1]", $"{Sessions.Unit}: Failed with result 'exit-code'.");
        }
    }

    public bool CollectorHoldsSpace => Units.GetValueOrDefault(Collector.Unit) is { Active: true }
        && Files.GetValueOrDefault(CollectorOutput) is { Content.Length: > 0 };

    public int ShopInodes => 1 + Files.Keys.Count(p => p.StartsWith(Sessions.Folder + "/", StringComparison.Ordinal));

    /// <summary>Whether writing to this path fails because its filesystem is full.</summary>
    public bool NoRoom(string path, bool isNew) =>
        (path.StartsWith(Collector.Folder + "/", StringComparison.Ordinal) && CollectorHoldsSpace)
        || (isNew && path.StartsWith(Sessions.Folder + "/", StringComparison.Ordinal) && ShopInodes >= Sessions.Inodes);
}
