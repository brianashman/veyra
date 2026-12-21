using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.World;

namespace Veyra.Core.Platforms.Windows;

/// <summary>An executable in the software catalog.</summary>
internal sealed record ImageDefinition(
    string Key,
    string Path,
    string FileVersion,
    string Description,
    string Product,
    string Company,
    string OriginalFileName);

/// <summary>The executables of a platform profile.</summary>
internal sealed class ImageCatalog
{
    private readonly Dictionary<string, ImageDefinition> _images = [];

    public ImageCatalog(Veyra.Core.Definitions.PlatformProfile profile)
    {
        foreach (Veyra.Core.Definitions.ImageSpec image in profile.Images)
        {
            _images[image.Key] = new ImageDefinition(image.Key, image.Path, image.FileVersion, image.Description, image.Product, image.Company, image.OriginalFileName);
        }
    }

    public ImageDefinition Get(string key) => _images[key];
}

/// <summary>A running process.</summary>
internal sealed class ProcessRecord
{
    public ProcessRecord(uint id, ImageDefinition image, string guid, string commandLine, string userName, string userSid, ulong logonId, int sessionId)
    {
        Id = id;
        Image = image;
        Guid = guid;
        CommandLine = commandLine;
        UserName = userName;
        UserSid = userSid;
        LogonId = logonId;
        SessionId = sessionId;
    }

    public uint Id { get; }

    public ImageDefinition Image { get; }

    public string Guid { get; }

    public string CommandLine { get; }

    public string UserName { get; }

    public string UserSid { get; }

    public ulong LogonId { get; }

    public int SessionId { get; }
}

/// <summary>An interactive or remote logon session on a host.</summary>
internal sealed class LogonSession
{
    public LogonSession(WorldAccount account, HostId host, ulong logonId, int logonType, int terminalSessionId, string logonGuid, ProcessRecord? shell, string source)
    {
        Account = account;
        Host = host;
        LogonId = logonId;
        LogonType = logonType;
        TerminalSessionId = terminalSessionId;
        LogonGuid = logonGuid;
        Shell = shell;
        Source = source;
    }

    public WorldAccount Account { get; }

    public HostId Host { get; }

    public ulong LogonId { get; }

    public int LogonType { get; }

    public int TerminalSessionId { get; }

    public string LogonGuid { get; }

    public ProcessRecord? Shell { get; set; }

    public List<ProcessRecord> Live { get; } = [];

    public string Source { get; }
}

/// <summary>Mutable per-host state: identifier counters and open sessions.</summary>
internal sealed class HostRuntime
{
    private uint _nextPid;
    private ulong _nextLuid;
    private int _nextSessionId = 1;
    private ulong _processCounter;
    private readonly Dictionary<string, ProcessRecord> _system = [];

    public HostRuntime(WorldHost host, DeterministicRandom random, Veyra.Core.Definitions.PlatformProfile platform)
    {
        Host = host;
        _nextPid = (uint)(random.NextInt32(1200, 4000) & ~3);
        _nextLuid = (ulong)random.NextInt64(0x2f0000, 0x9f0000);
        MachineGuidPrefix = random.NextInt64(0x10000000, 0xFFFFFFFF).ToString("x8", CultureInfo.InvariantCulture);
        LsassProcessId = (uint)(random.NextInt32(platform.LsassProcessIdMin, platform.LsassProcessIdMax) & ~3);
        Sessions = [];
    }

    public WorldHost Host { get; }

    public string MachineGuidPrefix { get; }

    public uint LsassProcessId { get; }

    public Dictionary<ulong, LogonSession> Sessions { get; }

    public uint NextProcessId(DeterministicRandom random)
    {
        _nextPid += (uint)(4 * random.NextInt32(1, 14));
        return _nextPid;
    }

    public ulong NextLogonId(DeterministicRandom random)
    {
        _nextLuid += (ulong)random.NextInt32(0x40, 0x4000);
        return _nextLuid;
    }

    public int NextTerminalSession() => _nextSessionId++;

    public ProcessRecord SystemProcess(ImageCatalog images, string imageKey, SimInstant now, DeterministicRandom random, string userName)
    {
        if (!_system.TryGetValue(imageKey, out ProcessRecord? process))
        {
            process = new ProcessRecord(NextProcessId(random), images.Get(imageKey), NewProcessGuid(now - TimeSpan.FromDays(1)), "C:\\Windows\\system32\\svchost.exe -k NetworkService -p", userName, "S-1-5-20", 0x3e4, 0);
            _system[imageKey] = process;
        }

        return process;
    }

    public string NewProcessGuid(SimInstant now)
    {
        _processCounter++;
        long unix = now.ToUnixTimeSeconds();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{{{MachineGuidPrefix}-{(unix >> 16) & 0xFFFF:x4}-{unix & 0xFFFF:x4}-0000-{_processCounter:x12}}}").ToUpperInvariant();
    }
}

/// <summary>Account lockout state kept by the domain controller.</summary>
internal sealed class AccountState
{
    public int BadPasswordCount { get; set; }

    public SimInstant LastBadPassword { get; set; } = SimInstant.MinValue;

    public SimInstant? LockedUntil { get; set; }
}

/// <summary>Shared Windows runtime: hosts, sessions and directory state.</summary>
internal sealed class WindowsRuntime
{
    public const int LockoutThreshold = 10;

    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan LockoutObservationWindow = TimeSpan.FromMinutes(30);

    private readonly Dictionary<uint, HostRuntime> _hosts = [];
    private readonly Dictionary<string, AccountState> _accounts = new(StringComparer.OrdinalIgnoreCase);

    public WindowsRuntime(WorldModel world, DeterministicRandom random, Veyra.Core.Definitions.PlatformProfile platform)
    {
        World = world;
        Platform = platform;
        Images = new ImageCatalog(platform);
        foreach (WorldHost host in world.Hosts)
        {
            _hosts[host.Id.Value] = new HostRuntime(host, random.Fork("host/" + host.Name), platform);
        }

        foreach (WorldAccount account in world.Accounts)
        {
            _accounts[account.SamAccountName] = new AccountState();
        }
    }

    public WorldModel World { get; }

    public Veyra.Core.Definitions.PlatformProfile Platform { get; }

    public ImageCatalog Images { get; }

    public HostRuntime Host(HostId id) => _hosts[id.Value];

    public AccountState Account(string sam) => _accounts[sam];

    public static string NewGuid(DeterministicRandom random) => "{" + random.NextGuidV4().ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant() + "}";

    public static string Sha256Upper(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static ProcessImageInfo InfoFor(ImageDefinition image, WorldHost host)
        => new(image.FileVersion, image.Description, image.Product, image.Company, image.OriginalFileName, Sha256Upper(image.Path + "|" + image.FileVersion + "|" + host.OsBuild));
}
