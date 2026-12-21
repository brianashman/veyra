# ADR-0014: Explicit dependency injection

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Solution dependencies §5](../architecture/02-solution-dependencies.md#5-project-file-conventions), [module specifications §0](../specifications/module-specifications.md#0-application-service-facade-shared-by-cli-and-gui), [AOT report §3](../architecture/08-native-aot-compatibility.md#3-coding-rules-for-aot-compatible-projects) |

## Context

The CLI and GUI must share the same Application services, configured the same way. The
brief forbids reflection-based registration, and the CLI is Native AOT.

## Decision

1. Use **Microsoft.Extensions.DependencyInjection 10.0.16** in the hosts, Infrastructure, and
   Application. Application references only the `.Abstractions` packages.
2. Composition happens in exactly one place: `VeyraServiceCollectionExtensions.AddVeyra(...)`
   in Veyra.Infrastructure. Both hosts call it, then add their host-specific services, such as
   renderers or view models.
3. Registrations are explicit, with concrete types or factory lambdas. There is no assembly
   scanning, no convention-based registration, no open-generic registration, and no
   `ActivatorUtilities` on runtime types.
4. **Veyra.Core does not use DI.** Core types receive dependencies through constructors and
   explicit registries. Engine setup is built by Application from compiled content.
5. Containers are built with `ValidateOnBuild` and `ValidateScopes` enabled in Debug builds and
   in tests.
6. Lifetimes: services that hold no per-run state are singletons. Per-job state lives in job
   objects, not in scoped services.

## Alternatives considered

- **Pure manual composition (no container).** Workable, but hosts and tests would duplicate
  wiring, and Microsoft.Extensions.Logging integrates naturally with the container.
- **Third-party containers** (Autofac and similar). Reflection-heavy features, and AOT status
  unverified.
- **Source-generated containers** (for example Jab). Attractive for AOT, but they add a
  dependency for a small benefit given explicit registrations.

## Consequences

- Adding a service means editing `AddVeyra`. That is visible in review, which is intended.
- AOT analyzers validate registrations at build time through the container's annotations.

## Verification

- A test builds the container exactly as each host does, with validation on, and resolves every
  Application service.
- G0.3 includes DI resolution in the AOT binary.
