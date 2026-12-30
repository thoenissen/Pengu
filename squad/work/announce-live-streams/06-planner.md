Role: planner
Commit: 84febbd71b8519e4af1b9291820039ec98686c04
Verdict: plan ready

This is plan revision 2. It replaces `01-planner.md`, `02-planner.md` and `04-planner.md` completely and holds all six answers of the maintainer and the decision of the lead from `00-lead.md`.

## Goal

When a configured Twitch channel goes live, the bot posts one Components V2 message in the configured Discord channel, with the configured mention, title, game, box art, preview image, start time and a link button. Administrators can send a marked test message from the Twitch page, and see there why the last message of a notification could not be sent. A title or game that Twitch reported outdated at the start of a stream is corrected in the record about five minutes later.

## Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| 1. A start creates exactly one message in the configured channel with the configured mention, also with a restart in between | `TwitchStream.Announcement` is stored with the record in the same transaction; `TwitchAnnouncer` claims it (`Pending` to `Sending`) before the request and stores the message ID afterwards | `TwitchAnnouncerTests.StartIsAnnouncedOnce`, `.PendingAnnouncementIsSentAfterRestart`, `.SentAnnouncementIsNotRepeatedAfterRestart`, `.InterruptedAnnouncementIsNotRepeated`, `.StopDuringRequestStoresMessage`, `.OutcomeIsStoredAfterDatabaseFailure`, `.RestartedStreamIsNotAnnouncedAgain`, `.DelayedAnnouncementIsSentWhileLive`, `.GivenUpStartIsAnnouncedWhileLive` |
| 2. Only the configured mention notifies | Explicit `AllowedMentions` per notification; values of placeholders and the title are escaped | `TwitchMessageBuilderTests.OnlyConfiguredMentionIsAllowed`, `TwitchAnnouncementTextTests.ValuesAreEscaped`, and the JSON sent in `TwitchAnnouncerTests.StartIsAnnouncedOnce` (title contains `@everyone`) |
| 3. A stream found by the reconciliation or by adding a channel is only announced when it started less than 15 minutes ago | `TwitchStream.AnnouncementDeadline`: start plus `TwitchOptions.AnnouncementLimit` when the latest start was discovered, empty when it came from an event, also from one that was given up; checked again at every attempt | `TwitchAnnouncerTests.DiscoveredStreamIsOnlyAnnouncedWhenRecent` (theory: 14 and 15 minutes; by startup and by adding through `TwitchNotificationService`), `.DiscoveredStreamLapsesDuringOutage`, `.DiscoveredRestartIsOnlyAnnouncedWhenRecent`, `.StartDuringPauseCountsAsDiscovered`, `.ReaddedChannelIsNotAnnouncedAgain` |
| 4. A paused notification sends nothing | Events and reconciliation already skip paused notifications; the claim checks the pause again in its `WHERE` | `TwitchAnnouncerTests.PausedNotificationSendsNothing` (paused before the start, and paused while an announcement is pending) |
| 5. Complete without game, box art or preview | `TwitchMessageBuilder` leaves the element out; `TwitchImageService` returns `null` instead of failing | `TwitchMessageBuilderTests.MissingPartsAreLeftOut` (theory over all combinations), `TwitchImageServiceTests`, `TwitchAnnouncerTests.MissingImagesDoNotPreventMessage` |
| 6. The test message is marked and mentions nobody | `TwitchAnnouncer.SendTestAsync`; marker line, configured mention not added, `AllowedMentions` allows nobody | `NotificationPagesTests.TestMessageIsSent` (JSON of the sent request, for a notification with a mention and a text that contains the same mention), `TwitchMessageBuilderTests.TestMessageIsMarkedAndMentionsNobody` |
| 7. A failed message is shown at the notification and does not affect others | `TwitchNotification.LastError`, shown on the Twitch page; every announcement is handled on its own | `TwitchAnnouncerTests.FailureDoesNotAffectOtherNotifications`, `.RejectedAnnouncementIsFinal`, `NotificationPagesTests.LastErrorIsShown`, `ServerMessageSenderTests` |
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
| `None` | Not announced and never will be: record from before the migration, rejected by Discord, or outcome unknown |
| `Pending` | To be sent while the stream is live and the deadline, if there is one, has not passed |
| `Sending` | The request was started; its outcome is not stored yet |
| `Sent` | `DiscordChannelId` and `DiscordMessageId` are set |

**`TwitchStream.AnnouncementDeadline`** (new, nullable time): empty when the latest start of the record came from an event, because this announcement is sent as long as the stream is live. When the reconciliation or adding a channel discovered it: that start plus `AnnouncementLimit`. It is stored, because an attempt can be repeated after a restart, when the origin is no longer known.

**`TwitchEvent.GivenUpNotificationId`** (new, nullable integer): ID of the notification whose event was given up; empty for every other event. `TwitchEventService.GiveUpAsync` sets it together with `ProcessedAt`: it already reads the user ID of the channel from the event, and looks the notification up by it. It is a plain column without a foreign key, so deleting a notification neither fails nor deletes events.

**`TwitchStreamRecorder.StartAsync`**. One rule: the origin of the latest start decides about the deadline, and an existing state is never changed here. A start **came from an event** when

- `startEvent` is given, or
- a stored `stream.online` event with the same stream ID was given up for this notification (`GivenUpNotificationId`). Then the reconciliation only does what the event could not. Without `startEvent`, `StartAsync` looks for it before it records the start, with the existing `TryParseEvent`, like `FindStoredEndAsync`.

Every other start is **discovered**. The stored event alone, without the mark, is not enough:

| Stored start event | Start recorded by the reconciliation | Why |
|---|---|---|
| Given up for this notification | From an event: announced as long as the stream is live | Answer 1 and the decision of the lead |
| Processed while the notification was paused | Discovered: only announced when the notification is resumed within 15 minutes of the start | Events of a paused notification have no effect today (`TwitchEventTests.EventsWithoutActiveNotificationHaveNoEffect`), and this stays so. Normally no event arrives at all, because pausing deletes the subscriptions; an event that still slips through must not lead to a mention hours later |
| Belongs to a notification that was deleted, and the channel was added again | Discovered: only announced within 15 minutes of the start | Criterion 3 for adding a channel. The records were deleted with the old notification, but its events stay for a day. If they counted, a stream that was already announced would be announced again hours after its start. This is why the mark holds the ID of the notification |

What this means for the record:

| Case | Announcement |
|---|---|
| New record | `Pending`; deadline empty when the start came from an event, otherwise start plus limit. A stream discovered too late simply starts with a deadline that has passed |
| Record continued by a restart within ten minutes | The state is kept, so nothing is sent twice. A restart that came from an event clears the deadline. A discovered restart always sets it to the new start plus limit, also when the first start came from an event and is still `Pending` |
| Start event for a stream that the reconciliation recorded before (the existing branch `isOutdated` with a `startEvent`, when the latest record has the same stream ID) | The state is kept and the deadline is cleared, because the start came from an event after all. Saved together with the processed event |

**`TwitchAnnouncer`** (new, scoped):

- `Task<bool> AnnounceAsync(CancellationToken stoppingToken)`, returns whether a retry is needed:
  1. Records in `Sending` at the beginning of a pass were interrupted by a crash, because only this loop sets the state. They become `None` with the error for an unknown outcome. They are never sent again (concept 6.4: at most once, also across restarts).
  2. Read the `Pending` records that are live, whose notification is not paused and whose deadline is empty or later than now. No state change is needed for the others: an ended stream may continue within ten minutes, and one with a passed deadline no longer matches.
  3. For each one, in its own `try`: check the Discord channel (before any request to Twitch, so that a retry without a bot connection costs nothing; a failure is stored like the outcome of a request, table below, under the same condition as the claim), confirm a late announcement (below), read the images, build the message.
  4. Claim it with one `ExecuteUpdateAsync`: `Pending` to `Sending`, only `WHERE` the record is still live and `Pending` and its notification exists and is not paused. No row changed means skip.
  5. Send it and store the outcome (table below).
- **Confirming a late announcement**: when `LiveSince` is at least `AnnouncementLimit` ago, ask `TwitchApiClient.GetStreamsAsync` for the channel and continue only when this stream ID is listed as `live`. The record alone is not enough here: when the reconciliation fails after a downtime, or the notification was paused meanwhile, it can still say live long after the end, and `@everyone` would be mentioned for a stream that is over. Up to 15 minutes the record is trusted, so the normal case needs no additional request; for the first five minutes an answer of Twitch would not be reliable either (`TwitchOptions.AnswerDelay`).
  - Not listed: nothing is sent, the record stays `Pending`, and no retry is scheduled. The next event or reconciliation corrects the record, and every pass of the loop checks again.
  - The request fails: log it, the record stays `Pending`, and it is retried when `TwitchFailures.IsTemporary` says so. `LastError` is left alone, because no message failed.
  - The credentials are missing or rejected: the same, but without a retry. Saving credentials already requests a reconciliation, whose pass of the loop announces the stream when it is still live.
- `LastError` is only written when its text changes, and a temporary failure is only logged as a warning when the text changes, because a long outage repeats it every minute. A final failure (`Rejected`, `Unknown`) is always logged.
- `Task SendTestAsync(int notificationId, CancellationToken cancellationToken)`: reads the current title and game of the channel with `GetChannelsAsync`, which also works while it is offline, and the images; the start is the current time. It sends the message, also for a paused notification, and stores or clears `LastError`. It never touches `TwitchStreams`. A notification that does not exist anymore is no failure, like the other actions.
- **Cancellation** is the same for announcements and test messages. Everything before the claim of an announcement, or before the request of a test message, can be cancelled by the caller; this is passed on as `OperationCanceledException` and changes nothing. From there on, nothing is cancelled anymore:
  - The claim uses `CancellationToken.None`. A claim that was saved but reported as cancelled would otherwise leave the record in `Sending`, and the announcement would be lost.
  - The request is only limited by `TwitchOptions.MessageTimeout`. `ServerMessageSender.SendAsync` takes this duration and no token of the caller, so a cancellation by the caller can never look like an unknown outcome.
  - The outcome is stored with `CancellationToken.None`. A normal stop of the application therefore completes the announcement and stores the ID, and closing the page during a test message still stores its real outcome.
- When the outcome of an announcement cannot be stored because the database is temporarily unavailable, storing is repeated with the retry delays until it succeeds or the application stops; when the application is already stopping, it is tried once. The loop can do nothing without the database anyway, and otherwise the ID of a sent message would be lost. For a test message it is tried once, and a failure reaches the page like that of the other actions, because no ID is lost.

| Outcome of `ServerMessageSender` | Record | `LastError` | Retry |
|---|---|---|---|
| `Sent` | `Sent`, channel ID, message ID | cleared | no |
| `NotAvailable` (certainly not sent, passes by itself) | back to `Pending` | set | yes, until it is sent, the stream has ended or the deadline has passed |
| `Rejected` (certainly not sent, does not pass by itself) | `None` | set | no. This is final, as the maintainer decided (answer 5): correcting the cause while the stream is live does not send the announcement, also when the bot is invited again. The next stream is announced again; a restart within ten minutes belongs to the same stream |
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

**`TwitchEventService`**: besides the third step and the mark in `GiveUpAsync` (both above): after a `stream.online` event was recorded (`StartAsync` returned `true`), add `GetTimeAfter(_options.FollowUpDelay)` to `_followUps`. No persistence is needed: the reconciliation on startup already repeats itself when a record is less than `AnswerDelay` old (`RequireFollowUpAfter(record.LiveSince)`). A later run corrects title and game already, through `CompareRecordedAsync`.

**`TwitchOptions`**: `AnnouncementLimit` (15 minutes; for the deadline and for confirming), `MessageTimeout` (10 seconds), `ImageTimeout` (5 seconds), `PreviewAddress`. These are constants of the application, not settings.

**`Notifications.razor` and `.razor.cs`**: a button *Send test message* (`TestId`) next to the others, handled in `ApplyAsync` through `TwitchAnnouncer`, and the last error as a warning. The browser waits for the test message, so its result is visible after the redirect.

**`TwitchServiceCollectionExtensions`**: register the new services and the HTTP client.

### `src/Pengu/Infrastructure/Bot`

**`DiscordRequestOptions`** (existing): new method `CreateWithoutWaiting(CancellationToken cancellationToken)` with `RetryMode.AlwaysFail`, next to `Create`. The request fails at once at a rate limit and is never repeated. Its summary names the reason: a caller that must know whether something was sent repeats the request itself.

**`ServerMessageSender`** (new, singleton), **`ServerMessageResult`** and **`ServerMessageStatus`** (new):

- `ServerMessageResult? CheckChannel(ulong channelId)` returns the failure when nothing can be sent, otherwise `null`; `Task<ServerMessageResult> SendAsync(ulong channelId, MessageComponent components, AllowedMentions allowedMentions, TimeSpan timeout)`.
- It resolves the channel through the cached configured server, never by ID alone, so no message can reach another server.
- `SendAsync` begins with the same check as `CheckChannel`. It reads the state in this order:

  | State of the client | Status | Passes by itself |
  |---|---|---|
  | `ConnectionState` is not `Connected` | `NotAvailable` | yes, Discord.Net connects again |
  | Connected, `GetGuild` returns `null` | `Rejected`, the bot is not a member of the server | no, somebody has to invite it (answers 5 and 6) |
  | Connected, server known without `CurrentUser` | `NotAvailable` | yes, its data follows shortly after connecting |
  | Connected, server known, `SocketGuild.IsConnected` is `false` | `NotAvailable` | yes, an outage of the server at Discord; also for a moment after a session was resumed |
  | Connected, server known, channel not in it | `Rejected`, the channel does not exist | no |

  - A missing server is reliable enough for a final result. Checked in the decompiled `DiscordSocketClient` 3.20.2: `READY` lists every server of the bot, also unavailable ones, and the client replaces its servers with this list **before** it becomes `Connected`. Afterwards only `GUILD_DELETE` without `unavailable` removes one, and a lost connection keeps them. This agrees with the probe in `05-plan-reviewer.md`.
  - Requiring the connection is deliberate, although REST would work without it: during an outage most attempts then end before a request, so they stay `NotAvailable` instead of running into a timeout with an unknown outcome. The cached server stays available after a lost connection, so the connection has to be checked explicitly.
  - `ServerDirectoryProvider` stays as it is; it shows cached lists also without a connection.
- It uses `DiscordRequestOptions.CreateWithoutWaiting`, and the loop does the waiting. Checked with Discord.Net 3.20.2 and a stub:
  - A `429` and a bucket used up by the previous message (`X-RateLimit-Remaining: 0`) both throw `RateLimitedException` at once. The used-up bucket causes no request at all, and after the reset the next call is sent normally. The same holds for a `429` with the global flag, and for a second message at the same time while the bucket is not known yet.
  - A `502` throws `HttpException` after exactly one request.
  - With `Create` the wait for a rate limit would end in the timeout and look like an unknown outcome, although nothing was sent.
  - A request that is running is completed when the gateway connection ends meanwhile.

| Situation | Status |
|---|---|
| Not connected; server not received yet; outage of the server; `RateLimitedException`; `HttpRequestException` whose `HttpRequestError` is `NameResolutionError`, `ConnectionError`, `SecureConnectionError` or `ProxyTunnelError` | `NotAvailable` |
| Bot not a member of the server; channel not in the server, or error code `10003`; every other `HttpException` with status 4xx | `Rejected` |
| `HttpException` with status 5xx, `timeout` reached, any other connection failure after the request may have been sent | `Unknown` |

### Texts

Accepted by the maintainer (answers 4 and 6).

| Where | Text |
|---|---|
| Not connected (also: server not received yet) / not reachable (also: rate limit, outage of the server) | `The bot is not connected to Discord.` / `Discord is not reachable.` |
| Error code `50001` (Discord.Net: `MissingPermissions`) | `The bot lacks the permission View Channel in the Discord channel.` |
| Error code `50013` (Discord.Net: `InsufficientPermissions`) | `The bot lacks the permission Send Messages in the Discord channel.` |
| Bot not on the server | `The bot is not a member of the server.` |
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
- `TwitchEvent.GivenUpNotificationId` (integer, nullable, no foreign key).
- One migration for the three columns: `AddTwitchAnnouncement`.
- `DiscordChannelId`, `DiscordMessageId` and `TwitchNotification.LastError` already exist and are used for the first time.
- No new setting or environment variable. New outgoing host: `static-cdn.jtvnw.net`.

## Concept and documentation

- `docs/concept.md`
  - 6.2: the reconciliation also runs five minutes after every stream start that comes from an event, and why.
  - 6.3: missing game, box art and preview image are left out; titles and names are shown without formatting.
  - 6.4, five rules:
    - A start that came from an event is announced as long as the stream is live, also when the announcement is delayed, for example by an outage of Discord or Twitch or by a restart. This includes a start whose event could not be processed and that the reconciliation recorded instead; the application knows such an event for one day. More than 15 minutes after the start, Twitch is asked first whether the stream is still live.
    - The existing rule for discovered streams stays; add that it also applies to repeated attempts and to a restart that the reconciliation discovers.
    - An event that is processed while the notification is paused has no effect. When its stream is still live after resuming, the rule for discovered streams applies.
    - When it is unknown whether Discord created the message, it is not sent again, and the error is shown at the notification.
    - Only a failure that passes by itself (no connection to Discord, rate limit) is repeated. When Discord rejects the announcement, for example because of a missing permission or a missing Discord channel, or when the bot is not a member of the server anymore, it is not sent again, also not after the cause was corrected. The next announcement is that of the next stream; a restart within ten minutes belongs to the same stream.
  - 6.5: the content of the test message, and that it can also be sent while the notification is paused.
  - 8: *Stream* gets the state of the announcement and its deadline (empty when the start came from an event); *Twitch event* gets the notification for which it was given up.
- `docs/discord.md`: select the three bot permissions in the invitation; how to add them for a bot that is already on the server; update the table of intents and permissions.
- `docs/twitch.md`: when a stream is announced late or not at all; replace the last sentence of *Missing permissions*, which says the invitation does not grant them; describe the message, the test message and the last error. State there that a rejected announcement is not sent later, also not when the bot was removed and is invited again, and that after correcting the cause a test message confirms the correction and clears the error; otherwise the error stays until the next message succeeds, because editing the notification does not clear it.
- `docs/architecture.md`: section *Twitch*: announcing as third step of the loop, the states and the deadline, the confirmation of a late announcement, the image check; what giving an event up stores and why; `ServerMessageSender` in section *Bot*, with the reason for its request options and the states that count as final; follow-up after a start event.

## Tests

All in `tests/Pengu.Tests`. (I) marks `Category=Integration`, which needs Docker and runs in CI.

Extend the stubs:

- `DiscordRestClientStub`: `POST channels/<id>/messages` answers with a message with increasing ID (Discord.Net needs `id`, `channel_id`, `author`, `content`, `timestamp`, `type`, `flags`); a failure per channel (status with JSON, or an exception, for example an `HttpRequestException` with `ConnectionError`) and response headers for the rate limit, which a test can set and remove while the application runs. The stub belongs to one `PenguApplicationFactory`; a test that restarts the application counts the messages of both stubs.
- `DiscordGatewayStub`: a switch that holds back the `GUILD_CREATE` after `READY` (server known without its member); `RemoveServerAsync(bool isOutage)` sends `GUILD_DELETE` with or without `unavailable`; `AddServerAsync` sends `GUILD_CREATE` for a new invitation. The latter must leave out `unavailable`, unlike `DiscordStubServer.CreateContent`: with `"unavailable":false` Discord.Net only updates a server that it knows already.
- `TwitchServerStub`: `GET /helix/games`, previews and box art with `200` or `302`; `Configure` sets `PreviewAddress`. `PenguApplicationFactory` sets `PreviewAddress` to the unreachable address when Twitch is not replaced, so that no test reaches the real one.
- `TwitchApplication.AddNotificationAsync`: optional Discord channel, mention and text.
- Tests that send at once, such as those of the test message, wait until `ServerMessageSender.CheckChannel` returns `null`. `PenguApplicationFactory.WaitForServerAsync` is not enough: it only waits for the lists, which can be there just before the client counts as connected.

| Class | Asserts |
|---|---|
| `Features/Twitch/TwitchEventTests` (I) | **First, reproduction for criterion 8**: `OutdatedTitleAtStartIsCorrected`: the start event is recorded with the outdated title; after title and game changed at Twitch without an event, and the clock moved by six minutes, a short `FollowUpDelay` alone corrects the record. Repetitions left from the start of the application must not correct it: let them pass before the stream starts, with the pattern of `TwitchReconcilerTests` (advance the clock, reconcile, then start the stream). Later: `PermanentlyFailingEventIsGivenUp` also asserts the mark: the notification for the event that was given up, nothing for the processed one |
| `Features/Twitch/TwitchAnnouncementTextTests` | All placeholders replaced; single pass; escaping; own Markdown and URL kept; cut without broken escape or surrogate pair |
| `Features/Twitch/TwitchMessageBuilderTests` (new) | Order and content of the components; `MissingPartsAreLeftOut`; `OnlyConfiguredMentionIsAllowed` (nobody, role, everyone); test marker without mention; longest possible values stay within 4000 characters |
| `Features/Twitch/TwitchStreamRecorderTests` (I) | State and deadline for every row of the table under `StartAsync`; the continued record in all combinations of previous deadline (empty, set) and origin of the restart (event, given-up event, discovered). A given-up event only counts with the same stream ID and the same notification |
| `Features/Twitch/TwitchImageServiceTests` (new) | `200` gives the address, `302`, failure and timeout give `null`; the preview address changes with the time; unknown or empty game gives `null` |
| `Features/Twitch/TwitchApiClientTests` | `GetGameAsync` finds a game by a name with special characters; unknown gives `null` |
| `Infrastructure/Bot/ServerMessageSenderTests` (new) | One request with the flag for Components V2 and the allowed mentions as JSON; every row of the status table; `502` sends exactly one request; a channel outside the server is not used. `RateLimitIsNotAvailable` (theory: `429` with `Retry-After: 30`; bucket used up by the previous message with a reset after 30 seconds): `NotAvailable` well before `MessageTimeout`, no repeated request, for the used-up bucket no request for the second message at all. `LostConnectionIsNotAvailable` (after `DiscordSocketClient.StopAsync`, while the server is still cached): no request. `ServerStateDecides` (theory over the table of states): gateway without a server and server removed while running (both `Rejected` with `The bot is not a member of the server.`), server without its member, outage of the server (both `NotAvailable`); no request in any case. The class starts the application like `ServerDirectoryProviderTests` and waits until the bot is connected and the server is known |
| `Features/Twitch/TwitchAnnouncerTests` (new, I) | The tests named under *Acceptance criteria*; also `TemporaryFailureIsRepeated` (theory: `ConnectionError`, `429` with `Retry-After: 1`; one message, error cleared), `UnknownOutcomeIsNotRepeated`, `EndedStreamIsNotAnnounced`, message and channel ID stored. More tests in the list below. For the deadline: `DelayedAnnouncementIsSentWhileLive` (event; Discord unreachable for an hour; then exactly one message), `DelayedAnnouncementNeedsLiveStream` (same, but Twitch does not list the stream anymore: no message), `DiscoveredStreamLapsesDuringOutage` (discovered after 5 minutes, Discord reachable after 20: no message), `EventLiftsDeadline` (discovered first, its event processed afterwards), `ResumedNotificationAnnouncesOnlyLiveStream` |
| `Features/Twitch/NotificationPagesTests` (I) | `TestMessageIsSent` (theory: mention `@everyone` with a text that contains `@everyone`; a role with a text that contains `<@&id>` of this role; one of the two notifications is paused). The JSON of the request has `allowed_mentions` with an empty `parse` and neither roles nor users, starts with the marker and does not contain the configured mention in addition to the text. No stream record changes, and success clears the error. Also `LastErrorIsShown` (encoded), unknown ID is no failure |
| `Components/PageWidthTests` (I) | The existing notification also has a long last error; the page with the additional button still fits 360 pixels |
| `Infrastructure/Database/MigrationTests` | Existing test covers the migration |

More tests of `TwitchAnnouncerTests`:

- `RejectedAnnouncementIsFinal` (theory: error code `50013` from Discord; Discord channel deleted with `DiscordGatewayStub.DeleteChannelAsync`; bot removed from the server): state `None` and the text of the error. After the cause is corrected (failure removed; another Discord channel selected; bot invited again) and further passes of the loop (`SynchronizeAsync`), there is still no further request. A new stream more than ten minutes later is announced once and clears the error.
- `GivenUpStartIsAnnouncedWhileLive`: reading title and game answers `503`, like in `TwitchEventTests.PermanentlyFailingEventIsGivenUp`. The start event arrives, the clock moves on by 16 minutes, and the event is given up; the reconciliation cannot record the stream yet. After Twitch answers again, the reconciliation records it: one message, state `Sent`, no deadline. The test fails when the origin is taken from `startEvent` alone.
- `StartDuringPauseCountsAsDiscovered` (theory: resumed 14 and 15 minutes after the start): the notification is paused in the database, so the subscription still delivers the start event, which has no effect. After resuming and reconciling: one message in the first case, none in the second.
- `ReaddedChannelIsNotAnnouncedAgain` (theory: start event processed; start event given up): the stream was announced once. More than 15 minutes after its start, the notification is deleted and the channel added again through `TwitchNotificationService`. The stream is recorded for the new notification, and there is still one message in total.
- `DiscoveredRestartIsOnlyAnnouncedWhenRecent` (theory: reconciled 14 and 15 minutes after the restart): the first start comes from an event and stays `Pending`, because Discord is unreachable. The connection to Twitch is lost, the stream restarts five minutes later under a new ID, and the clock moves on. The reconciliation after reconnecting continues the record, and Discord becomes reachable: one message in the first case, none in the second. Twitch lists the stream as live in both cases, so that only the deadline can prevent the message.
- `StopDuringRequestStoresMessage`: `DiscordRestClientStub.Gate` holds the request for the message. The test calls `StopAsync` of the running `TwitchEventService` itself, which cancels its token before it returns, asserts that the stop is not completed, opens the gate and awaits it. Then it restarts the application on the same database. One message in total, state `Sent`, stored channel and message ID, no error.
- `OutcomeIsStoredAfterDatabaseFailure`: `DatabaseFailureInterceptor` fails the `UPDATE` commands on `TwitchStreams` that contain `DiscordMessageId`, so recording the stream and the claim still work. After at least two failures there is one message; after the failure is removed, state `Sent`, the stored ID, still one message and no error.
- `ClosedPageDoesNotCancelTestMessage` (theory: cancelled while Twitch is asked for title and game; cancelled while `DiscordRestClientStub.Gate` holds the message): `SendTestAsync` is called directly with a notification that has an old error. In the first case it ends with an `OperationCanceledException`, without a message and with the old error. In the second case it completes after the gate is opened: one message, error cleared.
- `UnconfirmedAnnouncementStaysPending` (theory: Twitch answers `503`; Twitch rejects the credentials): a start from an event is delayed for more than 15 minutes, then Discord becomes reachable while the request that confirms the stream fails. No message, state `Pending`, `LastError` unchanged. One message after Twitch answers again, by the retry alone in the first case, and after saving valid credentials in the second.

Existing tests with a `TwitchApplication` without `Server` run without a bot and use the Discord channel `0`. Their announcements get the outcome `NotAvailable` and are repeated in the background as long as the stream is live, without a request to Twitch or Discord. Check in CI that no existing test counts on an idle loop.

## Out of scope

- Editing the message, refreshing the preview, the end of a stream: #11. A corrected title therefore changes the record and the overview, but not a message that was sent already.
- Closing the message of a deleted notification (#17) and refreshing changed names (#18).
- Storing the address of the box art. #11 may need it, because its refresh must not ask the Twitch API.

## Open questions

_None._

## Notes

- **Preview at the start**: the image server usually has no preview in the first minutes of a stream, so many announcements will have none until #11 refreshes it. Criterion 5 asks for a complete message in this case, so the plan leaves it out instead of showing the grey placeholder of Twitch.
- Criterion 1 holds for a normal stop and for a crash before the claim or after the outcome is stored. After a crash in between, which is the duration of the request to Discord, the message is not repeated, as the maintainer decided. The same applies when the container is killed because the request outlasts the time that its runtime grants for stopping. Discord.Net 3.20.2 offers no way to send a nonce that Discord enforces, which would have solved it.
- Both dependencies (#8, #9) are closed and their code is on the branch. None of the criteria already holds. For criterion 8, only starts found by the reconciliation are followed up today.
- Not verifiable here, because no real Discord server is available: that external images in a V2 message need no *Embed Links* permission. Concept 6.1 does not list it. One test message on a real server confirms it.
- **Event given up**: the mark is found as long as the event is stored, which is one day after its receipt (`EventRetention`, existing). The rule for discovered streams would only apply when the stream has been live for more than a day and Twitch could not be asked for title and game during all of that time, or right after a downtime of more than a day. Concept 6.4 names the day. Lifting it needs no other design, only a longer retention.
- An event whose content cannot be read is given up at once. When not even its stream ID can be read, it cannot be assigned, so its stream counts as discovered. Twitch does not send such events normally.
- `05-plan-reviewer.md` suggests deciding by the stored event of the same stream ID alone. The plan adds the mark, because the event is also stored after it was processed for a notification that was deleted meanwhile; see the table under `StartAsync`.
- A start from an event that could not be announced before its notification was paused is announced after resuming, when the stream is still live. This follows from the maintainer's first answer; while paused, nothing is sent.
- A stream that was discovered too late and restarts within ten minutes with an event is announced then, because there is no message that could continue. It is still announced at most once.
- **Timeouts** (review, finding 6): a request that hangs while connecting, or a slow name resolution, still ends as `Unknown` after `MessageTimeout`, although nothing was sent; the exception does not tell the difference. Because the connection of the bot is checked first, this is limited to the time until Discord.Net notices that its connection is lost, and to failures that only affect REST. The announcement is then not repeated, in line with the maintainer's second answer.
- **Ended stream after a pause** (review, finding 11), accepted knowingly: when a notification is paused before its announcement was sent, the stream ends meanwhile, and the notification is resumed within five minutes of the start, the stream can still be announced although it is over. The end was not received, and an answer of Twitch within these five minutes could be outdated itself, so asking would delay normal announcements without certainty.
- The bot being removed while the request runs, or before Discord has reported it, leads to an answer of Discord with an error code; it is `Rejected` as well, with the text for that code.
- The warning `missing-directory` of the Twitch page already says that the bot is not connected to the server. It fits a removed bot, so it stays.
- Hosted services stop in the reverse order of their registration (`AddPenguBot` before `AddPenguTwitch`), so the announcement is completed before the bot disconnects.
- Announcements are sent one after the other. An unresponsive service delays the others by its timeouts (usually at most about 40 seconds per notification), but does not prevent them.
- Docker is not available in this environment, so the integration tests only run in CI.

## Revision

Findings of `05-plan-reviewer.md`:

| # | Severity | How the plan addresses it |
|---|---|---|
| 9 | blocking | Connected without the server is `Rejected`, with the text of answer 6, and therefore final. Not connected and known without its member stay `NotAvailable`. An outage of the server is `NotAvailable` too, because it passes by itself. Table of states under `ServerMessageSender`; concept 6.4; `docs/twitch.md`. Tests `ServerMessageSenderTests.ServerStateDecides` and the additional case of `TwitchAnnouncerTests.RejectedAnnouncementIsFinal` |
| 10 | blocking | The exception is gone, as the lead decided: a start whose event was given up counts as coming from an event (`TwitchEvent.GivenUpNotificationId`). Events processed while paused, and events of a deleted notification, are defined under `StartAsync`; concept 6.4 states the rules. Tests `TwitchAnnouncerTests.GivenUpStartIsAnnouncedWhileLive`, `.StartDuringPauseCountsAsDiscovered`, `.ReaddedChannelIsNotAnnouncedAgain` |
| 11 | note | Accepted knowingly, with the reason under *Notes* |
| 12 | note | Adopted: a test message is completed like an announcement once its request has started; before that, a cancellation changes nothing. `SendAsync` takes a duration instead of a token. Test `TwitchAnnouncerTests.ClosedPageDoesNotCancelTestMessage` |

Findings 1 to 8 of `03-plan-reviewer.md` were closed by the last review; their solutions are unchanged.

Answers of the maintainer:

| Answer | In this plan |
|---|---|
| 1: a start that came from an event is announced as long as the stream is live; 15 minutes only for discovered streams | `AnnouncementDeadline`, set by the recorder from the origin of the latest start, also for an event that was given up; confirmation of a late announcement; concept 6.4 and 8 |
| 2: an unknown outcome is not repeated and shown as an error | State `None` with `LastError`; concept 6.4 |
| 3: a test message is possible while the notification is paused | `SendTestAsync`; concept 6.5 |
| 4: texts accepted | *Texts* |
| 5: an error that does not resolve itself is final; nothing is sent until the next stream | Outcome `Rejected`; concept 6.4; `docs/twitch.md` |
| 6: `The bot is not a member of the server.`; answer 5 applies | *Texts*; table of states under `ServerMessageSender` |

## Follow-up candidates

_None._
