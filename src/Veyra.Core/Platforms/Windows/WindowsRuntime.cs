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

/// <summary>Built-in images used by Phase 1 behaviors. Names, paths and version resources are platform-intrinsic facts.</summary>
internal static class ImageCatalog
{
    private const string Microsoft = "Microsoft Corporation";
    private const string Os = "Microsoft\u00AE Windows\u00AE Operating System";

    private static readonly Dictionary<string, ImageDefinition> _images = Build();

    public static ImageDefinition Get(string key) => _images[key];

    private static Dictionary<string, ImageDefinition> Build()
    {
        Dictionary<string, ImageDefinition> map = [];
        void Add(string key, string path, string description, string product, string company, string version, string original)
            => map[key] = new ImageDefinition(key, path, version, description, product, company, original);

        Add("winlogon", "C:\\Windows\\System32\\winlogon.exe", "Windows Logon Application", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "WINLOGON.EXE");
        Add("userinit", "C:\\Windows\\System32\\userinit.exe", "Userinit Logon Application", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "USERINIT.EXE");
        Add("explorer", "C:\\Windows\\explorer.exe", "Windows Explorer", Os, Microsoft, "10.0.22621.3880 (WinBuild.160101.0800)", "EXPLORER.EXE");
        Add("svchost", "C:\\Windows\\System32\\svchost.exe", "Host Process for Windows Services", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "svchost.exe");
        Add("cmd", "C:\\Windows\\System32\\cmd.exe", "Windows Command Processor", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "Cmd.Exe");
        Add("whoami", "C:\\Windows\\System32\\whoami.exe", "whoami - displays logged on user information", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "whoami.exe");
        Add("ipconfig", "C:\\Windows\\System32\\ipconfig.exe", "IP Configuration Utility", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "ipconfig.exe");
        Add("hostname", "C:\\Windows\\System32\\HOSTNAME.EXE", "Hostname APP", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "hostname.exe");
        Add("nltest", "C:\\Windows\\System32\\nltest.exe", "Logon Server Test Application", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "nltestrk.exe");
        Add("net", "C:\\Windows\\System32\\net.exe", "Net Command", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "net.exe");
        Add("net1", "C:\\Windows\\System32\\net1.exe", "Net Command", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "net1.exe");
        Add("nslookup", "C:\\Windows\\System32\\nslookup.exe", "nslookup", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "nslookup.exe");
        Add("systeminfo", "C:\\Windows\\System32\\systeminfo.exe", "System Information", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "sysinfo.exe");
        Add("ping", "C:\\Windows\\System32\\PING.EXE", "TCP/IP Ping Command", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "ping.exe");
        Add("taskmgr", "C:\\Windows\\System32\\Taskmgr.exe", "Task Manager", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "Taskmgr.exe");
        Add("mmc", "C:\\Windows\\System32\\mmc.exe", "Microsoft Management Console", Os, Microsoft, "10.0.22621.1 (WinBuild.160101.0800)", "MMC.EXE");
        Add("chrome", "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", "Google Chrome", "Google Chrome", "Google LLC", "124.0.6367.119", "chrome.exe");
        Add("outlook", "C:\\Program Files\\Microsoft Office\\root\\Office16\\OUTLOOK.EXE", "Microsoft Outlook", "Microsoft Office", Microsoft, "16.0.17328.20162", "Outlook.exe");
        Add("excel", "C:\\Program Files\\Microsoft Office\\root\\Office16\\EXCEL.EXE", "Microsoft Excel", "Microsoft Office", Microsoft, "16.0.17328.20162", "Excel.exe");
        Add("winword", "C:\\Program Files\\Microsoft Office\\root\\Office16\\WINWORD.EXE", "Microsoft Word", "Microsoft Office", Microsoft, "16.0.17328.20162", "WinWord.exe");
        return map;
    }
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

    public HostRuntime(WorldHost host, DeterministicRandom random)
    {
        Host = host;
        _nextPid = (uint)(random.NextInt32(1200, 4000) & ~3);
        _nextLuid = (ulong)random.NextInt64(0x2f0000, 0x9f0000);
        MachineGuidPrefix = random.NextInt64(0x10000000, 0xFFFFFFFF).ToString("x8", CultureInfo.InvariantCulture);
        LsassProcessId = (uint)(random.NextInt32(600, 1100) & ~3);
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

    public ProcessRecord SystemProcess(string imageKey, SimInstant now, DeterministicRandom random, string userName)
    {
        if (!_system.TryGetValue(imageKey, out ProcessRecord? process))
        {
            process = new ProcessRecord(NextProcessId(random), ImageCatalog.Get(imageKey), NewProcessGuid(now - TimeSpan.FromDays(1)), "C:\\Windows\\system32\\svchost.exe -k NetworkService -p", userName, "S-1-5-20", 0x3e4, 0);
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

    public WindowsRuntime(WorldModel world, DeterministicRandom random)
    {
        World = world;
        foreach (WorldHost host in world.Hosts)
        {
            _hosts[host.Id.Value] = new HostRuntime(host, random.Fork("host/" + host.Name));
        }

        foreach (WorldAccount account in world.Accounts)
        {
            _accounts[account.SamAccountName] = new AccountState();
        }
    }

    public WorldModel World { get; }

    public HostRuntime Host(HostId id) => _hosts[id.Value];

    public AccountState Account(string sam) => _accounts[sam];

    public static string NewGuid(DeterministicRandom random) => "{" + random.NextGuidV4().ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant() + "}";

    public static string Sha256Upper(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static ProcessImageInfo InfoFor(ImageDefinition image, WorldHost host)
        => new(image.FileVersion, image.Description, image.Product, image.Company, image.OriginalFileName, Sha256Upper(image.Path + "|" + image.FileVersion + "|" + host.OsBuild));
}
