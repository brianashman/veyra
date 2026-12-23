using Veyra.Labs.Environments;

namespace Veyra.Labs.Simulated;

/// <summary>What the practice service's unit file and its drop-ins add up to.</summary>
public sealed partial class SimMachine
{
    public IEnumerable<string> DropIns() => Files.Where(f => !f.Value.IsDirectory && f.Key.StartsWith(UnitFaults.DropInFolder + "/", StringComparison.Ordinal)
        && f.Key.EndsWith(".conf", StringComparison.Ordinal)).Select(f => f.Key).Order(StringComparer.Ordinal);

    /// <summary>The practice unit as systemd would run it: a later setting in a drop-in wins.</summary>
    public Dictionary<string, string> ServiceSettings() =>
        Parse(string.Join('\n', new[] { LabService.UnitPath }.Concat(DropIns()).Where(Files.ContainsKey).Select(p => Files[p].Content)));
}
