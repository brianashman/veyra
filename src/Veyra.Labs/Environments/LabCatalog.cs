namespace Veyra.Labs.Environments;

/// <summary>
/// The approved operations and checks of one operating system. A definition names entries, and only its system's
/// catalog turns them into something that runs.
/// </summary>
public interface ILabCatalog
{
    /// <summary>Throws InvalidDataException for an operation that is not approved.</summary>
    void ValidateOperation(StepSpec step);
    /// <summary>The administrator script that applies a validated operation to a real lab machine.</summary>
    string ToScript(StepSpec step);
    /// <summary>The command that tests a condition and how to read its output. Throws for one that is not approved.</summary>
    CheckProbe Probe(ConditionSpec check);
}

/// <summary>The Linux catalog: <see cref="OperationCatalog"/> and <see cref="CheckCatalog"/>.</summary>
public sealed class LinuxCatalog : ILabCatalog
{
    public static readonly LinuxCatalog Instance = new();

    public void ValidateOperation(StepSpec step) => OperationCatalog.Validate(step);
    public string ToScript(StepSpec step) => OperationCatalog.ToScript(step);
    public CheckProbe Probe(ConditionSpec check) => CheckCatalog.Probe(check);
}
