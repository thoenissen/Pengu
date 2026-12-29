Role: implementer
Commit: 5c147d3
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Infrastructure/Database/DatabaseMigrationService.cs` | Every attempt uses the configured connection string with `Host Recheck Seconds=0`, so it tries all hosts again. Only the migration uses this value; the other connections keep the configured one | Finding 3 |
| `tests/Pengu.Tests/Infrastructure/Database/DatabaseMigrationServiceTests.cs` | `RefusedConnectionKeepsStartWaiting` also runs with two closed ports | Finding 3 |

The documentation is unchanged; "While the database is not reachable, Pengu waits" now also holds for several hosts.

## Deviations from the plan

_None._

## Tests

`DatabaseMigrationServiceTests.RefusedConnectionKeepsStartWaiting` (unit) with `Host=127.0.0.1:1,127.0.0.1:2`: before the fix it failed with a `TimeoutException` while waiting for a warning. The case with one host passed before and after.

## Checks run

- `dotnet tool run reihitsu-format --check`: 0 of 36 files need formatting, 2 generated files skipped.
- `dotnet build -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 20 passed, 0 failed.
- `dotnet ef migrations has-pending-model-changes --project src/Pengu` without a connection string: no changes.
- Docker is not available (last checked in `08-implementer.md`), so no integration test ran in this round.

The built application against a temporary PostgreSQL server on port 55432, started after the application, and a closed port 1:

| Connection string | Server started after | Result |
|---|---|---|
| Server first, closed port second | 8 s | Two warnings, then `/health` answers `200` |
| Closed port first, server second | 8 s | Two warnings, then `/health` answers `200` |
| Only the server | 3 s | One warning, then `/health` answers `200` |
| Server and closed port, wrong password | 3 s | One warning, then the application stops with exit code 134 |

## Repairs

| Finding | Result |
|---|---|
| 3 of `09-reviewer.md` | `fixed`: see above |

Not tried: several hosts together with `Target Session Attributes`, when servers are reachable but none has the requested role.

## Follow-up candidates

- `DatabaseHealthCheck` keeps the configured `Host Recheck Seconds` (Npgsql default: 10). With several hosts, `/health` may therefore still answer `503` for up to that time after the database is back. This follows from the cause of finding 3 and was not tried; one host is not affected.
