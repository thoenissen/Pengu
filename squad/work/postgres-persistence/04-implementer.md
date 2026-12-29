Role: implementer
Commit: ad84905
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Database/DatabaseMigrationService.cs` | Migrates in `StartingAsync`; retries transient failures every five seconds | Schema in an empty database |
| `src/Pengu/Infrastructure/Database/DatabaseOptions.cs`, `DatabaseServiceCollectionExtensions.cs` | Validation on start, context, migration service, health check, Data Protection | Missing connection string; reused keys |
| `src/Pengu/Infrastructure/Database/DatabaseHealthCheck.cs`, `Infrastructure/Health/HealthCheckExtensions.cs` | Unpooled connection with a five-second timeout; simultaneous requests share one check (singleton) | `/health` |
| `src/Pengu/Infrastructure/Database/PenguDbContext.cs`, `Migrations/` | Context with the Data Protection keys, migration `AddDataProtectionKeys` | Schema; reused keys |
| `src/Pengu/Program.cs`, `appsettings.json`, `Pengu.csproj`, `Directory.Packages.props`, `.config/dotnet-tools.json`, `.editorconfig` | As planned | |
| `AGENTS.md`, `README.md`, `docs/operations.md`, `docs/architecture.md` | As planned; `docs/concept.md` is unchanged | Documentation scope |

Notes of the plan review:

| # | Done by |
|---|---|
| 1 | Shared check in `DatabaseHealthCheck`, tested by `SimultaneousChecksShareConnection`. A failed check logs one warning with the reason; the exception is not attached, so the health check framework logs its error per request without a stack trace |
| 2 | `StartPageShowsBotStatus` and `UnknownPathShowsNotFoundPage` stay unit tests |
| 3 | `WarningLogger` lets a test wait for the logged warning; the start runs on another task with a time limit |
| 4 | `dotnet tool restore` and `dotnet restore` are in the migrations section of `AGENTS.md` |

## Deviations from the plan

- `HealthEndpointIsHealthy` moved unchanged in its assertion to the new class `Hosting/HealthEndpointTests` (integration). In `ApplicationTests`, the collection fixture would start Docker for the unit tests.
- `MissingConnectionStringStopsApplication` and `WrongPasswordStopsApplication` run the real entry point (`Hosting/PenguEntryPoint`) instead of `WebApplicationFactory`. With the factory the first one failed in one run with `ObjectDisposedException`: the host was already disposed when the factory accessed it.
- Additional unit test `DatabaseMigrationServiceTests.RefusedConnectionKeepsStartWaiting`; it takes about five seconds, because it waits for the second attempt.
- `docs/operations.md` additionally recommends letters and digits for the database password, because it is inserted into the connection string.

## Tests

New unit tests: `DatabaseOptionsTests`, `MigrationTests`, `DatabaseMigrationServiceTests`, `DatabaseHealthCheckTests.UnreachableDatabaseIsUnhealthy` and `.SimultaneousChecksShareConnection`. New integration tests: `DatabaseMigrationTests` (three), `DataProtectionTests`, `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`. Changed: `ApplicationTests`, `InteractionModulesTests`, `ContainerImageFixture`.

The production code was written before the tests, not after them as the role file asks. To show that the tests detect a missing behavior, each of these was removed in a throwaway copy, and the test failed:

| Removed | Failing test |
|---|---|
| `PersistKeysToDbContext` | `RestartedApplicationReusesKeys` |
| Sharing of the running check | `SimultaneousChecksShareConnection` |
| Validation of the connection string | `MissingConnectionStringStopsApplication` |
| A migration for an added entity | `ModelMatchesMigrations` |

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 36 files need formatting, 2 generated files skipped.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --filter "Category!=Integration"`: 13 passed, 0 failed.
- Docker is not available, so no integration test ran in this checkout. In the throwaway copy, the integration tests except `ContainerImageTests` ran with the container classes replaced by a local PostgreSQL 16 process: together with the unit tests 19 passed, 0 failed.
- Published application: without a connection string it exits with a non-zero code and names `ConnectionStrings__Database`; with a closed port it logs one warning every five seconds. The Design package is not in the publish output.
- Not run: `ContainerImageTests` with the changed fixture, anything against `postgres:18`, the Compose example, and the backup and restore commands.

## Repairs

_N/A._

## Follow-up candidates

_None._
