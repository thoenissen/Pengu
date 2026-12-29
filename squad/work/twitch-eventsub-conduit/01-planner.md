Role: planner
Commit: 56c8226391d6bcd1aaf02cb72c8d4946bcb65f25
Verdict: open questions

## Goal

Once an administrator has saved valid Twitch credentials, Pengu keeps a connection to Twitch open by itself and records when a configured channel goes live, changes title or game, and goes offline. Events missed during a downtime are recovered. The settings page says whether Twitch accepts the credentials, and the overview shows the state of the Twitch connection. Nothing is announced yet (#10), and notifications cannot be added in the web interface yet (#9), so until then they only exist as database rows.

## Acceptance criteria

All test classes are in `tests/Pengu.Tests/Features/Twitch`. "(I)" marks `Category=Integration`, because the behavior needs PostgreSQL.

| # | Criterion | Met by | Test |
|---|---|---|---|
| 1 | After the welcome message, the session is assigned within ten seconds | Token and conduit are obtained before the WebSocket is opened, so only one request follows the welcome; it has a deadline of ten seconds after the welcome | `EventSubServiceTests.SessionIsAssignedAfterWelcome`, `.LateAssignmentLeadsToNewSession` (I) |
| 2 | A missing keepalive or a lost connection leads to a new session; subscriptions are kept | Receive timeout in `EventSubConnection`, reconnect loop in `EventSubService`; the conduit is reused | `EventSubConnectionTests.MissingKeepaliveEndsConnection`; `EventSubServiceTests.LostConnectionLeadsToNewSession`, `.MissingKeepaliveLeadsToNewSession` (I) |
| 3 | A reconnect message moves to the new connection without losing events; old one closed only after the new welcome | Both connections are read in parallel until the new session is assigned | `EventSubServiceTests.ReconnectMessageKeepsEvents` (I) |
| 4 | A deleted conduit is recreated with all its subscriptions | `EventSubService` compares the stored ID with the conduits at Twitch before connecting; the reconciliation detects a missing conduit | `EventSubServiceTests.DeletedConduitIsRecreatedWithSubscriptions`, `.ConduitDeletedWhileConnectedIsRecreated` (I) |
| 5 | A message delivered twice is processed once | Message ID is the primary key; insert ignores conflicts; the effect and the processed time are saved in one transaction | `TwitchEventTests.DuplicateIsProcessedOnce`, `.EventIsNotProcessedAgainAfterRestart` (I) |
| 6 | Receiving does not wait for the Twitch API or Discord | The receiving loop only writes to the database and signals a second background service | `TwitchEventTests.ReceivingContinuesWhileTwitchApiBlocks` (I) |
| 7 | Start recorded with title and game, change updates them, end recorded | `TwitchStreamRecorder` | `TwitchStreamRecorderTests` (I), end to end in `TwitchEventTests.StreamIsRecorded` (I) |
| 8 | A restart within ten minutes continues the same record | `TwitchStreamRecorder` | `TwitchStreamRecorderTests.RestartWithinTenMinutesContinuesRecord`, `.LaterRestartCreatesRecord` (I) |
| 9 | Reconciliation restores missing and revoked subscriptions, removes orphaned ones of its own conduit, records missed starts and ends | `TwitchReconciler` | `TwitchReconcilerTests` (I) |
| 10 | Missing or invalid credentials do not stop the application; the state is shown; saving valid ones connects without a restart | `EventSubService` never throws out of its loop and is woken by `TwitchSettingsService.SaveAsync`; `Home` shows the state | `EventSubServiceTests.SavingCredentialsConnects` (I); `HomeTests.ShowsTwitchStatus`; `SettingsPageTests.ShowsResultOfCheck` (I) |
| 11 | Tests run against a fake Twitch API and a fake WebSocket server | `TwitchServerStub`, a Kestrel server on a free loopback port | used by all classes above |

The scope item "verify this against the real API before building on it" is open question 1.

## Approach

No new project and no new package: `HttpClient` factory, `ClientWebSocket` and `System.Text.Json` come with ASP.NET Core. `Program.cs` stays unchanged; everything is registered in `AddPenguTwitch()`.

### Files

`src/Pengu/Features/Twitch` (existing folder; two subfolders, because about 25 types are added):

| File | Purpose |
|---|---|
| `TwitchOptions.cs` | Addresses of Twitch, deadlines and delays. Like `AccessOptions` not bound to the configuration, so it adds no environment variable; only tests change it |
| `TwitchNotification.cs`, `TwitchMention.cs` (enum), `TwitchStream.cs`, `TwitchEvent.cs` | Entities, see *Data and configuration* |
| `TwitchConnectionStatus.cs`, `TwitchConnectionStatusProvider.cs` | State for the overview, held in memory by a singleton, like `BotStatusProvider`. The overview must not need the database (`ApplicationTests` renders it without one) |
| `TwitchSignals.cs` | Singleton that wakes the two background services: settings changed, event stored, reconciliation requested, new session needed. Repeated signals are coalesced. #9 calls the reconciliation request after changing a notification |
| `TwitchCredentialsCheck.cs` (enum) | Result of the check on the settings page: accepted, rejected, not available |
| `TwitchStreamRecorder.cs` | Scoped. The rules for start, change, end and restart of a stream |
| `TwitchReconciler.cs` | Scoped. Compares subscriptions and live state |
| `TwitchEventService.cs` | `BackgroundService`: processes stored events and runs the reconciliation |
| `Api/TwitchTokenProvider.cs` | Singleton. Obtains the app access token, caches it per credentials, renews it before it expires and after a 401 |
| `Api/TwitchApiClient.cs` | The only class that calls Helix |
| `Api/*.cs` | One file per response type, `TwitchApiException` with the status code, `TwitchCredentialsRejectedException` |
| `EventSub/EventSubConnection.cs` | One WebSocket: connect, wait for the welcome, read messages, detect the missing keepalive, close |
| `EventSub/EventSubMessage.cs` | Parsed metadata plus the original text |
| `EventSub/EventSubService.cs` | `BackgroundService`: conduit, session, reconnecting |

Changed: `TwitchServiceCollectionExtensions`, `TwitchSettingsService` (signals after saving), `Components/Pages/Settings.razor(.cs)`, `Components/Pages/Home.razor(.cs)`, `PenguDbContext` (three sets, configuration of the entities), the documentation comment of `Setting` (it now also holds a value that is not editable).

### Twitch API

| Call | Use |
|---|---|
| `POST id.twitch.tv/oauth2/token` (`client_credentials`, form body) | Token. 400, 401 and 403 mean rejected credentials; everything else is a temporary failure |
| `GET`/`POST helix/eventsub/conduits` | Check the stored conduit, create one with `shard_count` 1 |
| `GET helix/eventsub/conduits/shards?conduit_id=` | Hourly check that the conduit exists and its shard is enabled |
| `PATCH helix/eventsub/conduits/shards` | Assign the session to shard `0`. It answers 202 even when the shard was not updated, so a non-empty `errors` array is a failure |
| `GET`/`POST`/`DELETE helix/eventsub/subscriptions` | Filter by `conduit_id`; follow the cursor (the page size is not configurable) |
| `GET helix/streams?user_id=` | Live state; at most 100 IDs per request, with `first=100` |
| `GET helix/channels?broadcaster_id=` | Title and game; at most 100 IDs per request |

- **Title and game always come from `helix/channels`**, both for `stream.online` and in the reconciliation. It returns them whether or not `helix/streams` already lists the stream. One source also prevents the reconciliation from replacing a value with an older one of the other endpoint.
- A 401 of Helix discards the token and repeats the request once. Every request has a timeout of ten seconds.
- Subscription versions: `stream.online` 1, `stream.offline` 1, `channel.update` **2**.
- The client secret is only sent in the body, the token only in the header. Neither they nor the reconnect address are logged.

### Connection (`EventSubService`)

Loop, which catches every exception except the one of the shutdown; an unhandled one would stop the host:

1. Read the credentials. Without them: state *not configured*, wait for the signal of the settings.
2. Obtain the token. Load the conduit ID from the setting `Twitch.ConduitId` and look it up in `GET conduits`; if it is missing there, create a conduit and store the new ID. This also covers a changed client ID, because the conduit of another application is not listed. Other conduits are never deleted.
3. Connect, wait for the welcome (deadline ten seconds), assign the session (deadline ten seconds from the welcome). Reading starts right after the welcome and runs next to the assignment.
4. State *connected*, request a reconciliation.
5. Until the connection ends: store `notification` messages and signal; on `revocation` log type and reason and request a reconciliation; on `session_reconnect` see below; ignore unknown message types and fields.
6. After a failure or loss: state *disconnected*, wait, start again. The delay starts at one second and doubles up to two minutes. It returns to one second only after a session lasted one minute; otherwise a session that Twitch closes right away would cause a tight loop. Saved settings end the delay and also a running connection.

Rejected credentials use the state *credentials rejected* and the longest delay, so a temporary false rejection heals itself.

Details:

- **Missing keepalive**: no message for the `keepalive_timeout_seconds` of the welcome plus five seconds. The real server sends the keepalive exactly at the limit (see *Notes*). WebSocket pings do not count.
- **No outgoing messages**: Twitch closes a connection that sends anything except pongs. `ClientWebSocketOptions.KeepAliveInterval` is set to zero; .NET answers pings on its own.
- **Reconnect message**: open the given address unchanged, wait for its welcome, assign its session as well, then close the old connection. The old one is read all the time, and duplicates are dropped by message ID. The documentation does not say whether the session ID changes for a conduit; assigning in every case is correct for both. If the new connection fails, the service continues with step 2 and reads the old one until the new session is assigned or Twitch closes it.
- **Storing fails**: the connection is dropped and established again. The reconciliation then recovers what was lost.
- **Shutdown**: a normal close with a short deadline. The conduit stays.

### Processing (`TwitchEventService`)

One loop for events and reconciliation, so the two never change a stream at the same time and no locks are needed.

- On startup it first processes events that an earlier run left behind, then reconciles. Afterwards it waits for a signal or for the hour to pass.
- Events are processed in the order they were received. The change and `ProcessedAt` are saved together.
- A temporary failure (network, timeout, 429, 5xx, missing or rejected credentials) keeps the event and is tried again with increasing delays. Any other failure is logged, and the event counts as processed, so it cannot block the queue.
- Events without an active notification are marked as processed without an effect.
- Events received more than one day ago are deleted with every reconciliation.

### Recording streams (`TwitchStreamRecorder`)

A record has `StartedAt` (first start), `LiveSince` (start of the current Twitch stream, later than `StartedAt` after a restart), `EndedAt` and the ID of the current Twitch stream.

- **Start** (only type `live`): ID already recorded: nothing. Last record ended at most ten minutes before the start in the event: continue it (new ID, new `LiveSince`, no end). Another record still open: normally its end event is only late, so continue it, too. While a reconciliation after an interruption is outstanding, the end can be much older; the rule for a missed end below decides then. Otherwise add a record. Title and game are read from the API in all cases that change something.
- **Change**: updates title and game of the open record; without one it has no effect.
- **End**: `EndedAt` is the time of the message, because the event contains none. An end whose stream ID differs from the open record is ignored; it belongs to the stream before a restart.

### Reconciliation (`TwitchReconciler`)

1. `GET shards`: when the conduit is gone or its shard is not enabled, request a new session. That session creates the conduit and triggers the next reconciliation.
2. Subscriptions of the own conduit: create the missing ones for every notification that is not paused, delete enabled ones without such a notification. Entries that are not enabled count as missing; Twitch lists them for some days, so they are ignored rather than deleted. 409 counts as success. Any other failure is logged and does not stop the remaining ones.
3. Live state of all active notifications:
   - live and not recorded: start, as above;
   - live with the recorded ID: update title and game;
   - live with the recorded ID, but recorded as ended more than five minutes ago: open the record again, because the end was wrong;
   - live with a start before `LiveSince` and another ID: outdated answer, ignore;
   - recorded as open but not live: end it, unless `LiveSince` is less than five minutes ago. Then the reconciliation is repeated after five minutes instead of one hour.
   - open record, but another stream is live: the end was missed, see open question 3. For option A, `EventSubService` keeps the time of the last message of the connection that was lost. The old stream was still live then, so the record is continued when the new stream started at most ten minutes after it. After a restart of the application this time is unknown, and a new record is added.

The five minutes protect a fresh event against an answer of `helix/streams` that is not up to date yet. The documentation gives no number for this delay; it is an assumption and stands in `TwitchOptions`.

### Web interface

- **Settings**: the form stays static. Saving stores the values as today, then requests a token with them and shows the result (open question 2). Opening the page does not call Twitch.
- **Overview**: a second line `Twitch: <state>` with `id="twitch-status"`, below the bot.

## Discord surface

_None._

## Data and configuration

One migration, `AddTwitchNotifications`, for the entities of concept 8. All columns named there are added now, because the issue references that model; #9 to #11 fill the ones that are unused so far.

| Entity | Columns |
|---|---|
| `TwitchNotification` | `Id`, `TwitchUserId` (unique), `Login`, `DisplayName`, `DiscordChannelId`, `Mention` (none, role, everyone), `MentionRoleId?`, `Text`, `IsPaused`, `LastError?` |
| `TwitchStream` | `Id`, `NotificationId` (deleted with the notification), `TwitchStreamId`, `Title`, `Game`, `StartedAt`, `LiveSince`, `EndedAt?`, `DiscordChannelId?`, `DiscordMessageId?`. A unique filtered index allows one open stream per notification |
| `TwitchEvent` | `MessageId` (primary key), `Type`, `Content` (the whole message as text), `ReceivedAt`, `ProcessedAt?`; index for unprocessed events |

- Times are `DateTimeOffset` in UTC. Twitch sends nanoseconds; .NET and PostgreSQL cut them off.
- Events are inserted with `ON CONFLICT DO NOTHING`, because two connections can deliver the same message at the same time during a reconnect.
- New setting `Twitch.ConduitId`: not editable, not secret, not shown.
- No new environment variable.

## Concept and documentation

| Document | Change |
|---|---|
| `docs/concept.md` 6.2 | How a missed end is recorded (after question 3). Repeat of the reconciliation after five minutes |
| `docs/concept.md` 7 | Settings: when the credentials are checked (after question 2) |
| `docs/concept.md` 8 | Stream: start after the last restart |
| `docs/twitch.md` (new) | Create the Twitch application: account with 2FA, developer console, name, redirect address (required by the form, not used), client type *Confidential*, client ID, new secret, entering both on the settings page, meaning of every state. One application per installation: Twitch forbids sharing a client ID, and an application has at most five conduits |
| `docs/architecture.md` | Table of folders, new section *Twitch* (two background services, storing before processing, one loop for events and reconciliation), startup step 3, settings |
| `docs/operations.md` | Link to `twitch.md`; outgoing connections to `id.twitch.tv`, `api.twitch.tv` and `eventsub.wss.twitch.tv` (WebSocket); `/health` does not cover Twitch |
| `README.md` | Feature note and list of documents |

`docs/discord.md` stays unchanged.

## Tests

### Infrastructure

- `TwitchServerStub`: Kestrel on `127.0.0.1:0` with the token endpoint, the Helix endpoints above and the WebSocket. It keeps conduits, shards, subscriptions, streams and channels in memory and logs requests in order. Like Twitch, it closes a session with 4003 that is not assigned in time, rejects unknown tokens with 401, answers 409 and 404, and reports a shard error for an unknown session. Tests can send any message, stop the keepalives, drop a connection, delete a conduit, hold an API answer and choose the timeouts.
- `PenguApplicationFactory`: property `Twitch` (`TwitchServerStub?`). Without it, the two background services are removed and the addresses point to a closed loopback port. Existing tests save credentials and must never reach the real Twitch.
- Tests shorten the times through `TwitchOptions` and wait for a condition instead of a fixed time.

### Without a database

- `EventSubConnectionTests`: welcome is parsed; missing welcome, missing keepalive and a closed connection end the reading; a message in several frames is joined; a ping does not count as a keepalive; the client sends nothing but pongs.
- `TwitchApiClientTests`: a token is reused, renewed before it expires and after a 401, and requested once by simultaneous callers; a second 401 fails; rejected credentials and a temporary failure are told apart; `errors` of the shard update is a failure; all pages of the subscriptions are read; more than 100 channels are split.
- `HomeTests.ShowsTwitchStatus`: text for every state. `ShowsBotStatus` needs the new registration.
- `MigrationTests.ModelMatchesMigrations` exists and covers the migration.

### Integration

- `EventSubServiceTests`: rows 1 to 4 and 10 of the table; the token and conduit requests precede the WebSocket connection; the conduit is reused after a restart of the application; changed credentials use a new conduit; missing credentials, rejected credentials and an unreachable Twitch leave the application running, each with its state; a session that is closed right away does not reset the delay.
- `ReconnectMessageKeepsEvents`: one event on the old connection after the reconnect message, one on the new one, one on both; all are stored once, and the stub saw the old connection open until the new welcome was sent.
- `TwitchEventTests`: rows 5 to 7; a temporary API failure delays an event and keeps the order; a malformed event does not block the next one; events of a paused or unknown channel have no effect; events older than a day are deleted.
- `TwitchStreamRecorderTests`: start, change, end; restart after exactly ten minutes and after a moment more; an end of the stream before a restart is ignored; a start that arrives before the end of the previous stream; a change without an open stream; types other than `live`.
- `TwitchReconcilerTests`: missing, revoked and orphaned subscriptions; a subscription of another conduit is kept; a paused notification has none; one failing subscription does not stop the others; missed start, missed end; a missed restart after a short interruption, after a long one and after a restart of the application; every branch of the five minutes; a revocation message triggers it.
- `SettingsPageTests.ShowsResultOfCheck`: accepted, rejected, not available.
- `TwitchSecretsTests`: with all log levels, neither the client secret nor the token appears in the logs or on a page, for accepted and rejected credentials and a failing API. This follows `SecretsTests`, which runs without a database.

Docker is not available in the sandbox, so CI is the first place that runs the integration tests with containers. PostgreSQL 16 is installed under `/usr/lib/postgresql/16/bin`; the implementer can start it and point `PostgresFixture` at it for a local run, without committing that change.

## Out of scope

- Adding, pausing and deleting notifications and the list of live channels on the overview (#9).
- Messages in Discord, also for streams the reconciliation finds (#10, #11).
- `conduit.shard.disabled`: the subscription would only report what the connection notices itself.

## Open questions

### 1. How is the conduit verified against the real Twitch API?

The issue asks for this before building on it. The agents have no Twitch credentials. What could be checked without them is listed under *Notes*; not checked are assigning a WebSocket session to a conduit with only an app access token, and receiving an event through it. The current documentation describes exactly this combination.

- **A (recommended): provide a throwaway Twitch application.** Create one in the Twitch developer console and add its client ID and secret as environment variables of the cloud environment, not in the chat. They only reach a new session, so the run continues there from its last push. The implementer runs a short script outside the repository first: token, conduit, session, assignment, subscription, event, cleanup. Delete the application afterwards.
- **B: run the script yourself.** The implementer writes it, you run it with your own credentials and report the result. The credentials stay with you; the run waits for you.
- **C: build without the check.** The first check is your installation after the merge. If Twitch rejects the approach, the overview shows *Disconnected*, and the connection has to be redesigned.

### 2. How does the settings page check the credentials?

- **A (recommended): check on every save, always store.** The page answers "The settings were saved." and one of "Twitch accepted the credentials.", "Twitch rejected the credentials. Check the client ID and the client secret." or "The credentials could not be checked, because Twitch did not answer." Saving works while Twitch is down, and a typing error is visible at once.
- **B: only store accepted credentials.** Wrong values never replace working ones, but nothing can be saved while Twitch is not reachable.
- **C: a separate button "Check".** Saving stays as it is; whoever does not press the button only sees the problem on the overview.

This includes the texts of the overview: "Twitch: Not configured", "Credentials rejected", "Connecting", "Connected", "Disconnected".

### 3. Which end does a stream get when Pengu missed it?

Twitch does not tell when a stream ended. #11 will show the duration in the message.

- **A (recommended): the time at which Pengu notices it.** The duration can be too long, by up to the length of the downtime. If the channel is already live with another stream, the old one ends at the start of the new one. The new stream continues the old record only when the end is certain to be less than ten minutes before it, which Pengu only knows for interruptions of the connection, not after a restart of the application. Otherwise it is a new stream with its own announcement (#10).
- **B: read the length of the recording from Twitch, otherwise as A.** Exact for channels that store their streams; more requests and another special case.
- **C: mark the end as unknown.** The message would say that the stream has ended, without a duration. This changes concept 6.4.

## Notes

- **No solution was suggested** in the prompt or in `00-lead.md`.
- **Checked against the real Twitch on 2026-12-29, without credentials:**
  - `wss://eventsub.wss.twitch.tv/ws` answers from the sandbox with a ping and `session_welcome` (`keepalive_timeout_seconds` 10).
  - A session that is not used is closed after ten seconds with 4003 `connection unused`. This also happens with `?keepalive_timeout_seconds=30`, so that parameter does not extend the time for the assignment.
  - The keepalive arrived 10.0 seconds after the welcome, which is exactly the announced timeout.
  - A client that does not answer the ping is closed with 4002.
  - The welcome contains a field `recovery_url` that is not documented; the plan ignores it.
  - The token endpoint answers an unknown client ID with 400 `invalid client`. That a wrong secret gives 403 is not checked; the plan treats both the same.
  - The conduit endpoints answer 401 without a valid token.
- **From the documentation** (dev.twitch.tv, read on 2026-12-29): updating shards requires an app access token and accepts the method `websocket` with a `session_id`; conduit subscriptions take an app access token; `stream.offline` contains the stream ID; `helix/streams` leaves out streams that Twitch restricts from discovery. The reconciliation would end such a stream although it is still live; there is no other source for the live state.
- **Only streams of type `live`** are recorded, no reruns or premieres. `helix/streams` only returns this type, so the reconciliation could not follow the others.
- **Paused notifications**: a stream that is live when its notification is paused stays open in the database and is corrected by the first reconciliation after resuming. #9 has to leave paused channels out of the list of live ones.
- **For #9**: login and display name are not updated when a channel is renamed, although the events and the API contain the current ones.
- The issue has no comments. #5 and #7, on which it depends, are closed and merged.

## Revision

_N/A._

## Follow-up candidates

_None._
