using System.Text;

namespace Veyra.Labs.Simulated;

/// <summary>What <c>help</c> shows: the commands in groups a person can look through, and what each one does.</summary>
public sealed partial class SimCommands
{
    private static readonly (string Title, (string Name, string Does)[] Commands)[] HelpGroups =
    [
        ("Files", [("ls", "list a folder"), ("cat", "show a file"), ("less", "read a file"), ("more", "read a file"), ("head", "first lines"), ("tail", "last lines"),
            ("nano", "edit a file"), ("cp", "copy"), ("mv", "move or rename"), ("rm", "delete"), ("mkdir", "make a folder"), ("rmdir", "delete an empty folder"),
            ("touch", "make a file, or update its time"), ("ln", "make a link"), ("find", "look for files"), ("stat", "details of a file"), ("file", "what kind of file"),
            ("readlink", "where a link points"), ("basename", "name without the folders"), ("dirname", "the folders of a path"), ("tee", "save and show input"),
            ("truncate", "shrink a file"), ("du", "space used by files"), ("df", "free space on disks")]),
        ("Text", [("grep", "find lines that match"), ("sed", "change text"), ("awk", "work with columns"), ("cut", "pick parts of lines"), ("sort", "put lines in order"),
            ("uniq", "drop or count repeats"), ("wc", "count lines and words"), ("tr", "replace characters"), ("column", "line up columns"), ("nl", "number lines"),
            ("rev", "reverse each line"), ("tac", "last line first"), ("cmp", "compare two files"), ("diff", "show how two files differ"), ("tar", "pack and unpack files"), ("sha256sum", "fingerprint of a file")]),
        ("Users", [("whoami", "your user name"), ("id", "a user's numbers and groups"), ("groups", "a user's groups"), ("who", "who is signed in"), ("w", "who is doing what"),
            ("getent", "look up users and more"), ("useradd", "add a user"), ("adduser", "add a user, or put one in a group"), ("deluser", "take a user out of a group"), ("usermod", "change a user"), ("chsh", "change a login shell"), ("groupadd", "add a group"), ("gpasswd", "change group members"),
            ("passwd", "set or lock a password"), ("chage", "password and account expiry"), ("sudo", "run as root or another user"), ("visudo", "check or edit sudo rules"), ("su", "run as another user")]),
        ("Access", [("chmod", "change permissions"), ("chown", "change the owner"), ("chgrp", "change the group")]),
        ("Services", [("systemctl", "control services"), ("journalctl", "read logs"), ("dmesg", "kernel messages")]),
        ("Processes", [("ps", "list processes"), ("top", "busiest processes"), ("pgrep", "find processes by name"), ("pidof", "process numbers of a program"),
            ("kill", "send a signal"), ("pkill", "signal by name"), ("lsof", "open files and ports"), ("free", "memory use"), ("uptime", "time since start")]),
        ("Network", [("ip", "addresses and routes"), ("ss", "listening ports"), ("netstat", "listening ports"), ("ping", "is a host answering"), ("curl", "request a page"),
            ("wget", "download"), ("dig", "ask DNS"), ("host", "name to address"), ("nslookup", "name to address"), ("resolvectl", "name resolution settings"),
            ("hostnamectl", "the server's name"), ("nc", "test a port"), ("nft", "firewall rules"), ("ufw", "simple firewall")]),
        ("System", [("hostname", "show the server's name"), ("uname", "kernel and system"), ("date", "date and time"), ("lsblk", "disks"), ("mount", "what is mounted"),
            ("env", "environment variables"), ("printenv", "environment variables"), ("sleep", "wait a moment"), ("which", "where a program is"), ("type", "what a name runs"), ("man", "manual page"), ("apt", "packages"), ("apt-get", "packages")]),
        ("Shell", [("cd", "change folder"), ("pwd", "current folder"), ("echo", "print text"), ("printf", "print with a format"), ("history", "what you typed"),
            ("clear", "clear the screen"), ("test", "check a condition"), ("export", "set a variable"), ("unset", "forget a variable"), ("command", "is a command there"), ("xargs", "give input to a command"), ("true", "succeed"), ("false", "fail"), ("exit", "leave the shell"), ("help", "this list")]),
    ];

    // A name added elsewhere and not put in a group yet is still listed.
    private static IEnumerable<(string Title, (string Name, string Does)[] Commands)> Groups()
    {
        var other = AllNames.Except(HelpGroups.SelectMany(g => g.Commands).Select(c => c.Name)).Select(n => (n, "")).ToArray();
        return other.Length == 0 ? HelpGroups : HelpGroups.Append(("Other", other));
    }

    private Result Help(List<string> args)
    {
        string Bold(string text) => _toTerminal ? $"\x1b[1m{text}\x1b[0m" : text;
        string Heading(string text) => _toTerminal ? $"\x1b[1;36m{text}\x1b[0m" : text;
        var text = new StringBuilder();
        if (args.FirstOrDefault() is { } wanted)
        {
            foreach (var (title, commands) in Groups())
            {
                if (title.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                {
                    text.Append(Heading(title)).Append('\n');
                    foreach (var (name, does) in commands) text.Append("  ").Append(Bold(name.PadRight(13))).Append(does).Append('\n');
                    return new Result(text.ToString());
                }
                if (commands.FirstOrDefault(c => c.Name == wanted) is { Name: not null } found)
                    return new Result($"{Bold(found.Name)}: {found.Does}\n");
            }
            return Fail($"help: no help topics match '{wanted}'");
        }

        text.Append("Commands on this simulated server\n");
        foreach (var (title, commands) in Groups())
        {
            text.Append('\n').Append(Heading(title.PadRight(11)));
            for (var i = 0; i < commands.Length; i++)
            {
                if (i > 0 && i % 5 == 0) text.Append('\n').Append(' ', 11);
                // The last of a row carries no padding, so no line ends in spaces.
                text.Append(i % 5 == 4 || i == commands.Length - 1 ? commands[i].Name : commands[i].Name.PadRight(13));
            }
        }
        text.Append("\n\n").Append(Bold("help network")).Append(" says what each one in a group does, ").Append(Bold("help ss")).Append(" just one.\n")
            .Append("Pipes, ;, &&, ||, >, >>, 2>&1, <, $VARIABLES, $(command) and * ? [ab] work.\n")
            .Append("Edit files with: sudo nano FILE\n");
        return new Result(text.ToString());
    }
}
