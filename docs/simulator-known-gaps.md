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
