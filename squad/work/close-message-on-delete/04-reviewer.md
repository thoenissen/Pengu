Role: reviewer
Commit: 02c029468e2b3165d274958c6eb30e06ad85fcdf
Verdict: pass

## Scope

Full review of #17. Head `02c029468e2b3165d274958c6eb30e06ad85fcdf`, diff against `origin/main` (`git diff origin/main...HEAD`). The diff is what `03-implementer.md` describes.

## Findings

No blocking findings.

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|
| 1 | note | `docs/architecture.md`, *Reconciliation* | The new sentence about removing deleted notifications stands between the sentences that list when the reconciliation runs. The following "It also runs five minutes after every start event" is now cut off from them. | Move the new sentence to the end of the bullet. |

## Previous findings

_N/A._

## Checks run

In the repository:

- `dotnet tool run reihitsu-format --check`: `0 of 198 file(s) need formatting.`
- `dotnet build -c Release`: `0 Warning(s)`, `0 Error(s)`
- `dotnet test -c Release --filter "Category!=Integration"`: `Failed: 0, Passed: 266, Total: 266`. `docker info` fails, so the integration tests did not run in the repository itself.

In a copy outside the repository, whose `PostgresFixture` used a local PostgreSQL 16 instead of the container `postgres:18`; the copy is deleted:

- `dotnet test -c Release`: `Failed: 8, Passed: 531, Total: 539`. All tests of `Features/Twitch` passed. The eight failures are the tests that start containers themselves: `ContainerImageTests` (5), `StoppedDatabaseIsUnhealthy`, `PagesFitNarrowScreen`, `StartWaitsForDatabase`. They have no result here; CI runs them. `WrongPasswordStopsApplication`, which failed for the implementer, passed with a server that checks passwords.
- Changes that remove one part of the behavior, each run against the new and changed tests:

| Removed | Failing tests |
|---|---|
| Ending the records of deleted notifications | `DeletedNotificationClosesMessage` (both cases; only this test was run to its end) |
| Reading deleted notifications in the updater | 11 cases, among them `ReaddedChannelIsNotAnnouncedAgain` (all four) and `DeletionDuringAnnouncementClosesMessage` |
| Keeping a notification while its message is live | `DeletionDuringOutageClosesMessage` |
| Setting the deadline when the channel is added again | `ReaddingDuringAnnouncementSetsDeadline`, `ReaddedChannelFollowsRuleForDiscoveredStreams` (16 minutes) |
| Clearing `GivenUpNotificationId` | `ReaddingReplacesValues` |
| Two days of retention (one day instead) | `DeletedNotificationIsRemovedAfterTwoDays` (both cases) |

- Five temporary scenarios, not committed, all passed:
  - Adding the channel again after a rejected closing makes the message live again.
  - 25 quick deletions and additions during a stream leave one message and one live record.
  - A restart with a new Twitch ID within ten minutes, while the notification is deleted, continues the message.
  - Adding the channel again after the stream ended causes no edit and no message.
  - A new stream three hours later is announced as a new one.

By reading:

- **Criteria**: the first three hold in the code and are proved by the tests above; the concept describes the behavior in 6.1, 6.3, 6.4 and 8. The exception, a rejected closing, is documented and was told to the maintainer.
- **Plan**: the three deviations are listed in the handover. The one that changes behavior (deadline also in state `Sending`) is justified and tested.
- **Queries**: every use of `TwitchNotifications` in `src` was checked. Only restoring, closing and removing ignore the filter.
- **Concurrency**: restoring, storing results and the final removal lock the notification before its records. Only the single loop of `TwitchEventService` ends or continues records.
- **Conventions**: migration present, no new setting, environment variable, intent, permission or dependency; no test skipped or weakened. `DeletingRemovesRecordedStreams` was replaced because the plan keeps the records.

## Follow-up candidates

_None._
