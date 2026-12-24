# Simulator: known differences from Ubuntu

Found in a review of the simulator work for Veyra Labs 0.4.0 and still open. Each was compared with Ubuntu 24.04
unless it says "read". Fix them here and remove the line.

Code worth tidying:

- Two methods are both called `Mount`.
- `SimCommands.Interactive` defaults to true; false, set by `SimTerminal`, would be safer.
- A slow learner pattern holds `machine.Gate` for up to 100 ms per line.

Disk usage:

- `du` counts only the files the simulator holds, so `du -sh /` is far below the 6.1G that `df` shows for the root disk.
- `du` lists a folder in name order; real `du` uses the order on the disk.
- A folder is always one block of 4 KiB (none on tmpfs); a real folder with very many files is bigger.
- The root disk's figures in `df` are fixed, and `df` leaves out `/run`, `/dev/shm` and the other memory filesystems.

du, df, lsof, getent, systemctl, journalctl and ss (run on Ubuntu 24.04 in WSL, 2026-12-24). `dig` is not installed
there, so it was compared with the Ubuntu 24.04 man page only. Kept simpler on purpose:

- Unit lists show only the units the simulator models and SSH, and `systemctl status` with no unit prints a short summary.
- `systemctl status` of a unit or a process prints fewer lines: no Tasks, Memory, CPU or CGroup.
- `mask`, `unmask`, `edit` are refused. The lab service and the backup units apply an edited file without daemon-reload, and do not warn.
- `journalctl` keeps one boot, has no kernel lines and does not follow with `-f`. Priorities are worked out from the message.
- `ss` lists listening sockets only, never your own connection or Unix sockets, and filters on one port.
- `ss` prints the Process column heading only with `-p`; Ubuntu prints it always.
- `getent` has group, passwd and hosts only, and `hosts` has no IPv6 line for localhost.
- `lsof` shows a few rows for each process, with no mapped libraries, and prints no usage text after a bad option.
- `dig` answers A, AAAA and PTR from /etc/hosts and has no other records.
