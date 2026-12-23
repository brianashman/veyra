using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Labs.Environments;

/// <summary>
/// Rocky Linux and the rest of the Red Hat family: SELinux, firewalld, dnf and XFS on LVM. These need a whole VM,
/// because a container has no SELinux policy, firewall or disks of its own. Every check prints "ok" when what it
/// asks about holds, and looks at the outcome, so any sound way of getting there passes.
/// </summary>
public sealed partial class RockyCatalog : ILabCatalog
{
    public static readonly RockyCatalog Instance = new();

    public const string PageMoved = "rocky_page_moved_from_home";
    public const string SiteOutside = "rocky_site_outside_var_www";
    public const string WebPort = "rocky_web_on_new_port";
    public const string Proxy = "rocky_proxy_to_inventory";
    public const string Upload = "rocky_upload_form";
    public const string WrongZone = "rocky_port_in_wrong_zone";
    public const string BrokenRepo = "rocky_break_internal_repo";
    public const string ReportsVolume = "rocky_reports_volume";

    public const string RepoPath = "/var/lib/veyralab/repo";
    public const string RepoId = "veyra-internal";
    public const string RepoPackage = "tree";
    public const string SitePath = "/srv/veyra-site";
    public const string UploadPath = "/var/www/uploads";
    public const string VolumePath = "/srv/reports";
    public const string VolumeGroup = "veyradata";
    public const string Volume = "reports";
    public const string DiskImage = "/var/lib/veyralab/disk.img";
    public const string DiskUnit = "veyralab-disk.service";
    public const string Marker = "veyra-ok";

    // The same bytes every time, so a check can tell the reports are still the ones that were there.
    private const string ReportsData = "quarterly reports\n";

    public void ValidateOperation(StepSpec step) => ToScript(step);

    public string ToScript(StepSpec step)
    {
        string Port() => PortOf(step.Args, step.Op);
        return step.Op switch
        {
            // Moving, unlike copying, keeps the label the file had where it was made.
            PageMoved => Script(
                Web,
                $"echo '<p>{Marker} status page</p>' > /root/status.html",
                "mv /root/status.html /var/www/html/status.html",
                "chmod 644 /var/www/html/status.html"),
            SiteOutside => Script(
                Web,
                $"mkdir -p {SitePath}",
                $"echo '<p>{Marker} team site</p>' > {SitePath}/index.html",
                Put("/etc/httpd/conf.d/veyra-site.conf", $"""
                    Alias /site {SitePath}
                    <Directory "{SitePath}">
                        Require all granted
                    </Directory>
                    """),
                "systemctl restart httpd"),
            WebPort => Script(
                Web,
                $"echo '<p>{Marker} status page</p>' > /var/www/html/status.html",
                $"sed -i 's/^Listen .*/Listen {Port()}/' /etc/httpd/conf/httpd.conf",
                OpenPort(Port()),
                "systemctl restart httpd || true"),
            Proxy => Script(
                Web,
                OperationCatalog.ToScript(new() { Op = OperationCatalog.InstallService, Args = new() { ["port"] = Port() } }),
                Put("/etc/httpd/conf.d/veyra-proxy.conf", $"""
                    ProxyPass "/inventory/" "http://127.0.0.1:{Port()}/"
                    ProxyPassReverse "/inventory/" "http://127.0.0.1:{Port()}/"
                    """),
                "setsebool -P httpd_can_network_connect=off httpd_can_network_relay=off",
                "systemctl restart httpd"),
            Upload => Script(
                Web,
                $"install -d -m 755 -o apache -g apache {UploadPath}",
                Put("/var/www/cgi-bin/upload", $"""
                    #!/bin/bash
                    # Adds one line to the inbox each time it is called.
                    if echo "received $(date -u +%FT%TZ)" >> {UploadPath}/inbox.log 2>/dev/null; then
                        printf 'Content-Type: text/plain\r\n\r\nsaved\n'
                    else
                        printf 'Status: 500\r\nContent-Type: text/plain\r\n\r\nThe upload could not be saved.\n'
                    fi
                    """),
                "chmod 755 /var/www/cgi-bin/upload",
                "restorecon -R /var/www/cgi-bin"),
            WrongZone => Script(
                Web,
                $"echo '<p>{Marker} status page</p>' > /var/www/html/status.html",
                $"sed -i 's/^Listen .*/Listen {Port()}/' /etc/httpd/conf/httpd.conf",
                $"semanage port -a -t http_port_t -p tcp {Port()} 2>/dev/null || semanage port -m -t http_port_t -p tcp {Port()}",
                "systemctl restart httpd",
                $"firewall-cmd --quiet --permanent --zone=internal --add-port={Port()}/tcp",
                "firewall-cmd --quiet --reload"),
            BrokenRepo => Script(
                $"[ -d {RepoPath}/repodata ] || {{ echo 'The local package repository is missing: run the lab setup script again with internet access.' >&2; exit 1; }}",
                // The lab has no internet, so the public repositories would only get in the way.
                "find /etc/yum.repos.d -name '*.repo' -exec sed -i 's/^enabled *=.*/enabled=0/' {} +",
                $"rpm -q {RepoPackage} >/dev/null 2>&1 && rpm -e {RepoPackage}",
                Put($"/etc/yum.repos.d/{RepoId}.repo", $"""
                    [{RepoId}]
                    name=Internal packages
                    baseurl=file://{RepoPath}s
                    enabled=0
                    gpgcheck=1
                    gpgkey=file://KEYFILE
                    """),
                // The distribution's own signing key, whichever of the family this is.
                "key=$(ls /etc/pki/rpm-gpg/RPM-GPG-KEY-* | grep -E '(Rocky-10|AlmaLinux-10|redhat-release)$' | head -1)",
                $"sed -i \"s#KEYFILE#$key#\" /etc/yum.repos.d/{RepoId}.repo",
                $"sed -i '/^excludepkgs=/d; /^exclude=/d' /etc/dnf/dnf.conf",
                $"echo 'excludepkgs={RepoPackage}*' >> /etc/dnf/dnf.conf",
                "dnf -q clean all"),
            ReportsVolume => ReportsScript(Arg(step, "mounted", "true", "false") == "true", Arg(step, "size", "320", "400")),
            _ => throw new InvalidDataException($"'{step.Op}' is not an approved operation."),
        };
    }

    public CheckProbe Probe(ConditionSpec check)
    {
        string Port() => PortOf(check.Args, check.Type);
        string Path() => check.Args.GetValueOrDefault("path", "") is { } path && SafePath().IsMatch(path) && !path.Contains("..")
            ? path : throw new InvalidDataException($"{check.Type} needs a path under /var or /srv.");

        var script = check.Type switch
        {
            "rocky_selinux_enforcing" =>
                "[ \"$(getenforce)\" = Enforcing ] && grep -Eq \"^SELINUX=enforcing\" /etc/selinux/config && ! semanage permissive -l 2>/dev/null | grep -q httpd",
            "rocky_httpd_running" => "systemctl is-active --quiet httpd && systemctl is-enabled --quiet httpd",
            "rocky_page" => $"curl -sf --max-time 5 http://127.0.0.1:{Port()}{UrlOf(check)} | grep -q {Marker}",
            "rocky_proxy_answers" => "curl -sf --max-time 8 http://127.0.0.1/inventory/health | grep -qx ok",
            "rocky_upload_saves" => "curl -sf --max-time 8 -X POST http://127.0.0.1/cgi-bin/upload | grep -qx saved",
            // Matches what the policy expects, so a relabel cannot undo the fix.
            "rocky_labels_permanent" => $"[ -e {Path()} ] && ! find {Path()} -print0 | xargs -0 -n1 matchpathcon -V | grep -qv verified",
            "rocky_not_world_writable" => $"[ -z \"$(find {Path()} -perm -0002 -not -type l)\" ]",
            "rocky_boolean_permanent" =>
                "semanage boolean -l | grep -Eq \"^httpd_can_network_(connect|relay) +\\(.*, +on\\)\"",
            "rocky_upload_stays_narrow" => "getsebool httpd_unified | grep -q off$ && ! ls -Zd /var/www/html | grep -q httpd_sys_rw_content_t",
            "rocky_port_open" => PortOpen(Port()),
            "rocky_firewall_guards" =>
                "systemctl is-active --quiet firewalld && systemctl is-enabled --quiet firewalld && "
                + "{ i=$(ip -4 route show default | awk \"{print \\$5; exit}\"); [ -n \"$i\" ] || i=$(ip -o -4 addr show scope global | awk \"{print \\$2; exit}\"); "
                + "z=$(firewall-cmd --get-zone-of-interface=$i 2>/dev/null || firewall-cmd --get-default-zone); "
                + "[ \"$(firewall-cmd --permanent --zone=$z --get-target)\" != ACCEPT ] && "
                + "! { firewall-cmd --zone=$z --list-ports; firewall-cmd --permanent --zone=$z --list-ports; } | tr \" \" \"\\n\" | "
                + "awk -F\"[-/]\" \"NF==3 && \\$2-\\$1>1000 {wide=1} END {exit !wide}\"; }",
            "rocky_repo_offers" => $"dnf -q repoquery {RepoPackage} 2>/dev/null | grep -q ^{RepoPackage}",
            "rocky_package_installed" => $"rpm -q {RepoPackage} >/dev/null",
            "rocky_signatures_checked" => "! grep -REiq \"^[[:space:]]*gpgcheck[[:space:]]*=[[:space:]]*(0|false|no)\" /etc/yum.repos.d /etc/dnf/dnf.conf",
            "rocky_volume_size" => VolumeSize(Arg(check.Args.GetValueOrDefault("atLeast", ""), check.Type)),
            "rocky_volume_mounted" => $"[ \"$(findmnt -no SOURCE {VolumePath})\" = /dev/mapper/{VolumeGroup}-{Volume} ]",
            // An fstab line or an enabled mount unit, either of which mounts it at boot.
            "rocky_volume_at_boot" => $"{{ {{ findmnt --fstab --noheadings {VolumePath} >/dev/null && ! findmnt --fstab -no OPTIONS {VolumePath} | grep -q noauto; }} "
                + "|| [ \"$(systemctl is-enabled srv-reports.mount 2>/dev/null)\" = enabled ]; } && findmnt --verify >/dev/null 2>&1",
            "rocky_reports_intact" => $"echo \"{ReportsHash}  {VolumePath}/quarterly.txt\" | sha256sum -c --status"
                + (check.Args.GetValueOrDefault("archive") == "true" ? $" && [ -e {VolumePath}/archive.bin ]" : ""),
            _ => throw new InvalidDataException($"'{check.Type}' is not an approved check."),
        };
        if (script.Contains('\'')) throw new InvalidDataException($"{check.Type} cannot be quoted safely.");
        return new($"bash -c '{{ {script} ; }} && echo ok'", o => o.Trim() == "ok");
    }

    // A port counts however it was let in: by number, by a named service or by a rich rule, now and after a reload.
    private static string PortOpen(string port) =>
        "i=$(ip -4 route show default | awk \"{print \\$5; exit}\"); [ -n \"$i\" ] || i=$(ip -o -4 addr show scope global | awk \"{print \\$2; exit}\"); "
        + "z=$(firewall-cmd --get-zone-of-interface=$i 2>/dev/null || firewall-cmd --get-default-zone); "
        + "open() { firewall-cmd $1 --zone=$z --query-port=" + port + "/tcp >/dev/null && return 0; "
        + "for s in $(firewall-cmd $1 --zone=$z --list-services); do firewall-cmd --permanent --info-service=$s | grep -Eq \"^ *ports:.* " + port + "/tcp\" && return 0; done; "
        + "firewall-cmd $1 --zone=$z --list-rich-rules | grep -q \"port=\\\"" + port + "\\\".*accept\"; }; open && open --permanent";

    // XFS keeps part of a volume for itself, so the size asked for is the volume's, and the filesystem must have grown with it.
    private static string VolumeSize(string megabytes) =>
        $"[ \"$(lvs --noheadings --nosuffix --units m -o lv_size {VolumeGroup}/{Volume} | cut -d. -f1 | tr -dc 0-9)\" -ge {megabytes} ] && "
        + $"[ \"$(df -BM --output=size {VolumePath} | tail -1 | tr -dc 0-9)\" -ge {int.Parse(megabytes) - 100} ]";

    private static string UrlOf(ConditionSpec check) =>
        check.Args.GetValueOrDefault("url", "") is { } url && SafeUrl().IsMatch(url) ? url : throw new InvalidDataException($"{check.Type} needs a url path.");

    private static string Arg(string value, string name) =>
        Megabytes().IsMatch(value) ? value : throw new InvalidDataException($"{name} needs a size in megabytes.");

    private static string Arg(StepSpec step, string name, params string[] allowed)
    {
        var value = step.Args.GetValueOrDefault(name, "");
        return allowed.Contains(value) ? value : throw new InvalidDataException($"{step.Op} needs {name} to be one of: {string.Join(", ", allowed)}.");
    }

    private static string PortOf(Dictionary<string, string> args, string name) =>
        PortNumber().IsMatch(args.GetValueOrDefault("port", "")) ? args["port"] : throw new InvalidDataException($"{name} needs a valid port.");

    private static string ReportsHash =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(ReportsData)));

    private static string Script(params string[] lines) => string.Join('\n', lines.Prepend("set -e")).ReplaceLineEndings("\n");

    // Encoded, so no quoting in the content can reach the shell.
    private static string Put(string path, string content) =>
        $"echo {Convert.ToBase64String(Encoding.UTF8.GetBytes(content.ReplaceLineEndings("\n") + "\n"))} | base64 -d > {path}";

    private static string OpenPort(string port) =>
        $"firewall-cmd --quiet --permanent --add-port={port}/tcp\nfirewall-cmd --quiet --reload";

    private const string Web =
        """
        command -v httpd >/dev/null && command -v semanage >/dev/null || { echo 'Run the lab setup script again with internet access: it installs what these problems need.' >&2; exit 1; }
        # The lab's host-only network has no DNS, and Apache would wait a minute at every start looking up its own name.
        echo 'ServerName localhost' > /etc/httpd/conf.d/veyra-servername.conf
        systemctl enable --now --quiet firewalld
        firewall-cmd --quiet --permanent --add-service=http
        firewall-cmd --quiet --reload
        systemctl enable --now --quiet httpd
        """;

    // A file stands in for a second disk. The unit attaches it at every boot, before local filesystems are mounted,
    // so /etc/fstab can name the volume like any other.
    private static string ReportsScript(bool mounted, string size) => Script(
        "command -v lvcreate >/dev/null && command -v mkfs.xfs >/dev/null || { echo 'Run the lab setup script again with internet access: it installs what these problems need.' >&2; exit 1; }",
        "mkdir -p /var/lib/veyralab",
        $"truncate -s 1200M {DiskImage}",
        Put($"/etc/systemd/system/{DiskUnit}", $"""
            [Unit]
            Description=Attach the lab data disk
            DefaultDependencies=no
            After=systemd-remount-fs.service systemd-udevd.service
            Before=local-fs-pre.target
            Wants=local-fs-pre.target

            [Service]
            Type=oneshot
            RemainAfterExit=yes
            ExecStart=/bin/sh -c 'losetup -j {DiskImage} | grep -q . || losetup -f {DiskImage}; vgchange -ay {VolumeGroup}'

            [Install]
            WantedBy=local-fs.target
            """),
        "systemctl daemon-reload",
        $"loop=$(losetup -f --show {DiskImage})",
        $"vgcreate -q {VolumeGroup} $loop",
        $"lvcreate -q -y -L {size}M -n {Volume} {VolumeGroup}",
        $"mkfs.xfs -q /dev/{VolumeGroup}/{Volume}",
        $"systemctl enable --quiet {DiskUnit}",
        $"mkdir -p {VolumePath}",
        $"mount /dev/{VolumeGroup}/{Volume} {VolumePath}",
        Put($"{VolumePath}/quarterly.txt", ReportsData.TrimEnd('\n')),
        mounted
            ? $"echo '/dev/mapper/{VolumeGroup}-{Volume} {VolumePath} xfs defaults 0 0' >> /etc/fstab\n"
              // Nearly full, so the next report does not fit.
              + $"fallocate -l $(( $(df --output=avail -B1 {VolumePath} | tail -1) - 8388608 )) {VolumePath}/archive.bin"
            : $"umount {VolumePath}");

    [GeneratedRegex(@"\A([0-9]{2,5})\z")] private static partial Regex PortNumber();
    [GeneratedRegex(@"\A[0-9]{2,5}\z")] private static partial Regex Megabytes();
    [GeneratedRegex(@"\A/(var|srv)/[A-Za-z0-9._/-]+\z")] private static partial Regex SafePath();
    [GeneratedRegex(@"\A/[A-Za-z0-9._/-]*\z")] private static partial Regex SafeUrl();
}
