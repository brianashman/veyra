namespace Veyra.Content.Yaml;

/// <summary>
/// One-based source position within a YAML content file.
/// </summary>
/// <param name="Line">One-based line number.</param>
/// <param name="Column">One-based column number.</param>
public readonly record struct YamlPosition(int Line, int Column);
