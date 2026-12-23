# Add a Windows Server operation or check

**Add** one file in `src/Veyra.Labs/Environments/WindowsServer/` with a `WindowsPart` (setup scripts and checks by
name) and list it in `WindowsParts.All` (`WindowsParts.cs`). A check is PowerShell whose last value says whether it
holds.

**Copy** `WindowsDns.cs`. The older problems are switch cases in `Environments/Windows.cs`.

Then add the problem in Veyra Labs: `../VeyraLabs/docs/agents/windows-problem.md`.

**Test** (from the Veyra Labs folder):

```powershell
dotnet test tests/VeyraLabs.Tests --filter "FullyQualifiedName~WindowsTests"
```

**Traps**

- `-and` and `-or` have equal precedence: bracket them.
- Name built-in accounts and groups by SID, since names depend on the display language.
- There is no Windows simulator. A check is unproven until it runs on a real VM, which needs the owner's permission.
