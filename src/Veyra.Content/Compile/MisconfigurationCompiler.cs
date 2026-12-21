using Veyra.Content.Catalog;
using Veyra.Content.Model;

namespace Veyra.Content.Compile;

internal static class MisconfigurationCompiler
{
    public static void Compile(KindReader r, ContentNode spec, ContentLoader.Compiled compiled)
    {
        if (!r.Object(spec, "spec", ["entries"], []))
        {
            return;
        }

        foreach (ContentNode entry in r.List(spec, "entries"))
        {
            if (r.Object(entry, "entry", ["id", "severity", "description", "evidence", "remediation"], []))
            {
                compiled.Misconfigurations.Add(new MisconfigurationKind(
                    r.Str(entry, "id") ?? string.Empty,
                    r.Str(entry, "severity") ?? string.Empty,
                    r.Str(entry, "description") ?? string.Empty,
                    r.Str(entry, "evidence") ?? string.Empty,
                    r.Str(entry, "remediation") ?? string.Empty));
            }
        }
    }
}
