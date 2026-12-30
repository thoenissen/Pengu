Role: implementer
Commit: d3e7982f99f48a0f2a93a812877b0b11cb4432af
Verdict: done

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Features/Twitch/TwitchNotification.cs`, `src/Pengu/Infrastructure/Database/PenguDbContext.cs`, migration `AddTwitchNotificationDeletion` | `DeletedAt` and the query filter that hides deleted notifications | 1, 2 |
| `TwitchNotificationService.cs` | `DeleteAsync` sets `DeletedAt`; `AddAsync` restores a deleted notification in one transaction (`RestoreAsync`) | 2, 3 |
| `TwitchMessageUpdater.cs` | Ends the live records of deleted notifications first; reads deleted notifications to close their messages; skips an edit of a live record when the notification was deleted meanwhile | 1, 3 |
| `TwitchReconciler.cs`, `TwitchOptions.cs` | Removal of deleted notifications after `DeletionRetention` (two days), except while a message still has to be closed | 1, 2 |
| `Notifications.razor` | Confirmation text | 1 |
| `TwitchAnnouncer.cs`, `TwitchStream.cs`, `TwitchEvent.cs`, `TwitchStreamRecorder.cs` | Comments only (note 4 of the plan review) | - |
| `docs/concept.md` | 6.1, 6.3, 6.4 and 8, including note 3 of the plan review | 4 |
| `docs/twitch.md`, `docs/architecture.md` | As planned | 4 |

Notes 1 to 4 of `02-plan-reviewer.md` are applied.

## Deviations from the plan

- Adding a channel again sets the deadline also for a record in state `Sending`, not only `Pending`. Otherwise a request that runs during deleting and adding, and then fails temporarily, returns to `Pending` without a deadline and escapes the 15-minute rule. Additional test: `ReaddingDuringAnnouncementSetsDeadline`.
- The page-like helpers in `TwitchApplication` are `SubmitNotificationAsync` and `DeleteNotificationAsync`, because `AddNotificationAsync` exists there already.
- `docs/concept.md` 8 also mentions the deletion for the empty end of a stream and for the notification of a given-up event.

## Tests

Reproductions, run with the production code of `3828c2c`:

- `DeletedNotificationClosesMessage` (active, paused): `Not reached in time: 1 changes`.
- The previous version of `ReaddedChannelIsNotAnnouncedAgain` with 5 instead of 16 minutes, processed event: `Expected: 1, Actual: 2` messages.

New:

- `TwitchMessageUpdaterTests`: `DeletedNotificationClosesMessage`, `ReaddedChannelContinuesMessage`, `EndBeforeDeletionIsShown`, `DeletionDuringOutageClosesMessage`, `RejectedClosingAfterDeletionIsFinal`
- `TwitchAnnouncerTests`: `ReaddedChannelFollowsRuleForDiscoveredStreams`, `ReaddingDuringAnnouncementSetsDeadline`, `DeletionDuringAnnouncementClosesMessage`
- `TwitchNotificationServiceTests`: `ReaddingReplacesValues`
- `TwitchReconcilerTests`: `DeletedNotificationIsRemovedAfterTwoDays`

Changed:

- `ReaddedChannelIsNotAnnouncedAgain`: 5 and 16 minutes, counted from the announcement; waits for the closing and the continuation
- `ChangeDuringPreparationIsUsed` (updater), `ConditionsAreCheckedAgainBeforeSending`: case `deletion`
- `SimultaneousAddsStoreOneNotification`: case of a deleted channel, in which the calls meet at the update that restores it
- `DeletingRemovesRecordedStreams` is now `DeletingHidesNotification`, because the records are kept by design
- `LiveChannelsAreListed`: a deleted notification
- `DeletingAsksForConfirmation`: the new text

## Checks run

In the repository:

- `dotnet tool run reihitsu-format --check`: `0 of 198 file(s) need formatting.`
- `dotnet build -c Release`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --filter "Category!=Integration"`: `Failed: 0, Passed: 266, Total: 266`. `docker info` fails, so the integration tests did not run in the repository itself.

In a copy outside the repository, whose `PostgresFixture` used a local PostgreSQL 16 instead of the container (the project uses the image `postgres:18`); nothing of this is committed:

- `dotnet test -c Release`: `Failed: 9, Passed: 530, Total: 539`. All tests of `Features/Twitch` passed.
  - Eight failures are `Failed to connect to Docker endpoint`: `ContainerImageTests` (5), `StoppedDatabaseIsUnhealthy`, `PagesFitNarrowScreen`, `StartWaitsForDatabase`.
  - `WrongPasswordStopsApplication` fails, because the local server was set up to accept every password.
  - These nine tests therefore have no result here; CI runs them.
- All new and changed tests, selected with some others by name filters, ran four more times: 36 of 36 passed each time.
- Without the state `Sending` in `RestoreAsync`, `ReaddingDuringAnnouncementSetsDeadline` fails. Without the check of `DeletedAt` after the image requests, `ChangeDuringPreparationIsUsed(deletion)` fails.

## Repairs

_N/A._

## Follow-up candidates

_None._
