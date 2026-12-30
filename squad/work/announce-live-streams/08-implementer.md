Role: implementer
Commit: 4b5042425e915948ec0e5140569d906fafbb1630
Verdict: done

Implements `06-planner.md` for #10, with notes 13 and 14 of `07-plan-reviewer.md`.

## Changes

| File | What changed | Criterion |
|---|---|---|
| `src/Pengu/Features/Twitch/TwitchAnnouncer.cs` (new) | Announces the due streams, confirms late ones at Twitch, claims before the request, stores the outcome; sends test messages. The claim checks every condition again, including the deadline (note 13) | 1, 3, 4, 6, 7 |
| `src/Pengu/Features/Twitch/TwitchEventService.cs` | Third step of the loop with its own retry time; reconciliation after every processed start event; an event that is given up stores its notification | 1, 3, 8 |
| `src/Pengu/Features/Twitch/TwitchStreamRecorder.cs` | Sets state and deadline from the origin of the start | 1, 3 |
| `src/Pengu/Features/Twitch/TwitchStream.cs`, `TwitchEvent.cs`, `TwitchAnnouncementState.cs` (new), migration `AddTwitchAnnouncement` | Three columns: `Announcement`, `AnnouncementDeadline`, `GivenUpNotificationId` | 1, 3 |
| `src/Pengu/Features/Twitch/TwitchMessageBuilder.cs`, `TwitchMessageContent.cs` (new), `TwitchAnnouncementText.cs` | Components, allowed mentions, placeholders, escaping, cutting | 2, 5, 6 |
| `src/Pengu/Features/Twitch/TwitchImageService.cs`, `Api/TwitchGame.cs` (new), `Api/TwitchApiClient.cs` | Box art and preview image, `null` when there is none | 5 |
| `src/Pengu/Features/Twitch/Notifications.razor(.cs)` | Button *Send test message*, last error | 6, 7 |
| `src/Pengu/Features/Twitch/TwitchOptions.cs`, `TwitchServiceCollectionExtensions.cs` | Times, address of the preview images, registrations, HTTP client without redirects | 3, 5 |
| `src/Pengu/Infrastructure/Bot/ServerMessageSender.cs`, `ServerMessageResult.cs`, `ServerMessageStatus.cs` (new), `DiscordRequestOptions.cs`, `BotServiceCollectionExtensions.cs` | Sends a message with one request and classifies the outcome | 1, 2, 7 |
| `docs/concept.md` (6.2 to 6.5, 8), `docs/discord.md`, `docs/twitch.md`, `docs/architecture.md`, `docs/operations.md` (note 14) | As listed in the plan | all |

## Deviations from the plan

- `TwitchImageServiceTests` carries `Category=Integration`, because looking up a box art reads the credentials from the database.
- `SendTestAsync` calls `CheckChannel` first, so without a connection to Discord nothing is requested from Twitch. The result is the same as that of `SendAsync`.
- `ServerMessageResult` also holds the channel ID.
- The added concept text for 6.5 also names the content of the test message in detail.
- Additional test for note 13: `TwitchAnnouncerTests.ConditionsAreCheckedAgainBeforeSending`; additional page test: `NotificationPagesTests.TestMessageDoesNotNeedTwitch`; test enumeration `StartOrigin`.

## Tests

- **Reproduction for criterion 8**: `TwitchEventTests.OutdatedTitleAtStartIsCorrected` was written first. Before the change it failed with `Not reached in time: corrected title and game`; it passes now.
- New classes: `ServerMessageSenderTests`, `TwitchMessageBuilderTests`, `TwitchImageServiceTests`, `TwitchAnnouncerTests`. Extended: `TwitchAnnouncementTextTests`, `TwitchApiClientTests`, `TwitchStreamRecorderTests`, `TwitchEventTests`, `NotificationPagesTests`, `PageWidthTests`. All tests that the plan names exist under these names.
- Extended stubs: `DiscordRestClientStub`, `DiscordGatewayStub`, `TwitchServerStub`, `TwitchApplication`, `PenguApplicationFactory`.
- Tests checked against a deliberately broken copy; each made the related tests fail: claim without deadline and pause; events that were given up ignored; the notification ID of the mark ignored; late streams not confirmed.
- `TwitchAnnouncerTests` had one timing-dependent test (`DiscoveredStreamLapsesDuringOutage`: a running attempt could still see the earlier time). The helper `AcceptMessagesAsync` now waits for that attempt. Afterwards the class passed 11 times in a row.

## Checks run

In the repository:

| Command | Result |
|---|---|
| `dotnet tool run reihitsu-format --check` | `0 of 192 file(s) need formatting.` |
| `dotnet build -c Release` | `0 Warning(s), 0 Error(s)` |
| `dotnet test -c Release --filter "Category!=Integration"` | `Failed: 0, Passed: 249` |
| `dotnet ef migrations has-pending-model-changes` | `No changes have been made to the model since the last migration.` |

Docker is not available, so the integration tests did not run in their real setup. As a substitute they ran in a copy outside the repository, in which `PostgresFixture` connected to a locally started PostgreSQL 16 without password check instead of the container `postgres:18`. Nothing of it is committed.

- All tests except the namespace `Deployment`: `Failed: 4, Passed: 466`. The four need Docker or a server that checks passwords: `DatabaseHealthCheckTests.StoppedDatabaseIsUnhealthy`, `DatabaseMigrationTests.StartWaitsForDatabase`, `DatabaseMigrationTests.WrongPasswordStopsApplication`, `PageWidthTests.PagesFitNarrowScreen`. The two of `DatabaseMigrationTests` failed the same way before the change.
- `PagesFitNarrowScreen` needs a browser in a container. Its generated file, opened in the local Chrome instead, measured 360 pixels for every page and 508 for the control document.
- Not run at all: `Deployment` (needs Docker).

CI has to confirm all integration tests with PostgreSQL 18.

The intermediate commits were not built separately; the checks apply to the last one.

## Repairs

_N/A._

## Notes

- A `429` whose body does not contain `retry_after` is not recognized by Discord.Net 3.20.2: `SendAsync` then returned `Unknown` after its timeout in a test of the stub, so the announcement would not be repeated. Discord documents the value for every rate limit. An answer of a proxy in front of Discord could lack it; this was not examined further.
- Still not verifiable here, as the plan says: that external images need no *Embed Links* permission. A test message on a real server confirms it.

## Follow-up candidates

_None._
