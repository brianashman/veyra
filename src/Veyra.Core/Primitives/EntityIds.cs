using System;
using System.Globalization;

namespace Veyra.Core.Primitives;

internal static class EntityIdParsing
{
    internal static bool TryParseUInt32(ReadOnlySpan<char> text, string prefix, out uint value)
    {
        if (text.Length <= prefix.Length + 1
            || !text.StartsWith(prefix.AsSpan(), StringComparison.Ordinal)
            || text[prefix.Length] != '-')
        {
            value = 0;
            return false;
        }

        ReadOnlySpan<char> digits = text[(prefix.Length + 1)..];
        for (int i = 0; i < digits.Length; i++)
        {
            if (digits[i] < '0' || digits[i] > '9')
            {
                value = 0;
                return false;
            }
        }

        return uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    internal static bool TryParseUInt64Hex(ReadOnlySpan<char> text, string prefix, out ulong value)
    {
        if (text.Length != prefix.Length + 1 + 12
            || !text.StartsWith(prefix.AsSpan(), StringComparison.Ordinal)
            || text[prefix.Length] != '-')
        {
            value = 0;
            return false;
        }

        ReadOnlySpan<char> hex = text[(prefix.Length + 1)..];
        for (int i = 0; i < hex.Length; i++)
        {
            char c = hex[i];
            bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                value = 0;
                return false;
            }
        }

        return ulong.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>Identifies a physical or logical site.</summary>
public readonly record struct SiteId(uint Value) : IEntityId<SiteId>
{
    /// <inheritdoc />
    public static string Prefix => "site";

    /// <inheritdoc />
    public int CompareTo(SiteId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(SiteId left, SiteId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(SiteId left, SiteId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(SiteId left, SiteId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(SiteId left, SiteId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>site-0003</c>.</summary>
    public static SiteId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out SiteId result)
            ? result
            : throw new FormatException($"Invalid SiteId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>site-0003</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out SiteId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new SiteId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"site-{Value:D4}");
}

/// <summary>Identifies a department.</summary>
public readonly record struct DepartmentId(uint Value) : IEntityId<DepartmentId>
{
    /// <inheritdoc />
    public static string Prefix => "dept";

    /// <inheritdoc />
    public int CompareTo(DepartmentId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(DepartmentId left, DepartmentId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(DepartmentId left, DepartmentId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(DepartmentId left, DepartmentId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(DepartmentId left, DepartmentId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>dept-0012</c>.</summary>
    public static DepartmentId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out DepartmentId result)
            ? result
            : throw new FormatException($"Invalid DepartmentId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>dept-0012</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out DepartmentId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new DepartmentId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"dept-{Value:D4}");
}

/// <summary>Identifies a simulated person.</summary>
public readonly record struct PersonId(uint Value) : IEntityId<PersonId>
{
    /// <inheritdoc />
    public static string Prefix => "person";

    /// <inheritdoc />
    public int CompareTo(PersonId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(PersonId left, PersonId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(PersonId left, PersonId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(PersonId left, PersonId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(PersonId left, PersonId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>person-000042</c>.</summary>
    public static PersonId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out PersonId result)
            ? result
            : throw new FormatException($"Invalid PersonId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>person-000042</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out PersonId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new PersonId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"person-{Value:D6}");
}

/// <summary>Identifies an identity directory.</summary>
public readonly record struct DirectoryId(uint Value) : IEntityId<DirectoryId>
{
    /// <inheritdoc />
    public static string Prefix => "dir";

    /// <inheritdoc />
    public int CompareTo(DirectoryId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(DirectoryId left, DirectoryId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(DirectoryId left, DirectoryId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(DirectoryId left, DirectoryId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(DirectoryId left, DirectoryId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>dir-0001</c>.</summary>
    public static DirectoryId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out DirectoryId result)
            ? result
            : throw new FormatException($"Invalid DirectoryId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>dir-0001</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out DirectoryId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new DirectoryId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"dir-{Value:D4}");
}

/// <summary>Identifies an account unique across directories.</summary>
public readonly record struct AccountId(uint Value) : IEntityId<AccountId>
{
    /// <inheritdoc />
    public static string Prefix => "acct";

    /// <inheritdoc />
    public int CompareTo(AccountId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(AccountId left, AccountId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(AccountId left, AccountId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(AccountId left, AccountId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(AccountId left, AccountId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>acct-000137</c>.</summary>
    public static AccountId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out AccountId result)
            ? result
            : throw new FormatException($"Invalid AccountId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>acct-000137</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out AccountId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new AccountId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"acct-{Value:D6}");
}

/// <summary>Identifies a security or distribution group.</summary>
public readonly record struct GroupId(uint Value) : IEntityId<GroupId>
{
    /// <inheritdoc />
    public static string Prefix => "grp";

    /// <inheritdoc />
    public int CompareTo(GroupId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(GroupId left, GroupId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(GroupId left, GroupId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(GroupId left, GroupId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(GroupId left, GroupId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>grp-000210</c>.</summary>
    public static GroupId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out GroupId result)
            ? result
            : throw new FormatException($"Invalid GroupId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>grp-000210</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out GroupId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new GroupId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"grp-{Value:D6}");
}

/// <summary>Identifies a simulated host.</summary>
public readonly record struct HostId(uint Value) : IEntityId<HostId>
{
    /// <inheritdoc />
    public static string Prefix => "host";

    /// <inheritdoc />
    public int CompareTo(HostId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(HostId left, HostId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(HostId left, HostId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(HostId left, HostId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(HostId left, HostId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>host-000318</c>.</summary>
    public static HostId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out HostId result)
            ? result
            : throw new FormatException($"Invalid HostId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>host-000318</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out HostId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new HostId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"host-{Value:D6}");
}

/// <summary>Identifies a network segment.</summary>
public readonly record struct NetworkSegmentId(uint Value) : IEntityId<NetworkSegmentId>
{
    /// <inheritdoc />
    public static string Prefix => "seg";

    /// <inheritdoc />
    public int CompareTo(NetworkSegmentId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(NetworkSegmentId left, NetworkSegmentId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(NetworkSegmentId left, NetworkSegmentId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(NetworkSegmentId left, NetworkSegmentId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(NetworkSegmentId left, NetworkSegmentId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>seg-0004</c>.</summary>
    public static NetworkSegmentId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out NetworkSegmentId result)
            ? result
            : throw new FormatException($"Invalid NetworkSegmentId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>seg-0004</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out NetworkSegmentId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new NetworkSegmentId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"seg-{Value:D4}");
}

/// <summary>Identifies a network subnet.</summary>
public readonly record struct SubnetId(uint Value) : IEntityId<SubnetId>
{
    /// <inheritdoc />
    public static string Prefix => "net";

    /// <inheritdoc />
    public int CompareTo(SubnetId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(SubnetId left, SubnetId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(SubnetId left, SubnetId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(SubnetId left, SubnetId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(SubnetId left, SubnetId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>net-0011</c>.</summary>
    public static SubnetId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out SubnetId result)
            ? result
            : throw new FormatException($"Invalid SubnetId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>net-0011</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out SubnetId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new SubnetId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"net-{Value:D4}");
}

/// <summary>Identifies a network service endpoint.</summary>
public readonly record struct ServiceId(uint Value) : IEntityId<ServiceId>
{
    /// <inheritdoc />
    public static string Prefix => "svc";

    /// <inheritdoc />
    public int CompareTo(ServiceId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ServiceId left, ServiceId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ServiceId left, ServiceId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ServiceId left, ServiceId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ServiceId left, ServiceId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>svc-0021</c>.</summary>
    public static ServiceId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ServiceId result)
            ? result
            : throw new FormatException($"Invalid ServiceId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>svc-0021</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ServiceId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new ServiceId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"svc-{Value:D4}");
}

/// <summary>Identifies a business application.</summary>
public readonly record struct ApplicationId(uint Value) : IEntityId<ApplicationId>
{
    /// <inheritdoc />
    public static string Prefix => "app";

    /// <inheritdoc />
    public int CompareTo(ApplicationId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ApplicationId left, ApplicationId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ApplicationId left, ApplicationId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ApplicationId left, ApplicationId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ApplicationId left, ApplicationId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>app-0007</c>.</summary>
    public static ApplicationId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ApplicationId result)
            ? result
            : throw new FormatException($"Invalid ApplicationId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>app-0007</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ApplicationId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new ApplicationId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"app-{Value:D4}");
}

/// <summary>Identifies a cloud tenant.</summary>
public readonly record struct TenantId(uint Value) : IEntityId<TenantId>
{
    /// <inheritdoc />
    public static string Prefix => "ten";

    /// <inheritdoc />
    public int CompareTo(TenantId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(TenantId left, TenantId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(TenantId left, TenantId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(TenantId left, TenantId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(TenantId left, TenantId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>ten-0002</c>.</summary>
    public static TenantId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out TenantId result)
            ? result
            : throw new FormatException($"Invalid TenantId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>ten-0002</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out TenantId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new TenantId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"ten-{Value:D4}");
}

/// <summary>Identifies a file share.</summary>
public readonly record struct ShareId(uint Value) : IEntityId<ShareId>
{
    /// <inheritdoc />
    public static string Prefix => "share";

    /// <inheritdoc />
    public int CompareTo(ShareId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ShareId left, ShareId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ShareId left, ShareId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ShareId left, ShareId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ShareId left, ShareId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>share-0005</c>.</summary>
    public static ShareId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ShareId result)
            ? result
            : throw new FormatException($"Invalid ShareId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>share-0005</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ShareId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new ShareId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"share-{Value:D4}");
}

/// <summary>Identifies a document descriptor.</summary>
public readonly record struct DocumentId(uint Value) : IEntityId<DocumentId>
{
    /// <inheritdoc />
    public static string Prefix => "doc";

    /// <inheritdoc />
    public int CompareTo(DocumentId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(DocumentId left, DocumentId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(DocumentId left, DocumentId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(DocumentId left, DocumentId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(DocumentId left, DocumentId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>doc-0012345</c>.</summary>
    public static DocumentId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out DocumentId result)
            ? result
            : throw new FormatException($"Invalid DocumentId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>doc-0012345</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out DocumentId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new DocumentId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"doc-{Value:D7}");
}

/// <summary>Identifies a mailbox.</summary>
public readonly record struct MailboxId(uint Value) : IEntityId<MailboxId>
{
    /// <inheritdoc />
    public static string Prefix => "mbx";

    /// <inheritdoc />
    public int CompareTo(MailboxId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(MailboxId left, MailboxId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(MailboxId left, MailboxId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(MailboxId left, MailboxId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(MailboxId left, MailboxId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>mbx-000042</c>.</summary>
    public static MailboxId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out MailboxId result)
            ? result
            : throw new FormatException($"Invalid MailboxId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>mbx-000042</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out MailboxId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new MailboxId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"mbx-{Value:D6}");
}

/// <summary>Identifies a deployed sensor.</summary>
public readonly record struct SensorId(uint Value) : IEntityId<SensorId>
{
    /// <inheritdoc />
    public static string Prefix => "sensor";

    /// <inheritdoc />
    public int CompareTo(SensorId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(SensorId left, SensorId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(SensorId left, SensorId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(SensorId left, SensorId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(SensorId left, SensorId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>sensor-00031</c>.</summary>
    public static SensorId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out SensorId result)
            ? result
            : throw new FormatException($"Invalid SensorId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>sensor-00031</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out SensorId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new SensorId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"sensor-{Value:D5}");
}

/// <summary>Identifies a telemetry sink (channel or log file).</summary>
public readonly record struct SinkId(uint Value) : IEntityId<SinkId>
{
    /// <inheritdoc />
    public static string Prefix => "sink";

    /// <inheritdoc />
    public int CompareTo(SinkId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(SinkId left, SinkId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(SinkId left, SinkId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(SinkId left, SinkId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(SinkId left, SinkId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>sink-00057</c>.</summary>
    public static SinkId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out SinkId result)
            ? result
            : throw new FormatException($"Invalid SinkId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>sink-00057</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out SinkId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new SinkId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"sink-{Value:D5}");
}

/// <summary>Identifies an external party.</summary>
public readonly record struct ExternalPartyId(uint Value) : IEntityId<ExternalPartyId>
{
    /// <inheritdoc />
    public static string Prefix => "ext";

    /// <inheritdoc />
    public int CompareTo(ExternalPartyId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ExternalPartyId left, ExternalPartyId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ExternalPartyId left, ExternalPartyId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ExternalPartyId left, ExternalPartyId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ExternalPartyId left, ExternalPartyId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>ext-0009</c>.</summary>
    public static ExternalPartyId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ExternalPartyId result)
            ? result
            : throw new FormatException($"Invalid ExternalPartyId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>ext-0009</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ExternalPartyId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new ExternalPartyId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"ext-{Value:D4}");
}

/// <summary>Identifies a dated change to persistent world state.</summary>
public readonly record struct WorldChangeId(uint Value) : IEntityId<WorldChangeId>
{
    /// <inheritdoc />
    public static string Prefix => "chg";

    /// <inheritdoc />
    public int CompareTo(WorldChangeId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(WorldChangeId left, WorldChangeId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(WorldChangeId left, WorldChangeId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(WorldChangeId left, WorldChangeId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(WorldChangeId left, WorldChangeId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>chg-00001234</c>.</summary>
    public static WorldChangeId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out WorldChangeId result)
            ? result
            : throw new FormatException($"Invalid WorldChangeId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>chg-00001234</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out WorldChangeId result)
    {
        if (EntityIdParsing.TryParseUInt32(text, Prefix, out uint value))
        {
            result = new WorldChangeId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"chg-{Value:D8}");
}
