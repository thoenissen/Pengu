Role: reviewer
Commit: 20e3dd5f7b312170d3cd75ddba0ddebc03be9830
Verdict: findings

## Scope

Head `20e3dd5`, base `origin/main` `54f83a5`; repair delta against `ff10dd3`. The diff matches `08-implementer.md`, and the repair did not grow beyond its finding. The prompt carried no intended solution, suspected cause or hoped-for verdict.

"Local trial" below means: the built head started with the given connection string, where needed against a throwaway PostgreSQL 16 server, which is deleted.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 3 | blocking | `src/Pengu/Infrastructure/Database/DatabaseMigrationService.cs`, `FindTransientFailure` and `StartingAsync` | With more than one host in the connection string, the application stops instead of waiting for the database. Local trial: `Host=127.0.0.1:55432,127.0.0.1:1;Database=b;Username=pengu;Password=...`, server on port 55432 started three seconds after the application. The first attempt logs the warning; the second, two seconds after the server came up, ends the application with `NpgsqlException: No suitable host was found.` and exit code 134. The exception is not transient and has no inner exception. This contradicts the issue's scope ("with retries while the database is not reachable yet") and "While the database is not reachable, Pengu waits" in `docs/operations.md`. | Keep an attempt from depending on the host states of the previous one, and add a test like `RefusedConnectionKeepsStartWaiting` with two closed ports; it needs no Docker. Local trial: with `Host Recheck Seconds=0` in the connection string, the same setup waits through two failed attempts and then starts. `dotnet ef` must still work without a connection string. |

Finding 3 is not caused by the repair; the code is unchanged since the first review, which did not try several hosts. It is blocking because it is a bug in this change with a concrete input. Its reach is small: the documented setup has one host and is not affected, and with `restart: unless-stopped` Docker starts the container again. With several hosts of which one is reachable from the start, the application starts normally.

## Previous findings

| # | State | Established by |
|---|---|---|
| 1 | closed | See `07-reviewer.md`; its cases still pass |
| 2 | closed | Local trial: `Host=pengu:secretrest@database`, the same as second of two hosts, and a whole URL as connection string stop with the fixed text that names the variable; the log does not contain `secretrest` |

## Further checks

- **Tests are effective:** with the validation of `ff10dd3` in a throwaway copy, the three new cases fail for the reasons `08-implementer.md` gives.
- **Hosts with credentials that Npgsql accepts** (local trial): also in a list of hosts, which `08-implementer.md` had not tried, and with a numeric password (`Host=pengu:123456`), the log never contains them.
- **Blank connection string:** reports only that the variable is not set.
- **Valid connection string** (local trial): with one host, the application waits for a server that starts later, then `/health` answers `200`. The log contains neither the correct nor a wrong password; a wrong one stops the application with `28P01`.
- **`dotnet ef migrations has-pending-model-changes`** works without a connection string and reports no changes.
- **Criteria and documentation:** apart from finding 3, the results in `05-reviewer.md` still hold. The deviation is listed and justified; the sentence in `docs/architecture.md` that finding 2 made wrong now holds.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 36 file(s) need formatting. Skipped 2 generated file(s).`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: `Failed: 0, Passed: 19, Skipped: 0, Total: 19`
- Docker is not available (`docker info` fails), so no integration test ran in this round. CI has to run them, including `ContainerImageTests` and everything against `postgres:18`.

## Follow-up candidates

_None._
