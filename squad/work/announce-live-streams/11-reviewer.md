Role: reviewer
Commit: 29f98e27728cf6cca28f2318f1443ec8904637ef
Verdict: pass

## Scope

Repair delta of #10 against `6a069a79e7e149f89ed430682a61f475ee76a354`: head `29f98e27728cf6cca28f2318f1443ec8904637ef`, base `27dcb2ee9b0ec787abe21ca376f4896612883356` (`origin/main`). The checkout is this head, and the delta is what `10-implementer.md` describes. It did not grow beyond findings 16 to 19. The code it reaches was read as well: `ServerMessageSender`, `TwitchImageService`, `TwitchMessageBuilder`, `TwitchStreamRecorder` and the loop of `TwitchEventService`.

## Findings

| # | Severity | Location | What goes wrong | Suggestion |
|---|---|---|---|---|

_None._

## Previous findings

| # | State | Reason |
|---|---|---|
| 16 | closed | The placeholder of the stub always answers with `200`. With `AllowAutoRedirect = true`, `PlaceholderIsNotUsed` and `MissingImagesDoNotPreventMessage` fail |
| 17 | closed | The notification is read at the beginning of each announcement and again after the requests to Twitch; channel, mention, text and allowed mentions all come from the second read. The rest of the window, between this read and the request to Discord, contains only the claim |
| 18 | closed | `ExceptionDoesNotAffectOtherNotifications` fails when the `catch` is ineffective |
| 19 | closed | `docs/twitch.md` names the limit and agrees with concept 6.4 |

## Criteria

Criteria 1 to 8 hold in the code and are proved by tests; the gap at criterion 5 is closed. The deviation listed in `10-implementer.md` (the notification is read twice per announcement instead of once per pass) is justified by finding 17.

## Checks run

In the repository:

| Command | Result |
|---|---|
| `dotnet tool run reihitsu-format --check` | `0 of 192 file(s) need formatting.` |
| `dotnet build -c Release` | `0 Warning(s), 0 Error(s)` |
| `dotnet test -c Release --no-build --filter "Category!=Integration"` | `Failed: 0, Passed: 249` |
| `dotnet ef migrations has-pending-model-changes --project src/Pengu` | `No changes have been made to the model since the last migration.` |

Docker is not available, so the integration tests did not run in their real setup. As a substitute they ran in a fresh copy of the head outside the repository, with `PostgresFixture` connected to a local PostgreSQL 16 with password check:

- Everything except the namespace `Deployment`, `PageWidthTests` and `DatabaseHealthCheckTests`: `Failed: 1, Passed: 468`. The failed one is `DatabaseMigrationTests.StartWaitsForDatabase` with `DockerUnavailableException`.
- `TwitchAnnouncerTests` passed five more times in a row (44 tests each).
- Not run: `Deployment`, `PageWidthTests`, `DatabaseHealthCheckTests` (they need Docker). CI has to confirm these and PostgreSQL 18.

Changes made in the copy to check the tests; `TwitchAnnouncerTests` and `TwitchImageServiceTests` ran twice for each, with the same result:

| Change | Failing tests |
|---|---|
| Notifications read once per pass instead of at the beginning of each announcement | `ChangeDuringEarlierAnnouncementIsUsed` |
| No second read before the message is built | `ChangeDuringPreparationIsUsed` |
| `catch` in the loop of `AnnounceAsync` ineffective | `ExceptionDoesNotAffectOtherNotifications` |
| `AllowAutoRedirect = true` | `PlaceholderIsNotUsed`, `MissingImagesDoNotPreventMessage` |

Still not verifiable here, as the plan says: that external images need no *Embed Links* permission. A test message on a real server confirms it.

## Follow-up candidates

_None._
