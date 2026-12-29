Role: planner
Commit: 57c7a610edfd3c11071fbc68d7b36ee4649bfde1
Verdict: plan ready

Statements marked *(tried)* were checked in a throwaway copy of the repository against a local PostgreSQL 16; nothing of it is in the branch. Docker is not available in this sandbox, so no container was run.

## Goal

Pengu gets a PostgreSQL database, so that later features can store settings and streams that survive a restart. An operator now has to provide `ConnectionStrings__Database`; without it the application stops and says so. The application creates and updates the schema itself and waits, without listening yet, while the database is still starting. `GET /health` also covers the database, and the Data Protection keys live in the database, so sign-ins and encrypted settings will survive a new container.

## Acceptance criteria

All tests are in `tests/Pengu.Tests`.

| Criterion | Met by | Test |
|---|---|---|
| The application creates the schema in an empty database and starts | `DatabaseMigrationService` applies the migrations before any other hosted service starts | `DatabaseMigrationTests.EmptyDatabaseGetsSchema` (integration); `ContainerImageTests` run against an empty database (integration) |
| Without a connection string the application stops with a message that names the variable | `DatabaseOptions` validated with `ValidateOnStart` | `DatabaseOptionsTests.MissingConnectionStringStopsApplication` (unit) |
| `/health` reports an unhealthy state while the database is not reachable | `DatabaseHealthCheck`, registered in `AddPenguHealthChecks`, answers `503`. Before the first connection the application does not listen, so a request to `/health` is refused; the maintainer chose this | `DatabaseHealthCheckTests.UnreachableDatabaseIsUnhealthy` (unit) and `.StoppedDatabaseIsUnhealthy` (integration) |
| The Data Protection keys are reused after a container restart | `PersistKeysToDbContext<PenguDbContext>()` with a fixed application name | `DataProtectionTests.RestartedApplicationReusesKeys` (integration) |
| A test fails when the model and the migrations differ | The test itself | `MigrationTests.ModelMatchesMigrations` (unit) |

## Approach

### Packages and tools

- `Directory.Packages.props`, new group `Database`: `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` 11.0.1, `Microsoft.EntityFrameworkCore.Design` 11.0.1, `Microsoft.EntityFrameworkCore.Relational` 11.0.1, `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0. Group `Testing`: `Testcontainers.PostgreSql` 4.17.0.
- `Relational` needs only the `PackageVersion`, no reference: transitive pinning is on. Without the entry, Npgsql brings 11.0.0 next to 11.0.1, the test project gets warning `MSB3277`, and the build is no longer free of warnings *(tried)*.
- `src/Pengu/Pengu.csproj` references the Data Protection, Design (`PrivateAssets="all"`) and Npgsql packages. Design does not reach the publish output *(tried)*.
- `tests/Pengu.Tests/Pengu.Tests.csproj` additionally references `Testcontainers.PostgreSql`.
- `.config/dotnet-tools.json`: add `dotnet-ef` 11.0.1.

### New folder `src/Pengu/Infrastructure/Database`

| File | Content |
|---|---|
| `DatabaseOptions.cs` | `ConnectionString` and the constant for the connection string name `Database` |
| `PenguDbContext.cs` | `DbContext` that implements `IDataProtectionKeyContext`; its only set is `DataProtectionKeys` |
| `DatabaseMigrationService.cs` | `IHostedLifecycleService` that migrates in `StartingAsync` |
| `DatabaseHealthCheck.cs` | `IHealthCheck` |
| `DatabaseServiceCollectionExtensions.cs` | `AddPenguDatabase(this IServiceCollection)`, called in `Program.cs` |
| `Migrations/` | Generated migration `AddDataProtectionKeys` and snapshot |

Decisions:

1. **Validation.** `AddOptions<DatabaseOptions>()` reads the value through `IConfiguration.GetConnectionString`, rejects a null or blank value with `The environment variable ConnectionStrings__Database is not set.`, and uses `ValidateOnStart`. The application then exits with a non-zero code and the message in the log *(tried)*. The host validates before it starts any hosted service. Other required settings can add their own validation later.
2. **The context reads `IConfiguration.GetConnectionString` directly**, not `DatabaseOptions`. Otherwise the validation also runs inside `dotnet ef`. With the direct read, `dotnet ef migrations add` works without a connection string and without a design-time factory *(tried)*.
3. **Migration in `StartingAsync`.** It runs before every `StartAsync`, so the bot, the preloading of the Data Protection keys and the web server only start with a complete schema, independent of the registration order. Until then `/health` refuses the connection; the maintainer chose this over listening at once with `503`. Later services can rely on the schema without waiting for it.
4. **Retry.** Retry every five seconds, without a limit, until the application is stopped; log a warning per attempt with the reason. Retry only when the exception or one of its inner exceptions is an `NpgsqlException` with `IsTransient`; EF Core can wrap transient failures in an `InvalidOperationException`. A refused connection, an unknown host name and a blackholed address are transient; a wrong password (`28P01`) and a malformed connection string are not *(tried)* and stop the application at once, because waiting does not fix them. Use a new service scope per attempt.
5. **Health check with its own connection.** It opens an `NpgsqlConnection` from `DatabaseOptions` with `Pooling=false` and `Timeout=5` and returns the registration's failure status with a fixed description when that fails. `Database.CanConnectAsync` is not suitable *(tried)*: it uses a pooled connection, reports one false `503` after a database restart, and against a frozen database it hung for more than 60 seconds despite a five-second check timeout. The own connection answered `503` after five seconds and was correct after a restart. It also saves the package for `AddDbContextCheck`.
6. **Data Protection.** `AddDataProtection().SetApplicationName("Pengu").PersistKeysToDbContext<PenguDbContext>()`. The fixed name keeps the keys usable when the content root changes.
7. **`appsettings.json`:** set `Microsoft.EntityFrameworkCore.Database.Command` to `Warning`; otherwise every SQL statement is logged at `Information` *(tried)*. The messages about applied migrations stay visible.

### Changed files

- `Program.cs`: call `AddPenguDatabase()`.
- `Infrastructure/Health/HealthCheckExtensions.cs`: add `AddCheck<DatabaseHealthCheck>("database")` next to `self` and adjust the summary. The response body stays the plain status, so it reveals nothing about the database.

### Migration files and the code style

`dotnet ef migrations add AddDataProtectionKeys --project src/Pengu --output-dir Infrastructure/Database/Migrations` creates three files. The `.Designer.cs` file and the snapshot carry an `auto-generated` header and are skipped by analyzer and formatter. The migration itself does not: after `reihitsu-format` it still fails with `RH4001`, `RH4002`, `RH4124`, `RH7305`, `RH7401` and `IDE0053`; EF Core 11 names the class `_<timestamp>_AddDataProtectionKeys` *(tried)*.

The maintainer agreed to exempt the folder from the analyzer: `.editorconfig` gets the section `[src/Pengu/Infrastructure/Database/Migrations/*.cs]` with `generated_code = true` and a comment with the reason. The analyzer is then silent for these files *(tried)*. The formatter ignores the setting, so a new migration still has to be formatted with `reihitsu-format`; apart from that the files stay as generated. The exemption covers only this folder.

## Discord surface

_None._

## Data and configuration

- Migration `AddDataProtectionKeys`: table `DataProtectionKeys` (`Id` integer identity, `FriendlyName` text, `Xml` text), plus `__EFMigrationsHistory` of EF Core. Entities of the concept's data model follow with the issues that use them.
- `MigrateAsync` creates the database as well when it does not exist and the user may do so *(tried)*.
- Environment variable `ConnectionStrings__Database`, required, already listed in concept 4.1. No settings in the database.

## Concept and documentation

- `docs/concept.md`: no change; sections 3, 4.1 and 8 already describe this behavior.
- `AGENTS.md`: a section on migrations: the `dotnet ef migrations add` command with project and output folder, that it needs neither a database nor a connection string, formatting the new files, never editing a migration that is on `main`, and the test that detects a missing one. Also that the folder counts as generated code for the analyzer, but not for the formatter.
- `docs/operations.md`:
  - Configuration: `ConnectionStrings__Database`, required, with an example value.
  - Compose example: service `database` with `postgres:18`, a named volume at `/var/lib/postgresql` (the mount point since version 18), user, password and database name `pengu`, on a network only Pengu shares; the `proxy` network stays. The password comes from the `.env` file.
  - Database: migrations run on startup; while the database is not reachable, Pengu waits, logs a warning every five seconds and does not listen; a wrong password or a malformed connection string stops the application.
  - Backup: `docker compose exec -T database pg_dump -U pengu -Fc pengu > pengu.dump`. Restore: stop `pengu`, `dropdb --force`, `createdb`, `pg_restore --exit-on-error`, start `pengu`. Recreating the database also covers a backup that is older than the current schema. The sequence was tried without Docker. State that a backup contains the Data Protection keys unencrypted and has to be protected like a secret, and recommend a backup before an update.
  - Health and logs: `200` only while the database is reachable, `503` when it is lost while Pengu runs. Before the first connection the port is closed, so the reverse proxy shows its own error, usually `502`.
- `docs/architecture.md`: row `Infrastructure/Database` and a short section on the startup order (validation, migrations, bot and web server) and the keys.
- `README.md`: PostgreSQL under Technology; under Development a `docker run` command for a local PostgreSQL and `dotnet user-secrets set "ConnectionStrings:Database" ...`; the sentence about starting without a token must name the database as required.

## Tests

Infrastructure:

- `Infrastructure/Database/PostgresFixture`: one container `postgres:18` (Testcontainers.PostgreSql) as an xUnit collection fixture, with a method that returns a connection string with a new, unique database name; `MigrateAsync` creates that database. Not an assembly fixture, because that would start Docker for the unit tests as well.
- `Hosting/PenguApplicationFactory : WebApplicationFactory<Program>`: takes the connection string and passes it with `UseSetting("ConnectionStrings:Database", ...)`, which overrides environment variables and user secrets. For tests without a database it can remove `DatabaseMigrationService`; otherwise the start would wait forever.

Unit tests:

| Class | Asserts |
|---|---|
| `Infrastructure/Database/MigrationTests.ModelMatchesMigrations` | `Database.HasPendingModelChanges()` is false on a context with `UseNpgsql()` and no connection; it fails after a model change without a migration *(tried)* |
| `Infrastructure/Database/DatabaseOptionsTests.MissingConnectionStringStopsApplication` | With an empty and with a blank value the start throws `OptionsValidationException` whose message contains `ConnectionStrings__Database` |
| `Infrastructure/Database/DatabaseHealthCheckTests.UnreachableDatabaseIsUnhealthy` | Without the migration service and with a closed port, `/health` answers `503` and `Unhealthy` *(tried)* |
| `Infrastructure/Bot/InteractionModulesTests` (existing) | Same assertion; uses the factory without the migration service, so it still runs without Docker *(tried)* |

Integration tests (`Category=Integration`):

| Class | Asserts |
|---|---|
| `Infrastructure/Database/DatabaseMigrationTests.EmptyDatabaseGetsSchema` | After the start on a new database, the applied migrations equal the migrations of the assembly, which are not empty |
| `...DatabaseMigrationTests.StartWaitsForDatabase` | Own container with a fixed free host port that is not started yet: the start has not completed after the first failed attempt, so the web server does not listen yet; after the container starts, it completes and the schema exists |
| `...DatabaseMigrationTests.WrongPasswordStopsApplication` | The start throws `PostgresException` with `28P01` instead of waiting |
| `Infrastructure/Database/DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy` | Own container: `/health` answers `200`; after stopping the container `503` |
| `Infrastructure/Database/DataProtectionTests.RestartedApplicationReusesKeys` | A first application protects a value and is disposed; a second one on the same database unprotects it, and `DataProtectionKeys` holds the same single key before and after. The check of the table matters: without it, keys in the home directory would let the test pass |
| `Hosting/ApplicationTests` (existing, three tests) | Same assertions, now with a database and the integration trait: rendering a page needs a Data Protection key, so the start page answers `500` without a database *(tried)* |
| `Deployment/ContainerImageTests` (existing) | Same assertions. `ContainerImageFixture` starts a `postgres:18` container on a shared Docker network first and passes `ConnectionStrings__Database` with its network alias; the existing wait for a successful `/health` then proves the start on an empty database |

The integration tests can only run in CI for this run.

## Out of scope

- Validation of the Discord settings and the state for a missing token: #6.
- The entities `Setting`, `Twitch notification`, `Stream` and `Twitch event`: they come with #7 and #8.
- Encrypting the Data Protection keys at rest: it needs a certificate or key from outside the database, and the concept defines no setting for one.

## Open questions

_None._ The maintainer answered both questions of `01-planner.md`.

## Notes

- No criterion already holds, and the issue names no dependency. #6 to #11 build on this one.
- This breaks existing installations on purpose: after the update, the container stops until a database is configured. The pull request should say so.
- The new packages follow from the issue and the concept (EF Core with PostgreSQL, `dotnet-ef`, keys in the database, Testcontainers), so they were not a question; the maintainer was told about them and did not object.
- ASP.NET Core logs one warning when it creates a key, that the key is stored unencrypted. This is expected with keys in the database.
- Stopping the container while it waits for the database ends with a non-zero exit code and a stack trace *(tried)*; it has no further effect.
- The chiseled image may lack the Kerberos library that Npgsql can probe for. This could not be checked here; the container image test in CI shows whether the connection works.
- `postgres:18` is chosen over 19 because 19 has only its first release so far.

## Revision

This plan replaces `01-planner.md`. The maintainer's answers are recorded in `00-lead.md`.

| Answer | Addressed by |
|---|---|
| While the database is not reachable at startup, Pengu waits, retries and does not listen before the schema is complete (option A) | Approach, decisions 3 and 4; criterion 3; `docs/operations.md`; `DatabaseMigrationTests.StartWaitsForDatabase` |
| The migrations folder is marked as generated code in `.editorconfig` (option A) | Approach, "Migration files and the code style"; `AGENTS.md`. The alternative of adapting migrations by hand is dropped |

One detail differs from `01-planner.md`: the `.editorconfig` section names the full folder path instead of `**/Migrations/*.cs`, because that is the form that was tried and it exempts nothing else.

## Follow-up candidates

_None._
