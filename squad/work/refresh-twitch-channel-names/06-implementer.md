Role: implementer
Commit: 5739a4dbdc7ad2397292b0aaf952c8e5357d289c
Verdict: done

This round covers the test diagnostics the maintainer asked for and finding 1 of `05-reviewer.md`. No production code changed.

## Changes

| File | What changed | Criterion |
|---|---|---|
| `tests/Pengu.Tests/Features/Twitch/TwitchServerStub.cs` | New `Report` writes an exception (type, message, stack trace) and the state of the stub to the output of the test. `DisposeAsync` calls it when it fails, adds the state from before disposal, and rethrows | Diagnostics |
| `tests/Pengu.Tests/Features/Twitch/TwitchServerStub.cs` | The abort of a session comes from `IHttpRequestLifetimeFeature`, taken while the request runs, instead of `HttpContext.Abort` | Cause below |
| `tests/Pengu.Tests/Features/Twitch/TwitchStubSession.cs` | New `LossReason` (the exception `ReadAsync` used to drop) and `Describe`. `Drop` no longer catches `ObjectDisposedException` | Diagnostics, cause below |
| `tests/Pengu.Tests/Features/Twitch/EventSubConnectionTests.cs` | `FramesAreJoined` reports an exception of its own and rethrows it, because an exception during disposal would replace it | Diagnostics |
| `docs/architecture.md` | "It runs on startup" is now "The reconciliation runs on startup" | Finding 1 |

The disposal diagnostics apply to every test that uses the stub; the report of the test body only to `FramesAreJoined`.

### Cause of the failure

`HttpContext.Abort` is not safe while the request ends on another thread. The client disconnects at the end of the test, so the stub's request can end just as `DisposeAsync` drops the session. `Abort` then usually throws `ObjectDisposedException`, which was caught, and rarely `NullReferenceException`, which was not.

Evidence, from a temporary test in a scratch copy that dropped sessions at a random moment after the client had disconnected (32,000 drops per run):

- Before the change, the six runs that completed each had a few `NullReferenceException` (8 and 11 in the first two), thrown in or below `DefaultHttpContext.Abort`, called by `TwitchStubSession.Drop`. That is the location recorded in `04-implementer.md`. One further run stopped early at an `ObjectDisposedException`, because the scratch copy let that type through.
- After the change, six runs with 192,000 drops had no exception of any type, without the catch.

Limits: the type of the original exception was never captured, so its identity with this one is inferred from the matching location. `FramesAreJoined` itself did not fail in 60,000 repetitions of the unchanged code.

## Deviations from the plan

The plan does not cover this round.

## Tests

- No new permanent test. The race needs thousands of attempts, so the reproduction stayed temporary.
- No test was weakened or removed.

The diagnostics were checked with failures provoked in the scratch copy. To force the disposal failure, the abort threw and `DisposeAsync` also dropped sessions that had ended:

| Provoked | Result of `dotnet test` |
|---|---|
| Disposal | Test fails with the original exception; "Standard Output Messages" has type, message, stack trace, and the state before and after |
| Test body | Test fails; the output has the assertion and the state |
| Both | Test fails with the disposal exception; the output has both |

For the disposal case, the report was also in the `trx` file, which CI writes with the same logger. The `GitHubActions` annotation has only the exception's type and message; the report is in the console log.

## Checks run

- `dotnet tool run reihitsu-format --check`: `0 of 198 file(s) need formatting`
- `dotnet build -c Release`: 0 warnings, 0 errors
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 267 passed, 0 failed, three times

Docker is not available, so the integration tests did not run. Many of them use the changed stub, and they were not run against a local PostgreSQL either; they are left to CI. The PostgreSQL server on port 55432 was not touched.

## Repairs

- Finding 1 of `05-reviewer.md`: fixed, with the second suggested wording.

## Follow-up candidates

_None._
