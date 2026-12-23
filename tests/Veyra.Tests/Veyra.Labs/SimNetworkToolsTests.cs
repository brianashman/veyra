using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

public sealed class SimNetworkToolsTests
{
    private static (SimMachine Machine, SimCommands Shell) Server()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        return (machine, new SimCommands(machine));
    }

    private static void Block(SimMachine machine) =>
        machine.Apply(new StepSpec { Op = "set_firewall", Args = { ["port"] = "8080", ["mode"] = "block" } });

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void AddressCommands_DescribeTheSameInterfaces()
    {
        (_, SimCommands shell) = Server();

        shell.Run("ip a").Output.Should().Contain("inet 127.0.0.1/8 scope host lo").And.Contain("inet 10.0.2.15/24");
        shell.Run("ip -br addr show dev enp0s3").Output.Should().StartWith("enp0s3").And.Contain("10.0.2.15/24");
        shell.Run("ip link").Output.Should().Contain("state UP").And.NotContain("inet ");
        shell.Run("ip r").Output.Should().StartWith("default via 10.0.2.2 dev enp0s3");
        shell.Run("ip addr show eth0").Error.Should().Be("Device \"eth0\" does not exist.\n");
        shell.Run("ip link set enp0s3 down").Code.Should().Be(2);
        shell.Run("hostname -I").Output.Should().Be("10.0.2.15 \n");
        shell.Run("hostname").Output.Should().Be("veyra-sim\n");
        shell.Run("hostnamectl").Output.Should().Contain("Static hostname: veyra-sim");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Netstat_ShowsProgramsOnlyToRoot_AndFollowsTheService()
    {
        (SimMachine machine, SimCommands shell) = Server();

        shell.Run("sudo netstat -tlnp").Output.Should().Contain("127.0.0.1:8080").And.Contain("1412/python3");
        SimCommands.Result plain = shell.Run("netstat -tlnp");
        plain.Output.Should().Contain("127.0.0.1:8080").And.NotContain("python3");
        plain.Error.Should().Contain("Not all processes");

        machine.Stop();
        shell.Run("sudo netstat -tlnp").Output.Should().NotContain(":8080");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Netcat_TellsOpenRefusedAndBlockedApart()
    {
        (SimMachine machine, SimCommands shell) = Server();

        shell.Run("nc -zv 127.0.0.1 8080").Error.Should().Be("Connection to 127.0.0.1 8080 port [tcp/http-alt] succeeded!\n");
        shell.Run("nc -zv localhost 9999").Error.Should().Be("nc: connect to localhost (127.0.0.1) port 9999 (tcp) failed: Connection refused\n");
        shell.Run("nc -zv 10.0.2.15 8080").Error.Should().Contain("refused");
        shell.Run("nc -z nowhere 22").Error.Should().Contain("Name or service not known");

        Block(machine);
        shell.Run("nc -zv 127.0.0.1 8080").Error.Should().Contain("Connection timed out");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void DnsTools_ReadHostsEvenWhenNsswitchSkipsIt()
    {
        (SimMachine machine, SimCommands shell) = Server();
        machine.SetHost("db.internal", "10.0.0.5");

        shell.Run("dig +short db.internal").Output.Should().Be("10.0.0.5\n");
        shell.Run("dig db.internal").Output.Should().Contain("status: NOERROR").And.Contain("SERVER: 127.0.0.53#53");
        shell.Run("dig nowhere.internal").Output.Should().Contain("status: NXDOMAIN");
        shell.Run("nslookup db.internal").Output.Should().Contain("Address: 10.0.0.5");
        shell.Run("host nowhere").Output.Should().Be("Host nowhere not found: 3(NXDOMAIN)\n");
        shell.Run("resolvectl status").Output.Should().Contain("DNS Servers: 10.0.2.3");

        machine.Apply(new StepSpec { Op = "set_name_sources", Args = { ["sources"] = "myhostname" } });
        shell.Run("getent hosts db.internal").Code.Should().Be(2);
        shell.Run("dig +short db.internal").Output.Should().Be("10.0.0.5\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Wget_DownloadsFromTheService_AndReportsFailures()
    {
        (SimMachine machine, SimCommands shell) = Server();

        shell.Run("wget -qO- http://127.0.0.1:8080/health").Output.Should().Be("ok\n");
        shell.Run("wget http://localhost:8080/health").Error.Should().Contain("200 OK").And.Contain("‘health’ saved");
        shell.Run("cat health").Output.Should().Be("ok\n");
        shell.Run("wget 127.0.0.1:9999").Error.Should().Contain("Connection refused");

        Block(machine);
        SimCommands.Result blocked = shell.Run("wget http://127.0.0.1:8080/health");
        blocked.Code.Should().Be(4);
        blocked.Error.Should().Contain("Connection timed out");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Ufw_IsInactiveBesideRawNftRules()
    {
        (SimMachine machine, SimCommands shell) = Server();
        Block(machine);

        shell.Run("sudo ufw status").Output.Should().Be("Status: inactive\n");
        shell.Run("ufw status").Code.Should().Be(1);
        shell.Run("help").Output.Should().Contain("netstat");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Ss_lists_the_same_listeners_and_shows_programs_only_to_root()
    {
        (_, SimCommands shell) = Server();
        string plain = shell.Run("ss -ltn").Output;
        plain.Should().StartWith("State  Recv-Q Send-Q Local Address:Port  Peer Address:Port\nLISTEN 0      128          0.0.0.0:22 ");
        plain.Should().Contain("127.0.0.53%lo:53").And.Contain("127.0.0.1:8080");
        shell.Run("ss -ltnp").Output.Should().NotContain("users:");
        shell.Run("sudo ss -ltnp").Output.Should().Contain("users:((\"python3\",pid=1412,fd=3))");
        shell.Run("ss -lt").Output.Should().Contain("0.0.0.0:ssh");
        shell.Run("ss -t").Output.Should().Be("State  Recv-Q Send-Q Local Address:Port  Peer Address:Port\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Routes_and_unreachable_name_servers_read_as_on_ubuntu()
    {
        (_, SimCommands shell) = Server();
        shell.Run("ip route get 8.8.8.8").Output.Should().Be("8.8.8.8 via 10.0.2.2 dev enp0s3 src 10.0.2.15 uid 1000 \n    cache \n");
        shell.Run("ip route get 127.0.0.1").Output.Should().Be("local 127.0.0.1 dev lo src 127.0.0.1 uid 1000 \n    cache <local> \n");
        shell.Run("ip route get bogus").Error.Should().Be("Error: any valid prefix is expected rather than \"bogus\".\n");
        shell.Run("ip route show default").Output.Should().Be("default via 10.0.2.2 dev enp0s3 proto dhcp src 10.0.2.15 metric 100 \n");
        shell.Run("ip -4 -o addr show").Output.Should().StartWith("1: lo    inet 127.0.0.1/8 scope host lo\\       valid_lft forever preferred_lft forever\n");
        SimCommands.Result dig = shell.Run("dig +short db.example.internal @192.0.2.1");
        dig.Code.Should().Be(9);
        dig.Output.Should().Be(string.Concat(System.Linq.Enumerable.Repeat(";; communications error to 192.0.2.1#53: timed out\n", 3)) + ";; no servers could be reached\n");
    }
}
