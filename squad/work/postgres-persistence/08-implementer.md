Role: implementer
Commit: e3fe55d
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Database/DatabaseServiceCollectionExtensions.cs` | The validation creates and disposes an `NpgsqlConnection` without opening it, which also checks the hosts and their ports. It skips a blank connection string, which the first validation already reports | Finding 2 |
| `tests/Pengu.Tests/Infrastructure/Database/DatabaseOptionsTests.cs` | Three more cases of `MalformedConnectionStringIsNotRevealed`; `MissingConnectionStringStopsApplication` checks the whole message | Finding 2 |

`docs/architecture.md` and `docs/operations.md` are unchanged; their statements about a malformed connection string now also hold for the host.

## Deviations from the plan

- A connection string without `Host` now stops the application in the validation with the fixed text, as the other malformed ones do, instead of in the migration service.

## Tests

New cases of `DatabaseOptionsTests.MalformedConnectionStringIsNotRevealed` (unit), all failing before the fix:

| Case | Failure before the fix |
|---|---|
| `Host=pengu:secretrest@database` | The exception quotes `secretrest@database` |
| The same as the second of two hosts | The exception quotes `secretrest@database` |
| No `Host` | `ArgumentNullException` instead of `OptionsValidationException`; nothing revealed |

`MissingConnectionStringStopsApplication` now requires exactly the message that the variable is not set. With the new validation alone, a blank value (`" "`) reported both messages; the skip in the validation prevents that.

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 36 files need formatting, 2 generated files skipped.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 19 passed, 0 failed.
- `dotnet ef migrations has-pending-model-changes --project src/Pengu` without a connection string: no changes.
- The built application, started with `Host=pengu:secretrest@database;Database=pengu`, stops with the fixed text, and its output does not contain `secretrest`.
- Docker is not available (`docker info` fails), so no integration test ran in this round.

## Repairs

| Finding | Result |
|---|---|
| 2 of `07-reviewer.md` | `fixed`: see above |

Npgsql accepts some hosts with credentials as host names: `Host=pengu:secretrest@database:5432`, `Host=secretrest@database` and `Host=postgresql://pengu:secretrest@database:5432/pengu`. The application then waits as for any unknown host. Started with each of them for 25 seconds, it logged only `Name or service not known`, without the host. These trials covered a single host, not a list of hosts.

## Follow-up candidates

_None._
