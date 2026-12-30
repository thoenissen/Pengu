# Architecture

This is a short overview for contributors. The [concept](concept.md) is the single source of truth for scope, architecture and domain rules, including the parts that are not implemented yet; this overview describes the current code.

## Building blocks

One process hosts the bot and the web interface, so both share services and state through dependency injection.

| Folder of `src/Pengu` | Purpose |
|---|---|
| `Features/<Feature>` | Interaction modules, pages and services of one feature |
| `Features/Twitch` | Twitch credentials, notifications, recorded streams and events, announcements and their updates; pages to manage the notifications, list of the live channels |
| `Features/Twitch/Api` | Twitch API client and its app access token |
| `Features/Twitch/EventSub` | WebSocket connection to Twitch |
| `Infrastructure/Bot` | Connection to Discord: client, command registration, execution of interactions, sending and editing of messages, bot state |
| `Infrastructure/Access` | Sign-in with Discord, permission check, monitoring of open connections |
| `Infrastructure/Database` | Database context, migrations and their execution on startup, database health check |
| `Infrastructure/Health`, `Infrastructure/Hosting` | Health endpoint, required settings, logging, forwarded headers |
| `Components` | Root component, layout and general pages of the web interface |

## Startup and database

1. The configuration is validated. `RequiredSettingsValidator` stops the application with one message that names every missing setting. Malformed values stop it as well; the message names the variable but never quotes the value, because it can contain a secret.
2. `DatabaseMigrationService` applies the pending migrations. It waits while the database is not reachable, and stops the application on failures that waiting does not fix.
3. The other hosted services start: the bot, the connection to Twitch and the web server. They can rely on a complete schema.

`PenguDbContext` also stores the Data Protection keys, so a new container can still decrypt what an earlier one encrypted. The keys themselves are not encrypted.

`DatabaseHealthCheck` opens its own connection outside the pool. The health endpoint is public, so simultaneous requests share one check.

### Settings

The table `Settings` holds the settings that are edited in the web interface, one row per key. It also holds the ID of the Twitch conduit, which is neither editable nor shown. `TwitchSettingsService` reads and saves the Twitch credentials:

- It reads the database on every call and caches nothing, so saved settings apply without a restart.
- The client secret is encrypted with Data Protection before it reaches the entity. The purpose contains the key of the setting, so an encrypted value cannot be moved to another one.
- The status for the page only says whether a client secret is set. Saving without one keeps the stored secret.
- A stored client secret that cannot be decrypted counts as not set. When the keys cannot be read from the database, the call fails instead, because the secret can still be valid.
- Saving wakes the services of the [Twitch connection](#twitch). `TwitchCredentialsCheckService` then requests a token with the stored credentials, and the page shows the result.

## Bot

`BotService` is a hosted service:

1. It discovers all interaction modules of the assembly, signs in and starts the client. Discord.Net reconnects on its own; a rejected token shows up as error `401` in the log.
2. When the client is ready for the first time, it registers the slash commands for the configured server and removes global ones.
3. Interactions of other servers and direct messages are ignored. Every other interaction runs in its own service scope. A failure is logged and answered with a general error message that only the user sees.

`BotStatusProvider` exposes the state of the connection to the web interface.

`ServerDirectoryProvider` offers the text and announcement channels, the permissions of the bot in them and the roles to the web interface. It reads them from the cache of the gateway client, which the intent `Guilds` fills, so they stay available during an interruption. Before the first connection there are none.

`ServerMessageSender` sends messages to the channels of the server and edits them. The caller has to know whether a failed request can have had an effect, so every result has one of these states:

| State | Meaning | Cause |
|---|---|---|
| `Sent` | The message exists | Discord confirmed it |
| `NotAvailable` | It certainly does not exist; the reason passes by itself | No connection, content of the server not received yet, outage of the server, rate limit, failure before the request was sent |
| `Rejected` | It certainly does not exist; somebody has to correct the reason | Bot not a member of the server, missing channel, any other answer with a status 4xx |
| `Unknown` | It may exist | Status 5xx, timeout, connection lost during the request |
| `Missing` | Only for an edit: the message does not exist anymore | Message or channel deleted |

For an edit, `Sent` means that the message was changed, and `NotAvailable` and `Rejected` that it is unchanged. After `Unknown` it may have been changed; repeating the edit does no harm.

- The state of the client is checked before a request. A missing server is a final result, because the client knows all servers of the bot, also the ones that are not available, before it counts as connected.
- The channel is looked up in the configured server and never by its ID alone, so no message can reach another server.
- `DiscordRequestOptions.CreateWithoutWaiting` neither repeats a request nor waits for a rate limit. Waiting could end in the timeout, which would look like an unknown outcome although nothing was sent.

`ServerAdministratorSource` reads the roles of a member from the REST API, because the gateway only provides members with a privileged intent.

## Twitch

Two hosted services receive and process the events. They share the database and `TwitchSignals`, which wakes them.

- **Receiving**: `EventSubService` looks up or creates the conduit, opens the WebSocket and assigns the session to the conduit. It stores every event and never waits for the Twitch API while it reads. The message ID is the primary key, so a message that is delivered twice is stored once. An event that cannot be stored ends the session; the reconciliation then recovers what was lost. This also applies to an event of a connection that is being replaced after a reconnect message.
- **Processing**: `TwitchEventService` processes the stored events in the order of their receipt, runs the reconciliation, announces the streams and updates their messages in the same loop, so nothing changes a stream at the same time. The effect of an event and its processed time are saved in one transaction. A failing event is repeated and given up after ten minutes; failures of the database do not count. An event that is given up keeps the ID of its notification, so the reconciliation still knows that the start came from an event. Adding a channel again after it was deleted clears the ID, so an event from before the deletion does not count anymore.
- **Recording**: `TwitchStreamRecorder` holds the rules for start, change, end and restart. They apply to events and to the results of the reconciliation alike.
- **Reconciliation**: `TwitchReconciler` checks the session, the subscriptions, the live state and the names of the channels. The names are the last step, because they are the least urgent, and the only check that includes paused notifications. Deleted ones are left out; adding their channel again looks its names up. The reconciliation runs on startup, after every new session, after saving the settings, after a change of the notifications and hourly. It is repeated after five minutes when an answer could have been outdated, which includes every change of the notifications, even when another run takes place in between, and shortly after a temporary failure. It also runs five minutes after every start event, because title and game could have been outdated at the start. Every run also removes the notifications that were deleted more than two days ago, with their records, except while a message still has to be closed; this needs no credentials.
- **Announcing**: `TwitchAnnouncer` runs after the reconciliation, which closes the records of streams that ended during a downtime. The state of the record guarantees at most one message: `Pending` changes to `Sending` before the request and to `Sent` with the ID of the message afterwards. A rejected message and one with an unknown outcome lead to `None`, which is final. `Deleted` follows `Sent` when the message was deleted in Discord, and is final as well. A record that is still `Sending` at the beginning of a pass was interrupted by a crash, so its outcome is unknown as well.
  - The deadline of the record is empty when the start came from an event; otherwise it is 15 minutes after the start. It is stored, because the origin is not known anymore after a restart. `TwitchStreamRecorder` sets it for every start and restart, and never changes the state of an existing record.
  - More than 15 minutes after the start, Twitch has to list the stream as live, because the record can be outdated after a downtime or a pause.
  - The notification is read again right before the message is built, because the requests to Twitch and the announcements before take time. A change that is saved meanwhile, such as another mention, therefore still applies.
  - From the change to `Sending` on, nothing is cancelled anymore. A stop of the application waits for the request and stores its outcome; while the database is not available, storing is repeated.
  - Only a failure that passes by itself is repeated. The next attempt wakes the loop, but every pass announces what is due, so a failing notification does not delay another one.
- **Updating**: `TwitchMessageUpdater` is the last step of the loop, so a start is announced before other messages are maintained. The record stores what its message shows, and a message is edited when this differs from the record. Nothing has to signal a change, and events, the reconciliation and a restart are covered alike.
  - The message of a live stream is also edited ten minutes after its last update, which refreshes the preview image. The time until the next refresh wakes the loop. Only live streams with an existing message and without a paused notification count for it: a record that no refresh may edit would stay due, and the loop would run without a pause.
  - The addresses of both images are stored. A refresh reuses the box art, so it does not need the Twitch API. The box art is looked up when the game changes and, while there is none, with every change of title or live state, because its lookup can have failed. Without a new preview image, the edit is sent with the last one, because it can also contain a change that Discord rejected before.
  - An accepted edit stores the new content. A rejected one stores it as well, together with the error at the notification, so it is not repeated by itself. When the message is missing, the state changes to `Deleted`. Every other failure stores nothing, so the edit is repeated with increasing delays of at most one minute. The log contains the reason once per series of failures, and an unknown outcome with every attempt.
  - A success does not clear the error. Otherwise the refresh of a running message would soon hide the error of a test message for another Discord channel.
  - Before it selects the messages, it ends the live records of deleted notifications, so their messages are closed like the ones of a missed end. Only this step ends them: every other step can have read the notification before the deletion and would make the record live again, while nothing follows the last step of the loop. It also covers a message whose request was running during the deletion.
- **Message**: `TwitchMessageBuilder` creates the components and the allowed mentions, `TwitchAnnouncementText` replaces the placeholders and escapes the values. `TwitchImageService` checks with a `HEAD` request without redirects whether an image exists, because Twitch redirects to a grey placeholder when it does not. A failure only leaves the image out.
- **Managing**: `TwitchNotificationService` validates and saves the notifications and looks new channels up. It never touches the subscriptions: adding, pausing, resuming and deleting request the reconciliation, which creates and deletes them. Channels and roles are only accepted when `ServerDirectoryProvider` offers them.
  - Deleting only sets the time of the deletion and sends no request to Discord, so it works during an outage. A query filter in `PenguDbContext` hides a deleted notification from every query. Only the steps that close its messages, restore it and remove it ignore the filter.
  - Adding a channel again restores its deleted notification with the new values. The records are kept, so a stream is not announced twice, and the reconciliation makes the record of a stream that is still live continue. An announcement that was not sent yet gets the deadline of a discovered stream.
  - A transaction that changes a notification and its records locks the notification first, which prevents a deadlock.
- **Coverage**: Twitch does not tell when a missed end happened. `TwitchCoverage` knows for which streams the end would have been received, because the session was assigned and the subscription was enabled. Only for them the last message of a lost session proves that the stream was live until then; every doubt leads to an earlier time.

`TwitchConnection` exposes the state of the connection to the web interface. The addresses and times are in `TwitchOptions`.

The tests replace Twitch with `TwitchServerStub`, a server with the token endpoint, the API and the WebSocket.

## Access

Everything requires an administrator of the configured server unless its endpoint allows anonymous access: the authorization policy is both the default and the fallback policy. Public are the start screen (`/sign-in`), `/sign-in/discord`, `/sign-out`, the access denied, error and not found pages, static files and `/health`. `EndpointAccessTests` lists them and fails when another one is added.

- **Sign-in**: an anonymous request is redirected to the start screen, which shows the logo; the navigation bar holds the button. `DiscordAuthenticationHandler` runs the OAuth2 flow and reads the client ID with the bot token.
- **Cookie**: it only proves who the user is. It is persistent and ends after 14 days without use; it is renewed when it is older than one hour.
- **Permission**: `AdministratorAuthorizationHandler` asks `AdministratorService` on every request. A result is reused for one minute and simultaneous checks of a user share one request. A request to Discord takes at most ten seconds; when it fails, a positive result stays valid until it is three minutes old, and Discord is not asked again for five seconds.
- **Client ID**: `ClientIdService` reads it from Discord once. Simultaneous sign-ins share the request, and a failure is reused for five seconds, because the addresses of the sign-in are public.
- **Open connections**: an interactive page uses one long WebSocket request. `AccessMonitoringMiddleware` checks the permission every minute while a request runs and aborts it when the permission is lost.

The times are in `AccessOptions`. Together they keep the limit of five minutes, which `AccessOptionsTests` checks.

## Web interface

The pages are Razor components rendered on the server. Server interactivity is registered and enabled per component.

- **Navigation**: `MainLayout` shows the links only to administrators. This is not the permission check; every page is protected by its endpoint.
- **Settings page**: a static form without server interactivity. The field of the client secret is a plain `input` instead of `InputText`, because `InputText` writes the entered value back into the page.
- **Twitch pages**: static forms as well. The options of a selection are rendered from a list of values and labels, because the static renderer never marks an option as selected when it is completely literal; saving would then silently change the stored selection. The text is entered in an `AnnouncementTextArea`, because HTML ignores the first line break in a text area; saving would otherwise remove a line break at the start of the text. Deleting is confirmed with a `details` element, which needs no script.
- **Live channels**: the overview contains the component `LiveChannels`. When the database is not available, it shows a message instead of failing, because the overview also shows the state of the bot and of the connection to Twitch.
- **Width**: all pages fit a screen that is 360 pixels wide. `PageWidthTests` measures them in a browser that runs as a container.
