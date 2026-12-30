Role: implementer
Commit: 5bde64490072a2206be26e05739ff07a822d07e5
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Features/Twitch/Api/TwitchApiClient.cs` | New `GetUsersAsync`, reads users by ID with at most 100 per request | 1 |
| `src/Pengu/Features/Twitch/TwitchReconciler.cs` | New last step `RefreshNamesAsync` through `RunStepAsync`; writes only `Login` and `DisplayName` of notifications whose user is in the answer and whose names differ; class summary | 1, 2, 3 |
| `docs/concept.md` 6.2 and 6.4, `docs/architecture.md`, `docs/twitch.md` | Behavior after a rename, as listed in the plan | Scope item 2 |
| `tests/Pengu.Tests/Features/Twitch/TwitchServerStub.cs` | `users` answers `id`, and `400` for none or more than 100 values; `AddUser` with a known ID is a rename | Test support |

Notes of the plan review:

- #1: `FailedNameRefreshDoesNotStopOtherSteps` also asserts the warning that `RunStepAsync` logs for the step.
- #2: the concept says that a failure to read the names does not prevent the other steps, not that it has no effect.

## Deviations from the plan

_None._

## Tests

New: `TwitchApiClientTests.UsersAreFoundById`, `NotificationPagesTests.RenamedChannelIsShownWithNewName`, `TwitchReconcilerTests.MissingChannelKeepsNames`, `TwitchReconcilerTests.FailedNameRefreshDoesNotStopOtherSteps` (two cases), `TwitchMessageUpdaterTests.NewNameAppliesToMessage`.

Changed: `EventSubServiceTests.SessionIsAssignedAfterWelcome` also filters `UsersRequest`, as planned.

The tests were written together with the production code, not run before it. Afterwards the call of the new step was removed in a scratch copy: all five integration cases failed (old names, or "The names were not requested."). `UsersAreFoundById` does not depend on the step and passed.

## Checks run

In the repository:

- `dotnet tool run reihitsu-format --force -- <changed C# files>`: `Formatted 0 of 8 file(s)`; `--check`: `0 of 197 file(s) need formatting`
- `dotnet build -c Release`: 0 warnings, 0 errors
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 267 passed, 0 failed. Docker is not available, so the integration tests did not run in the repository itself.

Additionally in a scratch copy, whose `PostgresFixture` was changed to use a local PostgreSQL 16 instead of the `postgres:18` container (copy and server are removed, nothing of it is committed):

- All tests: 518 passed, 9 failed. All new tests passed.
- Eight failures need Docker containers of their own: `ContainerImageTests` (5), `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`, `DatabaseMigrationTests.StartWaitsForDatabase`, `PageWidthTests.PagesFitNarrowScreen`.
- `DatabaseMigrationTests.WrongPasswordStopsApplication` failed because no exception of the expected type was thrown; the local server was set up with `trust` authentication, which accepts every password.
- These nine have no result here and are left to CI, as is everything on PostgreSQL 18.
- The new tests and `SessionIsAssignedAfterWelcome` were repeated five times: 7 of 7 passed each time.

## Repairs

_N/A._

## Follow-up candidates

_None._
