using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Veyra.Content.Catalog;
using Veyra.Content.Model;
using Veyra.Content.Yaml;

namespace Veyra.Content.Safety;

/// <summary>
/// The allow and deny lists of the safety lint. They are read from the built-in pack (<c>catalogs/safety/lists.yaml</c>), never from a pack under
/// validation, so third-party packs cannot weaken them (synthetic data policy §7).
/// </summary>
public sealed class SafetyLists
{
    private static readonly Lazy<SafetyLists> _builtIn = new(LoadBuiltIn);
    private static readonly Lazy<string> _builtInText = new(() =>
    {
        using Stream stream = new EmbeddedContentSource().OpenRead(PolicyPath);
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false));
        return reader.ReadToEnd();
    });

    private SafetyLists(ImmutableArray<string> domains, ImmutableArray<string> tools, ImmutableArray<string> brands, ImmutableHashSet<string> cloudAccounts, ImmutableHashSet<string> testCards)
    {
        AllowedDomains = domains;
        DeniedTools = tools;
        DeniedBrands = brands;
        DeniedCloudAccounts = cloudAccounts;
        TestCardNumbers = testCards;
    }

    /// <summary>The path of the policy file inside a pack.</summary>
    public const string PolicyPath = "catalogs/safety/lists.yaml";

    /// <summary>Returns whether a file is the unmodified policy file of the built-in pack. Only that exact file is exempt from the lint (it names the denied tools); a changed copy is not.</summary>
    /// <param name="relativePath">Path inside the pack.</param>
    /// <param name="text">The file text.</param>
    /// <returns>True when the file is the built-in policy file.</returns>
    public static bool IsBuiltInPolicyFile(string relativePath, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return relativePath == PolicyPath && string.Equals(text, _builtInText.Value, StringComparison.Ordinal);
    }

    /// <summary>Gets the lists of the built-in pack.</summary>
    public static SafetyLists BuiltIn => _builtIn.Value;

    /// <summary>Gets domain suffixes that may appear (platform-intrinsic names and documentation sources). Reserved namespaces are built in.</summary>
    public ImmutableArray<string> AllowedDomains { get; }

    /// <summary>Gets real offensive-tool, malware-family and threat-actor names (lower case).</summary>
    public ImmutableArray<string> DeniedTools { get; }

    /// <summary>Gets real brand names that must not appear in impersonation templates (lower case).</summary>
    public ImmutableArray<string> DeniedBrands { get; }

    /// <summary>Gets publicly known cloud account identifiers.</summary>
    public ImmutableHashSet<string> DeniedCloudAccounts { get; }

    /// <summary>Gets documented payment card test numbers.</summary>
    public ImmutableHashSet<string> TestCardNumbers { get; }

    /// <summary>Creates lists from explicit values (tests).</summary>
    /// <param name="domains">Allowed domain suffixes.</param>
    /// <param name="tools">Denied tool names.</param>
    /// <param name="brands">Denied brand names.</param>
    /// <param name="cloudAccounts">Denied cloud account identifiers.</param>
    /// <param name="testCards">Allowed test card numbers.</param>
    /// <returns>The lists.</returns>
    public static SafetyLists Create(IEnumerable<string> domains, IEnumerable<string> tools, IEnumerable<string> brands, IEnumerable<string> cloudAccounts, IEnumerable<string> testCards)
        => new([.. domains], [.. tools], [.. brands], [.. cloudAccounts], [.. testCards]);

    private static SafetyLists LoadBuiltIn()
    {
        var source = new EmbeddedContentSource();
        using Stream stream = source.OpenRead("catalogs/safety/lists.yaml");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        YamlParseResult parsed = RestrictedYamlParser.Parse(memory.ToArray(), "catalogs/safety/lists.yaml");
        if (parsed.Root is null || parsed.HasErrors)
        {
            throw new InvalidOperationException("The built-in safety lists are invalid.");
        }

        ContentNode spec = ContentNode.FromYaml(parsed.Root).Get("spec") ?? throw new InvalidOperationException("The built-in safety lists have no spec.");
        ImmutableArray<string> Values(string key)
        {
            ImmutableArray<string>.Builder list = ImmutableArray.CreateBuilder<string>();
            if (spec.Get(key) is { Kind: NodeKind.Array } array)
            {
                foreach (ContentNode entry in array.Items)
                {
                    if (entry.Get("value") is { } value)
                    {
                        list.Add(value.Kind == NodeKind.Text ? value.StringValue : value.IntegerValue.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
            }

            return list.ToImmutable();
        }

        return new SafetyLists(
            Values("allowedDomains"),
            [.. Values("deniedTools").AsEnumerable().Select(v => v.ToLowerInvariant())],
            [.. Values("deniedBrands").AsEnumerable().Select(v => v.ToLowerInvariant())],
            [.. Values("deniedCloudAccounts")],
            [.. Values("testCardNumbers")]);
    }
}
