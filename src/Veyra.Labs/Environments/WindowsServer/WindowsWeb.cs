namespace Veyra.Labs.Environments;

/// <summary>An intranet site on IIS: an application pool that cannot start, and a certificate that has run out.</summary>
internal static class WindowsWeb
{
    private const string Host = "intranet.veyra.internal";
    private const string Site = @"C:\VeyraLab\intranet";

    // Installing the role takes a minute or two, so it is a step of its own.
    private static readonly string Install = $$"""
        Install-WindowsFeature Web-Server, Web-Scripting-Tools | Out-Null
        Import-Module WebAdministration
        New-Item -ItemType Directory -Force '{{Site}}' | Out-Null
        Set-Content '{{Site}}\index.html' '<h1>Veyra intranet</h1>'
        icacls '{{Site}}' /inheritance:r /grant '*S-1-5-18:(OI)(CI)(F)' '*S-1-5-32-544:(OI)(CI)(F)' '*S-1-5-17:(OI)(CI)(RX)' 'IIS_IUSRS:(OI)(CI)(RX)' | Out-Null
        Remove-Website 'Default Web Site'
        New-WebAppPool Intranet | Out-Null
        New-Website -Name Intranet -PhysicalPath '{{Site}}' -ApplicationPool Intranet -Port 80 | Out-Null
        """;

    private static readonly string Page = "$r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 8 http://127.0.0.1/; $r.StatusCode -eq 200 -and $r.Content -match 'Veyra intranet'";

    public static readonly WindowsPart Part = new(
        new()
        {
            ["win_web_install"] = Install,
            // The pool is set to sign in as an account with a password that is no longer right.
            ["win_web_pool_password"] = $$"""
                Import-Module WebAdministration
                {{WindowsParts.NewUser("svc_web")}}
                Set-ItemProperty IIS:\AppPools\Intranet -Name processModel -Value @{ identityType = 'SpecificUser'; userName = "$env:COMPUTERNAME\svc_web"; password = 'the-old-password' }
                Restart-WebAppPool Intranet -ErrorAction SilentlyContinue
                try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 8 http://127.0.0.1/ | Out-Null } catch { }
                """,
            ["win_web_expired_certificate"] = $$"""
                Import-Module WebAdministration
                $old = New-SelfSignedCertificate -DnsName '{{Host}}' -CertStoreLocation Cert:\LocalMachine\My -NotBefore (Get-Date).AddDays(-400) -NotAfter (Get-Date).AddDays(-3) -FriendlyName 'Intranet (last year)'
                New-SelfSignedCertificate -DnsName '{{Host}}' -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddYears(1) -FriendlyName 'Intranet (renewed)' | Out-Null
                New-SelfSignedCertificate -DnsName 'test.veyra.internal' -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddYears(2) -FriendlyName 'Test server' | Out-Null
                New-WebBinding -Name Intranet -Protocol https -Port 443
                (Get-WebBinding -Name Intranet -Protocol https).AddSslCertificate($old.Thumbprint, 'My')
                """,
        },
        new()
        {
            ["win_web_page"] = Page,
            ["win_web_pool_limited"] = """
                Import-Module WebAdministration
                $m = Get-ItemProperty IIS:\AppPools\Intranet -Name processModel
                $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { ($_.Name -split '\\')[-1] })
                "$($m.identityType)" -in 'ApplicationPoolIdentity', 'NetworkService', 'LocalService' -or ("$($m.identityType)" -eq 'SpecificUser' -and ($m.userName -split '\\')[-1] -notin $admins)
                """,
            ["win_web_folder_guarded"] = $$"""
                -not ((Get-Acl '{{Site}}').Access | Where-Object { $_.AccessControlType -eq 'Allow' -and "$($_.IdentityReference)" -match 'Everyone|BUILTIN\\Users|Authenticated Users|IIS' -and "$($_.FileSystemRights)" -match 'Modify|FullControl|Write' })
                """,
            // A real TLS handshake: what a browser asking for the intranet's name would be shown.
            ["win_web_certificate"] = $$"""
                $tcp = New-Object Net.Sockets.TcpClient('127.0.0.1', 443)
                try {
                    $tls = New-Object Net.Security.SslStream($tcp.GetStream(), $false, ([Net.Security.RemoteCertificateValidationCallback]{ $true }))
                    $tls.AuthenticateAsClient('{{Host}}')
                    $c = New-Object Security.Cryptography.X509Certificates.X509Certificate2($tls.RemoteCertificate)
                    $c.NotAfter -gt (Get-Date).AddDays(30) -and $c.NotBefore -le (Get-Date) -and $c.GetNameInfo('DnsName', $false) -eq '{{Host}}'
                } finally { $tcp.Close() }
                """,
        });
}
