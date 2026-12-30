Role: implementer
Commit: 96a3b1db394c9672d3960e87190967c757f5b00f
Verdict: done

Repair round 1 for #10: finding 16 and notes 17, 18 and 19 of `09-reviewer.md`.

## Changes

| File | What changed | Criterion |
|---|---|---|
| `tests/Pengu.Tests/Features/Twitch/TwitchServerStub.cs` | The placeholder path always answers with `200` | 5 |
| `src/Pengu/Features/Twitch/TwitchAnnouncer.cs` | The pass selects only the streams; the notification is read at the beginning of each announcement and again right before the message is built. A notification that is deleted meanwhile means skip. New private `FindNotificationAsync`, also used by `SendTestAsync` | 1, 2 |
| `tests/Pengu.Tests/Features/Twitch/TwitchAnnouncerTests.cs` | Three new tests and the helper `StartTwoStreamsAsync` | 1, 2, 5, 7 |
| `docs/architecture.md` | The notification is read again before the message is built | |
| `docs/twitch.md` | Limit of 15 minutes for discovered streams while Discord is not reachable | 3 |

## Deviations from the plan

- The plan reads the notifications once per pass; they are now read twice per announcement (finding 17). No change of the approach, the data model or the Discord surface.

## Tests

- `TwitchAnnouncerTests.ChangeDuringPreparationIsUsed`: mention, text and Discord channel change during the request for the preview image. Before the fix it failed, because the message went to the previous channel.
- `TwitchAnnouncerTests.ChangeDuringEarlierAnnouncementIsUsed`: during the announcement of the first stream, the second notification gets another Discord channel and its previous one is deleted. Before the fix it failed with `Not reached in time: 2 messages`: the second announcement was rejected for good because of the previous channel. The review did not name this effect.
- `TwitchAnnouncerTests.ExceptionDoesNotAffectOtherNotifications`: claiming the first stream throws on every pass, and the second stream is still announced. It covers existing behavior, so it passed without a change of the production code.

Checked in a copy with deliberately broken code:

| Change | Result |
|---|---|
| `AllowAutoRedirect = true` | `PlaceholderIsNotUsed` and `MissingImagesDoNotPreventMessage` fail |
| `catch` in the loop of `AnnounceAsync` ineffective | `ExceptionDoesNotAffectOtherNotifications` fails |

## Checks run

In the repository:

| Command | Result |
|---|---|
| `dotnet tool run reihitsu-format --check` | `0 of 192 file(s) need formatting.` |
| `dotnet build -c Release` | `0 Warning(s), 0 Error(s)` |
| `dotnet test -c Release --no-build --filter "Category!=Integration"` | `Failed: 0, Passed: 249` |

Docker is not available, so the integration tests did not run in their real setup. As a substitute they ran in a copy outside the repository, with `PostgresFixture` connected to a local PostgreSQL 16 with password check:

- Everything except the namespace `Deployment`, `PageWidthTests` and `DatabaseHealthCheckTests`: `Failed: 1, Passed: 468`. The failed one is `DatabaseMigrationTests.StartWaitsForDatabase`, with `DockerUnavailableException`.
- `TwitchAnnouncerTests` passed three more times in a row.
- Not run: `Deployment`, `PageWidthTests`, `DatabaseHealthCheckTests` (they need Docker). CI has to confirm these and PostgreSQL 18.

## Repairs

| # | State | How |
|---|---|---|
| 16 | fixed | The stub answers the placeholder path with `200` regardless of `HasPreview` and `HasBoxArt`; both tests now fail when the client follows redirects |
| 17 | fixed | The notification is read again right before the message is built. A change that is saved between this read and the request to Discord still does not apply; no request to Twitch and no other announcement lies in between |
| 18 | fixed | New test `ExceptionDoesNotAffectOtherNotifications` |
| 19 | fixed | `docs/twitch.md` names the limit at the first exception |

## Follow-up candidates

_None._
