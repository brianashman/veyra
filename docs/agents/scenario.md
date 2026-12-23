# Add an investigation scenario

For **Veyra Labs**, no change here is needed: `../VeyraLabs/docs/agents/investigation.md`.

For the `veyra` command and its library:

**Add** `examples/scenarios/<id>/` with `scenario.yaml`, `questions.yaml` and `answer-key.yaml`. Ids start
`veyra.core/<id>`.

**Copy** `examples/scenarios/account-left-behind` (attack) or `account-for-a-reason` (harmless).

**Test**: add your id to a theory in `tests/Veyra.Tests/Veyra.Application/InvestigationPackTests.cs`
(such as `Load_ExamplesScenarios_Seeds1To20Generate`, for attacks), then

```powershell
dotnet test --project tests/Veyra.Tests/Veyra.Tests.csproj -c Release --filter-class "*InvestigationPackTests"
```

The format is in `docs/specifications/scenario-dsl.md`; read it only for what the copied scenario does not show.
The three scenarios in `content/packs/veyra.core/scenarios` are fixed by `ScenarioIds` and by tests: add to `examples`
unless the owner asks for a built-in one.

## A Linux investigation

It is code, not YAML: an id in `ScenarioIds` and a method in
`src/Veyra.Application/Linux/LinuxInvestigationLibrary.cs`. Then Veyra Labs lists it
(`../VeyraLabs/docs/agents/investigation.md`).
