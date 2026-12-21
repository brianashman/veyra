using System.Globalization;
using System.Text;

namespace Veyra.Core.Validation;

/// <summary>
/// Source location associated with a <see cref="Diagnostic"/>.
/// </summary>
/// <param name="Pack">Optional content pack identifier.</param>
/// <param name="File">Optional pack-relative file path using forward slashes.</param>
/// <param name="Line">Optional 1-based line number.</param>
/// <param name="Column">Optional 1-based column number.</param>
/// <param name="ContentId">Optional content item identifier.</param>
public readonly record struct DiagnosticLocation(
    string? Pack = null,
    string? File = null,
    int? Line = null,
    int? Column = null,
    string? ContentId = null)
{
    /// <inheritdoc />
    public override string ToString()
    {
        StringBuilder builder = new();
        if (!string.IsNullOrEmpty(Pack))
        {
            builder.Append(Pack);
        }

        if (!string.IsNullOrEmpty(File))
        {
            if (builder.Length > 0)
            {
                builder.Append(':');
            }

            builder.Append(File);
        }

        if (Line.HasValue)
        {
            bool hasPrefix = builder.Length > 0;
            if (hasPrefix)
            {
                builder.Append('(');
            }

            builder.Append(CultureInfo.InvariantCulture, $"{Line.Value}");
            if (Column.HasValue)
            {
                builder.Append(CultureInfo.InvariantCulture, $",{Column.Value}");
            }

            if (hasPrefix)
            {
                builder.Append(')');
            }
        }

        if (!string.IsNullOrEmpty(ContentId))
        {
            if (builder.Length > 0)
            {
                builder.Append(" [");
                builder.Append(ContentId);
                builder.Append(']');
            }
            else
            {
                builder.Append(ContentId);
            }
        }

        return builder.ToString();
    }
}
