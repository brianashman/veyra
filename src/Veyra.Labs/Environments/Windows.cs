using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>
/// The Windows Server catalog. Operations are PowerShell run as administrator; every check is a fixed read-only
/// expression that prints True when the condition holds. Accounts and groups are named by SID where the name
/// depends on the display language.
/// </summary>
public sealed partial class WindowsCatalog : ILabCatalog
{
    public static readonly WindowsCatalog Instance = new();

    public const string InstallService = "win_install_service";
    public const string ServiceState = "win_set_service";
    public const string ConfigAccess = "win_set_config_access";
    public const string Firewall = "win_set_firewall";
    public const string InstallAccount = "win_install_account";
    public const string AccountState = "win_set_account";
    public const string InstallTask = "win_install_report_task";
    public const string TaskState = "win_set_report_task";

    public const string ServiceName = "VeyraInventory";
    public const string ServiceAccount = @"NT SERVICE\VeyraInventory";
    public const string ProgramPath = @"C:\Program Files\VeyraLab\VeyraInventory.exe";
    public const string DataPath = @"C:\ProgramData\VeyraLab";
    public const string ConfigPath = DataPath + @"\inventory.conf";
    public const string User = "jmorgan";
    public const string Group = "Inventory Operators";
    public const string TaskName = "Veyra Daily Report";
    public const string ScriptPath = @"C:\VeyraLab\scripts\report.ps1";
    public const string ReportPath = @"C:\VeyraLab\reports\daily.txt";

    public void ValidateOperation(StepSpec step) => ToScript(step);

    public string ToScript(StepSpec step)
    {
        string Arg(string name, params string[] allowed)
        {
            var value = step.Args.GetValueOrDefault(name, "");
            return allowed.Contains(value) ? value
                : throw new InvalidDataException($"{step.Op} needs {name} to be one of: {string.Join(", ", allowed)}.");
        }
        bool Flag(string name) => Arg(name, "true", "false") == "true";

        return step.Op switch
        {
            InstallService => InstallServiceScript(PortOf(step.Args, step.Op)),
            ServiceState => $"""
                Set-Service {ServiceName} -StartupType {Arg("startup", "Automatic", "Manual", "Disabled")}
                {(Flag("running") ? $"Start-Service {ServiceName}" : $"Stop-Service {ServiceName} -Force")}
                """,
            // Takes the service's own entry away (or gives it back), then restarts so the fault shows in the event log.
            ConfigAccess => $$"""
                icacls '{{ConfigPath}}' {{(Flag("serviceRead") ? $"/grant '{ServiceAccount}:(R)'" : $"/remove:g '{ServiceAccount}'")}} | Out-Null
                Stop-Service {{ServiceName}} -Force
                try { Start-Service {{ServiceName}} } catch { }
                """,
            Firewall => FirewallScript(PortOf(step.Args, step.Op)),
            InstallAccount => InstallAccountScript,
            AccountState => $"""
                {(Flag("enabled") ? $"Enable-LocalUser {User}" : $"Disable-LocalUser {User}")}
                {(Flag("expired") ? $"Set-LocalUser {User} -AccountExpires (Get-Date).AddDays(-2)" : $"Set-LocalUser {User} -AccountNeverExpires")}
                {(Flag("member") ? "" : $"Remove-LocalGroupMember -Group '{Group}' -Member {User}")}
                """,
            InstallTask => InstallTaskScript,
            TaskState => $"""
                {(Flag("scriptMoved") ? $"Set-ScheduledTask -TaskName '{TaskName}' -Action (New-ScheduledTaskAction -Execute powershell.exe -Argument '-NoProfile -File C:\\VeyraLab\\old\\report.ps1') | Out-Null" : "")}
                {(Flag("enabled") ? "" : $"Disable-ScheduledTask -TaskName '{TaskName}' | Out-Null")}
                Remove-Item '{ReportPath}' -ErrorAction SilentlyContinue
                (Get-Date).ToUniversalTime().ToString('o') | Set-Content '{DataPath}\prepared.txt'
                """,
            _ => WindowsParts.Operations.TryGetValue(step.Op, out var script) ? script
                : throw new InvalidDataException($"'{step.Op}' is not an approved operation."),
        };
    }

    public CheckProbe Probe(ConditionSpec check)
    {
        var service = $"Get-CimInstance Win32_Service -Filter \"Name='{ServiceName}'\"";
        var expression = check.Type switch
        {
            "win_service_running" => $"(Get-Service {ServiceName}).Status -eq 'Running'",
            "win_service_automatic" => $"({service}).StartMode -eq 'Auto'",
            "win_service_account" => $"({service}).StartName -eq '{ServiceAccount}'",
            "win_service_program" => $"({service}).PathName.Trim('\"') -eq '{ProgramPath}'",
            "win_http_health" =>
                $"(Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 http://127.0.0.1:{PortOf(check.Args, check.Type)}/health).StatusCode -eq 200",
            // Everyone, Authenticated Users and Users.
            "win_config_private" =>
                $"-not ((Get-Acl '{ConfigPath}').GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | "
                + "Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Value -in 'S-1-1-0', 'S-1-5-11', 'S-1-5-32-545' })",
            "win_port_open" => PortOpen(PortOf(check.Args, check.Type)),
            "win_firewall_on" => "-not (Get-NetFirewallProfile -PolicyStore ActiveStore | Where-Object { \"$($_.Enabled)\" -ne 'True' -or \"$($_.DefaultInboundAction)\" -eq 'Allow' })",
            // A rule someone added that lets in every port from anywhere. Windows' own rules all belong to a group.
            "win_no_open_rule" =>
                "-not (Get-NetFirewallRule -Direction Inbound -Enabled True -Action Allow | Where-Object { -not $_.Group } | Where-Object { "
                + "$p = $_ | Get-NetFirewallPortFilter; $a = $_ | Get-NetFirewallApplicationFilter; "
                + "$p.Protocol -in 'TCP', 'Any' -and \"$($p.LocalPort)\" -eq 'Any' -and $a.Program -eq 'Any' })",
            "win_user_enabled" => $"(Get-LocalUser {User}).Enabled",
            "win_user_not_expired" => $"$e = (Get-LocalUser {User}).AccountExpires; -not $e -or $e -gt (Get-Date)",
            "win_user_in_group" => InGroup($"'{Group}'"),
            "win_user_not_admin" => "-not (" + InGroup("(Get-LocalGroup -SID 'S-1-5-32-544').Name") + ")",
            "win_task_enabled" => $"(Get-ScheduledTask -TaskName '{TaskName}').State -ne 'Disabled'",
            "win_task_daily" =>
                $"[bool]((Get-ScheduledTask -TaskName '{TaskName}').Triggers | Where-Object {{ $_.Enabled -and $_.CimClass.CimClassName -eq 'MSFT_TaskDailyTrigger' }})",
            "win_task_account" => $"(Get-ScheduledTask -TaskName '{TaskName}').Principal.UserId -in 'LOCAL SERVICE', 'NT AUTHORITY\\LOCAL SERVICE', 'S-1-5-19'",
            "win_report_written" => ReportWritten,
            _ => WindowsParts.Checks.TryGetValue(check.Type, out var other) ? other
                : throw new InvalidDataException($"'{check.Type}' is not an approved check."),
        };
        // Anything that fails to run (a missing service, user or file) counts as not passing.
        return new($"$ErrorActionPreference = 'Stop'; try {{ [bool]$({expression}) }} catch {{ $false }}", o => o.Trim() == "True");
    }

    /// <summary>
    /// A report has been written since the problem was set up, and running the task writes it again. A report made by
    /// hand does not show that the task works.
    /// </summary>
    private const string ReportWritten =
        $$"""
        $before = (Get-Item '{{ReportPath}}').LastWriteTimeUtc
        $since = $before -gt {{WindowsParts.Since}}
        if ($since) {
            Start-ScheduledTask -TaskName '{{TaskName}}'
            for ($i = 0; $i -lt 30 -and (Get-Item '{{ReportPath}}').LastWriteTimeUtc -le $before; $i++) { Start-Sleep -Milliseconds 500 }
        }
        $since -and ((Get-Item '{{ReportPath}}').LastWriteTimeUtc -gt $before)
        """;

    private static string InGroup(string group) =>
        $"[bool](([ADSI](\"WinNT://./\" + {group} + \",group\")).psbase.Invoke('Members') | Where-Object {{ $_.GetType().InvokeMember('Name', 'GetProperty', $null, $_, $null) -eq '{User}' }})";

    /// <summary>
    /// Whether another computer could reach the port: an enabled rule for this network's profile allows it, by port
    /// or by program, and none blocks it. Traffic from the server to itself skips the firewall, so only rules can tell.
    /// PowerShell reads -and and -or with equal weight, hence every pair in brackets.
    /// </summary>
    private static string PortOpen(string port) =>
        $$"""
        $profiles = @(Get-NetConnectionProfile | ForEach-Object { "$($_.NetworkCategory)" -replace 'DomainAuthenticated', 'Domain' })
        if (-not $profiles) { $profiles = @('Public') }
        $rules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Direction Inbound -Enabled True | Where-Object {
            $r = $_; "$($r.Profile)" -eq 'Any' -or @($profiles | Where-Object { "$($r.Profile)" -match $_ }).Count })
        $hits = @($rules | Where-Object {
            $p = $_ | Get-NetFirewallPortFilter; $a = $_ | Get-NetFirewallApplicationFilter
            $p.Protocol -in 'TCP', 'Any' -and ((@($p.LocalPort) -contains '{{port}}' -and $a.Program -in 'Any', '{{ProgramPath}}') -or ("$($p.LocalPort)" -eq 'Any' -and $a.Program -eq '{{ProgramPath}}')) })
        @($hits | Where-Object Action -eq 'Allow').Count -gt 0 -and @($hits | Where-Object Action -eq 'Block').Count -eq 0
        """;

    private static string PortOf(Dictionary<string, string> args, string name) =>
        Port().IsMatch(args.GetValueOrDefault("port", "")) ? args["port"] : throw new InvalidDataException($"{name} needs a valid port.");

    private static string InstallServiceScript(string port) =>
        $$"""
        New-Item -ItemType Directory -Force '{{DataPath}}', (Split-Path '{{ProgramPath}}') | Out-Null
        Add-Type -OutputAssembly '{{ProgramPath}}' -OutputType ConsoleApplication -ReferencedAssemblies System.ServiceProcess -TypeDefinition @'
        {{ServiceSource}}
        '@
        Set-Content '{{ConfigPath}}' "# Inventory service settings`r`nPORT={{port}}`r`nAPI_TOKEN=lab-only-not-a-real-secret"
        New-Service -Name {{ServiceName}} -BinaryPathName '"{{ProgramPath}}"' -DisplayName 'Veyra Inventory' -Description 'Practice inventory API' -StartupType Automatic | Out-Null
        sc.exe config {{ServiceName}} obj= '{{ServiceAccount}}' | Out-Null
        if (-not [Diagnostics.EventLog]::SourceExists('{{ServiceName}}')) { New-EventLog -LogName Application -Source {{ServiceName}} }
        icacls '{{ConfigPath}}' /inheritance:r /grant '*S-1-5-18:(F)' '*S-1-5-32-544:(F)' '{{ServiceAccount}}:(R)' | Out-Null
        New-NetFirewallRule -DisplayName 'Veyra Inventory (TCP {{port}})' -Direction Inbound -Action Allow -Protocol TCP -LocalPort {{port}} | Out-Null
        Start-Service {{ServiceName}}
        """;

    private static string FirewallScript(string port) =>
        $"""
        Disable-NetFirewallRule -DisplayName 'Veyra Inventory (TCP {port})'
        New-NetFirewallRule -DisplayName 'Legacy port cleanup' -Direction Inbound -Action Block -Protocol TCP -LocalPort {port} | Out-Null
        """;

    private const string InstallAccountScript =
        $"""
        $password = ConvertTo-SecureString ([guid]::NewGuid().ToString() + 'aA1!') -AsPlainText -Force
        New-LocalUser -Name {User} -FullName 'J. Morgan' -Password $password -PasswordNeverExpires | Out-Null
        New-LocalGroup -Name '{Group}' -Description 'May manage stock on this server' | Out-Null
        Add-LocalGroupMember -Group '{Group}' -Member {User}
        Add-LocalGroupMember -SID 'S-1-5-32-545' -Member {User}
        """;

    private const string InstallTaskScript =
        $$"""
        New-Item -ItemType Directory -Force '{{DataPath}}', 'C:\VeyraLab\scripts', 'C:\VeyraLab\reports' | Out-Null
        Set-Content '{{ScriptPath}}' "Set-Content '{{ReportPath}}' ('Stock report written ' + (Get-Date -Format s))"
        icacls 'C:\VeyraLab' /inheritance:r /grant '*S-1-5-18:(OI)(CI)(F)' '*S-1-5-32-544:(OI)(CI)(F)' '*S-1-5-19:(OI)(CI)(RX)' | Out-Null
        icacls 'C:\VeyraLab\reports' /grant '*S-1-5-19:(OI)(CI)(M)' | Out-Null
        $action = New-ScheduledTaskAction -Execute powershell.exe -Argument '-NoProfile -File {{ScriptPath}}'
        $trigger = New-ScheduledTaskTrigger -Daily -At 2am
        $principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\LOCAL SERVICE' -LogonType ServiceAccount
        Register-ScheduledTask -TaskName '{{TaskName}}' -Action $action -Trigger $trigger -Principal $principal | Out-Null
        (Get-Date).ToUniversalTime().ToString('o') | Set-Content '{{DataPath}}\prepared.txt'
        """;

    /// <summary>A small Windows service, compiled on the lab machine so nothing binary is shipped.</summary>
    private const string ServiceSource =
        $$"""
        using System;
        using System.Collections.Generic;
        using System.Diagnostics;
        using System.IO;
        using System.Net;
        using System.Net.Sockets;
        using System.ServiceProcess;
        using System.Text;
        using System.Threading;

        public class VeyraInventory : ServiceBase
        {
            private TcpListener listener;

            public static void Main() { ServiceBase.Run(new VeyraInventory()); }

            public VeyraInventory() { ServiceName = "{{ServiceName}}"; }

            protected override void OnStart(string[] args)
            {
                try
                {
                    var settings = new Dictionary<string, string>();
                    foreach (var line in File.ReadAllLines(@"{{ConfigPath}}"))
                    {
                        var at = line.IndexOf('=');
                        if (at > 0 && !line.StartsWith("#")) settings[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
                    }
                    listener = new TcpListener(IPAddress.Any, int.Parse(settings["PORT"]));
                    listener.Start();
                    new Thread(Serve) { IsBackground = true }.Start();
                    EventLog.WriteEntry(ServiceName, "Listening on port " + settings["PORT"]);
                }
                catch (Exception error)
                {
                    EventLog.WriteEntry(ServiceName, "Could not start: " + error.Message, EventLogEntryType.Error);
                    ExitCode = 1064;
                    throw;
                }
            }

            protected override void OnStop() { if (listener != null) listener.Stop(); }

            private void Serve()
            {
                var reply = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 3\r\nConnection: close\r\n\r\nok\n");
                while (true)
                {
                    try
                    {
                        using (var client = listener.AcceptTcpClient())
                        {
                            client.ReceiveTimeout = 2000;
                            var stream = client.GetStream();
                            stream.Read(new byte[4096], 0, 4096);
                            stream.Write(reply, 0, reply.Length);
                        }
                    }
                    catch (SocketException) { if (!listener.Server.IsBound) return; }
                    catch (IOException) { }
                    catch (InvalidOperationException) { return; }
                }
            }
        }
        """;

    [GeneratedRegex(@"\A[0-9]{2,5}\z")] private static partial Regex Port();
}
