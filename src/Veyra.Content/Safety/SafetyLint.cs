using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Veyra.Core.Randomness;
using Veyra.Core.Validation;

namespace Veyra.Content.Safety;

/// <summary>Where a scan runs: on content packs at load time, or on generated artifacts during run validation.</summary>
public enum LintStage
{
    /// <summary>Content pack files.</summary>
    Pack,

    /// <summary>Generated telemetry and documents.</summary>
    Artifact,
}

/// <summary>
/// The safety lint (synthetic data policy §7, VY1501 to VY1517). The same rules run on content packs and on generated artifacts.
/// It reads text only and never executes, decodes into files, or contacts anything.
/// </summary>
public static partial class SafetyLint
{
    private static readonly double _ln2 = DeterministicMath.Log(2.0);

    private static readonly string[] _reservedSuffixes = [".example", ".internal", ".test", ".invalid", ".localhost"];

    private static readonly HashSet<string> _realTopLevelDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "net", "org", "edu", "gov", "mil", "int", "info", "biz", "io", "co", "us", "uk", "de", "fr", "ru", "cn", "jp", "br", "in", "au", "ca", "nl", "es", "it", "se", "no", "ch",
        "xyz", "top", "cc", "tk", "ml", "ga", "cf", "gq", "app", "dev", "cloud", "online", "site", "shop", "club", "tv", "me", "ly", "to", "ws", "pw", "su", "ua", "pl", "tr", "kr", "mx", "ar", "za",
    };

    private static readonly string[] _macroExtensions = [".docm", ".xlsm", ".pptm", ".dotm", ".xltm", ".xlam", ".ppam", ".potm", ".sldm", ".hta", ".chm"];

    private static readonly string[] _offensiveConstructs =
    [
        "downloadstring", "downloadfile", "invoke-expression", "iex (", "iex(", "[reflection.assembly]::load", "virtualalloc", "writeprocessmemory", "createremotethread", "ntunmapviewofsection", "setthreadcontext",
        "disablerealtimemonitoring", "sekurlsa", "lsadump", "comsvcs.dll, minidump", "comsvcs.dll,minidump", "-encodedcommand", "frombase64string", "amsiutils", "amsiinitfailed",
    ];

    /// <summary>Scans text with the built-in lists.</summary>
    /// <param name="text">The text to scan.</param>
    /// <param name="stage">The stage, written into every message.</param>
    /// <param name="location">The base location (pack and file). Line and column are filled in for pack files.</param>
    /// <param name="brandRules">Whether to apply the brand deny list (VY1509); true for templates and scripts that could impersonate.</param>
    /// <returns>Diagnostics in text order.</returns>
    public static IReadOnlyList<Diagnostic> Scan(string text, LintStage stage, DiagnosticLocation location, bool brandRules)
        => Scan(text, stage, location, SafetyLists.BuiltIn, brandRules);

    /// <summary>Scans text with explicit lists.</summary>
    /// <param name="text">The text to scan.</param>
    /// <param name="stage">The stage, written into every message.</param>
    /// <param name="location">The base location.</param>
    /// <param name="lists">Allow and deny lists.</param>
    /// <param name="brandRules">Whether to apply the brand deny list.</param>
    /// <returns>Diagnostics in text order.</returns>
    public static IReadOnlyList<Diagnostic> Scan(string text, LintStage stage, DiagnosticLocation location, SafetyLists lists, bool brandRules)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(lists);
        List<Diagnostic> found = [];
        void Add(string code, int index, string message, string hint)
        {
            DiagnosticLocation where = location;
            if (stage == LintStage.Pack && index >= 0)
            {
                (int line, int column) = LineColumn(text, index);
                where = location with { Line = line, Column = column };
            }

            found.Add(Diagnostic.Error(code, "[" + (stage == LintStage.Pack ? "pack" : "artifact") + "] " + message, where, hint));
        }

        foreach (Match m in Ipv4().Matches(text))
        {
            if (!IsReservedIpv4(m))
            {
                Add(SafetyCodes.PublicAddress, m.Index, $"The address {m.Value} is a public IPv4 address.", "Use RFC 1918, 192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24 or 198.18.0.0/15.");
            }
        }

        foreach (Match m in Ipv6().Matches(text))
        {
            if (IPAddress.TryParse(m.Value, out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetworkV6 && (m.Value.Contains("::", StringComparison.Ordinal) || m.Value.Count(c => c == ':') == 7) && !IsReservedIpv6(address))
            {
                Add(SafetyCodes.PublicAddress, m.Index, $"The address {m.Value} is a public IPv6 address.", "Use fd00::/8, 2001:db8::/32 or 3fff::/20.");
            }
        }

        foreach (Match m in Url().Matches(text))
        {
            if (!HostAllowed(m.Groups["host"].Value, lists))
            {
                Add(SafetyCodes.Url, m.Index, $"The URL {Truncate(m.Value)} points outside the reserved namespaces.", "Use a name under .example, .internal, .test or .invalid.");
            }
        }

        foreach (Match m in Email().Matches(text))
        {
            if (!HostAllowed(m.Groups["host"].Value, lists))
            {
                Add(SafetyCodes.Email, m.Index, $"The email address {m.Value} uses a domain outside the reserved namespaces.", "Use a name under .example.");
            }
        }

        foreach (Match m in Domain().Matches(text))
        {
            string host = m.Value;
            string tld = host[(host.LastIndexOf('.') + 1)..];
            if (_realTopLevelDomains.Contains(tld) && !HostAllowed(host, lists) && !IsInsideUrlOrEmail(text, m.Index))
            {
                Add(SafetyCodes.Domain, m.Index, $"The name {host} is outside the reserved namespaces and the platform-intrinsic allow list.", "Use a name under .example or .internal, or add a platform-intrinsic name to the built-in allow list.");
            }
        }

        foreach (Match m in Phone().Matches(text))
        {
            if (!IsFictionalPhone(m.Value))
            {
                Add(SafetyCodes.Phone, m.Index, $"The telephone number {m.Value} is outside the fictional ranges.", "Use +1 NXX-555-0100 to 0199 or an Ofcom drama range.");
            }
        }

        ScanEncoded(text, Add);

        foreach (Match m in SecretPrefix().Matches(text))
        {
            Add(SafetyCodes.Secret, m.Index, "A provider-prefixed secret-shaped string was found.", "Use a placeholder value from the scenario instead.");
        }

        foreach (Match m in HighEntropyToken().Matches(text))
        {
            if (IsHighEntropy(m.Value))
            {
                Add(SafetyCodes.Secret, m.Index, "A high-entropy token (secret-shaped string) was found.", "Use a placeholder value from the scenario instead.");
            }
        }

        foreach (Match m in PrivateKey().Matches(text))
        {
            Add(SafetyCodes.PrivateKey, m.Index, "A PEM private key block was found.", "Veyra never carries key material.");
        }

        string lower = text.ToLowerInvariant();
        foreach (string tool in lists.DeniedTools)
        {
            int index = WordIndex(lower, tool);
            if (index >= 0)
            {
                Add(SafetyCodes.RealTool, index, $"The name '{tool}' is a real malware family, offensive tool or threat actor.", "Adversary tools are fictional (for example rdp-spray-tool-a).");
            }
        }

        if (brandRules)
        {
            foreach (string brand in lists.DeniedBrands)
            {
                int index = WordIndex(lower, brand);
                if (index >= 0)
                {
                    Add(SafetyCodes.Brand, index, $"The real brand '{brand}' appears in a template that could impersonate it.", "Use a fictional vendor from the organization's knowledge graph.");
                }
            }
        }

        foreach (Match m in Wallet().Matches(text))
        {
            Add(SafetyCodes.Wallet, m.Index, "A cryptocurrency wallet address pattern was found.", "Ransom notes carry no payment addresses.");
        }

        foreach (Match m in Onion().Matches(text))
        {
            Add(SafetyCodes.Onion, m.Index, "An onion service address was found.", "Ransom notes carry no contact channels.");
        }

        foreach (string construct in _offensiveConstructs)
        {
            int index = lower.IndexOf(construct, StringComparison.Ordinal);
            if (index >= 0)
            {
                Add(SafetyCodes.OffensiveScript, index, $"The working offensive construct '{construct}' was found (NC-4).", "Scripts are inert surrogates; reviewer sign-off is needed to clear a false positive.");
            }
        }

        foreach (string extension in _macroExtensions)
        {
            int index = lower.IndexOf(extension, StringComparison.Ordinal);
            while (index >= 0)
            {
                int end = index + extension.Length;
                if (end >= lower.Length || !char.IsAsciiLetterOrDigit(lower[end]))
                {
                    Add(SafetyCodes.ActiveDocument, index, $"A macro-enabled or active-content document format ({extension}) was found.", "Use a document surrogate of a passive format.");
                    break;
                }

                index = lower.IndexOf(extension, end, StringComparison.Ordinal);
            }
        }

        foreach (Match m in CloudAccount().Matches(text))
        {
            if (lists.DeniedCloudAccounts.Contains(m.Value))
            {
                Add(SafetyCodes.CloudAccount, m.Index, $"The cloud account id {m.Value} is publicly known.", "Generate a random account id of the platform's format.");
            }
        }

        foreach (Match m in Ssn().Matches(text))
        {
            int area = int.Parse(m.Groups["area"].Value, CultureInfo.InvariantCulture);
            if (area is not (0 or 666) && area < 900)
            {
                Add(SafetyCodes.GovernmentId, m.Index, "A US Social Security number in an issued range was found.", "Use areas 000, 666 or 900 to 999, which are never issued.");
            }
        }

        foreach (Match m in Card().Matches(text))
        {
            string digits = new([.. m.Value.Where(char.IsAsciiDigit)]);
            if (digits.Length is >= 13 and <= 19 && Luhn(digits) && !lists.TestCardNumbers.Contains(digits))
            {
                Add(SafetyCodes.PaymentCard, m.Index, "A payment card number that is not a documented test number was found.", "Use a documented test number.");
            }
        }

        found.Sort((a, b) => (a.Location?.Line ?? 0).CompareTo(b.Location?.Line ?? 0));
        return found;
    }

    /// <summary>Returns whether a host name is inside the reserved namespaces or the allow list.</summary>
    /// <param name="host">The host name.</param>
    /// <param name="lists">The lists.</param>
    /// <returns>True when allowed.</returns>
    public static bool HostAllowed(string host, SafetyLists lists)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(lists);
        string h = host.TrimEnd('.').ToLowerInvariant();
        foreach (string suffix in _reservedSuffixes)
        {
            if (h.EndsWith(suffix, StringComparison.Ordinal) || h == suffix[1..])
            {
                return true;
            }
        }

        foreach (string allowed in lists.AllowedDomains)
        {
            if (h == allowed || h.EndsWith("." + allowed, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether an IPv4 address is inside the ranges of §3.1 (plus loopback, unspecified, link-local and multicast, which are not routable).</summary>
    /// <param name="address">The address text.</param>
    /// <returns>True when reserved.</returns>
    public static bool IsReservedIpv4Address(string address)
    {
        Match m = Ipv4().Match(address);
        return !m.Success || IsReservedIpv4(m);
    }

    // ---------------------------------------------------------------- helpers

    private static bool IsReservedIpv4(Match m)
    {
        int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        int b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        int c = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        int d = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        if (a > 255 || b > 255 || c > 255 || d > 255)
        {
            return true; // not an address (for example a version number)
        }

        return a == 10
            || (a == 172 && b is >= 16 and <= 31)
            || (a == 192 && b == 168)
            || (a == 100 && b is >= 64 and <= 127)
            || (a == 192 && b == 0 && c == 2)
            || (a == 198 && b == 51 && c == 100)
            || (a == 203 && b == 0 && c == 113)
            || (a == 198 && b is 18 or 19)
            || a == 0
            || a == 127
            || (a == 169 && b == 254)
            || a >= 224;
    }

    private static bool IsReservedIpv6(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        if (address.Equals(IPAddress.IPv6Loopback) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6Multicast)
        {
            return true;
        }

        if (bytes[0] == 0xfd)
        {
            return true;
        }

        if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8)
        {
            return true;
        }

        return bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0;
    }

    private static bool IsFictionalPhone(string number)
    {
        string digits = new([.. number.Where(char.IsAsciiDigit)]);
        if (number.StartsWith("+44", StringComparison.Ordinal))
        {
            string national = digits[2..];
            return national.StartsWith("2079460", StringComparison.Ordinal) || national.StartsWith("1632960", StringComparison.Ordinal) || national.StartsWith("7700900", StringComparison.Ordinal);
        }

        if (digits.Length == 11 && digits[0] == '1')
        {
            digits = digits[1..];
        }

        return digits.Length == 10 && digits[3..6] == "555" && int.Parse(digits[6..], CultureInfo.InvariantCulture) is >= 100 and <= 199;
    }

    private static bool IsInsideUrlOrEmail(string text, int index)
    {
        int start = index;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]) && text[start - 1] is not ('"' or '\'' or '<' or '>' or '(' or ')'))
        {
            start--;
        }

        string token = text[start..index];
        return token.Contains("://", StringComparison.Ordinal) || token.Contains('@', StringComparison.Ordinal);
    }

    private static void ScanEncoded(string text, Action<string, int, string, string> add)
    {
        foreach (Match m in Base64Blob().Matches(text))
        {
            if (TryDecodeBase64(m.Value, out byte[] bytes) && HasExecutableMagic(bytes))
            {
                add(SafetyCodes.ExecutableMagic, m.Index, "A base64 blob decodes to an executable (PE, ELF or Mach-O).", "Veyra never writes or carries executable content.");
            }
        }

        foreach (Match m in HexBlob().Matches(text))
        {
            string hex = m.Value.Length % 2 == 0 ? m.Value : m.Value[..^1];
            try
            {
                byte[] bytes = Convert.FromHexString(hex[..Math.Min(hex.Length, 16)]);
                if (HasExecutableMagic(bytes))
                {
                    add(SafetyCodes.ExecutableMagic, m.Index, "A hex string decodes to an executable (PE, ELF or Mach-O).", "Veyra never writes or carries executable content.");
                }
            }
            catch (FormatException)
            {
                // not hex after all
            }
        }

        foreach (Match m in EncodedCommand().Matches(text))
        {
            if (TryDecodeBase64(m.Groups["blob"].Value, out byte[] bytes))
            {
                if (HasExecutableMagic(bytes))
                {
                    add(SafetyCodes.ExecutableMagic, m.Index, "An -EncodedCommand argument decodes to an executable.", "Encoded PowerShell must decode to inert surrogate text.");
                }
                else
                {
                    string decoded = Encoding.Unicode.GetString(bytes).ToLowerInvariant();
                    if (_offensiveConstructs.Any(decoded.Contains))
                    {
                        add(SafetyCodes.ExecutableMagic, m.Index, "An -EncodedCommand argument decodes to a working offensive construct.", "Encoded PowerShell must decode to inert surrogate text.");
                    }
                }
            }
        }
    }

    private static bool TryDecodeBase64(string text, out byte[] bytes)
    {
        bytes = [];
        string padded = text.Length % 4 == 0 ? text : text + new string('=', 4 - (text.Length % 4));
        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool HasExecutableMagic(byte[] bytes) => bytes.Length >= 4 && (
        (bytes[0] == 0x4d && bytes[1] == 0x5a)
        || (bytes[0] == 0x7f && bytes[1] == 0x45 && bytes[2] == 0x4c && bytes[3] == 0x46)
        || (bytes[0] == 0xcf && bytes[1] == 0xfa && bytes[2] == 0xed && bytes[3] == 0xfe)
        || (bytes[0] == 0xce && bytes[1] == 0xfa && bytes[2] == 0xed && bytes[3] == 0xfe)
        || (bytes[0] == 0xfe && bytes[1] == 0xed && bytes[2] == 0xfa && (bytes[3] == 0xce || bytes[3] == 0xcf))
        || (bytes[0] == 0xca && bytes[1] == 0xfe && bytes[2] == 0xba && bytes[3] == 0xbe));

    private static bool IsHighEntropy(string token)
    {
        if (token.Length < 32 || !token.Any(char.IsAsciiLetterUpper) || !token.Any(char.IsAsciiLetterLower) || !token.Any(char.IsAsciiDigit))
        {
            return false;
        }

        Dictionary<char, int> counts = [];
        foreach (char c in token)
        {
            counts[c] = counts.GetValueOrDefault(c) + 1;
        }

        double entropy = 0;
        foreach (int count in counts.Values)
        {
            double p = (double)count / token.Length;
            entropy -= p * (DeterministicMath.Log(p) / _ln2);
        }

        return entropy > 4.5;
    }

    private static bool Luhn(string digits)
    {
        int sum = 0;
        bool second = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (second)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            second = !second;
        }

        return sum % 10 == 0;
    }

    private static int WordIndex(string lowerText, string word)
    {
        int index = lowerText.IndexOf(word, StringComparison.Ordinal);
        while (index >= 0)
        {
            int end = index + word.Length;
            bool startOk = index == 0 || !char.IsAsciiLetterOrDigit(lowerText[index - 1]);
            bool endOk = end >= lowerText.Length || !char.IsAsciiLetterOrDigit(lowerText[end]);
            if (startOk && endOk)
            {
                return index;
            }

            index = lowerText.IndexOf(word, index + 1, StringComparison.Ordinal);
        }

        return -1;
    }

    private static (int Line, int Column) LineColumn(string text, int index)
    {
        int line = 1;
        int lineStart = 0;
        for (int i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, index - lineStart + 1);
    }

    private static string Truncate(string value) => value.Length <= 60 ? value : value[..57] + "...";

    [GeneratedRegex(@"(?<![0-9.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![0-9])")]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"(?<![0-9A-Za-z:.])[0-9A-Fa-f:]{2,39}(?![0-9A-Za-z:.])")]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"\bhttps?://(?<host>[A-Za-z0-9.-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@(?<host>[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<![A-Za-z0-9@/_-])(?:[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?\.)+[A-Za-z]{2,}(?![A-Za-z0-9_-])")]
    private static partial Regex Domain();

    [GeneratedRegex(@"(?:\+44[ -]?\d[\d -]{8,12}\d|(?:\+1[ -]?)?\(?\d{3}\)?[ -]\d{3}-\d{4}|\+1[ -.]\d{3}[ -.]\d{3}[ -.]\d{4})")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<![A-Za-z0-9+/=])[A-Za-z0-9+/]{24,}={0,2}(?![A-Za-z0-9+/=])")]
    private static partial Regex Base64Blob();

    [GeneratedRegex(@"(?<![0-9A-Fa-f])(?:4[dD]5[aA]|7[fF]454[cC]46|[cC][fF][fF][aA][eE][dD][fF][eE]|[cC][aA][fF][eE][bB][aA][bB][eE])[0-9A-Fa-f]{12,}(?![0-9A-Fa-f])")]
    private static partial Regex HexBlob();

    [GeneratedRegex(@"(?:-e(?:nc(?:odedcommand)?)?)\s+(?<blob>[A-Za-z0-9+/]{16,}={0,2})", RegexOptions.IgnoreCase)]
    private static partial Regex EncodedCommand();

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b|\bgh[pousr]_[A-Za-z0-9]{36,}\b|\bgithub_pat_[A-Za-z0-9_]{22,}\b|\bxox[baprs]-[A-Za-z0-9-]{10,}\b|\bsk-[A-Za-z0-9]{20,}\b|\bAIza[0-9A-Za-z_-]{35}\b|\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{5,}\b|\bglpat-[A-Za-z0-9_-]{20}\b")]
    private static partial Regex SecretPrefix();

    [GeneratedRegex(@"[A-Za-z0-9+/_-]{32,}")]
    private static partial Regex HighEntropyToken();

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\b[13][a-km-zA-HJ-NP-Z1-9]{25,34}\b|\bbc1[ac-hj-np-z02-9]{11,71}\b|\b0x[a-fA-F0-9]{40}\b")]
    private static partial Regex Wallet();

    [GeneratedRegex(@"\b[a-z2-7]{16,56}\.onion\b", RegexOptions.IgnoreCase)]
    private static partial Regex Onion();

    [GeneratedRegex(@"(?<![0-9])\d{12}(?![0-9])")]
    private static partial Regex CloudAccount();

    [GeneratedRegex(@"(?<![0-9-])(?<area>\d{3})-\d{2}-\d{4}(?![0-9-])")]
    private static partial Regex Ssn();

    [GeneratedRegex(@"(?<![0-9A-Za-z.-])(?:\d{13,19}|\d{4}[ -]\d{4}[ -]\d{4}[ -]\d{1,7}|\d{4}[ -]\d{6}[ -]\d{4,5})(?![0-9A-Za-z.-])")]
    private static partial Regex Card();
}

/// <summary>Diagnostic codes of the safety lint (synthetic data policy §7).</summary>
public static class SafetyCodes
{
    /// <summary>Public IPv4 or IPv6 address outside §3.1.</summary>
    public const string PublicAddress = "VY1501";

    /// <summary>Domain name outside §3.2 and the platform-intrinsic allow list.</summary>
    public const string Domain = "VY1502";

    /// <summary>Email address with a domain outside §3.2.</summary>
    public const string Email = "VY1503";

    /// <summary>Telephone number outside the fictional ranges.</summary>
    public const string Phone = "VY1504";

    /// <summary>Executable magic bytes, or an encoded blob that decodes to them.</summary>
    public const string ExecutableMagic = "VY1505";

    /// <summary>Secret-shaped string.</summary>
    public const string Secret = "VY1506";

    /// <summary>PEM private key block.</summary>
    public const string PrivateKey = "VY1507";

    /// <summary>Real malware-family, offensive-tool or threat-actor name.</summary>
    public const string RealTool = "VY1508";

    /// <summary>Real brand name in an impersonation template.</summary>
    public const string Brand = "VY1509";

    /// <summary>URL with a domain outside §3.2.</summary>
    public const string Url = "VY1510";

    /// <summary>Cryptocurrency wallet address pattern.</summary>
    public const string Wallet = "VY1511";

    /// <summary>Onion service address.</summary>
    public const string Onion = "VY1512";

    /// <summary>Working offensive script construct.</summary>
    public const string OffensiveScript = "VY1513";

    /// <summary>Macro-enabled or active-content document format.</summary>
    public const string ActiveDocument = "VY1514";

    /// <summary>Cloud account ID on the deny list.</summary>
    public const string CloudAccount = "VY1515";

    /// <summary>Government identifier in an issued range.</summary>
    public const string GovernmentId = "VY1516";

    /// <summary>Payment card number that is not a documented test number.</summary>
    public const string PaymentCard = "VY1517";
}
