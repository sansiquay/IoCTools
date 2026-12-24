# IoCTools

.NET source generator library for dependency injection: it auto-discovers services via lifetime attributes (`[Scoped]`, `[Singleton]`, `[Transient]`), generates constructors, and validates DI configuration at build time.

## Commands

```bash
dotnet build IoCTools.sln
dotnet test IoCTools.sln
dotnet pack IoCTools.Tools.Cli/IoCTools.Tools.Cli.csproj -c Release -o ./artifacts
```

## Critical Constraints

The generator targets `netstandard2.0`, and `IoCTools.Abstractions` does too. These C# features are NOT available in generator code:
- No `record` types — use classes/structs with manual `IEquatable<T>` and `GetHashCode()` (no `HashCode` type).
- No `init` properties, `required` members, or advanced pattern matching.
- Use `System.ValueTuple` for tuples.
- `Span<T>`/`Memory<T>` have limited availability.

Service code has no such limits: any .NET version and any C# features.

## Key Patterns

- Services must be `partial` (IOC080).
- `[Inject]` is deprecated (IOC095); `[DependsOn<T>]` is canonical for declarative dependencies.
- Auto-deps: `[assembly: AutoDep<T>]`, `[assembly: AutoDepOpen(typeof(ILogger<>))]`, profiles via `IAutoDepsProfile` plus `[AutoDepIn<TProfile, T>]` / `[AutoDepsApply<TProfile, TBase>]`. `Microsoft.Extensions.Logging.ILogger<T>` auto-detects when referenced.
- `[RegisterAs<T>(InstanceSharing.Shared)]` for the factory pattern (same instance across interfaces); without an explicit lifetime this is interface-only (the concrete type is registered externally, e.g. EF DbContext).
- `[RegisterAs<T>]` without an explicit lifetime uses intelligent inference (Scoped default) and registers the concrete type plus the specified interfaces.
- `[InjectConfiguration]` for configuration binding; `[ExternalService]` for cross-assembly dependencies.
- `[RegisterAsAll]` with `RegistrationMode` for multi-interface registration.
- Constructor generation: base dependencies first, then derived; indexed variables (`d1`, `d2`); `base()` chaining.

## Architecture

- The generator never throws — it emits diagnostics, with `catch` guards around validators.
- Referenced assemblies that use IoCTools.Abstractions are scanned for registered types.
- `ServiceClassInfo` is an immutable value struct and the pipeline data carrier.
- Validators short-circuit: `if (!config.DiagnosticsEnabled) return;`

## Architectural Limits

Intentional trade-offs; attempts caused 25-95 test regressions:
- Complex field access modifiers (protected/internal/public `[Inject]` fields).
- Advanced generic constraints (unmanaged, complex combinations).
- Deep configuration injection nesting with inheritance plus generics.
- Workaround: manual constructors or `[DependsOn]` alternatives.

## Tests

- xUnit with FluentAssertions; Arrange/Act/Assert; `sealed` test classes; `#region` sections.
- Test files are `{Subject}Tests.cs` and mirror the subject type name; test names are `ClassName_Scenario_ExpectedBehavior`.
- Cover all enum value combinations, null inputs and invalid inputs.
- Use `InternalsVisibleTo` in the `.csproj` to test internal methods.
- Add a regression test when you touch an analyzer rule or the shape of generator output.

## Naming

- Types and methods PascalCase; private fields `_camelCase`; interfaces keep the `I` prefix.
- Validators: `{Concern}Validator`; analyzers: `{Concern}Analyzer`.
- Method prefixes: `Get`, `Build`, `Validate`, `Generate`, `Has`, `Is`, `Collect`.
- Generator internals are `internal static class`; attributes are always `sealed`.
- Partial files use a dot suffix (`ConstructorGenerator.Parameters.cs`).
- Add XML documentation comments for public APIs.
- Never use reflection for dependency injection; rely on the generator.

## Style not held by `.editorconfig`

- Nullable reference types are enabled.

## Docs

- MSBuild severity properties: `docs/configuration.md`.
- Diagnostics: `docs/diagnostics.md`.
