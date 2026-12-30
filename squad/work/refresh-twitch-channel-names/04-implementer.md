Role: implementer
Commit: e47c2c27371d8fe402c62cd80c6681047cad7974
Verdict: done

This round merges `origin/main` (e2eac56, #17) into the branch. The commit above is the merge commit.

## Changes

| File | What changed | Criterion |
|---|---|---|
| `docs/architecture.md` (conflict) | "Reconciliation" has the text of #17 plus the names; says that deleted notifications are left out | Scope item 2 |
| `docs/concept.md` 6.4 (conflict) | All bullets of #17; the bullet about a changed text or mention also names the changed channel name | Scope item 2 |
| `docs/twitch.md` (conflict) | "until the notification is resumed or deleted" of #17 and the new name of #18 | Scope item 2 |
| `tests/Pengu.Tests/Features/Twitch/TwitchMessageUpdaterTests.cs` (conflict) | `NewNameAppliesToMessage` and the changed `ChangeDuringPreparationIsUsed` of #17 are both kept | Test support |
| `src/Pengu/Features/Twitch/TwitchReconciler.cs` | Only the summary of `RefreshNamesAsync`: not the names of deleted notifications | 1 |
| `tests/Pengu.Tests/Features/Twitch/TwitchReconcilerTests.cs` | New `DeletedNotificationKeepsNames` | 1 |

How the two changes fit together, from reading the merged code:

- Since #17, a deleted notification stays in the table for at least two days, hidden by the query filter in `PenguDbContext`. `RefreshNamesAsync` does not ignore the filter, neither for reading nor for writing. A deleted notification is therefore not requested, and one that is deleted during the request is not changed. The production code needed no change.
- Adding a deleted channel again stores its current names (`TwitchNotificationService.RestoreAsync`); `TwitchNotificationServiceTests` of #17 already covers this with a renamed channel.
- Consequence: when a channel is renamed after its notification was deleted, but before Discord accepted closing the message, the closed message shows the old name. The concept does not mention this case.
- `RefreshNamesAsync` changes only notifications, in single statements, so the lock order that #17 introduced is not affected.
- The new step for deleting old notifications runs before the credentials are read; the names are still the last step.

## Deviations from the plan

One additional test, `DeletedNotificationKeepsNames`, because the plan was written before #17.

## Tests

- New: `TwitchReconcilerTests.DeletedNotificationKeepsNames`. In a scratch copy in which `RefreshNamesAsync` ignored the query filter, it failed (`login1000` expected, `name` found).
- No test of either side was removed or weakened.

## Checks run

In the repository, on the merged tree:

- `reihitsu-format --force` on the changed paths: 0 files changed; `--check`: `0 of 198 file(s) need formatting`
- `dotnet build -c Release`: 0 warnings, 0 errors
- `dotnet ef migrations has-pending-model-changes`: no changes since the last migration
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 267 passed, 0 failed in the last run. The first of five runs had one failure: `EventSubConnectionTests.FramesAreJoined`, see the follow-up candidate. Docker is not available, so the integration tests did not run in the repository itself.

In a scratch copy whose `PostgresFixture` was changed to use a local PostgreSQL 16 (copy and server are removed, nothing of it is committed):

- All tests: 538 passed, 8 failed. The eight need Docker containers of their own and are left to CI: `ContainerImageTests` (5), `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`, `DatabaseMigrationTests.StartWaitsForDatabase`, `PageWidthTests.PagesFitNarrowScreen`.
- 31 test cases around names, deletion and adding again were repeated three times: 31 of 31 passed each time.
- PostgreSQL 18 was not tested.

A PostgreSQL server that this round did not start is running on port 55432 with the data directory `/var/lib/postgresql/review-pg`. It was neither used nor stopped.

## Repairs

_N/A._

## Follow-up candidates

- `EventSubConnectionTests.FramesAreJoined` failed once in five runs of the tests without Docker, while the stub was being disposed: `TwitchServerStub.DisposeAsync` calls `TwitchStubSession.Drop` (line 123), where `DefaultHttpContext.Abort` threw. `Drop` only catches `ObjectDisposedException`; the type of the exception was not captured. The test, `TwitchStubSession` and `DisposeAsync` are changed neither by #17 nor by this run.
