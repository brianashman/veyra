# Simulator: known differences from Ubuntu

Found in a review of the simulator work for Veyra Labs 0.4.0 and still open. Each was compared with Ubuntu 24.04
unless it says "read". Fix them here and remove the line.

- Time: the simulator uses `DateTime.Now` for file times, `ls`, `uptime`, `ps`, `date` and more, against the rule in
  AGENTS.md. Take time from the simulation, or record the exception there. The owner decides.
- `sort -k2.2` drops the character offset.
- `grep -o -E 'a|ab'` prints `a`; GNU prints `ab`.
- Shell patterns ignore `[...]`, so `ls [ab]*` fails.
- `echo hi &` prints `hi &`; `cat <<< hi` is a syntax error.
- (read) `rmdir` and `find -delete` report "busy" before "Permission denied".
- (read) Hard links are allowed across mount points.

Code worth tidying:

- Two lists of shell builtins disagree (`type` and `which`), and two methods are both called `Mount`.
- `SimCommands.Interactive` defaults to true; false, set by `SimTerminal`, would be safer.
- A slow learner pattern holds `machine.Gate` for up to 100 ms per line.
