Role: reviewer
Commit: f56912d991a497a908a925ba03e4f4763f33dca4
Verdict: pass

## Scope

Full review of head f56912d991a497a908a925ba03e4f4763f33dca4 against `origin/main` e2eac56, which is an ancestor of the head. The diff matches `03-implementer.md` and `04-implementer.md`. No earlier review of this run has a verdict.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 1 | note | `docs/architecture.md`, bullet "Reconciliation" | The sentences about the names stand between the first sentence and "It runs on startup, ...". "It" now follows a sentence about adding a deleted channel again and no longer clearly refers to `TwitchReconciler` | Move the sentences about the names to the end of the bullet, or begin the following one with "The reconciliation runs on startup" |

## Previous findings

_N/A._

## Criteria

| Criterion | Holds in the code | Proved by |
|---|---|---|
| The list, the overview and the link show the new name by themselves | `RefreshNamesAsync` runs with every reconciliation, also for paused notifications; the pages and the message read both columns from the notification | `RenamedChannelIsShownWithNewName`, `NewNameAppliesToMessage`, `MissingChannelKeepsNames` (paused), `UsersAreFoundById` |
| A channel that Twitch no longer returns keeps its names and does not affect others | Only notifications whose user is in the answer are changed, one statement each | `MissingChannelKeepsNames` |
| A failed refresh does not prevent the rest | Last step, through `RunStepAsync` | `FailedNameRefreshDoesNotStopOtherSteps` (503 and 403) |

Also checked without a finding:

- Interaction with #17: the query filter applies to the read and to the write, so deleted notifications are neither requested nor changed; `RestoreAsync` stores the current names when a channel is added again. The merge kept the changes of #17 in the conflicting files.
- Concurrency: only the two name columns are written, filtered by the ID, so an edit, a pause or a deletion in the web interface at the same time is kept.
- Only `TwitchUserId` has a unique index, so channels that swap names do not conflict. The model is unchanged, so no migration is needed.
- The one deviation from the plan, `DeletedNotificationKeepsNames`, is listed and justified.
- The additional filter in `SessionIsAssignedAfterWelcome` does not weaken its subject, the order of token, conduit and connection. No test was removed or skipped.

## Checks run

In the repository:

- `dotnet tool run reihitsu-format --check`: `0 of 198 file(s) need formatting`
- `dotnet build -c Release`: 0 warnings, 0 errors
- `dotnet test -c Release --no-build --filter "Category!=Integration"`: 267 passed, 0 failed. Docker is not available, so the integration tests did not run in the repository itself.

In a scratch copy whose `PostgresFixture` was changed to use an own local PostgreSQL 16 with password authentication (copy and server are removed, nothing of it is committed):

- All tests: 538 passed, 8 failed. The eight start Docker containers of their own and have no result here: `ContainerImageTests` (5), `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`, `DatabaseMigrationTests.StartWaitsForDatabase`, `PageWidthTests.PagesFitNarrowScreen`. They are left to CI, as is PostgreSQL 18.
- The new tests, `RenamedChannelCountsAsConfigured` and `SessionIsAssignedAfterWelcome` were repeated five times: 9 of 9 passed each time.
- The same nine cases with a changed `TwitchReconciler`:

| Change | Failing tests |
|---|---|
| Step removed | `NewNameAppliesToMessage`, `RenamedChannelIsShownWithNewName`, `DeletedNotificationKeepsNames`, `MissingChannelKeepsNames`, `FailedNameRefreshDoesNotStopOtherSteps` (2) |
| Step called without `RunStepAsync` | `FailedNameRefreshDoesNotStopOtherSteps` (2) |
| Paused notifications left out | `MissingChannelKeepsNames` |
| Deleted notifications included | `DeletedNotificationKeepsNames` |

## Follow-up candidates

- `EventSubConnectionTests.FramesAreJoined`, as described in `04-implementer.md`. It did not fail in the two runs of this review that contained it. `TwitchStubSession.Drop` only catches `ObjectDisposedException`; neither the test nor the class is changed by this run.
