# Simulator: known differences from Ubuntu

Found in a review of the simulator work for Veyra Labs 0.4.0 and still open. Each was compared with Ubuntu 24.04
unless it says "read". Fix them here and remove the line.

- `grep -o -E 'a|ab'` prints `a`; GNU prints `ab`.

Code worth tidying:

- Two methods are both called `Mount`.
- `SimCommands.Interactive` defaults to true; false, set by `SimTerminal`, would be safer.
- A slow learner pattern holds `machine.Gate` for up to 100 ms per line.
