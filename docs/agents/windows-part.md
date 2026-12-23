# Add a Windows Server operation or check

**If `src/Veyra.Labs/Environments/WindowsServer/WindowsParts.cs` exists**, add one file beside it with a `WindowsPart`
(setup scripts and checks by name), list it in `WindowsParts.All`, and copy `WindowsDns.cs`.

**Otherwise** edit `src/Veyra.Labs/Environments/Windows.cs`: a case in `ToScript` (PowerShell run as administrator,
every argument limited to a fixed list) and a case in `Probe` (one read-only expression whose value is True when fixed).

Then add the problem in Veyra Labs: `../VeyraLabs/docs/agents/windows-problem.md`.

**Test** (from the Veyra Labs folder):

```powershell
dotnet test tests/VeyraLabs.Tests --filter "FullyQualifiedName~WindowsTests"
```

**Traps**

- `-and` and `-or` have equal precedence: bracket them.
- Name built-in accounts and groups by SID, since names depend on the display language.
- There is no Windows simulator. A check is unproven until it runs on a real VM, which needs the owner's permission.
