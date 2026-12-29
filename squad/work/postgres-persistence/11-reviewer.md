Role: reviewer
Commit: 4f0a3960abb21243a3664f0233c582c9904f3bf8
Verdict: findings

## Scope

Head `4f0a396`, base `origin/main` `54f83a5`; repair delta against `20e3dd5`. The diff matches `10-implementer.md`, and the repair did not grow beyond its finding. The prompt carried no intended solution, suspected cause or hoped-for verdict.

"Local trial" below means: the built application started with the given connection string against a throwaway PostgreSQL 16 server on port 55432, which is deleted. Port 1 is closed.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 4 | blocking | `src/Pengu/Infrastructure/Database/DatabaseMigrationService.cs`, `MigrateAsync` together with `FindTransientFailure` | With several hosts, a wrong password no longer stops the application when an unreachable host is listed before the reachable one. Local trial: `Host=127.0.0.1:1,127.0.0.1:55432;...;Password=<wrong>`, server running. The application logs `Failed to connect to 127.0.0.1:1` every five seconds, never mentions the password, and was still waiting when it was stopped after 16 seconds. This contradicts "A wrong password ... stops the application" in `docs/operations.md` and decision 4 of the plan. **The repair causes it:** `20e3dd5` with the same input stops on the second attempt with `28P01`, because it skips the host it remembers as unreachable. Now every attempt tries all hosts and fails with an `AggregateException`, of which `FindTransientFailure` sees only the first entry through `InnerException`. | Treat an `AggregateException` as transient only when all its inner exceptions are. Local trial of this in a throwaway copy: the input above stops at once and the log contains `28P01`; a server that starts later is still waited for with the closed port in either position; all 20 tests without Docker pass. Add a test for the mixed failure. |
| 5 | note | `src/Pengu/Infrastructure/Database/DatabaseHealthCheck.cs`, `CanConnectAsync` | The follow-up candidate in `10-implementer.md` is now confirmed. Local trial with `Host=127.0.0.1:55432,127.0.0.1:1`: after the server was back, `/health` answered `503` for about 11 more seconds; with one host it answered `200` on the first request. | Set `HostRecheckSeconds = 0` there as well (not tried). |
| 6 | note | `DatabaseMigrationService.cs`, `StartingAsync` | When all hosts are reachable but none has the role that `Target Session Attributes` asks for, the application stops with `No suitable host was found.` (local trial with `read-write` and a read-only server). If one host is closed, it waits instead. The documentation promises waiting only for a database that is not reachable, so this is not a contradiction. | None needed for this run. |

The reach of finding 4 is as small as that of finding 3: it needs several hosts, one of them down, and a wrong password. The documented setup has one host and is not affected. It is blocking because it is a bug with a concrete input that contradicts the documentation, and new in this round.

## Previous findings

| # | State | Established by |
|---|---|---|
| 1 | closed | See `07-reviewer.md`; its cases still pass |
| 2 | closed | See `09-reviewer.md`; its cases still pass |
| 3 | closed | Local trial: a server started three seconds after the application, with the closed port in either position; one warning, then `/health` answers `200` |

## Further checks

- **Test is effective:** with the production code of `20e3dd5`, the new case of `RefusedConnectionKeepsStartWaiting` fails with a `TimeoutException`, and the case with one host passes.
- **Wrong password, other setups** (local trial): with one host, and with two hosts of which the reachable one is first, the application stops at once with `28P01`.
- **Several hosts, other states** (local trial): `57P03` (server is starting up) from a stand-in server plus a closed port is retried; a database that does not exist is created with the closed port in either position.
- **Passwords:** neither the correct nor a wrong password appeared in the log of any trial of the application's start.
- **`dotnet ef migrations has-pending-model-changes`** works without a connection string and reports no changes.
- **Criteria:** the repair changes none of the results in `05-reviewer.md`. No deviation from the plan is listed; finding 4 is one.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 36 file(s) need formatting. Skipped 2 generated file(s).`
- `dotnet build -c Release --no-incremental`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: `Failed: 0, Passed: 20, Skipped: 0, Total: 20`
- Docker is not available (`docker info` fails), so no integration test ran in this round. CI has to run them, including `ContainerImageTests` and everything against `postgres:18`.

## Follow-up candidates

_None._ The one in `10-implementer.md` is finding 5.
