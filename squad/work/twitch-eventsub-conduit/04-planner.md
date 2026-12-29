Role: planner
Commit: 8553966ca49cdfb0e62e6426ac121f0bc3f063d4
Verdict: plan ready

## Goal

Once an administrator has saved valid Twitch credentials, Pengu keeps a connection to Twitch open by itself and records when a configured channel goes live, changes title or game, and goes offline. Starts and ends missed during a downtime are recovered; a missed end is recorded without a time. The settings page says whether Twitch accepts the credentials, and the overview shows the state of the Twitch connection. Nothing is announced yet (#10), and notifications cannot be added in the web interface yet (#9), so until then they only exist as database rows.

## Acceptance criteria

New test classes are in `tests/Pengu.Tests/Features/Twitch`; `HomeTests` and `SettingsPageTests` exist in `tests/Pengu.Tests/Components` and are extended. "(I)" marks `Category=Integration`, because the behavior needs PostgreSQL.

| # | Criterion | Met by | Test |
|---|---|---|---|
| 1 | After the welcome message, the session is assigned within ten seconds | Token and conduit are obtained before the WebSocket is opened, so only one request follows the welcome; it has a deadline of ten seconds after the welcome | `EventSubServiceTests.SessionIsAssignedAfterWelcome`, `.LateAssignmentLeadsToNewSession` (I) |
| 2 | A missing keepalive or a lost connection leads to a new session; subscriptions are kept | Receive timeout in `EventSubConnection`, reconnect loop in `EventSubService`; the conduit is reused | `EventSubConnectionTests.MissingKeepaliveEndsConnection`; `EventSubServiceTests.LostConnectionLeadsToNewSession`, `.MissingKeepaliveLeadsToNewSession` (I) |
| 3 | A reconnect message moves to the new connection without losing events; old one closed only after the new welcome | Both connections are read in parallel until the new session is assigned | `EventSubServiceTests.ReconnectMessageKeepsEvents` (I) |
| 4 | A deleted conduit is recreated with all its subscriptions | `EventSubService` looks the stored ID up at Twitch before connecting; the reconciliation detects a missing conduit | `EventSubServiceTests.DeletedConduitIsRecreatedWithSubscriptions`, `.ConduitDeletedWhileConnectedIsRecreated` (I) |
| 5 | A message delivered twice is processed once | Message ID is the primary key; insert ignores conflicts; the effect and the processed time are saved in one transaction | `TwitchEventTests.DuplicateIsProcessedOnce`, `.EventIsNotProcessedAgainAfterRestart` (I) |
| 6 | Receiving does not wait for the Twitch API or Discord | The receiving loop only writes to the database and signals a second background service | `TwitchEventTests.ReceivingContinuesWhileTwitchApiBlocks` (I) |
| 7 | Start recorded with title and game, change updates them, end recorded | `TwitchStreamRecorder` | `TwitchStreamRecorderTests` (I), end to end in `TwitchEventTests.StreamIsRecorded` (I) |
| 8 | A restart within ten minutes continues the same record | `TwitchStreamRecorder` | `TwitchStreamRecorderTests.RestartWithinTenMinutesContinuesRecord`, `.LaterRestartCreatesRecord` (I) |
| 9 | Reconciliation restores missing and revoked subscriptions, removes orphaned ones of its own conduit, records missed starts and ends | `TwitchReconciler` | `TwitchReconcilerTests` (I) |
| 10 | Missing or invalid credentials do not stop the application; the state is shown; saving valid ones connects without a restart | `EventSubService` never throws out of its loop and is woken by `TwitchSettingsService.SaveAsync`; `Home` shows the state | `EventSubServiceTests.SavingCredentialsConnects` (I); `HomeTests.ShowsTwitchStatus`; `SettingsPageTests.ShowsResultOfCheck` (I) |
| 11 | Tests run against a fake Twitch API and a fake WebSocket server | `TwitchServerStub`, a Kestrel server on a free loopback port | used by all classes above |

The four triggers of the reconciliation named in the scope of the issue:

| Trigger | Test |
|---|---|
| Startup | `TwitchReconcilerTests.StartupRecordsMissedStart` (I): the stub refuses the WebSocket, so no session can trigger it |
| New session | `EventSubServiceTests.LostConnectionLeadsToNewSession` (I): a stream started during the interruption is recorded |
| Change of the settings | `EventSubServiceTests.SavingCredentialsConnects` (I): the subscriptions of a notification exist afterwards; `.SavingSameCredentialsKeepsConnection` (I), see *Tests* |
| Hourly | `TwitchReconcilerTests.PeriodicRunRepairsSubscription`, `.PeriodicRunRecordsLostStartAndEnd` (I) |

The scope item "verify this against the real API before building on it" is dropped: the maintainer decided to build without the check. The first check is the first installation, see *Notes*.

## Approach

No new project and no new package: `HttpClient` factory, `ClientWebSocket` and `System.Text.Json` come with ASP.NET Core. `Program.cs` stays unchanged; everything is registered in `AddPenguTwitch()`.

### Files

`src/Pengu/Features/Twitch` (existing folder; two subfolders, because about 25 types are added):

| File | Purpose |
|---|---|
| `TwitchOptions.cs` | Addresses of Twitch, deadlines, delays and the intervals below. Like `AccessOptions` not bound to the configuration, so it adds no environment variable; only tests change it |
| `TwitchNotification.cs`, `TwitchMention.cs` (enum), `TwitchStream.cs`, `TwitchEvent.cs` | Entities, see *Data and configuration* |
| `TwitchConnectionStatus.cs` (enum), `TwitchConnection.cs` | Singleton, written by `EventSubService`: state for the overview, conduit in use, last sessions. The overview must not need the database (`ApplicationTests` renders it without one) |
| `TwitchSignals.cs` | Singleton that wakes the two background services: settings changed, event stored, reconciliation requested, session unusable (with the session ID). Repeated signals are coalesced. #9 calls the reconciliation request after changing a notification |
| `TwitchCredentialsCheckService.cs`, `TwitchCredentialsCheckResult.cs` (enum) | Check for the settings page: accepted, rejected, not available |
| `TwitchStreamRecorder.cs` | Scoped. The rules for start, change, end and restart of a stream |
| `TwitchCoverage.cs` | Singleton. Knows since when the end of a channel's stream would certainly be received, see *Last certain time* |
| `TwitchReconciler.cs` | Scoped. Compares session, subscriptions and live state |
| `TwitchEventService.cs` | `BackgroundService`: processes stored events and runs the reconciliation |
| `Api/TwitchTokenProvider.cs` | Singleton. Obtains the app access token, caches it per credentials (ID and secret), renews it before it expires and after a 401 |
| `Api/TwitchApiClient.cs` | The only class that calls Helix |
| `Api/*.cs` | One file per response type, `TwitchApiException` with the status code, `TwitchCredentialsRejectedException` |
| `EventSub/EventSubConnection.cs` | One WebSocket: connect, wait for the welcome, read messages, detect the missing keepalive, close |
| `EventSub/EventSubSession.cs` | An assigned session: session ID, conduit ID, client ID, time of the assignment, time of the last message, whether it has ended |
| `EventSub/EventSubMessage.cs` | Parsed metadata plus the original text |
| `EventSub/EventSubService.cs` | `BackgroundService`: conduit, session, reconnecting |

Changed: `TwitchServiceCollectionExtensions`, `TwitchSettingsService`, `Components/Pages/Settings.razor(.cs)`, `Components/Pages/Home.razor(.cs)`, `PenguDbContext` (three sets, configuration of the entities), the documentation comment of `Setting` (it now also holds a value that is not editable).

Times that are stored or compared come from `TimeProvider`, as in `Infrastructure/Access`. Waiting and deadlines use real time with the values of `TwitchOptions`.

### Twitch API

| Call | Use |
|---|---|
| `POST id.twitch.tv/oauth2/token` (`client_credentials`, form body) | Token. 400, 401 and 403 mean rejected credentials; everything else is a temporary failure |
| `GET`/`POST helix/eventsub/conduits` | Look up the stored conduit, create one with `shard_count` 1 |
| `GET helix/eventsub/conduits/shards?conduit_id=` | Check that the assigned session still receives events |
| `PATCH helix/eventsub/conduits/shards` | Assign the session to shard `0`. It answers 202 even when the shard was not updated, so a non-empty `errors` array is a failure |
| `GET`/`POST`/`DELETE helix/eventsub/subscriptions` | Filter by `conduit_id`; follow the cursor (the page size is not configurable) |
| `GET helix/streams?user_id=` | Live state; at most 100 IDs per request, with `first=100` |
| `GET helix/channels?broadcaster_id=` | Title and game; at most 100 IDs per request |

- **Title and game of a start always come from `helix/channels`**, both for `stream.online` and in the reconciliation. It returns them whether or not `helix/streams` already lists the stream. One source also prevents the reconciliation from replacing a value with an older one of the other endpoint.
- A 401 of Helix discards the token and repeats the request once. Every request has a timeout of ten seconds.
- **Answer delay**: the documentation does not promise that an answer reflects a change at once. The plan assumes that every answer is at most **five minutes** old. The value is an assumption and stands in `TwitchOptions`; every rule below that says "five minutes" uses it.
- Subscription versions: `stream.online` 1, `stream.offline` 1, `channel.update` **2**.
- The client secret is only sent in the body, the token only in the header. Neither they nor the reconnect address are logged.

### Connection (`EventSubService`)

Loop, which catches every exception except the one of the shutdown; an unhandled one would stop the host:

1. Read the credentials. Without them: state *not configured*, wait for the signal of the settings.
2. Obtain the token. Load the conduit ID from the setting `Twitch.ConduitId` and look it up in `GET conduits`; if it is missing there, create a conduit and store the new ID. This also covers a changed client ID, because the conduit of another application is not listed. Other conduits are never deleted.
   - A created ID is kept in memory together with its client ID until it is stored. If storing fails, the attempt fails, and the next one stores this ID instead of creating another conduit.
3. Connect, wait for the welcome (deadline ten seconds), assign the session (deadline ten seconds from the welcome). A rejected assignment is logged as a warning with the status and the message of Twitch, because this step is not verified against the real API. Reading starts right after the welcome and runs next to the assignment.
4. State *connected*, publish the `EventSubSession`, request a reconciliation.
5. Until the connection ends: store `notification` messages and signal; on `revocation` log type and reason and request a reconciliation; on `session_reconnect` see below; ignore unknown message types and fields. The time of the last message moves only after the message was handled, so a message that could not be stored does not count.
6. After a failure or loss: mark the session as ended, state *disconnected*, wait, start again. The delay starts at one second and doubles up to two minutes. It returns to one second only after a session lasted one minute; otherwise a session that Twitch closes right away would cause a tight loop.

Rejected credentials use the state *credentials rejected* and the longest delay, so a temporary false rejection heals itself.

Signals from outside:

- **Settings saved**: ends a running delay. A running connection is only ended when the stored credentials differ from the ones in use. With the same ones it stays, because an interruption can cost a stream its duration.
- **Session unusable**: carries the session ID and is ignored when it is not the ID that is assigned at that moment. A late signal therefore never ends a newer session.

Details:

- **Missing keepalive**: no message for the `keepalive_timeout_seconds` of the welcome plus five seconds. The real server sends the keepalive exactly at the limit (see *Notes*). WebSocket pings do not count.
- **No outgoing messages**: Twitch closes a connection that sends anything except pongs. `ClientWebSocketOptions.KeepAliveInterval` is set to zero; .NET answers pings on its own.
- **Reconnect message**: open the given address unchanged, wait for its welcome, assign its session as well, then close the old connection. The old one is read all the time, and duplicates are dropped by message ID. The documentation does not say whether the session ID changes for a conduit; assigning in every case is correct for both. The `EventSubSession` continues with the new ID, because nothing was interrupted; a reconciliation is requested all the same. If the new connection fails, the service continues with step 2 and reads the old one until the new session is assigned (also without an interruption) or Twitch closes it (then the session has ended).
- **Storing fails**: the connection is dropped and established again. The reconciliation then recovers what was lost.
- **Shutdown**: a normal close with a short deadline. The conduit stays.

### Processing (`TwitchEventService`)

One loop for events and reconciliation, so the two never change a stream at the same time and no locks are needed. Each round:

1. Process the unprocessed events in the order they were received, until none is left or one fails.
2. Run the reconciliation if it is due.
3. Wait for a signal, the next attempt of a failed event, or the time of the next reconciliation.

A failing event therefore delays the events behind it, but never the reconciliation. An event that waits while the reconciliation runs cannot turn a record back: starts older than the record are ignored, and ends are matched by stream ID (see *Recording streams*).

**The loop survives every exception except the one of the shutdown.** Reading the queue, processing, marking as processed, reconciling and deleting old events are all covered; a failure is logged and followed by a delay. Only a cancellation of the stopping token ends the loop; a timeout of `HttpClient` is also a `TaskCanceledException` and counts as a failure. Every attempt uses a new service scope, so a failed `DbContext` is not reused.

**Failing events.** The change and `ProcessedAt` are saved together, so a failed attempt has no effect. It is repeated with a delay that starts at one second and doubles up to **one minute**.

| Failure | What happens |
|---|---|
| Transient failure of the database (`NpgsqlException.IsTransient`, also as inner exception, as in `DatabaseMigrationService`) | Repeated without a limit. Nothing could be processed or marked meanwhile |
| Content that cannot be read | Given up at once |
| Everything else: network, timeout, any status of Twitch, missing or rejected credentials, unexpected exceptions | Repeated. Given up when the event was received more than ten minutes ago and failed at least three times |

Giving up means: logged as an error, marked as processed, and a reconciliation is requested, which takes over from the live state. In practice this only concerns starts. Changes and ends need no request to Twitch; title and game of a change are in the event.

**Events without an active notification** (none or paused) are marked as processed without an effect. Events that were given up or had no effect because of a pause also reset the coverage of their channel, see *Last certain time*; when the channel cannot be read, of all channels.

**Schedule of the reconciliation:**

- on startup, after every new session, after saving the settings, after a revocation, after giving up an event, on request (#9);
- one hour after the last run;
- once more after five minutes, when at the time of a run a session was assigned, a subscription was created or a recorded live stream started less than five minutes before. The first run finds what is visible at once, the second one no longer depends on outdated answers;
- after a temporary failure in any of its steps, with the same increasing delays as events, until it has completed.

Without credentials it is not run; saving them triggers it. Processed events received more than one day ago are deleted with every run.

### Recording streams (`TwitchStreamRecorder`)

Times of a record:

| Property | Meaning |
|---|---|
| `StartedAt` | First start |
| `LiveSince` | Start of the current Twitch stream; later than `StartedAt` after a restart |
| `IsLive` | Whether the stream is running. Needed because a missing end no longer means "running" |
| `EndedAt` | End from the event. Empty while the stream runs and when the end was missed |
| `LastSeenLiveAt` | Latest time at which the stream was certainly live, see *Last certain time* |

- **Start** (only type `live`). The same rules apply to an event and to a start found by the reconciliation, in this order:
  1. The stream ID is already recorded: nothing.
  2. The stream started before `LiveSince` of the last record: outdated, nothing.
  3. The last record is still live: its end is late or was missed.
     - If a stored, unprocessed `stream.offline` of the old stream exists, it is applied first (and marked as processed).
     - Otherwise, if the end would have been received (the record is covered by the running session, see below) and the start event was received less than 30 seconds ago, the start is tried again after a second. This only bridges events that arrive in the wrong order.
     - Otherwise the record gets a missed end.
  4. The last record has ended: continue it when the new stream started at most ten minutes after `EndedAt`, or after `LastSeenLiveAt` when the end is unknown. Continuing sets the new ID, `LiveSince` and `LastSeenLiveAt` (both to the start), and clears the end.
  5. Otherwise add a record, with `LastSeenLiveAt` equal to the start.

  Title and game are read from the API in all cases that change something. The end of the old record is saved before the new record is added, within one transaction, because of the unique index for live records.
- **Change**: updates title and game of the live record; without one it has no effect.
- **End**: looks up the record by the stream ID of the event.
  - Live: ended, with the time of the message as `EndedAt`, because the event contains none.
  - Ended with an unknown end: `EndedAt` is filled in. This happens when the reconciliation notices the end just before the event is processed.
  - Ended with a known end, or no record with this ID: nothing. The latter is the late end of a stream whose record was continued.
- **Missed end**: `LastSeenLiveAt` is settled as described next, `IsLive` is cleared, `EndedAt` stays empty. No time is estimated.

### Last certain time (`LastSeenLiveAt`, `TwitchCoverage`)

The maintainer's rule compares the new start with the time at which the old stream was last *known* to be live. A living connection alone proves nothing: the session can be unassigned, the subscription missing, or the end already missed. Therefore:

**Coverage.** `TwitchCoverage` keeps, for one session and per channel, the ID of the enabled `stream.offline` subscription and the time since which an end would have been received. That time is the latest of: assignment of the session, `created_at` of the subscription, last event of the channel that was given up or ignored because of a pause.

**Evidence** moves `LastSeenLiveAt` forward, never back, and is written to the database:

- a recorded start: the start of the stream;
- `helix/streams` lists the recorded stream: the time of the request minus five minutes.

A live record is **covered** when `LastSeenLiveAt` is not before the coverage time of its channel. Then the stream was live while an end would have been received.

**Settling an interruption.** When the session of the coverage has ended, its last message is a certain time for exactly the records that were covered and whose `stream.offline` subscription is still enabled with the same ID; a subscription that vanished in between fails this test. For them `LastSeenLiveAt` becomes the time of that last message. For all others it stays. Settling happens once, before anything else uses the coverage: at the start of a reconciliation, or when a start event meets a live record. Afterwards the coverage moves to the running session, if there is one.

Consequences:

- Sessions that were never assigned, or were lost before anything was settled, are never considered. The time stays at the last message of the last session that covered the stream.
- After a new session, a stream is covered again only by the run five minutes later, because an earlier answer could still list a stream that ended during the interruption.
- In a running session, a missing end means that an event was lost at an unknown time. Its last message is not used; `LastSeenLiveAt` stays at the last evidence.
- When the shard check finds that the session no longer receives events, the coverage is dropped without using its last message.
- The coverage is only in memory. After a restart of the application, `LastSeenLiveAt` is the last evidence in the database.
- Every doubt leads to an earlier time, so the worst case is a new record (later: a second announcement), never a stream that nobody is told about.

### Reconciliation (`TwitchReconciler`)

The steps are independent: a failure of one is logged, the others run all the same, and the whole run is repeated as scheduled above.

| Step | Needs | Otherwise |
|---|---|---|
| 1. Session | A running session that was assigned at least five minutes ago, for the client ID of the stored credentials | Skipped. `EventSubService` is already working on a session, or a run follows anyway |
| 2. Subscriptions | A conduit that `EventSubService` has looked up or created since the application started, for the client ID of the stored credentials | Skipped; the new session triggers a run |
| 3. Live state | Credentials only | |

1. **Session.** `GET shards`. The session is unusable when the conduit does not exist, or the shard is not enabled or carries another session ID. Then drop the coverage, signal *session unusable* with the ID that was checked, and skip step 2; the next session creates a missing conduit and triggers a run. If the session changed during the request, the answer is ignored. Because of the five minutes, an answer from right after the assignment cannot end a session, and a session is never replaced more often than that.
2. **Subscriptions** of the conduit in use. List them, settle an interruption, create the missing ones for every notification that is not paused, delete enabled ones without such a notification. Entries that are not enabled count as missing; Twitch lists them for some days, so they are ignored rather than deleted. 409 counts as success. Any other failure is logged and does not stop the remaining ones. Then the coverage is updated from the enabled `stream.offline` subscriptions.
3. **Live state** of all active notifications:
   - live and not recorded: start, as above;
   - live with the recorded ID: evidence; update title and game;
   - live with the recorded ID, but recorded as ended: open the record again, because the end was wrong. When `EndedAt` is known, only if it is more than five minutes ago;
   - live with a start before `LiveSince` and another ID: outdated answer, ignore;
   - recorded as live, but not live: missed end, unless `LiveSince` is less than five minutes ago (then the repeated run decides);
   - recorded as live, but another stream is live: start as above, rule 3. If the record is covered by the running session and the new stream started less than five minutes ago, it is left to the events and the repeated run.

   If an interruption has to be settled and the subscriptions could not be listed because of a temporary failure, no record is ended in this run. If there is no conduit to list anymore, the interruption is settled without a new time.

### Web interface

- **Settings**: the form stays static. The page calls `TwitchSettingsService.SaveAsync` as today and, when the values were stored, `TwitchCredentialsCheckService.CheckAsync`, which reads the stored credentials and requests a new token with them. The page only maps the result to a text. The values are kept whatever the result is. When a value is missing, nothing is stored or checked, as today. Opening the page does not call Twitch. The page shows "The settings were saved." and, in a paragraph of its own below it (`id="twitch-credentials-check"`), one of:
  - "Twitch accepted the credentials."
  - "Twitch rejected the credentials. Check the client ID and the client secret."
  - "The credentials could not be checked, because Twitch did not answer." This also covers every unexpected failure of the check, which is logged.
- **A stored client secret that cannot be decrypted counts as not set**, everywhere in `TwitchSettingsService`: no credentials, `IsClientSecretSet` is `false`, and saving without a secret reports `MissingClientSecret`. The page then shows the existing texts "No client secret is set." and "Enter the client secret.", and the overview shows "Not configured". A warning without the value is logged. No new text is needed, and the exception never reaches a page or a background service.
- **Overview**: a second line `Twitch: <state>` with `id="twitch-status"`, below the bot. States: "Not configured", "Credentials rejected", "Connecting", "Connected", "Disconnected".

## Discord surface

_None._

## Data and configuration

One migration, `AddTwitchNotifications`, for the entities of concept 8. All columns named there are added now, because the issue references that model; #9 to #11 fill the ones that are unused so far.

| Entity | Columns |
|---|---|
| `TwitchNotification` | `Id`, `TwitchUserId` (unique), `Login`, `DisplayName`, `DiscordChannelId`, `Mention` (none, role, everyone), `MentionRoleId?`, `Text`, `IsPaused`, `LastError?` |
| `TwitchStream` | `Id`, `NotificationId` (deleted with the notification), `TwitchStreamId`, `Title`, `Game`, `StartedAt`, `LiveSince`, `LastSeenLiveAt`, `IsLive`, `EndedAt?`, `DiscordChannelId?`, `DiscordMessageId?`. A unique index on `NotificationId`, filtered by `IsLive`, allows one live stream per notification |
| `TwitchEvent` | `MessageId` (primary key), `Type`, `Content` (the whole message as text), `ReceivedAt`, `ProcessedAt?`; index for unprocessed events |

- Times are `DateTimeOffset` in UTC. Twitch sends nanoseconds; .NET and PostgreSQL cut them off.
- Events are inserted with `ON CONFLICT DO NOTHING`, because two connections can deliver the same message at the same time during a reconnect.
- New setting `Twitch.ConduitId`: not editable, not secret, not shown.
- Attempts of a failing event are counted in memory.
- No new environment variable.

## Concept and documentation

| Document | Change |
|---|---|
| `docs/concept.md` 6.2 | Only streams of the type `live` count; reruns, premieres and watch parties are neither recorded nor announced. Twitch does not tell the time of a missed end, so the reconciliation records the end as unknown. The reconciliation is repeated after five minutes when a session, a subscription or a stream was new |
| `docs/concept.md` 6.4 | Row *Stream ends*: the message shows how long the stream lasted, or no duration when the end was missed. Row *Stream restarts*: when the end is unknown, the ten minutes count from the last time the stream was known to be live |
| `docs/concept.md` 7 | Settings: the credentials are checked on every save and stored in any case; the page shows the result |
| `docs/concept.md` 8 | Stream: start after the last restart, whether it is live, the last time it was known to be live; the end is empty while it is live or when it was missed |
| `docs/twitch.md` (new) | Create the Twitch application: account with 2FA, developer console, name, redirect address (required by the form, not used), client type *Confidential*, client ID, new secret, entering both on the settings page, meaning of every state. One application per installation: Twitch forbids sharing a client ID, and an application has at most five conduits |
| `docs/architecture.md` | Table of folders, new section *Twitch* (two background services, storing before processing, one loop for events and reconciliation, coverage), startup step 3, settings (check, secret that cannot be decrypted) |
| `docs/operations.md` | Link to `twitch.md`; outgoing connections to `id.twitch.tv`, `api.twitch.tv` and `eventsub.wss.twitch.tv` (WebSocket); `/health` does not cover Twitch |
| `README.md` | Feature note and list of documents |

`docs/discord.md` stays unchanged.

## Tests

### Infrastructure

- `TwitchServerStub` (`Features/Twitch`): Kestrel on `127.0.0.1:0` with the token endpoint, the Helix endpoints above and the WebSocket. It keeps conduits, shards, subscriptions, streams and channels in memory and logs requests in order. Like Twitch, it closes a session with 4003 that is not assigned in time, rejects unknown tokens with 401, answers 409 and 404, reports a shard error for an unknown session, and keeps a shard with its old session ID and `websocket_disconnected` after a loss. Tests can send any message, stop the keepalives, drop a connection, refuse connections or assignments, delete a conduit or a subscription without a message, hold an API answer, let `GET shards` and `GET streams` answer with an earlier state, and choose the timeouts.
- `DatabaseFailureInterceptor` (`Infrastructure/Database`): `DbCommandInterceptor` that, while switched on, fails the commands a test selects with a transient `NpgsqlException`.
- `PenguApplicationFactory`: property `Twitch` (`TwitchServerStub?`), a hook for `TwitchOptions` and one for the interceptor. Without `Twitch`, the two background services are removed and the addresses point to a closed loopback port. Existing tests save credentials and must never reach the real Twitch.
- Tests shorten the waits through `TwitchOptions`, move stored times with `Clock` (`ManualTimeProvider`), and wait for a condition instead of a fixed time. A test for one trigger of the reconciliation sets the waits of the others out of its reach.

### Without a database

- `EventSubConnectionTests`: welcome is parsed; missing welcome, missing keepalive and a closed connection end the reading; a message in several frames is joined; a ping does not count as a keepalive; the client sends nothing but pongs.
- `TwitchApiClientTests`: a token is reused, renewed before it expires and after a 401, and requested once by simultaneous callers; a second 401 fails; rejected credentials and a temporary failure are told apart; `errors` of the shard update is a failure, and its message is logged; all pages of the subscriptions are read; more than 100 channels are split.
- `HomeTests.ShowsTwitchStatus`: text for every state. `ShowsBotStatus` needs the new registration.
- `MigrationTests.ModelMatchesMigrations` exists and covers the migration.

### Integration

`EventSubServiceTests`:

- rows 1 to 4 and 10 of the table; the token and conduit requests precede the WebSocket connection; the conduit is reused after a restart of the application; changed credentials use a new conduit;
- missing credentials, rejected credentials and an unreachable Twitch leave the application running, each with its state; a session that is closed right away does not reset the delay;
- `ReconnectMessageKeepsEvents`: one event on the old connection after the reconnect message, one on the new one, one on both; all are stored once, and the stub saw the old connection open until the new welcome was sent;
- `RestartWithExistingConduitUsesOneSession`: the shard still carries the session of the previous run; after the first and the repeated reconciliation, the stub has seen exactly one new connection;
- `OutdatedShardAnswerKeepsSession`: `GET shards` answers with the state before the assignment for less than the answer delay; the session stays;
- `DisabledShardLeadsToNewSession`: the shard is disabled while the WebSocket stays open; exactly one new session follows;
- `SavingSameCredentialsKeepsConnection`: with the hourly run out of reach, a subscription is removed at the stub without a message, then the same credentials are saved; the subscription exists again, and there was only one connection;
- `ConduitIsCreatedOnceWhenStoringFails`: the interceptor fails the first writes of the conduit ID; the stub has one conduit in the end, and its ID is stored.

`TwitchEventTests`:

- rows 5 to 7 of the table; a temporary API failure delays an event and keeps the order; a malformed event does not block the next one; events of a paused or unknown channel have no effect; processed events older than a day are deleted;
- `DatabaseFailureKeepsEvent`: the interceptor fails reading, saving and marking while an event is processed; the application keeps running, and the event is applied once afterwards. A second case fails the reconciliation and the deletion of old events the same way; both run again afterwards;
- `PermanentlyFailingEventIsGivenUp`: title and game of one channel fail with 500; the event behind it is processed after the limit, and the reconciliation runs before that. When the endpoint works again, the reconciliation records the stream.

`TwitchStreamRecorderTests`:

- start, change, end; restart after exactly ten minutes and after a moment more, for a known end and for an unknown one; an end event fills in an unknown end and does not change a known one; a restart clears the end; an end of the stream before a restart is ignored; a change without an open stream; types other than `live`;
- a start event older than the recorded stream changes nothing (`OutdatedStartIsIgnored`);
- a start that arrives before the end of the previous stream: the end behind it in the queue is used, an end that arrives within the 30 seconds is used, and without one the record gets a missed end.

`TwitchReconcilerTests`:

- missing, revoked and orphaned subscriptions; a subscription of another conduit is kept; a paused notification has none; one failing subscription does not stop the others; a revocation message triggers a run;
- `StartupRecordsMissedStart`; `PeriodicRunRepairsSubscription` and `PeriodicRunRecordsLostStartAndEnd`: after the first and the repeated run, a subscription is removed, or a stream starts and later ends, without any message; the connection stays up, and only the shortened hourly interval can correct it;
- a missed end is recorded as ended without a time, also after a restart of the application (`MissedEndIsRecordedAsUnknown`); a stream with an unknown end that is live again is opened again; every branch of the five minutes;
- missed restart, each asserting the number of records and `LastSeenLiveAt` where it decides:
  - `RestartAfterShortInterruptionContinuesRecord`;
  - `RestartAfterLongInterruptionCreatesRecord`, and the same after a restart of the application;
  - `FailedSessionsDoNotExtendLastSeen`: connection lost at 12:00, stream ends at 12:02, every session until 14:00 gets a welcome but no assignment, new stream at 14:00: two records. A second case assigns the sessions but loses each one before its reconciliation has completed;
  - `MissingSubscriptionDoesNotExtendLastSeen`: `stream.offline` vanishes without a message, the stream ends, the connection is lost an hour later, a new stream starts: two records. The same with a revocation message;
  - `PausedNotificationDoesNotExtendLastSeen`: paused, end during the pause (once with and once without a reconciliation meanwhile), resumed, connection lost, new stream: two records;
  - `OutdatedLiveAnswerDoesNotCover`: after a short interruption `helix/streams` still lists the ended stream, the next session is lost before the repeated run; `LastSeenLiveAt` stays at the first loss;
  - `LostEndInRunningSessionKeepsLastEvidence`: no interruption, end lost, new stream later than ten minutes after the last evidence: two records.

`TwitchSettingsServiceTests` (existing): new test `UndecryptableSecretCountsAsMissing` (status, credentials, saving without a secret, then saving with a new one works). `IncompleteCredentialsAreNotReturned` stores the plain text `value` as the encrypted secret and expects it to count as set; it has to store a value protected with the purpose of the service instead. Its assertions stay.

`SettingsPageTests` (existing): `ShowsResultOfCheck`: accepted, rejected, not available; the values are stored in all three cases, and an incomplete input is not checked.

`TwitchSecretsTests`: with all log levels, neither the client secret nor the token appears in the logs or on a page, for accepted and rejected credentials and a failing API. The structure follows `SecretsTests`, but with a database, because the credentials are stored there.

Docker is not available in the sandbox, so CI is the first place that runs the integration tests with containers. PostgreSQL 16 is installed under `/usr/lib/postgresql/16/bin`; the implementer can start it and point `PostgresFixture` at it for a local run, without committing that change.

## Out of scope

- Adding, pausing and deleting notifications and the list of live channels on the overview (#9).
- Messages in Discord, also for streams the reconciliation finds (#10, #11).
- `conduit.shard.disabled`: the subscription would only report what the connection and the shard check notice themselves.

## Open questions

_None._ The question of `02-planner.md` is answered in `00-lead.md` (option A) and part of the plan.

## Notes

- **No solution was suggested** in the prompt or in `00-lead.md` beyond the maintainer's answers.
- **Not verified against the real API**, by decision of the maintainer: assigning a WebSocket session to a conduit with only an app access token, and receiving an event through it. The pull request should say so. After the merge, the state "Connected" on the overview proves the assignment, even without a notification; receiving events is only proven once a notification exists (#9). A rejected assignment shows "Disconnected" and a warning in the log.
- **For #11**: its criterion that the message shows how long the stream lasted does not hold for a missed end anymore; the changed concept 6.4 applies.
- **Assumptions behind the last certain time**: answers of Twitch are at most five minutes old, the clock of the server is about right, and Twitch closes the WebSocket when it disables its shard. The documented shard statuses for WebSockets all describe a failed connection. If a shard were disabled while the WebSocket stays open, and the connection were lost before the next hourly check, the time could be up to an hour too late.
- **Checked against the real Twitch on 2026-12-29, without credentials** (by the planner of `01-planner.md`; not repeated):
  - `wss://eventsub.wss.twitch.tv/ws` answers from the sandbox with a ping and `session_welcome` (`keepalive_timeout_seconds` 10).
  - A session that is not used is closed after ten seconds with 4003 `connection unused`. This also happens with `?keepalive_timeout_seconds=30`, so that parameter does not extend the time for the assignment.
  - The keepalive arrived 10.0 seconds after the welcome, which is exactly the announced timeout.
  - A client that does not answer the ping is closed with 4002.
  - The welcome contains a field `recovery_url` that is not documented; the plan ignores it.
  - The token endpoint answers an unknown client ID with 400 `invalid client`. That a wrong secret gives 403 is not checked; the plan treats both the same.
  - The conduit endpoints answer 401 without a valid token.
- **From the documentation** (dev.twitch.tv, 2026-12-29): updating shards requires an app access token and accepts the method `websocket` with a `session_id`; `GET shards` returns `transport.session_id` and a status per shard; subscriptions have an ID, a status and `created_at`; `stream.offline` contains the stream ID; `channel.update` contains title and category name; a notification for a disabled shard is dropped; an application has at most five conduits, then 429; `helix/streams` leaves out streams that Twitch restricts from discovery. The reconciliation would end such a stream although it is still live; there is no other source for the live state.
- **Why only the type `live`**: `helix/streams` only returns this type, so the reconciliation could not follow the others.
- **Paused notifications**: a stream that is live when its notification is paused stays open in the database and is corrected by the first reconciliation after resuming. #9 has to leave paused channels out of the list of live ones.
- **For #9**: login and display name are not updated when a channel is renamed, although the events and the API contain the current ones.
- The issue has no comments. #5 and #7, on which it depends, are closed and merged.
- Nothing was built or run for this revision; the branch contains no code change.

## Revision

This handover replaces `02-planner.md`. Findings of `03-plan-reviewer.md`:

| # | Severity | How the plan addresses it |
|---|---|---|
| 1 | blocking | *Reconciliation*, step 1: only a running session that was assigned at least five minutes ago is checked, by session ID; the signal names the session and is ignored for any other. The table above the steps says what runs without a session, conduit or credentials, and that a failed step does not stop the others. Tests `RestartWithExistingConduitUsesOneSession`, `OutdatedShardAnswerKeepsSession`, `DisabledShardLeadsToNewSession` |
| 2 | blocking | New section *Last certain time*: the last message of a session counts only for streams that were seen live while the session was assigned and the subscription present, and whose subscription still exists unchanged. Evidence is only taken from answers that cannot be outdated, and nothing moves while an interruption is not settled. It also covers an end lost in a running session, for which `02-planner.md` assumed that the end is only late. Tests: the list *missed restart* in `TwitchReconcilerTests` |
| 3 | blocking | *Processing*: a transient failure of the database repeats without a limit, and the loop survives every exception except the shutdown. The former list of temporary failures is reversed: only unreadable content is given up at once. Test `DatabaseFailureKeepsEvent` |
| 4 | blocking | Table of the four triggers with a test each: `PeriodicRunRepairsSubscription`, `PeriodicRunRecordsLostStartAndEnd`, `SavingSameCredentialsKeepsConnection`, extended `SavingCredentialsConnects` |
| 5 | note | Taken: rule 2 of *Start* applies to both paths, and *Processing* states the order. Test `OutdatedStartIsIgnored` |
| 6 | note | Taken: longest delay one minute; given up after ten minutes and three attempts, then the reconciliation takes over, which no longer waits for a failing event. Test `PermanentlyFailingEventIsGivenUp` |
| 7 | note | Taken: the connection stays when the credentials are the ones in use |
| 8 | note | Taken: `TwitchCredentialsCheckService`. A secret that cannot be decrypted counts as not set, with the existing texts. Test `UndecryptableSecretCountsAsMissing`; one existing test needs a properly encrypted value |
| 9 | note | Taken: the new ID is kept in memory and stored by the next attempt. Test `ConduitIsCreatedOnceWhenStoringFails`. Only a restart of the application in exactly this state would still leave one conduit behind |
| 10 | note | Taken: one sentence in concept 6.2 |
| 11 | note | Taken: sentence corrected |

Answers of the maintainer in `00-lead.md`:

| Answer | Consequence |
|---|---|
| 1C: build without the check of the real API | No check before the implementation. A rejected assignment is logged with the reason of Twitch. What remains unproven is under *Notes* |
| 2A: check on every save, always store | *Web interface*, concept 7, `ShowsResultOfCheck`. The proposed texts are final |
| 3C: the end is unknown, no duration | `IsLive` and `LastSeenLiveAt`; an empty `EndedAt` has two meanings, told apart by `IsLive`. No end is estimated. Concept 6.2, 6.4 and 8 |
| Restarted stream after a missed end, A: continue only within ten minutes of the last time known to be live | *Start*, rule 4, and *Last certain time* |

## Follow-up candidates

_None._
