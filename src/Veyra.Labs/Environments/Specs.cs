namespace Veyra.Labs.Environments;

public sealed record StepSpec
{
    public required string Op { get; init; }
    public Dictionary<string, string> Args { get; init; } = [];
}

public sealed record ConditionSpec
{
    public required string Type { get; init; }
    public Dictionary<string, string> Args { get; init; } = [];
}
