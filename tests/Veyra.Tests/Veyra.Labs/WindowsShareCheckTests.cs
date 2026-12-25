using System;
using System.Diagnostics;
using System.Text;
using Xunit;
using Veyra.Labs.Environments;

namespace Veyra.Tests.Labs;

/// <summary>Runs the real check script against stand-ins for the share, the folder and the sign-in.</summary>
public sealed class WindowsShareCheckTests
{
    [Theory]
    [InlineData(false, "True")]  // Everyone on the share, only the team on the folder.
    [InlineData(true, "False")]  // Everyone on the share, and Users may change files in the folder.
    public void A_wide_share_counts_only_when_the_folder_lets_people_write(bool wideFolder, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows PowerShell.");
        // The share allows everyone, so whether Sam can save is up to the folder.
        string standIns = $$"""
            $ErrorActionPreference = 'Stop'
            $wideFolder = ${{(wideFolder ? "true" : "false")}}
            function Get-SmbShare { }
            function net { $global:LASTEXITCODE = 0 }
            function Set-Content { if (-not $wideFolder) { throw 'Access is denied.' } }
            function Remove-Item { }
            function Get-Acl {
                $names = if ($wideFolder) { 'SERVER\Project Team', 'BUILTIN\Users' } else { 'SERVER\Project Team' }
                [pscustomobject]@{ Access = @($names | ForEach-Object { [pscustomobject]@{ AccessControlType = 'Allow'; IdentityReference = $_; FileSystemRights = 'Modify, Synchronize' } }) }
            }

            """;

        Assert.Equal(expected, Run(standIns + WindowsShares.Part.Checks["win_share_projects_narrow"]));
    }

    private static string Run(string script)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) },
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output.Trim();
    }
}
