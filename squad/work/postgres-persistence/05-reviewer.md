Role: reviewer
Commit: 65bad63814cc12ee2b13952b3c787415572b57e8
Verdict: pass

## Scope

Head `65bad63`, base `origin/main` `54f83a5`; full review. The head is the implementer's `ad84905` plus two handover commits and a merge of `origin/main`. The merge brings only the changes of #12 to `AGENTS.md` and `docs/concept.md`; they do not touch this change. The diff matches `04-implementer.md`. The prompt carried no intended solution, suspected cause or hoped-for verdict.

"Local trial" below means: a throwaway copy of the head, published or tested against a local PostgreSQL 16 with password authentication. The copy and the servers are deleted.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 1 | note | `src/Pengu/Infrastructure/Database/DatabaseMigrationService.cs`, `StartingAsync` | A password that contains `;` and a later `=` puts a part of itself into the log. Local trial: `...;Password=ab;secretrest=1` stops the application with `Couldn't set secretrest`. The text comes from Npgsql, and `docs/operations.md` already recommends letters and digits only. | None needed for this run; to rule it out, report a connection string that cannot be parsed with a fixed text. |

## Previous findings

_N/A._

## Criteria

| Criterion of #5 | Result |
|---|---|
| Creates the schema in an empty database and starts | Holds. Local trial: database, table and migration history are created, then `/health` and `/` answer `200`. Test: `EmptyDatabaseGetsSchema` |
| Stops without a connection string and names the variable | Holds. Local trial: exit code 134, the log names `ConnectionStrings__Database`. Test: `MissingConnectionStringStopsApplication` |
| `/health` is unhealthy while the database is not reachable | Holds. Local trial: `503` at once for a stopped database, `503` after five seconds for a frozen one, `200` on the first request after a restart; 500 requests with up to 300 at a time all answered `200`. Before the first connection the port is closed, as the maintainer chose (`00-lead.md`). Tests: `UnreachableDatabaseIsUnhealthy`, `StoppedDatabaseIsUnhealthy` |
| Data Protection keys are reused | Holds. Test: `RestartedApplicationReusesKeys` |
| A test fails when model and migrations differ | Holds. Local trial: a changed column length fails `ModelMatchesMigrations`; after the steps in `AGENTS.md` the test passes and the build has no warnings |

## Further checks

- **Waiting at startup** (local trial): unknown host name, a connection that is closed or reset after it is accepted, and `57P03` (server is starting up) are retried every five seconds. A wrong password and a malformed connection string stop the application at once.
- **Kerberos library:** with `libgssapi_krb5.so.2` made unloadable, the published application still connected, migrated and started. This is not the chiseled image itself.
- **Tests detect the behavior** (local trial): without `PersistKeysToDbContext`, `RestartedApplicationReusesKeys` fails; without the registered check, `UnreachableDatabaseIsUnhealthy` fails; with the transient condition inverted, `RefusedConnectionKeepsStartWaiting`, `StartWaitsForDatabase` and `WrongPasswordStopsApplication` fail.
- **Plan:** followed; the four deviations are listed in `04-implementer.md` and justified. No existing assertion was weakened or removed; `HealthEndpointIsHealthy` moved to `HealthEndpointTests`.
- **Documentation:** agrees with the code and with concept 3, 4.1 and 8. The Compose example passes `docker compose config`. The dump, drop, create and restore commands worked in the local trial, without Docker.
- **Hygiene:** no `TODO`, issue number or leftover debug code in `src` and `tests`; the Design package is not in the publish output.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 36 file(s) need formatting. Skipped 2 generated file(s).`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: `Failed: 0, Passed: 13, Skipped: 0, Total: 13`; 12 further runs in the copy gave the same result.
- Docker is not available (`docker info` fails), so no integration test ran in its real form. In the copy, with the PostgreSQL containers replaced by local server processes, all tests except `ContainerImageTests` ran: 19 passed, in each of 40 consecutive runs. Before that, one of 15 runs had 5 failures. I did not read their messages; the replacement reused data directories by port number at that time, and no failure occurred after that was fixed.
- Not run by anyone in this run: `ContainerImageTests` with the changed fixture, and anything against `postgres:18`. CI has to show both.

## Follow-up candidates

_None._
