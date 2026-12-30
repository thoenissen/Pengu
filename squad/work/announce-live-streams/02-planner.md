Role: planner
Commit: 88061f04c734079cb92b9690fe78df97e761bfd5
Verdict: plan ready

This version replaces `01-planner.md` completely and holds the maintainer's answers from `00-lead.md`.

## Goal

When a configured Twitch channel goes live, the bot posts one Components V2 message in the configured Discord channel, with the configured mention, title, game, box art, preview image, start time and a link button. Administrators can send a marked test message from the Twitch page, and see there why the last message of a notification could not be sent. A title or game that Twitch reported outdated at the start of a stream is corrected in the record about five minutes later.

## Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| 1. A start creates exactly one message in the configured channel with the configured mention, also with a restart in between | `TwitchStream.Announcement` is stored with the record in the same transaction; `TwitchAnnouncer` claims it (`Pending` to `Sending`) before the request and stores the message ID afterwards | `TwitchAnnouncerTests.StartIsAnnouncedOnce`, `.PendingAnnouncementIsSentAfterRestart`, `.SentAnnouncementIsNotRepeatedAfterRestart`, `.InterruptedAnnouncementIsNotRepeated`, `.RestartedStreamIsNotAnnouncedAgain`, `.DelayedAnnouncementIsSentWhileLive` |
| 2. Only the configured mention notifies | Explicit `AllowedMentions` per notification; values of placeholders and the title are escaped | `TwitchMessageBuilderTests.OnlyConfiguredMentionIsAllowed`, `TwitchAnnouncementTextTests.ValuesAreEscaped`, and the JSON sent in `TwitchAnnouncerTests.StartIsAnnouncedOnce` (title contains `@everyone`) |
| 3. A stream found by the reconciliation or by adding a channel is only announced when it started less than 15 minutes ago | `TwitchStream.AnnouncementDeadline`: start plus `TwitchOptions.AnnouncementLimit` for a discovered stream, empty for a start that came from an event; checked again at every attempt | `TwitchAnnouncerTests.DiscoveredStreamIsOnlyAnnouncedWhenRecent` (theory: 14 and 15 minutes; by startup and by adding through `TwitchNotificationService`), `.DiscoveredStreamLapsesDuringOutage` |
| 4. A paused notification sends nothing | Events and reconciliation already skip paused notifications; the claim checks the pause again in its `WHERE` | `TwitchAnnouncerTests.PausedNotificationSendsNothing` (paused before the start, and paused while an announcement is pending) |
| 5. Complete without game, box art or preview | `TwitchMessageBuilder` leaves the element out; `TwitchImageService` returns `null` instead of failing | `TwitchMessageBuilderTests.MissingPartsAreLeftOut` (theory over all combinations), `TwitchImageServiceTests`, `TwitchAnnouncerTests.MissingImagesDoNotPreventMessage` |
| 6. The test message is marked and mentions nobody | `TwitchAnnouncer.SendTestAsync`; marker line, no mention in the content, `AllowedMentions` allows nothing | `TwitchMessageBuilderTests.TestMessageIsMarkedAndMentionsNobody`, `NotificationPagesTests.TestMessageIsSent` |
| 7. A failed message is shown at the notification and does not affect others | `TwitchNotification.LastError`, shown on the Twitch page; every announcement is handled on its own | `TwitchAnnouncerTests.FailureDoesNotAffectOtherNotifications`, `NotificationPagesTests.LastErrorIsShown`, `ServerMessageSenderTests` |
| 8. Outdated title or game at the start is corrected about five minutes later | `TwitchEventService` schedules a follow-up reconciliation after every processed start event | `TwitchEventTests.OutdatedTitleAtStartIsCorrected` (written first; it fails on the current code) |

## Approach

### Flow

`TwitchEventService` stays the only place that changes streams. Its loop gets a third step: process events, reconcile (when due), **announce**.

- Same loop instead of another hosted service: no concurrent change of a stream, and existing wake-ups (`TwitchSignals`) and retry delays are reused. Receiving from Twitch is a separate service and is not blocked by it.
- Announcing after reconciling: after a restart the reconciliation first closes records of streams that ended during the downtime, so they are not announced.
- The announce step runs on every pass of the loop, not only when a retry is due. A failing notification therefore never delays the start of another one by its retry delay. A retry time (`TwitchFailures.GetDelay` with `MinimumRetryDelay` and `MaximumRetryDelay`) only takes part in the computation of the next wake-up.
- An exception of the step (database) is logged and repeated the same way; it never leaves the loop.

### `src/Pengu/Features/Twitch`

**`TwitchAnnouncementState`** (new enum, stored on `TwitchStream`): `None = 0`, `Pending`, `Sending`, `Sent`.

| State | Meaning |
|---|---|
| `None` | Not announced: record from before the migration, failed for good, or outcome unknown |
| `Pending` | To be sent while the stream is live and the deadline, if there is one, has not passed |
| `Sending` | The request was started; its outcome is not stored yet |
| `Sent` | `DiscordChannelId` and `DiscordMessageId` are set |

**`TwitchStream.AnnouncementDeadline`** (new, nullable time): empty when the start came from an event, because this announcement is sent as long as the stream is live. For a stream found by the reconciliation or by adding a channel: its start plus `AnnouncementLimit`. It is stored, because an attempt can be repeated after a restart, when the origin is no longer known.

**`TwitchStreamRecorder.StartAsync`** (`startEvent` tells the origin):

| Case | Announcement |
|---|---|
| New record | `Pending`; deadline empty with an event, otherwise start plus limit. A stream discovered too late simply starts with a deadline that has passed |
| Record continued by a restart within ten minutes | The state is kept, so nothing is sent twice. An event clears the deadline. A discovered restart sets it to the new start plus limit, but only when there was one already |
| Start event for a stream that the reconciliation recorded before (the existing branch `isOutdated`, when the latest record has the same stream ID) | The state is kept and the deadline is cleared, because the start came from an event after all. Saved together with the processed event |

**`TwitchAnnouncer`** (new, scoped):

- `Task<bool> AnnounceAsync(CancellationToken stoppingToken)`, returns whether a retry is needed:
  1. Records in `Sending` at the beginning of a pass were interrupted by a crash, because only this loop sets the state. They become `None` with the error for an unknown outcome. They are never sent again (concept 6.4: at most once, also across restarts).
  2. Read the `Pending` records that are live, whose notification is not paused and whose deadline is empty or later than now. No state change is needed for the others: an ended stream may continue within ten minutes, and one with a passed deadline no longer matches.
  3. For each one, in its own `try`: check that the Discord channel is available (before any request to Twitch, so that a retry without a bot connection costs nothing), confirm a late announcement (below), read the images, build the message.
  4. Claim it with one `ExecuteUpdateAsync`: `Pending` to `Sending`, only `WHERE` the record is still live and `Pending` and its notification exists and is not paused. No row changed means skip.
  5. Send it and store the outcome (table below).
- **Confirming a late announcement**: when `LiveSince` is at least `AnnouncementLimit` ago, ask `TwitchApiClient.GetStreamsAsync` for the channel and continue only when this stream ID is listed as `live`. The record alone is not enough here: when the reconciliation fails after a downtime, or the notification was paused meanwhile, it can still say live long after the end, and `@everyone` would be mentioned for a stream that is over. Up to 15 minutes the record is trusted, so the normal case needs no additional request.
  - Not listed: nothing is sent, the record stays `Pending`, and no retry is scheduled. The next event or reconciliation corrects the record, and every pass of the loop checks again.
  - The request fails: log it, and retry when `TwitchFailures.IsTemporary` says so. `LastError` is left alone, because no message failed.
- `LastError` is only written when its text changes, and only a change is logged as a warning, because a long outage repeats the same failure every minute.
- `Task SendTestAsync(int notificationId, CancellationToken cancellationToken)`: reads the current title and game of the channel with `GetChannelsAsync`, which also works while it is offline, and the images; the start is the current time. It sends the message, also for a paused notification, and stores or clears `LastError`. It never touches `TwitchStreams`. A notification that does not exist anymore is no failure, like the other actions.
- The request to Discord is limited by `TwitchOptions.MessageTimeout` and, in `AnnounceAsync`, is deliberately **not** cancelled by `stoppingToken`, so a normal stop of the application completes it and stores the ID. The same applies to storing the outcome.
- When the outcome cannot be stored because the database is temporarily unavailable, storing is repeated with the retry delays until it succeeds or the application stops. The loop can do nothing without the database anyway, and otherwise the ID of a sent message would be lost.

| Outcome of `ServerMessageSender` | Record | `LastError` | Retry |
|---|---|---|---|
| `Sent` | `Sent`, channel ID, message ID | cleared | no |
| `NotAvailable` (certainly not sent, can pass) | back to `Pending` | set | yes, until it is sent, the stream has ended or the deadline has passed |
| `Rejected` (certainly not sent, does not pass) | `None` | set | no |
| `Unknown` (may have been sent) | `None` | set | no |

**`TwitchAnnouncementText.Format(string text, string streamer, string title, string game, string url)`** (existing class): replaces all placeholders in **one** pass with the existing regex, so a title that contains `{url}` is not replaced again. Streamer, title and game are escaped, the URL is not, and the Markdown of the administrator's own text is kept. An own escape method is needed: `Discord.Format.Sanitize` leaves `#`, `[`, `]`, `(`, `)`, `<` and `@` alone (checked against 3.20.2). It puts a backslash before ``\ * _ ~ ` | > # [ ] ( ) < @ : -`` and turns line breaks into spaces.

- The result is cut to 2000 characters with `…`, without splitting a surrogate pair or an escape sequence. Discord allows 4000 characters for all texts of a V2 message, and 500 characters of text can contain `{title}` 71 times.

**`TwitchMessageContent`** (new, plain data) and **`TwitchMessageBuilder`** (new, static, no I/O): `MessageComponent Build(TwitchMessageContent content)` and `AllowedMentions CreateAllowedMentions(TwitchMention mention, ulong? roleId)`.

```
TextDisplay     [mention] <text>                    test: marker line, no mention
Container
  Section       ### <title> / Playing: <game>       accessory: Thumbnail (box art)
                without box art: the same texts without a section, because a section requires an accessory
  MediaGallery  preview image                       only when there is one
  TextDisplay   Live since <t:unix:f>
  ActionRow     link button "Watch on Twitch"       https://www.twitch.tv/<login>
```

- An empty title or game is left out. The start is `StartedAt`; the style `f` (date and time) stays readable when the message remains as a record.
- Allowed mentions are always built on `new AllowedMentions(AllowedMentionTypes.None)`, with `RoleIds` for a role, and with `AllowedMentionTypes.Everyone` for `@everyone`. Reason: `AllowedMentions.None` and `new AllowedMentions { RoleIds = ... }` of Discord.Net 3.20.2 serialize as `"parse":null`, while this form gives the documented `"parse":[]` (checked with a probe).
- No accent color, because nothing specifies one.

**`TwitchImageService`** (new, scoped):

- `FindBoxArtAsync(string game, ...)`: asks the new `TwitchApiClient.GetGameAsync(credentials, name, ...)` (`GET games?name=`, new `Api/TwitchGame` with `Id`, `Name`, `BoxArtUrl`), replaces `{width}` and `{height}` with 285 and 380. Lookup by name instead of ID, because the record already holds the exact name and no further column or recorder change is needed.
- `FindPreviewAsync(string login, ...)`: address below the new `TwitchOptions.PreviewAddress` (`https://static-cdn.jtvnw.net/previews-ttv/`): `live_user_<login>-1280x720.jpg?t=<unix seconds>`. The query parameter is the one concept 6.3 requires. No request to the Twitch API, as concept 6.4 needs for the later refresh.
- Both addresses are checked with a `HEAD` request that does **not** follow redirects; only `200` counts. The image server answers a missing image with `302` to a grey placeholder (checked: live channels `200`, offline and unknown ones and an unknown game `302`). Use a new named `HttpClient` with `AllowAutoRedirect = false`, limited by the new `TwitchOptions.ImageTimeout` (5 seconds).
- Missing credentials, a `TwitchApiException`, rejected credentials, an unreachable server and a timeout all give `null` and a log entry. Failures of the database are not swallowed.

**`TwitchEventService`**: after a `stream.online` event was recorded (`StartAsync` returned `true`), add `GetTimeAfter(_options.FollowUpDelay)` to `_followUps`. No persistence is needed: the reconciliation on startup already repeats itself when a record is less than `AnswerDelay` old (`RequireFollowUpAfter(record.LiveSince)`). A later run corrects title and game already, through `CompareRecordedAsync`.

**`TwitchOptions`**: `AnnouncementLimit` (15 minutes; for the deadline and for confirming), `MessageTimeout` (10 seconds), `ImageTimeout` (5 seconds), `PreviewAddress`. These are constants of the application, not settings.

**`Notifications.razor` and `.razor.cs`**: a button *Send test message* (`TestId`) next to the others, handled in `ApplyAsync` through `TwitchAnnouncer`, and the last error as a warning. The browser waits for the test message, so its result is visible after the redirect.

**`TwitchServiceCollectionExtensions`**: register the new services and the HTTP client.

### `src/Pengu/Infrastructure/Bot`

**`ServerMessageSender`** (new, singleton), **`ServerMessageResult`** and **`ServerMessageStatus`** (new):

- `ServerMessageResult? CheckChannel(ulong channelId)` returns the failure when nothing can be sent, otherwise `null`; `Task<ServerMessageResult> SendAsync(ulong channelId, MessageComponent components, AllowedMentions allowedMentions, CancellationToken cancellationToken)`.
- It resolves the channel through the cached configured server, never by ID alone, so no message can reach another server. Sending itself uses REST and works during an interruption of the gateway.
- It always uses `DiscordRequestOptions.Create`. The default options repeat a `502` without delay (checked: millions of requests against a stub within two seconds), which could also send several messages.

| Situation | Status |
|---|---|
| Server not received yet; `HttpRequestException` whose `HttpRequestError` is `NameResolutionError`, `ConnectionError`, `SecureConnectionError` or `ProxyTunnelError`; `RateLimitedException` | `NotAvailable` |
| Channel not in the server, or error code `10003`; every other `HttpException` with status 4xx | `Rejected` |
| `HttpException` with status 5xx, timeout, any other connection failure after the request may have been sent | `Unknown` |

### Texts

Accepted by the maintainer.

| Where | Text |
|---|---|
| Not connected or not reachable | `The bot is not connected to Discord.` / `Discord is not reachable.` |
| Error code `50001` (Discord.Net: `MissingPermissions`) | `The bot lacks the permission View Channel in the Discord channel.` |
| Error code `50013` (Discord.Net: `InsufficientPermissions`) | `The bot lacks the permission Send Messages in the Discord channel.` |
| Channel does not exist | `The Discord channel does not exist anymore.` |
| Other rejection | `Discord rejected the message: <reason of Discord>` |
| Unknown outcome | `Discord did not confirm the message. It may be missing.` |
| Placeholder without a value | `{title}`: `Untitled`; `{game}`: `an unknown game` |
| Test message, first line | `**Test message** – nobody is mentioned`, followed by the configured text without the mention |
| Test message, when Twitch does not answer | Title `Title of the stream`, no game |
| Twitch page | `Last error: <LastError>`; it also fits the unknown outcome |

A missing *Mention Everyone* is no failure for Discord: the message is sent and notifies nobody. The existing permission warning on the page covers it.

## Discord surface

- No new command, event or gateway intent.
- Bot permissions, now actually used and already named by concept 6.1: *View Channel*, *Send Messages*, and *Mention Everyone* when the mention needs it. Combined value for the invitation: `134144`.

## Data and configuration

- `TwitchStream.Announcement` (`TwitchAnnouncementState`, integer, not null, default `0`). Existing records become `None`, so the update announces nothing in retrospect.
- `TwitchStream.AnnouncementDeadline` (time in UTC, nullable).
- One migration for both columns: `AddTwitchStreamAnnouncement`.
- `DiscordChannelId`, `DiscordMessageId` and `TwitchNotification.LastError` already exist and are used for the first time.
- No new setting or environment variable. New outgoing host: `static-cdn.jtvnw.net`.

## Concept and documentation

- `docs/concept.md`
  - 6.2: the reconciliation also runs five minutes after every stream start that comes from an event, and why.
  - 6.3: missing game, box art and preview image are left out; titles and names are shown without formatting.
  - 6.4, three rules:
    - A start that came from an event is announced as long as the stream is live, also when the announcement is delayed, for example by an outage of Discord or a restart. More than 15 minutes after the start, Twitch is asked first whether the stream is still live.
    - The existing rule for discovered streams stays; add that it also applies to repeated attempts.
    - When it is unknown whether Discord created the message, it is not sent again, and the error is shown at the notification.
  - 6.5: the content of the test message, and that it can also be sent while the notification is paused.
  - 8: *Stream* gets the state of the announcement and its deadline (empty when the start came from an event).
- `docs/discord.md`: select the three bot permissions in the invitation; how to add them for a bot that is already on the server; update the table of intents and permissions.
- `docs/twitch.md`: when a stream is announced late or not at all; replace the last sentence of *Missing permissions*, which says the invitation does not grant them; describe the message, the test message and the last error.
- `docs/architecture.md`: section *Twitch*: announcing as third step of the loop, the states and the deadline, the confirmation of a late announcement, the image check; `ServerMessageSender` in section *Bot*; follow-up after a start event.

## Tests

All in `tests/Pengu.Tests`. (I) marks `Category=Integration`, which needs Docker and runs in CI.

Extend the stubs:

- `DiscordRestClientStub`: `POST channels/<id>/messages` answers with a message with increasing ID (Discord.Net needs `id`, `channel_id`, `author`, `content`, `timestamp`, `type`, `flags`); a failure per channel (status with JSON, or an exception, for example an `HttpRequestException` with `ConnectionError`) that a test can set and remove while the application runs.
- `TwitchServerStub`: `GET /helix/games`, previews and box art with `200` or `302`; `Configure` sets `PreviewAddress`. `PenguApplicationFactory` sets `PreviewAddress` to the unreachable address when Twitch is not replaced, so that no test reaches the real one.
- `TwitchApplication.AddNotificationAsync`: optional Discord channel, mention and text.

| Class | Asserts |
|---|---|
| `Features/Twitch/TwitchEventTests` (I) | **First, reproduction for criterion 8**: `OutdatedTitleAtStartIsCorrected`: the start event is recorded with the outdated title; after title and game changed at Twitch without an event, and the clock moved by six minutes, a short `FollowUpDelay` alone corrects the record |
| `Features/Twitch/TwitchAnnouncementTextTests` | All placeholders replaced; single pass; escaping; own Markdown and URL kept; cut without broken escape or surrogate pair |
| `Features/Twitch/TwitchMessageBuilderTests` (new) | Order and content of the components; `MissingPartsAreLeftOut`; `OnlyConfiguredMentionIsAllowed` (nobody, role, everyone); test marker without mention; longest possible values stay within 4000 characters |
| `Features/Twitch/TwitchStreamRecorderTests` (I) | State and deadline for every row of the table under `StartAsync` |
| `Features/Twitch/TwitchImageServiceTests` (new) | `200` gives the address, `302`, failure and timeout give `null`; the preview address changes with the time; unknown or empty game gives `null` |
| `Features/Twitch/TwitchApiClientTests` | `GetGameAsync` finds a game by a name with special characters; unknown gives `null` |
| `Infrastructure/Bot/ServerMessageSenderTests` (new) | One request with the flag for Components V2 and the allowed mentions as JSON; every row of the status table; `502` sends exactly one request; a channel outside the server is not used |
| `Features/Twitch/TwitchAnnouncerTests` (new, I) | The tests named under *Acceptance criteria*; also `TemporaryFailureIsRepeated` (one message, error cleared), `UnknownOutcomeIsNotRepeated`, `EndedStreamIsNotAnnounced`, message and channel ID stored. For the deadline: `DelayedAnnouncementIsSentWhileLive` (event; Discord unreachable for an hour; then exactly one message), `DelayedAnnouncementNeedsLiveStream` (same, but Twitch does not list the stream anymore: no message), `DiscoveredStreamLapsesDuringOutage` (discovered after 5 minutes, Discord reachable after 20: no message), `EventLiftsDeadline` (discovered first, its event processed afterwards), `ResumedNotificationAnnouncesOnlyLiveStream` |
| `Features/Twitch/NotificationPagesTests` (I) | `TestMessageIsSent` (also for a paused notification; no stream record changes; success clears the error), `LastErrorIsShown` (encoded), unknown ID is no failure |
| `Components/PageWidthTests` (I) | The existing notification also has a long last error; the page with the additional button still fits 360 pixels |
| `Infrastructure/Database/MigrationTests` | Existing test covers the migration |

Existing tests with a `TwitchApplication` run without a bot and use the Discord channel `0`. Their announcements get the outcome `NotAvailable` and are repeated in the background as long as the stream is live, without a request to Twitch or Discord. Check in CI that no existing test counts on an idle loop.

## Out of scope

- Editing the message, refreshing the preview, the end of a stream: #11. A corrected title therefore changes the record and the overview, but not a message that was sent already.
- Closing the message of a deleted notification (#17) and refreshing changed names (#18).
- Storing the address of the box art. #11 may need it, because its refresh must not ask the Twitch API.

## Open questions

_None._

## Notes

- **Preview at the start**: the image server usually has no preview in the first minutes of a stream, so many announcements will have none until #11 refreshes it. Criterion 5 asks for a complete message in this case, so the plan leaves it out instead of showing the grey placeholder of Twitch.
- Criterion 1 holds for a normal stop and for a crash before the claim or after the outcome is stored. After a crash in between, which is the duration of the request to Discord, the message is not repeated, as the maintainer decided. Discord.Net 3.20.2 offers no way to send a nonce that Discord enforces, which would have solved it.
- Both dependencies (#8, #9) are closed and their code is on the branch. None of the criteria already holds. For criterion 8, only starts found by the reconciliation are followed up today.
- Not verifiable here, because no real Discord server is available: that external images in a V2 message need no *Embed Links* permission. Concept 6.1 does not list it. One test message on a real server confirms it.
- **Event given up**: a start event that keeps failing is given up after ten minutes (existing behavior, for example during an outage of the Twitch API, without which title and game are unknown). The reconciliation then discovers the stream, so the 15 minutes apply to it. Making it count as an event would need a new mark on given-up events; the plan leaves this case to the rule for discovered streams.
- A start from an event that could not be announced before its notification was paused is announced after resuming, when the stream is still live. This follows from the maintainer's first answer; while paused, nothing is sent.
- A stream that was discovered too late and restarts within ten minutes with an event is announced then, because there is no message that could continue. It is still announced at most once.
- Announcements are sent one after the other. An unresponsive service delays the others by its timeouts (usually at most about 40 seconds per notification), but does not prevent them.
- Docker is not available in this environment, so the integration tests only run in CI.

## Revision

| Answer of the maintainer | In this plan |
|---|---|
| 1: a start that came from an event is announced as long as the stream is live; 15 minutes only for discovered streams (differs from the recommendation) | New column `AnnouncementDeadline`, set by the recorder from the origin of the start; a late announcement is confirmed with Twitch; concept 6.4 and 8; additional tests |
| 2: an unknown outcome is not repeated and shown as an error | Unchanged; now stated in concept 6.4 |
| 3: a test message is possible while the notification is paused | Unchanged; now stated in concept 6.5 |
| 4: texts accepted | Moved from the question to *Texts* and `SendTestAsync` |

There is no plan review yet.

## Follow-up candidates

_None._
