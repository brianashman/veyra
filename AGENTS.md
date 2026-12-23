# Veyra: agent guide

Simulates a small company and writes the logs of an incident (.NET 11, C#). Veyra Labs (`../VeyraLabs`) builds against
it for those logs and for its practice servers. To add something, read this page and **one** recipe.

Use `outline` (`E:\Projects\tools\bin\outline.exe`, where it exists) to explore C# and TypeScript code before opening files: `outline . --map` (overview),
`outline <path>` (types and members), `--find NAME`, `<file> --body NAME --with-calls` (source),
`--refs NAME` (uses, matched by name), `--changed [git ref]`. Path comes first. TypeScript results
are approximate (exports only). Open the whole file when you edit it or `outline` shows too little.

## Where things are

- `src/Veyra.Labs`: lab operations, checks and the simulated server (used by Veyra Labs).
- `src/Veyra.Core`: world, simulation, activities, telemetry. `src/Veyra.Application`: the facade over it.
- `src/Veyra.Cli`: the `veyra` command. `Veyra.Content`, `.Exporters`, `.Infrastructure`: packs, formats, storage.
- `content/packs/veyra.core`: built-in content. `examples/scenarios`: more investigations. `tests/Veyra.Tests`.

## Build and test

```powershell
dotnet build Veyra.slnx -c Release
dotnet test --project tests/Veyra.Tests/Veyra.Tests.csproj -c Release
```

One class: add `--filter-class "*SimulatedLabTests"`. One group: `--filter-trait "Category=Labs"`.

## Rules

- Warnings are errors. Native AOT: no reflection or assembly scanning; register things in explicit lists.
- Output is deterministic: randomness and time come from the simulation, never `Random` or `DateTime.Now`.
- Public API of the libraries is tracked: add new symbols to that project's `PublicAPI.Unshipped.txt`.
- Lab operations and checks are a fixed approved list. No argument reaches a shell without a strict pattern.
- Everything is synthetic: no malware, exploits or payloads; reserved documentation addresses and domains only.
- Veyra Labs depends on this code: add, do not rename or remove. Ask before a breaking change.
- A new NuGet package needs the owner's yes and an ADR. Do not commit incidental `packages.lock.json` changes.

## Recipes (`docs/agents/`)

| To add | Read |
| --- | --- |
| A Linux fault or check | [linux-fault.md](docs/agents/linux-fault.md) |
| A Windows Server operation or check | [windows-part.md](docs/agents/windows-part.md) |
| Another operating system's catalog | [lab-catalog.md](docs/agents/lab-catalog.md) |
| An investigation scenario (Windows or Linux) | [scenario.md](docs/agents/scenario.md) |
| Days of one signal, for rule tuning | `src/Veyra.Application/Detections/`, see `../VeyraLabs/docs/agents/tuning-rule.md` |
| Something that can happen in a timeline | [activity.md](docs/agents/activity.md) |
| A CLI command | [cli-command.md](docs/agents/cli-command.md) |

Design documents are indexed in `docs/README.md`. Read one only when a recipe is not enough. `HANDOFF.md` and
`PROGRESS.md` are history.
