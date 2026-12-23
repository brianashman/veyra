# Add a Linux fault or check

All paths are under `src/Veyra.Labs`.

**An operation** (a way to break the server). Follow `set_report_mode`:

1. `Environments/Families.cs`: a `const` name, its case and argument pattern in `ValidateFamily`, and the root shell
   script for a real VM in `FamilyScript`. Other groups have their own file with their own `Validate...`, script and probe methods, called from `Catalogs.cs`:
   `Units.cs`, `Network.cs`, `Projects.cs`, `Storage.cs`, `Access.cs`, `UnitSettings.cs`. A new group copies `Storage.cs`.
2. `Simulated/SimFamilies.cs`: what it does to the simulated machine.
3. `Simulated/SimCommands*.cs`: any command a learner needs to see and fix it.

**A check** (what proves it is fixed): a case in `FamilyProbe` (`Environments/Families.cs`): a fixed read-only command
and a rule for its output. Then make the simulator answer that command.

**In Veyra Labs afterwards**

- The problem file (`../VeyraLabs/docs/agents/problem.md`) with a `"cause"`, so a recall question can be asked.
- `src/VeyraLabs.Api/Exercises/Families.cs`: tools the problem may need.
- Optional: a method in `Mine/Make.cs`.

**Test** (from the Veyra Labs folder; this runs each problem broken, then solved):

```powershell
dotnet test tests/VeyraLabs.Tests --filter "FullyQualifiedName~FamilyTests|FullyQualifiedName~QuestionTests"
```

and here `dotnet test --project tests/Veyra.Tests/Veyra.Tests.csproj -c Release --filter-trait "Category=Labs"`.

**Traps**

- New state on the simulated machine goes into `SimState` with `Export` and `Import` (`Simulated/SimMachine.cs`), or it
  is lost on restart. New fields are optional, so old saves still load.
- Ubuntu 26.04's `test` ignores supplementary groups: check access with `bash -c '[ -r path ]'`.
- The check reads the outcome and accepts every sound fix.
- The simulator does not prove the script. Say so unless it ran on a real VM, which needs the owner's permission.
