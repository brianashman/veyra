# Add a CLI command

1. `src/Veyra.Cli/Commands/`: add it to the file of its family (`InfoCommands.cs`, `RunCommands.cs`, ...) and copy a
   neighbour. A new top-level command is also registered in `Build` (`src/Veyra.Cli/Program.cs`).
2. It works without a terminal and with `--output json`, using source-generated JSON.
3. The work itself belongs in `Veyra.Application`, not in the command.
4. `docs/USAGE.md`: a line about it.

**Test**: the command tree is a snapshot, so it fails until accepted. Read the difference, then:

```powershell
$env:VEYRA_ACCEPT_SNAPSHOTS='1'; dotnet test --project tests/Veyra.Tests/Veyra.Tests.csproj -c Release --filter-class "*CommandTreeSnapshotTests"; Remove-Item Env:VEYRA_ACCEPT_SNAPSHOTS
```

A new top-level command also goes in `_phase1TopLevel` in `tests/Veyra.Tests/Veyra.Cli/CommandTreeSnapshotTests.cs`.
