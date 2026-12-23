# Add an operating system's catalog

**Add** `src/Veyra.Labs/Environments/<Name>.cs`: a class implementing `ILabCatalog` (`Environments/LabCatalog.cs`):

- `ValidateOperation`: throws `InvalidDataException` for anything not approved.
- `ToScript`: the administrator script for a validated operation. Arguments match strict patterns or fixed lists.
- `Probe`: a read-only command and the rule that reads its output.

**Copy** `Environments/Windows.cs`. Names of operations and checks start with a prefix of the system's own.

The rest is in Veyra Labs: `../VeyraLabs/docs/agents/operating-system.md`.

**Test**

```powershell
dotnet build src/Veyra.Labs -c Release
```

then the Veyra Labs tests. Scripts are unproven until they run on a real VM, which needs the owner's permission.

`Environments/Rocky.cs` (`RockyCatalog`) is the smallest example: it builds on the Linux operations.
