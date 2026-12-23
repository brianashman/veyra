# Add an activity (something a timeline can do)

1. `src/Veyra.Core/Scenarios/Activities.cs`: a class deriving `Activity` (id, label, parameters, required ones, actor
   kind, sources it can produce, `Plan`). Register it in `ActivityCatalog.Build`.
2. Only if it records something no activity records yet: an observation (`Observations/Observations.cs`), the action
   that emits it (`Platforms/Windows/`) and its sensor mapping (`Telemetry/`).
3. Ids are `adversary.<area>.<what>` or `benign.<area>.<what>`. An attack activity should have a harmless twin that
   leaves similar records.

**Copy** `ServiceInstallActivity`, registered once as an attack and once as ordinary work.

**Test**: a scenario that uses it (see [scenario.md](scenario.md)) with a test of the records, then everything:

```powershell
dotnet test --project tests/Veyra.Tests/Veyra.Tests.csproj -c Release
```

**Traps**

- Existing scenarios must keep the same output (`eng/determinism/golden-digests.txt`). If a digest changes, you changed
  behaviour: fix it, or ask before running `eng/scripts/regenerate-goldens.sh`.
- Only effects as telemetry: no real tooling, payloads or credential theft.
- In Veyra Labs, add the id to the list in its `docs/agents/investigation.md`.
